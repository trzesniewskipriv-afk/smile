// Dresses Adam's lab and the Garden (lower level) in Barking Dog's "3D Free Modular Kit"
// (Assets/Barking_Dog/3D Free Modular Kit): 3 x 3 m wall panels (0.25 m thick, decorated on ONE side only),
// 3 x 3 m floor tiles, 3 x 3 m flat ceiling tiles and a 3 m door arch.
// Ceiling = Roof_02, the kit's flat ceiling panel (its floor panel turned to face down). NOT Roof_01: that one is the
// trim that runs along the top of a wall (a lip hanging down along one edge, modelled on one side only) and is made for
// the kit's rounded corners - tiled over a whole ceiling its lips showed up as lines from one viewing direction. Each piece is stretched a little to fill its slot exactly;
// walls taller than MaxRowHeight are stacked in rows. The pieces are visual only: their colliders and lights are
// switched off and the plain boxes CyberfarmLabLevels builds underneath do the physics.
// Piece orientation (which way a wall's decorated face looks, which way the arch runs) is measured from the meshes
// when the kit loads, so the prefabs' own import rotation is respected. Used by CyberfarmLabLevels (menu 14 and
// "3. Build farm"). No menu item of its own.
using System.Text;
using UnityEditor;
using UnityEngine;

namespace SmileFarm.EditorTools
{
    public class CyberfarmLabKit
    {
        public const string KitRoot = "Assets/Barking_Dog/3D Free Modular Kit/Prefabs/";
        const string WallName = "Wall_Simple_01", DoorName = "Door_Arch_01", FloorName = "Floor_01", RoofName = "Roof_02";
        public const float Module = 3f;           // the kit's grid
        const float MaxRowHeight = 5f;            // walls up to this tall are one stretched panel, taller ones get rows
        const StaticEditorFlags Flags = StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic;

        readonly GameObject _wall, _door, _floor, _roof;
        float _wallYaw;     // extra yaw that turns the wall's decorated face toward +X
        float _doorYaw;     // extra yaw that lays the arch's width along X
        Quaternion _floorRot = Quaternion.identity, _roofRot = Quaternion.identity;   // flips, if a tile faces the wrong way

        /// Thickness of a kit wall (its body sits behind the decorated face).
        public float WallThickness { get; private set; } = 0.25f;
        /// Native depth of the door arch (front to back).
        public float DoorDepth { get; private set; } = 1f;
        public int Pieces { get; private set; }

        CyberfarmLabKit(GameObject wall, GameObject door, GameObject floor, GameObject roof)
        {
            _wall = wall; _door = door; _floor = floor; _roof = roof;
        }

        /// Loads the kit prefabs. Returns null (and logs why) when the kit isn't in the project.
        public static CyberfarmLabKit Load(StringBuilder log)
        {
            GameObject L(string n) => AssetDatabase.LoadAssetAtPath<GameObject>(KitRoot + n + ".prefab");
            var kit = new CyberfarmLabKit(L(WallName), L(DoorName), L(FloorName), L(RoofName));
            if (!kit._wall || !kit._floor || !kit._roof)
            {
                log.AppendLine("lab kit: 3D Free Modular Kit prefabs not found in " + KitRoot + " - plain panels are used instead");
                return null;
            }
            kit.Measure(log);
            return kit;
        }

        void Measure(StringBuilder log)
        {
            var tmp = Object.Instantiate(_wall);   // keeps the prefab's own (import) rotation
            tmp.transform.position = Vector3.zero;
            var front = FaceDirection(tmp);
            _wallYaw = Mathf.Round(Vector3.SignedAngle(front, Vector3.right, Vector3.up) / 90f) * 90f;
            if (TryBounds(tmp, out var b)) WallThickness = Mathf.Clamp(Mathf.Min(b.size.x, b.size.z), 0.05f, 1f);
            Object.DestroyImmediate(tmp);

            if (_door)
            {
                var d = Object.Instantiate(_door);
                d.transform.position = Vector3.zero;
                if (TryBounds(d, out var db))
                {
                    _doorYaw = db.size.z > db.size.x ? 90f : 0f;       // width along X
                    DoorDepth = Mathf.Clamp(Mathf.Min(db.size.x, db.size.z), 0.2f, 3f);
                }
                Object.DestroyImmediate(d);
            }
            // floor tiles must face up, ceiling tiles down (measured, so a differently set-up prefab still works)
            _floorRot = FacingFix(_floor, true, out bool ff);
            _roofRot = FacingFix(_roof, false, out bool rf);
            log.AppendLine($"lab kit: 3D Free Modular Kit, wall {WallThickness:0.00} m thick, face turned {_wallYaw:0} deg, door arch {(_door ? DoorDepth.ToString("0.00") + " m deep" : "missing")}, " +
                           $"ceiling {RoofName}{(rf ? " (flipped to face down)" : "")}{(ff ? ", floor flipped to face up" : "")}");
        }

