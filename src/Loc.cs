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
    /// 文案字典：所有会出现在界面上/日志里的字符串都从这里取，方便别人翻译。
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
                    Lang = UiLang.Chinese;
                    break;
                case "english":
                case "en":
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
