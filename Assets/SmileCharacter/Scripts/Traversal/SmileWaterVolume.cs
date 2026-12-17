using System.Collections.Generic;
using UnityEngine;

namespace SmileCharacter
{
    /// <summary>
    /// Water Alex can swim in. Add to a GameObject with a BoxCollider that covers the water body:
    /// the TOP of the box is the water surface. Deeper than ~1.25 m above the feet = swimming.
    ///
    /// Lookup speed: the map has thousands of these boxes and several scripts ask "am I in water?" every frame.
    /// <see cref="At"/> therefore keeps each box's shape cached and sorted into a 32 m grid, so a question only
    /// looks at the few boxes around the point instead of all of them. Boxes that move or change size are noticed
    /// within about a second (a handful are re-checked every frame).
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public class SmileWaterVolume : MonoBehaviour
    {
        public static readonly List<SmileWaterVolume> All = new List<SmileWaterVolume>();
        [Tooltip("Water standing above this box's top that isn't part of it (flooded caves under the lake): added to depth readouts only.")]
        public float extraDepth;
        BoxCollider box;

        BoxCollider Box => box != null ? box : (box = GetComponent<BoxCollider>());

        void Awake() { box = GetComponent<BoxCollider>(); box.isTrigger = true; }
        void OnEnable() { if (box == null) box = GetComponent<BoxCollider>(); All.Add(this); _order = s_nextOrder++; _cached = false; s_dirty = true; }
        void OnDisable() { All.Remove(this); s_dirty = true; }

        public float SurfaceY => Box.bounds.max.y;

        public bool ContainsXZ(Vector3 p)
        {
            // works for rotated boxes too
            Vector3 l = transform.InverseTransformPoint(p) - Box.center;
            Vector3 h = Box.size * 0.5f;
            return Mathf.Abs(l.x) <= h.x && Mathf.Abs(l.z) <= h.z;
        }

        /// <summary>Water volume under/around a point (null if none). surfaceY = water level.</summary>
        public static SmileWaterVolume At(Vector3 p, out float surfaceY)
        {
            surfaceY = float.MinValue; SmileWaterVolume best = null;
            Sync();
            if (s_grid.TryGetValue(Key(Cell(p.x), Cell(p.z)), out var list))
                for (int i = 0; i < list.Count; i++) list[i].Test(p, ref best, ref surfaceY);
            for (int i = 0; i < s_loose.Count; i++) s_loose[i].Test(p, ref best, ref surfaceY);
            return best;
        }

        // ================================================================ cached lookup
        const float CellSize = 32f;
        const int MaxCellsPerVolume = 1024;   // bigger than this (or tilted): kept in a short "always check" list instead
        const int RecheckPerFrame = 24;       // boxes compared against their cached shape each frame

        static readonly Dictionary<long, List<SmileWaterVolume>> s_grid = new Dictionary<long, List<SmileWaterVolume>>();
        static readonly List<SmileWaterVolume> s_loose = new List<SmileWaterVolume>();
        static bool s_dirty = true;
        static int s_nextOrder, s_cursor, s_lastFrame = -1;

        Transform _tf;
        Matrix4x4 _l2w, _w2l;
        Vector3 _center, _half;
        float _topY, _bottomY;
        int _x0, _x1, _z0, _z1, _order;
        bool _cached, _loose;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetLookup()
        {
            foreach (var kv in s_grid) kv.Value.Clear();
            s_loose.Clear();
            s_dirty = true; s_cursor = 0; s_lastFrame = -1;
        }

        static int Cell(float v) => Mathf.FloorToInt(v / CellSize);
        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        /// <summary>Same test as the old loop over every box, on the cached shape (no engine calls).</summary>
        void Test(Vector3 p, ref SmileWaterVolume best, ref float surfaceY)
        {
            Vector3 l = _w2l.MultiplyPoint3x4(p) - _center;
            if (!(Mathf.Abs(l.x) <= _half.x && Mathf.Abs(l.z) <= _half.z)) return;
            float s = _topY;
            if (p.y > s + 0.5f || p.y < _bottomY - 0.5f) return;
            // highest surface wins; equal surfaces: the box that was enabled first, as before
            if (s > surfaceY || (s == surfaceY && (object)best != null && _order < best._order)) { surfaceY = s; best = this; }
        }

        static void Sync()
        {
            int frame = Time.frameCount;
            if (frame != s_lastFrame)
            {
                s_lastFrame = frame;
                int n = All.Count;
                for (int i = 0; i < RecheckPerFrame && i < n; i++)
                {
                    if (s_cursor >= n) s_cursor = 0;
                    var w = All[s_cursor++];
                    if (w != null && w._cached && w.Changed()) { w._cached = false; s_dirty = true; }
                }
            }
            if (s_dirty) Rebuild();
        }

        bool Changed()
        {
            var b = Box;
            return !_tf.localToWorldMatrix.Equals(_l2w) || !b.center.Equals(_center) || !(b.size * 0.5f).Equals(_half);
        }

        static void Rebuild()
        {
            s_dirty = false;
            foreach (var kv in s_grid) kv.Value.Clear();
            s_loose.Clear();
            for (int i = 0; i < All.Count; i++)
            {
                var w = All[i];
                if (w == null) continue;
                if (!w._cached) w.Cache();
                if (w._loose) { s_loose.Add(w); continue; }
                for (int z = w._z0; z <= w._z1; z++)
                for (int x = w._x0; x <= w._x1; x++)
                {
                    long key = Key(x, z);
                    if (!s_grid.TryGetValue(key, out var list)) s_grid[key] = list = new List<SmileWaterVolume>(8);
                    list.Add(w);
                }
            }
        }

        void Cache()
        {
            _cached = true;
            if (_tf == null) _tf = transform;
            var b = Box;
            _l2w = _tf.localToWorldMatrix; _w2l = _tf.worldToLocalMatrix;
            _center = b.center; _half = b.size * 0.5f;

            // world box around the 8 corners: its top is the water surface (same numbers as the collider's bounds)
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var c = _l2w.MultiplyPoint3x4(_center + new Vector3((i & 1) == 0 ? -_half.x : _half.x, (i & 2) == 0 ? -_half.y : _half.y, (i & 4) == 0 ? -_half.z : _half.z));
                if (c.x < minX) minX = c.x; if (c.x > maxX) maxX = c.x;
                if (c.y < minY) minY = c.y; if (c.y > maxY) maxY = c.y;
                if (c.z < minZ) minZ = c.z; if (c.z > maxZ) maxZ = c.z;
            }
            _topY = maxY; _bottomY = minY;

            // Upright boxes (any turn around the vertical axis) cover a fixed patch of ground: grid them.
            // Tilted ones do not (their "inside" depends on height), so they are simply checked on every question.
            float tilt = _l2w.m01 * _l2w.m01 + _l2w.m21 * _l2w.m21;
            bool upright = _l2w.m11 != 0f && tilt <= 1e-8f * _l2w.m11 * _l2w.m11;
            bool finite = !(float.IsNaN(minX) || float.IsNaN(minZ) || float.IsNaN(maxX) || float.IsNaN(maxZ) || float.IsInfinity(minX) || float.IsInfinity(minZ) || float.IsInfinity(maxX) || float.IsInfinity(maxZ));
            _loose = !upright || !finite || maxX < minX || maxZ < minZ;
            if (_loose) return;
            const float margin = 0.05f;
            _x0 = Cell(minX - margin); _x1 = Cell(maxX + margin);
            _z0 = Cell(minZ - margin); _z1 = Cell(maxZ + margin);
            if ((long)(_x1 - _x0 + 1) * (_z1 - _z0 + 1) > MaxCellsPerVolume) _loose = true;
        }

        void OnDrawGizmos()
        {
            var b = GetComponent<BoxCollider>(); if (b == null) return;
            Gizmos.color = new Color(0.2f, 0.5f, 1f, 0.25f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawCube(b.center, b.size);
        }
    }
}
