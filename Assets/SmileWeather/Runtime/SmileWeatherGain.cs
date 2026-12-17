using UnityEngine;

namespace SmileWeather
{
    /// <summary>
    /// Volume and muffling for one weather sound, done on the sound itself instead of AudioSource.volume
    /// (the options menu owns that value). Gain moves smoothly, so nothing clicks; a low cutoff makes the sound
    /// dull, as heard from under a roof or from far away.
    /// </summary>
    [AddComponentMenu("")]
    public sealed class SmileWeatherGain : MonoBehaviour
    {
        private const float MaxGainStepPerBlock = 0.06f;
        private const int MaxChannels = 8;

        private readonly float[] _memory = new float[MaxChannels];
        private volatile float _targetGain;
        private volatile float _cutoff = 20000f;
        private float _gain;
        private float _sampleRate = 48000f;

        /// <summary>Gain the sound is heading for (0..1).</summary>
        public float Target
        {
            get => _targetGain;
            set => _targetGain = Mathf.Clamp01(value);
        }

        /// <summary>Low-pass cutoff in Hz. 20000 = untouched.</summary>
        public float Cutoff
        {
            get => _cutoff;
            set => _cutoff = Mathf.Clamp(value, 100f, 20000f);
        }

        /// <summary>Gain right now.</summary>
        public float Current => _gain;

        /// <summary>Jump to a gain without the smooth ramp (used before a one-shot starts).</summary>
        public void Snap(float gain)
        {
            _targetGain = Mathf.Clamp01(gain);
            _gain = _targetGain;
        }

        private void Awake()
        {
            _sampleRate = Mathf.Max(8000, AudioSettings.outputSampleRate);
        }

        // Runs on the audio thread: plain maths only, no Unity calls, no allocations.
        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (channels <= 0 || channels > MaxChannels) return;
            int frames = data.Length / channels;
            if (frames == 0) return;

            float gain = _gain;
            float target = _targetGain;
            float delta = target - gain;
            if (delta > MaxGainStepPerBlock) delta = MaxGainStepPerBlock;
            else if (delta < -MaxGainStepPerBlock) delta = -MaxGainStepPerBlock;
            float step = delta / frames;

            float cutoff = _cutoff;
            float mix = cutoff >= 19000f ? 1f : 1f - (float)System.Math.Exp(-2.0 * System.Math.PI * cutoff / _sampleRate);

            int n = 0;
            for (int f = 0; f < frames; f++)
            {
                gain += step;
                for (int c = 0; c < channels; c++, n++)
                {
                    float low = _memory[c] + mix * (data[n] - _memory[c]);
                    _memory[c] = low;
                    data[n] = low * gain;
                }
            }
            _gain = gain;
        }
    }
}
