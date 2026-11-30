using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace FleshEater
{
    /// <summary>
    /// 把打包进 DLL 的 WAV（EmbeddedResource）解成运行时 <see cref="AudioClip"/>。
    ///
    /// 存在意义：食尸音不再依赖「从游戏资源里现场捞」这一步。
    /// 游戏侧 <c>ItemSounds</c> / <c>UISoundsWrapper</c> 读不到时（换版本、资源没加载、字段改名），
    /// 直接用自带副本发声，保证任何时候都有声音，且用的还是原版音本体。
    /// </summary>
    internal static class WavLoader
    {
        private const string Prefix = "FleshEater.audio.";

        /// <summary>按文件名（不含扩展名）加载内嵌音频；失败返回 null。</summary>
        internal static AudioClip Load(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            try
            {
                var resource = Prefix + name + ".wav";
                using (var stream = typeof(WavLoader).Assembly.GetManifestResourceStream(resource))
                {
                    if (stream == null)
                    {
                        Plugin.Debug("[audio] embedded clip missing: " + resource);
                        return null;
                    }

                    var bytes = new byte[stream.Length];
                    var read = 0;
                    while (read < bytes.Length)
                    {
                        var step = stream.Read(bytes, read, bytes.Length - read);
                        if (step <= 0)
                        {
                            break;
                        }

                        read += step;
                    }

                    return Parse(bytes, name);
                }
            }
            catch (Exception ex)
            {
                Plugin.Debug("[audio] embedded clip load failed(" + name + "): " + ex.Message);
                return null;
            }
        }

        /// <summary>解析 PCM16 WAV（RIFF）；多声道降混成单声道。</summary>
        private static AudioClip Parse(byte[] data, string name)
        {
            if (data.Length < 44
                || Encoding.ASCII.GetString(data, 0, 4) != "RIFF"
                || Encoding.ASCII.GetString(data, 8, 4) != "WAVE")
            {
                return null;
            }

            var channels = 1;
            var sampleRate = 44100;
            var bits = 16;
            var dataStart = -1;
            var dataLength = 0;

            var pos = 12;
            while (pos + 8 <= data.Length)
            {
                var id = Encoding.ASCII.GetString(data, pos, 4);
                var size = BitConverter.ToInt32(data, pos + 4);
                var body = pos + 8;

                if (id == "fmt " && body + 16 <= data.Length)
                {
                    channels = BitConverter.ToInt16(data, body + 2);
                    sampleRate = BitConverter.ToInt32(data, body + 4);
                    bits = BitConverter.ToInt16(data, body + 14);
                }
                else if (id == "data")
                {
                    dataStart = body;
                    dataLength = Math.Min(size, data.Length - body);
                    break;
                }

                if (size <= 0)
                {
                    break;
                }

                pos = body + size + (size & 1);
            }

            if (dataStart < 0 || bits != 16 || channels <= 0 || sampleRate <= 0)
            {
                return null;
            }

            var frames = dataLength / (2 * channels);
            if (frames <= 0)
            {
                return null;
            }

            var samples = new float[frames];
            for (var i = 0; i < frames; i++)
            {
                var sum = 0f;
                for (var c = 0; c < channels; c++)
                {
                    sum += BitConverter.ToInt16(data, dataStart + ((i * channels) + c) * 2) / 32768f;
                }

                samples[i] = sum / channels;
            }

            var clip = AudioClip.Create("FE_" + name, frames, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
