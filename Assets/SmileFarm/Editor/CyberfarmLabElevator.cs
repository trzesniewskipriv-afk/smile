// Builds the secret platform elevator from the hangar down to Adam's lab, in the old stair hole
// (hangar local x 0..6, z -6..0 = LabRoot x 12..18, z 9..15). Called by CyberfarmLabLevels.Apply (menu 14, "3. Build
// farm", and the automatic rebuild when the builder version changes), so it is rebuilt every time, like the lab shell.
//  * The old hangar stairs are deleted from the scene (both flights, landing, landing posts, the railings around the
//    hole, hazard stripe, blinking beacon). layout.json was cleaned of them as well, so "3. Build farm" agrees.
//  * Platform = the hangar's own floor tile (SciFi Warehouse Kit "Floor Tile 01") on a dark base with hazard trim.
//    Parked at the top it sits flush with the hangar floor: from the hangar it is just another floor tile.
//  * Railing on three sides (open toward the lab room) with UP / DOWN buttons on it and one yellow spinning beacon.
//    While the elevator is unpowered at the top the railing is folded down inside the platform (hidden).
//  * Keypad = the CGY ATM next to the hole. Open [R] -> PIN -> power on -> the railing rises out of the floor.
//  * A CALL button on the lab wall next to the shaft (always works, nobody gets stuck downstairs).
//  * Invisible guards keep Alex from walking into the open hole while the platform is down.
// Runtime: SFElevator (on "Lab Elevator") and SFElevatorButton.
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using SmileCharacter;

namespace SmileFarm.EditorTools
{
    public static class CyberfarmLabElevator
    {
        public const string RootName = "Lab Elevator";
        public const string Pin = "0451";
        const string TilePrefab = "Assets/SciFi Warehouse Kit/Prefabs/Structures/Floor/Floor Tile 01.prefab";
        const string AtmPrefab = "Assets/CGY_ATM/Prefabs/ATM_Gray.prefab";
        static readonly Rect HoleLab = new Rect(12f, 9f, 6f, 6f);     // shaft footprint in LabRoot space (x, z)
        const float Clearance = 0.05f;          // gap between platform and shaft on each side
        const float BaseDepth = 0.4f;           // platform body under the walkable top
        const float RailHeight = 1.05f, RailInset = 0.12f, RailDrop = 1.25f;
        const float AtmYaw = 180f;              // the ATM model faces +Z: turned to face the hole (world -Z)
        const float AtmDistance = 1.6f;         // ATM centre this far north of the hole edge

        // the old stair entrance (HangarRoot children, hangar local space)
        static readonly string[] OldStairExact = { "StairFlight1", "StairFlight2" };
        static readonly string[] OldStairPrefixes = { "StairLanding", "RailPost", "RailBar", "LandingPost", "HazardStripe", "Beacon" };

