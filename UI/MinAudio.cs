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
        Error = 5
    }

    /// <summary>
    /// iOS 26 口径的界面音：极短、软起音、快速衰减、无音高滑动、音量低。
    /// 和完整版 F9 那套「开关键盘打击感」是两种风格，这里刻意做得更轻。
    /// </summary>
    public static class MinAudio
    {
        private const int SampleRate = 44100;

        private static AudioSource _source;
        private static AudioClip _tap;
        private static AudioClip _toggle;
        private static AudioClip _tab;
        private static AudioClip _primary;
        private static AudioClip _close;
        private static AudioClip _error;
        private static bool _ready;
        private static bool _enabled = true;
        private static float _volume = 0.55f;

        public static void Configure(bool enabled, float volume)
        {
            _enabled = enabled;
            _volume = Mathf.Clamp01(volume);
            if (_source != null) _source.volume = _volume;
        }

        public static void Init()
        {
            if (_ready) return;
            try
            {
                var host = new GameObject("SENTINEL-MIN-Audio");
                Object.DontDestroyOnLoad(host);
                host.hideFlags = HideFlags.HideAndDontSave;

                _source = host.AddComponent<AudioSource>();
                _source.playOnAwake = false;
                _source.spatialBlend = 0f;
                _source.volume = _volume;
                _source.bypassEffects = true;
                _source.bypassListenerEffects = true;
                _source.bypassReverbZones = true;
                _source.ignoreListenerPause = true;

                // 频率 / 时长 / 起音 / 衰减指数 / 增益，这五个参数就是全部“音色”。
                _tap = MakeTone("min-tap", 2450f, 0.042f, 0.0015f, 26f, 0.42f);
                _toggle = MakeTone("min-toggle", 1780f, 0.050f, 0.0020f, 20f, 0.46f);
                _tab = MakeTone("min-tab", 1240f, 0.062f, 0.0025f, 16f, 0.34f);
                _primary = MakeTone("min-primary", 980f, 0.085f, 0.0030f, 13f, 0.40f);
                _close = MakeTone("min-close", 720f, 0.090f, 0.0030f, 12f, 0.36f);
                _error = MakeTone("min-error", 260f, 0.130f, 0.0040f, 9f, 0.30f);

                _ready = true;
            }
            catch
            {
                _ready = false;
            }
        }

        public static void Play(MinSound sound)
        {
            if (!_enabled || _source == null) return;
            AudioClip clip = ClipOf(sound);
            if (clip == null) return;
            try
            {
                _source.PlayOneShot(clip, _volume);
            }
            catch
            {
                // 音效失败不影响面板
            }
        }

        private static AudioClip ClipOf(MinSound sound)
        {
            switch (sound)
            {
                case MinSound.Tap: return _tap;
                case MinSound.Toggle: return _toggle;
                case MinSound.Tab: return _tab;
                case MinSound.Primary: return _primary;
                case MinSound.Close: return _close;
                default: return _error;
            }
        }

        /// <summary>
        /// 合成一个「点击」音：主音 + 一点二次谐波，软起音后指数衰减。
        /// 没有滑音、没有噪声，听感接近 iOS 的轻点反馈。
        /// </summary>
        private static AudioClip MakeTone(string name, float frequency, float seconds,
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

            AudioClip clip = AudioClip.Create(name, samples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
