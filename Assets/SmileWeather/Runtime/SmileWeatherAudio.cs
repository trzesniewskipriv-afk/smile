using System;
using UnityEngine;

namespace SmileWeather
{
    /// <summary>
    /// What the weather sounds like: a rain bed, a heavier layer for downpours, a wind bed that rises with the
    /// wind, and thunder that arrives late when the strike was far away (sound needs about 3 seconds per
    /// kilometre). Under a roof everything gets quieter and duller. Sources that have nothing to play are stopped.
    /// </summary>
    internal sealed class SmileWeatherAudio : IDisposable
    {
        private const int ThunderVoices = 3;
        private const float SpeedOfSound = 343f;

        private readonly SmileWeatherSettings _settings;
        private readonly GameObject _root;
        private readonly Loop _rain;
        private readonly Loop _heavy;
        private readonly Loop _wind;
        private readonly AudioSource[] _thunderSources = new AudioSource[ThunderVoices];
        private readonly SmileWeatherGain[] _thunderGains = new SmileWeatherGain[ThunderVoices];
        private readonly float[] _thunderDue = new float[ThunderVoices];
        private readonly Vector3[] _thunderFrom = new Vector3[ThunderVoices];
        private readonly float[] _thunderFar = new float[ThunderVoices];
        private readonly float[] _thunderStrength = new float[ThunderVoices];
        private readonly bool[] _thunderWaiting = new bool[ThunderVoices];
        private AudioListener _listener;
        private float _shelter;
        private bool _underwater;

        private struct Loop
        {
            public AudioSource Source;
            public SmileWeatherGain Gain;
        }

        public SmileWeatherAudio(SmileWeatherSettings settings, Transform parent)
        {
            _settings = settings;
            _root = new GameObject("SmileWeather Audio");
            _root.transform.SetParent(parent, false);

            _rain = MakeLoop("Weather Rain", settings.RainLoop, settings.RainVolume);
            _heavy = MakeLoop("Weather Downpour", settings.RainHeavyLoop, settings.RainVolume);
            _wind = MakeLoop("Weather Wind", settings.WindLoop, settings.WindVolume);
            for (int i = 0; i < ThunderVoices; i++)
            {
                AudioSource source = MakeSource("Weather Thunder " + (i + 1), null, settings.ThunderVolume, false);
                source.minDistance = 200f;
                source.maxDistance = 2000f;
                _thunderSources[i] = source;
                _thunderGains[i] = source.gameObject.AddComponent<SmileWeatherGain>();
            }
        }

        public void Tick(in SmileWeatherState state, Camera camera, float shelter, bool underwater, float dt)
        {
            _shelter = shelter;
            _underwater = underwater;
            if (_listener == null || !_listener.isActiveAndEnabled) _listener = UnityEngine.Object.FindAnyObjectByType<AudioListener>();
            Transform ears = _listener != null ? _listener.transform : camera != null ? camera.transform : null;
            if (ears != null) _root.transform.position = ears.position;

            float rain = Mathf.Clamp01(state.Rain);
            float heavy = Mathf.Clamp01((rain - 0.45f) / 0.5f);
            float light = Mathf.Clamp01(rain * 2.2f) * (1f - 0.35f * heavy);
            float wind = Mathf.Clamp01((state.Wind - 1.1f) / 1.6f);

            float inside = underwater ? 0.15f : Mathf.Lerp(1f, 0.5f, shelter);
            float cutoff = underwater ? 500f : Mathf.Lerp(20000f, 1500f, shelter);
            Drive(_rain, light * inside, cutoff);
            Drive(_heavy, heavy * inside, cutoff);
            Drive(_wind, wind * (underwater ? 0.1f : Mathf.Lerp(1f, 0.6f, shelter)), underwater ? 500f : Mathf.Lerp(20000f, 2500f, shelter));

            for (int i = 0; i < ThunderVoices; i++)
            {
                if (!_thunderWaiting[i]) continue;
                _thunderDue[i] -= dt;
                if (_thunderDue[i] <= 0f) PlayThunder(i, ears);
            }
        }

