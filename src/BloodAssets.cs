using System;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace FleshEater
{
    /// <summary>一张血贴图 + 在贴图里的取样矩形（原版血斑是图集，单张血斑只是其中一个格子）。</summary>
    internal struct BloodSkin
    {
        internal Texture Texture;
        internal Rect Uv;
        internal string Name;
    }

    /// <summary>
    /// 从游戏「已加载进内存」的资源里取原版血贴图。
    ///
    /// 塔科夫本体的血资源分布（静态分析 assets 文件得到）：
    ///   - 地面血斑是延迟贴花：StaticDeferredDecal + 图集（Blood_Decal_D、Blood_decal_2_D、
    ///     decal_Blood_1..12_LOD0、lab_blood_decal 等），每张贴花只取图集里的一个格子，
    ///     格子范围由 GetUVStartEnd() 给出。
    ///   - 屏幕/玻璃血：blood1_mask / blood_uduv04 这类 mask 图。
    ///   - 弹孔/血迹运行时绘制：TextureDecalsPainter，血图通过 GetTextureByType(EDecalTextureType.Blood) 取。
    /// 这些资源都在 sharedassets / 场景 bundle 里，不在 Assembly-CSharp，所以只能战局内现场捞。
    /// 优先级：场景里的血贴花（能拿到准确图集格子）→ 贴花画笔的血图 → 名字带 blood 的贴图/材质 → 程序化。
    /// </summary>
    internal static class BloodAssets
    {
        private static readonly string[] Reject =
        {
            "dudv", "uduv", "refract", "normal", "_nrm", "_n.", "_n_", "screen", "icon", "ui_",
            "bloodset", "bloodsample", "blood_lord", "vial", "bag", "mask", "psd",
            "graffiti", "stomach", "bloodloss",
        };

        private static readonly string[] Prefer =
        {
            "decal", "splat", "puddle", "stain", "pool", "splash", "smear", "drop",
        };

        private static BloodSkin _skin;
        private static bool _found;
        private static GameWorld _raidWorld;
        private static float _nextAttempt;
        private static float _backoff = 1.5f;
        private static bool _reported;

        /// <summary>
        /// 取原版血贴图。战局刚开始时资源可能还没加载完（血贴花是运行时才注册的），
        /// 所以允许按退避间隔反复重试；换战局时状态全部重置。返回 false 表示这次没有。
        /// </summary>
        internal static bool TryGet(out BloodSkin skin)
        {
            skin = default;

            if (Plugin.UseGameBloodTexture == null || !Plugin.UseGameBloodTexture.Value)
            {
                return false;
            }

            // 主菜单里资源没加载，扫也是白扫，还会拖慢启动。只在战局内找。
            var world = Singleton<GameWorld>.Instance;
            if (world == null)
            {
                _raidWorld = null;
                return false;
            }

            if (!ReferenceEquals(world, _raidWorld))
            {
                // 新一局：上一局捞到的贴图可能已经随 bundle 卸载，缓存与退避一起清掉。
                _raidWorld = world;
                _found = false;
                _skin = default;
                _nextAttempt = 0f;
                _backoff = 1.5f;
            }

            if (_found)
            {
                if (_skin.Texture != null)
                {
                    skin = _skin;
                    return true;
                }

                // 资源被 UnloadUnusedAssets 回收了：重新找，别一直返回一张已销毁的贴图。
                _found = false;
                _nextAttempt = 0f;
            }

            if (Time.realtimeSinceStartup < _nextAttempt)
            {
                return false;
            }

            _nextAttempt = Time.realtimeSinceStartup + _backoff;
            _backoff = Mathf.Min(_backoff * 3f, 60f);

            try
            {
                if (Scan(out skin))
                {
                    _skin = skin;
                    _found = true;
                    _backoff = 1.5f;
                    Report(skin);
                    return true;
                }
            }
            catch (Exception ex)
            {
                Plugin.Debug("[blood] scan failed: " + ex.Message);
            }

            return false;
        }

        private static bool Scan(out BloodSkin skin)
        {
            skin = default;

            var verbose = Plugin.VerboseLog != null && Plugin.VerboseLog.Value;
            var forced = Plugin.BloodTextureName != null ? (Plugin.BloodTextureName.Value ?? string.Empty).Trim() : string.Empty;

            // 1) 场景里真实存在的地面血贴花：能直接拿到图集格子，效果最接近原版。
            var bestScore = -1;
            foreach (var decal in Resources.FindObjectsOfTypeAll<StaticDeferredDecal>())
            {
                if (decal == null)
                {
                    continue;
                }

                try
                {
                    var tex = decal.Tex;
                    if (tex == null || string.IsNullOrEmpty(tex.name) || !Usable(tex))
                    {
                        continue;
                    }

                    var name = tex.name.ToLowerInvariant();
                    if (forced.Length > 0
                        ? !string.Equals(tex.name, forced, StringComparison.OrdinalIgnoreCase)
                        : (!name.Contains("blood") || Rejected(name)))
                    {
                        continue;
                    }

                    var uv = ReadUv(decal);
                    if (uv.width <= 0f || uv.height <= 0f)
                    {
                        // 拿不到格子（贴花被禁用 / 材质丢了 / 贴图整张就不该当单张血斑用）时
                        // 宁可跳过这张贴花，也不要把整张图集铺到地上变成一格格的网格。
                        if (verbose)
                        {
                            Plugin.Debug($"[blood] skip decal {tex.name}: no usable atlas cell");
                        }

                        continue;
                    }

                    var score = 3 + PreferScore(name);
                    if (verbose)
                    {
                        Plugin.Debug($"[blood] decal candidate {tex.name} {tex.width}x{tex.height} uv=({uv.x:F3},{uv.y:F3},{uv.width:F3},{uv.height:F3}) score={score}");
                    }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        skin = new BloodSkin { Texture = tex, Uv = uv, Name = tex.name + " (decal)" };
                    }
                }
                catch
                {
                    // 单个贴花出问题不影响其它候选
                }
            }

            if (bestScore >= 0)
            {
                return true;
            }

            // 2) 贴花画笔用的血图（EDecalTextureType.Blood = 2），比按名字猜稳。
            foreach (var painter in Resources.FindObjectsOfTypeAll<TextureDecalsPainter>())
            {
                if (painter == null)
                {
                    continue;
                }

                try
                {
                    var tex = painter.GetTextureByType(EDecalTextureType.Blood);
                    if (tex != null && Usable(tex) && (forced.Length == 0 || string.Equals(tex.name, forced, StringComparison.OrdinalIgnoreCase)))
                    {
                        skin = new BloodSkin { Texture = tex, Uv = AutoCell(tex), Name = tex.name + " (painter)" };
                        return true;
                    }
                }
                catch
                {
                    // 拿不到就跳过
                }
            }

            // 3) 名字带 blood 的贴图：整张贴图当作一张血斑用。
            var bestTexScore = 0;
            foreach (var tex in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                if (!Usable(tex) || string.IsNullOrEmpty(tex.name))
                {
                    continue;
                }

                var name = tex.name.ToLowerInvariant();
                if (forced.Length > 0)
                {
                    if (!string.Equals(tex.name, forced, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                }
                else if (!name.Contains("blood") || Rejected(name))
                {
                    continue;
                }

                var score = 1 + PreferScore(name);
                if (verbose)
                {
                    Plugin.Debug($"[blood] texture candidate {tex.name} {tex.width}x{tex.height} score={score}");
                }

                if (score > bestTexScore)
                {
                    bestTexScore = score;
                    skin = new BloodSkin { Texture = tex, Uv = AutoCell(tex), Name = tex.name };
                }
            }

            if (bestTexScore > 0)
            {
                return true;
            }

            // 4) 名字带 blood 的材质：取它的主贴图。
            foreach (var mat in Resources.FindObjectsOfTypeAll<Material>())
            {
                if (mat == null || string.IsNullOrEmpty(mat.name))
                {
                    continue;
                }

                var matName = mat.name.ToLowerInvariant();
                if (!matName.Contains("blood") || Rejected(matName))
                {
                    continue;
                }

                if (mat.mainTexture is Texture2D tex && Usable(tex) && !Rejected(tex.name))
                {
                    if (verbose)
                    {
                        Plugin.Debug($"[blood] texture {tex.name} via material {mat.name}");
                    }

                    skin = new BloodSkin { Texture = tex, Uv = AutoCell(tex), Name = tex.name };
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 把贴花的 (lowerLeft, upperRight) 像素区间换算成贴图 UV 矩形。
        /// 取不到或退化成「整张图」时返回零尺寸，由调用方跳过（血斑贴图是图集，整张铺上去会变成网格）。
        /// </summary>
        private static Rect ReadUv(StaticDeferredDecal decal)
        {
            var v = decal.GetUVStartEnd();
            var rect = new Rect(v.x, v.y, v.z - v.x, v.w - v.y);

            if (rect.width <= 0.02f || rect.height <= 0.02f
                || rect.x < -0.01f || rect.y < -0.01f
                || rect.xMax > 1.01f || rect.yMax > 1.01f)
            {
                return new Rect(0f, 0f, 0f, 0f);
            }

            // 覆盖面接近整张图 ⇒ 这是「整图当一张贴花」而不是图集格子，图集的话不能这么用。
            if (rect.width * rect.height > 0.9f)
            {
                return new Rect(0f, 0f, 0f, 0f);
            }

            return rect;
        }

        private static void Report(BloodSkin skin)
        {
            if (_reported)
            {
                return;
            }

            _reported = true;
            Plugin.Print($"[blood] using game blood texture: {skin.Name}");
        }

        private static int PreferScore(string lowerName)
        {
            var score = 0;
            foreach (var word in Prefer)
            {
                if (lowerName.Contains(word))
                {
                    score += 2;
                }
            }

            return score;
        }

        /// <summary>
        /// 从贴图里自动找出一块「单张血斑」的 UV 格子。
        /// 塔科夫的 Blood_decal_D 这类是图集（一张图里塞了 3×2 或 2×3 张血斑），
        /// 整张铺到地上会变成一堆小血斑挤在一起，所以这里把贴图 Blit 到小 RT 读回来，
        /// 取 alpha 面积最大的连通块做包围盒，当作贴花格子用。
        /// </summary>
        private static Rect AutoCell(Texture2D tex)
        {
            const int n = 96;
            RenderTexture rt = null;
            Texture2D probe = null;
            var prevActive = RenderTexture.active;

            try
            {
                rt = RenderTexture.GetTemporary(n, n, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;

                probe = new Texture2D(n, n, TextureFormat.RGBA32, false, true);
                probe.ReadPixels(new Rect(0f, 0f, n, n), 0, 0, false);
                probe.Apply(false, false);

                var px = probe.GetPixels32();
                var visited = new bool[n * n];
                var stack = new int[n * n];

                var bestArea = 0;
                var bestMinX = 0;
                var bestMaxX = 0;
                var bestMinY = 0;
                var bestMaxY = 0;

                for (var start = 0; start < px.Length; start++)
                {
                    if (visited[start] || px[start].a < 40)
                    {
                        continue;
                    }

                    var top = 0;
                    stack[top++] = start;
                    visited[start] = true;

                    var area = 0;
                    var minX = n; var maxX = -1; var minY = n; var maxY = -1;

                    while (top > 0)
                    {
                        var cur = stack[--top];
                        var cx = cur % n;
                        var cy = cur / n;
                        area++;
                        if (cx < minX) minX = cx;
                        if (cx > maxX) maxX = cx;
                        if (cy < minY) minY = cy;
                        if (cy > maxY) maxY = cy;

                        if (cx > 0) Push(cur - 1);
                        if (cx < n - 1) Push(cur + 1);
                        if (cy > 0) Push(cur - n);
                        if (cy < n - 1) Push(cur + n);
                    }

                    if (area <= bestArea)
                    {
                        continue;
                    }

                    bestArea = area;
                    bestMinX = minX; bestMaxX = maxX; bestMinY = minY; bestMaxY = maxY;

                    void Push(int idx)
                    {
                        if (visited[idx] || px[idx].a < 40)
                        {
                            return;
                        }

                        visited[idx] = true;
                        stack[top++] = idx;
                    }
                }

                if (bestArea < (n * n) / 64)
                {
                    return new Rect(0f, 0f, 1f, 1f);
                }

                var padX = Mathf.Max(1f, (bestMaxX - bestMinX + 1) * 0.08f);
                var padY = Mathf.Max(1f, (bestMaxY - bestMinY + 1) * 0.08f);
                var x0 = Mathf.Clamp((bestMinX - padX) / n, 0f, 1f);
                var y0 = Mathf.Clamp((bestMinY - padY) / n, 0f, 1f);
                var x1 = Mathf.Clamp((bestMaxX + 1 + padX) / n, 0f, 1f);
                var y1 = Mathf.Clamp((bestMaxY + 1 + padY) / n, 0f, 1f);

                var rect = new Rect(x0, y0, x1 - x0, y1 - y0);
                if (rect.width <= 0.02f || rect.height <= 0.02f || rect.width * rect.height > 0.9f)
                {
                    return new Rect(0f, 0f, 1f, 1f);
                }

                if (Plugin.VerboseLog != null && Plugin.VerboseLog.Value)
                {
                    Plugin.Debug($"[blood] auto-cropped {tex.name} cell uv=({rect.x:F3},{rect.y:F3},{rect.width:F3},{rect.height:F3}) coverage={bestArea * 100f / (n * n):F1}%");
                }

                return rect;
            }
            catch (Exception ex)
            {
                if (Plugin.VerboseLog != null && Plugin.VerboseLog.Value)
                {
                    Plugin.Debug("[blood] auto-crop failed, using the whole texture: " + ex.Message);
                }

                return new Rect(0f, 0f, 1f, 1f);
            }
            finally
            {
                RenderTexture.active = prevActive;
                if (rt != null)
                {
                    RenderTexture.ReleaseTemporary(rt);
                }

                if (probe != null)
                {
                    UnityEngine.Object.Destroy(probe);
                }
            }
        }

        private static bool Rejected(string lowerName)
        {
            foreach (var word in Reject)
            {
                if (lowerName.Contains(word))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool Usable(Texture2D tex)
        {
            try
            {
                return tex != null && tex.width >= 64 && tex.height >= 64 && tex.width <= 8192 && tex.height <= 8192;
            }
            catch
            {
                return false;
            }
        }
    }
}
