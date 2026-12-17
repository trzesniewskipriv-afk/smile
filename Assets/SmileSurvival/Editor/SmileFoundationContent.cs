// Tools > Smile Survival > Place foundation demo  - a trader stall, a locked crate with random loot and a workbench next to Alex,
// so every feature carried over from Devion / NorthKit can be tried right away. Also: Tools > Smile Survival > Make selected harvestable.
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SmileSurvival.EditorTools
{
    public static class SmileFoundationContent
    {
        static Material Mat(string name, Color c, Color emission)
        {
            var path = $"Assets/SmileSurvival/Materials/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                if (!AssetDatabase.IsValidFolder("Assets/SmileSurvival/Materials")) AssetDatabase.CreateFolder("Assets/SmileSurvival", "Materials");
                m = new Material(Shader.Find("HDRP/Lit")); AssetDatabase.CreateAsset(m, path);
            }
            m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", 0.35f);
            if (emission != Color.black) { m.EnableKeyword("_EMISSIVE_COLOR_MAP"); m.SetColor("_EmissiveColor", emission * 6f); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive; }
            EditorUtility.SetDirty(m);
            return m;
        }

        static GameObject Box(Transform parent, string n, Vector3 p, Vector3 s, Material m, bool collider = true)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube); g.name = n; g.transform.SetParent(parent, false);
            g.transform.localPosition = p; g.transform.localScale = s; g.GetComponent<Renderer>().sharedMaterial = m;
            if (!collider) Object.DestroyImmediate(g.GetComponent<Collider>());
            return g;
        }

        static Vector3 Ground(Vector3 p) => Physics.Raycast(p + Vector3.up * 20f, Vector3.down, out var h, 60f, ~0, QueryTriggerInteraction.Ignore) ? h.point : p;

        public static void PlaceDemo()
        {
            var pc = Object.FindAnyObjectByType<SmileCharacter.PlayerController>();
            if (pc == null) { EditorUtility.DisplayDialog("Smile", "No player in the open scene.", "OK"); return; }
            var p = pc.transform;
            foreach (var n in new[] { "Scrap Dealer Stall", "Locked Supply Crate", "Workbench" }) { var old = GameObject.Find(n); if (old) Undo.DestroyObjectImmediate(old); }

            var metal = Mat("Foundation_Metal", new Color(0.12f, 0.13f, 0.16f), Color.black);
            var cyan = Mat("Foundation_NeonCyan", new Color(0f, 0.6f, 0.7f), new Color(0f, 0.94f, 1f));
            var pink = Mat("Foundation_NeonPink", new Color(0.6f, 0.05f, 0.3f), new Color(1f, 0.18f, 0.6f));
            var wood = Mat("Foundation_Wood", new Color(0.36f, 0.25f, 0.15f), Color.black);

            // ---- trader stall
            var stall = new GameObject("Scrap Dealer Stall");
            Undo.RegisterCreatedObjectUndo(stall, "demo");
            stall.transform.position = Ground(p.position + p.forward * 6f - p.right * 3f);
            stall.transform.rotation = Quaternion.LookRotation(-(p.forward * 6f - p.right * 3f).normalized, Vector3.up);
            Box(stall.transform, "Counter", new Vector3(0, 0.5f, 0), new Vector3(2.2f, 1f, 0.7f), metal);
            Box(stall.transform, "CounterStrip", new Vector3(0, 1.0f, 0.36f), new Vector3(2.2f, 0.04f, 0.02f), cyan, false);
            Box(stall.transform, "PostL", new Vector3(-1.05f, 1.3f, -0.3f), new Vector3(0.08f, 2.6f, 0.08f), metal);
            Box(stall.transform, "PostR", new Vector3(1.05f, 1.3f, -0.3f), new Vector3(0.08f, 2.6f, 0.08f), metal);
            Box(stall.transform, "Roof", new Vector3(0, 2.6f, 0), new Vector3(2.5f, 0.06f, 1.3f), metal);
            Box(stall.transform, "Sign", new Vector3(0, 2.25f, 0.33f), new Vector3(1.6f, 0.35f, 0.04f), pink, false);
            var light = new GameObject("Neon Light"); light.transform.SetParent(stall.transform, false); light.transform.localPosition = new Vector3(0, 2.1f, 0.6f);
            var l = light.AddComponent<Light>(); l.type = LightType.Point; l.color = new Color(1f, 0.25f, 0.65f); l.range = 6f; l.intensity = 600f;
            var tr = stall.AddComponent<Trader>();
            tr.traderName = "Vex, Scrap Dealer"; tr.greeting = "Credits only. No refunds, no questions.";
            tr.offers = new List<Trader.Offer>
            {
                new Trader.Offer { id = "bandage", stock = 6 }, new Trader.Offer { id = "stim_pack", stock = 2, priceMult = 1.4f },
                new Trader.Offer { id = "lockpick", stock = 5 }, new Trader.Offer { id = "canned_food", stock = 4 },
                new Trader.Offer { id = "water_bottle", stock = 3 }, new Trader.Offer { id = "hammer", stock = 1 },
                new Trader.Offer { id = "nails", stock = 40, priceMult = 0.5f }, new Trader.Offer { id = "planks", stock = 8 },
                new Trader.Offer { id = "bp_workshop", stock = 1, priceMult = 1.2f }, new Trader.Offer { id = "machete", stock = 1, priceMult = 1.3f },
            };

            // ---- locked crate with random loot
            var crate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            crate.name = "Locked Supply Crate"; Undo.RegisterCreatedObjectUndo(crate, "demo");
            crate.transform.position = Ground(p.position + p.forward * 4f + p.right * 3f) + Vector3.up * 0.35f;
            crate.transform.localScale = new Vector3(1.1f, 0.7f, 0.7f);
            crate.GetComponent<Renderer>().sharedMaterial = metal;
            Box(crate.transform, "Lock", new Vector3(0, 0.1f, 0.52f), new Vector3(0.12f, 0.25f, 0.05f), pink, false);
            var wc = crate.AddComponent<WorldContainer>();
            wc.title = "Supply Crate"; wc.width = 6; wc.height = 5; wc.destroyWhenEmpty = false;
            wc.locked = true; wc.keyId = "farm_key"; wc.pickDifficulty = 0.45f; wc.respawnHours = 72f;
            wc.lootRollsMin = 3; wc.lootRollsMax = 6; wc.lootLuck = 0.25f;
            wc.lootEntries = new List<LootTable.Entry>
            {
                new LootTable.Entry { id = "canned_food", weight = 3, min = 1, max = 2 }, new LootTable.Entry { id = "bandage", weight = 3, min = 1, max = 3 },
                new LootTable.Entry { id = "scrap_metal", weight = 4, min = 1, max = 4 }, new LootTable.Entry { id = "nails", weight = 2, min = 5, max = 20 },
                new LootTable.Entry { id = "machete", weight = 1 }, new LootTable.Entry { id = "hatchet", weight = 1 }, new LootTable.Entry { id = "winter_jacket", weight = 1 },
                new LootTable.Entry { id = "stim_pack", weight = 1 }, new LootTable.Entry { id = "bp_workshop", weight = 0.6f }, new LootTable.Entry { id = "gold_coin", weight = 2, min = 1, max = 5 },
            };

            // ---- workbench
            var wb = CraftingStation.SpawnWorkbench(Ground(p.position + p.forward * 3.5f - p.right * 4.5f), Quaternion.LookRotation(-p.forward));
            Undo.RegisterCreatedObjectUndo(wb.gameObject, "demo");
            foreach (var r in wb.GetComponentsInChildren<Renderer>()) r.sharedMaterial = r.name == "Vice" ? metal : wood;

            EditorSceneManager.MarkSceneDirty(p.gameObject.scene);
            EditorSceneManager.SaveOpenScenes();
            Debug.Log("[Foundation] Demo placed: trader stall (press T), locked supply crate (lockpick / farm key), workbench.");
        }

        [MenuItem("Tools/Smile Survival/Make selected harvestable/Tree (axe)")]
        static void Tree() => Make("Tree", "axe", new[] { ("firewood", 1, 1), ("stick", 1, 2), ("tree_resin", 0, 1) }, new[] { ("firewood", 2, 4) });
        [MenuItem("Tools/Smile Survival/Make selected harvestable/Rock (pickaxe)")]
        static void Rock() => Make("Rock", "pickaxe", new[] { ("stone", 1, 2), ("flint", 0, 1) }, new[] { ("stone", 3, 5) });
        [MenuItem("Tools/Smile Survival/Make selected harvestable/Scrap heap (crowbar / hammer)")]
        static void Scrap() => Make("Scrap", "hammer", new[] { ("scrap_metal", 1, 1), ("nails", 0, 3) }, new[] { ("scrap_metal", 2, 4) });

        static void Make(string kind, string tool, (string id, int min, int max)[] hit, (string id, int min, int max)[] end)
        {
            foreach (var go in Selection.gameObjects)
            {
                var h = go.GetComponent<Harvestable>() ?? Undo.AddComponent<Harvestable>(go);
                h.displayName = kind; h.toolTag = tool;
                h.perHit = new List<LootTable.Entry>(); foreach (var e in hit) h.perHit.Add(new LootTable.Entry { id = e.id, min = Mathf.Max(1, e.min), max = Mathf.Max(1, e.max), weight = e.min == 0 ? 0.4f : 1f });
                h.onDepleted = new List<LootTable.Entry>(); foreach (var e in end) h.onDepleted.Add(new LootTable.Entry { id = e.id, min = e.min, max = e.max });
                if (!go.GetComponentInChildren<Collider>()) Undo.AddComponent<MeshCollider>(go);
                EditorUtility.SetDirty(go);
            }
            Debug.Log($"[Foundation] {Selection.gameObjects.Length} object(s) are now harvestable {kind}s.");
        }
    }
}