        /// Kit wall panels whose decorated face lies on a vertical plane. 'start' is the bottom corner on that plane,
        /// the face runs 'length' metres along 'along' (a world axis), covers heights y0..y1 and looks toward 'inward'.
        /// The wall's body (WallThickness) sits behind the face, on the far side from 'inward'.
        public void Wall(Transform parent, Vector3 start, Vector3 along, float length, float y0, float y1, Vector3 inward)
        {
            if (length < 0.1f || y1 - y0 < 0.1f) return;
            int cols = Mathf.Max(1, Mathf.RoundToInt(length / Module));
            int rows = Mathf.Max(1, Mathf.CeilToInt((y1 - y0) / MaxRowHeight - 0.01f));
            float pl = length / cols, ph = (y1 - y0) / rows;
            float yaw = Mathf.Round(Vector3.SignedAngle(Vector3.right, inward, Vector3.up) / 90f) * 90f + _wallYaw;
            var rot = Quaternion.Euler(0f, yaw, 0f);
            int wa = Axis(along), wn = Axis(inward);
            bool faceAtMax = inward[wn] > 0f;     // the decorated face is the wall's extreme on the inward side
            for (int c = 0; c < cols; c++)
            {
                float a0 = start[wa] + along[wa] * pl * c;
                float lo = Mathf.Min(a0, a0 + along[wa] * pl);
                for (int r = 0; r < rows; r++)
                {
                    var go = Spawn(_wall, parent, rot);
                    var t = go.transform;
                    if (!TryBounds(go, out var b)) continue;
                    var sc = t.localScale;
                    int la = LocalAxis(t, AxisVector(wa)), ly = LocalAxis(t, Vector3.up);
                    if (b.size[wa] > 0.01f) sc[la] *= pl / b.size[wa];
                    if (b.size.y > 0.01f) sc[ly] *= ph / b.size.y;
                    t.localScale = sc;
                    TryBounds(go, out b);
                    var p = t.position;
                    p[wa] += lo - b.min[wa];
                    p.y += y0 + r * ph - b.min.y;
                    p[wn] += start[wn] - (faceAtMax ? b.max[wn] : b.min[wn]);
                    t.position = p;
                }
            }
        }

        /// The kit's door arch filling an opening a0..a1 along 'along' (world axis), heights y0..y1, its depth centred
        /// on 'depthCenter' (world coordinate on the other horizontal axis). The arch is modelled with a jamb on one
        /// side only, so two are placed back to back (each half the depth, one turned around): jambs on both sides.
        public bool Doorway(Transform parent, Vector3 along, float a0, float a1, float y0, float y1, float depthCenter)
        {
            if (!_door || a1 - a0 < 0.5f) return false;
            int wa = Axis(along), wn = wa == 0 ? 2 : 0;
            float half = DoorDepth * 0.5f;
            for (int k = 0; k < 2; k++)
            {
                float yaw = _doorYaw + (wa == 2 ? 90f : 0f) + k * 180f;
                var go = Spawn(_door, parent, Quaternion.Euler(0f, yaw, 0f));
                var t = go.transform;
                if (!TryBounds(go, out var b)) continue;
                var sc = t.localScale;
                int la = LocalAxis(t, AxisVector(wa)), ly = LocalAxis(t, Vector3.up), ln = LocalAxis(t, AxisVector(wn));
                if (b.size[wa] > 0.01f) sc[la] *= (a1 - a0) / b.size[wa];
                if (b.size.y > 0.01f) sc[ly] *= (y1 - y0) / b.size.y;
                if (b.size[wn] > 0.01f) sc[ln] *= half / b.size[wn];
                t.localScale = sc;
                TryBounds(go, out b);
                var p = t.position;
                p[wa] += a0 - b.min[wa];
                p.y += y0 - b.min.y;
                float d0 = k == 0 ? depthCenter - half : depthCenter;
                p[wn] += d0 - b.min[wn];
                t.position = p;
            }
            return true;
        }

