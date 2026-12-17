using System.Collections.Generic;
using UnityEngine;

namespace SmileMap
{
    /// <summary>
    /// Plays a looping set of pre-baked mesh frames (wing flaps / tail swims) on a MeshFilter.
    /// Replaces the NVJOB Boids vertex-animation shaders, which are built-in pipeline surface shaders
    /// and do not render in HDRP. Frames are baked in the editor by Tools > Smile Map > Add New Asset Pack Nature.
    /// Every instance starts at a random phase and plays at a slightly random speed so flocks never flap in sync.
    ///
    /// Performance: instances do not have their own Update(). One hidden driver ticks all of them in a single
    /// loop. Each instance picks how soon it needs its next tick: every frame up close, less often far away,
    /// and only now and then while no camera sees it. The pose is derived from time, so a skipped tick never
    /// puts a bird out of step; it just shows the right pose a frame or two later.
    /// </summary>
    [DisallowMultipleComponent]
    public class BakedMeshFlipbook : MonoBehaviour
    {
        public Mesh[] frames;
        [Tooltip("Full flap / swim cycles per second.")]
        public float cyclesPerSecond = 1.6f;
        [Range(0f, 0.5f)] public float speedJitter = 0.2f;

        static readonly List<BakedMeshFlipbook> active = new List<BakedMeshFlipbook>();
        static FlipbookDriver driver;

        // Distance bands (metres) and how many frames to wait between ticks in each.
        const float NearSqr = 50f * 50f, MidSqr = 150f * 150f, FarSqr = 400f * 400f;
        const int NearEvery = 1, MidEvery = 2, FarEvery = 3, VeryFarEvery = 5, HiddenEvery = 6;

        MeshFilter filter;
        Renderer rend;
        Transform tr;
        float offset, speed;
        int lastFrame = -1;
        int index = -1;
        int nextTick;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            active.Clear();
            driver = null;
        }

        void Awake()
        {
            filter = GetComponent<MeshFilter>();
            rend = GetComponent<Renderer>();
            tr = transform;
            offset = Random.value;
            speed = cyclesPerSecond * (1f + Random.Range(-speedJitter, speedJitter));
            nextTick = Random.Range(0, HiddenEvery); // spread the work over frames
        }

        void OnEnable()
        {
            if (index >= 0) return;
            index = active.Count;
            active.Add(this);
            if (driver == null)
            {
                var go = new GameObject("BakedMeshFlipbook Driver") { hideFlags = HideFlags.HideInHierarchy };
                DontDestroyOnLoad(go);
                driver = go.AddComponent<FlipbookDriver>();
            }
        }

        void OnDisable()
        {
            if (index < 0) return;
            int last = active.Count - 1;
            BakedMeshFlipbook moved = active[last];
            active[index] = moved;
            moved.index = index;
            active.RemoveAt(last);
            index = -1;
        }

        void Tick(float time, int frame, Vector3 camPos, bool hasCam)
        {
            if (frame < nextTick) return;
            if (filter == null || frames == null || frames.Length == 0) { nextTick = int.MaxValue; return; }

            if (lastFrame >= 0 && rend != null && !rend.isVisible)
            {
                nextTick = frame + HiddenEvery;
                return;
            }

            int every = NearEvery;
            if (hasCam)
            {
                float d = (tr.position - camPos).sqrMagnitude;
                every = d < NearSqr ? NearEvery : d < MidSqr ? MidEvery : d < FarSqr ? FarEvery : VeryFarEvery;
            }
            nextTick = frame + every;

            float phase = time * speed + offset;
            phase -= Mathf.Floor(phase);
            int f = Mathf.Min((int)(phase * frames.Length), frames.Length - 1);
            if (f == lastFrame) return;
            lastFrame = f;
            filter.sharedMesh = frames[f];
        }

        internal static void TickAll()
        {
            float t = Time.time;
            int frame = Time.frameCount;
            Camera cam = Camera.main;
            bool hasCam = cam != null;
            Vector3 camPos = hasCam ? cam.transform.position : Vector3.zero;
            for (int i = 0; i < active.Count; i++) active[i].Tick(t, frame, camPos, hasCam);
        }
    }

    /// <summary>Hidden runtime helper that ticks every BakedMeshFlipbook once per frame.</summary>
    [AddComponentMenu("")]
    public sealed class FlipbookDriver : MonoBehaviour
    {
        void Update() => BakedMeshFlipbook.TickAll();
    }
}
