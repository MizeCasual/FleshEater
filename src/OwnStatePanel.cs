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
    /// 自己造一份 <see cref="EventStatePanel"/>：不读 <c>GameUI.EventStatePanel</c>，也不 Instantiate 游戏 prefab
    /// （已确证该 prefab 只内嵌在 <c>Assets/Scenes/UI/GameUIScene.unity</c> 里，没有可运行时取用的 resource key）。
    ///
    /// 做法是「AddComponent + 手工填序列化引用」，依据是这些方法的实际 IL：
    /// <list type="bullet">
    /// <item><c>EventStatePanel.StopAction()</c> 0x001C <c>ldfld _actionImage</c> → <c>set_fillAmount</c>：<c>_actionImage</c> 必须非空。</item>
    /// <item><c>EventStatePanel.Show()</c> 0x0007/0x0023 <c>ldfld _baseImage/_glowImage</c> → <c>set_color</c>：两者必须非空。</item>
    /// <item><c>CheckCurrentScreen()</c> 两个分支都 <c>ldfld _infoPanel</c>；<c>Co_ShowInfoPanel</c> 用它 <c>set_alpha</c>：<c>_infoPanel</c> 必须非空。</item>
    /// <item><c>Show()</c> 0x00B3 无条件走 <c>UIElement.AddDisposable</c>，而它 <c>ldfld UI</c> → <c>new UIParent()</c> 必须塞进去（纯 C# 类，AddDisposable 自己懒建 list）。</item>
    /// <item><c>_label</c> 声明类型是 <c>CustomTextMeshProUGUI</c>，用普通 <c>TextMeshProUGUI</c> 反射赋值会抛 <c>ArgumentException</c>；该子类没有额外字段，可 AddComponent。</item>
    /// <item><c>_rectTransform</c> 与三个 Coroutine 字段可为空（getter 自己回填 / Show 里 brfalse 跳过）。</item>
    /// </list>
    ///
    /// 注意：<c>Show</c> 会读 <c>EftScreenManager.Instance.CurrentScreenController.ScreenType</c>，
    /// 该 getter 没有 null 保护，只在战局内调用；非 BattleUI 屏还会把 Info Panel 转 90°。
    /// </summary>
    internal static class OwnStatePanel
    {
        private const bool _disabled = true;

        private static readonly Color InactiveColor = new Color(1f, 1f, 1f, 0.35f);

        private static EventStatePanel _panel;
        private static GameObject _canvasGo;
        private static Sprite _white;
        private static bool _failed;
        private static bool _shownOnce;

        private static FieldInfo _baseImage;
        private static FieldInfo _actionImage;
        private static FieldInfo _glowImage;
        private static FieldInfo _label;
        private static FieldInfo _inactiveColor;
        private static FieldInfo _activeColor;
        private static FieldInfo _dateTime;
        private static FieldInfo _infoPanel;
        private static FieldInfo _uiParent;
        private static FieldInfo _rectTransform;
        private static MethodInfo _cgShow;

        internal static bool Available => !_failed;

        /// <summary>显示「按住 N 秒」的进度条 + 剩余 MM:SS.d。失败返回 false，调用方自行退化。</summary>
        internal static bool TryShow(float duration)
        {
            // 已停用：自造面板必须调用 EventStatePanel.Show()（颜色/倒计时都靠它），
            // 而 Show() 会往常驻 ScreenManager 挂一条只在 Dispose 时才摘的 OnScreenChanged 订阅。
            // 面板被销毁后订阅仍在 → 撤离切屏时对已销毁的 _infoPanel 调 GetComponent → NRE →
            // 屏幕切换中断（实测就是「撤离卡死」）。留着代码备查，直接返回 false 退回原生/自建条。
            if (_disabled)
            {
                return false;
            }

            if (_failed)
            {
                return false;
            }

            var panel = Ensure();
            if (panel == null)
            {
                _failed = true;
                return false;
            }

            try
            {
                // Show 每次都会 add_OnScreenChanged + AddDisposable，而 CG_Show 每次只退订一条；
                // 重复 Show 前先退一条，保持平衡（原生实现也有同样的累积问题）。
                if (_shownOnce)
                {
                    try
                    {
                        _cgShow?.Invoke(panel, null);
                    }
                    catch
                    {
                        // 退订失败不影响显示
                    }
                }

                // 面板靠 dateTime - UtcNow 决定 remaining，先给未来时间点，Show 才会走进倒计时分支。
                _dateTime.SetValue(panel, DateTime.UtcNow.AddSeconds(duration));

                panel.Show(Plugin.ActionText, true);
                panel.StartAction(Plugin.ActionText, duration);

                _shownOnce = true;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Print("[hud] self-built EventStatePanel failed, degrading: " + ex.Message);
                _failed = true;
                return false;
            }
        }

        internal static void Hide()
        {
            if (_panel == null)
            {
                return;
            }

            try
            {
                _panel.StopAction();
                _panel.HideGameObject();
            }
            catch (Exception ex)
            {
                Plugin.Debug("[hud] closing the self-built EventStatePanel failed: " + ex.Message);
            }
        }

        private static EventStatePanel Ensure()
        {
            if (_panel != null)
            {
                return _panel;
            }

            try
            {
                CacheMembers();

                var font = FindFont();

                _canvasGo = new GameObject("FleshEater_Hud", typeof(Canvas), typeof(CanvasScaler));
                UnityEngine.Object.DontDestroyOnLoad(_canvasGo);
                _canvasGo.hideFlags = HideFlags.HideAndDontSave;

                var canvas = _canvasGo.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 500;

                var scaler = _canvasGo.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);
                scaler.matchWidthOrHeight = 0.5f;

                _canvasGo.AddComponent<HudJanitor>();

                _panel = Build(_canvasGo.transform, font);

                Plugin.Print("[hud] self-built EventStatePanel ready (experimental, plain bar only).");
                return _panel;
            }
            catch (Exception ex)
            {
                Plugin.Print("[hud] building the self-built EventStatePanel failed: " + ex.Message);
                return null;
            }
        }

        private static void CacheMembers()
        {
            if (_baseImage != null)
            {
                return;
            }

            _baseImage = AccessTools.Field(typeof(EventStatePanel), "_baseImage");
            _actionImage = AccessTools.Field(typeof(EventStatePanel), "_actionImage");
            _glowImage = AccessTools.Field(typeof(EventStatePanel), "_glowImage");
            _label = AccessTools.Field(typeof(EventStatePanel), "_label");
            _inactiveColor = AccessTools.Field(typeof(EventStatePanel), "_inactiveColor");
            _activeColor = AccessTools.Field(typeof(EventStatePanel), "_activeColor");
            _dateTime = AccessTools.Field(typeof(EventStatePanel), "dateTime");
            _infoPanel = AccessTools.Field(typeof(BattleUIPanel), "_infoPanel");
            _rectTransform = AccessTools.Field(typeof(UIElement), "_rectTransform");
            _uiParent = AccessTools.Field(typeof(UIElement), "UI");
            _cgShow = AccessTools.Method(typeof(EventStatePanel), "CG_Show");

            if (_baseImage == null || _actionImage == null || _glowImage == null || _label == null ||
                _inactiveColor == null || _activeColor == null || _dateTime == null ||
                _infoPanel == null || _uiParent == null)
            {
                throw new MissingFieldException("EventStatePanel serialized fields do not match the expected set");
            }
        }

        /// <summary>层级/锚点对齐 level46(GameUIScene) 里原生 EventStatePanel 子树的实测值。</summary>
        private static EventStatePanel Build(Transform parent, TMP_FontAsset font)
        {
            // root：原生是 Image + RectTransform，默认 active=false
            var rootGo = new GameObject("FleshEater.StatePanel", typeof(RectTransform));
            rootGo.layer = 5;
            var rootRt = (RectTransform)rootGo.transform;
            rootRt.SetParent(parent, false);
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;
            rootRt.localScale = Vector3.one;

            // _baseImage 必须非 null（Show 会 ldfld 后 set_color），但我们没有原版那块底图 sprite：
            // 挂一个 1x1、关闭渲染的 Image，字段照样填得上，且不会在屏幕上糊一大块白色。
            var baseGo = NewChild("Base", rootRt);
            var baseRt = (RectTransform)baseGo.transform;
            baseRt.anchorMin = baseRt.anchorMax = new Vector2(0.5f, 0f);
            baseRt.pivot = new Vector2(0.5f, 0f);
            baseRt.sizeDelta = new Vector2(1f, 1f);
            baseRt.anchoredPosition = Vector2.zero;
            var baseImg = baseGo.AddComponent<Image>();
            baseImg.sprite = White;
            baseImg.enabled = false;
            baseImg.raycastTarget = false;

            // Info Panel：255.75x51 @ (0,160)，pivot(.5,0)
            var infoGo = NewChild("Info Panel", rootRt);
            var infoRt = (RectTransform)infoGo.transform;
            infoRt.anchorMin = new Vector2(0.5f, 0f);
            infoRt.anchorMax = new Vector2(0.5f, 0f);
            infoRt.pivot = new Vector2(0.5f, 0f);
            infoRt.sizeDelta = new Vector2(255.75f, 51f);
            infoRt.anchoredPosition = new Vector2(0f, 160f);

            var infoImg = infoGo.AddComponent<Image>();
            infoImg.sprite = White;
            infoImg.color = new Color(0f, 0f, 0f, 0.45f);
            infoImg.raycastTarget = false;

            var infoCg = infoGo.AddComponent<CanvasGroup>();

            var layout = infoGo.AddComponent<HorizontalLayoutGroup>();
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = false;
            layout.childControlHeight = false;
            layout.childForceExpandWidth = false;
            layout.childForceExpandHeight = false;
            infoGo.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Action：stretch + Filled 横条，Co_Action 只推 fillAmount
            var actionGo = NewChild("Action", infoRt);
            var actionRt = (RectTransform)actionGo.transform;
            actionRt.anchorMin = Vector2.zero;
            actionRt.anchorMax = Vector2.one;
            actionRt.offsetMin = Vector2.zero;
            actionRt.offsetMax = Vector2.zero;

            var actionImg = actionGo.AddComponent<Image>();
            actionImg.sprite = White;
            actionImg.color = new Color(0.86f, 0.83f, 0.74f, 0.85f);
            actionImg.type = Image.Type.Filled;
            actionImg.fillMethod = Image.FillMethod.Horizontal;
            actionImg.fillOrigin = (int)Image.OriginHorizontal.Left;
            actionImg.fillAmount = 0f;
            actionImg.raycastTarget = false;
            actionGo.AddComponent<LayoutElement>();

            // Icon：装饰，留空（没有原生图标 sprite）
            var iconGo = NewChild("Icon", infoRt);
            var iconRt = (RectTransform)iconGo.transform;
            iconRt.anchorMin = iconRt.anchorMax = new Vector2(0f, 1f);
            iconRt.pivot = new Vector2(0f, 0.5f);
            iconRt.sizeDelta = new Vector2(46f, 38f);
            iconRt.anchoredPosition = new Vector2(15f, -25.5f);
            var iconImg = iconGo.AddComponent<Image>();
            iconImg.sprite = White;
            iconImg.enabled = false; // 没有原版图标 sprite，不画，避免变成一块白条
            iconImg.raycastTarget = false;
            iconGo.AddComponent<LayoutElement>();

            // Text：字段声明类型是 CustomTextMeshProUGUI，必须是这个子类
            var textGo = NewChild("Text", infoRt);
            var textRt = (RectTransform)textGo.transform;
            textRt.anchorMin = textRt.anchorMax = new Vector2(0f, 1f);
            textRt.pivot = new Vector2(0f, 0.5f);
            textRt.sizeDelta = new Vector2(164.75f, 26.4f);
            textRt.anchoredPosition = new Vector2(76f, -25.5f);

            var label = textGo.AddComponent<CustomTextMeshProUGUI>();
            if (font != null)
            {
                label.font = font;
            }

            label.fontSize = 18f;
            label.color = new Color(0.93f, 0.91f, 0.86f, 0.95f);
            label.alignment = TextAlignmentOptions.Left;
            label.enableWordWrapping = false;
            label.raycastTarget = false;
            textGo.AddComponent<ContentSizeFitter>().horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            textGo.AddComponent<LayoutElement>();

            // Glow：装饰性辉光，用半透明底块占位
            var glowGo = NewChild("Glow", infoRt);
            var glowRt = (RectTransform)glowGo.transform;
            glowRt.anchorMin = glowRt.anchorMax = new Vector2(0f, 0.5f);
            glowRt.pivot = new Vector2(0f, 0.5f);
            glowRt.sizeDelta = new Vector2(773f, 217f);
            glowRt.anchoredPosition = new Vector2(-250f, -3f);
            var glowImg = glowGo.AddComponent<Image>();
            glowImg.sprite = White;
            glowImg.enabled = false; // Show() 会把 _glowImage.color 刷成 activeColor，必须禁用，否则整屏发白
            glowImg.raycastTarget = false;
            glowGo.AddComponent<LayoutElement>();

            var panel = rootGo.AddComponent<EventStatePanel>();
            _baseImage.SetValue(panel, baseImg);
            _actionImage.SetValue(panel, actionImg);
            _glowImage.SetValue(panel, glowImg);
            _label.SetValue(panel, label);
            _infoPanel.SetValue(panel, infoCg);
            _uiParent.SetValue(panel, new UIParent());
            if (_rectTransform != null)
            {
                _rectTransform.SetValue(panel, rootRt);
            }

            _inactiveColor.SetValue(panel, InactiveColor);
            _activeColor.SetValue(panel, Color.white);

            rootGo.SetActive(false);
            return panel;
        }

        private static GameObject NewChild(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            go.transform.SetParent(parent, false);
            return go;
        }

        private static Sprite White
        {
            get
            {
                if (_white != null)
                {
                    return _white;
                }

                var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave,
                };
                tex.SetPixel(0, 0, Color.white);
                tex.Apply();

                _white = Sprite.Create(tex, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f), 100f);
                _white.hideFlags = HideFlags.HideAndDontSave;
                return _white;
            }
        }

        /// <summary>优先取带中文字形的 TMP 字体，取不到才用默认字体（默认字体可能没有汉字）。</summary>
        private static TMP_FontAsset FindFont()
        {
            try
            {
                var fallback = TMP_Settings.defaultFontAsset;
                if (fallback != null && fallback.HasCharacter('食'))
                {
                    return fallback;
                }

                foreach (var text in Resources.FindObjectsOfTypeAll<TMP_Text>())
                {
                    var font = text != null ? text.font : null;
                    if (font != null && font.HasCharacter('食'))
                    {
                        return font;
                    }
                }

                return fallback;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>换局时清掉自造 HUD，避免跨局残留（面板内部存着上一局的协程与 UIParent 状态）。</summary>
        private sealed class HudJanitor : MonoBehaviour
        {
            private GameWorld _world;

            private void Awake()
            {
                _world = Singleton<GameWorld>.Instance;
            }

            private void Update()
            {
                try
                {
                    Watch();
                }
                catch (System.Exception ex)
                {
                    Plugin.Debug("[hud] raid-change cleanup failed: " + ex.Message);
                }
            }

            private void Watch()
            {
                var current = Singleton<GameWorld>.Instance;
                if (ReferenceEquals(current, _world))
                {
                    return;
                }

                _world = current;
                _panel = null;
                _failed = false;
                _shownOnce = false;

                if (_canvasGo != null)
                {
                    UnityEngine.Object.Destroy(_canvasGo);
                    _canvasGo = null;
                }
            }
        }
    }
}
