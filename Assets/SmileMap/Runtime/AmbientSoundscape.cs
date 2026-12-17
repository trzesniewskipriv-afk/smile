using System.Collections.Generic;
using UnityEngine;

namespace SmileMap
{
    /// <summary>
    /// Outdoor ambience: a 2D wind bed that swells with gusts, plus a 3D reed rustle that
    /// follows the reed clump (terrain tree instances) nearest to the listener.
    /// </summary>
    public class AmbientSoundscape : MonoBehaviour
    {
        [Header("Wind bed (2D)")]
        public AudioClip windBed;
        public AudioClip windGust;
        [Range(0, 1)] public float windBedVolume = 0.02f;
        [Range(0, 1)] public float gustVolume = 0.01f;
        public Vector2 gustInterval = new Vector2(6f, 16f);
        public float gustLength = 4f;

        [Header("Reed rustle (3D)")]
        public AudioClip reedRustle;
        [Range(0, 1)] public float reedVolume = 0.6f;
        public string reedPrefabName = "CommonReed";
        public float reedMaxDistance = 25f;

        AudioSource _bed, _gust, _reeds;
        readonly List<Vector3> _reedPositions = new List<Vector3>();
        float _nextGust, _gustStart = -100f, _nextReedSearch;
        Transform _listener;
        float _nextListenerSearch;
        Vector3 _reedTarget;

        void Start()
        {
            _bed = MakeSource("WindBed", windBed, 0f, windBedVolume);
            _gust = MakeSource("WindGust", windGust, 0f, 0f);
            // forest ambient loop removed for good (Dec 2026): "SFX Forest 1" sounded like raindrops - never play it again
            _reeds = MakeSource("ReedRustle", reedRustle, 1f, 0f);
            if (_reeds != null)
            {
                _reeds.rolloffMode = AudioRolloffMode.Linear;
                _reeds.minDistance = 2f;
                _reeds.maxDistance = reedMaxDistance;
                _reeds.spread = 120f;
            }
            CollectReeds();
            _nextGust = Time.time + Random.Range(gustInterval.x, gustInterval.y);
        }

        AudioSource MakeSource(string n, AudioClip clip, float spatial, float vol)
        {
            if (clip == null) return null;
            var go = new GameObject(n);
            go.transform.SetParent(transform, false);
            var s = go.AddComponent<AudioSource>();
            s.clip = clip; s.loop = true; s.playOnAwake = false;
            s.spatialBlend = spatial; s.volume = vol; s.dopplerLevel = 0f;
            s.time = Random.Range(0f, clip.length * 0.9f);   // don't always start at the same spot
            s.Play();
            return s;
        }

        void CollectReeds()
        {
            _reedPositions.Clear();
            foreach (var t in Terrain.activeTerrains)
            {
                var d = t.terrainData;
                var protos = d.treePrototypes;
                var isReed = new bool[protos.Length];
                for (int i = 0; i < protos.Length; i++)
                    isReed[i] = protos[i].prefab != null && protos[i].prefab.name.Contains(reedPrefabName);
                foreach (var inst in d.treeInstances)
                    if (inst.prototypeIndex < isReed.Length && isReed[inst.prototypeIndex])
                        _reedPositions.Add(t.GetPosition() + Vector3.Scale(inst.position, d.size) + Vector3.up * 1.5f);
            }
        }

        void Update()
        {
            if (_listener == null)
            {
                if (Time.time >= _nextListenerSearch)
                {
                    _nextListenerSearch = Time.time + 1f;
                    _listener ??= FindAnyObjectByType<AudioListener>()?.transform;
                }
            }

            // gusts: a slow swell of the second layer, also lifting the bed a little
            if (Time.time >= _nextGust)
            {
                _gustStart = Time.time;
                _nextGust = Time.time + gustLength + Random.Range(gustInterval.x, gustInterval.y);
            }
            float g = Mathf.Clamp01((Time.time - _gustStart) / gustLength);
            float gust = g >= 1f ? 0f : Mathf.Sin(g * Mathf.PI);   // 0 -> 1 -> 0
            if (_gust != null) _gust.volume = gustVolume * gust;
            if (_bed != null) _bed.volume = windBedVolume * (1f + 0.35f * gust);

            // reeds: snap the 3D source to the nearest clump, louder during gusts
            if (_reeds != null && _listener != null)
            {
                if (Time.time >= _nextReedSearch && _reedPositions.Count > 0)
                {
                    _nextReedSearch = Time.time + 0.5f;
                    Vector3 lp = _listener.position, best = Vector3.zero;
                    float bestD = float.MaxValue;
                    foreach (var p in _reedPositions)
                    {
                        float dd = (p - lp).sqrMagnitude;
                        if (dd < bestD) { bestD = dd; best = p; }
                    }
                    _reedTarget = best;
                }
                _reeds.transform.position = Vector3.Lerp(_reeds.transform.position, _reedTarget, Time.deltaTime * 2f);
                _reeds.volume = Mathf.MoveTowards(_reeds.volume,
                    _reedPositions.Count > 0 ? reedVolume * (0.6f + 0.4f * gust) : 0f, Time.deltaTime);
            }
        }
    }
}