        /// <summary>A strike happened: queue its thunder (the sound takes time to arrive).</summary>
        public void Thunder(Vector3 position, float distance, float strength)
        {
            AudioClip[] clips = _settings.Thunder;
            if (clips == null || clips.Length == 0) return;

            // A free voice, or the one that has waited the longest.
            int voice = -1;
            for (int i = 0; i < ThunderVoices; i++)
                if (!_thunderWaiting[i] && !_thunderSources[i].isPlaying) { voice = i; break; }
            if (voice < 0)
                for (int i = 0; i < ThunderVoices; i++)
                    if (!_thunderWaiting[i]) { voice = i; break; }
            if (voice < 0) return;

            Vector2 range = _settings.StrikeDistance;
            _thunderWaiting[voice] = true;
            _thunderDue[voice] = Mathf.Max(0.12f, distance / SpeedOfSound);
            _thunderFrom[voice] = position;
            _thunderFar[voice] = Mathf.InverseLerp(Mathf.Min(range.x, range.y), Mathf.Max(range.x, range.y), distance);
            _thunderStrength[voice] = strength;
        }

        public void Dispose()
        {
            if (_root != null) UnityEngine.Object.Destroy(_root);
        }

        private void PlayThunder(int voice, Transform ears)
        {
            _thunderWaiting[voice] = false;
            AudioClip[] clips = _settings.Thunder;
            if (clips == null || clips.Length == 0) return;
            AudioClip clip = clips[UnityEngine.Random.Range(0, clips.Length)];
            if (clip == null) return;

            float far = _thunderFar[voice];
            AudioSource source = _thunderSources[voice];
            SmileWeatherGain gain = _thunderGains[voice];
            if (ears != null)
            {
                // Heard from the side the strike was on, but kept close so its loudness is set here, not by distance.
                Vector3 towards = _thunderFrom[voice] - ears.position;
                towards.y = 0f;
                source.transform.position = ears.position + (towards.sqrMagnitude > 1f ? towards.normalized * 40f : Vector3.zero);
            }
            source.clip = clip;
            source.pitch = Mathf.Lerp(1.05f, 0.82f, far) * UnityEngine.Random.Range(0.94f, 1.06f);
            float loudness = Mathf.Lerp(1f, 0.3f, far) * Mathf.Lerp(0.6f, 1f, _thunderStrength[voice]);
            gain.Snap(loudness * (_underwater ? 0.25f : Mathf.Lerp(1f, 0.7f, _shelter)));
            gain.Cutoff = _underwater ? 400f : Mathf.Lerp(14000f, 900f, far) * Mathf.Lerp(1f, 0.5f, _shelter);
            source.Play();
        }

        private static void Drive(in Loop loop, float gain, float cutoff)
        {
            if (loop.Source == null) return;
            loop.Gain.Target = gain;
            loop.Gain.Cutoff = cutoff;
            bool wanted = gain > 0.001f;
            if (wanted && !loop.Source.isPlaying) loop.Source.Play();
            else if (!wanted && loop.Source.isPlaying && loop.Gain.Current < 0.001f) loop.Source.Stop();
        }

        private Loop MakeLoop(string name, AudioClip clip, float volume)
        {
            if (clip == null) return default;
            AudioSource source = MakeSource(name, clip, volume, true);
            return new Loop { Source = source, Gain = source.gameObject.AddComponent<SmileWeatherGain>() };
        }

        // Fully 3D but riding on the listener: the game's options treat 2D loops as music, and this is not music.
        private AudioSource MakeSource(string name, AudioClip clip, float volume, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            AudioSource source = go.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = loop;
            source.playOnAwake = false;
            source.volume = volume;
            source.spatialBlend = 1f;
            source.dopplerLevel = 0f;
            source.spread = 180f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.minDistance = 50f;
            source.maxDistance = 500f;
            source.priority = loop ? 96 : 64;
            return source;
        }
    }
}
