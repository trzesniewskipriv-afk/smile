using System.Collections.Generic;
using UnityEngine;

namespace SmileMind
{
    /// <summary>Where a screen fits on the front of a robot, in a <see cref="MindBodyProbe"/>'s frame (metres).</summary>
    public struct MindScreenSpot
    {
        /// <summary>Middle of the screen, on the plane that touches the body's most forward point there.</summary>
        public Vector3 centre;
        public float width, height;
        /// <summary>How far the body's surface falls away behind that plane (the casing is made this deep).</summary>
        public float depth;
        /// <summary>The body part or bone under the screen (null when nothing was hit).</summary>
        public Transform anchor;
        /// <summary>False = nothing solid was found: the spot is just the front of the bounding box.</summary>
        public bool onBody;
    }

    /// <summary>Where two bare eyes (no screen around them) sit on a robot's face, in a <see cref="MindBodyProbe"/>'s frame (metres).</summary>
    public struct MindEyePair
    {
        /// <summary>The middle of each eye, just in front of the surface under it (left = towards -x).</summary>
        public Vector3 left, right;
        /// <summary>Which way each eye faces: the surface's outward direction under it, kept within reach of straight ahead.</summary>
        public Vector3 normalL, normalR;
        /// <summary>Width of one eye.</summary>
        public float size;
        /// <summary>The body part or bone under the eyes (null when nothing was hit).</summary>
        public Transform anchor;
        /// <summary>False = nothing solid was found: the eyes just float at the front of the bounding box.</summary>
        public bool onBody;
    }

    /// <summary>
    /// Placement helpers for things stuck onto a robot's body (the MindEyes screen): its mesh bounds and the real point
    /// on its front surface. Pure static, nothing in the scene.
    /// </summary>
    public static class MindPlacement
    {
        const int WX = 7, WY = 5;   // sample points across a candidate screen
        const int SX = 3, SY = 3;   // how many sample steps the screen may slide each way to find a better spot
        static readonly float[] s_depth = new float[(WX + 2 * SX) * (WY + 2 * SY)];
        static readonly List<float> s_sorted = new List<float>(96);
        static readonly Dictionary<Transform, int> s_votes = new Dictionary<Transform, int>();

