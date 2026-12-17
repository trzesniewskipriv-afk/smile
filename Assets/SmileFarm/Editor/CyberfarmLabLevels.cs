// Tools > Smile Cyberfarm > 14. Lab + Garden: rebuild walls (3D Free Modular Kit)
// Builds the walls of Adam's lab and the whole Garden (lower level) from Barking Dog's "3D Free Modular Kit"
// (see CyberfarmLabKit). Everything here is rebuilt on every run; "3. Build farm" runs it too.
//  * LabRoot/"Lab Shell": dark metal floor plates (Polygonautic prop_FloorPlate) over the 18 x 18 m room, kit walls on all 4 sides from the floor to the lab
//    ceiling, a kit door arch in the middle of the north wall, kit roof tiles under the LabCeiling boxes (the hangar
//    stair hole stays open). Invisible boxes do the collisions.
//  * LabRoot/"Garden (lower level)": a corridor from the north door, a staircase 4.4 m down and the Garden hall
//    (kit floor, walls and roof tiles, lights, neon ring, its own lighting volume). The hall keeps the footprint it
//    had before the kit change, so hand-placed Garden props stay inside it.
// Adam, his furniture and everything else in the lab come from layout.json and are never touched.
//  * LabRoot/"Lab Elevator": the secret platform elevator hangar <-> lab in the old stair hole (CyberfarmLabElevator).
// Ceilings: the kit's flat ceiling tiles (Roof_02), with the plain dark ceiling boxes kept visible as a backing just
// above them, so no seam can ever show the forest above ground.
// BuildVersion: bump it when this builder changes - Unity then rebuilds the lab + Garden once by itself on load.
//
// Upgrade from the old Creepy_Cat lab: the first time Unity loads this (or opens SmileMap) while the old room
// (LabRoom = Simple_Room_01, with LabConsole / LabGearPanel) is still in the scene, those are deleted, the lab and
// Garden are rebuilt and the scene is saved. The old lab-only tools (13. Open lab ceiling, Swap selected wall) are
// deleted from the project at the same time - the new shell leaves the stair hole open by itself.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;

namespace SmileFarm.EditorTools
{
    [InitializeOnLoad]
    public static class CyberfarmLabLevels
    {
        public const string ShellName = "Lab Shell", LevelName = "Garden (lower level)";
        const int BuildVersion = 5;                         // 2: ceiling boxes kept as backing; 3: flat Roof_02 ceiling tiles (no edge-trim lines); 4: lab floor plates
                                                            // 5: thin plates, doorway backing (no see-through holes), hangar stairs -> hidden elevator
        const string PrefBuilt = "SmileCyberfarm.LabKitBuildVersion";
        const float RoofGap = 0.02f;                        // kit roof tiles hang this far under their ceiling box
        // the lab room's floor (lab only - corridor and Garden keep the kit floor)
        const string LabFloorPlate = "Assets/Polygonautic/SeedHunter/Prefabs/Plates/prop_FloorPlate.prefab";
        const float PlateThickness = 0.015f;               // floor plates are squashed to this (top sits just above the floor)
        const float BackingInset = 0.03f;                   // doorway backing boxes hide this far inside the kit meshes

        // footprint in LabRoot space (x, z); heights relative to the lab floor (LabRoot y)
        static readonly Rect Room = new Rect(0f, 0f, 18f, 18f);                        // lab interior (inner wall faces)
        static readonly Rect Hall = Rect.MinMaxRect(-19.48f, -19.48f, 37.48f, 37.48f); // Garden hall (inner wall faces)
        const float DefaultCeiling = 4.53f;     // used when the LabCeiling boxes are missing
        const float HallFloor = -4.4f, HallCeiling = -0.4f;
        const float CorridorHeight = 4f;
        const float StairStart = 8.38f;         // the stairs start this far out from the lab's inner wall face
        const int Steps = 22;
        const float Rise = 0.2f, Run = 0.3f;    // 22 x 0.2 m = 4.4 m down to the hall floor
        const float Slab = 0.4f, WallThick = 0.3f;
        const float MinRoofTile = 2f;           // hall ceiling strips narrower than this keep the plain ceiling box
        // which lab walls get the door arch + corridor + stairs down to the Garden; the rest are solid kit walls
        static readonly HashSet<string> OpenSides = new() { "North" };

        // the old Creepy_Cat lab, removed when an older scene is upgraded
        static readonly string[] OldRoomItems = { "LabRoom", "LabConsole", "LabGearPanel" };
        static readonly string[] OldTools = { "Assets/SmileFarm/Editor/CyberfarmLabHole.cs", "Assets/SmileFarm/Editor/CyberfarmWallSwap.cs" };

