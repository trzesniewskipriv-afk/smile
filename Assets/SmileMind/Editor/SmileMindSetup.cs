// Tools > Smile Mind > 1. Give minds to all robots
// Adds a MindRobot (needs + utility AI) to every SFLostRobot in the open scene, through Unity's own APIs (Undo.AddComponent),
// never by editing the scene file. Each robot gets a unit number (LostRobot_07 -> Unit 8), a seeded personality
// (Nervous / Chatty / Explorer / Loyal / Grumpy / Dreamer) and starting needs. Robots that already have a mind keep it.
// Also creates the tuning asset Assets/SmileMind/Resources/SmileMindSettings.asset and, if the cyberfarm is in the scene,
// three spots next to the cabin and the hangar (two shelters and a charger). Saves the scene. Undo with Ctrl+Z.
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using SmileFarm;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileMind.EditorTools
{
    public static class SmileMindSetup
    {
        const string ResourcesDir = "Assets/SmileMind/Resources";
        const string SettingsPath = ResourcesDir + "/" + MindSettings.ResourcePath + ".asset";
        const string FarmRoot = "MadScientistCyberfarm";
        const string SpotsGroup = "SmileMind Spots";

        [MenuItem("Tools/Smile Mind/1. Give minds to all robots", priority = 1)]
        public static void GiveMinds()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[SmileMind] Leave Play mode first: minds are installed into the scene."); return; }
            var log = new StringBuilder("[SmileMind] Give minds to all robots\n");
            EnsureSettings(log);

            SFLostRobot[] bodies = Object.FindObjectsByType<SFLostRobot>(FindObjectsInactive.Include);
            System.Array.Sort(bodies, (a, b) => string.CompareOrdinal(a.name, b.name));
            var used = new HashSet<int>();
            var scenes = new HashSet<Scene>();
            int kept = 0, added = 0, nextFree = 1;
            var types = new int[System.Enum.GetValues(typeof(MindArchetype)).Length];
            foreach (SFLostRobot body in bodies)
            {
                var mind = body.GetComponent<MindRobot>();
                if (mind) { kept++; used.Add(mind.Unit); }
            }
            foreach (SFLostRobot body in bodies)
            {
                if (body.GetComponent<MindRobot>()) continue;
                int unit = ParseUnit(body.name);
                if (unit <= 0 || used.Contains(unit)) { while (used.Contains(nextFree)) nextFree++; unit = nextFree; }
                used.Add(unit);

                var rng = new System.Random(unit * 7919 + 17);
                MindPersonality p = MakePersonality(rng, body.curiosity);
                var mind = Undo.AddComponent<MindRobot>(body.gameObject);
                mind.EditorSetup(unit, p, StartNeeds(rng, p));
                EditorUtility.SetDirty(mind);
                scenes.Add(body.gameObject.scene);
                types[(int)p.archetype]++;
                added++;
            }
            log.AppendLine($"  {added} robot(s) got a mind, {kept} already had one");
            if (added > 0)
            {
                var names = System.Enum.GetNames(typeof(MindArchetype));
                var mix = new StringBuilder("  personalities:");
                for (int i = 0; i < types.Length; i++) if (types[i] > 0) mix.Append($" {names[i]} x{types[i]}");
                log.AppendLine(mix.ToString());
            }
            if (bodies.Length == 0) log.AppendLine("  ?? no SFLostRobot in the open scene (build the farm first: Tools > Smile Cyberfarm)");

            Scene spotScene = EnsureSpots(log);
            if (spotScene.IsValid()) scenes.Add(spotScene);

            foreach (Scene sc in scenes)
            {
                EditorSceneManager.MarkSceneDirty(sc);
                EditorSceneManager.SaveScene(sc);
            }
            if (scenes.Count > 0) log.AppendLine("  scene saved");
            log.AppendLine("  Next: Tools > Smile Mind > 3. Build the social world (meeting fires, landmarks, placeholder humans).");
            log.AppendLine("  Then press Play and open Tools > Smile Mind > Monitor to read their minds. (They don't mind.)");
            Debug.Log(log.ToString());
        }

        [MenuItem("Tools/Smile Mind/2. Remove all minds", priority = 2)]
        public static void RemoveMinds()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("[SmileMind] Leave Play mode first."); return; }
            MindRobot[] minds = Object.FindObjectsByType<MindRobot>(FindObjectsInactive.Include);
            if (!EditorUtility.DisplayDialog("SmileMind", $"Remove {minds.Length} robot mind(s) (personalities and needs) and the SmileMind spots?\nCtrl+Z brings them back.", "Remove", "Cancel")) return;
            var scenes = new HashSet<Scene>();
            foreach (MindRobot m in minds) { scenes.Add(m.gameObject.scene); Undo.DestroyObjectImmediate(m); }
            GameObject root = GameObject.Find(FarmRoot);
            Transform group = root ? root.transform.Find(SpotsGroup) : null;
            if (group) { scenes.Add(group.gameObject.scene); Undo.DestroyObjectImmediate(group.gameObject); }
            foreach (Scene sc in scenes) EditorSceneManager.MarkSceneDirty(sc);
            Debug.Log($"[SmileMind] removed {minds.Length} mind(s). The robots are blissfully thoughtless again. Save the scene to keep it that way.");
        }

        static void EnsureSettings(StringBuilder log)
        {
            if (AssetDatabase.LoadAssetAtPath<MindSettings>(SettingsPath)) return;
            if (!AssetDatabase.IsValidFolder("Assets/SmileMind")) AssetDatabase.CreateFolder("Assets", "SmileMind");
            if (!AssetDatabase.IsValidFolder(ResourcesDir)) AssetDatabase.CreateFolder("Assets/SmileMind", "Resources");
            AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<MindSettings>(), SettingsPath);
            AssetDatabase.SaveAssets();
            log.AppendLine("  created " + SettingsPath + " (all the tuning numbers)");
        }

        /// <summary>LostRobot_07_Whatever -> 8 (units count from 1); -1 if the name doesn't fit.</summary>
        static int ParseUnit(string name)
        {
            Match m = Regex.Match(name, @"^LostRobot_(\d+)");
            return m.Success && int.TryParse(m.Groups[1].Value, out int i) ? i + 1 : -1;
        }

        static MindPersonality MakePersonality(System.Random rng, float bodyCuriosity)
        {
            float R(float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);
            var a = (MindArchetype)rng.Next(System.Enum.GetValues(typeof(MindArchetype)).Length);
            var p = new MindPersonality
            {
                archetype = a,
                bravery = R(0.3f, 0.7f),
                sociability = R(0.3f, 0.7f),
                curiosity = Mathf.Clamp01(bodyCuriosity + R(-0.15f, 0.15f)),
                loyalty = R(0.3f, 0.7f)
            };
            switch (a)
            {
                case MindArchetype.Nervous: p.bravery = R(0.05f, 0.25f); p.sociability = R(0.5f, 0.85f); break;
                case MindArchetype.Chatty: p.sociability = R(0.8f, 1f); break;
                case MindArchetype.Explorer: p.curiosity = R(0.8f, 1f); p.bravery = R(0.55f, 0.9f); break;
                case MindArchetype.Loyal: p.loyalty = R(0.8f, 1f); break;
                case MindArchetype.Grumpy: p.sociability = R(0.05f, 0.3f); p.loyalty = R(0.05f, 0.3f); break;
                case MindArchetype.Dreamer: p.curiosity = R(0.65f, 0.95f); p.bravery = R(0.2f, 0.45f); break;
            }
            return p;
        }

        static MindNeeds StartNeeds(System.Random rng, MindPersonality p)
        {
            float R(float lo, float hi) => lo + (float)rng.NextDouble() * (hi - lo);
            return new MindNeeds
            {
                battery = R(0.45f, 1f),
                rust = R(0.1f, 0.45f),     // they've been out in the woods a while
                fear = 0f,
                curiosity = R(0.35f, 0.7f),
                loneliness = R(0.3f, 0.7f),
                trust = Mathf.Clamp01(0.15f + 0.35f * p.loyalty + R(-0.05f, 0.1f))
            };
        }

        /// <summary>Two shelters (cabin, hangar) and a charger (hangar) on the yard side of each building.</summary>
        static Scene EnsureSpots(StringBuilder log)
        {
            GameObject root = GameObject.Find(FarmRoot);
            if (!root) { log.AppendLine($"  no '{FarmRoot}' in the scene: no spots (robots will shelter at home)"); return default; }
            if (root.transform.Find(SpotsGroup)) { log.AppendLine("  spots already there"); return default; }
            Transform house = FindDeep(root.transform, "MadScientistHouse");
            Transform hangar = FindDeep(root.transform, "HangarRoot");
            if (!house && !hangar) { log.AppendLine("  ?? cabin and hangar not found: no spots"); return default; }

            var group = new GameObject(SpotsGroup);
            Undo.RegisterCreatedObjectUndo(group, "SmileMind spots");
            group.transform.SetParent(root.transform, false);

            Bounds hb = house ? WorldBounds(house) : default, gb = hangar ? WorldBounds(hangar) : default;
            if (house)
            {
                Vector3 toward = hangar ? gb.center : hb.center + Vector3.forward;
                Spot(group.transform, "Shelter_Cabin", Beside(hb, toward, 2.5f, 0f), MindSpotKind.Shelter, 3.5f);
            }
            if (hangar)
            {
                Vector3 toward = house ? hb.center : gb.center + Vector3.forward;
                Spot(group.transform, "Shelter_Hangar", Beside(gb, toward, 3f, 0f), MindSpotKind.Shelter, 4.5f);
                Spot(group.transform, "Charger_Hangar", Beside(gb, toward, 3f, 9f), MindSpotKind.Charger, 2.5f);
            }
            log.AppendLine($"  made {group.transform.childCount} spots under {FarmRoot}/{SpotsGroup} (move them freely)");
            return root.scene;
        }

        static void Spot(Transform parent, string name, Vector3 pos, MindSpotKind kind, float radius)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "SmileMind spot");
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.AddComponent<MindSpot>().EditorSetup(kind, radius);
        }

        /// <summary>A point just outside the building's footprint, on the side facing <paramref name="toward"/>, slid sideways.</summary>
        static Vector3 Beside(Bounds b, Vector3 toward, float gap, float sideways)
        {
            Vector3 dir = toward - b.center; dir.y = 0f;
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
            float reach = Mathf.Abs(dir.x) * b.extents.x + Mathf.Abs(dir.z) * b.extents.z;   // box edge in that direction
            Vector3 side = new Vector3(dir.z, 0f, -dir.x);
            Vector3 p = b.center + dir * (reach + gap) + side * sideways;
            p.y = SFTerrain.Height(p.x, p.z, b.min.y);
            return p;
        }

        static Bounds WorldBounds(Transform t)
        {
            Renderer[] rs = t.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(t.position, Vector3.one);
            Bounds b = rs[0].bounds;
            for (int i = 1; i < rs.Length; i++) b.Encapsulate(rs[i].bounds);
            return b;
        }

        static Transform FindDeep(Transform root, string name)
        {
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
            return null;
        }
    }
}
