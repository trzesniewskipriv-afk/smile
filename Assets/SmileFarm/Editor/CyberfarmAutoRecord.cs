// Tools > Smile Cyberfarm > 7/8/10 — keeps hand-placed props and lights alive across "3. Build farm" rebuilds.
//
// HOW IT WORKS: whenever the scene is saved (Ctrl+S / File > Save Project), the tool scans
// MadScientistCyberfarm and syncs it into SmileReports/cyberfarm/layout.json:
//   * NEW   - a prefab or point/spot light you placed by hand is recorded (props -> items, lights -> lights).
//             If it sits under something the layout already knows (LabRoot, HangarRoot, the cabin, another
//             recorded prop...) it is stored RELATIVE to that, so it moves along when the parent moves.
//             This includes props dropped deep inside a prefab (lamp on a shelf inside the cabin).
//   * MOVED - any layout prop/light you move, rotate, rescale (or re-colour, for lights) is written back,
//             in the right space: local for parented entries, world for the rest, honouring ground/yOff.
//   * DELETED - things this tool recorded are removed from the layout when you delete them.
//             Build-made entries are never removed automatically (use menu 10).
//
// SAFETY: a prop whose prefab went missing ("Name (MISSING)") is never treated as deleted; a save that would
// remove many recorded entries at once is held back (auto) or asks first (manual); duplicate names are made
// unique on the object itself; every write is atomic and the previous layout.json is kept in
// SmileReports/cyberfarm/layout_backups/ (last 30). Nothing is recorded during Play Mode.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SmileFarm.EditorTools
{
    [InitializeOnLoad]
    public static class CyberfarmAutoRecord
    {
        const string FarmName = "MadScientistCyberfarm";
        const string LayoutRel = "SmileReports/cyberfarm/layout.json";
        const string MarkerRel = "SmileReports/cyberfarm/recorded_props.json";
        const string LogRel = "SmileReports/cyberfarm/autosave_props_log.txt";
        const string BackupRel = "SmileReports/cyberfarm/layout_backups";
        const int KeepBackups = 30;
        const string MenuNow = "Tools/Smile Cyberfarm/7. Record hand-placed props now";
        const string MenuAuto = "Tools/Smile Cyberfarm/8. Auto-record props on save";
        const string PrefToggle = "SmileCyberfarm.AutoRecordPropsOnSave";

        static readonly HashSet<string> ExcludedGroups = new HashSet<string>
        { "Lost Robots (wandering)", "Farm Residents (AI)", "SmileMind Spots" };
        static readonly string[] IgnorePrefixes = { "DressCam", "(MISSING)", "_", "Combine", "Camera", "TMP" };
        // Build-recreated lights (CyberfarmLabLevels lights the Garden every rebuild, arcs add ArcLight, the
        // "light:"/"spot:" fx add Glow/Spot). Recording these would double them.
        static readonly HashSet<string> BlockedNames = new HashSet<string>
        { "ArcLight", "CorridorLight", "StairLight", "HubLight", "HubCenterGlow", "Glow", "Spot" };
        // Rebuilt from scratch by CyberfarmLabLevels every time: the pieces it places there (kit, floor plates) are never recorded
        // (props you place in there by hand still are).
        static readonly HashSet<string> GeneratedRoots = new HashSet<string> { CyberfarmLabLevels.ShellName, CyberfarmLabLevels.LevelName };

        static bool busy;
        static readonly Dictionary<string, Vector3> rootScaleCache = new Dictionary<string, Vector3>();

        [Serializable] class Marker { public List<string> props = new List<string>(); public List<string> lights = new List<string>(); }

        class Ctx
        {
            public string mode;
            public Scene scene;
            public Transform farm;
            public Dictionary<string, List<Transform>> byName = new Dictionary<string, List<Transform>>();
            public Dictionary<string, List<Light>> lightsByName = new Dictionary<string, List<Light>>();
            public List<FItem> items;
            public List<FLight> lights;
            public Marker marker;
            public HashSet<string> itemNames = new HashSet<string>();
            public HashSet<string> lightNames = new HashSet<string>();
            public HashSet<Transform> claimed = new HashSet<Transform>();   // scene objects already matched this run
            public HashSet<string> recordedNow = new HashSet<string>();
            public StringBuilder log = new StringBuilder();
            public int added, synced, removed, skipped, renamed, heldBack, adopted;
        }

        static CyberfarmAutoRecord() { EditorSceneManager.sceneSaved += OnSceneSaved; }

        static void OnSceneSaved(Scene scene)
        {
            if (!EditorPrefs.GetBool(PrefToggle, true)) return;
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode) return;
            var farm = FindFarm();
            if (!farm || farm.gameObject.scene != scene) return;   // only when the farm's own scene was saved
            Run("auto");
        }

        public static void RecordNow()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[SmileProps] exit Play Mode first."); return; }
            if (!FindFarm()) { Debug.LogWarning("[SmileProps] farm not found in the open scene."); return; }
            Run("manual");
        }

        public static void ToggleAuto()
        {
            bool on = !EditorPrefs.GetBool(PrefToggle, true);
            EditorPrefs.SetBool(PrefToggle, on);
            Debug.Log("[SmileProps] auto-record on save is now " + (on ? "ON" : "OFF") + ".");
        }

        public static bool ToggleAutoValidate()
        {
            Menu.SetChecked(MenuAuto, EditorPrefs.GetBool(PrefToggle, true));
            return true;
        }

        // ================================================================ menu 10
        public static void CleanMissing()
        {
            if (EditorApplication.isPlaying) return;
            var farm = FindFarm();
            if (!farm) { Debug.LogWarning("[SmileProps] farm not found."); return; }
            string proj = ProjectDir();
            var L = LoadLayout(proj, out string err);
            if (L == null) { Debug.LogError("[SmileProps] " + err); return; }

            var names = new HashSet<string>(farm.GetComponentsInChildren<Transform>(true).Select(t => t.name));
            bool Gone(string n) => !names.Contains(n);
            bool PrefabMissing(string n) => names.Contains(n + " (MISSING)");

            var goneItems = (L.items ?? new FItem[0])
                .Where(i => i != null && !string.IsNullOrEmpty(i.name) && string.IsNullOrEmpty(i.primitive) && Gone(i.name) && !PrefabMissing(i.name))
                .Select(i => i.name).ToList();
            var goneLights = (L.lights ?? new FLight[0])
                .Where(l => l != null && !string.IsNullOrEmpty(l.name) && Gone(l.name)).Select(l => l.name).ToList();
            var missingPrefab = (L.items ?? new FItem[0]).Where(i => i != null && PrefabMissing(i.name)).Select(i => i.name).ToList();

            if (goneItems.Count + goneLights.Count == 0)
            {
                Debug.Log("[SmileProps] nothing to clean - every layout item and light has an object." +
                          (missingPrefab.Count > 0 ? " (" + missingPrefab.Count + " item(s) have a MISSING prefab - kept: " + string.Join(", ", missingPrefab) + ")" : ""));
                return;
            }
            var all = goneItems.Concat(goneLights.Select(n => "light: " + n)).ToList();
            if (!EditorUtility.DisplayDialog("Remove missing layout entries?",
                "These layout entries have no object in the scene:\n\n" + string.Join("\n", all.Take(25)) +
                (all.Count > 25 ? "\n... and " + (all.Count - 25) + " more" : "") +
                (missingPrefab.Count > 0 ? "\n\n(" + missingPrefab.Count + " item(s) whose prefab is MISSING are kept.)" : "") +
                "\n\nRemove them from layout.json? Build-placed items renamed by other tools may show up here - cancel if unsure.",
                "Remove", "Cancel")) return;

            L.items = (L.items ?? new FItem[0]).Where(i => i == null || !goneItems.Contains(i.name)).ToArray();
            L.lights = (L.lights ?? new FLight[0]).Where(l => l == null || !goneLights.Contains(l.name)).ToArray();
            var marker = LoadMarker(proj);
            marker.props.RemoveAll(goneItems.Contains);
            marker.lights.RemoveAll(goneLights.Contains);
            SaveLayout(proj, L);
            SaveMarker(proj, marker);
            Debug.Log("[SmileProps] removed " + goneItems.Count + " item(s) and " + goneLights.Count + " light(s) from layout.json.");
        }

        // ================================================================ main pass
        static void Run(string mode)
        {
            if (busy) return;
            busy = true;
            try
            {
                string proj = ProjectDir();
                var L = LoadLayout(proj, out string err);
                if (L == null) { Debug.LogError("[SmileProps] " + err + " - nothing recorded, layout.json left untouched."); return; }
                rootScaleCache.Clear();

                var farm = FindFarm();
                var x = new Ctx
                {
                    mode = mode,
                    farm = farm,
                    scene = farm.gameObject.scene,
                    items = new List<FItem>(L.items ?? new FItem[0]),
                    lights = new List<FLight>(L.lights ?? new FLight[0]),
                    marker = LoadMarker(proj),
                };
                foreach (var i in x.items) if (i != null && !string.IsNullOrEmpty(i.name)) x.itemNames.Add(i.name);
                foreach (var l in x.lights) if (l != null && !string.IsNullOrEmpty(l.name)) x.lightNames.Add(l.name);
                // only objects that can be layout entries count for names (not the insides of prefabs)
                foreach (var t in farm.GetComponentsInChildren<Transform>(true))
                {
                    if (t == farm || !Trackable(t.gameObject)) continue;
                    if (!x.byName.TryGetValue(t.name, out var list)) x.byName[t.name] = list = new List<Transform>();
                    list.Add(t);
                }
                foreach (var l in farm.GetComponentsInChildren<Light>(true))
                {
                    if (PrefabUtility.IsPartOfPrefabInstance(l.gameObject)) continue;
                    if (!x.lightsByName.TryGetValue(l.name, out var list)) x.lightsByName[l.name] = list = new List<Light>();
                    list.Add(l);
                }

                // 0. prefabs dropped at the TOP of the Hierarchy (outside the farm) but standing inside the house,
                //    hangar or lab: move them under that building so they get recorded like everything else
                AdoptStrays(x);

                // 1. deletions (only what this tool recorded)
                Deletions(x);

                // 2. record new + sync moved
                Walk(x.farm, "", 0, false, x);

                // 3. write back if anything changed
                if (x.added + x.synced + x.removed > 0)
                {
                    L.items = x.items.ToArray();
                    L.lights = x.lights.ToArray();
                    SaveLayout(proj, L);
                    SaveMarker(proj, x.marker);
                }
                bool anything = x.added + x.synced + x.removed + x.renamed + x.heldBack + x.adopted > 0;
                string summary = "[SmileProps] " + mode + ": " + x.added + " recorded, " + x.synced + " synced, " + x.removed + " removed"
                               + (x.renamed > 0 ? ", " + x.renamed + " renamed to stay unique" : "")
                               + (x.heldBack > 0 ? ", " + x.heldBack + " HELD BACK for safety (see list)" : "") + "."
                               + (x.skipped > 0 ? " " + x.skipped + " build-recreated pieces ignored." : "");
                if (anything)
                {
                    x.log.AppendLine(summary);
                    File.AppendAllText(Abs(proj, LogRel), "=== " + DateTime.Now + " ===\n" + x.log + "\n");
                    if (x.heldBack > 0) Debug.LogWarning(summary + "\n" + x.log); else Debug.Log(summary + "\n" + x.log);
                }
                else if (mode == "manual") Debug.Log("[SmileProps] nothing to do - scene and layout.json already agree." + (x.skipped > 0 ? " (" + x.skipped + " build-recreated pieces ignored)" : ""));

                // renamed / adopted objects: the scene must be saved again so the change sticks
                if (x.renamed + x.adopted > 0)
                {
                    EditorSceneManager.MarkSceneDirty(x.scene);
                    if (mode == "auto")
                    {
                        var sc = x.scene;
                        EditorApplication.delayCall += () => { if (sc.IsValid() && sc.isDirty && !EditorApplication.isPlaying) EditorSceneManager.SaveScene(sc); };
                    }
                    else Debug.Log("[SmileProps] some objects were renamed - save the scene to keep the new names.");
                }
            }
            catch (Exception e) { Debug.LogError("[SmileProps] " + e.Message + "\n" + e.StackTrace); }
            finally { busy = false; }
        }

        static void Deletions(Ctx x)
        {
            bool Exists(string n) => x.byName.ContainsKey(n);
            bool PrefabMissing(string n) => x.byName.ContainsKey(n + " (MISSING)");

            // keep the marker honest: forget names the layout no longer has (e.g. removed by menu 10)
            x.marker.props.RemoveAll(n => !x.itemNames.Contains(n));
            x.marker.lights.RemoveAll(n => !x.lightNames.Contains(n));

            var goneProps = x.marker.props.Where(n => !Exists(n)).ToList();
            var goneLights = x.marker.lights.Where(n => !x.lightsByName.ContainsKey(n)).ToList();
            foreach (var n in goneProps.Where(PrefabMissing).ToList())
            {
                goneProps.Remove(n);
                x.log.AppendLine("  ? " + n + ": its prefab is MISSING in this build - kept in layout.json");
            }

            int total = goneProps.Count + goneLights.Count;
            if (total == 0) return;
            int recorded = x.marker.props.Count + x.marker.lights.Count;
            bool mass = total >= 4 && total > recorded / 4;
            if (mass)
            {
                string list = string.Join("\n", goneProps.Concat(goneLights.Select(n => "light: " + n)).Take(25));
                bool ok = x.mode == "manual" && EditorUtility.DisplayDialog("Remove " + total + " hand-placed entries?",
                    total + " recorded props/lights are no longer in the scene:\n\n" + list + (total > 25 ? "\n..." : "") +
                    "\n\nRemove them from layout.json?", "Remove", "Keep");
                if (!ok)
                {
                    x.heldBack = total;
                    x.log.AppendLine("  !! " + total + " recorded entries are missing from the scene at once - NOT removed (safety)." +
                                     (x.mode == "auto" ? " If you really deleted them, run menu 7 to confirm." : ""));
                    foreach (var n in goneProps) x.log.AppendLine("     kept: " + n);
                    foreach (var n in goneLights) x.log.AppendLine("     kept: light " + n);
                    return;
                }
            }
            foreach (var n in goneProps)
            {
                x.items.RemoveAll(i => i != null && i.name == n);
                x.itemNames.Remove(n); x.marker.props.Remove(n); x.removed++;
                x.log.AppendLine("  - " + n + ": deleted by hand -> removed from layout.json");
            }
            foreach (var n in goneLights)
            {
                x.lights.RemoveAll(l => l != null && l.name == n);
                x.lightNames.Remove(n); x.marker.lights.Remove(n); x.removed++;
                x.log.AppendLine("  - light " + n + ": deleted by hand -> removed from layout.json");
            }
        }

        // ---------------------------------------------------------------- strays at scene root
        // Building anchor -> which of its children outline the building (the lab first: it sits under the hangar).
        static readonly (string anchor, string[] parts)[] Buildings =
        {
            ("LabRoot", new[] { CyberfarmLabLevels.ShellName }),
            ("HangarRoot", new[] { "HangarPart", "FloorTile" }),
            ("MadScientistHouse", null),   // null = the whole object
        };

        /// A prefab placed at the top level of the scene is invisible to Walk (it only looks inside the farm).
        /// If it stands inside one of the buildings, re-parent it there (world position kept, Undo-able).
        static void AdoptStrays(Ctx x)
        {
            var boxes = new List<(Transform anchor, Bounds box)>();
            foreach (var (anchor, parts) in Buildings)
            {
                var a = x.farm.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == anchor);
                if (!a) continue;
                bool has = false; var b = new Bounds();
                foreach (var r in a.GetComponentsInChildren<Renderer>(true))
                {
                    if (parts != null)
                    {
                        var top = r.transform; while (top.parent && top.parent != a) top = top.parent;
                        if (top.parent != a || !parts.Any(p => top.name.StartsWith(p))) continue;
                    }
                    if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
                }
                if (!has) continue;
                b.Expand(new Vector3(1f, 0.6f, 1f));   // 0.5 m slack sideways, 0.3 m up/down
                boxes.Add((a, b));
            }
            if (boxes.Count == 0) return;

            foreach (var go in x.scene.GetRootGameObjects())
            {
                if (go.transform == x.farm || !PrefabUtility.IsOutermostPrefabInstanceRoot(go)) continue;
                if (go.CompareTag("Player") || Ignore(go.name)) continue;
                Vector3 p = go.transform.position;
                foreach (var (anchor, box) in boxes)
                {
                    if (!box.Contains(p)) continue;
                    Undo.SetTransformParent(go.transform, anchor, "Smile: adopt hand-placed prop");
                    x.adopted++;
                    x.log.AppendLine("  > " + go.name + ": was at the top of the Hierarchy, inside " + anchor.name + " -> moved under it");
                    // the name tables were built before the move: register it so Walk can find it
                    if (!x.byName.TryGetValue(go.name, out var list)) x.byName[go.name] = list = new List<Transform>();
                    list.Add(go.transform);
                    break;
                }
            }
        }

        // ---------------------------------------------------------------- walking
        static void Walk(Transform node, string group, int depth, bool inLevel, Ctx x)
        {
            foreach (Transform c in node)
            {
                if (c == null || c.name.Length == 0) continue;
                if (depth == 0 && ExcludedGroups.Contains(c.name)) continue;
                if (Ignore(c.name)) continue;
                if (c.name == CyberfarmLabElevator.RootName) continue;   // the elevator (platform, ATM, beacon light) is 100% build-made
                string g = string.IsNullOrEmpty(group) ? c.name : group;
                bool level = inLevel || GeneratedRoots.Contains(c.name);
                var go = c.gameObject;

                if (PrefabUtility.IsOutermostPrefabInstanceRoot(go))
                {
                    string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
                    if (!string.IsNullOrEmpty(path))
                    {
                        ProcessPrefab(c, path, g, level, x);
                        // things you added inside the prefab instance, at any depth (lamp on a shelf in the cabin)
                        foreach (var added in PrefabUtility.GetAddedGameObjects(go))
                            if (added.instanceGameObject) ProcessAdded(added.instanceGameObject.transform, g, level, x);
                        continue;   // never descend into prefab contents
                    }
                }

                if (TryLight(c, g, x)) continue;
                SyncAnchorIfOurs(c, x);
                if (depth < 14) Walk(c, g, depth + 1, level, x);
            }
        }

        static void ProcessAdded(Transform a, string g, bool level, Ctx x)
        {
            if (a == null || Ignore(a.name)) return;
            var go = a.gameObject;
            if (PrefabUtility.IsAnyPrefabInstanceRoot(go))
            {
                string path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
                if (!string.IsNullOrEmpty(path)) { ProcessPrefab(a, path, g, level, x); return; }
            }
            if (TryLight(a, g, x)) return;
            SyncAnchorIfOurs(a, x);
            foreach (Transform ch in a) ProcessAdded(ch, g, level, x);
        }

        static bool TryLight(Transform c, string g, Ctx x)
        {
            var l = c.GetComponent<Light>();
            if (l == null || PrefabUtility.IsPartOfPrefabInstance(c.gameObject)) return false;
            if (l.type != LightType.Point && l.type != LightType.Spot) return false;
            ProcessLight(c, l, g, x);
            return true;
        }

        // empty containers recorded by older versions of this tool: keep them in sync too
        static void SyncAnchorIfOurs(Transform c, Ctx x)
        {
            if (!x.marker.props.Contains(c.name) || x.claimed.Contains(c)) return;
            var it = x.items.FirstOrDefault(i => i != null && i.name == c.name);
            if (it != null && string.IsNullOrEmpty(it.prefab) && Unique(c.name, x) == c) SyncItem(c, it, x);
        }

        // ---------------------------------------------------------------- props
        static void ProcessPrefab(Transform c, string path, string g, bool level, Ctx x)
        {
            if (BlockedNames.Contains(c.name) || (level && CyberfarmLabLevels.IsBuiltPrefab(path)))
            { x.skipped++; return; }

            var it = x.items.FirstOrDefault(i => i != null && i.name == c.name);
            if (it != null && (it.prefab == path || (string.IsNullOrEmpty(it.prefab) && string.IsNullOrEmpty(it.primitive))))
            {
                // same name used more than once: the copy closest to the recorded spot owns the entry
                var owner = OwnerOf(it, c.name, x);
                if (owner == c) { x.claimed.Add(c); if (!string.IsNullOrEmpty(it.prefab)) SyncItem(c, it, x); return; }
                AddProp(c, path, g, x, "copy of " + it.name);
                return;
            }
            if (it != null)
            {
                AddProp(c, path, g, x, "name already used by another layout entry");
                return;
            }
            AddProp(c, path, g, x, null);
        }

        static void AddProp(Transform c, string path, string g, Ctx x, string whyRename)
        {
            string name = EnsureUniqueName(c, x, whyRename);
            var it = new FItem { name = name, prefab = path, group = string.IsNullOrEmpty(g) ? "Props" : g, isStatic = true };
            var parent = LayoutParentOf(c, x);
            if (parent)
            {
                it.parent = parent.name;
                it.ground = "local";
                it.pos = parent.InverseTransformPoint(c.position);
                SetRot(it, Quaternion.Inverse(parent.rotation) * c.rotation);
                it.scale3 = RelScale(c, parent);
                it.scale = 1f;
            }
            else
            {
                it.parent = "";
                it.pos = c.position;
                SetRot(it, c.rotation);
                Vector3 rs = RootScale(path);
                it.scale3 = (c.localScale - rs).sqrMagnitude > 1e-6f ? c.localScale : Vector3.zero;
                it.scale = 1f;
                // resting on the terrain? then let the build glue it to the terrain height
                it.ground = Mathf.Abs(c.position.y - CyberfarmScan.GroundY(c.position.x, c.position.z)) < 0.2f ? "snap" : "abs";
            }
            x.items.Add(it);
            x.itemNames.Add(name);
            x.marker.props.Add(name);
            x.recordedNow.Add(name);
            x.claimed.Add(c);
            x.added++;
            x.log.AppendLine("  + " + name + "  " + path + (parent ? "  (relative to " + parent.name + ")" : ""));
        }

        static void SyncItem(Transform c, FItem it, Ctx x)
        {
            if (!string.IsNullOrEmpty(it.primitive)) return;                                         // build primitives: not ours
            if (string.IsNullOrEmpty(it.prefab) && !x.marker.props.Contains(it.name)) return;         // build anchors (LabRoot...)
            x.claimed.Add(c);
            if (x.recordedNow.Contains(it.name)) return;

            Transform parent = null;
            if (!string.IsNullOrEmpty(it.parent))
            {
                parent = Unique(it.parent, x);
                if (!parent) { x.log.AppendLine("  ! " + it.name + ": parent '" + it.parent + "' not found (or not unique) - sync skipped"); return; }
            }
            string ground = string.IsNullOrEmpty(it.ground) ? "snap" : it.ground;
            var e = Expect(parent, it.pos, it.rot != Vector3.zero ? Quaternion.Euler(it.rot) : Quaternion.Euler(0f, it.rotY, 0f), ground, it.yOff);

            if (FarFromParent(c, parent, it.name, x)) return;
            bool posMoved = Diff(c.position, e.pos, e.ignoreY);
            bool rotMoved = !e.ignoreRot && Quaternion.Angle(c.rotation, e.rot) > 0.5f;
            Vector3 curScale = parent ? RelScale(c, parent) : c.localScale;
            Vector3 expScale = it.scale3 != Vector3.zero ? it.scale3
                             : (string.IsNullOrEmpty(it.prefab) ? Vector3.one : RootScale(it.prefab)) * (it.scale > 0f ? it.scale : 1f);
            bool scaleMoved = (curScale - expScale).sqrMagnitude > 1e-6f;
            if (!posMoved && !rotMoved && !scaleMoved) return;

            float dist = e.ignoreY ? Vector2.Distance(new Vector2(c.position.x, c.position.z), new Vector2(e.pos.x, e.pos.z)) : Vector3.Distance(c.position, e.pos);
            if (posMoved)
            {
                Vector3 w = c.position; w.y -= e.addY;
                Vector3 np = parent ? parent.InverseTransformPoint(w) : w;
                if (e.ignoreY && !parent) np.y = it.pos.y;   // the build recomputes y from the terrain anyway
                if (e.snapY) { np.y = it.pos.y; it.yOff = c.position.y - CyberfarmScan.GroundY(c.position.x, c.position.z); }
                it.pos = np;
            }
            if (rotMoved) SetRot(it, parent ? Quaternion.Inverse(parent.rotation) * c.rotation : c.rotation);
            if (scaleMoved) { it.scale3 = curScale; it.scale = 1f; }
            x.synced++;
            x.log.AppendLine("  ~ " + it.name + ": " + What(posMoved, rotMoved, scaleMoved, dist) + " -> layout.json updated");
        }

        // ---------------------------------------------------------------- lights
        static void ProcessLight(Transform c, Light l, string g, Ctx x)
        {
            if (BlockedNames.Contains(c.name)) { x.skipped++; return; }
            var fl = x.lights.FirstOrDefault(i => i != null && i.name == c.name);
            if (fl != null)
            {
                var owner = LightOwnerOf(fl, c.name, x);
                if (owner == c) { x.claimed.Add(c); SyncLight(c, l, fl, x); return; }
                AddLight(c, l, g, x, "copy of " + fl.name);
                return;
            }
            AddLight(c, l, g, x, null);
        }

        static void AddLight(Transform c, Light l, string g, Ctx x, string whyRename)
        {
            string name = EnsureUniqueName(c, x, whyRename);
            var parent = LayoutParentOf(c, x);
            var fl = new FLight
            {
                name = name,
                type = l.type == LightType.Spot ? "spot" : "point",
                group = string.IsNullOrEmpty(g) ? "Lights" : g,
                color = l.color, intensity = l.intensity, range = l.range, angle = l.spotAngle,
                shadows = l.shadows != LightShadows.None,
                yOff = 0f,
            };
            if (parent)
            {
                fl.parent = parent.name; fl.ground = "local";
                fl.pos = parent.InverseTransformPoint(c.position);
                fl.rot = (Quaternion.Inverse(parent.rotation) * c.rotation).eulerAngles;
            }
            else { fl.parent = ""; fl.ground = "abs"; fl.pos = c.position; fl.rot = c.rotation.eulerAngles; }
            x.lights.Add(fl);
            x.lightNames.Add(name);
            x.marker.lights.Add(name);
            x.claimed.Add(c);
            x.added++;
            x.log.AppendLine("  + light " + name + " (" + fl.type + ")" + (parent ? "  (relative to " + parent.name + ")" : ""));
        }

        static void SyncLight(Transform c, Light l, FLight fl, Ctx x)
        {
            Transform parent = null;
            if (!string.IsNullOrEmpty(fl.parent))
            {
                parent = Unique(fl.parent, x);
                if (!parent) { x.log.AppendLine("  ! light " + fl.name + ": parent '" + fl.parent + "' not found (or not unique) - sync skipped"); return; }
            }
            // MakeLight turns a parented "abs" light into "local"
            string ground = parent && (fl.ground == "abs" || string.IsNullOrEmpty(fl.ground)) ? "local" : (string.IsNullOrEmpty(fl.ground) ? "snap" : fl.ground);
            var e = Expect(parent, fl.pos, Quaternion.Euler(fl.rot), ground, fl.yOff);
            if (FarFromParent(c, parent, "light " + fl.name, x)) return;

            bool posMoved = Diff(c.position, e.pos, e.ignoreY);
            bool rotMoved = !e.ignoreRot && Quaternion.Angle(c.rotation, e.rot) > 0.5f;
            bool lookChanged = ColorDiff(l.color, fl.color) || Mathf.Abs(l.intensity - fl.intensity) > 0.01f
                               || Mathf.Abs(l.range - fl.range) > 0.01f || (l.type == LightType.Spot && Mathf.Abs(l.spotAngle - fl.angle) > 0.5f)
                               || (l.shadows != LightShadows.None) != fl.shadows;
            if (!posMoved && !rotMoved && !lookChanged) return;

            float dist = Vector3.Distance(c.position, e.pos);
            if (posMoved)
            {
                Vector3 w = c.position; w.y -= e.addY;
                Vector3 np = parent ? parent.InverseTransformPoint(w) : w;
                if (e.ignoreY && !parent) np.y = fl.pos.y;
                if (e.snapY) { np.y = fl.pos.y; fl.yOff = c.position.y - CyberfarmScan.GroundY(c.position.x, c.position.z); }
                fl.pos = np;
            }
            if (rotMoved) fl.rot = (parent ? Quaternion.Inverse(parent.rotation) * c.rotation : c.rotation).eulerAngles;
            if (lookChanged)
            {
                fl.color = l.color; fl.intensity = l.intensity; fl.range = l.range; fl.angle = l.spotAngle;
                fl.shadows = l.shadows != LightShadows.None;
            }
            x.synced++;
            x.log.AppendLine("  ~ light " + fl.name + ": " + What(posMoved, rotMoved, false, dist) + (lookChanged ? (posMoved || rotMoved ? " + " : "") + "colour/intensity/range changed" : "") + " -> layout.json updated");
        }

        // ---------------------------------------------------------------- transform maths
        struct Expected { public Vector3 pos; public Quaternion rot; public bool ignoreY, ignoreRot, snapY; public float addY; }

        /// Where the build puts this entry (mirrors CyberfarmBuild.Position).
        static Expected Expect(Transform parent, Vector3 pos, Quaternion rot, string ground, float yOff)
        {
            var e = new Expected
            {
                ignoreY = (ground == "snap" && parent) || ground == "align" || ground == "bottom" || ground.StartsWith("on:"),
                snapY = ground == "snap" && !parent,
                ignoreRot = ground == "align",   // the build tilts these to the slope
                addY = ground == "local" || (ground == "abs" && !parent) ? yOff : 0f,
            };
            e.pos = (parent ? parent.TransformPoint(pos) : pos) + Vector3.up * e.addY;
            if (e.snapY) e.pos.y = CyberfarmScan.GroundY(pos.x, pos.z) + yOff;
            e.rot = parent ? parent.rotation * rot : rot;
            return e;
        }

        /// A parented entry hundreds of metres from its parent is a broken placement (e.g. a world position stored as
        /// local by an old bug, then rebuilt). Writing it back would make it permanent - refuse and say so.
        const float MaxFromParent = 300f;
        static bool FarFromParent(Transform c, Transform parent, string what, Ctx x)
        {
            if (!parent) return false;
            float d = Vector3.Distance(c.position, parent.position);
            if (d <= MaxFromParent) return false;
            x.log.AppendLine("  !! " + what + " is " + d.ToString("0") + " m from its parent " + parent.name + " - looks misplaced, NOT synced (fix it by hand or rebuild)");
            x.heldBack++;
            return true;
        }

        static Vector3 RelScale(Transform c, Transform parent)
        {
            if (c.parent == parent) return c.localScale;
            Vector3 a = c.lossyScale, b = parent.lossyScale;
            return new Vector3(b.x != 0f ? a.x / b.x : a.x, b.y != 0f ? a.y / b.y : a.y, b.z != 0f ? a.z / b.z : a.z);
        }

        static void SetRot(FItem it, Quaternion q)
        {
            var e = q.eulerAngles;
            bool tilted = Mathf.Abs(Mathf.DeltaAngle(0f, e.x)) > 0.5f || Mathf.Abs(Mathf.DeltaAngle(0f, e.z)) > 0.5f;
            it.rotY = e.y;
            it.rot = tilted ? e : Vector3.zero;
        }

        // ---------------------------------------------------------------- names & ownership
        /// Nearest ancestor the layout knows by a unique name - the entry is stored relative to it.
        static Transform LayoutParentOf(Transform c, Ctx x)
        {
            for (var p = c.parent; p != null && p != x.farm; p = p.parent)
                if (x.itemNames.Contains(p.name) && Unique(p.name, x) == p) return p;
            return null;
        }

        static Transform Unique(string name, Ctx x) =>
            x.byName.TryGetValue(name, out var list) && list.Count == 1 ? list[0] : null;

        static bool Trackable(GameObject go) =>
            !PrefabUtility.IsPartOfPrefabInstance(go) || PrefabUtility.IsOutermostPrefabInstanceRoot(go)
            || (PrefabUtility.IsAnyPrefabInstanceRoot(go) && PrefabUtility.IsAddedGameObjectOverride(go));

        static Transform OwnerOf(FItem it, string name, Ctx x)
        {
            var list = x.byName.TryGetValue(name, out var l) ? l : new List<Transform>();
            if (list.Count <= 1) return list.FirstOrDefault();
            var claimed = list.FirstOrDefault(x.claimed.Contains);
            if (claimed) return claimed;
            Transform parent = string.IsNullOrEmpty(it.parent) ? null : Unique(it.parent, x);
            var e = Expect(parent, it.pos, Quaternion.identity, string.IsNullOrEmpty(it.ground) ? "snap" : it.ground, it.yOff);
            return list.OrderBy(t => Flat(t.position - e.pos, e.ignoreY)).First();
        }

        static Transform LightOwnerOf(FLight fl, string name, Ctx x)
        {
            var list = x.lightsByName.TryGetValue(name, out var l) ? l.Select(i => i.transform).ToList() : new List<Transform>();
            if (list.Count <= 1) return list.FirstOrDefault();
            var claimed = list.FirstOrDefault(x.claimed.Contains);
            if (claimed) return claimed;
            Transform parent = string.IsNullOrEmpty(fl.parent) ? null : Unique(fl.parent, x);
            var e = Expect(parent, fl.pos, Quaternion.identity, parent ? "local" : (string.IsNullOrEmpty(fl.ground) ? "snap" : fl.ground), fl.yOff);
            return list.OrderBy(t => Flat(t.position - e.pos, e.ignoreY)).First();
        }

        static float Flat(Vector3 d, bool ignoreY) { if (ignoreY) d.y = 0f; return d.sqrMagnitude; }

        /// Gives the scene object a name nobody else uses (layout or scene), so it can be tracked by name.
        static string EnsureUniqueName(Transform c, Ctx x, string whyRename)
        {
            string n = c.name;
            bool clash = whyRename != null || x.itemNames.Contains(n) || x.lightNames.Contains(n)
                         || (x.byName.TryGetValue(n, out var same) && same.Count > 1);
            if (!clash) return n;
            string baseName = System.Text.RegularExpressions.Regex.Replace(n, @"( \(\d+\)|_\d+)$", "");
            string nn = baseName;
            for (int k = 2; x.itemNames.Contains(nn) || x.lightNames.Contains(nn) || x.byName.ContainsKey(nn); k++) nn = baseName + "_" + k;

            Undo.RecordObject(c.gameObject, "Smile: unique prop name");
            if (x.byName.TryGetValue(n, out var old)) old.Remove(c);
            c.name = nn;
            x.byName[nn] = new List<Transform> { c };
            x.renamed++;
            x.log.AppendLine("  * renamed '" + n + "' -> '" + nn + "'" + (whyRename != null ? " (" + whyRename + ")" : " (name was not unique)"));
            return nn;
        }

        // ---------------------------------------------------------------- helpers
        static string What(bool pos, bool rot, bool scale, float dist)
        {
            var parts = new List<string>();
            if (pos) parts.Add("moved " + dist.ToString("0.00") + " m");
            if (rot) parts.Add("rotated");
            if (scale) parts.Add("rescaled");
            return string.Join(", ", parts);
        }

        static bool ColorDiff(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) > 0.005f;

        static bool Diff(Vector3 a, Vector3 b, bool ignoreY)
        {
            if (ignoreY) a.y = b.y = 0f;
            return (a - b).sqrMagnitude > 2.5e-5f;   // ~5 mm
        }

        static bool Ignore(string n)
        {
            foreach (var p in IgnorePrefixes) if (n.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static Vector3 RootScale(string path)
        {
            if (rootScaleCache.TryGetValue(path, out var v)) return v;
            var a = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            v = a ? a.transform.localScale : Vector3.one;
            rootScaleCache[path] = v;
            return v;
        }

        static Transform FindFarm()
        {
            // GameObject.Find skips inactive roots - look through the loaded scenes instead
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (!s.isLoaded) continue;
                foreach (var r in s.GetRootGameObjects()) if (r.name == FarmName) return r.transform;
            }
            return null;
        }

        // ---------------------------------------------------------------- files
        static string ProjectDir() => Directory.GetParent(Application.dataPath).FullName;
        static string Abs(string proj, string rel) => Path.Combine(proj, rel.Replace('/', Path.DirectorySeparatorChar));

        static FLayout LoadLayout(string proj, out string error)
        {
            error = null;
            string p = Abs(proj, LayoutRel);
            if (!File.Exists(p)) { error = "layout.json not found"; return null; }
            try
            {
                string txt = File.ReadAllText(p);
                var L = JsonUtility.FromJson<FLayout>(txt);
                if (L == null || (L.items == null && txt.Length > 200)) { error = "layout.json could not be read (broken JSON?)"; return null; }
                return L;
            }
            catch (Exception e) { error = "layout.json could not be read: " + e.Message; return null; }
        }

        static void SaveLayout(string proj, FLayout L)
        {
            string p = Abs(proj, LayoutRel);
            Backup(proj, p);
            AtomicWrite(p, JsonUtility.ToJson(L, true));
        }

        static Marker LoadMarker(string proj)
        {
            var p = Abs(proj, MarkerRel);
            if (!File.Exists(p)) return new Marker();
            try
            {
                var m = JsonUtility.FromJson<Marker>(File.ReadAllText(p)) ?? new Marker();
                m.props = m.props ?? new List<string>(); m.lights = m.lights ?? new List<string>();
                return m;
            }
            catch { return new Marker(); }
        }

        static void SaveMarker(string proj, Marker m) => AtomicWrite(Abs(proj, MarkerRel), JsonUtility.ToJson(m, true));

        static void AtomicWrite(string path, string text)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text);
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }

        /// Keeps the last KeepBackups versions of layout.json in layout_backups/.
        static void Backup(string proj, string layoutAbs)
        {
            if (!File.Exists(layoutAbs)) return;
            string dir = Abs(proj, BackupRel);
            Directory.CreateDirectory(dir);
            File.Copy(layoutAbs, Path.Combine(dir, "layout_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".json"), true);
            foreach (var old in new DirectoryInfo(dir).GetFiles("layout_*.json").OrderByDescending(f => f.Name).Skip(KeepBackups))
                try { old.Delete(); } catch { }
        }
    }
}
