using UnityEngine;

namespace SmileMap
{
    /// <summary>
    /// The smashed toilet mech at the road's end still "talks": every so often it lets out a small,
    /// polite toot. Quiet and short on purpose ("like fart but silent, not gross").
    /// Only plays while the listener is near, so it costs nothing elsewhere on the map.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class SmileSoftToot : MonoBehaviour
    {
        [SerializeField] private AudioClip[] _clips;
        [SerializeField] private float _minDelay = 7f;
        [SerializeField] private float _maxDelay = 16f;
        [SerializeField] private float _hearDistance = 30f;
        [SerializeField, Range(0f, 1f)] private float _volume = 0.4f;
        [SerializeField] private Vector2 _pitchRange = new Vector2(0.9f, 1.12f);

        private AudioSource _source;
        private AudioListener _listener;
        private int _last = -1;

        private void Awake()
        {
            _source = GetComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = false;
            _source.spatialBlend = 1f;
            _source.rolloffMode = AudioRolloffMode.Linear;
            _source.minDistance = 2f;
            _source.maxDistance = _hearDistance;
            _source.dopplerLevel = 0f;
        }

        private void OnEnable() { _ = TootLoop(); }

        /// <summary>One toot right now, wherever Alex is (used for the "thank you" toot when he gets rescued).</summary>
        public void TootNow()
        {
            if (_clips == null || _clips.Length == 0 || !_source) return;
            _source.pitch = Random.Range(_pitchRange.x, _pitchRange.y);
            _source.PlayOneShot(_clips[Random.Range(0, _clips.Length)], _volume);
        }

        private async Awaitable TootLoop()
        {
            var token = destroyCancellationToken;
            try
            {
                while (!token.IsCancellationRequested && isActiveAndEnabled)
                {
                    await Awaitable.WaitForSecondsAsync(Random.Range(_minDelay, _maxDelay), token);
                    if (_clips == null || _clips.Length == 0) continue;
                    if (_listener == null || !_listener.isActiveAndEnabled) _listener = FindAnyObjectByType<AudioListener>();
                    if (_listener == null) continue;
                    if ((_listener.transform.position - transform.position).sqrMagnitude > _hearDistance * _hearDistance) continue;

                    int i = Random.Range(0, _clips.Length);
                    if (_clips.Length > 1 && i == _last) i = (i + 1) % _clips.Length; // never the same toot twice, it has standards
                    _last = i;
                    _source.pitch = Random.Range(_pitchRange.x, _pitchRange.y);
                    _source.PlayOneShot(_clips[i], _volume);
                }
            }
            catch (System.OperationCanceledException) { }
        }
    }
}
