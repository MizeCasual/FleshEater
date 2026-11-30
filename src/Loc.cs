using System.Collections.Generic;
using UnityEngine;

namespace FleshEater
{
    internal enum UiLang
    {
        Chinese,
        English,
    }

    /// <summary>
    /// 文案字典。所有会出现在界面上、配置页里、日志里的字符串都从这里取，方便别人翻译。
    /// 新增语言只需要往 Tables 里加一份 Dictionary，再加一个 UiLang 成员。
    /// </summary>
    internal static class Loc
    {
        private static readonly Dictionary<string, string> Chinese = new Dictionary<string, string>
        {
            // 互动按钮
            ["action.eat.hold"] = "食尸（长按）",
            ["action.eat.tap"] = "食尸",
            ["action.eat.plain"] = "食尸",

            // 进度条
            ["hud.eat"] = "食尸 {0:F1}s",

            // 日志
            ["log.start.hold"] = "[eat] 开始进食：按住交互键 {0:F1} 秒。",
            ["log.start.tap"] = "[eat] 开始进食：{0:F1} 秒后完成。",
            ["log.done"] = "[eat] 完成：{0}，能量 +{1}，水分 +{2}。",
            ["log.cancel.hold"] = "[eat] 中断：松开了交互键，尸体保留。",
            ["log.cancel.move"] = "[eat] 中断：离尸体太远，尸体保留。",
            ["log.cancel.dead"] = "[eat] 中断：你死了。",
            ["log.cancel.escape"] = "[eat] 中断：按下了 Esc，尸体保留。",
            ["log.cancel.gone"] = "[eat] 中断：尸体不见了。",
            ["log.cancel.swap"] = "[eat] 中断：手上的动作被游戏接管了。",

            // 结算档位名（打印用）
            ["tier.scav"] = "Scav",
            ["tier.pmc"] = "PMC",
            ["tier.boss"] = "Boss",

            // 配置页描述
            ["cfg.enabled"] = "总开关。",
            ["cfg.actionlabel"] = "互动按钮显示文本。留空就按语言字典取（中文「食尸（长按）」/ 英文 Eat (hold)）；字体缺字时可以填英文，例如 Devour。",
            ["cfg.eatseconds"] = "食尸硬直时长（秒）。需要按住交互键整整这么久才算吃完。",
            ["cfg.maxdistance"] = "进食过程中允许的最大移动距离（米），超出即中断。",
            ["cfg.zombie"] = "是否允许食用「丧尸尸体」（IsZombieCorpse）。默认关闭，保持与搜刮一致。",
            ["cfg.cancel"] = "允许按 Esc 主动取消（尸体保留、无收益）。",
            ["cfg.requirehold"] = "按住式引导：必须一直按住交互键，松手即中断。关掉则按一下自动吃完（仍然显示进度条）。",
            ["cfg.preferfirst"] = "把「食尸」排到互动列表第一位（按交互键直接吃）。默认关闭：尸体还有东西可搜时交互键仍优先搜刮，想吃要用滚轮切到「食尸」；搜空后「食尸」自动成为唯一可选项。",
            ["cfg.scavenergy"] = "吃掉 Scav 尸体回复的能量。",
            ["cfg.scavhydration"] = "吃掉 Scav 尸体回复的水分。",
            ["cfg.pmcenergy"] = "吃掉 PMC 尸体回复的能量。",
            ["cfg.pmchydration"] = "吃掉 PMC 尸体回复的水分。",
            ["cfg.bossenergy"] = "吃掉 Boss 尸体回复的能量。",
            ["cfg.bosshydration"] = "吃掉 Boss 尸体回复的水分。",
            ["cfg.bloodscale"] = "血泊尺寸倍率。",
            ["cfg.bloodlifetime"] = "血泊存活秒数，0 表示整局保留。",
            ["cfg.usetexture"] = "优先用游戏本体的血贴图来画血泊；拿不到时退回内置程序化血斑。",
            ["cfg.texturename"] = "强制指定血贴图资源名（留空 = 自动挑选）。配合 VerboseLog 看日志里的候选列表。",
            ["cfg.tint"] = "血泊颜色乘算，默认白色表示不改色。",
            ["cfg.uvmode"] = "血贴图取 UV 的方式。Auto = 从原版血贴图的 alpha 里自动找一整块血斑；Random = 从图集网格里随机切一格（每次暴血都不一样，最省事）；Full = 整张图直接铺。",
            ["cfg.hudmode"] = "进食进度条来源。Native = 直接用游戏战局 HUD 上的 EventStatePanel（和修发电机/放东西那条一模一样，推荐）；Self = 自建简易 UGUI 条。Native 拿不到时自动退化到 Self。",
            ["cfg.juice"] = "爽感包：吃完瞬间喷血粒子 + 镜头震动 + 屏幕红晕 + 咀嚼渐强渐快。关掉只保留原来的血泊和固定节奏咀嚼。",
            ["cfg.notexture"] = "排查用：血泊不使用任何贴图，纯色深红多边形。这个能看见但带贴图的看不见 → 贴图/UV 问题；两个都看不见 → 网格或 shader 的问题。",
            ["cfg.verbose"] = "输出详细调试日志。",
        };