        struct Side
        {
            public string name;
            public bool alongX;     // true: wall runs along X (south/north)
            public float inner;     // decorated face coordinate on the normal axis (world)
            public float sign;      // +1: outward = +axis
            public float center;    // door centre along the wall
            public float thick;     // wall thickness behind the face
            public float Plane => inner + sign * thick;                                                // outer face
            public Vector3 Out => alongX ? new Vector3(0f, 0f, sign) : new Vector3(sign, 0f, 0f);      // away from the lab
            public Vector3 Along => alongX ? Vector3.right : Vector3.forward;
        }

        /// Prefabs this builder places itself - CyberfarmAutoRecord never records them inside Lab Shell / Garden.
        public static bool IsBuiltPrefab(string path) =>
            !string.IsNullOrEmpty(path) && (path.StartsWith(CyberfarmLabKit.KitRoot, System.StringComparison.OrdinalIgnoreCase)
                                            || string.Equals(path, LabFloorPlate, System.StringComparison.OrdinalIgnoreCase));

        // ================================================================ menu + upgrade
        static CyberfarmLabLevels()
        {
            EditorApplication.delayCall += Upgrade;
            EditorSceneManager.sceneOpened += (s, m) => Upgrade();
        }

        public static void RunMenu()
        {
            var scene = SceneManager.GetActiveScene();
            var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "MadScientistCyberfarm");
            if (!root) { Debug.LogWarning("[Cyberfarm] lab walls: farm root not found (is SmileMap open?)"); return; }
            var log = new StringBuilder();
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Lab + Garden walls");
            int g = Undo.GetCurrentGroup();
            Apply(root.transform, log, true);
            Undo.CollapseUndoOperations(g);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[Cyberfarm] Lab and Garden rebuilt in the 3D Free Modular Kit. Adam says the new walls are 30% more sciencey. Scene saved.\n" + log);
        }

