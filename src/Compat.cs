using System;
using System.Linq;
using System.Reflection;
using EFT;
using EFT.HealthSystem;
using EFT.Interactive;
using EFT.UI;
using HarmonyLib;
using UnityEngine;

namespace FleshEater
{
    /// <summary>
    /// 启动时把 mod 真正依赖的 EFT / SPT 客户端 API 挨个点一遍，把结果写进日志。
    ///
    /// 为什么需要它（跟主人 PEAK 系列 mod 里 <c>EftCompat</c> / <c>ApiCompat</c> 一个思路）：
    /// 客户端这边靠的全是 <c>Assembly-CSharp.dll</c> 里的私有类型与私有字段，它们只随
    /// EFT build 变，不随 SPT 版本变。缺东西的时候如果什么都不说，表现就是
    /// 「mod 装了但按了没反应」——最难查的那种。
    ///
    /// 探测只读反射，绝不调用业务逻辑、绝不抛异常、绝不阻断加载：
    /// 能跑的功能照跑，跑不了的降级并在日志里写清楚缺什么。
    /// </summary>
    internal static class Compat
    {
        private const BindingFlags Any =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        /// <summary>能不能往尸体交互列表里加动作（缺这个等于 mod 不存在）。</summary>
        internal static bool CanInteract = true;

        /// <summary>能不能记录尸体是哪一类 AI（缺了按阵营兜底，数值会粗一点）。</summary>
        internal static bool CanClassify = true;

        /// <summary>能不能改能量/水分（缺了等于白吃）。</summary>
        internal static bool CanRestore = true;

        /// <summary>能不能把尸体从世界里清掉（缺了剩一具尸体，但不影响回能量）。</summary>
        internal static bool CanRemoveCorpse = true;

        /// <summary>能不能借战局 HUD 的进度条（缺了退回自建条）。</summary>
        internal static bool CanShowProgress = true;

        /// <summary>能不能放血泊（缺了就没有血）。</summary>
        internal static bool CanSpawnBlood = true;

        /// <summary>能不能出声（缺了就安静）。</summary>
        internal static bool CanPlaySound = true;

        internal static string GameBuild = "unknown";

        internal static string SptBuild = "unknown";

        private static bool _ran;

        internal static void Run()
        {
            if (_ran)
            {
                return;
            }

            _ran = true;

            try
            {
                GameBuild = SafeGameVersion();
                SptBuild = SafeSptVersion();

                // ── 互动注入 ────────────────────────────────────────────────
                var getActions = AccessTools.Method(
                    typeof(InteractionContextHelper),
                    "GetAvailableActions",
                    new[] { typeof(GamePlayerOwner), typeof(LootItem) });
                var hasState = HasMember(typeof(AvailableInteractionState), "Actions");
                var hasAction = HasMember(typeof(InteractionAction), "Name") && HasMember(typeof(InteractionAction), "Action");
                CanInteract = getActions != null && hasState && hasAction;

                // ── 尸体分类 ────────────────────────────────────────────────
                var playerCorpse = AccessTools.Method(typeof(Player), "CreateCorpse", Type.EmptyTypes);
                var settingsRole = AccessTools.Field(typeof(ProfileSettings), "Role")
                                   ?? (MemberInfo)AccessTools.Property(typeof(ProfileSettings), "Role");
                CanClassify = (playerCorpse != null || FindType("ObservedPlayerHealthController") != null)
                              && settingsRole != null;

                // ── 能量/水分 ───────────────────────────────────────────────
                var energy = AccessTools.Method(typeof(ActiveHealthController), "ChangeEnergy", new[] { typeof(float) });
                var hydration = AccessTools.Method(typeof(ActiveHealthController), "ChangeHydration", new[] { typeof(float) });
                CanRestore = energy != null && hydration != null;

                // ── 尸体清理 ────────────────────────────────────────────────
                var destroyLoot = AccessTools.Method(typeof(GameWorld), "DestroyLoot", new[] { typeof(IKillable) });
                CanRemoveCorpse = destroyLoot != null;

                // ── 进度条 ──────────────────────────────────────────────────
                var panelField = AccessTools.Field(typeof(GameUI), "EventStatePanel");
                var panelType = FindType("EFT.UI.EventStatePanel");
                var startAction = panelType == null ? null : AccessTools.Method(panelType, "StartAction", new[] { typeof(string), typeof(float) });
                CanShowProgress = panelField != null && startAction != null
                                  && (panelType == null || (AccessTools.Field(panelType, "_label") != null
                                                            && AccessTools.Field(panelType, "_actionImage") != null));

                // ── 血泊 / 音效 ─────────────────────────────────────────────
                // 注意：AudioClip.Create 有三个重载，用 GetMethod(name, flags) 会抛
                // AmbiguousMatchException，之前整个探测就是在这里炸掉的（日志里
                // [compat] probe threw (harmless): Ambiguous match found.），
                // 于是后面的日志一行都没打出来。改成按名字扫一遍重载。
                CanSpawnBlood = SafeBool(() => Shader.Find("Sprites/Default") != null || Shader.Find("Standard") != null, true);
                CanPlaySound = SafeBool(() => typeof(AudioClip).GetMethods(Any).Any(m => m.Name == "Create"), true);

                Log();
            }
            catch (Exception ex)
            {
                // 探测自己炸了也不能连累加载。
                Plugin.Print("[compat] probe threw (harmless): " + ex.Message);
            }
        }

