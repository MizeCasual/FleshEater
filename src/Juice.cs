using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace FleshEater
{
    /// <summary>
    /// 「爽感」特效：镜头震动（借游戏自己的 HitCameraShaker）+ 屏幕红晕（自建全屏径向渐变）。
    /// 全部瞬时、用完即复位，不留常驻可见对象，不增加内存负担。
    /// </summary>
    internal static class Juice
    {
        private static Type _shakerType;
        private static MethodInfo _hitMethod;
        private static bool _shakerProbed;
        private static UnityEngine.Object[] _shakers;
        private static JuiceVignette _vignette;

        /// <summary>借游戏自己的 HitCameraShaker（被打时那套相机震动）做一次轻微震。</summary>
        internal static void Shake(float power)
        {
            try
            {
                if (!_shakerProbed)
                {
                    _shakerProbed = true;
                    _shakerType = AccessTools.TypeByName("HitCameraShaker") ?? AccessTools.TypeByName("EFT.HitCameraShaker");
                    if (_shakerType != null)
                    {
                        _hitMethod = _shakerType.GetMethod("Hit",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    }
                }

                if (_shakerType == null || _hitMethod == null)
                {
                    return;
                }

                if (_shakers == null)
                {
                    _shakers = Resources.FindObjectsOfTypeAll(_shakerType);
                }

                foreach (var s in _shakers)
                {
                    if (s == null)
                    {
                        continue;
                    }

                    // 方向用一个偏上的随机水平向量；力量控制幅度，比真正被打要轻，不晕人。
                    var dir = new Vector3(UnityEngine.Random.Range(-0.4f, 0.4f), 0.3f, UnityEngine.Random.Range(-0.4f, 0.4f));
                    _hitMethod.Invoke(s, new object[] { dir, power });
                }
            }
            catch (Exception ex)
            {
                Plugin.Debug("[juice] camera shake failed: " + ex.Message);
            }
        }

        /// <summary>屏幕四周闪一下红，约 0.45s 内淡出。</summary>
        internal static void RedFlash(float intensity)
        {
            try
            {
                if (_vignette == null)
                {
                    var go = new GameObject("FleshEater_Juice");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    go.hideFlags = HideFlags.HideAndDontSave;
                    _vignette = go.AddComponent<JuiceVignette>();
                }

                _vignette.Flash(intensity);
            }
            catch (Exception ex)
            {
                Plugin.Debug("[juice] screen flash failed: " + ex.Message);
            }
        }
    }

    /// <summary>全屏径向红晕，挂在一个常驻 GO 上；不闪的时候 Image 完全透明且 SetActive(false)，零开销。</summary>
    internal sealed class JuiceVignette : MonoBehaviour
    {
        private RawImage _image;
        private float _alpha;
        private float _decay;

        internal void Flash(float intensity)
        {
            Ensure();
            if (_image == null)
            {
                return;
            }

            _alpha = Mathf.Clamp01(intensity);
            _decay = Mathf.Max(0.001f, _alpha / 0.45f);
            _image.gameObject.SetActive(true);
        }

        private void Update()
        {
            if (_image == null || !_image.gameObject.activeSelf || _alpha <= 0f)
            {
                return;
            }

            _alpha -= _decay * Time.unscaledDeltaTime;
            if (_alpha <= 0f)
            {
                _alpha = 0f;
                _image.gameObject.SetActive(false);
            }

            _image.color = new Color(0.55f, 0f, 0f, _alpha * 0.9f);
        }

        private void Ensure()
        {
            if (_image != null)
            {
                return;
            }

            try
            {
                var canvasGo = new GameObject("FleshEater_JuiceCanvas");
                canvasGo.transform.SetParent(transform, false);
                var canvas = canvasGo.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 500;
                var scaler = canvasGo.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920f, 1080f);

                var imgGo = new GameObject("Vignette");
                imgGo.transform.SetParent(canvasGo.transform, false);
                _image = imgGo.AddComponent<RawImage>();
                _image.texture = VignetteTexture();
                _image.color = new Color(0.55f, 0f, 0f, 0f);
                _image.raycastTarget = false;

                var rect = _image.rectTransform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;

                imgGo.SetActive(false);
            }
            catch (Exception ex)
            {
                Plugin.Debug("[juice] creating the flash canvas failed: " + ex.Message);
                _image = null;
            }
        }

        private static Texture2D _vigTex;

        /// <summary>中心透明、四周不透明的径向渐变 mask（配上红色 tint 就是红晕）。</summary>
        private static Texture2D VignetteTexture()
        {
            if (_vigTex != null)
            {
                return _vigTex;
            }

            const int size = 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var center = new Vector2(size * 0.5f, size * 0.5f);
            var inner = size * 0.34f;
            var outer = size * 0.72f;
            var colors = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                    var a = Mathf.Clamp01((d - inner) / (outer - inner));
                    var b = (byte)(a * 255f);
                    colors[y * size + x] = new Color32(255, 255, 255, b);
                }
            }

            tex.SetPixels32(colors);
            tex.Apply();
            _vigTex = tex;
            return tex;
        }
    }
}