        public static void Build(Transform farmRoot, Transform labRoot, float floorY, StringBuilder log, bool undo)
        {
            var all = farmRoot.GetComponentsInChildren<Transform>(true);
            var hangar = all.FirstOrDefault(t => t && t.name == "HangarRoot");
            int removed = hangar ? RemoveOldStairs(hangar, undo) : 0;
            if (removed > 0) log.AppendLine($"lab elevator: {removed} old stair pieces removed from the hangar");

            Vector3 o = labRoot.position;
            var hole = new Rect(HoleLab.x + o.x, HoleLab.y + o.z, HoleLab.width, HoleLab.height);
            float topY = HangarFloorTop(hangar, all, o.y + 5.3f);
            float bottomY = floorY + 0.03f;
            float hx = hole.width * 0.5f - Clearance, hz = hole.height * 0.5f - Clearance;
            var c = new Vector3(hole.center.x, topY, hole.center.y);

            var mDark = CyberfarmMaterials.Plain("SF_DarkMetal", new Color(0.12f, 0.12f, 0.13f, 1f), 0.9f, 0.5f);
            var mYellow = CyberfarmMaterials.Plain("SF_HazardYellow", new Color(0.85f, 0.65f, 0.05f, 1f), 0.2f, 0.4f);
            var mLensOff = CyberfarmMaterials.Plain("SF_BeaconLensOff", new Color(0.45f, 0.3f, 0.04f, 1f), 0f, 0.85f);
            var mLensOn = CyberfarmMaterials.Neon(new Color(4f, 2.6f, 0.15f));
            var mUp = CyberfarmMaterials.Neon(new Color(0.2f, 2.6f, 0.45f));
            var mDown = CyberfarmMaterials.Neon(new Color(2.6f, 0.15f, 0.1f));
            var mCall = CyberfarmMaterials.Neon(new Color(2.6f, 1.6f, 0.1f));

            var rootGo = new GameObject(RootName);
            if (undo) Undo.RegisterCreatedObjectUndo(rootGo, "Lab elevator");
            var root = rootGo.transform; root.SetParent(labRoot, false);
            var el = rootGo.AddComponent<SFElevator>();

            // ---------------------------------------------------------- platform (moves)
            var plat = new GameObject("Platform").transform; plat.SetParent(root, false);
            plat.position = c;
            var rb = plat.gameObject.AddComponent<Rigidbody>(); rb.isKinematic = true; rb.useGravity = false;
            var pc = plat.gameObject.AddComponent<BoxCollider>(); pc.center = new Vector3(0f, -BaseDepth * 0.5f, 0f); pc.size = new Vector3(2f * hx, BaseDepth, 2f * hz);

            float tileBottom = -0.05f;   // local, filled in by the tile
            var tilePf = AssetDatabase.LoadAssetAtPath<GameObject>(TilePrefab);
            if (tilePf)
            {
                var tile = (GameObject)PrefabUtility.InstantiatePrefab(tilePf, plat);
                tile.transform.SetPositionAndRotation(c, (hangar ? hangar.rotation : Quaternion.identity) * tilePf.transform.localRotation);
                Clean(tile);
                if (TryBounds(tile, out var b))
                {
                    var t = tile.transform; var sc = t.localScale;
                    int lx = LocalAxis(t, Vector3.right), lz = LocalAxis(t, Vector3.forward), ly = LocalAxis(t, Vector3.up);
                    if (b.size.x > 0.01f) sc[lx] *= 2f * hx / b.size.x;
                    if (b.size.z > 0.01f) sc[lz] *= 2f * hz / b.size.z;
                    if (b.size.y > 0.3f) sc[ly] *= 0.3f / b.size.y;
                    t.localScale = sc;
                    TryBounds(tile, out b);
                    t.position += new Vector3(c.x - b.center.x, topY - b.max.y, c.z - b.center.z);
                    TryBounds(tile, out b);
                    tileBottom = b.min.y - topY;
                }
                log.AppendLine("lab elevator: platform = " + tilePf.name + " (flush with the hangar floor at the top)");
            }
            else
            {
                Prim(plat, PrimitiveType.Cube, "Deck", new Vector3(0f, -0.025f, 0f), new Vector3(2f * hx, 0.05f, 2f * hz), mDark, false);
                log.AppendLine("lab elevator: !! Floor Tile 01 not found - plain deck used");
            }
            // dark body under the tile + hazard trim around it (that is what you see from the lab)
            float bTop = Mathf.Min(tileBottom + 0.005f, -0.01f);
            if (bTop > -BaseDepth + 0.02f)
                Prim(plat, PrimitiveType.Cube, "Base", new Vector3(0f, (bTop - BaseDepth) * 0.5f, 0f), new Vector3(2f * hx - 0.02f, bTop + BaseDepth, 2f * hz - 0.02f), mDark, false);
            float ty = -BaseDepth + 0.08f;
            Prim(plat, PrimitiveType.Cube, "Trim", new Vector3(0f, ty, hz - 0.005f), new Vector3(2f * hx, 0.12f, 0.02f), mYellow, false);
            Prim(plat, PrimitiveType.Cube, "Trim", new Vector3(0f, ty, -hz + 0.005f), new Vector3(2f * hx, 0.12f, 0.02f), mYellow, false);
            Prim(plat, PrimitiveType.Cube, "Trim", new Vector3(hx - 0.005f, ty, 0f), new Vector3(0.02f, 0.12f, 2f * hz), mYellow, false);
            Prim(plat, PrimitiveType.Cube, "Trim", new Vector3(-hx + 0.005f, ty, 0f), new Vector3(0.02f, 0.12f, 2f * hz), mYellow, false);

            // ---------------------------------------------------------- railing (east, north, south; open west = lab side)
            var rail = new GameObject("Railing").transform; rail.SetParent(plat, false);
            float rx = hx - RailInset, rz = hz - RailInset;
            void Run(Vector3 a, Vector3 b2, string side)
            {
                float len = Vector3.Distance(a, b2);
                int n = Mathf.Max(1, Mathf.RoundToInt(len / 1.5f));
                for (int i = 0; i <= n; i++)
                    Prim(rail, PrimitiveType.Cylinder, "RailPost", Vector3.Lerp(a, b2, i / (float)n) + Vector3.up * RailHeight * 0.5f, new Vector3(0.06f, RailHeight * 0.5f, 0.06f), mYellow, false);
                var mid = (a + b2) * 0.5f; bool alongX = Mathf.Abs(b2.x - a.x) > Mathf.Abs(b2.z - a.z);
                var size = alongX ? new Vector3(len, 0.05f, 0.05f) : new Vector3(0.05f, 0.05f, len);
                Prim(rail, PrimitiveType.Cube, "RailBar", mid + Vector3.up * RailHeight, size, mYellow, false);
                Prim(rail, PrimitiveType.Cube, "RailBar", mid + Vector3.up * RailHeight * 0.5f, size, mYellow, false);
                var blk = new GameObject("RailBlocker_" + side).transform; blk.SetParent(rail, false);
                blk.localPosition = mid + Vector3.up * 0.6f;
                blk.gameObject.AddComponent<BoxCollider>().size = alongX ? new Vector3(len, 1.2f, 0.08f) : new Vector3(0.08f, 1.2f, len);
            }
            Run(new Vector3(-rx, 0f, rz), new Vector3(rx, 0f, rz), "N");
            Run(new Vector3(rx, 0f, -rz), new Vector3(rx, 0f, rz), "E");
            Run(new Vector3(-rx, 0f, -rz), new Vector3(rx, 0f, -rz), "S");

            // UP / DOWN buttons, clamped onto the north rail near the open (west) side
            SFElevatorButton RailButton(string name, float x, Material cap, SFElevatorButton.Kind kind)
            {
                var b = new GameObject(name).transform; b.SetParent(rail, false);
                b.localPosition = new Vector3(x, RailHeight + 0.1f, rz);
                Prim(b, PrimitiveType.Cube, "Box", Vector3.zero, new Vector3(0.26f, 0.16f, 0.14f), mDark, false);
                Prim(b, PrimitiveType.Cube, "Clamp", new Vector3(0f, -0.09f, 0f), new Vector3(0.1f, 0.05f, 0.1f), mDark, false);
                Prim(b, PrimitiveType.Cylinder, "Cap", new Vector3(0f, 0.09f, 0f), new Vector3(0.12f, 0.015f, 0.12f), cap, false);
                return MakeButton(b.gameObject, kind, el);
            }
            var up = RailButton("Button_UP", -hx + 0.7f, mUp, SFElevatorButton.Kind.Up);
            var down = RailButton("Button_DOWN", -hx + 1.9f, mDown, SFElevatorButton.Kind.Down);

            // the beacon: one yellow spinning light on the north-east corner post
            var beacon = new GameObject("Beacon").transform; beacon.SetParent(rail, false);
            beacon.localPosition = new Vector3(rx, RailHeight + 0.02f, rz);
            Prim(beacon, PrimitiveType.Cylinder, "Housing", new Vector3(0f, 0.04f, 0f), new Vector3(0.16f, 0.04f, 0.16f), mDark, false);
            var rotor = new GameObject("Rotor").transform; rotor.SetParent(beacon, false); rotor.localPosition = new Vector3(0f, 0.15f, 0f);
            var lens = Prim(rotor, PrimitiveType.Cylinder, "Lens", Vector3.zero, new Vector3(0.14f, 0.07f, 0.14f), mLensOff, false);
            var lgo = new GameObject("BeaconSpot"); lgo.transform.SetParent(rotor, false);
            lgo.transform.localPosition = new Vector3(0f, 0f, 0.08f);
            lgo.transform.localRotation = Quaternion.Euler(8f, 0f, 0f);   // a little downward
            var light = lgo.AddComponent<Light>();
            light.type = LightType.Spot;
            if (!lgo.GetComponent<HDAdditionalLightData>()) lgo.AddComponent<HDAdditionalLightData>();
            light.color = new Color(1f, 0.72f, 0.1f); light.range = 16f; light.spotAngle = 55f; light.shadows = LightShadows.None;
            SetLumen(light, 9000f);
            light.enabled = false;

            rail.localPosition = new Vector3(0f, -RailDrop, 0f);   // starts hidden (unpowered, parked at the top)

            // ---------------------------------------------------------- hangar hole guards (on while the platform is away)
            var guards = new GameObject("HoleGuards").transform; guards.SetParent(root, false);
            float g = 0.1f, gh = 1.2f;
            Collider Guard(Vector3 center, Vector3 size)
            {
                var go = new GameObject("Guard"); go.transform.SetParent(guards, false); go.transform.position = center;
                var bc = go.AddComponent<BoxCollider>(); bc.size = size; bc.enabled = false;
                return bc;
            }
            var gs = new[]
            {
                Guard(new Vector3(hole.xMin - g, topY + gh * 0.5f, hole.center.y), new Vector3(0.05f, gh, hole.height + 2f * g)),
                Guard(new Vector3(hole.xMax + g, topY + gh * 0.5f, hole.center.y), new Vector3(0.05f, gh, hole.height + 2f * g)),
                Guard(new Vector3(hole.center.x, topY + gh * 0.5f, hole.yMin - g), new Vector3(hole.width + 2f * g, gh, 0.05f)),
                Guard(new Vector3(hole.center.x, topY + gh * 0.5f, hole.yMax + g), new Vector3(hole.width + 2f * g, gh, 0.05f)),
            };

            // ---------------------------------------------------------- the keypad: an ATM in the hangar, north of the hole
            var atmPf = AssetDatabase.LoadAssetAtPath<GameObject>(AtmPrefab);
            if (atmPf)
            {
                var atm = (GameObject)PrefabUtility.InstantiatePrefab(atmPf, root);
                atm.name = "Keypad ATM";
                var at = new Vector3(hole.xMin + 1.2f, topY, hole.yMax + AtmDistance);
                atm.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, AtmYaw, 0f) * atmPf.transform.localRotation);
                if (TryBounds(atm, out var ab) && (ab.size.y < 1.2f || ab.size.y > 2.6f))
                {   // odd import scale: make it a normal 1.9 m ATM
                    atm.transform.localScale *= 1.9f / Mathf.Max(0.01f, ab.size.y);
                    TryBounds(atm, out ab);
                }
                if (TryBounds(atm, out ab)) atm.transform.position += new Vector3(at.x - ab.center.x, topY - ab.min.y, at.z - ab.center.z);
                if (!atm.GetComponentInChildren<Collider>() && TryBounds(atm, out ab))
                {
                    var bc = atm.AddComponent<BoxCollider>();
                    bc.center = atm.transform.InverseTransformPoint(ab.center);
                    var ls = atm.transform.lossyScale;
                    bc.size = Abs(Quaternion.Inverse(atm.transform.rotation) * ab.size);
                    bc.size = new Vector3(bc.size.x / Mathf.Max(1e-4f, ls.x), bc.size.y / Mathf.Max(1e-4f, ls.y), bc.size.z / Mathf.Max(1e-4f, ls.z));
                }
                // the "button" sits on the ATM's front at hand height (that is where Alex reaches and what reach is measured to)
                TryBounds(atm, out ab);
                var pad = new GameObject("Keypad").transform; pad.SetParent(atm.transform, true);
                pad.position = new Vector3(ab.center.x, topY + 1.15f, ab.min.z + 0.05f);
                MakeButton(pad.gameObject, SFElevatorButton.Kind.Keypad, el);
                log.AppendLine($"lab elevator: keypad = {atmPf.name} in the hangar, {ab.size.y:0.0} m tall (PIN {Pin})");
            }
            else log.AppendLine("lab elevator: !! " + AtmPrefab + " not found - no keypad (the elevator stays unpowered)");

