using System.Collections.Generic;
using Comfort.Common;
using EFT;
using UnityEngine;
using UnityEngine.Rendering;

namespace FleshEater
{
    /// <summary>
    /// 血泊的看护者：挂在自管根节点上，战局切换（GameWorld 实例变化 / 退回主菜单）时
    /// 把上一局的血泊一并销毁，避免 BloodLifetime=0 的血泊飘进主菜单。
    /// </summary>
    public class BloodPoolJanitor : MonoBehaviour
    {
        private GameWorld _world;

        private void Update()
        {
            try
            {
                var world = Singleton<GameWorld>.Instance;
                if (ReferenceEquals(world, _world))
                {
                    return;
                }

                _world = world;

                // 换局/退回主菜单时先收掉还在进行的进食，避免静态输入锁残留把新一局也吃掉。
                EatRunner.ForceStop();
                EatHud.Hide();

                for (var i = transform.childCount - 1; i >= 0; i--)
                {
                    Destroy(transform.GetChild(i).gameObject);
                }
            }
            catch (System.Exception ex)
            {
                Plugin.Debug("[blood] raid-change cleanup failed: " + ex.Message);
            }
        }

        private void OnApplicationQuit()
        {
            EatRunner.ForceStop();
        }
    }

    /// <summary>
    /// 原地血泊：不规则血斑网格 + 共享材质，全局共用一份贴图 / 材质。
    /// 每个血泊只多一个 MeshFilter + MeshRenderer，内存与 draw call 开销接近于零。
    /// 贴图优先用游戏原版血贴图（见 BloodAssets），拿不到才退回程序化血斑。
    /// </summary>
    internal static class BloodPool
    {
        private const int TextureSize = 256;
        private const int OutlineSegments = 128;
        private const int SplatterVariants = 6;

        private static Texture2D _proceduralTexture;
        private static Mesh _quadMesh;
        private static Material _material;
        private static Texture _materialTexture;
        private static Transform _root;
        private static Material _splashMaterial;
        private static Texture2D _splashTexture;
        private static readonly Dictionary<string, Mesh> Meshes = new Dictionary<string, Mesh>();
        private static bool _warned;
        private static bool _logged;

        /// <summary>开局预生成共享资源，避免第一次进食完成时卡一帧。</summary>
        internal static void Prewarm()
        {
            try
            {
                var procedural = new BloodSkin
                {
                    Texture = GetProceduralTexture(),
                    Uv = new Rect(0f, 0f, 1f, 1f),
                    Name = "procedural",
                };

                GetQuadMesh();
                GetMesh(procedural, new Rect(0f, 0f, 1f, 1f), 0);
                GetMaterial(procedural.Texture);
            }
            catch (System.Exception ex)
            {
                Plugin.Debug("[blood] prewarm failed: " + ex.Message);
            }
        }

        internal static void Spawn(Vector3 position, Quaternion rotation, CorpseTier tier)
        {
            SpawnInternal(position, rotation * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), tier, 1f);
        }

        /// <summary>
        /// 暴血：主血泊 + 一圈溅射血斑一次铺满地面。
        /// 只多几个 MeshRenderer（共用同一份网格/材质/贴图），开销可以忽略，但观感是「炸开一摊血」。
        /// </summary>
        /// <summary>
        /// 方案 A：尸体消失的瞬间，原地平铺一大摊溅射形状的血。
        /// 锚点是尸体的 x/z（地面射线贴 y），绕 y 轴随机转；形状是「血核 + 放射尖刺 + 飞溅小血滴」。
        /// </summary>
        /// <summary>
        /// 尸体消失瞬间的血：一大摊主血泊（默认约 3 米）+ 周围 4~6 滩散点血。
        /// 散点不为"好看"服务，而是为了把"一整具人被吃掉了"的量感铺开——
        /// 单张大贴花在 3 米尺度上边缘会显得像贴纸，散点把轮廓打碎。
        /// </summary>
        internal static void Burst(Vector3 position, Quaternion rotation, CorpseTier tier)
        {
            SpawnInternal(position, rotation * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), tier, 1f);

