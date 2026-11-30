using System;
using System.Collections.Generic;
using UnityEngine;

namespace FleshEater
{
    /// <summary>
    /// 咀嚼 / 吞咽音 —— 全部用打包进 DLL 的原版 wav（EmbeddedResource），不再现场读游戏资源。
    ///
    /// 内嵌片段与游戏原版同源：干粮单口 / 瓶装单口 / 果汁单口（咀嚼）+ quest_completed（完成音）。
    /// 这样换版本、资源没加载、字段改名都不影响发声，也彻底没有「采集失败 → 整局静音」的路径。
    /// </summary>
    internal static class ChewAudio
    {
        private static AudioClip[] _chew;
        private static int[] _chewWeight;
        private static AudioClip _gulp;
        private static AudioSource _source;
        private static bool _init;
        private static bool _warned;
        private static readonly System.Random Rng = new System.Random(20261125);

        internal static void PlayChew(Vector3 position)
        {
            Play(position, false, 0.75f);
        }

        /// <summary>带音量参数的咀嚼：爽感包用「渐强」逐口加码。</summary>
        internal static void PlayChew(Vector3 position, float volume)
        {
            Play(position, false, volume);
        }

        internal static void PlayGulp(Vector3 position)
        {
            Play(position, true, 0.85f);
        }

        private static void Play(Vector3 position, bool gulp, float volume)
        {
            var source = EnsureSource();
            if (source == null)
            {
                return;
            }

            Init();

            AudioClip clip;
            if (gulp)
            {
                clip = _gulp;
            }
            else
            {
                clip = (_chew != null && _chew.Length > 0) ? PickChew(_chew) : null;
            }

            if (clip == null)
            {
                if (!_warned)
                {
                    _warned = true;
                    Plugin.Print("[audio] built-in " + (gulp ? "finish" : "chew") + " clip missing, staying silent.");
                }

                return;
            }

            // 咀嚼是尸体处发出的 3D 音；完成音是「任务完成」那种 UI 音，按 2D 播——贴在人耳上。
            source.spatialBlend = gulp ? 0f : 1f;
            source.transform.position = position;
            source.pitch = 0.93f + (float)Rng.NextDouble() * 0.14f;
            source.PlayOneShot(clip, volume);
        }

        /// <summary>
        /// 懒加载内嵌的原版 wav。咀嚼三组按权重抽：干粮单口 3、瓶装单口 2、果汁单口 2（用户 2026-11-25 定）。
        /// </summary>
        private static void Init()
        {
            if (_init)
            {
                return;
            }

            _init = true;

            try
            {
                var groups = new[] { "food_snack_offline_use", "food_bottle_offline_use", "food_juice_carton_offline_use" };
                var weights = new[] { 3, 2, 2 };
                var chew = new List<AudioClip>();
                var w = new List<int>();

                for (var i = 0; i < groups.Length; i++)
                {
                    var clip = WavLoader.Load(groups[i]);
                    if (clip != null)
                    {
                        chew.Add(clip);
                        w.Add(weights[i]);
                    }
                }

                if (chew.Count > 0)
                {
                    _chew = chew.ToArray();
                    _chewWeight = w.ToArray();
                }

                _gulp = WavLoader.Load("quest_completed");

                Plugin.Print("[audio] using built-in vanilla clips: " +
                             (_chew != null ? "chew " + _chew.Length + " clips" : "chew missing") +
                             (_gulp != null ? " / finish quest_completed" : " / finish clip missing"));
            }
            catch (Exception ex)
            {
                Plugin.Print("[audio] built-in audio load failed: " + ex.Message);
            }
        }

        private static AudioClip PickChew(AudioClip[] pool)
        {
            var weights = _chewWeight;
            if (weights == null || weights.Length != pool.Length)
            {
                return pool[Rng.Next(pool.Length)];
            }

            var total = 0;
            for (var i = 0; i < weights.Length; i++)
            {
                total += weights[i];
            }

            if (total <= 0)
            {
                return pool[Rng.Next(pool.Length)];
            }

            var roll = Rng.Next(total);
            for (var i = 0; i < weights.Length; i++)
            {
                roll -= weights[i];
                if (roll < 0)
                {
                    return pool[i];
                }
            }

            return pool[pool.Length - 1];
        }

        private static AudioSource EnsureSource()
        {
            if (_source != null)
            {
                return _source;
            }

            var go = new GameObject("FleshEater_Sfx");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;

            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Logarithmic;
            source.minDistance = 1.2f;
            source.maxDistance = 22f;
            source.dopplerLevel = 0f;
            source.volume = 1f;
            source.ignoreListenerPause = true;
            source.outputAudioMixerGroup = FindMixerGroup();
            _source = source;
            return _source;
        }

        /// <summary>借用场景里任意一个已接总线的 AudioSource 的 mixer group，让游戏「音效」滑条也能控到我们。</summary>
        private static UnityEngine.Audio.AudioMixerGroup FindMixerGroup()
        {
            try
            {
                foreach (var source in Resources.FindObjectsOfTypeAll<AudioSource>())
                {
                    if (source != null && source.outputAudioMixerGroup != null)
                    {
                        return source.outputAudioMixerGroup;
                    }
                }
            }
            catch
            {
                // 拿不到就算了
            }

            return null;
        }
    }
}
