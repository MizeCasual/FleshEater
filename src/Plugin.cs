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
        public const string Version = "1.0.1";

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

            // 语言必须先定：下面所有配置描述都从字典取。
            Language = Config.Bind("1.General", "Language", "Auto",
                new ConfigDescription(
                    "界面语言 / UI language. Auto = follow the system language (Chinese systems get Chinese, everything else gets English). " +
                    "Chinese / English force one.\n" +
                    "Auto = 跟随系统语言（中文系统用中文，其它用英文）；Chinese / English 强制指定。",
                    new AcceptableValueList<string>("Auto", "Chinese", "English")));

            Loc.Init();

            Enabled = Config.Bind("1.General", "Enabled", true, Loc.Get("cfg.enabled"));
            ActionLabel = Config.Bind("1.General", "ActionLabel", "", Loc.Get("cfg.actionlabel"));
            EatSeconds = Config.Bind("1.General", "EatSeconds", 6f,
                new ConfigDescription(Loc.Get("cfg.eatseconds"), new AcceptableValueRange<float>(1f, 30f)));
            MaxDistance = Config.Bind("1.General", "MaxDistance", 2.5f,
                new ConfigDescription(Loc.Get("cfg.maxdistance"), new AcceptableValueRange<float>(0.5f, 10f)));
            AllowZombieCorpse = Config.Bind("1.General", "AllowZombieCorpse", false, Loc.Get("cfg.zombie"));
            AllowManualCancel = Config.Bind("1.General", "AllowManualCancel", true, Loc.Get("cfg.cancel"));
            RequireHold = Config.Bind("1.General", "RequireHold", true, Loc.Get("cfg.requirehold"));
            PreferEatFirst = Config.Bind("1.General", "PreferEatFirst", false, Loc.Get("cfg.preferfirst"));

            ScavEnergy = Config.Bind("2.Balance", "ScavEnergy", 30f, Loc.Get("cfg.scavenergy"));
            ScavHydration = Config.Bind("2.Balance", "ScavHydration", 15f, Loc.Get("cfg.scavhydration"));
            PmcEnergy = Config.Bind("2.Balance", "PmcEnergy", 40f, Loc.Get("cfg.pmcenergy"));
            PmcHydration = Config.Bind("2.Balance", "PmcHydration", 25f, Loc.Get("cfg.pmchydration"));
            BossEnergy = Config.Bind("2.Balance", "BossEnergy", 50f, Loc.Get("cfg.bossenergy"));
            BossHydration = Config.Bind("2.Balance", "BossHydration", 40f, Loc.Get("cfg.bosshydration"));

            BloodScale = Config.Bind("3.Visual", "BloodScale", 1f,
                new ConfigDescription(Loc.Get("cfg.bloodscale"), new AcceptableValueRange<float>(0.2f, 4f)));
            BloodLifetime = Config.Bind("3.Visual", "BloodLifetime", 0f,
                new ConfigDescription(Loc.Get("cfg.bloodlifetime"), new AcceptableValueRange<float>(0f, 3600f)));
            UseGameBloodTexture = Config.Bind("3.Visual", "UseGameBloodTexture", true, Loc.Get("cfg.usetexture"));
            BloodTextureName = Config.Bind("3.Visual", "BloodTextureName", "", Loc.Get("cfg.texturename"));
            BloodTint = Config.Bind("3.Visual", "BloodTint", Color.white, Loc.Get("cfg.tint"));

            BloodUvMode = Config.Bind("3.Visual", "BloodUvMode", "Auto",
                new ConfigDescription(Loc.Get("cfg.uvmode"),
                    new AcceptableValueList<string>("Auto", "Random", "Full")));

            HudMode = Config.Bind("3.Visual", "HudMode", "Native",
                new ConfigDescription(Loc.Get("cfg.hudmode"),
                    new AcceptableValueList<string>("Native", "Self")));

            Juice = Config.Bind("3.Visual", "Juice", true, Loc.Get("cfg.juice"));

            BloodNoTexture = Config.Bind("4.Debug", "BloodNoTexture", false, Loc.Get("cfg.notexture"));
            VerboseLog = Config.Bind("4.Debug", "VerboseLog", false, Loc.Get("cfg.verbose"));

            // 先探一遍这个 EFT build 到底有哪些 API（只读反射，绝不阻断加载）。
            Compat.Run();

            var harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Plugin).Assembly);

            // 常驻的进食执行器 + 换局 watcher：负责在换局时清掉可能残留的输入锁 / 旋转委托。
            EatRunner.EnsureHost();

            // 预生成血泊共享资源（网格/贴图/材质），避免第一次进食完成时卡帧。
            BloodPool.Prewarm();

            Log.LogInfo($"FleshEater {Version} loaded: interaction injection + corpse tier map + blood pool.");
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
