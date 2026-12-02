using System;
using System.Collections.Generic;
using UnityEngine;

namespace SentinelMin.UI
{
    /// <summary>面板可用的音色。全部是运行时合成的短音，不依赖任何音频文件。</summary>
    public enum MinSound
    {
        Tap = 0,
        Toggle = 1,
        Tab = 2,
        Primary = 3,
        Close = 4,
        Error = 5,

        /// <summary>冲击弹：一声低频「咚」，带一点噪声尾巴，听感是重物砸地。</summary>
        Shock = 6,

        /// <summary>吸血弹：上滑音（760→1750 Hz），像“吸进来”一下。</summary>
        Drain = 7
    }

    /// <summary>
    /// 面板音效。播放链路照抄完整版那套（跑了几十局验证过的）：
    ///
    /// 1. 只缓存 <b>PCM（float[]）</b>，不缓存 AudioClip —— AudioClip 属于 Unity 资源系统，
    ///    进出图 / Resources.UnloadUnusedAssets 会把它连数据一起释放（samples 归 0）。
    /// 2. 每次播放现造一个 clip，挂在<b>临时 GameObject</b> 上、位置贴相机，
    ///    播完连 clip 一起 Destroy。
    /// 3. AudioSource 全套开关：ignoreListenerPause / ignoreListenerVolume / bypass*，
    ///    否则战局里 AudioListener 的音量或暂停会把这个音吞掉。
    /// </summary>
    public static class MinAudio
    {
        private const int SampleRate = 44100;
        private const float DefaultVolume = 0.55f;

        private static readonly Dictionary<MinSound, float[]> Pcm =
            new Dictionary<MinSound, float[]>();

        private static Action<string> _log;
        private static bool _initialized;
        private static bool _enabled = true;
        private static float _volume = DefaultVolume;
        private static bool _loggedFirstPlay;

        public static void Initialize(Action<string> log)
        {
            _log = log;
            if (_initialized) return;
            try
            {
                // 频率 / 时长 / 起音 / 衰减指数 / 增益 —— 这五个参数就是全部“音色”。
                Pcm[MinSound.Tap] = MakeTone(2450f, 0.042f, 0.0015f, 26f, 0.42f);
                Pcm[MinSound.Toggle] = MakeTone(1780f, 0.050f, 0.0020f, 20f, 0.46f);
                Pcm[MinSound.Tab] = MakeTone(1240f, 0.062f, 0.0025f, 16f, 0.34f);
                Pcm[MinSound.Primary] = MakeTone(980f, 0.085f, 0.0030f, 13f, 0.40f);
                Pcm[MinSound.Close] = MakeTone(720f, 0.090f, 0.0030f, 12f, 0.36f);
                Pcm[MinSound.Error] = MakeTone(260f, 0.130f, 0.0040f, 9f, 0.30f);
                // 冲击：低频 + 极短噪声爆点，0.16 s 收干净
                Pcm[MinSound.Shock] = MakeImpact(150f, 0.160f, 0.45f, 1.9f);
                // 吸血：上行滑音，0.13 s
                Pcm[MinSound.Drain] = MakeSweep(760f, 1750f, 0.130f, 3.2f, 0.40f);
                _initialized = true;
                Log("[MinAudio] 合成完成 " + Pcm.Count + " 个音");
            }
            catch (Exception ex)
            {
                _initialized = false;
                Log("[MinAudio] 合成失败: " + ex.Message);
            }
        }

        public static void Configure(bool enabled, float volume)
        {
            _enabled = enabled;
            _volume = Mathf.Clamp01(volume <= 0f ? DefaultVolume : volume);
        }