            // ---------------------------------------------------------- lab side: CALL button on the east wall + floor hazard border
            var call = new GameObject("Button_CALL (lab)").transform; call.SetParent(root, false);
            call.position = new Vector3(o.x + 18f - 0.06f, floorY + 1.25f, hole.yMax + 0.6f);
            Prim(call, PrimitiveType.Cube, "Box", Vector3.zero, new Vector3(0.1f, 0.34f, 0.24f), mDark, false);
            var cap = Prim(call, PrimitiveType.Cylinder, "Cap", new Vector3(-0.055f, 0.04f, 0f), new Vector3(0.12f, 0.012f, 0.12f), mCall, false);
            cap.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            Prim(call, PrimitiveType.Cube, "Stripe", new Vector3(-0.052f, -0.1f, 0f), new Vector3(0.01f, 0.05f, 0.2f), mYellow, false);
            MakeButton(call.gameObject, SFElevatorButton.Kind.Call, el);

            float fy = floorY + 0.022f, sw = 0.12f;
            var border = new GameObject("FloorHazardBorder").transform; border.SetParent(root, false);
            void Strip(Rect r) { var s = Prim(border, PrimitiveType.Cube, "Stripe", Vector3.zero, Vector3.one, mYellow, false); s.transform.position = new Vector3(r.center.x, fy, r.center.y); s.transform.localScale = new Vector3(r.width, 0.004f, r.height); }
            Strip(Rect.MinMaxRect(hole.xMin - sw, hole.yMin - sw, hole.xMin, hole.yMax + sw));   // west
            Strip(Rect.MinMaxRect(hole.xMin, hole.yMax, hole.xMax, hole.yMax + sw));             // north
            Strip(Rect.MinMaxRect(hole.xMin, hole.yMin - sw, hole.xMax, hole.yMin));             // south