        private static readonly Dictionary<string, string> English = new Dictionary<string, string>
        {
            ["action.eat.hold"] = "Eat (hold)",
            ["action.eat.tap"] = "Eat",
            ["action.eat.plain"] = "Eat",

            ["hud.eat"] = "EATING {0:F1}s",

            ["log.start.hold"] = "[eat] started: hold the interact key for {0:F1}s.",
            ["log.start.tap"] = "[eat] started: done in {0:F1}s.",
            ["log.done"] = "[eat] done: {0}, energy +{1}, hydration +{2}.",
            ["log.cancel.hold"] = "[eat] cancelled: interact key released, corpse kept.",
            ["log.cancel.move"] = "[eat] cancelled: too far from the corpse, corpse kept.",
            ["log.cancel.dead"] = "[eat] cancelled: you died.",
            ["log.cancel.escape"] = "[eat] cancelled: Escape pressed, corpse kept.",
            ["log.cancel.gone"] = "[eat] cancelled: corpse is gone.",
            ["log.cancel.swap"] = "[eat] cancelled: the game took over the action.",

            ["tier.scav"] = "Scav",
            ["tier.pmc"] = "PMC",
            ["tier.boss"] = "Boss",

            ["cfg.enabled"] = "Master switch.",
            ["cfg.actionlabel"] = "Text shown on the interaction button. Leave empty to use the language table (\"食尸（长按）\" in Chinese, \"Eat (hold)\" in English). Set an English word such as Devour if your font lacks the glyphs.",
            ["cfg.eatseconds"] = "How long the eat action takes, in seconds. The interact key must be held for the whole duration.",
            ["cfg.maxdistance"] = "Maximum distance in metres you may move while eating; beyond it the action is cancelled.",
            ["cfg.zombie"] = "Allow eating zombie corpses (IsZombieCorpse). Off by default, matching looting behaviour.",
            ["cfg.cancel"] = "Allow cancelling with Escape (corpse kept, no benefit).",
            ["cfg.requirehold"] = "Hold-to-channel: the interact key must stay held, releasing cancels. Turn off for tap-once auto-complete (progress bar still shown).",
            ["cfg.preferfirst"] = "Put \"Eat\" first in the interaction list so the interact key eats right away. Off by default: while the corpse still has loot the key loots first; scroll to \"Eat\" if you want it now. Once the corpse is empty, \"Eat\" becomes the only option and is selected automatically.",
            ["cfg.scavenergy"] = "Energy restored by eating a Scav corpse.",
            ["cfg.scavhydration"] = "Hydration restored by eating a Scav corpse.",
            ["cfg.pmcenergy"] = "Energy restored by eating a PMC corpse.",
            ["cfg.pmchydration"] = "Hydration restored by eating a PMC corpse.",
            ["cfg.bossenergy"] = "Energy restored by eating a boss corpse.",
            ["cfg.bosshydration"] = "Hydration restored by eating a boss corpse.",
            ["cfg.bloodscale"] = "Blood pool size multiplier.",
            ["cfg.bloodlifetime"] = "Seconds the blood pool stays alive; 0 keeps it for the whole raid.",
            ["cfg.usetexture"] = "Prefer the game's own blood decal textures for the pool; falls back to the built-in procedural splat when unavailable.",
            ["cfg.texturename"] = "Force a specific blood texture by resource name (empty = pick automatically). Use VerboseLog to see the candidate list.",
            ["cfg.tint"] = "Colour multiplier for the blood pool; white means no change.",
            ["cfg.uvmode"] = "How the UV rect is taken from the blood texture. Auto = find one complete blood blob from its alpha; Random = pick a random cell from the atlas grid (different every time, simplest); Full = spread the whole texture.",
            ["cfg.hudmode"] = "Source of the eating progress bar. Native = reuse the raid HUD EventStatePanel (the very same one used for repairing the generator and planting items; recommended). Self = built-in simple UGUI bar. Falls back to Self when Native is unavailable.",
            ["cfg.juice"] = "Juice pack: blood spray particles, camera shake, screen red flash and an accelerating chew rhythm on completion. Turn off to keep only the blood pool and a fixed chew rhythm.",
            ["cfg.notexture"] = "Diagnostics: draw the pool as a flat dark red polygon with no texture. Visible without texture but invisible with it means a texture/UV problem; invisible either way means a mesh or shader problem.",
            ["cfg.verbose"] = "Print verbose debug logs.",
        };

        private static readonly Dictionary<UiLang, Dictionary<string, string>> Tables =
            new Dictionary<UiLang, Dictionary<string, string>>
            {
                [UiLang.Chinese] = Chinese,
                [UiLang.English] = English,
            };

        internal static UiLang Lang { get; private set; } = UiLang.Chinese;

        /// <summary>按配置（Auto/Chinese/English）决定语言；Auto 跟系统语言走。</summary>
        internal static void Init()
        {
            var mode = Plugin.Language != null ? (Plugin.Language.Value ?? "Auto").Trim() : "Auto";

            switch (mode.ToLowerInvariant())
            {
                case "chinese":
                case "zh":
                case "cn":
                case "zh-cn":
                case "zh-tw":
                    Lang = UiLang.Chinese;
                    break;
                case "english":
                case "en":
                case "en-us":
                case "en-gb":
                    Lang = UiLang.English;
                    break;
                default:
                    Lang = DetectSystem();
                    break;
            }
        }

        private static UiLang DetectSystem()
        {
            switch (Application.systemLanguage)
            {
                case SystemLanguage.Chinese:
                case SystemLanguage.ChineseSimplified:
                case SystemLanguage.ChineseTraditional:
                    return UiLang.Chinese;
                default:
                    return UiLang.English;
            }
        }

        internal static string Get(string key)
        {
            if (Tables.TryGetValue(Lang, out var table) && table.TryGetValue(key, out var text))
            {
                return text;
            }

            // 缺词时退回中文表，再缺就原样返回 key（宁可显示 key 也不要空字符串）。
            return Chinese.TryGetValue(key, out var fallback) ? fallback : key;
        }

        internal static string Format(string key, params object[] args)
        {
            var pattern = Get(key);
            try
            {
                return string.Format(pattern, args);
            }
            catch
            {
                return pattern;
            }
        }
    }
}