        /// <summary>
        /// Finds where a screen of about <paramref name="width"/> metres fits on the robot's front, near the preferred
        /// point (<paramref name="prefX"/>, <paramref name="prefY"/> in the probe's frame). It looks at the body from
        /// straight ahead on a grid, slides the screen to where the most surface sits right behind it (sideways slides
        /// cost more: a face belongs in the middle), and shrinks it when the body is narrower than asked. The screen
        /// plane goes in front of the most forward point under it, so no part of the body pokes through.
        /// </summary>
        public static MindScreenSpot FindScreenSpot(MindBodyProbe probe, float prefX, float prefY, float width, float aspect, float minWidth)
        {
            Bounds b = probe.Bounds;
            float w = Mathf.Max(width, minWidth);
            var spot = new MindScreenSpot { centre = new Vector3(prefX, prefY, b.max.z), width = w, height = w * aspect, depth = 0.02f };
            int gx = WX + 2 * SX, gy = WY + 2 * SY, n = WX * WY;
            bool recentred = false;
            for (int attempt = 0; attempt < 6; attempt++)
            {
                float h = w * aspect, dx = w / (WX - 1), dy = h / (WY - 1);
                float x0 = prefX - dx * (gx - 1) * 0.5f, y0 = prefY - dy * (gy - 1) * 0.5f;
                for (int iy = 0; iy < gy; iy++)
                    for (int ix = 0; ix < gx; ix++)
                        s_depth[iy * gx + ix] = probe.Cast(x0 + ix * dx, y0 + iy * dy, out float z) ? z : float.NaN;

                float tol = Mathf.Max(0.02f, w * 0.14f);
                float best = float.NegativeInfinity, bestNear = 0f, bestHits = 0f;
                int bx = SX, by = SY;
                for (int oy = 0; oy <= 2 * SY; oy++)
                    for (int ox = 0; ox <= 2 * SX; ox++)
                    {
                        s_sorted.Clear();
                        for (int j = 0; j < WY; j++)
                            for (int i = 0; i < WX; i++)
                            {
                                float z = s_depth[(oy + j) * gx + ox + i];
                                if (!float.IsNaN(z)) s_sorted.Add(z);
                            }
                        int hits = s_sorted.Count;
                        if (hits == 0) continue;
                        s_sorted.Sort();
                        float zref = s_sorted[Mathf.Min(hits - 1, Mathf.CeilToInt(0.9f * (hits - 1)))];   // thin antennas don't count as "the front"
                        int near = 0;
                        for (int i = 0; i < hits; i++) if (s_sorted[i] >= zref - tol) near++;
                        bool mid = !float.IsNaN(s_depth[(oy + WY / 2) * gx + ox + WX / 2]);
                        float slide = Mathf.Abs(ox - SX) * 1.5f + Mathf.Abs(oy - SY);
                        float score = (float)near / n + 0.4f * hits / n + (mid ? 0.15f : 0f) - 0.07f * slide;
                        if (score > best) { best = score; bestNear = (float)near / n; bestHits = (float)hits / n; bx = ox; by = oy; }
                    }

                if (!recentred && bestHits < 0.3f)
                {
                    // the preferred point hangs in thin air (between legs, beside an off-centre body): start again from the nearest bit of body
                    recentred = true;
                    if (Nearest(probe, b, ref prefX, ref prefY)) continue;
                }

                bool last = attempt == 5 || w <= minWidth * 1.001f;
                if (best > float.NegativeInfinity && ((bestHits >= 0.7f && bestNear >= 0.45f) || last))
                {
                    float cx = x0 + (bx + (WX - 1) * 0.5f) * dx, cy = y0 + (by + (WY - 1) * 0.5f) * dy;
                    Refine(probe, cx, cy, w, h, tol, ref spot);
                    return spot;
                }
                if (last) break;
                w = Mathf.Max(minWidth, w * 0.82f);
            }
            return spot;   // nothing solid anywhere near: the front of the bounding box will have to do
        }

        /// <summary>Centre to centre distance of two bare eyes, in eye widths.</summary>
        public const float EyeSpacing = 1.3f;
        /// <summary>How far a bare eye may glance sideways / up and down, in eye widths (the eyes move over the surface).</summary>
        public const float EyeGlanceX = 0.2f, EyeGlanceY = 0.15f;
        const float EyeReach = 0.65f;   // half an eye, plus the most a mood makes it grow (alert: x1.3)
        const float MaxEyeTurn = 40f;   // degrees: a bare eye on a strongly curved spot still faces mostly forward

        /// <summary>
        /// Finds where two bare eyes of about <paramref name="size"/> metres each fit on the surface near the preferred
        /// point between them (<paramref name="prefX"/>, <paramref name="prefY"/> in the probe's frame): each eye on
        /// solid surface without a step under it, shrinking them when the face is smaller than asked. Each eye is turned
        /// to lie flat on the surface under it and lifted just enough that no bump of the surface pokes through it, even
        /// when it glances around.
        /// </summary>
        public static MindEyePair FindEyePair(MindBodyProbe probe, float prefX, float prefY, float size, float minSize, float spacing = EyeSpacing)
        {
            Bounds b = probe.Bounds;
            float s = Mathf.Max(size, minSize);
            var pair = new MindEyePair
            {
                left = new Vector3(prefX - s * spacing * 0.5f, prefY, b.max.z + 0.002f),
                right = new Vector3(prefX + s * spacing * 0.5f, prefY, b.max.z + 0.002f),
                normalL = Vector3.forward, normalR = Vector3.forward, size = s
            };
            if (!probe.Cast(prefX, prefY, out _) && !Nearest(probe, b, ref prefX, ref prefY)) return pair;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                float half = s * spacing * 0.5f;
                bool last = attempt == 9 || s <= minSize * 1.001f;
                if ((EyeFits(probe, prefX - half, prefY, s) && EyeFits(probe, prefX + half, prefY, s)) || last)
                {
                    pair.size = s;
                    pair.onBody = PlaceEye(probe, prefX - half, prefY, s, out pair.left, out pair.normalL)
                                & PlaceEye(probe, prefX + half, prefY, s, out pair.right, out pair.normalR);
                    pair.anchor = EyeAnchor(probe, prefX, prefY, half, s);
                    return pair;
                }
                s = Mathf.Max(minSize, s * 0.85f);
            }
            return pair;
        }

