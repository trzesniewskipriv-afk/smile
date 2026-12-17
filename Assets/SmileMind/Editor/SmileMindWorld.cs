// Tools > Smile Mind > 3. Build the social world (fires, landmarks, helpers)
// Puts everything the robots' social life needs into the open scene, under one object called "SmileMind World":
//   * Meeting fires: a fireplace in each part of the map (3 x 3 over the whole map) where the robots of that area meet
//     every few days in the evening. Each one is a ring of stones and logs that is always there, plus a fire (flames,
//     light, crackle, warmth) that only burns while a meeting is on. The farm's own campfire becomes a meeting fire too.
//   * Landmarks: the farm, diner, gas station, factory, town, trader's camp, lake and cave, so travelling robots have
//     places to go ("I'm off to the diner").
//   * Placeholder humans: five plain capsules (cook, mechanic, foreman, settler, fisher) that helper robots work for.
//     Swap a capsule for a real character later and keep its MindHuman component.
// Also marks the two farm residents (Units 41 and 42) as stay-at-home robots.
// Safe to run again: the old "SmileMind World" is replaced. Nothing else in the scene is touched (no terrain, no
// plants). Everything goes through Unity's own APIs (Undo-able); the scene is saved at the end.
// Tools > Smile Mind > 4. Remove the social world takes it all out again.
using System.Collections.Generic;
using System.Linq;
using System.Text;
using SmileFarm;
using SmileSurvival;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SmileMind.EditorTools
{
    public static class SmileMindWorld
    {
        // ---- tuning ----
        const string RootName = "SmileMind World";
        const int Grid = 3;                    // meeting fires: Grid x Grid over the whole map
        const float SiteSearch = 450f;         // a fire may sit this far from the middle of its part of the map (m)
        const float ClearRadius = 7f;          // no trees, rocks or walls this close to a fire (m)
        const float SeatRadius = 3.6f;         // robots sit in a ring this far from the fire (m)
        const float WaterLevel = 40.4f;        // the robots' wading limit (same as SFLostRobot)
        const float MaxSlope = 30f;

        const string LogFolder = "Assets/AwesomeFreeScans/WoodLogs/Prefabs/HighEndPC";
        const string FlamePrefab = "Assets/Vefects/Free Fire HDRP/Particles/VFX_Fire_01_Big_Smoke.prefab";
        const string LightPrefab = "Assets/Vefects/Free Fire HDRP/Lights/VFX_Point_Light.prefab";
        const string CrackleClip = "Assets/Vefects/Free Fire HDRP/Audio/SFX_FireBig_L.wav";
        const string HumanMaterial = "Assets/SmileMind/Materials/PlaceholderHuman.mat";

        struct Place
        {
            public string name;
            public MindPlace place;
            public float x, z, radius;
        }

        // where the well-known places are on the Smile map (x, z); each is nudged onto the nearest walkable ground
        static readonly Place[] Places =
        {
            new Place { name = "Farm", place = MindPlace.Farm, x = 1726f, z = 1172f, radius = 8f },
            new Place { name = "Diner", place = MindPlace.Diner, x = 3545f, z = 3138f, radius = 8f },
            new Place { name = "Gas Station", place = MindPlace.GasStation, x = 3440f, z = 1150f, radius = 8f },
            new Place { name = "Factory", place = MindPlace.Factory, x = 2810f, z = 1854f, radius = 10f },
            new Place { name = "Town", place = MindPlace.Town, x = 3775f, z = 3020f, radius = 10f },
            new Place { name = "Trader Camp", place = MindPlace.Trader, x = 2124f, z = 1846f, radius = 6f },
            new Place { name = "Cave", place = MindPlace.Cave, x = 300f, z = 120f, radius = 8f }
        };

        struct Person
        {
            public string name, role;
            public MindPlace near;
            public Vector2 offset;
        }

        static readonly Person[] People =
        {
            new Person { name = "Diner Cook", role = "Cook (placeholder)", near = MindPlace.Diner, offset = new Vector2(7f, 5f) },
            new Person { name = "Gas Station Mechanic", role = "Mechanic (placeholder)", near = MindPlace.GasStation, offset = new Vector2(6f, 4f) },
            new Person { name = "Factory Foreman", role = "Foreman (placeholder)", near = MindPlace.Factory, offset = new Vector2(7f, -5f) },
            new Person { name = "Town Settler", role = "Settler (placeholder)", near = MindPlace.Town, offset = new Vector2(6f, 6f) },
            new Person { name = "Lakeside Fisher", role = "Fisher (placeholder)", near = MindPlace.Lake, offset = new Vector2(5f, 5f) }
        };

        static Dictionary<long, List<Vector2>> s_trees;

        [MenuItem("Tools/Smile Mind/3. Build the social world (fires, landmarks, helpers)", priority = 3)]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[SmileMind] Leave Play mode first: this adds objects to the scene."); return; }
            var log = new StringBuilder("[SmileMind] Build the social world\n");
            Terrain[] tiles = Terrain.activeTerrains;
            if (tiles == null || tiles.Length == 0) { Debug.LogError("[SmileMind] No terrain in the open scene - open the SmileMap scene first."); return; }
            if (!MindAtlas.EditorBake(WaterLevel, MaxSlope)) { Debug.LogError("[SmileMind] Could not read the terrain."); return; }
            Physics.SyncTransforms();
            s_trees = null;

            Undo.SetCurrentGroupName("SmileMind social world");
            int group = Undo.GetCurrentGroup();

            GameObject old = GameObject.Find(RootName);
            if (old) Undo.DestroyObjectImmediate(old);
            var root = new GameObject(RootName);
            Undo.RegisterCreatedObjectUndo(root, "SmileMind social world");

            // everything has to be reachable on foot from the farm (that is where the story starts)
            HeatSource farmFire = Object.FindObjectsByType<HeatSource>(FindObjectsInactive.Exclude)
                .Where(h => h.isFire && h.transform.root != root.transform).OrderBy(h => (h.transform.position - new Vector3(1713f, 0f, 1186f)).sqrMagnitude).FirstOrDefault();
            if (farmFire && Flat(farmFire.transform.position, new Vector3(1713f, 0f, 1186f)) > 200f) farmFire = null;   // some other fire, not the farm's
            Vector3 anchor = farmFire ? farmFire.transform.position : new Vector3(1713f, 0f, 1186f);
            if (!Walkable(anchor, anchor) && !FindNear(anchor, anchor, 5f, 80f, false, out anchor))
                log.AppendLine("  ?? the farm is not on walkable ground: reachability is not checked");

            var fires = Group(root.transform, "Meeting Fires");
            var culler = fires.gameObject.AddComponent<SmileMap.LightDistanceCuller>();   // far fires don't light anything
            culler.margin = 40f;
            var landmarks = Group(root.transform, "Landmarks");
            var humans = Group(root.transform, "Humans (placeholders)");

            // ---- meeting fires
            var sites = new List<Vector3>();
            if (farmFire)
            {
                Vector3 p = farmFire.transform.position;
                var go = Child(fires, "Meeting Fire - Farm (uses the farm's campfire)", p);
                go.AddComponent<MindSpot>().EditorSetup(MindSpotKind.Gathering, SeatRadius);
                sites.Add(p);
                log.AppendLine($"  meeting fire at the farm's campfire ({p.x:0}, {p.z:0})");
            }
            Bounds map = MapBounds(tiles);
            var stones = AssetDatabase.FindAssets("Prefab_river_stone_ t:Prefab")
                .Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g))).Where(g => g).ToList();
            var logs = SlimLogs();
            int made = 0;
            for (int gz = 0; gz < Grid; gz++)
            {
                for (int gx = 0; gx < Grid; gx++)
                {
                    var centre = new Vector3(map.min.x + (gx + 0.5f) / Grid * map.size.x, 0f, map.min.z + (gz + 0.5f) / Grid * map.size.z);
                    if (!FindNear(centre, anchor, 25f, SiteSearch, true, out Vector3 p, sites, 220f))
                    {
                        log.AppendLine($"  ?? no flat, open, reachable ground near ({centre.x:0}, {centre.z:0}): no fire in that part of the map");
                        continue;
                    }
                    made++;
                    BuildFire(fires, $"Meeting Fire {made}", p, stones, logs, made);
                    sites.Add(p);
                    log.AppendLine($"  meeting fire {made} at ({p.x:0}, {p.y:0}, {p.z:0})");
                }
            }

            // ---- landmarks
            var placed = new Dictionary<MindPlace, Vector3>();
            foreach (Place pl in Places)
            {
                var want = new Vector3(pl.x, 0f, pl.z);
                if (!FindNear(want, anchor, 4f, 80f, false, out Vector3 p))
                {
                    log.AppendLine($"  ?? {pl.name}: robots can't walk there from the farm - left out");
                    continue;
                }
                Child(landmarks, "Landmark - " + pl.name, p).AddComponent<MindSpot>().EditorSetup(MindSpotKind.Landmark, pl.radius, pl.place);
                placed[pl.place] = p;
                log.AppendLine($"  landmark {pl.name} at ({p.x:0}, {p.z:0})");
            }
            if (LakeShore(anchor, placed, out Vector3 shore))
            {
                Child(landmarks, "Landmark - Lake", shore).AddComponent<MindSpot>().EditorSetup(MindSpotKind.Landmark, 8f, MindPlace.Lake);
                placed[MindPlace.Lake] = shore;
                log.AppendLine($"  landmark Lake at ({shore.x:0}, {shore.z:0})");
            }
            else log.AppendLine("  ?? Lake: no walkable shore found - left out");

            // ---- placeholder humans
            Material skin = HumanSkin();
            int people = 0;
            foreach (Person who in People)
            {
                if (!placed.TryGetValue(who.near, out Vector3 at)) { log.AppendLine($"  ?? {who.name}: no landmark to stand at - left out"); continue; }
                var want = at + new Vector3(who.offset.x, 0f, who.offset.y);
                if (!FindNear(want, anchor, 2f, 30f, false, out Vector3 p, null, 0f, 1.2f)) p = at;
                BuildHuman(humans, who, p, skin);
                people++;
                log.AppendLine($"  human \"{who.name}\" at ({p.x:0}, {p.z:0})");
            }

            // ---- the two who live at the farm stay at the farm
            int stay = 0;
            foreach (MindRobot m in Object.FindObjectsByType<MindRobot>(FindObjectsInactive.Include))
            {
                if (m.Unit != 41 && m.Unit != 42) continue;
                if (m.StaysHome) continue;
                Undo.RecordObject(m, "SmileMind social world");
                m.EditorSetStaysHome(true);
                EditorUtility.SetDirty(m);
                stay++;
            }
            if (stay > 0) log.AppendLine($"  {stay} farm resident(s) marked as stay-at-home");

            s_trees = null;
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(root.scene);
            EditorSceneManager.SaveScene(root.scene);
            log.AppendLine($"  {sites.Count} meeting fires, {placed.Count} landmarks, {people} placeholder humans. Scene saved.");
            log.AppendLine("  Move anything you like: the robots read the positions when the game starts.");
            Debug.Log(log.ToString());
            Selection.activeGameObject = root;
        }

        [MenuItem("Tools/Smile Mind/4. Remove the social world", priority = 4)]
        public static void Remove()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[SmileMind] Leave Play mode first."); return; }
            GameObject root = GameObject.Find(RootName);
            if (!root) { Debug.Log("[SmileMind] There is no \"" + RootName + "\" in the scene."); return; }
            if (!EditorUtility.DisplayDialog("SmileMind", "Remove the meeting fires, landmarks and placeholder humans?\nCtrl+Z brings them back.", "Remove", "Cancel")) return;
            var scene = root.scene;
            Undo.DestroyObjectImmediate(root);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[SmileMind] Social world removed. Save the scene to keep it that way.");
        }

        // ------------------------------------------------------------------ building blocks
        static Transform Group(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        static GameObject Child(Transform parent, string name, Vector3 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            return go;
        }

        /// <summary>A fireplace (always there) and its fire (switched on by MindSpot during a meeting).</summary>
        static void BuildFire(Transform parent, string name, Vector3 c, List<GameObject> stones, List<GameObject> logs, int seed)
        {
            GameObject site = Child(parent, name, c);
            var rnd = new System.Random(1000 + seed * 77);

            // the fireplace: a ring of stones and a teepee of logs
            Transform place = Child(site.transform, "Fireplace", c).transform;
            if (stones.Count > 0)
            {
                const int count = 13;
                for (int i = 0; i < count; i++)
                {
                    float ang = (i + (float)rnd.NextDouble() * 0.25f) / count * Mathf.PI * 2f;
                    Vector3 p = c + new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang)) * (1.35f + ((float)rnd.NextDouble() - 0.5f) * 0.1f);
                    var g = (GameObject)PrefabUtility.InstantiatePrefab(stones[rnd.Next(stones.Count)], place);
                    g.name = $"Stone_{i + 1:00}";
                    g.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, (float)rnd.NextDouble() * 360f, 0f));
                    g.transform.localScale = Vector3.one;
                    float size = 0.7f * (0.7f + (float)rnd.NextDouble() * 0.6f);
                    g.transform.localScale = Vector3.one * (size / Mathf.Max(0.01f, Longest(BoundsOf(g).size)));
                    foreach (Collider col in g.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);   // nothing to trip over
                    Bounds b = BoundsOf(g);
                    float gy = SFTerrain.Height(p.x, p.z, c.y);
                    g.transform.position += new Vector3(p.x - b.center.x, gy - b.min.y - b.size.y * 0.3f, p.z - b.center.z);   // sunk a third into the dirt
                }
            }
            if (logs.Count > 0)
            {
                const int count = 5;
                for (int i = 0; i < count; i++)
                {
                    var g = (GameObject)PrefabUtility.InstantiatePrefab(logs[(i + seed) % logs.Count], place);
                    g.name = $"Log_{i + 1}";
                    g.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    g.transform.localScale = Vector3.one;
                    Bounds b = BoundsOf(g);
                    Vector3 axis = b.size.x >= b.size.y && b.size.x >= b.size.z ? Vector3.right : b.size.y >= b.size.z ? Vector3.up : Vector3.forward;
                    float scale = 1.6f / Mathf.Max(0.01f, Longest(b.size));
                    float yaw = (i * 360f / count + (float)rnd.NextDouble() * 20f) * Mathf.Deg2Rad;
                    var outward = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
                    Vector3 foot = c + outward * 0.8f, tip = c + outward * 0.04f + Vector3.up * 1.05f;
                    g.transform.localScale = Vector3.one * scale;
                    g.transform.rotation = Quaternion.LookRotation((tip - foot).normalized, outward) * Quaternion.FromToRotation(axis, Vector3.forward)
                                           * Quaternion.AngleAxis((float)rnd.NextDouble() * 360f, axis);
                    g.transform.position += (foot + tip) * 0.5f - BoundsOf(g).center;
                    foreach (Collider col in g.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
                }
            }

            // the fire itself: saved switched off, lit by the meeting
            GameObject fire = Child(site.transform, "Fire (lit on meeting nights)", c);
            var flamePf = AssetDatabase.LoadAssetAtPath<GameObject>(FlamePrefab);
            if (flamePf)
            {
                var f = (GameObject)PrefabUtility.InstantiatePrefab(flamePf, fire.transform);
                f.transform.SetPositionAndRotation(c + Vector3.up * 0.1f, Quaternion.identity);
                f.transform.localScale = new Vector3(1.1f, 1.8f, 1.1f);
                foreach (ParticleSystem ps in f.GetComponentsInChildren<ParticleSystem>()) { var m = ps.main; m.scalingMode = ParticleSystemScalingMode.Hierarchy; }
            }
            Light light = null;
            var lightPf = AssetDatabase.LoadAssetAtPath<GameObject>(LightPrefab);
            if (lightPf)
            {
                var l = (GameObject)PrefabUtility.InstantiatePrefab(lightPf, fire.transform);
                l.name = "FireLight";
                l.transform.SetPositionAndRotation(c + Vector3.up * 1.3f, Quaternion.identity);
                light = l.GetComponentInChildren<Light>();
                if (light)
                {
                    light.color = new Color(1f, 0.55f, 0.22f);
                    light.intensity *= 3f;
                    light.range = 18f;
                    light.shadows = LightShadows.None;   // ten fires with shadows would be expensive
                }
            }
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(CrackleClip);
            if (clip)
            {
                var a = fire.AddComponent<AudioSource>();
                a.clip = clip; a.loop = true; a.playOnAwake = true; a.spatialBlend = 1f;
                a.rolloffMode = AudioRolloffMode.Logarithmic; a.minDistance = 2.5f; a.maxDistance = 30f; a.volume = 0.7f;
            }
            var heat = fire.AddComponent<HeatSource>();
            heat.radius = 6f; heat.heat = 18f; heat.isFire = true; heat.burnHours = 0f; heat.flickerLight = light;
            fire.SetActive(false);

            site.AddComponent<MindSpot>().EditorSetup(MindSpotKind.Gathering, SeatRadius, MindPlace.None, fire);
        }

        static void BuildHuman(Transform parent, Person who, Vector3 p, Material skin)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            go.name = "Human (placeholder) - " + who.name;
            go.transform.SetParent(parent, false);
            go.transform.localScale = new Vector3(0.55f, 0.9f, 0.55f);   // 1.8 m tall
            go.transform.position = new Vector3(p.x, SFTerrain.Height(p.x, p.z, p.y) + 0.9f, p.z);
            if (skin) go.GetComponent<Renderer>().sharedMaterial = skin;
            go.AddComponent<MindHuman>().EditorSetup(who.name, who.role, 2, 14f);
        }

        /// <summary>A plain, slightly glowing material so the placeholder humans are easy to spot.</summary>
        static Material HumanSkin()
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(HumanMaterial);
            if (mat) return mat;
            Shader lit = Shader.Find("HDRP/Lit");
            if (!lit) return null;
            if (!AssetDatabase.IsValidFolder("Assets/SmileMind/Materials")) AssetDatabase.CreateFolder("Assets/SmileMind", "Materials");
            mat = new Material(lit);
            mat.SetColor("_BaseColor", new Color(0.1f, 0.75f, 0.85f));
            mat.SetFloat("_Smoothness", 0.3f);
            AssetDatabase.CreateAsset(mat, HumanMaterial);
            AssetDatabase.SaveAssets();
            return mat;
        }

        // ------------------------------------------------------------------ finding good ground
        /// <summary>
        /// The nearest good spot to <paramref name="want"/>: walkable, reachable from <paramref name="anchor"/>, and with
        /// <paramref name="flat"/> also level and free of trees, rocks and walls (a place for a fire).
        /// </summary>
        static bool FindNear(Vector3 want, Vector3 anchor, float step, float maxDist, bool flat, out Vector3 found,
                             List<Vector3> keepAwayFrom = null, float keepAway = 0f, float freeRadius = 0f)
        {
            for (float r = 0f; r <= maxDist; r += step)
            {
                int n = r <= 0f ? 1 : Mathf.Max(8, Mathf.CeilToInt(2f * Mathf.PI * r / step));
                for (int i = 0; i < n; i++)
                {
                    float a = i / (float)n * Mathf.PI * 2f;
                    var p = new Vector3(want.x + Mathf.Sin(a) * r, 0f, want.z + Mathf.Cos(a) * r);
                    if (!Walkable(p, anchor)) continue;
                    if (!SFTerrain.Sample(p.x, p.z, out float y)) continue;
                    p.y = y;
                    if (keepAwayFrom != null && keepAwayFrom.Any(o => Flat(o, p) < keepAway)) continue;
                    if (flat && !GoodForFire(p)) continue;
                    if (freeRadius > 0f && !Free(p, freeRadius)) continue;
                    found = p;
                    return true;
                }
            }
            found = want;
            return false;
        }

        static bool Walkable(Vector3 p, Vector3 anchor) => MindAtlas.EditorOpenAt(p) && MindAtlas.Reachable(anchor, p, false);

        static bool GoodForFire(Vector3 p)
        {
            if (p.y < WaterLevel + 1.5f) return false;
            if (SFTerrain.SlopeDeg(p.x, p.z) > 8f) return false;
            float lo = p.y, hi = p.y;
            for (int i = 0; i < 8; i++)
            {
                float a = i / 8f * Mathf.PI * 2f;
                float x = p.x + Mathf.Sin(a) * 5.5f, z = p.z + Mathf.Cos(a) * 5.5f;
                if (!SFTerrain.Sample(x, z, out float y) || SFTerrain.SlopeDeg(x, z) > 14f) return false;
                lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
            }
            if (hi - lo > 1.2f) return false;
            return Free(p, ClearRadius);
        }

        /// <summary>Nothing but ground within <paramref name="radius"/>: no colliders (houses, rocks, roads) and no terrain trees.</summary>
        static bool Free(Vector3 p, float radius)
        {
            foreach (Collider col in Physics.OverlapSphere(p + Vector3.up * 1.5f, radius, ~0, QueryTriggerInteraction.Ignore))
                if (!(col is TerrainCollider)) return false;
            // a road or a floor is a mesh lying on the terrain: looking straight down has to hit the terrain first
            if (Physics.Raycast(p + Vector3.up * 30f, Vector3.down, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore) && !(hit.collider is TerrainCollider)) return false;
            return !TreeNear(p, radius);
        }

        static bool TreeNear(Vector3 p, float radius)
        {
            if (s_trees == null)
            {
                s_trees = new Dictionary<long, List<Vector2>>();
                foreach (Terrain t in Terrain.activeTerrains)
                {
                    if (!t || !t.terrainData) continue;
                    Vector3 o = t.GetPosition(), size = t.terrainData.size;
                    foreach (TreeInstance ti in t.terrainData.treeInstances)
                    {
                        var w = new Vector2(o.x + ti.position.x * size.x, o.z + ti.position.z * size.z);
                        long key = Key(Mathf.FloorToInt(w.x / 16f), Mathf.FloorToInt(w.y / 16f));
                        if (!s_trees.TryGetValue(key, out List<Vector2> list)) s_trees[key] = list = new List<Vector2>();
                        list.Add(w);
                    }
                }
            }
            int cx = Mathf.FloorToInt(p.x / 16f), cz = Mathf.FloorToInt(p.z / 16f);
            float r2 = radius * radius;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                    if (s_trees.TryGetValue(Key(cx + dx, cz + dz), out List<Vector2> list))
                        foreach (Vector2 w in list)
                            if ((w.x - p.x) * (w.x - p.x) + (w.y - p.z) * (w.y - p.z) < r2) return true;
            return false;
        }

        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;

        /// <summary>A walkable spot on the lake shore, away from the trader's camp.</summary>
        static bool LakeShore(Vector3 anchor, Dictionary<MindPlace, Vector3> placed, out Vector3 shore)
        {
            var lake = new Vector3(2048f, 0f, 2048f);
            bool hasTrader = placed.TryGetValue(MindPlace.Trader, out Vector3 trader);
            float best = -1f;
            shore = lake;
            for (int i = 0; i < 16; i++)
            {
                float a = i / 16f * Mathf.PI * 2f;
                var dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                for (float d = 120f; d <= 520f; d += 8f)
                {
                    Vector3 p = lake + dir * d;
                    if (!Walkable(p, anchor) || !SFTerrain.Sample(p.x, p.z, out float y) || y < WaterLevel + 0.6f) continue;
                    p += dir * 6f;                                    // a few steps back from the water
                    if (!Walkable(p, anchor) || !SFTerrain.Sample(p.x, p.z, out y)) break;
                    p.y = y;
                    float score = (hasTrader ? Flat(p, trader) : 300f) - d * 0.5f;   // far from the trader, close to the water
                    if (Free(p, 3f) && score > best) { best = score; shore = p; }
                    break;
                }
            }
            return best >= 0f;
        }

        static float Flat(Vector3 a, Vector3 b) => Mathf.Sqrt((a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z));

        static Bounds MapBounds(Terrain[] tiles)
        {
            bool any = false;
            var b = new Bounds();
            foreach (Terrain t in tiles)
            {
                if (!t || !t.terrainData) continue;
                var tb = new Bounds(t.GetPosition() + t.terrainData.size * 0.5f, t.terrainData.size);
                if (any) b.Encapsulate(tb); else { b = tb; any = true; }
            }
            return b;
        }

        static List<GameObject> SlimLogs()
        {
            if (!AssetDatabase.IsValidFolder(LogFolder)) return new List<GameObject>();
            return AssetDatabase.FindAssets("t:Prefab", new[] { LogFolder })
                .Select(g => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(g))).Where(g => g)
                .Select(p => (p, s: PrefabSize(p))).Where(x => x.s.sqrMagnitude > 0f)
                .OrderByDescending(x => Longest(x.s) / Mathf.Max(0.01f, Thinnest(x.s))).Take(8).Select(x => x.p).ToList();
        }

        /// <summary>Size of a prefab's biggest mesh (a prefab on disk has no world bounds yet).</summary>
        static Vector3 PrefabSize(GameObject prefab)
        {
            Vector3 best = Vector3.zero;
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh) continue;
                Vector3 size = Vector3.Scale(mf.sharedMesh.bounds.size, mf.transform.lossyScale);
                if (size.sqrMagnitude > best.sqrMagnitude) best = size;
            }
            return best;
        }

        static Bounds BoundsOf(GameObject g)
        {
            Renderer[] rs = g.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(g.transform.position, Vector3.zero);
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }

        static float Longest(Vector3 s) => Mathf.Max(s.x, Mathf.Max(s.y, s.z));
        static float Thinnest(Vector3 s) => Mathf.Min(s.x, Mathf.Min(s.y, s.z));
    }
}