        /// Finds the walk-through opening in the meshes under 'root' (e.g. a placed door arch): flattens them onto the
        /// wall plane and returns the widest uncovered stretch at waist/head height between a0..a1 (along-wall
        /// coordinates), and how high it is. False if no opening of at least 1 m is found.
        public static bool MeasureOpening(Transform root, Vector3 along, float a0, float a1, float floorY, out float center, out float width, out float height)
        {
            center = 0f; width = 0f; height = 0f;
            var tris = new System.Collections.Generic.List<Vector2>();
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh || !mf.TryGetComponent<Renderer>(out _)) continue;
                var m = mf.transform.localToWorldMatrix; var v = mf.sharedMesh.vertices; var t = mf.sharedMesh.triangles;
                var p = new Vector2[v.Length];
                for (int i = 0; i < v.Length; i++) { var w = m.MultiplyPoint3x4(v[i]); p[i] = new Vector2(Vector3.Dot(w, along), w.y); }
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector2 A = p[t[i]], B = p[t[i + 1]], C = p[t[i + 2]];
                    if (Mathf.Abs((B.x - A.x) * (C.y - A.y) - (C.x - A.x) * (B.y - A.y)) < 1e-4f) continue;   // edge-on (jambs, soffit)
                    tris.Add(A); tris.Add(B); tris.Add(C);
                }
            }
            if (tris.Count == 0) return false;
            bool Covered(float a, float y)
            {
                var q = new Vector2(a, y);
                for (int i = 0; i < tris.Count; i += 3) if (InTri(q, tris[i], tris[i + 1], tris[i + 2])) return true;
                return false;
            }
            const float step = 0.05f;
            float bestS = 0f, bestE = 0f, runS = float.NaN;
            for (float a = a0; a <= a1 + 1e-4f; a += step)
            {
                bool open = !Covered(a, floorY + 1.0f) && !Covered(a, floorY + 2.0f);
                if (open && float.IsNaN(runS)) runS = a;
                if ((!open || a + step > a1 + 1e-4f) && !float.IsNaN(runS))
                {
                    float e = open ? a : a - step;
                    if (e - runS > bestE - bestS) { bestS = runS; bestE = e; }
                    runS = float.NaN;
                }
            }
            if (bestE - bestS < 1f) return false;
            center = (bestS + bestE) * 0.5f; width = bestE - bestS;
            height = 0f;
            for (float y = floorY + 0.5f; y < floorY + 6f; y += step)
                if (Covered(center, y)) { height = y - floorY; break; }
            if (height < 1.8f) height = 2.8f;
            return true;
        }

        static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }

        /// Floor tiles whose walkable top is at height y, covering the XZ rect.
        public void Floor(Transform parent, Rect xz, float y) => Tiles(parent, _floor, _floorRot, xz, y, true, 0f, Module, Module);

        /// Flat ceiling tiles whose underside is at height y, covering the XZ rect, no thicker than 'maxThickness'.
        public void Roof(Transform parent, Rect xz, float y, float maxThickness = 0.3f) => Tiles(parent, _roof, _roofRot, xz, y, false, maxThickness, Module, Module);

        /// Covers the XZ rect with copies of any flat prefab that is not part of the kit (e.g. floor plates), each stretched
        /// a little so they fill the rect exactly, their top at height y, squashed to at most 'maxThickness' (0 = native).
        /// Returns how many were placed.
        public int Cover(Transform parent, GameObject prefab, Rect xz, float y, float maxThickness = 0f)
        {
            if (!prefab) return 0;
            var tmp = Object.Instantiate(prefab);   // native footprint, with the prefab's own rotation
            tmp.transform.position = Vector3.zero;
            bool ok = TryBounds(tmp, out var nb);
            Object.DestroyImmediate(tmp);
            if (!ok || nb.size.x < 0.1f || nb.size.z < 0.1f) return 0;
            int before = Pieces;
            Tiles(parent, prefab, Quaternion.identity, xz, y, true, maxThickness, nb.size.x, nb.size.z);
            return Pieces - before;
        }

        void Tiles(Transform parent, GameObject prefab, Quaternion rot, Rect r, float y, bool alignTop, float maxThickness, float tileX, float tileZ)
        {
            if (r.width < 0.2f || r.height < 0.2f) return;
            int nx = Mathf.Max(1, Mathf.RoundToInt(r.width / tileX)), nz = Mathf.Max(1, Mathf.RoundToInt(r.height / tileZ));
            float w = r.width / nx, d = r.height / nz;
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < nz; j++)
                {
                    var go = Spawn(prefab, parent, rot);
                    var t = go.transform;
                    if (!TryBounds(go, out var b)) continue;
                    var sc = t.localScale;
                    int lx = LocalAxis(t, Vector3.right), lz = LocalAxis(t, Vector3.forward), ly = LocalAxis(t, Vector3.up);
                    if (b.size.x > 0.01f) sc[lx] *= w / b.size.x;
                    if (b.size.z > 0.01f) sc[lz] *= d / b.size.z;
                    if (maxThickness > 0f && b.size.y > maxThickness) sc[ly] *= maxThickness / b.size.y;
                    t.localScale = sc;
                    TryBounds(go, out b);
                    var p = t.position;
                    p.x += r.xMin + i * w - b.min.x;
                    p.z += r.yMin + j * d - b.min.z;
                    p.y += alignTop ? y - b.max.y : y - b.min.y;
                    t.position = p;
                }
        }

        /// 'rot' is applied on top of the prefab's own root rotation (the kit's FBX import rotation).
        GameObject Spawn(GameObject prefab, Transform parent, Quaternion rot)
        {
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.SetPositionAndRotation(Vector3.zero, rot * prefab.transform.localRotation);
            foreach (var l in go.GetComponentsInChildren<Light>(true)) l.enabled = false;
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;   // the boxes collide instead
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, Flags);
            Pieces++;
            return go;
        }

        // ------------------------------------------------------------ helpers
        /// A turn of 180 degrees about X if the tile's surface faces the wrong way (up for floors, down for ceilings).
        static Quaternion FacingFix(GameObject prefab, bool wantUp, out bool flipped)
        {
            flipped = false;
            if (!prefab) return Quaternion.identity;
            var tmp = Object.Instantiate(prefab);
            tmp.transform.position = Vector3.zero;
            float up = 0f;   // area-weighted vertical facing
            foreach (var mf in tmp.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = mf.sharedMesh;
                if (!mesh || !mf.TryGetComponent<Renderer>(out _)) continue;
                var m = mf.transform.localToWorldMatrix;
                var v = mesh.vertices; var n = mesh.normals; var tr = mesh.triangles;
                bool hasN = n != null && n.Length == v.Length;
                for (int i = 0; i < tr.Length; i += 3)
                {
                    Vector3 a = m.MultiplyPoint3x4(v[tr[i]]), b = m.MultiplyPoint3x4(v[tr[i + 1]]), c = m.MultiplyPoint3x4(v[tr[i + 2]]);
                    var cr = Vector3.Cross(b - a, c - a);
                    float ar = cr.magnitude * 0.5f;
                    if (ar < 1e-6f) continue;
                    var nn = hasN ? m.MultiplyVector(n[tr[i]] + n[tr[i + 1]] + n[tr[i + 2]]).normalized : cr.normalized;
                    up += nn.y * ar;
                }
            }
            Object.DestroyImmediate(tmp);
            flipped = wantUp ? up < 0f : up > 0f;
            return flipped ? Quaternion.Euler(180f, 0f, 0f) : Quaternion.identity;
        }

        /// The horizontal direction (±X / ±Z) the most mesh surface faces - a one-sided wall's decorated face.
        static Vector3 FaceDirection(GameObject go)
        {
            var area = new float[4];   // +X, -X, +Z, -Z
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = mf.sharedMesh;
                if (!mesh || !mf.TryGetComponent<Renderer>(out _)) continue;
                var m = mf.transform.localToWorldMatrix;
                var v = mesh.vertices; var n = mesh.normals; var tr = mesh.triangles;
                bool hasN = n != null && n.Length == v.Length;
                for (int i = 0; i < tr.Length; i += 3)
                {
                    Vector3 a = m.MultiplyPoint3x4(v[tr[i]]), b = m.MultiplyPoint3x4(v[tr[i + 1]]), c = m.MultiplyPoint3x4(v[tr[i + 2]]);
                    var cr = Vector3.Cross(b - a, c - a);
                    float ar = cr.magnitude * 0.5f;
                    if (ar < 1e-6f) continue;
                    var nn = hasN ? m.MultiplyVector(n[tr[i]] + n[tr[i + 1]] + n[tr[i + 2]]).normalized : cr.normalized;
                    if (Mathf.Abs(nn.y) > 0.5f) continue;
                    if (Mathf.Abs(nn.x) >= Mathf.Abs(nn.z)) area[nn.x > 0f ? 0 : 1] += ar; else area[nn.z > 0f ? 2 : 3] += ar;
                }
            }
            int best = 0;
            for (int i = 1; i < 4; i++) if (area[i] > area[best]) best = i;
            return best == 0 ? Vector3.right : best == 1 ? Vector3.left : best == 2 ? Vector3.forward : Vector3.back;
        }

        static int Axis(Vector3 v)
        {
            float x = Mathf.Abs(v.x), y = Mathf.Abs(v.y), z = Mathf.Abs(v.z);
            return x >= y && x >= z ? 0 : (y >= z ? 1 : 2);
        }

        static Vector3 AxisVector(int i) => i == 0 ? Vector3.right : (i == 1 ? Vector3.up : Vector3.forward);

        static int LocalAxis(Transform t, Vector3 world) => Axis(Quaternion.Inverse(t.rotation) * world);

        // world bounds of all meshes from mesh bounds x matrix (valid right after instantiating, unlike Renderer.bounds)
        static bool TryBounds(GameObject go, out Bounds b)
        {
            b = new Bounds(); bool has = false;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh || !mf.TryGetComponent<Renderer>(out _)) continue;
                var m = mf.transform.localToWorldMatrix; var lb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var p = m.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!has) { b = new Bounds(p, Vector3.zero); has = true; } else b.Encapsulate(p);
                }
            }
            return has;
        }
    }
}
