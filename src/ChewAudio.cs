using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using UnityEngine;

namespace FleshEater
{
    /// <summary>
    /// 咀嚼 / 吞咽音 —— 全部用打包进 DLL 的原版 wav（EmbeddedResource），不现场读游戏资源。
    ///
    /// 内嵌片段与游戏原版同源：干粮单口 / 瓶装单口 / 果汁单口（咀嚼）+ quest_completed（完成音）。
    ///
    /// 换局存活（1.0.2 修复）：战局结束会执行 Resources.UnloadUnusedAssets，运行时用
    /// AudioClip.Create 造出来的 clip 以及从战局 AudioSource 借来的 mixer group 都可能被回收，
    /// 表现就是「打完一局之后再也听不到声音」。这里每局校验一次：
    ///   * clip 变成伪 null → 丢掉重新从内嵌资源解一遍；
    ///   * mixer group 变成伪 null → 重新从场景里借一个，借不到就退回默认输出（好歹能响）。
    /// </summary>
    internal static class ChewAudio
    {
        private static AudioClip[] _chew;
        private static int[] _chewWeight;
        private static AudioClip _gulp;
        private static AudioSource _source;
        private static bool _init;
        private static bool _warned;
        private static object _world;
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
            // 音效是「锦上添花」，绝不允许它把 Finish() 的结算流程带崩。
            try
            {
                PlayInternal(position, gulp, volume);
            }
            catch (Exception ex)
            {
                if (!_warned)
                {
                    _warned = true;
                    Plugin.Print("[audio] playback failed, muted for this session: " + ex.Message);
                }
            }
        }

        private static void PlayInternal(Vector3 position, bool gulp, float volume)
        {
            var source = EnsureSource();
            if (source == null)
            {
                return;
            }

            RefreshForRaid();
            Init();

            // 上一条命里 clip 可能已经被 UnloadUnusedAssets 干掉；伪 null 不会抛，只会静音。
            if (!ClipsAlive())
            {
                ResetClips();
                Init();
            }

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

        /// <summary>每局开局校验一次：mixer group 被回收就重借，clip 被回收就重新解包。</summary>
        private static void RefreshForRaid()
        {
            object world;
            try
            {
                world = Singleton<GameWorld>.Instance;
            }
            catch
            {
                world = null;
            }

            if (ReferenceEquals(world, _world))
            {
                // 同一局里也要防：group 突然被销毁（换场景主界面 ↔ 战局）。
                if (_source != null && _source.outputAudioMixerGroup == null)
                {
                    _source.outputAudioMixerGroup = FindMixerGroup();
                }

                return;
            }

            _world = world;

            var rebound = false;
            if (_source != null && _source.outputAudioMixerGroup == null)
            {
                _source.outputAudioMixerGroup = FindMixerGroup();
                rebound = true;
            }

            var alive = ClipsAlive();
            if (!alive)
            {
                ResetClips();
            }

            // 每局一行诊断：出「没声音」时凭这行就能分清是 clip、总线还是门槛（Listener）的问题。
            Plugin.Debug("[audio] raid audio state: clips=" + (alive ? "alive" : "collected") +
                         " mixer=" + (_source != null && _source.outputAudioMixerGroup != null ? "ok" : "default") +
                         (rebound ? " (rebound)" : "") +
                         " listenerVolume=" + AudioListener.volume.ToString("F2") +
                         " listenerPause=" + AudioListener.pause);
        }

        private static bool ClipsAlive()
        {
            if (_gulp == null)
            {
                return false;
            }

            if (_chew == null || _chew.Length == 0)
            {
                return false;
            }

            for (var i = 0; i < _chew.Length; i++)
            {
                if (_chew[i] == null)
                {
                    return false;
                }
            }

            return true;
        }

        private static void ResetClips()
        {
            _init = false;
            _warned = false;
            _chew = null;
            _chewWeight = null;
            _gulp = null;
        }

        /// <summary>
        /// 懒加载内嵌的原版 wav。咀嚼三组按权重抽：干粮单口 3、瓶装单口 2、果汁单口 2。
        /// 注意 _init 只在成功解完之后才置 true —— 中途抛异常要允许下次重试，
        /// 否则一次失败就是整局（乃至整场游戏）静音。
        /// </summary>
        private static void Init()
        {
            if (_init && ClipsAlive())
            {
                return;
            }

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

                _chew = chew.Count > 0 ? chew.ToArray() : null;
                _chewWeight = chew.Count > 0 ? w.ToArray() : null;
                _gulp = WavLoader.Load("quest_completed");

                if (_chew != null && _gulp != null)
                {
                    _init = true;
                    _warned = false;
                    Plugin.Print("[audio] using built-in vanilla clips: chew " + _chew.Length +
                                 " clips / finish quest_completed");
                }
                else
                {
                    _init = false;
                    Plugin.Print("[audio] built-in clip load incomplete (" +
                                 (_chew != null ? "chew ok" : "chew missing") + ", " +
                                 (_gulp != null ? "finish ok" : "finish missing") + "), will retry.");
                }
            }
            catch (Exception ex)
            {
                _init = false;
                Plugin.Print("[audio] built-in audio load failed, will retry: " + ex.Message);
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