        /// <summary>Is there solid surface everywhere under an eye at (x, y), without a step or an edge?</summary>
        static bool EyeFits(MindBodyProbe probe, float x, float y, float s)
        {
            float lo = float.PositiveInfinity, hi = float.NegativeInfinity;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    if (!probe.Cast(x + i * s * (EyeReach + EyeGlanceX), y + j * s * (EyeReach + EyeGlanceY), out float z)) return false;
                    lo = Mathf.Min(lo, z);
                    hi = Mathf.Max(hi, z);
                }
            return hi - lo < s * 1.2f;   // a face curves away at the sides: only a real step or edge counts
        }

        /// <summary>One bare eye: turned to the surface under it and lifted until nothing pokes through it.</summary>
        static bool PlaceEye(MindBodyProbe probe, float x, float y, float s, out Vector3 centre, out Vector3 normal)
        {
            normal = Vector3.forward;
            if (!probe.Cast(x, y, out float zc))
            {
                centre = new Vector3(x, y, probe.Bounds.max.z + 0.002f);
                return false;
            }
            float h = s * 0.3f;
            if (probe.Cast(x + h, y, out float zr) && probe.Cast(x - h, y, out float zl) && probe.Cast(x, y + h, out float zu) && probe.Cast(x, y - h, out float zd))
            {
                var n = new Vector3(-(zr - zl) / (2f * h), -(zu - zd) / (2f * h), 1f).normalized;
                normal = Vector3.RotateTowards(Vector3.forward, n, MaxEyeTurn * Mathf.Deg2Rad, 0f);
            }
            // the eye's plane through the surface point; then pushed forward past every bit of surface under it
            float lift = 0f;
            for (int j = -2; j <= 2; j++)
                for (int i = -2; i <= 2; i++)
                {
                    float px = x + i * 0.5f * s * (EyeReach + EyeGlanceX), py = y + j * 0.5f * s * (EyeReach + EyeGlanceY);
                    if (!probe.Cast(px, py, out float z)) continue;
                    float plane = zc - (normal.x * (px - x) + normal.y * (py - y)) / Mathf.Max(0.2f, normal.z);
                    lift = Mathf.Max(lift, z - plane);
                }
            centre = new Vector3(x, y, zc + lift + Mathf.Max(0.0015f, s * 0.04f));
            return true;
        }

        /// <summary>The body part or bone that most of the surface under both eyes belongs to.</summary>
        static Transform EyeAnchor(MindBodyProbe probe, float cx, float cy, float half, float s)
        {
            s_votes.Clear();
            Transform anchor = null;
            int most = 0;
            for (int side = -1; side <= 1; side += 2)
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        if (!probe.Cast(cx + side * half + i * s * 0.4f, cy + j * s * 0.4f, out _, out int part, out int tri)) continue;
                        Transform a = probe.Anchor(part, tri);
                        if (!a) continue;
                        s_votes.TryGetValue(a, out int c);
                        s_votes[a] = ++c;
                        if (c > most) { most = c; anchor = a; }
                    }
            s_votes.Clear();
            return anchor;
        }

        /// <summary>Moves (x, y) onto the bit of body nearest to it, seen from the front. False when the body can't be seen at all.</summary>
        static bool Nearest(MindBodyProbe probe, Bounds b, ref float x, ref float y)
        {
            const int N = 13;
            float best = float.PositiveInfinity, bx = x, by = y;
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++)
                {
                    float px = Mathf.Lerp(b.min.x, b.max.x, (i + 0.5f) / N), py = Mathf.Lerp(b.min.y, b.max.y, (j + 0.5f) / N);
                    if (!probe.Cast(px, py, out _)) continue;
                    float d = (px - x) * (px - x) + (py - y) * (py - y);
                    if (d < best) { best = d; bx = px; by = py; }
                }
            if (best == float.PositiveInfinity) return false;
            x = bx; y = by;
            return true;
        }

        /// <summary>A closer look at the chosen spot: exact plane, casing depth and which body part carries the screen.</summary>
        static void Refine(MindBodyProbe probe, float cx, float cy, float w, float h, float tol, ref MindScreenSpot spot)
        {
            const int NX = 11, NY = 7;
            s_sorted.Clear();
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++)
                    if (probe.Cast(cx + (i / (NX - 1f) - 0.5f) * w, cy + (j / (NY - 1f) - 0.5f) * h, out float z)) s_sorted.Add(z);
            int hits = s_sorted.Count;
            if (hits == 0) return;
            s_sorted.Sort();
            float zmax = s_sorted[hits - 1];
            float z90 = s_sorted[Mathf.Min(hits - 1, Mathf.CeilToInt(0.9f * (hits - 1)))];
            float zPlane = zmax - z90 > 0.5f * w ? z90 : zmax;   // a gun barrel far out in front may cross the screen; a knob or a nose may not poke through it
            float zBack = s_sorted[Mathf.FloorToInt(0.25f * (hits - 1))];

            s_votes.Clear();
            Transform anchor = null;
            int most = 0;
            for (int j = 0; j < NY; j++)
                for (int i = 0; i < NX; i++)
                {
                    if (!probe.Cast(cx + (i / (NX - 1f) - 0.5f) * w, cy + (j / (NY - 1f) - 0.5f) * h, out float z, out int part, out int tri)) continue;
                    if (z < zPlane - tol * 1.5f || z > zPlane + 0.001f) continue;   // only the surface right behind the screen gets a say
                    Transform a = probe.Anchor(part, tri);
                    if (!a) continue;
                    s_votes.TryGetValue(a, out int c);
                    s_votes[a] = ++c;
                    if (c > most) { most = c; anchor = a; }
                }
            s_votes.Clear();

            spot.centre = new Vector3(cx, cy, zPlane);
            spot.width = w;
            spot.height = h;
            spot.depth = Mathf.Clamp(zPlane - zBack, 0.015f, 0.3f * w);
            spot.anchor = anchor;
            spot.onBody = true;
        }

        /// <summary>
        /// The point on the robot's real front surface at <paramref name="heightFrac"/> of its height (in
        /// <paramref name="space"/>'s local space): a ray from the front against temporary colliders made from its meshes.
        /// Falls back to the front of the bounding box if the ray misses. Runs once per robot at start (it allocates).
        /// </summary>
        public static Vector3 FrontSurface(GameObject root, Transform space, Bounds lb, float heightFrac, out bool hit)
        {
            Vector3 fallback = new Vector3(lb.center.x, Mathf.Lerp(lb.min.y, lb.max.y, heightFrac), lb.max.z);
            hit = false;
            var temps = new List<Object>();
            try
            {
                var cols = new List<Collider>();
                foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
                {
                    if (!mf.sharedMesh || MindBodyProbe.IsMindPart(mf.transform, root.transform)) continue;
                    var go = new GameObject("probe") { hideFlags = HideFlags.HideAndDontSave };
                    temps.Add(go);
                    go.transform.SetPositionAndRotation(mf.transform.position, mf.transform.rotation);
                    go.transform.localScale = mf.transform.lossyScale;
                    var mc = go.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; cols.Add(mc);
                }
                foreach (var sk in root.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    if (!sk.sharedMesh) continue;
                    var baked = new Mesh(); temps.Add(baked);
                    sk.BakeMesh(baked, true);
                    var go = new GameObject("probe") { hideFlags = HideFlags.HideAndDontSave };
                    temps.Add(go);
                    go.transform.SetPositionAndRotation(sk.transform.position, sk.transform.rotation);
                    go.transform.localScale = sk.transform.lossyScale;   // the baked mesh is in the renderer's local space: it needs the scale too
                    var mc = go.AddComponent<MeshCollider>(); mc.sharedMesh = baked; cols.Add(mc);
                }
                Physics.SyncTransforms();
                Vector3 from = space.TransformPoint(new Vector3(fallback.x, fallback.y, lb.max.z + 1f));
                var ray = new Ray(from, -space.forward);
                float best = float.PositiveInfinity; Vector3 p = default;
                foreach (var c in cols)
                    if (c.Raycast(ray, out var rh, lb.size.z + 2f) && rh.distance < best) { best = rh.distance; p = rh.point; }
                if (best < float.PositiveInfinity) { hit = true; return space.InverseTransformPoint(p); }
            }
            catch (System.Exception) { }   // unreadable meshes etc.: use the bounding box
            finally { foreach (var t in temps) if (t) Object.DestroyImmediate(t); }   // gone before the next physics step
            return fallback;
        }

        /// <summary>The robot's mesh bounds in <paramref name="space"/>'s local space (tighter than world boxes).</summary>
        public static bool LocalBounds(GameObject root, Transform space, out Bounds b)
        {
            b = default;
            bool any = false;
            Matrix4x4 toLocal = space.worldToLocalMatrix;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
                if (mf.sharedMesh && !MindBodyProbe.IsMindPart(mf.transform, root.transform)) Add(ref b, ref any, toLocal * mf.transform.localToWorldMatrix, mf.sharedMesh.bounds);
            // skinned meshes: their localBounds are relative to the rig's root bone, not their own transform (tall rigged
            // robots ended up measured at their feet), so use the renderer's real world bounds instead
            foreach (var sk in root.GetComponentsInChildren<SkinnedMeshRenderer>())
                if (sk.sharedMesh) Add(ref b, ref any, toLocal, sk.bounds);
            return any;
        }

        internal static void Add(ref Bounds b, ref bool any, Matrix4x4 m, Bounds mb)
        {
            Vector3 c = mb.center, e = mb.extents;
            for (int i = 0; i < 8; i++)
            {
                var p = m.MultiplyPoint3x4(c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; } else b.Encapsulate(p);
            }
        }
    }

    /// <summary>
    /// Temporary "feelers" for a robot's body in the pose it has right now: one throw-away collider per visible mesh
    /// (skinned meshes are baked first), plus the body's bounds in a frame of your choice (origin + rotation, metres).
    /// <see cref="Cast(float, float, out float)"/> looks at the body from straight ahead; <see cref="Anchor"/> says which
    /// body part or bone a hit belongs to. Always <see cref="Dispose"/> it (use a using block): the colliders must be
    /// gone before the next physics step. It allocates, so use it once per robot, never per frame.
    /// </summary>
    public sealed class MindBodyProbe : System.IDisposable
    {
        struct Part
        {
            public Collider col;
            public Transform rigid;            // a plain mesh: the part itself carries whatever is stuck on it
            public SkinnedMeshRenderer skin;   // a skinned mesh: the bone under the hit carries it
            public Mesh baked;
            public int[] tris;
            public BoneWeight[] weights;
            public bool looked;
        }

        readonly List<Part> _parts = new List<Part>(8);
        readonly List<Object> _temps = new List<Object>(16);
        readonly Vector3 _origin;
        readonly Quaternion _rot;
        readonly Matrix4x4 _toFrame;
        Bounds _bounds;
        bool _any;

        /// <summary>The body's bounds in the probe's frame (metres).</summary>
        public Bounds Bounds => _bounds;
        /// <summary>False when the robot has no visible mesh at all.</summary>
        public bool Any => _any;

        public MindBodyProbe(GameObject root, Vector3 origin, Quaternion rotation)
        {
            _origin = origin;
            _rot = rotation;
            _toFrame = Matrix4x4.TRS(origin, rotation, Vector3.one).inverse;
            Collect(root);
            Physics.SyncTransforms();
        }

        /// <summary>Is <paramref name="t"/> (or something above it, below <paramref name="root"/>) one of the stuck-on Mind parts?</summary>
        public static bool IsMindPart(Transform t, Transform root)
        {
            for (; t && t != root; t = t.parent) if (t.name.StartsWith("Mind")) return true;
            return false;
        }

        void Collect(GameObject root)
        {
            Transform rootT = root.transform;

            // of a LOD group only the detailed level counts (the others overlap it)
            HashSet<Renderer> lower = null;
            foreach (var lg in root.GetComponentsInChildren<LODGroup>())
            {
                LOD[] lods = lg.GetLODs();
                for (int i = 1; i < lods.Length; i++)
                    foreach (Renderer r in lods[i].renderers)
                    {
                        if (!r) continue;
                        if (lower == null) lower = new HashSet<Renderer>();
                        lower.Add(r);
                    }
                if (lower != null && lods.Length > 0)
                    foreach (Renderer r in lods[0].renderers) if (r) lower.Remove(r);
            }

            foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
            {
                Mesh m = mf.sharedMesh;
                if (!m || m.vertexCount < 8 || IsMindPart(mf.transform, rootT)) continue;   // quads are holograms, decals, blob shadows
                var r = mf.GetComponent<MeshRenderer>();
                if (!r || !r.enabled || (lower != null && lower.Contains(r))) continue;
                try
                {
                    Transform t = mf.transform;
                    MindPlacement.Add(ref _bounds, ref _any, _toFrame * t.localToWorldMatrix, m.bounds);
                    AddPart(t.position, t.rotation, t.lossyScale, m, t, null, null);
                }
                catch (System.Exception) { }
            }

            foreach (var sk in root.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (!sk.sharedMesh || !sk.enabled || (lower != null && lower.Contains(sk)) || IsMindPart(sk.transform, rootT)) continue;
                Transform t = sk.transform;
                var baked = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                _temps.Add(baked);
                bool ok = false;
                try { sk.BakeMesh(baked, true); ok = baked.vertexCount > 0; }
                catch (System.Exception) { }
                try
                {
                    if (ok)
                    {
                        // baked with useScale: the vertices are in the renderer's local space, scale included
                        baked.RecalculateBounds();
                        MindPlacement.Add(ref _bounds, ref _any, _toFrame * t.localToWorldMatrix, baked.bounds);
                        AddPart(t.position, t.rotation, t.lossyScale, baked, null, sk, baked);
                    }
                    else
                    {
                        // the mesh can't be read (a build without Read/Write): feel its bounding box instead
                        Bounds wb = sk.bounds;
                        MindPlacement.Add(ref _bounds, ref _any, _toFrame, wb);
                        var go = NewProbe(wb.center, Quaternion.identity, Vector3.one);
                        var bc = go.AddComponent<BoxCollider>();
                        bc.size = wb.size;
                        _parts.Add(new Part { col = bc, skin = sk });
                    }
                }
                catch (System.Exception) { }
            }
        }

        GameObject NewProbe(Vector3 pos, Quaternion rot, Vector3 scale)
        {
            var go = new GameObject("MindProbe") { hideFlags = HideFlags.HideAndDontSave };
            _temps.Add(go);
            go.transform.SetPositionAndRotation(pos, rot);
            go.transform.localScale = scale;
            return go;
        }

        void AddPart(Vector3 pos, Quaternion rot, Vector3 scale, Mesh mesh, Transform rigid, SkinnedMeshRenderer skin, Mesh baked)
        {
            GameObject go = NewProbe(pos, rot, scale);
            Collider col;
            if (mesh.isReadable || Application.isEditor)
            {
                var mc = go.AddComponent<MeshCollider>();
                mc.cookingOptions = MeshColliderCookingOptions.UseFastMidphase;   // quick to build; it is only ever ray-cast
                mc.sharedMesh = mesh;
                col = mc;
            }
            else
            {
                var bc = go.AddComponent<BoxCollider>();   // an unreadable mesh in a build: its box is the best we can feel
                bc.center = mesh.bounds.center;
                bc.size = mesh.bounds.size;
                col = bc;
            }
            _parts.Add(new Part { col = col, rigid = rigid, skin = skin, baked = baked });
        }

        /// <summary>A point of the probe's frame in world space.</summary>
        public Vector3 ToWorld(Vector3 framePoint) => _origin + _rot * framePoint;

        /// <summary>Looks at the body from straight ahead at (x, y) of the frame: how far forward (z) is its surface there?</summary>
        public bool Cast(float x, float y, out float z) => Cast(x, y, out z, out _, out _);

        /// <summary>Same, and also says which part and triangle was hit (for <see cref="Anchor"/>).</summary>
        public bool Cast(float x, float y, out float z, out int part, out int tri)
        {
            z = 0f; part = -1; tri = -1;
            if (!_any) return false;
            float zFrom = _bounds.max.z + 0.5f, len = _bounds.size.z + 1f;
            var ray = new Ray(_origin + _rot * new Vector3(x, y, zFrom), _rot * Vector3.back);
            float best = float.PositiveInfinity;
            for (int i = 0; i < _parts.Count; i++)
            {
                Collider c = _parts[i].col;
                if (c && c.Raycast(ray, out RaycastHit hit, len) && hit.distance < best) { best = hit.distance; part = i; tri = hit.triangleIndex; }
            }
            if (part < 0) return false;
            z = zFrom - best;
            return true;
        }

        /// <summary>
        /// The transform that carries the surface at a hit: the mesh's own object for a plain mesh, or for a skinned mesh
        /// the bone that pulls hardest on the hit triangle. Bone weights can only be read in the Editor outside Play mode
        /// (or from Read/Write meshes); without them the answer is the skin's root bone.
        /// </summary>
        public Transform Anchor(int part, int tri)
        {
            if (part < 0 || part >= _parts.Count) return null;
            Part p = _parts[part];
            if (p.rigid) return p.rigid;
            if (!p.skin) return null;
            if (!p.looked)
            {
                p.looked = true;
                Mesh src = p.skin.sharedMesh;
                try
                {
                    if (src && p.baked && (src.isReadable || !Application.isPlaying))
                    {
                        p.weights = src.boneWeights;
                        p.tris = p.baked.triangles;
                    }
                }
                catch (System.Exception) { p.weights = null; p.tris = null; }
                _parts[part] = p;
            }
            Transform[] bones = p.skin.bones;
            if (p.weights != null && p.tris != null && bones != null && tri >= 0 && tri * 3 + 2 < p.tris.Length)
            {
                int bestBone = -1;
                float bestW = 0f;
                for (int a = 0; a < 12; a++)
                {
                    if (!Influence(p, tri, a, out int bone, out float w)) continue;
                    float sum = 0f;
                    for (int k = 0; k < 12; k++)
                        if (Influence(p, tri, k, out int other, out float ow) && other == bone) sum += ow;
                    if (sum > bestW) { bestW = sum; bestBone = bone; }
                }
                if (bestBone >= 0 && bestBone < bones.Length && bones[bestBone]) return bones[bestBone];
            }
            return p.skin.rootBone ? p.skin.rootBone : p.skin.transform;
        }

        /// <summary>Influence number <paramref name="slot"/> (0..11: 3 corners x 4 bones) on a triangle.</summary>
        static bool Influence(in Part p, int tri, int slot, out int bone, out float weight)
        {
            bone = -1; weight = 0f;
            int v = p.tris[tri * 3 + slot / 4];
            if (v < 0 || v >= p.weights.Length) return false;
            BoneWeight bw = p.weights[v];
            switch (slot % 4)
            {
                case 0: bone = bw.boneIndex0; weight = bw.weight0; break;
                case 1: bone = bw.boneIndex1; weight = bw.weight1; break;
                case 2: bone = bw.boneIndex2; weight = bw.weight2; break;
                default: bone = bw.boneIndex3; weight = bw.weight3; break;
            }
            return weight > 0f;
        }

        public void Dispose()
        {
            for (int i = 0; i < _temps.Count; i++) if (_temps[i]) Object.DestroyImmediate(_temps[i]);
            _temps.Clear();
            _parts.Clear();
        }
    }
}
