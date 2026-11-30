using System.Collections.Generic;
using EFT.InputSystem;
using HarmonyLib;
using UnityEngine;

namespace FleshEater
{
    /// <summary>
    /// 「按住交互键」的按键状态。
    ///
    /// 游戏把输入绑定存在 KeyGroup[] 里（keyName = EGameKey.Interact 就是交互键 F），
    /// 而 EatRunner 需要每帧知道「玩家现在还按着吗」——不能靠 ECommand.EndInteracting，
    /// 因为进食期间我们锁了输入（CanTranslateCommand 会对它返回 false，release 事件根本不会送到我们手上）。
    /// 所以这里在绑定更新时把交互键的真实 KeyCode 抓下来，之后直接轮询 UnityEngine.Input。
    /// </summary>
    internal static class HoldInput
    {
        private static readonly List<KeyCode> Keys = new List<KeyCode>();
        private static bool _warned;

        /// <summary>交互键当前是否按住。抓不到绑定时退回默认的 F。</summary>
        internal static bool IsHeld()
        {
            if (Keys.Count == 0)
            {
                if (!_warned)
                {
                    _warned = true;
                    Plugin.Print("[input] interact key binding not captured yet, assuming F.");
                }

                return Input.GetKey(KeyCode.F);
            }

            for (var i = 0; i < Keys.Count; i++)
            {
                if (Input.GetKey(Keys[i]))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>从游戏的按键绑定表里抓交互键（EGameKey.Interact）对应的 KeyCode。</summary>
        internal static void Capture(KeyGroup[] keyGroups)
        {
            if (keyGroups == null)
            {
                return;
            }

            var found = new List<KeyCode>();

            foreach (var group in keyGroups)
            {
                if (group == null || group.keyName != EGameKey.Interact || group.variants == null)
                {
                    continue;
                }

                foreach (var source in group.variants)
                {
                    if (source == null || source.isAxis)
                    {
                        continue;
                    }

                    try
                    {
                        var codes = KeyCodeRef(source);
                        if (codes == null)
                        {
                            continue;
                        }

                        foreach (var code in codes)
                        {
                            if (!found.Contains(code))
                            {
                                found.Add(code);
                            }
                        }
                    }
                    catch
                    {
                        // 单个绑定读不到就算了
                    }
                }
            }

            if (found.Count == 0)
            {
                return;
            }

            Keys.Clear();
            Keys.AddRange(found);
            _warned = false;

            var names = string.Empty;
            foreach (var code in found)
            {
                names += code + " ";
            }

            Plugin.Print("[input] interact key binding: " + names.Trim());
        }

        private static readonly AccessTools.FieldRef<InputSource, List<KeyCode>> KeyCodeRef =
            AccessTools.FieldRefAccess<InputSource, List<KeyCode>>("keyCode");
    }

    [HarmonyPatch(typeof(InputPreset), "UpdateBindings", new[] { typeof(KeyGroup[]), typeof(AxisGroup[]), typeof(float) })]
    internal static class Patch_InputBindings
    {
        [HarmonyPostfix]
        private static void Postfix(KeyGroup[] keyGroups)
        {
            HoldInput.Capture(keyGroups);
        }
    }
}