        private static void Log()
        {
            Plugin.Print("[compat] ===== FleshEater API probe =====");
            Plugin.Print("[compat] game build   : " + GameBuild + " / spt client: " + SptBuild);
            Plugin.Print("[compat] interact     : " + F(CanInteract));
            Plugin.Print("[compat] classify     : " + F(CanClassify));
            Plugin.Print("[compat] restore      : " + F(CanRestore));
            Plugin.Print("[compat] corpse-away  : " + F(CanRemoveCorpse));
            Plugin.Print("[compat] progress-bar : " + F(CanShowProgress));
            Plugin.Print("[compat] blood        : " + F(CanSpawnBlood));
            Plugin.Print("[compat] sound        : " + F(CanPlaySound));

            if (!CanInteract)
            {
                Plugin.Print("[compat] FATAL: InteractionContextHelper.GetAvailableActions(GamePlayerOwner, LootItem) not found; "
                             + "the Eat option will not appear. This EFT build differs from the one this mod was written against; please report the build line above.");
            }

            if (!CanRestore)
            {
                Plugin.Print("[compat] WARN: ActiveHealthController.ChangeEnergy/ChangeHydration not found; eating will not restore anything.");
            }

            if (!CanRemoveCorpse)
            {
                Plugin.Print("[compat] WARN: GameWorld.DestroyLoot(IKillable) not found; corpses will not disappear after eating.");
            }

            if (!CanShowProgress)
            {
                Plugin.Print("[compat] progress bar degraded: EventStatePanel.StartAction unavailable, using the built-in bar.");
            }

            if (!CanClassify)
            {
                Plugin.Print("[compat] tier degraded: no AI role available, settling by side (Usec/Bear = PMC, others = Scav).");
            }
        }

        private static string F(bool ok)
        {
            return ok ? "ok" : "MISSING";
        }

        private static bool SafeBool(Func<bool> probe, bool fallback)
        {
            try
            {
                return probe();
            }
            catch
            {
                return fallback;
            }
        }

        private static bool HasMember(Type type, string name)
        {
            return type != null && (type.GetField(name, Any) != null || type.GetProperty(name, Any) != null);
        }

        /// <summary>按全名找类型，找不到再按短名扫一遍已加载程序集（容忍命名空间搬家）。</summary>
        internal static Type FindType(string name)
        {
            try
            {
                var direct = AccessTools.TypeByName(name);
                if (direct != null)
                {
                    return direct;
                }

                var shortName = name.Substring(name.LastIndexOf('.') + 1);
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type[] types;
                    try
                    {
                        types = assembly.GetTypes();
                    }
                    catch
                    {
                        continue;
                    }

                    var hit = types.FirstOrDefault(t => string.Equals(t.Name, shortName, StringComparison.Ordinal));
                    if (hit != null)
                    {
                        return hit;
                    }
                }
            }
            catch
            {
                // 忽略
            }

            return null;
        }

        private static string SafeGameVersion()
        {
            try
            {
                return Application.version + " (" + Application.unityVersion + ")";
            }
            catch
            {
                return "unknown";
            }
        }

        /// <summary>
        /// 客户端 SPT 版本：优先读插件目录里 spt-core.dll 的文件版本，读不到就写 unknown。
        /// （服务端版本号客户端拿不到，这里只是给排查提供一个大致坐标。）
        /// </summary>
        private static string SafeSptVersion()
        {
            try
            {
                var dir = System.IO.Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
                var root = dir;
                for (var i = 0; i < 4 && root != null; i++)
                {
                    var candidate = System.IO.Path.Combine(root, "spt", "spt-core.dll");
                    if (System.IO.File.Exists(candidate))
                    {
                        var name = AssemblyName.GetAssemblyName(candidate);
                        return name.Version == null ? "unknown" : name.Version.ToString();
                    }

                    root = System.IO.Path.GetDirectoryName(root);
                }
            }
            catch
            {
                // 忽略
            }

            return "unknown";
        }
    }
}