        static void Upgrade()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) return;
            foreach (var p in OldTools)
                if (File.Exists(p) && AssetDatabase.DeleteAsset(p)) Debug.Log("[Cyberfarm] removed the old lab tool " + Path.GetFileName(p) + " (replaced by the 3D Free Modular Kit lab).");

            var scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) return;
            var root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "MadScientistCyberfarm");
            var labRoot = root ? root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "LabRoot") : null;
            if (!labRoot) return;
            var old = labRoot.Cast<Transform>().Where(t => OldRoomItems.Contains(t.name)).ToList();
            bool outdated = EditorPrefs.GetInt(PrefBuilt, 1) < BuildVersion;
            if (old.Count == 0 && !outdated) return;

            var log = new StringBuilder();
            foreach (var t in old) { log.AppendLine("removed old lab piece " + t.name); Object.DestroyImmediate(t.gameObject); }
            Apply(root.transform, log);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log(old.Count > 0
                ? "[Cyberfarm] Lab upgraded: the old Creepy_Cat room, its doorways and wall panels are gone; lab and Garden walls are now the 3D Free Modular Kit. Scene saved.\n" + log
                : "[Cyberfarm] Lab + Garden rebuilt with the updated builder (v" + BuildVersion + "): paper-thin floor plates, doorway holes plugged, and the hangar stairs became a secret elevator (PIN on the ATM). Scene saved.\n" + log);
        }

        // ================================================================ build
        public static void Apply(Transform farmRoot, StringBuilder log, bool undo = false)
        {
            var all = farmRoot.GetComponentsInChildren<Transform>(true);
            var labRoot = all.FirstOrDefault(t => t.name == "LabRoot");
            if (!labRoot) { log.AppendLine("lab walls: LabRoot not found"); return; }
            EditorPrefs.SetInt(PrefBuilt, BuildVersion);
            foreach (var t in labRoot.Cast<Transform>().Where(t => t.name == ShellName || t.name == LevelName || t.name == CyberfarmLabElevator.RootName).ToList())
                Kill(t.gameObject, undo);
            all = farmRoot.GetComponentsInChildren<Transform>(true);
            if (Quaternion.Angle(labRoot.rotation, Quaternion.identity) > 0.5f) log.AppendLine("  !! LabRoot is rotated - the lab walls assume it is not");

            Vector3 o = labRoot.position;
            float floorY = o.y;
            var ceilings = all.Where(t => t && t.name.StartsWith("LabCeiling") && t.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh).ToList();
            float ceilBottom = ceilings.Count > 0 ? ceilings.Min(c => WorldBox(c).min.y) : floorY + DefaultCeiling;
            var room = new Rect(Room.x + o.x, Room.y + o.z, Room.width, Room.height);
            var hall = new Rect(Hall.x + o.x, Hall.y + o.z, Hall.width, Hall.height);

            var mPanel = CyberfarmMaterials.Plain("SF_LabPanel", new Color(0.80f, 0.82f, 0.82f, 1f), 0.35f, 0.55f);
            var mStep = CyberfarmMaterials.Plain("SF_LabStep", new Color(0.42f, 0.43f, 0.44f, 1f), 0.7f, 0.5f);
            var mFloor = Mat("SF_Concrete");
            var mYellow = Mat("SF_HazardYellow"); var mNeon = Mat("SF_Neon_0_220_259");
            var mCeil = ceilings.Count > 0 && ceilings[0].TryGetComponent<Renderer>(out var cr) ? cr.sharedMaterial : mPanel;
            var kit = CyberfarmLabKit.Load(log);
            float thick = kit != null ? kit.WallThickness : WallThick;
            float core = Mathf.Max(WallThick, 2f * thick);    // stair cores carry kit walls back to back
            log.AppendLine($"lab room {room.width:0} x {room.height:0} m, floor {floorY:0.00}, ceiling {ceilBottom:0.00} ({ceilBottom - floorY:0.00} m high)");

            // ---------------------------------------------------------- the lab room shell
            var shell = NewChild(labRoot, ShellName, undo);
            Dress(Cube(shell, "Floor", new Vector3(room.xMin - thick, floorY - 0.3f, room.yMin - thick), new Vector3(room.xMax + thick, floorY, room.yMax + thick), mFloor), kit);
            var plate = AssetDatabase.LoadAssetAtPath<GameObject>(LabFloorPlate);
            int plates = kit != null && plate ? kit.Cover(shell, plate, room, floorY + PlateThickness, PlateThickness) : 0;
            if (plates == 0) kit?.Floor(shell, room, floorY);   // plates missing: kit floor instead
            log.AppendLine(plates > 0 ? $"lab floor: {plates} floor plates (prop_FloorPlate, {PlateThickness * 100f:0.#} cm thin)" : "lab floor: prop_FloorPlate not found - kit floor tiles used");

            // ceiling: the LabCeiling boxes (layout.json) keep colliding and stay visible as the dark backing; with the
            // kit they get roof tiles underneath, box by box, so the stair hole up to the hangar stays open
            int nc = 0;
            foreach (var c in ceilings)
            {
                var r = c.GetComponent<Renderer>();
                if (r && !r.enabled) { if (undo) Undo.RecordObject(r, "Lab walls"); r.enabled = true; }
                if (kit == null) continue;
                var cb = WorldBox(c);
                var rect = Rect.MinMaxRect(Mathf.Max(cb.min.x, room.xMin), Mathf.Max(cb.min.z, room.yMin), Mathf.Min(cb.max.x, room.xMax), Mathf.Min(cb.max.z, room.yMax));
                if (rect.width < 0.3f || rect.height < 0.3f) continue;
                kit.Roof(shell, rect, cb.min.y - RoofGap);
                nc++;
            }

            var sides = new[]
            {
                new Side { name = "South", alongX = true,  inner = room.yMin, sign = -1, center = room.center.x, thick = thick },
                new Side { name = "North", alongX = true,  inner = room.yMax, sign = +1, center = room.center.x, thick = thick },
                new Side { name = "West",  alongX = false, inner = room.xMin, sign = -1, center = room.center.y, thick = thick },
                new Side { name = "East",  alongX = false, inner = room.xMax, sign = +1, center = room.center.y, thick = thick },
            };
            var ceilingCuts = new List<Rect>();
            var level = NewChild(labRoot, LevelName, undo);
            float hallFloor = floorY + HallFloor, hallCeil = floorY + HallCeiling;

            foreach (var s0 in sides)
            {
                var s = s0;
                // south/north walls run past the corners by the wall thickness so the corners close
                float aStart = s.alongX ? room.xMin - thick : room.yMin, aEnd = s.alongX ? room.xMax + thick : room.yMax;
                if (!OpenSides.Contains(s.name))
                {
                    LabWall(shell, s, aStart, aEnd, floorY, ceilBottom, kit, mPanel);
                    continue;
                }
                float a0 = s.center - CyberfarmLabKit.Module * 0.5f, a1 = s.center + CyberfarmLabKit.Module * 0.5f;
                LabWall(shell, s, aStart, a0, floorY, ceilBottom, kit, mPanel);
                LabWall(shell, s, a1, aEnd, floorY, ceilBottom, kit, mPanel);
                float doorW = OpenDoor(shell, ref s, a0, a1, floorY, ceilBottom, kit, mPanel, log);
                BuildCorridor(level, s, doorW, floorY, hallFloor, hallCeil, core, kit, mPanel, mFloor, mStep, mYellow, mCeil, mNeon, ceilingCuts, log);
            }
            log.AppendLine($"lab shell: 4 walls, floor, {nc} ceiling boxes dressed (stair hole left open)");

            // ---------------------------------------------------------- the Garden hall
            var hubT = new GameObject("GardenHall").transform; hubT.SetParent(level, false);
            Dress(Cube(hubT, "HubFloor", new Vector3(hall.xMin, hallFloor - 0.3f, hall.yMin), new Vector3(hall.xMax, hallFloor, hall.yMax), mFloor), kit);
            kit?.Floor(hubT, hall, hallFloor + 0.005f);
            float top = floorY - 0.02f;
            foreach (var r in Subtract(hall, ceilingCuts))
            {
                var c = Cube(hubT, "HubCeiling", new Vector3(r.xMin, hallCeil, r.yMin), new Vector3(r.xMax, top, r.yMax), mCeil);
                if (kit != null && Mathf.Min(r.width, r.height) >= MinRoofTile) kit.Roof(hubT, r, hallCeil - RoofGap, 0.35f);   // box stays visible behind
            }
            float wt = WallThick;
            Dress(Cube(hubT, "HubWall_S", new Vector3(hall.xMin - wt, hallFloor - 0.3f, hall.yMin - wt), new Vector3(hall.xMax + wt, top, hall.yMin), mPanel), kit);
            Dress(Cube(hubT, "HubWall_N", new Vector3(hall.xMin - wt, hallFloor - 0.3f, hall.yMax), new Vector3(hall.xMax + wt, top, hall.yMax + wt), mPanel), kit);
            Dress(Cube(hubT, "HubWall_W", new Vector3(hall.xMin - wt, hallFloor - 0.3f, hall.yMin), new Vector3(hall.xMin, top, hall.yMax), mPanel), kit);
            Dress(Cube(hubT, "HubWall_E", new Vector3(hall.xMax, hallFloor - 0.3f, hall.yMin), new Vector3(hall.xMax + wt, top, hall.yMax), mPanel), kit);
            if (kit != null)
            {
                var kitT = new GameObject("KitWalls").transform; kitT.SetParent(hubT, false);
                float ov = thick;   // south/north walls run past the corners so the corners close
                kit.Wall(kitT, new Vector3(hall.xMin - ov, hallFloor, hall.yMin), Vector3.right, hall.width + 2 * ov, hallFloor, hallCeil, Vector3.forward);
                kit.Wall(kitT, new Vector3(hall.xMin - ov, hallFloor, hall.yMax), Vector3.right, hall.width + 2 * ov, hallFloor, hallCeil, Vector3.back);
                kit.Wall(kitT, new Vector3(hall.xMin, hallFloor, hall.yMin), Vector3.forward, hall.height, hallFloor, hallCeil, Vector3.right);
                kit.Wall(kitT, new Vector3(hall.xMax, hallFloor, hall.yMin), Vector3.forward, hall.height, hallFloor, hallCeil, Vector3.left);
            }
            // neon ring on the floor + lights in a 3x3 grid
            var hc = hall.center; float ring = 5f, rw = 0.12f, ny = hallFloor + 0.01f;
            Cube(hubT, "NeonRing", new Vector3(hc.x - ring, ny, hc.y - ring), new Vector3(hc.x + ring, ny + 0.02f, hc.y - ring + rw), mNeon, false);
            Cube(hubT, "NeonRing", new Vector3(hc.x - ring, ny, hc.y + ring - rw), new Vector3(hc.x + ring, ny + 0.02f, hc.y + ring), mNeon, false);
            Cube(hubT, "NeonRing", new Vector3(hc.x - ring, ny, hc.y - ring), new Vector3(hc.x - ring + rw, ny + 0.02f, hc.y + ring), mNeon, false);
            Cube(hubT, "NeonRing", new Vector3(hc.x + ring - rw, ny, hc.y - ring), new Vector3(hc.x + ring, ny + 0.02f, hc.y + ring), mNeon, false);
            for (int ix = -1; ix <= 1; ix++)
                for (int iz = -1; iz <= 1; iz++)
                    AddPointLight(hubT, "HubLight", new Vector3(hc.x + ix * hall.width / 3f, hallCeil - 0.4f, hc.y + iz * hall.height / 3f), new Color(0.85f, 0.92f, 1f), 9000f, 18f);
            AddPointLight(hubT, "HubCenterGlow", new Vector3(hc.x, hallFloor + 1.2f, hc.y), new Color(0.2f, 0.9f, 1f), 2500f, 9f);
            HubVolume(hubT, all, new Vector3(hc.x, (hallFloor + hallCeil) * 0.5f, hc.y), new Vector3(hall.width, hallCeil - hallFloor, hall.height));
            log.AppendLine($"Garden hall {hall.width:0} x {hall.height:0} m, floor {hallFloor:0.00} ({floorY - hallFloor:0.0} m below the lab)");
            log.AppendLine(kit != null ? $"3D Free Modular Kit: {kit.Pieces} pieces (walls, door arches, floor and roof tiles)" : "kit missing: plain panels used");

            // ---------------------------------------------------------- hangar stairs -> hidden platform elevator
            try { CyberfarmLabElevator.Build(farmRoot, labRoot, floorY, log, undo); }
            catch (System.Exception e) { log.AppendLine("!! lab elevator: " + e); }
        }

        // ------------------------------------------------------------ lab walls + door
        /// One straight stretch of lab wall a0..a1: kit panels on the face, an invisible box behind it.
        static void LabWall(Transform T, Side s, float a0, float a1, float y0, float y1, CyberfarmLabKit kit, Material mPanel)
        {
            if (a1 - a0 < 0.05f) return;
            Dress(Cube(T, "Wall_" + s.name, P(s, a0, s.inner, y0), P(s, a1, s.inner + s.sign * WallThick, y1), mPanel), kit);
            kit?.Wall(T, P(s, a0, s.inner, y0), s.Along, a1 - a0, y0, y1, -s.Out);
        }

        /// Door arch in the slot a0..a1 (corridor height), a kit panel above it up to the ceiling, colliders around the
        /// opening. Re-centres the side on the arch's measured opening and returns the opening width.
        static float OpenDoor(Transform T, ref Side s, float a0, float a1, float floorY, float ceilBottom, CyberfarmLabKit kit, Material mFrame, StringBuilder log)
        {
            var door = new GameObject("Door_" + s.name).transform; door.SetParent(T, false);
            float doorTop = Mathf.Min(floorY + CorridorHeight, ceilBottom);
            float mid = s.inner + s.sign * s.thick * 0.5f;     // arch centred on the wall
            bool arch = kit != null && kit.Doorway(door, s.Along, a0, a1, floorY, doorTop, mid);
            if (kit != null && ceilBottom - doorTop > 0.05f) kit.Wall(door, P(s, a0, s.inner, doorTop), s.Along, a1 - a0, doorTop, ceilBottom, -s.Out);

            float doorW = a1 - a0, doorH = doorTop - floorY; string how = "planned";
            if (arch && CyberfarmLabKit.MeasureOpening(door, s.Along, a0, a1, floorY, out var oc, out var ow, out var oh))
            {
                s.center = oc; doorW = Mathf.Min(ow, a1 - a0); doorH = Mathf.Min(oh, doorTop - floorY); how = "measured";
            }
            float o0 = s.center - doorW * 0.5f, o1 = s.center + doorW * 0.5f;
            float p0 = s.inner, p1 = s.inner + s.sign * Mathf.Max(WallThick, s.thick);
            var boxes = new List<GameObject>();
            if (o0 - a0 > 0.05f) boxes.Add(Cube(door, "Panel", P(s, a0, p0, floorY), P(s, o0, p1, ceilBottom), mFrame));
            if (a1 - o1 > 0.05f) boxes.Add(Cube(door, "Panel", P(s, o1, p0, floorY), P(s, a1, p1, ceilBottom), mFrame));
            boxes.Add(Cube(door, "Lintel", P(s, o0, p0, floorY + doorH), P(s, o1, p1, ceilBottom), mFrame));
            foreach (var b in boxes) Dress(b, kit);

            // visible backing inside the arch (the kit arch is open on its outer sides and the kit walls are one-sided,
            // so without this you could look through the jambs at the forest): solid dark boxes filling the arch body
            // around the opening, over its whole depth, tucked a few cm inside the arch meshes
            if (kit != null)
            {
                float dHalf = Mathf.Max(kit.DoorDepth, s.thick) * 0.5f - BackingInset;
                float q0 = mid - dHalf, q1 = mid + dHalf, i = BackingInset;
                var back = new GameObject("DoorBacking").transform; back.SetParent(door, false);
                if (o0 - a0 > 0.02f) Cube(back, "Jamb", P(s, a0 + i, q0, floorY), P(s, o0 - i, q1, doorTop - i), mFrame, false);
                if (a1 - o1 > 0.02f) Cube(back, "Jamb", P(s, o1 + i, q0, floorY), P(s, a1 - i, q1, doorTop - i), mFrame, false);
                if (doorTop - (floorY + doorH) > 0.02f) Cube(back, "Head", P(s, o0, q0, floorY + doorH + i), P(s, o1, q1, doorTop - i), mFrame, false);
            }
            log.AppendLine($"  {s.name} door: kit arch {(arch ? "placed" : "missing")}, opening {doorW:0.00} x {doorH:0.00} m ({how})");
            return doorW;
        }

        // ------------------------------------------------------------ corridor + stairs
        static void BuildCorridor(Transform T, Side s, float doorW, float floorY, float hallFloor, float hallCeil, float core, CyberfarmLabKit kit,
                                  Material mPanel, Material mFloor, Material mStep, Material mYellow, Material mCeil, Material mNeon, List<Rect> cuts, StringBuilder log)
        {
            var cor = new GameObject("Corridor_" + s.name).transform; cor.SetParent(T, false);
            float half = doorW * 0.5f, a0 = s.center - half, a1 = s.center + half, w = WallThick;
            // Q's distance d is measured from the lab wall's OUTER face
            float dStair = StairStart - s.thick, stairLen = Steps * Run, dEnd = dStair + stairLen;
            float yTop = floorY + CorridorHeight;
            float archOut = kit != null ? Mathf.Max(0f, kit.DoorDepth * 0.5f - s.thick * 0.5f) : 0f;   // arch reaches this far into the corridor
            var N = s.Out; var A = s.Along;

            // flat part (boxes = colliders; the kit pieces are the looks). The floor starts inside the wall slot.
            Dress(Cube(cor, "Floor", Q(s, a0 - w, -s.thick, floorY - Slab), Q(s, a1 + w, dStair, floorY), mFloor), kit);
            Dress(Cube(cor, "Wall", Q(s, a0 - w, 0f, floorY), Q(s, a0, dStair, yTop), mPanel), kit);
            Dress(Cube(cor, "Wall", Q(s, a1, 0f, floorY), Q(s, a1 + w, dStair, yTop), mPanel), kit);
            Cube(cor, "Ceiling", Q(s, a0 - w, 0f, yTop), Q(s, a1 + w, dEnd, yTop + 0.3f), mCeil);   // stays visible behind the kit roof
            Cube(cor, "NeonStrip", Q(s, s.center - 0.05f, 0.2f, yTop - 0.04f), Q(s, s.center + 0.05f, dEnd - 0.2f, yTop), mNeon, false);
            AddPointLight(cor, "CorridorLight", Mid(Q(s, a0, 0.5f * dStair, yTop - 0.5f), Q(s, a1, 0.5f * dStair, yTop - 0.5f)), new Color(1f, 0.93f, 0.82f), 3000f, 9f);

            // stairwell walls go down to the hall floor; the hall ceiling is left open above the stairs.
            // With the kit they are solid cores: kit wall facing the stairs + kit wall facing the hall, back to back.
            Dress(Cube(cor, "StairWall", Q(s, a0 - core, dStair, hallFloor), Q(s, a0, dEnd, yTop), mPanel), kit);
            Dress(Cube(cor, "StairWall", Q(s, a1, dStair, hallFloor), Q(s, a1 + core, dEnd, yTop), mPanel), kit);
            Dress(Cube(cor, "StairEndWall", Q(s, a0 - core, dEnd, hallCeil), Q(s, a1 + core, dEnd + WallThick, yTop + 0.3f), mPanel), kit);
            cuts.Add(XZ(Q(s, a0 - w, dStair, 0f), Q(s, a1 + w, dEnd, 0f)));

            if (kit != null)
            {
                var k = new GameObject("KitPieces").transform; k.SetParent(cor, false);
                kit.Floor(k, XZ(Q(s, a0, -s.thick, 0f), Q(s, a1, dStair, 0f)), floorY + 0.005f);
                kit.Roof(k, XZ(Q(s, a0, 0f, 0f), Q(s, a1, dEnd, 0f)), yTop - RoofGap);
                // corridor walls (from just past the door arch to the stairs)
                kit.Wall(k, Q(s, a0, archOut, floorY), N, dStair - archOut, floorY, yTop, A);
                kit.Wall(k, Q(s, a1, archOut, floorY), N, dStair - archOut, floorY, yTop, -A);
                // dark backing just behind those walls along the whole flat corridor (incl. the wall slot and the arch's
                // corridor side), so no gap between arch, lab wall and corridor wall shows the outside
                float bi = BackingInset;
                Cube(k, "CorridorBacking", Q(s, a0 - w, -s.thick + bi, floorY), Q(s, a0 - bi, dStair, yTop), mPanel, false);
                Cube(k, "CorridorBacking", Q(s, a1 + bi, -s.thick + bi, floorY), Q(s, a1 + w, dStair, yTop), mPanel, false);
                // stairwell, stair side (hall floor up to the corridor roof)
                kit.Wall(k, Q(s, a0, dStair, hallFloor), N, stairLen, hallFloor, yTop, A);
                kit.Wall(k, Q(s, a1, dStair, hallFloor), N, stairLen, hallFloor, yTop, -A);
                // stairwell end wall above the hall ceiling (hall ceiling up to the corridor roof)
                kit.Wall(k, Q(s, a0 - core, dEnd, hallCeil), A, (a1 + core) - (a0 - core), hallCeil, yTop, -N);
                // stair cores, hall side + both ends (hall floor up to the hall ceiling)
                kit.Wall(k, Q(s, a0 - core, dStair, hallFloor), N, stairLen, hallFloor, hallCeil, -A);
                kit.Wall(k, Q(s, a1 + core, dStair, hallFloor), N, stairLen, hallFloor, hallCeil, A);
                kit.Wall(k, Q(s, a0 - core, dEnd, hallFloor), A, core, hallFloor, hallCeil, N);
                kit.Wall(k, Q(s, a1, dEnd, hallFloor), A, core, hallFloor, hallCeil, N);
                kit.Wall(k, Q(s, a0 - core, dStair, hallFloor), A, core, hallFloor, hallCeil, -N);
                kit.Wall(k, Q(s, a1, dStair, hallFloor), A, core, hallFloor, hallCeil, -N);
            }

            // solid steps (every 4th hazard yellow), collision by one ramp
            for (int i = 0; i < Steps; i++)
            {
                float d0 = dStair + i * Run, d1 = d0 + Run, y = floorY - (i + 1) * Rise;
                Cube(cor, "Step" + i, Q(s, a0, d0, hallFloor - 0.05f), Q(s, a1, d1, y), i % 4 == 0 ? mYellow : mStep, false);
            }
            var bottom = Q(s, s.center, dEnd + 0.3f, hallFloor);
            var topP = Q(s, s.center, dStair - 0.3f, floorY);
            var dir = (topP - bottom).normalized;
            var ramp = new GameObject("StairRamp (Alex)").transform; ramp.SetParent(cor, false);
            var rot = Quaternion.LookRotation(dir, Vector3.up);
            ramp.SetPositionAndRotation((topP + bottom) * 0.5f - rot * Vector3.up * 0.05f, rot);
            ramp.gameObject.AddComponent<BoxCollider>().size = new Vector3(doorW, 0.1f, (topP - bottom).magnitude);
            AddPointLight(cor, "StairLight", Mid(Q(s, a0, dStair + stairLen * 0.5f, floorY + 1.5f), Q(s, a1, dStair + stairLen * 0.5f, floorY + 1.5f)), new Color(1f, 0.93f, 0.82f), 3500f, 10f);

            // the corridor roofs sit just under the forest floor: warn if one would poke out
            foreach (float d in new[] { 0f, dStair, dEnd })
                GroundCheck(log, $"{s.name} corridor at {d:0.0} m", Q(s, s.center, d, 0f), yTop + 0.3f);
            log.AppendLine($"  {s.name} corridor {dStair:0.0} m + {Steps} steps down, {doorW:0.0} m wide");
        }

        // ------------------------------------------------------------ helpers
        // P: along-wall a, perpendicular coordinate p (world value on the normal axis), height y
        static Vector3 P(Side s, float a, float p, float y) => s.alongX ? new Vector3(a, y, p) : new Vector3(p, y, a);
        // Q: along-wall a, distance d outward from the wall's OUTER face, height y
        static Vector3 Q(Side s, float a, float d, float y) => P(s, a, s.Plane + s.sign * d, y);
        static Vector3 Mid(Vector3 a, Vector3 b) => (a + b) * 0.5f;
        static Rect XZ(Vector3 a, Vector3 b) => Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.z, b.z), Mathf.Max(a.x, b.x), Mathf.Max(a.z, b.z));

        static Transform NewChild(Transform parent, string name, bool undo)
        {
            var go = new GameObject(name);
            if (undo) Undo.RegisterCreatedObjectUndo(go, "Lab + Garden walls");
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        static void Kill(GameObject go, bool undo)
        {
            if (!go) return;
            if (undo) Undo.DestroyObjectImmediate(go); else Object.DestroyImmediate(go);
        }

        // the kit piece on top is what you see: keep the box's collider, hide its renderer
        static void Dress(GameObject box, CyberfarmLabKit kit)
        {
            if (kit != null && box.TryGetComponent<Renderer>(out var r)) r.enabled = false;
        }

        static void GroundCheck(StringBuilder log, string what, Vector3 p, float roofTop)
        {
            foreach (var t in Terrain.activeTerrains)
            {
                var tp = t.transform.position; var size = t.terrainData.size;
                if (p.x < tp.x || p.z < tp.z || p.x > tp.x + size.x || p.z > tp.z + size.z) continue;
                float h = t.SampleHeight(p) + tp.y;
                if (roofTop > h - 0.2f)
                    log.AppendLine($"  !! {what}: roof top {roofTop:0.00} is only {h - roofTop:0.00} m under the ground ({h:0.00}), it may poke out of the forest floor");
                return;
            }
        }

        static GameObject Cube(Transform parent, string name, Vector3 c0, Vector3 c1, Material m, bool collider = true)
        {
            var min = Vector3.Min(c0, c1); var max = Vector3.Max(c0, c1);
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            g.name = name;
            g.transform.SetParent(parent, false);
            g.transform.position = (min + max) * 0.5f;
            g.transform.localScale = Vector3.Max(max - min, Vector3.one * 0.01f);
            if (m) g.GetComponent<Renderer>().sharedMaterial = m;
            if (!collider) Object.DestroyImmediate(g.GetComponent<Collider>());
            GameObjectUtility.SetStaticEditorFlags(g, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ReflectionProbeStatic);
            return g;
        }

        static void AddPointLight(Transform parent, string name, Vector3 pos, Color color, float lumen, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            if (!go.GetComponent<HDAdditionalLightData>()) go.AddComponent<HDAdditionalLightData>();
            l.color = color; l.range = range; l.shadows = LightShadows.None;
            try
            {
                var pi = typeof(Light).GetProperty("lightUnit");
                if (pi != null && pi.CanWrite) pi.SetValue(l, System.Enum.Parse(pi.PropertyType, "Lumen"));
            }
            catch { }
            l.intensity = lumen;
        }

        static void HubVolume(Transform parent, Transform[] all, Vector3 center, Vector3 size)
        {
            var labVol = all.FirstOrDefault(t => t && t.name == "LabVolume");
            var profile = labVol && labVol.TryGetComponent<Volume>(out var v) ? v.sharedProfile : null;
            if (!profile) return;
            var go = new GameObject("HubVolume");
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            var box = go.AddComponent<BoxCollider>(); box.isTrigger = true; box.size = size;
            var vol = go.AddComponent<Volume>(); vol.isGlobal = false; vol.priority = 20f; vol.blendDistance = 1.5f; vol.sharedProfile = profile;
        }

        static Material Mat(string name) => AssetDatabase.LoadAssetAtPath<Material>($"Assets/SmileFarm/Materials/{name}.mat");

        // world box of an object's mesh (works while its renderer is switched off)
        static Bounds WorldBox(Transform t)
        {
            var acc = new Bounds(); bool has = false;
            if (t.TryGetComponent<MeshFilter>(out var mf) && mf.sharedMesh) AddBox(t.localToWorldMatrix, mf.sharedMesh.bounds, ref acc, ref has);
            return has ? acc : new Bounds(t.position, Vector3.zero);
        }

        static void AddBox(Matrix4x4 m, Bounds lb, ref Bounds acc, ref bool has)
        {
            for (int i = 0; i < 8; i++)
            {
                var p = m.MultiplyPoint3x4(lb.center + Vector3.Scale(lb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                if (!has) { acc = new Bounds(p, Vector3.zero); has = true; } else acc.Encapsulate(p);
            }
        }

        // rect minus rects, as a list of non-overlapping rects (grid split on all edges)
        static List<Rect> Subtract(Rect r, List<Rect> cuts)
        {
            var xs = new SortedSet<float> { r.xMin, r.xMax }; var zs = new SortedSet<float> { r.yMin, r.yMax };
            foreach (var c in cuts)
            {
                foreach (var x in new[] { c.xMin, c.xMax }) if (x > r.xMin && x < r.xMax) xs.Add(x);
                foreach (var z in new[] { c.yMin, c.yMax }) if (z > r.yMin && z < r.yMax) zs.Add(z);
            }
            var X = xs.ToList(); var Z = zs.ToList(); var outRects = new List<Rect>();
            for (int j = 0; j < Z.Count - 1; j++)
            {
                Rect? run = null;
                for (int i = 0; i < X.Count - 1; i++)
                {
                    var cell = Rect.MinMaxRect(X[i], Z[j], X[i + 1], Z[j + 1]);
                    bool cut = cuts.Any(c => c.Contains(cell.center));
                    if (!cut) run = run.HasValue ? Rect.MinMaxRect(run.Value.xMin, cell.yMin, cell.xMax, cell.yMax) : cell;
                    else if (run.HasValue) { outRects.Add(run.Value); run = null; }
                }
                if (run.HasValue) outRects.Add(run.Value);
            }
            // merge rows that have the same x span and touch, so the ceiling gets big tiles instead of thin strips
            var merged = new List<Rect>();
            foreach (var rc in outRects.OrderBy(q => q.xMin).ThenBy(q => q.xMax).ThenBy(q => q.yMin))
            {
                int last = merged.Count - 1;
                if (last >= 0 && Mathf.Abs(merged[last].xMin - rc.xMin) < 0.01f && Mathf.Abs(merged[last].xMax - rc.xMax) < 0.01f && Mathf.Abs(merged[last].yMax - rc.yMin) < 0.01f)
                    merged[last] = Rect.MinMaxRect(merged[last].xMin, merged[last].yMin, rc.xMax, rc.yMax);
                else merged.Add(rc);
            }
            return merged;
        }
    }
}
