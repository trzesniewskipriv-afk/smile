using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Jobs;
using UnityEngine.SceneManagement;

namespace SmileMap
{
    /// <summary>
    /// Replaces the plant packs' BillboardScript (one Update per plant billboard, ~23k of them in the flooded
    /// caves and river cave) with one Burst job. Same rotation rules as BillboardScript, but it only runs when
    /// the camera actually turned or moved, and only touches billboards within <see cref="MaxDistance"/>.
    /// The original components are disabled, not removed: disabling this batcher switches them back on.
    /// Opt out with PlayerPrefs "SmileBillboards.Disabled" = 1.
    /// </summary>
    [DefaultExecutionOrder(1000)]   // after cameras have moved in their LateUpdate
    public sealed class SmileBillboardBatcher : MonoBehaviour
    {
        public const string DisabledPrefKey = "SmileBillboards.Disabled";
        private const float MaxDistance = 160f;      // plant billboard LODs are invisible past this anyway
        private const float TurnThreshold = 0.3f;    // degrees of camera turn before we bother
        private const float MoveThreshold = 0.25f;   // metres of camera travel before we bother

        private static SmileBillboardBatcher s_instance;

        private enum Mode : byte { FollowCameraTilt, FaceCameraYaw, LookAt }

        private readonly List<Behaviour> _disabled = new List<Behaviour>();
        private readonly List<Transform> _pending = new List<Transform>();
        private readonly List<Entry> _pendingData = new List<Entry>();
        private TransformAccessArray _transforms;
        private NativeArray<Entry> _entries;
        private Camera _camera;
        private Vector3 _lastCamPos = new Vector3(1e9f, 0f, 0f);
        private Vector3 _lastCamEuler;
        private bool _dirtyArrays;

        private struct Entry
        {
            public float3 Position;
            public float A, B;   // FollowCameraTilt: A = parent yaw. FaceCameraYaw: A = own pitch, B = own roll.
            public Mode Mode;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (s_instance != null || PlayerPrefs.GetInt(DisabledPrefKey, 0) == 1) return;
            var go = new GameObject("[Smile Billboard Batcher]");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<SmileBillboardBatcher>();
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            Adopt();
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            // undo path: give every plant its own BillboardScript back
            foreach (var b in _disabled) if (b != null) b.enabled = true;
            _disabled.Clear();
            _pending.Clear();
            _pendingData.Clear();
            if (_transforms.isCreated) _transforms.Dispose();
            if (_entries.IsCreated) _entries.Dispose();
        }

        private void OnDestroy() { if (s_instance == this) s_instance = null; }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Adopt();

        /// <summary>Takes over every enabled BillboardScript (both plant packs) that is not adopted yet.</summary>
        private void Adopt()
        {
            int before = _disabled.Count;
            foreach (var b in FindObjectsByType<BillboardScript>(FindObjectsInactive.Include))
                if (b.enabled) Take(b, b.lockUpAxis);
            foreach (var b in FindObjectsByType<SplashOfColorLite.BillboardScript>(FindObjectsInactive.Include))
                if (b.enabled) Take(b, b.lockUpAxis);
            if (_disabled.Count != before)
            {
                _dirtyArrays = true;
                _lastCamPos = new Vector3(1e9f, 0f, 0f);   // force one full pass
            }
        }

        private void Take(Behaviour b, bool lockUp)
        {
            Transform t = b.transform, parent = t.parent;
            if (parent == null && lockUp) return;   // BillboardScript would throw here; leave it alone
            var e = new Entry { Position = t.position };
            if (!lockUp) e.Mode = Mode.LookAt;
            else if (parent.eulerAngles == Vector3.zero)
            {
                // BillboardScript.Start copies the parent's (zero) rotation, so its own pitch/roll stay 0
                e.Mode = Mode.FaceCameraYaw;
            }
            else
            {
                e.Mode = Mode.FollowCameraTilt;
                e.A = parent.eulerAngles.y;   // plants never turn, so the parent yaw is read once
            }
            b.enabled = false;
            _disabled.Add(b);
            _pending.Add(t);
            _pendingData.Add(e);
        }

        private void RebuildArrays()
        {
            _dirtyArrays = false;
            // drop plants that were destroyed since
            for (int i = _pending.Count - 1; i >= 0; i--)
                if (_pending[i] == null) { _pending.RemoveAt(i); _pendingData.RemoveAt(i); }
            if (_transforms.isCreated) _transforms.Dispose();
            if (_entries.IsCreated) _entries.Dispose();
            _transforms = new TransformAccessArray(_pending.ToArray());
            _entries = new NativeArray<Entry>(_pendingData.ToArray(), Allocator.Persistent);
        }

        private void LateUpdate()
        {
            if (_pending.Count == 0) return;
            if (_dirtyArrays) RebuildArrays();
            if (_camera == null || !_camera.isActiveAndEnabled) { _camera = Camera.main; if (_camera == null) return; }

            Transform cam = _camera.transform;
            Vector3 pos = cam.position, euler = cam.eulerAngles;
            bool turned = Mathf.Abs(Mathf.DeltaAngle(euler.x, _lastCamEuler.x)) > TurnThreshold
                          || Mathf.Abs(Mathf.DeltaAngle(euler.y, _lastCamEuler.y)) > TurnThreshold
                          || Mathf.Abs(Mathf.DeltaAngle(euler.z, _lastCamEuler.z)) > TurnThreshold;
            if (!turned && (pos - _lastCamPos).sqrMagnitude < MoveThreshold * MoveThreshold) return;   // camera still: nothing to do
            _lastCamPos = pos;
            _lastCamEuler = euler;

            new FaceJob
            {
                Entries = _entries,
                CamPos = pos,
                CamEulerRad = math.radians((float3)euler),
                MaxDistSq = MaxDistance * MaxDistance,
            }.Schedule(_transforms).Complete();
        }

        [BurstCompile]
        private struct FaceJob : IJobParallelForTransform
        {
            [ReadOnly] public NativeArray<Entry> Entries;
            public float3 CamPos, CamEulerRad;
            public float MaxDistSq;

            public void Execute(int index, TransformAccess transform)
            {
                Entry e = Entries[index];
                if (math.distancesq(e.Position, CamPos) > MaxDistSq) return;   // too far to see: don't touch it
                switch (e.Mode)
                {
                    case Mode.FollowCameraTilt:
                        transform.rotation = quaternion.EulerZXY(CamEulerRad.x, math.radians(e.A), CamEulerRad.z);
                        break;
                    case Mode.FaceCameraYaw:
                        transform.rotation = quaternion.EulerZXY(math.radians(e.A), CamEulerRad.y + math.PI, math.radians(e.B));
                        break;
                    default:
                        float3 to = CamPos - e.Position;
                        if (math.lengthsq(to) > 1e-6f) transform.rotation = quaternion.LookRotationSafe(to, math.up());
                        break;
                }
            }
        }
    }
}