            // ---------------------------------------------------------- wire up
            el.platform = plat;
            el.halfSize = new Vector2(hx, hz);
            el.topY = topY; el.bottomY = bottomY;
            el.pin = Pin; el.powered = false;
            el.railing = rail; el.railingDrop = RailDrop;
            el.railingButtons = new[] { up.GetComponent<Lootable>(), down.GetComponent<Lootable>() };
            el.beaconRotor = rotor; el.beaconLight = light; el.beaconLens = lens.GetComponent<Renderer>();
            el.lensOn = mLensOn; el.lensOff = mLensOff;
            el.holeGuards = gs;
            log.AppendLine($"lab elevator: platform {2f * hx:0.0} x {2f * hz:0.0} m, travels {topY - bottomY:0.00} m (hangar {topY:0.00} -> lab {bottomY:0.00}), hidden + unpowered until the PIN is entered");
        }

        // ================================================================ old stairs
        static int RemoveOldStairs(Transform hangar, bool undo)
        {
            var kill = hangar.Cast<Transform>().Where(t =>
            {
                if (OldStairExact.Contains(t.name)) return true;
                if (!OldStairPrefixes.Any(p => t.name.StartsWith(p))) return false;
                var p2 = t.localPosition;
                return p2.x > -0.5f && p2.x < 7f && p2.z > -6.6f && p2.z < 0.6f;   // only around the stair hole
            }).ToList();
            foreach (var t in kill)
            {
                if (undo) Undo.DestroyObjectImmediate(t.gameObject); else Object.DestroyImmediate(t.gameObject);
            }
            return kill.Count;
        }

        /// Top of the hangar floor tiles (so the parked platform is exactly flush with them).
        static float HangarFloorTop(Transform hangar, Transform[] all, float fallback)
        {
            if (!hangar) return fallback;
            var tile = hangar.Cast<Transform>().FirstOrDefault(t => t.name.StartsWith("FloorTile") && PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject) == TilePrefab)
                       ?? hangar.Cast<Transform>().FirstOrDefault(t => t.name.StartsWith("FloorTile"));
            return tile && TryBounds(tile.gameObject, out var b) ? b.max.y : hangar.position.y;
        }

        // ================================================================ helpers
        static SFElevatorButton MakeButton(GameObject go, SFElevatorButton.Kind kind, SFElevator el)
        {
            var l = go.GetComponent<Lootable>();
            if (!l) l = go.AddComponent<Lootable>();
            l.move = LootMove.Open; l.infinite = true; l.destroyWhenEmpty = false; l.contents = new Lootable.Entry[0];
            var b = go.AddComponent<SFElevatorButton>();
            b.kind = kind; b.elevator = el;
            return b;
        }

        /// A primitive in the parent's local space (moving parts: never static).
        static GameObject Prim(Transform parent, PrimitiveType type, string name, Vector3 localPos, Vector3 localScale, Material m, bool collider)
        {
            var g = GameObject.CreatePrimitive(type);
            g.name = name;
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localScale = localScale;
            if (m) g.GetComponent<Renderer>().sharedMaterial = m;
            if (!collider) Object.DestroyImmediate(g.GetComponent<Collider>());
            return g;
        }

        /// Moving prefab copy: no static flags (static batching would freeze it), no colliders, no lights of its own.
        static void Clean(GameObject go)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0);
            foreach (var col in go.GetComponentsInChildren<Collider>(true)) col.enabled = false;
            foreach (var l in go.GetComponentsInChildren<Light>(true)) l.enabled = false;
        }

        static void SetLumen(Light l, float lumen)
        {
            try
            {
                var pi = typeof(Light).GetProperty("lightUnit");
                if (pi != null && pi.CanWrite) pi.SetValue(l, System.Enum.Parse(pi.PropertyType, "Lumen"));
            }
            catch { }
            l.intensity = lumen;
        }

        static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        static int Axis(Vector3 v)
        {
            float x = Mathf.Abs(v.x), y = Mathf.Abs(v.y), z = Mathf.Abs(v.z);
            return x >= y && x >= z ? 0 : (y >= z ? 1 : 2);
        }

        static int LocalAxis(Transform t, Vector3 world) => Axis(Quaternion.Inverse(t.rotation) * world);

        // world bounds of all meshes (valid right after instantiating, unlike Renderer.bounds)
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