        public static void Play(MinSound sound)
        {
            if (!_enabled) return;
            if (!_initialized) Initialize(_log);

            float[] data;
            if (!Pcm.TryGetValue(sound, out data) || data == null || data.Length == 0) return;

            AudioClip clip = null;
            GameObject host = null;
            try
            {
                clip = AudioClip.Create("min-" + sound, data.Length, 1, SampleRate, false);
                if (clip == null)
                {
                    Log("[MinAudio] clip 创建失败 " + sound);
                    return;
                }

                if (!clip.SetData(data, 0))
                {
                    Log("[MinAudio] SetData 失败 " + sound);
                    Destroy(clip);
                    return;
                }

                host = new GameObject("SENTINEL.MIN.Audio");
                Camera camera = Camera.main;
                if (camera != null) host.transform.position = camera.transform.position;

                AudioSource src = host.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = false;
                src.spatialBlend = 0f;
                src.dopplerLevel = 0f;
                src.bypassEffects = true;
                src.bypassListenerEffects = true;
                src.bypassReverbZones = true;
                src.ignoreListenerPause = true;
                src.ignoreListenerVolume = true;
                src.priority = 0;
                src.volume = _volume;
                src.PlayOneShot(clip, 1f);

                if (!_loggedFirstPlay)
                {
                    _loggedFirstPlay = true;
                    int listeners = 0;
                    try { listeners = UnityEngine.Object.FindObjectsOfType<AudioListener>().Length; } catch { }
                    Log("[MinAudio] 首次播放 clip=" + clip.name +
                        " samples=" + clip.samples +
                        " listeners=" + listeners +
                        " listenerVolume=" + AudioListener.volume.ToString("F2") +
                        " outSampleRate=" + AudioSettings.outputSampleRate +
                        " isPlaying=" + src.isPlaying);
                }

                UnityEngine.Object.Destroy(host, clip.length + 0.4f);
                UnityEngine.Object.Destroy(clip, clip.length + 0.6f);
            }
            catch (Exception ex)
            {
                Log("[MinAudio] 播放失败 " + sound + ": " + ex.Message);
                try { if (host != null) UnityEngine.Object.Destroy(host); } catch { }
                try { if (clip != null) UnityEngine.Object.Destroy(clip); } catch { }
            }
        }

        /// <summary>
        /// 合成一个「点击」音：主音 + 一点二次谐波，软起音后指数衰减。
        /// 没有滑音、没有噪声，听感接近 iOS 的轻点反馈。
        /// </summary>
        private static float[] MakeTone(float frequency, float seconds,
            float attackSeconds, float decayPower, float gain)
        {
            int samples = Mathf.Max(8, Mathf.RoundToInt(SampleRate * seconds));
            var data = new float[samples];

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float progress = i / (float)samples;

                float attack = attackSeconds <= 0f ? 1f : Mathf.Clamp01(t / attackSeconds);
                float envelope = attack * Mathf.Exp(-decayPower * progress);

                float fundamental = Mathf.Sin(2f * Mathf.PI * frequency * t);
                float harmonic = Mathf.Sin(2f * Mathf.PI * frequency * 2f * t) * envelope * 0.32f;

                data[i] = (fundamental + harmonic) * envelope * gain;
            }

            return data;
        }

        /// <summary>
        /// 冲击音：一条低频正弦 + 指数下滑的「咚」，再叠一小段确定性噪声当爆点。
        /// 噪声用固定种子，保证每次播放一致（不是随机噼啪声）。
        /// </summary>
        private static float[] MakeImpact(float frequency, float seconds, float gain, float decayPower)
        {
            int samples = Mathf.Max(8, Mathf.RoundToInt(SampleRate * seconds));
            var data = new float[samples];
            uint seed = 0x9E3779B9u;

            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float progress = i / (float)samples;

                float attack = Mathf.Clamp01(t / 0.0012f);
                float envelope = attack * Mathf.Exp(-decayPower * progress);

                // 下滑：150 Hz → 约 90 Hz，才有「闷」的重量感
                float f = frequency * Mathf.Lerp(1f, 0.6f, progress);
                float body = Mathf.Sin(2f * Mathf.PI * f * t);
                float sub = Mathf.Sin(2f * Mathf.PI * f * 0.5f * t) * 0.45f;

                // 确定性白噪声，只在头 20% 存在
                seed = seed * 1664525u + 1013904223u;
                float noise = ((seed >> 9) / 8388608f - 1f) * Mathf.Exp(-18f * progress);

                data[i] = (body + sub + noise * 0.5f) * envelope * gain;
            }

            return data;
        }

        /// <summary>
        /// 滑音：频率从 from 线性升到 to。用于「吸血」这种有方向感的档位。
        /// </summary>
        private static float[] MakeSweep(float from, float to, float seconds, float decayPower, float gain)
        {
            int samples = Mathf.Max(8, Mathf.RoundToInt(SampleRate * seconds));
            var data = new float[samples];
            double phase = 0.0;

            for (int i = 0; i < samples; i++)
            {
                float progress = i / (float)samples;
                float attack = Mathf.Clamp01(progress / 0.08f);
                // 尾音更早收，避免上滑音听成「警报」
                float envelope = attack * Mathf.Exp(-decayPower * progress);

                double f = from + (to - from) * Mathf.SmoothStep(0f, 1f, progress);
                phase += 2.0 * Math.PI * f / SampleRate;

                float voice = (float)Math.Sin(phase);
                float shine = (float)Math.Sin(phase * 2.0) * 0.22f;
                data[i] = (voice + shine) * envelope * gain;
            }

            return data;
        }

        private static void Log(string message)
        {
            try { _log?.Invoke(message); } catch { }
        }

        private static void Destroy(UnityEngine.Object target)
        {
            try { UnityEngine.Object.Destroy(target); } catch { }
        }
    }
}
