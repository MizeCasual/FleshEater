using System;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.UI;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace FleshEater
{
    /// <summary>
    /// 进食进度显示。三级回退，全部优先用游戏自带的控件：
    ///
    /// 1. <c>EFT.UI.EventStatePanel</c>：战局 HUD 上那条「动作进度条 + 剩余 MM:SS.d」。
    ///    原生用法见 <c>EFT.ClientRunddansController.Repair</c>：
    ///    <c>GameUI.Instance.EventStatePanel.StartAction("Repairing generator {0:F1}", duration)</c>。
    ///    <c>StartAction</c> 只驱动 <c>_actionImage.fillAmount</c>，秒数由面板自己的
    ///    <c>Co_Countdown</c> 用 <c>"{0} {1:D2}:{2:D2}.{3:D1} "</c> 格式化 <c>_text</c> 得到，
    ///    所以要先给 <c>dateTime</c> 赋一个未来的时间点，再 <c>Show(text, true)</c>。
    /// 2. <c>GamePlayerOwner.ShowObjectivesPanel(text, duration)</c> → <c>BattleUIPanelExtraction.Show</c>：
    ///    塔科夫「放置/安装」目标用的那条倒计时文本 <c>String.Format(text, 剩余秒)</c>。原生用法见
    ///    <c>InteractionContextHelper/CG_GetAvailableActions7</c>：
    ///    <c>owner.ShowObjectivesPanel("Tripwire/Interaction/DisablingText{0:F1}", plantTime)</c>。
    /// 3. 都拿不到时才自建 UGUI 进度条。
    /// </summary>
    internal static class EatHud
    {
        // ---- 原生 EventStatePanel（进度条 + 秒数）----
        private static object _statePanel;

        /// <summary>当前战局的 GameWorld；换局就重新找面板（HUD 是每局重建的）。</summary>
        private static object _raidWorld;

        /// <summary>下一次允许重试探测的时间（realtimeSinceStartup）。</summary>
        private static float _nextProbe;
        private static float _backoff = 1f;
        private static bool _missingLogged;
        private static MethodInfo _startAction;
        private static MethodInfo _stopAction;
        private static MethodInfo _showGameObject;
        private static MethodInfo _hideGameObject;
        private static FieldInfo _labelField;
        private static FieldInfo _baseImageField;
        private static FieldInfo _glowImageField;
        private static FieldInfo _activeColorField;
        private static bool _nativeActive;

        // ---- 原生 ObjectivesPanel（只有倒计时文本）----
        private static MethodInfo _showObjectives;
        private static MethodInfo _closeObjectives;
        private static GamePlayerOwner _objectivesOwner;
        private static bool _objectivesProbed;
        private static bool _objectivesActive;

        // ---- 自建 HUD（兜底）----
        private static GameObject _root;
        private static Image _fill;
        private static TextMeshProUGUI _text;
        private static bool _built;
        private static bool _cjk;

        internal static void Show(GamePlayerOwner owner, float duration)
        {
            try
            {
                ShowInternal(owner, duration);
            }
            catch (System.Exception ex)
            {
                // HUD 出问题不能连累游戏本身的战局流程：吞掉异常，吃照吃。
                Plugin.Print("[hud] showing the bar failed (ignored): " + ex.Message);
            }
        }

        private static void ShowInternal(GamePlayerOwner owner, float duration)
        {
            var mode = Plugin.HudMode.Value;
            var seconds = duration == 0f ? 0.1f : duration;

            // Own：自己造一份 EventStatePanel（AddComponent + 手工填序列化引用），
            // 与游戏在役实例完全无关；构建或调用失败会退化到 Native / 自建条。
            // Own（自造 EventStatePanel）已停用：自造面板同样要调 EventStatePanel.Show()，
            // 会往常驻 ScreenManager 挂一条只在 Dispose 时才摘的切屏订阅；
            // 面板被销毁后这条订阅就是悬空委托，撤离切屏时 NRE → 屏幕切换中断 = 卡死。
            // 实验记录保留在 notes/panel_selfbuild.md，需要时把下面这行改回来即可。
            if (mode == "Own" && OwnStatePanel.TryShow(seconds))
            {
                return;
            }

            if (!Compat.CanShowProgress)
            {
                // 这个 build 拿不到 EventStatePanel.StartAction，直接走下面的备用路径。
                mode = "Self";
            }

            if (mode != "Self" && TryStatePanel(seconds))
            {
                return;
            }

            if (mode != "Self" && TryObjectives(owner, duration))
            {
                return;
            }

            EnsureBuilt();
            if (_root != null)
            {
                _root.SetActive(true);
            }
        }

        internal static void Update(float elapsed, float duration)
        {
            var remaining = Mathf.Max(0f, duration - elapsed);

            if (_nativeActive && _statePanel != null)
            {
                // 原生面板只被我们用来填进度条；秒数文本由我们每帧写（不启动它的 Co_Countdown，
                // 那条协程是靠 Show() 启动的，而 Show() 会留下切屏订阅）。
                SetLabelText(_statePanel, Loc.Format("hud.eat", remaining));
                return;
            }

            // 原生两条路径都是游戏自己在跑，只有自建进度条需要每帧刷。
            if (_root == null || !_root.activeSelf)
            {
                return;
            }

            var progress = duration > 0f ? Mathf.Clamp01(elapsed / duration) : 1f;

            if (_fill != null)
            {
                _fill.fillAmount = progress;
            }

            if (_text != null)
            {
                _text.text = Loc.Format("hud.eat", remaining);
            }
        }

        internal static void Hide()
        {
            try
            {
                HideInternal();
            }
            catch (System.Exception ex)
            {
                Plugin.Print("[hud] hiding the bar failed (ignored): " + ex.Message);
            }
        }

        private static void HideInternal()
        {
            OwnStatePanel.Hide();

            if (_nativeActive && _statePanel != null)
            {
                _nativeActive = false;

                try
                {
                    // 只停协程 + 清字 + 隐藏。绝不再调用 EventStatePanel.Show()：
                    // 它的 Show 会往 ScreenManager.OnScreenChanged 上挂一条订阅（IL 0x00AE add_OnScreenChanged），
                    // 只有 UIElement.Dispose() 才会摘掉。我们反复 Show 却不 Dispose，
                    // 撤离时 HUD 被销毁、订阅还留在常驻的 ScreenManager 上，
                    // 下一次切屏就会对已销毁的 _infoPanel 调 GetComponent → NRE → 屏幕切换中断 = 卡死。
                    _stopAction?.Invoke(_statePanel, null);
                    SetLabelText(_statePanel, string.Empty);
                    _hideGameObject?.Invoke(_statePanel, null);
                }
                catch (Exception ex)
                {
                    Plugin.Debug("[hud] closing the native EventStatePanel failed: " + ex.Message);
                }
            }

            if (_objectivesActive)
            {
                _objectivesActive = false;

                // BattleUIPanelExtraction.Co_Countdown 是游戏自跑的倒计时协程，光置标志停不掉它；
                // 必须调 CloseObjectivesPanel 把那条协程停掉，否则取消后屏幕上的秒数还会继续倒数。
                try
                {
                    _closeObjectives?.Invoke(_objectivesOwner, null);
                }
                catch (Exception ex)
                {
                    Plugin.Debug("[hud] closing the ObjectivesPanel failed: " + ex.Message);
                }

                _objectivesOwner = null;
            }

            if (_root != null)
            {
                _root.SetActive(false);
            }
        }

        /// <summary>
        /// 原生 EventStatePanel：进度条 + 剩余 MM:SS.d。
        /// 只调 <c>StartAction</c> 与 <c>ShowGameObject</c>，<b>不调用 Show()</b>——
        /// Show() 会往常驻的 ScreenManager 挂 OnScreenChanged 订阅，撤离销毁 HUD 后变成悬空委托，
        /// 下一次切屏 NRE（EventStatePanel.CheckCurrentScreen 对已销毁的 _infoPanel 调 GetComponent），
        /// 屏幕切换直接中断，表现出来的就是「撤离卡死」。颜色与秒数我们自己刷。
        /// </summary>
        private static bool TryStatePanel(float duration)
        {
            RefreshStatePanel();

            if (_statePanel == null)
            {
                return false;
            }

            try
            {
                _showGameObject.Invoke(_statePanel, null);

                var activeColor = _activeColorField != null ? (Color)_activeColorField.GetValue(_statePanel) : Color.white;
                var baseImage = _baseImageField != null ? _baseImageField.GetValue(_statePanel) as Image : null;
                if (baseImage != null)
                {
                    baseImage.color = activeColor;
                }

                var glowImage = _glowImageField != null ? _glowImageField.GetValue(_statePanel) as Image : null;
                if (glowImage != null)
                {
                    glowImage.color = activeColor;
                }

                SetLabelText(_statePanel, Loc.Format("hud.eat", duration));
                _startAction.Invoke(_statePanel, new object[] { Plugin.ActionText, duration });
                _nativeActive = true;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Print("[hud] starting the native EventStatePanel failed: " + ex.Message);
                _statePanel = null;
                _nativeActive = false;
                _nextProbe = 0f;
                return false;
            }
        }

        private static void SetLabelText(object panel, string text)
        {
            if (panel == null || _labelField == null)
            {
                return;
            }

            try
            {
                if (_labelField.GetValue(panel) is TMP_Text label)
                {
                    label.text = text;
                }
            }
            catch
            {
                // ignore
            }
        }

        /// <summary>
        /// 拿 EventStatePanel 实例。不能像以前那样只探一次：进场那一刻 GameUI 的 HUD 可能还没建好，
        /// 一次性探测失败就会整局退化到备用显示。这里按「换局重置 + 退避重试 + Unity 假 null 复查」处理。
        /// </summary>
        private static void RefreshStatePanel()
        {
            var world = Singleton<GameWorld>.Instance;
            if (!ReferenceEquals(world, _raidWorld))
            {
                _raidWorld = world;
                _statePanel = null;
                _nextProbe = 0f;
                _backoff = 1f;
                _missingLogged = false;
            }

            // 面板随 HUD 销毁后是 Unity 假 null，要主动丢掉缓存重新找。
            var unityPanel = _statePanel as UnityEngine.Object;
            if (unityPanel == null)
            {
                _statePanel = null;
            }

            if (_statePanel != null)
            {
                return;
            }

            if (Time.realtimeSinceStartup < _nextProbe)
            {
                return;
            }

            if (ProbeStatePanel())
            {
                _backoff = 1f;
                return;
            }

            // 只是单例字段读，不扫场景；HUD 还没建好时每 0.5s 再看一眼即可。
            _nextProbe = Time.realtimeSinceStartup + _backoff;
            _backoff = 0.5f;

            if (!_missingLogged)
            {
                _missingLogged = true;
                Plugin.Print("[hud] GameUI not ready yet, using the fallback display and retrying.");
            }
        }

        /// <summary>
        /// 取面板：只读 <c>MonoBehaviourSingleton&lt;GameUI&gt;.Instance</c> 上的序列化字段，
        /// 不扫场景、不 FindObjectsOfTypeAll。
        /// GameUI 是战局 HUD 的常驻单例，它的 <c>EventStatePanel</c> 字段在 HUD 建好后一定被赋值，
        /// 这与游戏自己的用法完全同一条路径：<c>ClientRunddansController.Repair</c> 与
        /// <c>EventObject.ShowPanel</c> 都是直接读 <c>GameUI::EventStatePanel</c> 再 Show/StartAction。
        /// </summary>
        private static bool ProbeStatePanel()
        {
            try
            {
                var gameUi = MonoBehaviourSingleton<GameUI>.Instance;
                if (gameUi == null)
                {
                    // 战局 HUD 还没起来：等下一轮再看，不做任何场景扫描。
                    return false;
                }

                var field = AccessTools.Field(typeof(GameUI), "EventStatePanel");
                var panel = field != null ? field.GetValue(gameUi) : null;
                if (panel == null)
                {
                    return false;
                }

                var type = panel.GetType();
                var startAction = AccessTools.Method(type, "StartAction", new[] { typeof(string), typeof(float) });
                var stopAction = AccessTools.Method(type, "StopAction");
                var showGo = AccessTools.Method(typeof(UIElement), "ShowGameObject");
                var hideGo = AccessTools.Method(typeof(UIElement), "HideGameObject");
                var label = AccessTools.Field(type, "_label");
                var baseImage = AccessTools.Field(type, "_baseImage");
                var glowImage = AccessTools.Field(type, "_glowImage");
                var activeColor = AccessTools.Field(type, "_activeColor");

                if (startAction == null || showGo == null || label == null)
                {
                    Plugin.Print("[hud] EventStatePanel reflection signature mismatch, using the fallback display.");
                    return false;
                }

                _startAction = startAction;
                _stopAction = stopAction;
                _showGameObject = showGo;
                _hideGameObject = hideGo;
                _labelField = label;
                _baseImageField = baseImage;
                _glowImageField = glowImage;
                _activeColorField = activeColor;
                _statePanel = panel;

                Plugin.Print($"[hud] got the action bar from GameUI.EventStatePanel (bar + remaining MM:SS.d).");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Debug("[hud] getting the EventStatePanel failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>原生 ObjectivesPanel：塔科夫「放置/安装」用的倒计时文本（模板必须带 {0:F1}）。</summary>
        private static bool TryObjectives(GamePlayerOwner owner, float duration)
        {
            if (owner == null)
            {
                return false;
            }

            if (!_objectivesProbed)
            {
                _objectivesProbed = true;
                _showObjectives = AccessTools.Method(typeof(GamePlayerOwner), "ShowObjectivesPanel", new[] { typeof(string), typeof(float) });
                if (_showObjectives == null)
                {
                    Plugin.Debug("[hud] GamePlayerOwner.ShowObjectivesPanel not found.");
                }

                _closeObjectives = AccessTools.Method(typeof(GamePlayerOwner), "CloseObjectivesPanel");
                if (_closeObjectives == null)
                {
                    Plugin.Debug("[hud] GamePlayerOwner.CloseObjectivesPanel not found.");
                }
            }

            if (_showObjectives == null)
            {
                return false;
            }

            try
            {
                _showObjectives.Invoke(owner, new object[] { Plugin.ActionText + " {0:F1}", duration });
                _objectivesOwner = owner;
                _objectivesActive = true;
                Plugin.Debug("[hud] using the native ObjectivesPanel countdown.");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Print("[hud] ObjectivesPanel call failed, using the built-in bar: " + ex.Message);
                _showObjectives = null;
                return false;
            }
        }

        private static void EnsureBuilt()
        {
            if (_built && _root != null)
            {
                return;
            }

            _built = true;

            try
            {
                var font = FindFont();
                _cjk = font != null && font.HasCharacter('食');

                var canvasGo = new GameObject("FleshEater_Hud", typeof(Canvas), typeof(CanvasScaler));
                UnityEngine.Object.DontDestroyOnLoad(canvasGo);

                var canvas = canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 500;

                var scaler = canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;

                _root = new GameObject("FleshEater_Bar", typeof(RectTransform));
                var rootRect = (RectTransform)_root.transform;
                rootRect.SetParent(canvasGo.transform, false);
                rootRect.anchorMin = new Vector2(0.5f, 0f);
                rootRect.anchorMax = new Vector2(0.5f, 0f);
                rootRect.pivot = new Vector2(0.5f, 0f);
                rootRect.anchoredPosition = new Vector2(0f, 190f);
                rootRect.sizeDelta = new Vector2(240f, 26f);

                var backGo = new GameObject("Back", typeof(RectTransform), typeof(Image));
                var backRect = (RectTransform)backGo.transform;
                backRect.SetParent(_root.transform, false);
                backRect.anchorMin = new Vector2(0f, 0f);
                backRect.anchorMax = new Vector2(1f, 0f);
                backRect.pivot = new Vector2(0.5f, 0f);
                backRect.anchoredPosition = Vector2.zero;
                backRect.sizeDelta = new Vector2(0f, 7f);

                var back = backGo.GetComponent<Image>();
                back.color = new Color(0f, 0f, 0f, 0.62f);
                back.raycastTarget = false;

                var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
                var fillRect = (RectTransform)fillGo.transform;
                fillRect.SetParent(backGo.transform, false);
                fillRect.anchorMin = Vector2.zero;
                fillRect.anchorMax = Vector2.one;
                fillRect.offsetMin = new Vector2(1f, 1f);
                fillRect.offsetMax = new Vector2(-1f, -1f);

                _fill = fillGo.GetComponent<Image>();
                _fill.color = new Color(0.86f, 0.83f, 0.74f, 0.95f);
                _fill.raycastTarget = false;
                _fill.type = Image.Type.Filled;
                _fill.fillMethod = Image.FillMethod.Horizontal;
                _fill.fillOrigin = (int)Image.OriginHorizontal.Left;
                _fill.fillAmount = 0f;

                var textGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
                var textRect = (RectTransform)textGo.transform;
                textRect.SetParent(_root.transform, false);
                textRect.anchorMin = new Vector2(0f, 1f);
                textRect.anchorMax = new Vector2(1f, 1f);
                textRect.pivot = new Vector2(0.5f, 0f);
                textRect.anchoredPosition = new Vector2(0f, 2f);
                textRect.sizeDelta = new Vector2(0f, 20f);

                _text = textGo.GetComponent<TextMeshProUGUI>();
                _text.alignment = TextAlignmentOptions.Bottom;
                _text.fontSize = 15f;
                _text.color = new Color(0.93f, 0.91f, 0.86f, 0.95f);
                _text.raycastTarget = false;
                _text.enableWordWrapping = false;

                if (font != null)
                {
                    _text.font = font;
                }

                _root.SetActive(false);
            }
            catch (Exception ex)
            {
                Plugin.Print("[hud] creating the bar failed: " + ex.Message);
                _root = null;
            }
        }

        /// <summary>优先找一款带中文字形的 TMP 字体（游戏本体或中文 mod 提供的），否则用默认字体。</summary>
        private static TMP_FontAsset FindFont()
        {
            try
            {
                var defaultFont = TMP_Settings.defaultFontAsset;
                if (defaultFont != null && defaultFont.HasCharacter('食'))
                {
                    return defaultFont;
                }

                foreach (var text in Resources.FindObjectsOfTypeAll<TMP_Text>())
                {
                    var font = text != null ? text.font : null;
                    if (font != null && font.HasCharacter('食'))
                    {
                        return font;
                    }
                }

                return defaultFont;
            }
            catch
            {
                return null;
            }
        }
    }
}
