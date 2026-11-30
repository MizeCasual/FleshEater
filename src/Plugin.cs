using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace FleshEater
{
    /// <summary>
    /// 食尸 Mod v1.0 —— 在尸体上额外提供「食尸」互动。
    /// 核心链路：互动注入 -> 锁动作硬直 -> 按 AI 标签结算能量/水分 -> 销毁尸体 -> 原地留血泊。
    /// </summary>
    // Forge 规则：插件显示名必须是「用户名-Mod名」，只允许字母、数字和单个连字符。
    [BepInPlugin(Guid, "Casual-FleshEater", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.casual.flesheater";
        public const string Version = "1.0.0";

        internal static ManualLogSource Log;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> ActionLabel;
        internal static ConfigEntry<string> Language;
        internal static ConfigEntry<float> EatSeconds;
        internal static ConfigEntry<float> MaxDistance;
        internal static ConfigEntry<bool> AllowZombieCorpse;
        internal static ConfigEntry<bool> AllowManualCancel;
        internal static ConfigEntry<bool> RequireHold;
        internal static ConfigEntry<bool> PreferEatFirst;

        internal static ConfigEntry<float> ScavEnergy;
        internal static ConfigEntry<float> ScavHydration;
        internal static ConfigEntry<float> PmcEnergy;
        internal static ConfigEntry<float> PmcHydration;
        internal static ConfigEntry<float> BossEnergy;
        internal static ConfigEntry<float> BossHydration;

        internal static ConfigEntry<float> BloodScale;
        internal static ConfigEntry<float> BloodLifetime;
        internal static ConfigEntry<bool> UseGameBloodTexture;
        internal static ConfigEntry<string> BloodTextureName;
        internal static ConfigEntry<Color> BloodTint;
        internal static ConfigEntry<string> HudMode;
        internal static ConfigEntry<string> BloodUvMode;
        internal static ConfigEntry<bool> Juice;
        internal static ConfigEntry<bool> BloodNoTexture;
        internal static ConfigEntry<bool> VerboseLog;

        private void Awake()
        {
            Log = Logger;

            Enabled = Config.Bind("1.General", "Enabled", true, "总开关。");
            Language = Config.Bind("1.General", "Language", "Auto",
                new ConfigDescription("界面语言。Auto = 跟随系统语言（中文系统用中文，其它用英文）；Chinese / English 强制指定。",
                    new AcceptableValueList<string>("Auto", "Chinese", "English")));

            ActionLabel = Config.Bind("1.General", "ActionLabel", "",
                "互动按钮显示文本。若字体缺字可改成英文，例如 Devour。");
            EatSeconds = Config.Bind("1.General", "EatSeconds", 6f,
                new ConfigDescription("食尸硬直时长（秒）。需要按住交互键整整这么久才算吃完。", new AcceptableValueRange<float>(1f, 30f)));
            MaxDistance = Config.Bind("1.General", "MaxDistance", 2.5f,
                new ConfigDescription("进食过程中允许的最大移动距离（米），超出即中断。", new AcceptableValueRange<float>(0.5f, 10f)));
            AllowZombieCorpse = Config.Bind("1.General", "AllowZombieCorpse", false,
                "是否允许食用「丧尸尸体」（IsZombieCorpse）。默认关闭，保持与搜刮一致。");
            AllowManualCancel = Config.Bind("1.General", "AllowManualCancel", true,
                "允许按 Esc 主动取消（尸体保留、无收益）。");
            RequireHold = Config.Bind("1.General", "RequireHold", true,
                "按住式引导：必须一直按住交互键，松手即中断。关掉则按一下自动吃完（仍然显示进度条）。");
            PreferEatFirst = Config.Bind("1.General", "PreferEatFirst", false,
                "把「食尸」排到互动列表第一位（按交互键直接吃）。默认关闭：尸体还有东西可搜时，交互键仍然优先搜刮，"
                + "想吃要用滚轮切到「食尸」；尸体搜空后「食尸」会自动成为唯一可选项。");

            ScavEnergy = Config.Bind("2.Balance", "ScavEnergy", 30f, "吃掉 Scav 尸体回复的能量。");
            ScavHydration = Config.Bind("2.Balance", "ScavHydration", 15f, "吃掉 Scav 尸体回复的水分。");
            PmcEnergy = Config.Bind("2.Balance", "PmcEnergy", 40f, "吃掉 PMC 尸体回复的能量。");
            PmcHydration = Config.Bind("2.Balance", "PmcHydration", 25f, "吃掉 PMC 尸体回复的水分。");
            BossEnergy = Config.Bind("2.Balance", "BossEnergy", 50f, "吃掉 Boss 尸体回复的能量。");
            BossHydration = Config.Bind("2.Balance", "BossHydration", 40f, "吃掉 Boss 尸体回复的水分。");

            BloodScale = Config.Bind("3.Visual", "BloodScale", 1f,
                new ConfigDescription("血泊尺寸倍率。", new AcceptableValueRange<float>(0.2f, 4f)));
            BloodLifetime = Config.Bind("3.Visual", "BloodLifetime", 0f,
                new ConfigDescription("血泊存活秒数，0 表示整局保留。", new AcceptableValueRange<float>(0f, 3600f)));
            UseGameBloodTexture = Config.Bind("3.Visual", "UseGameBloodTexture", true,
                "优先用游戏本体的血贴图来画血泊；拿不到时退回内置程序化血斑。");
            BloodTextureName = Config.Bind("3.Visual", "BloodTextureName", "",
                "强制指定血贴图资源名（留空=自动挑选）。配合 VerboseLog 看日志里的候选列表。");
            BloodTint = Config.Bind("3.Visual", "BloodTint", Color.white,
                "血泊颜色乘算，默认白色表示不改色。");

            BloodUvMode = Config.Bind("3.Visual", "BloodUvMode", "Auto",
                new ConfigDescription(
                    "血贴图取 UV 的方式。Auto = 从原版血贴图的 alpha 里自动找一整块血斑；" +
                    "Random = 从图集网格里随机切一格（每次暴血都不一样，最省事）；Full = 整张图直接铺。",
                    new AcceptableValueList<string>("Auto", "Random", "Full")));

            HudMode = Config.Bind("3.Visual", "HudMode", "Native",
                new ConfigDescription(
                    "进食进度条来源。Native = 直接用游戏战局 HUD 上的 EventStatePanel（和修发电机/放东西那条一模一样，推荐）；" +
                    "Self = 自建简易 UGUI 条。Native 拿不到时自动退化到 Self。",
                    new AcceptableValueList<string>("Native", "Self")));

            Juice = Config.Bind("3.Visual", "Juice", true,
                "爽感包：吃完瞬间喷血粒子 + 镜头震动 + 屏幕红晕 + 咀嚼渐强渐快。关掉只保留原来的血泊和固定节奏咀嚼。");

            BloodNoTexture = Config.Bind("4.Debug", "BloodNoTexture", false,
                "排查用：血泊不使用任何贴图，纯色深红多边形。若这个能看见、带贴图的看不见，说明是贴图/UV 的问题；两个都看不见，说明是网格或 shader 的问题。");

            VerboseLog = Config.Bind("4.Debug", "VerboseLog", false, "输出详细调试日志。");

            // 文案字典要在打补丁之前初始化：互动按钮的文字是从这里取的。
            Loc.Init();

            // 先探一遍这个 EFT build 到底有哪些 API（只读反射，绝不阻断加载）。
            Compat.Run();

            var harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Plugin).Assembly);

            // 常驻的进食执行器 + 换局 watcher：负责在换局时清掉可能残留的输入锁 / 旋转委托。
            EatRunner.EnsureHost();

            // 预生成血泊共享资源（网格/贴图/材质），避免第一次进食完成时卡帧。
            BloodPool.Prewarm();

            Log.LogInfo($"FleshEater {Version} 已加载：互动注入 + 尸体标签映射 + 血泊生成。");
        }

        /// <summary>
        /// 互动按钮上显示的文字。ActionLabel 留空时按语言字典取（中文「食尸（长按）」/ 英文「Eat (hold)」），
        /// 填了就一律用填的，方便玩家自己改。
        /// </summary>
        internal static string ActionText
        {
            get
            {
                var custom = ActionLabel != null ? (ActionLabel.Value ?? string.Empty).Trim() : string.Empty;
                if (custom.Length > 0)
                {
                    return custom;
                }

                var hold = RequireHold == null || RequireHold.Value;
                return Loc.Get(hold ? "action.eat.hold" : "action.eat.tap");
            }
        }

        internal static void Debug(string msg)
        {
            if (VerboseLog != null && VerboseLog.Value && Log != null)
            {
                Log.LogDebug(msg);
            }
        }

        internal static void Print(string msg)
        {
            if (Log != null)
            {
                Log.LogInfo(msg);
            }
        }
    }
}