            var count = Random.Range(4, 7);
            for (var i = 0; i < count; i++)
            {
                var angle = 360f * i / count + Random.Range(-25f, 25f);
                var distance = Random.Range(1.05f, 2.45f) * (tier == CorpseTier.Boss ? 1.25f : 1f);
                var dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                var spot = position + dir * distance;

                SpawnInternal(
                    spot,
                    rotation * Quaternion.Euler(0f, angle + Random.Range(-40f, 40f), 0f),
                    tier,
                    Random.Range(0.18f, 0.42f),
                    Random.Range(0.9f, 1.5f));
            }
        }

        private static void SpawnInternal(Vector3 position, Quaternion rotation, CorpseTier tier, float scaleMul)
        {
            SpawnInternal(position, rotation, tier, scaleMul, 1f);
        }

        /// <summary>
        /// 喷血粒子：尸体消失同一帧从尸位喷一圈红色血滴。粒子是瞬时发射器，播完即停，
        /// 连同挂载的 GameObject 一起在 1.2s 后销毁，不累积任何内存。
        /// </summary>
        internal static void BurstParticles(Vector3 position, CorpseTier tier)
        {
            try
            {
                var go = new GameObject("FleshEater_BloodSplash");
                go.transform.position = position + Vector3.up * 0.15f;

                var ps = go.AddComponent<ParticleSystem>();
                var main = ps.main;
                main.loop = false;
                main.playOnAwake = false;
                main.duration = 0.7f;
                main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.85f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 6.5f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.22f);
                main.startColor = new Color(0.52f, 0.02f, 0.02f, 1f);
                main.gravityModifier = 1.1f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.maxParticles = 160;

                var emission = ps.emission;
                emission.enabled = true;
                emission.rateOverTime = 0f;
                var count = tier == CorpseTier.Boss ? 80 : 45;
                emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });

                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = 0.3f;
                shape.randomDirectionAmount = 1f;

                var col = ps.colorOverLifetime;
                col.enabled = true;
                var grad = new Gradient();
                grad.SetKeys(
                    new[]
                    {
                        new GradientColorKey(new Color(0.55f, 0.02f, 0.02f, 1f), 0f),
                        new GradientColorKey(new Color(0.3f, 0.01f, 0.01f, 0f), 1f),
                    },
                    new[]
                    {
                        new GradientAlphaKey(1f, 0f),
                        new GradientAlphaKey(0f, 1f),
                    });
                col.color = new ParticleSystem.MinMaxGradient(grad);

                var renderer = go.GetComponent<ParticleSystemRenderer>();
                renderer.renderMode = ParticleSystemRenderMode.Billboard;
                var mat = GetSplashMaterial();
                if (mat != null)
                {
                    renderer.material = mat;
                }

                ps.Play();
                UnityEngine.Object.Destroy(go, 1.2f);
            }
            catch (System.Exception ex)
            {
                Plugin.Debug("[blood] burst particles failed: " + ex.Message);
            }
        }

        private static Material GetSplashMaterial()
        {
            if (_splashMaterial != null)
            {
                return _splashMaterial;
            }

            Shader shader = null;
            foreach (var name in new[] { "Particles/Standard Unlit", "Legacy Shaders/Particles/Alpha Blended", "Sprites/Default" })
            {
                shader = Shader.Find(name);
                if (shader != null)
                {
                    break;
                }
            }

            if (shader == null)
            {
                return null;
            }

            _splashMaterial = new Material(shader);
            _splashMaterial.mainTexture = GetSplashTexture();
            return _splashMaterial;
        }

        private static Texture2D GetSplashTexture()
        {
            if (_splashTexture != null)
            {
                return _splashTexture;
            }

            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var center = new Vector2(size * 0.5f, size * 0.5f);
            var r = size * 0.48f;
            var colors = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                    var a = Mathf.Clamp01(1f - d / r);
                    var b = (byte)(a * 255f);
                    colors[y * size + x] = new Color32(255, 255, 255, b);
                }
            }

            tex.SetPixels32(colors);
            tex.Apply();
            _splashTexture = tex;
            return tex;
        }

        private static void SpawnInternal(Vector3 position, Quaternion rotation, CorpseTier tier, float scaleMul, float stretch)
        {
            var skin = ResolveSkin();
            // 程序化 / 内嵌血斑是「整张图就是一大滩血」，必须用方形 quad + 整图 UV，
            // 让贴图 alpha 决定血斑轮廓；只有游戏原版图集才走血核网格 + 取格 UV。
            var isWhole = skin.Name == "procedural" || skin.Name == "embedded";
            var uv = isWhole ? new Rect(0f, 0f, 1f, 1f) : PickUv(skin);
            var noTexture = Plugin.BloodNoTexture != null && Plugin.BloodNoTexture.Value;
            var material = GetMaterial(noTexture ? null : skin.Texture);
            if (material == null)
            {
                if (!_warned)
                {
                    _warned = true;
                    Plugin.Print("[blood] no usable shader, blood pool skipped.");
                }

                return;
            }

            // 基准直径 3 米：一个人量级的血泊。BloodScale 是用户可调的倍率。
            var size = (3.0f + Random.Range(-0.35f, 0.45f))
                       * Mathf.Max(0.2f, Plugin.BloodScale.Value)
                       * Mathf.Max(0.05f, scaleMul);
            if (tier == CorpseTier.Boss)
            {
                size *= 1.3f;
            }

            var normal = Vector3.up;
            var surfacePoint = position;

            // 从尸体上方往下打一条射线，让血泊贴住地面 / 地板 / 斜坡。
            // 用 RaycastAll 并跳过玩家自己的碰撞体：人正站在尸体旁，向下射线可能先命中玩家，
            // 否则血泊会生成在玩家身上 / 头顶，而不是地面。
            var origin = position + Vector3.up * 1.3f;
            Transform playerT = null;
            try
            {
                var p = GamePlayerOwner.MyPlayer;
                if (p != null)
                {
                    // EFT.Player.Transform 是 BifacialTransform（双向变形包装），
                    // 真正的 UnityEngine.Transform 在它的 Original 字段里。
                    playerT = p.Transform?.Original;
                }
            }
            catch
            {
                // 拿不到玩家引用就算了，退回普通贴地。
            }

            var groundDist = float.MaxValue;
            foreach (var h in Physics.RaycastAll(origin, Vector3.down, 4f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (playerT != null && h.collider != null
                    && (h.collider.transform == playerT || h.collider.transform.IsChildOf(playerT)))
                {
                    continue;
                }

                // 只认「地面/缓坡」。竖墙、护栏这类法线接近水平的命中会让四边形立起来，
                // 血泊就会糊到墙上去（实测过一次满墙血），所以这里直接跳过。
                if (Vector3.Dot(h.normal, Vector3.up) < 0.55f)
                {
                    continue;
                }

                if (h.distance < groundDist)
                {
                    groundDist = h.distance;
                    normal = h.normal;
                    surfacePoint = h.point;
                }
            }

            if (groundDist == float.MaxValue)
            {
                // 脚下没探到合适的地面（人站在护栏/箱子上），就贴着尸体原来的高度平铺。
                normal = Vector3.up;
                surfacePoint = position;
            }

            var go = new GameObject("FleshEater_BloodPool");
            go.transform.position = surfacePoint + normal * 0.02f;
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, normal)
                                    * rotation;
            go.transform.localScale = new Vector3(size, 1f, size * Mathf.Max(0.1f, stretch));
            go.transform.SetParent(GetRoot(), true);

            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = isWhole ? GetQuadMesh() : GetMesh(skin, uv, Random.Range(0, SplatterVariants));

            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

            if (Plugin.BloodLifetime.Value > 0f)
            {
                Object.Destroy(go, Plugin.BloodLifetime.Value);
            }

            if (!_logged)
            {
                _logged = true;
                Plugin.Print($"[blood] pool spawned: texture={skin.Name} uv=({uv.x:F3},{uv.y:F3},{uv.width:F3},{uv.height:F3}) " +
                             $"shader={material.shader.name} size={size:F2} at {surfacePoint}");
            }
            else
            {
                Plugin.Debug($"[blood] pool at {surfacePoint}, size {size:F2}, texture {skin.Name}");
            }
        }

        private static Transform GetRoot()
        {
            if (_root != null)
            {
                return _root;
            }

            var host = new GameObject("FleshEater_BloodRoot");
            Object.DontDestroyOnLoad(host);
            host.AddComponent<BloodPoolJanitor>();
            _root = host.transform;
            return _root;
        }

        private static BloodSkin ResolveSkin()
        {
            if (BloodAssets.TryGet(out var skin) && skin.Texture != null)
            {
                return skin;
            }

            return new BloodSkin
            {
                Texture = GetProceduralTexture(),
                Uv = new Rect(0f, 0f, 1f, 1f),
                Name = "procedural",
            };
        }

        private static Material GetMaterial(Texture texture)
        {
            if (_material != null)
            {
                if (texture != null && !ReferenceEquals(_materialTexture, texture))
                {
                    // 战局内拿到原版血贴图后整体换掉（共享材质，历史血泊一起换）。
                    _material.mainTexture = texture;
                    if (_material.HasProperty("_Color"))
                    {
                        _material.SetColor("_Color", Plugin.BloodTint.Value);
                    }

                    _materialTexture = texture;
                    Plugin.Debug("[blood] material texture switched to: " + texture.name);
                }

                return _material;
            }

            var shader = FindShader();
            if (shader == null)
            {
                return null;
            }

            // 注意：不要在初始化器里写 color（= _Color）。Unlit/Transparent 这类 shader
            // 没有 _Color，赋值会刷 "property doesn't exist" 错误，所以一律走 HasProperty 判断。
            var material = new Material(shader)
            {
                name = "FleshEater_BloodMaterial",
                mainTexture = texture,
                renderQueue = 3000,
            };

            _materialTexture = texture;

            // lit shader 必须显式声明为透明渲染通道，否则会按不透明绘制。
            material.SetOverrideTag("RenderType", "Transparent");

            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", texture == null
                    ? new Color(0.32f, 0.02f, 0.02f, 1f)
                    : Plugin.BloodTint.Value);
            }

            if (material.HasProperty("_Mode"))
            {
                // Standard / Particles 系列：切到 Transparent（运行时改 _Mode 不会自动配混合
                // 状态，所以下面还要手动写 blend 参数与关键字）。
                material.SetFloat("_Mode", 3f);
            }

            if (material.HasProperty("_SrcBlend"))
            {
                material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
                material.EnableKeyword("_ALPHABLEND_ON");
            }

            if (material.HasProperty("_DstBlend"))
            {
                material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            }

            if (material.HasProperty("_ZWrite"))
            {
                material.SetInt("_ZWrite", 0);
            }

            if (material.HasProperty("_ZTest"))
            {
                material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            }

            if (material.HasProperty("_Cull"))
            {
                material.SetInt("_Cull", (int)CullMode.Off);
            }

            if (material.HasProperty("_Glossiness"))
            {
                material.SetFloat("_Glossiness", 0.75f);
            }

            if (material.HasProperty("_Metallic"))
            {
                material.SetFloat("_Metallic", 0f);
            }

            _material = material;
            return _material;
        }

        private static Shader FindShader()
        {
            // Standard 一定存在（内置管线必带），放首位最稳；Sprites/Default 是无光照透明
            // 混合的兜底，其余是退路。一个都找不到就放弃生成（不崩）。
            var candidates = new[]
            {
                // Sprites/Default 是最稳的一份：内置管线里只要有任何 Sprite/UI 就必须被打包，
                // 自带 ZWrite Off / Cull Off / Queue Transparent / 贴图 alpha 混合，不需要我们再改属性。
                "Sprites/Default",
                "Standard",
                "Particles/Standard Unlit",
                "Unlit/Transparent",
                "Legacy Shaders/Transparent/Diffuse",
                "Legacy Shaders/Diffuse",
            };

            foreach (var name in candidates)
            {
                var shader = Shader.Find(name);
                if (shader != null && shader.isSupported)
                {
                    Plugin.Debug("[blood] shader: " + name);
                    return shader;
                }
            }

            return null;
        }

        /// <summary>
        /// 按 uv 矩形缓存血斑网格：原版血贴图是图集，不同血斑落在图集不同格子上，
        /// 用网格 UV 去取样比运行时裁剪贴图便宜得多（同一种贴图只建一份网格）。
        /// </summary>
        /// <summary>
        /// 决定这一次血泊取贴图的哪一块。
        /// 原版血贴图是图集（Blood_decal_D 一张里塞 6 张血斑），整张铺上去会变成一堆小血斑挤在一起；
        /// Full 只在「贴图本来就是单张血斑」时才对。
        /// </summary>
        private static Rect PickUv(BloodSkin skin)
        {
            var mode = Plugin.BloodUvMode != null ? Plugin.BloodUvMode.Value : "Auto";

            if (mode == "Full")
            {
                return new Rect(0f, 0f, 1f, 1f);
            }

            if (mode == "Random")
            {
                var w = skin.Texture != null ? skin.Texture.width : TextureSize;
                var h = skin.Texture != null ? skin.Texture.height : TextureSize;
                var cols = w >= h * 1.8f ? 3 : 2;
                const int rows = 2;
                var col = Random.Range(0, cols);
                var row = Random.Range(0, rows);
                return new Rect((float)col / cols, (float)row / rows, 1f / cols, 1f / rows);
            }

            return skin.Uv;
        }

        /// <summary>
        /// 方案 A 的网格：一摊溅射血 = 不规则血核 + 若干放射状尖刺 + 一圈飞溅小血滴。
        /// 全部铺在 XZ 平面、法线朝上；UV 按局部位置映射到图集格子，血核铺满格子、尖刺被 clamp 到边缘。
        /// 同一个 (uv, 变体) 只建一次网格，随机变体让每具尸体的血形都不一样。
        /// </summary>
        private static Mesh GetMesh(BloodSkin skin, Rect uv, int variant)
        {
            var width = skin.Texture != null ? skin.Texture.width : TextureSize;
            var height = skin.Texture != null ? skin.Texture.height : TextureSize;

            // 内缩半个纹素，避免图集格子在双线性/mip 采样时吃到隔壁格子的颜色。
            var insetU = 0.5f / Mathf.Max(width, 1);
            var insetV = 0.5f / Mathf.Max(height, 1);
            uv = new Rect(
                uv.x + insetU,
                uv.y + insetV,
                Mathf.Max(uv.width - insetU * 2f, 0.001f),
                Mathf.Max(uv.height - insetV * 2f, 0.001f));

            var key = $"v{variant}:{uv.x:F4}:{uv.y:F4}:{uv.width:F4}:{uv.height:F4}";
            if (Meshes.TryGetValue(key, out var cached) && cached != null)
            {
                return cached;
            }

            var rng = new System.Random(9001 + variant * 977);
            var vertices = new List<Vector3>(256);
            var normals = new List<Vector3>(256);
            var colors = new List<Color32>(256);
            var uvs = new List<Vector2>(256);
            var triangles = new List<int>(512);

            var centerUv = new Vector2(uv.x + uv.width * 0.5f, uv.y + uv.height * 0.5f);

            Vector2 ToUv(Vector3 p)
            {
                var u = Mathf.Clamp01(p.x * 1.15f + 0.5f);
                var v = Mathf.Clamp01(p.z * 1.15f + 0.5f);
                return new Vector2(uv.x + u * uv.width, uv.y + v * uv.height);
            }

            int Add(Vector3 p, Vector2 t)
            {
                vertices.Add(p);
                normals.Add(Vector3.up);
                colors.Add(new Color32(255, 255, 255, 255));
                uvs.Add(t);
                return vertices.Count - 1;
            }

            // 正面必须朝上（从上方看是顺时针），叉积 y<0 就交换后两点。
            void Tri(int a, int b, int c)
            {
                var n = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                if (n.y < 0f)
                {
                    var tmp = b;
                    b = c;
                    c = tmp;
                }

                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
            }

            // 1) 血核：不规则圆（三次平滑，避免边缘出现尖角抖动）
            const int coreSegs = 64;
            var radii = new float[coreSegs];
            for (var i = 0; i < coreSegs; i++)
            {
                radii[i] = 0.32f + (float)rng.NextDouble() * 0.10f;
            }

            for (var pass = 0; pass < 3; pass++)
            {
                for (var i = 0; i < coreSegs; i++)
                {
                    var prev = radii[(i + coreSegs - 1) % coreSegs];
                    var next = radii[(i + 1) % coreSegs];
                    radii[i] = (radii[i] * 2f + prev + next) * 0.25f;
                }
            }

            var coreCenter = Add(Vector3.zero, centerUv);
            var coreRing = new int[coreSegs];
            for (var i = 0; i < coreSegs; i++)
            {
                var a = Mathf.PI * 2f * i / coreSegs;
                var p = new Vector3(Mathf.Cos(a) * radii[i], 0f, Mathf.Sin(a) * radii[i]);
                coreRing[i] = Add(p, ToUv(p));
            }

            for (var i = 0; i < coreSegs; i++)
            {
                Tri(coreCenter, coreRing[i], coreRing[(i + 1) % coreSegs]);
            }

            // 2) 放射状血痕：少而短、根部更宽，看起来像溅上去的一道道而不是均匀的星芒
            var spikes = 5 + rng.Next(0, 5);
            for (var sIdx = 0; sIdx < spikes; sIdx++)
            {
                var a = (float)rng.NextDouble() * Mathf.PI * 2f;
                var half = 0.05f + (float)rng.NextDouble() * 0.07f;
                var len = 0.44f + (float)rng.NextDouble() * 0.34f;

                var p1 = new Vector3(Mathf.Cos(a - half) * 0.30f, 0f, Mathf.Sin(a - half) * 0.30f);
                var p2 = new Vector3(Mathf.Cos(a + half) * 0.30f, 0f, Mathf.Sin(a + half) * 0.30f);
                var tip = new Vector3(Mathf.Cos(a) * len, 0f, Mathf.Sin(a) * len);

                Tri(Add(p1, ToUv(p1)), Add(p2, ToUv(p2)), Add(tip, ToUv(tip)));
            }

            // 3) 飞溅小血滴：独立小圆片，UV 固定在格子中心（那里最浓）
            var drops = 8 + rng.Next(0, 7);
            for (var d = 0; d < drops; d++)
            {
                var a = (float)rng.NextDouble() * Mathf.PI * 2f;
                var dist = 0.34f + (float)rng.NextDouble() * 0.64f;
                var r = 0.012f + (float)rng.NextDouble() * 0.038f;
                var c = new Vector3(Mathf.Cos(a) * dist, 0f, Mathf.Sin(a) * dist);
                var ci = Add(c, centerUv);
                var ring = new int[8];
                for (var k = 0; k < 8; k++)
                {
                    var ang = Mathf.PI * 2f * k / 8f;
                    ring[k] = Add(c + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r), centerUv);
                }

                for (var k = 0; k < 8; k++)
                {
                    Tri(ci, ring[k], ring[(k + 1) % 8]);
                }
            }

            var mesh = new Mesh { name = "FleshEater_Splatter" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();

            Meshes[key] = mesh;
            return mesh;
        }

        /// <summary>
        /// 程序化血斑贴图（burst 版）：一整滩连贯的血 —— 不规则血核轮廓 + 放射尖刺 + 飞溅血滴
        /// + 甩血拉丝，内部带明暗纹理与湿润高光。整张图的 alpha 就是血斑形状，铺到方形 quad
        /// 上即最终血泊。纯代码生成，不依赖任何游戏资源（用户拍板的最终血泊形态）。
        /// </summary>
        private static Texture2D GetProceduralTexture()
        {
            if (_proceduralTexture != null)
            {
                return _proceduralTexture;
            }

            const int S = 1024;
            const int seed = 1251;
            const float twoPi = Mathf.PI * 2f;

            var tex = new Texture2D(S, S, TextureFormat.RGBA32, true)
            {
                name = "FleshEater_BloodBurst",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 8,
            };

            var center = (S - 1) * 0.5f;
            var half = S * 0.5f;
            var invS = 1f / S;

            var rng = new System.Random(seed);

            // 7 根放射尖刺：角度 / 宽度 / 幅度都固定，同一 seed 每次生成一致。
            var spikeAngle = new float[7];
            var spikeWidth = new float[7];
            var spikeAmp = new float[7];
            for (var k = 0; k < 7; k++)
            {
                var a = (float)(((seed * 0.618 + k) * 2.39996) % (2.0 * Mathf.PI));
                if (a < 0f)
                {
                    a += twoPi;
                }

                spikeAngle[k] = a;
                spikeWidth[k] = 0.10f + 0.06f * (((k * 37 + seed) % 7) / 7f);
                spikeAmp[k] = 0.34f + 0.22f * (((k * 13) % 5) / 4f);
            }

            // 角度噪声表：决定血核轮廓半径沿角度方向的起伏。
            var n2 = Noise1d(seed + 2000, 62);
            var n5 = Noise1d(seed + 5000, 83);
            var n11 = Noise1d(seed + 11000, 125);

            // 内部明暗纹理：16/32/64 格 value noise（最近邻采样），去「纯平」。
            float[,] Grid(int cells)
            {
                var g = new float[cells, cells];
                for (var y = 0; y < cells; y++)
                {
                    for (var x = 0; x < cells; x++)
                    {
                        g[y, x] = (float)rng.NextDouble();
                    }
                }

                return g;
            }

            var g16 = Grid(16);
            var g32 = Grid(32);
            var g64 = Grid(64);

            float SampleGrid(float[,] g, int cells, float x, float y)
            {
                var cx = Mathf.Min((int)(x * cells), cells - 1);
                var cy = Mathf.Min((int)(y * cells), cells - 1);
                return g[cy, cx];
            }

            var rf = new float[S * S];
            var gf = new float[S * S];
            var bf = new float[S * S];
            var af = new float[S * S];

            for (var y = 0; y < S; y++)
            {
                var py = y + 0.5f;
                var dy = py - center;
                for (var x = 0; x < S; x++)
                {
                    var px = x + 0.5f;
                    var dx = px - center;
                    var dist = Mathf.Sqrt(dx * dx + dy * dy);
                    var r = dist / half;
                    var theta = Mathf.Atan2(dy, dx);

                    var radius = 0.52f
                                 + 0.22f * (SampleNoise(n2, Wrap01(theta / twoPi)) * 2f - 1f)
                                 + 0.13f * (SampleNoise(n5, Wrap01(theta / twoPi + 0.27f)) * 2f - 1f)
                                 + 0.08f * (SampleNoise(n11, Wrap01(theta / twoPi + 0.55f)) * 2f - 1f);

                    for (var k = 0; k < 7; k++)
                    {
                        var d = Mathf.Abs(theta - spikeAngle[k]);
                        if (d > Mathf.PI)
                        {
                            d = twoPi - d;
                        }

                        radius += spikeAmp[k] * Mathf.Exp(-(d * d) / (spikeWidth[k] * spikeWidth[k]));
                    }

                    var edge = radius - r;
                    var alpha = Mathf.Clamp01(edge / 0.045f);
                    var inner = Mathf.Clamp01(edge / 0.08f);

                    var ux = px * invS;
                    var uy = py * invS;
                    var texVal = 0.5f * (SampleGrid(g16, 16, ux, uy) * 2f - 1f)
                                 + 0.3f * (SampleGrid(g32, 32, ux, uy) * 2f - 1f)
                                 + 0.2f * (SampleGrid(g64, 64, ux, uy) * 2f - 1f);
                    texVal = Mathf.Clamp(texVal, -1f, 1f);
                    var shade = 0.88f + 0.22f * texVal * inner;

                    var idx = y * S + x;
                    rf[idx] = Mathf.Clamp(38f * shade, 6f, 255f);
                    gf[idx] = Mathf.Clamp(7f * shade, 0f, 255f);
                    bf[idx] = Mathf.Clamp(3f * shade, 0f, 255f);
                    af[idx] = alpha;
                }
            }

            // 湿润高光：10 个暗红色亮斑，局部叠加（只在光斑包围盒内循环，避免全图 O(n²)）。
            var rngH = new System.Random(seed * 131);
            for (var h = 0; h < 10; h++)
            {
                var a = (float)(rngH.NextDouble() * twoPi);
                var rr = (float)rngH.NextDouble() * 0.5f * S;
                var hx = center + Mathf.Cos(a) * rr;
                var hy = center + Mathf.Sin(a) * rr;
                var glowR = S * 0.06f;

                var x0 = Mathf.Max(0, (int)Mathf.Floor(hx - glowR));
                var x1 = Mathf.Min(S - 1, (int)Mathf.Ceil(hx + glowR));
                var y0 = Mathf.Max(0, (int)Mathf.Floor(hy - glowR));
                var y1 = Mathf.Min(S - 1, (int)Mathf.Ceil(hy + glowR));

                for (var y = y0; y <= y1; y++)
                {
                    var ddy = y + 0.5f - hy;
                    for (var x = x0; x <= x1; x++)
                    {
                        var ddx = x + 0.5f - hx;
                        var d = Mathf.Sqrt(ddx * ddx + ddy * ddy) / glowR;
                        var gl = Mathf.Exp(-(d * d)) * 0.30f;
                        var idx = y * S + x;
                        rf[idx] += gl * 40f;
                        gf[idx] += gl * 9f;
                        bf[idx] += gl * 5f;
                    }
                }
            }

            // 飞溅血滴 + 甩血拉丝：额外 alpha，局部 splat 累加。
            var ef = new float[S * S];

            void Splat(float cx, float cy, float rad, float gain)
            {
                var x0 = Mathf.Max(0, (int)Mathf.Floor(cx - rad - 1));
                var x1 = Mathf.Min(S - 1, (int)Mathf.Ceil(cx + rad + 2));
                var y0 = Mathf.Max(0, (int)Mathf.Floor(cy - rad - 1));
                var y1 = Mathf.Min(S - 1, (int)Mathf.Ceil(cy + rad + 2));

                for (var y = y0; y <= y1; y++)
                {
                    var ddy = y + 0.5f - cy;
                    for (var x = x0; x <= x1; x++)
                    {
                        var ddx = x + 0.5f - cx;
                        var d = Mathf.Sqrt(ddx * ddx + ddy * ddy);
                        if (d < rad)
                        {
                            ef[y * S + x] += Mathf.Clamp01(1f - d / rad) * gain;
                        }
                    }
                }
            }

            var rngD = new System.Random(seed * 57);
            for (var i = 0; i < 40; i++)
            {
                var a = (float)(rngD.NextDouble() * twoPi);
                var rr = (0.55f + (float)rngD.NextDouble() * 0.85f) * half;
                var rad = 1f + (float)rngD.NextDouble() * 5f;
                Splat(center + Mathf.Cos(a) * rr, center + Mathf.Sin(a) * rr, rad, 1f);
            }

            for (var k = 0; k < 6; k++)
            {
                var a = (float)((seed * 0.37f + k * 0.9f) % twoPi);
                var w0 = 2f + ((k * 11) % 4);
                var steps = (int)(S * 0.5f);
                for (var s = 0; s < steps; s++)
                {
                    var rr = (0.55f + s / (float)S) * half;
                    if (rr > S * 0.95f)
                    {
                        break;
                    }

                    var rad = w0 * (1f - s / (S * 0.5f)) + 0.5f;
                    if (rad < 0.6f)
                    {
                        break;
                    }

                    Splat(center + Mathf.Cos(a) * rr, center + Mathf.Sin(a) * rr, rad, 0.8f);
                }
            }

            var pixels = new Color32[S * S];
            for (var i = 0; i < S * S; i++)
            {
                var total = Mathf.Clamp01(af[i] + ef[i] * 0.9f);
                byte a8 = total > 0.02f ? (byte)(total * 255f) : (byte)0;
                pixels[i] = new Color32(
                    (byte)Mathf.Clamp(rf[i], 0f, 255f),
                    (byte)Mathf.Clamp(gf[i], 0f, 255f),
                    (byte)Mathf.Clamp(bf[i], 0f, 255f),
                    a8);
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, false);
            _proceduralTexture = tex;
            return _proceduralTexture;
        }

        private static float[] Noise1d(int seed, int n)
        {
            var rng = new System.Random(seed);
            var g = new float[n + 1];
            for (var i = 0; i < n; i++)
            {
                g[i] = (float)rng.NextDouble();
            }

            g[n] = g[0];
            return g;
        }

        private static float SampleNoise(float[] g, float u)
        {
            var n = g.Length - 1;
            var x = u * n;
            var i = (int)Mathf.Floor(x) % n;
            if (i < 0)
            {
                i += n;
            }

            var j = (i + 1) % n;
            var f = x - Mathf.Floor(x);
            f = f * f * (3f - 2f * f);
            return g[i] * (1f - f) + g[j] * f;
        }

        private static float Wrap01(float v)
        {
            v = v % 1f;
            return v < 0f ? v + 1f : v;
        }

        /// <summary>
        /// 方形 quad（2 三角形），UV 0-1、法线朝上。程序化 / 内嵌血斑贴图是「整张图 = 一滩血」，
        /// 用这个 quad 铺整图，血斑轮廓完全由贴图 alpha 决定，不再套血核网格。
        /// </summary>
        private static Mesh GetQuadMesh()
        {
            if (_quadMesh != null)
            {
                return _quadMesh;
            }

            var mesh = new Mesh { name = "FleshEater_BloodQuad" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(0.5f, 0f, -0.5f),
                new Vector3(-0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, 0.5f),
            };
            mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
            };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateBounds();
            _quadMesh = mesh;
            return _quadMesh;
        }
    }
}
