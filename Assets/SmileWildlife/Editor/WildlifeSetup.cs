// Tools > Smile Wildlife > 2. Setup hunting + wildlife   (safe to re-run)
// - adds hunting items (meat, fur, hide, fat, bone, sinew) + recipes to the Smile Survival item database
// - gives Alex a melee attack + hit reaction (Mixamo clips) and the PlayerMelee component
// - builds HDRP-ready Wolf and Boar prefabs from the imported animal packs (own Animator, AI, carcass loot)
// - puts animal spawners, bird flocks, fish schools, butterflies, dragonflies, gnats and fireflies into the open scene
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SmileCharacter;
using SmileSurvival;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SmileWildlife.EditorTools
{
    public static class WildlifeSetup
    {
        const string Root = "Assets/SmileWildlife";
        const string PrefabDir = Root + "/Prefabs";
        const string MatDir = Root + "/Materials";
        const string AnimatorDir = Root + "/Animators";
        const string AnimDir = "Assets/SmileCharacter/Mixamo/Anims";
        const string ModelDir = "Assets/SmileCharacter/Mixamo";
        const string PlayerController = "Assets/SmileCharacter/Animator/Player.controller";
        const string Icons = "Assets/Devion Games/Inventory System/Examples/UI/Items/";
        const string Boids = "Assets/#NVJOB Boids/Simple Boids";

        public static void Setup()
        {
            foreach (var d in new[] { Root, PrefabDir, MatDir, AnimatorDir }) Directory.CreateDirectory(d);
            AssetDatabase.Refresh();

            var db = ItemDatabase.Instance;
            if (db == null) Debug.LogError("[Wildlife] Item database missing - run Tools > Smile Survival > Setup first.");
            else { AddItems(db); EditorUtility.SetDirty(db); }

            SetupPlayerAnimations();

            var wolf = BuildAnimal("Wolf", new[] { "wolf" }, a =>
            {
                a.temperament = Temperament.Predator; a.walkSpeed = 1.4f; a.runSpeed = 7.5f; a.noticeRadius = 18f; a.nightNoticeBonus = 10f;
                a.attackRange = 1.9f; a.attackDamage = 12f; a.attackCooldown = 1.3f; a.bleedChance = 0.35f; a.fleeBelowHealth = 0.25f;
                a.carcassLoot = new[] { E("raw_meat", 3), E("wolf_fur", 1), E("bone", 2), E("sinew", 1) };
            }, 70f);
            var boar = BuildAnimal("Boar", new[] { "boar" }, a =>
            {
                a.temperament = Temperament.Defensive; a.walkSpeed = 1.1f; a.runSpeed = 6.5f; a.noticeRadius = 13f; a.nightNoticeBonus = 0f;
                a.attackRange = 1.7f; a.attackDamage = 16f; a.attackCooldown = 1.6f; a.bleedChance = 0.45f; a.fleeBelowHealth = 0.15f;
                a.carcassLoot = new[] { E("raw_meat", 5), E("boar_hide", 1), E("animal_fat", 2), E("bone", 2) };
            }, 95f);

            WireScene(wolf, boar);
            AssetDatabase.SaveAssets();
            Debug.Log("[Wildlife] Setup done. Left mouse = attack (equip a knife/machete/hatchet in the Melee slot). Butcher dead animals with G (needs a knife). Cook meat at a fire (B).");
        }

        static Lootable.Entry E(string id, int n) => new Lootable.Entry { itemId = id, amount = n };

        // ------------------------------------------------------------------ items
        static Sprite Icon(string name)
        {
            var path = Icons + name + ".png";
            var s = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault();
            if (s != null) return s;
            if (AssetImporter.GetAtPath(path) is TextureImporter ti) { ti.textureType = TextureImporterType.Sprite; ti.spriteImportMode = SpriteImportMode.Single; ti.alphaIsTransparency = true; ti.SaveAndReimport(); }
            return AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault();
        }

        static ItemDef Item(string id, string name, ItemCategory cat, string icon, Color tint, int w, int h, int stack, float kg, string desc)
            => new ItemDef { id = id, displayName = name, category = cat, icon = Icon(icon), iconTint = tint, width = w, height = h, maxStack = stack, weight = kg, description = desc, maxCharges = 1, useSeconds = 2f, useAnimation = "Loot_Eat" };

        static ItemDef Food(ItemDef d, float kcal, float water, float p, float f, float vol, float spoil, float poison)
        { d.kcal = kcal; d.water = water; d.protein = p; d.fat = f; d.volume = vol; d.spoilHours = spoil; d.poisonChance = poison; d.vitamins = 1; return d; }

        /// <summary>Adds (or refreshes) the hunting items and recipes. Also called from Smile Survival's database rebuild.</summary>
        public static void AddItems(ItemDatabase db)
        {
            var items = new List<ItemDef>
            {
                Food(Item("raw_meat", "Raw Meat", ItemCategory.Food, "Raw Fish", new Color(0.95f, 0.45f, 0.45f), 2, 1, 4, 0.4f,
                    "Fresh game meat. Cook it at a fire - eaten raw it often makes you sick."), 250, 30, 25, 15, 200, 20, 0.45f),
                Food(Item("cooked_meat", "Roasted Meat", ItemCategory.Food, "Cooked Fish", new Color(0.8f, 0.55f, 0.38f), 2, 1, 4, 0.35f,
                    "Juicy roasted game meat. Lots of protein and energy."), 420, 15, 38, 18, 220, 72, 0f),
                Food(Item("animal_fat", "Animal Fat", ItemCategory.Resource, "Health Potion", new Color(1f, 0.92f, 0.65f), 1, 1, 5, 0.2f,
                    "Rendered fat. Calorie-rich, burns well, and waterproofs leather."), 300, 0, 0, 32, 60, 120, 0.1f),
                Item("wolf_fur", "Wolf Fur", ItemCategory.Resource, "Wood", new Color(0.62f, 0.62f, 0.66f), 2, 2, 2, 1.2f,
                    "A thick grey pelt. Warm hats, gloves and coats are made from it at the workbench."),
                Item("boar_hide", "Boar Hide", ItemCategory.Resource, "Scroll", new Color(0.6f, 0.42f, 0.28f), 2, 2, 2, 1.5f,
                    "Tough bristly hide. Good for leather armour and boots."),
                Item("bone", "Bone", ItemCategory.Resource, "Nail", new Color(0.95f, 0.93f, 0.85f), 1, 2, 6, 0.15f,
                    "Animal bone. Needles, arrowheads and tool handles."),
                Item("sinew", "Sinew", ItemCategory.Resource, "Copper", new Color(0.9f, 0.6f, 0.55f), 1, 1, 10, 0.05f,
                    "Dried tendon. Strong thread for sewing and bowstrings."),
            };
            db.items.RemoveAll(i => i != null && items.Any(n => n.id == i.id));
            db.items.AddRange(items);

            Recipe R(string id, string name, string cat, ItemAmount output, ItemAmount[] ing, string[] tools, bool fire, float sec, string skill, int lvl, float xp)
                => new Recipe { id = id, displayName = name, category = cat, output = output, ingredients = ing, tools = tools ?? new string[0], needsFire = fire, seconds = sec, skill = skill, skillLevel = lvl, xp = xp };
            var recipes = new List<Recipe>
            {
                R("cooked_meat", "Roasted Meat", "Cooking", new ItemAmount("cooked_meat", 1), new[] { new ItemAmount("raw_meat", 1) }, null, true, 8f, "Cooking", 0, 14),
                R("sinew_rope", "Sinew Cord (Rope)", "Survival", new ItemAmount("rope", 1), new[] { new ItemAmount("sinew", 3) }, null, false, 4f, "Crafting", 0, 8),
                R("bone_arrows", "Bone Arrows", "Tools", new ItemAmount("arrows", 5), new[] { new ItemAmount("stick", 2), new ItemAmount("bone", 1), new ItemAmount("sinew", 1) }, new[] { "knife" }, false, 6f, "Archery", 0, 15),
                R("bone_knife", "Bone Knife", "Tools", new ItemAmount("stone_knife", 1), new[] { new ItemAmount("bone", 2), new ItemAmount("sinew", 1) }, null, false, 6f, "Crafting", 1, 15),
            };
            db.recipes.RemoveAll(r => r != null && recipes.Any(n => n.id == r.id));
            db.recipes.AddRange(recipes);
        }

        // ------------------------------------------------------------------ player animations
        static void SetupPlayerAnimations()
        {
            var modelPath = Directory.GetFiles(ModelDir, "*.fbx").Select(p => p.Replace('\\', '/')).FirstOrDefault();
            var avatar = modelPath != null ? AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Avatar>().FirstOrDefault() : null;
            var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerController);
            if (avatar == null || ac == null) { Debug.LogWarning("[Wildlife] Alex model or Player.controller not found - skipping attack animation."); return; }

            AnimationClip Configure(string file)
            {
                var path = $"{AnimDir}/{file}.fbx";
                if (!(AssetImporter.GetAtPath(path) is ModelImporter ai)) { Debug.LogWarning("[Wildlife] Missing " + path); return null; }
                if (ai.animationType != ModelImporterAnimationType.Human || ai.sourceAvatar != avatar)
                {
                    ai.animationType = ModelImporterAnimationType.Human;
                    ai.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                    ai.sourceAvatar = avatar;
                    ai.importAnimation = true; ai.resampleCurves = true;
                    ai.materialImportMode = ModelImporterMaterialImportMode.None;
                    var clips = ai.defaultClipAnimations;
                    for (int i = 0; i < clips.Length; i++)
                    {
                        var c = clips[i];
                        c.name = file; c.loopTime = false; c.lockRootRotation = true; c.keepOriginalOrientation = true;
                        c.lockRootHeightY = true; c.keepOriginalPositionY = true; c.lockRootPositionXZ = true; c.keepOriginalPositionXZ = false;
                        clips[i] = c;
                    }
                    ai.clipAnimations = clips;
                    ai.SaveAndReimport();
                }
                return AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
            }

            var attack = Configure("Melee Attack");
            var hit = Configure("Hit Reaction");
            Configure("Dying");   // ready for the death screen later

            var sm = ac.layers[0].stateMachine;
            var loco = sm.defaultState;
            var crouch = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == "Crouch" || s.name == "CrouchMove" || s.name.StartsWith("Crouch"));
            void Ensure(string name, AnimationClip clip, float speed, float exit)
            {
                if (clip == null) return;
                var st = sm.states.Select(s => s.state).FirstOrDefault(s => s.name == name);
                if (st == null)
                {
                    st = sm.AddState(name, new Vector3(600, 120 + 60 * sm.states.Length, 0));
                    st.tag = "Action";
                    if (crouch != null) { var t1 = st.AddTransition(crouch); t1.hasExitTime = true; t1.exitTime = exit; t1.duration = 0.2f; t1.AddCondition(AnimatorConditionMode.If, 0, "Crouch"); }
                    var t = st.AddTransition(loco); t.hasExitTime = true; t.exitTime = exit; t.duration = 0.2f;
                }
                st.motion = clip; st.speed = speed;
            }
            Ensure("Attack", attack, 1.35f, 0.8f);
            Ensure("Hit", hit, 1.2f, 0.75f);
            EditorUtility.SetDirty(ac);
        }

        // ------------------------------------------------------------------ animals
        static GameObject BuildAnimal(string name, string[] keywords, Action<WildAnimal> configure, float health)
        {
            var src = FindAnimalModel(keywords);
            if (src == null) { Debug.LogWarning($"[Wildlife] No {name} model found. Run 1. Import animal packs first."); return null; }
            Debug.Log($"[Wildlife] {name}: using {AssetDatabase.GetAssetPath(src)}");

            var root = new GameObject(name);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(src);
            if (PrefabUtility.IsPartOfPrefabInstance(model)) PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            model.transform.SetParent(root.transform, false);
            model.transform.localPosition = Vector3.zero; model.transform.localRotation = Quaternion.identity;
            foreach (var rb in model.GetComponentsInChildren<Rigidbody>()) Object.DestroyImmediate(rb);
            foreach (var col in model.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
            foreach (var mb in model.GetComponentsInChildren<MonoBehaviour>(true)) { try { if (mb != null) Object.DestroyImmediate(mb); } catch (Exception e) { Debug.LogWarning("[Wildlife] " + e.Message); } }   // demo scripts from the pack

            ConvertMaterials(model);

            // bounds -> collider
            var rends = model.GetComponentsInChildren<Renderer>();
            var b = new Bounds(root.transform.position, Vector3.zero);
            foreach (var r in rends) b.Encapsulate(r.bounds);
            var cap = root.AddComponent<CapsuleCollider>();
            cap.direction = b.size.z >= b.size.x ? 2 : 0;
            cap.radius = Mathf.Max(0.15f, Mathf.Min(b.size.x, b.size.z) * 0.5f);
            cap.height = Mathf.Max(cap.radius * 2f, Mathf.Max(b.size.x, b.size.z));
            cap.center = root.transform.InverseTransformPoint(b.center);

            var dmg = root.AddComponent<Damageable>(); dmg.maxHealth = health; dmg.health = health;
            var ai = root.AddComponent<WildAnimal>();
            ai.displayName = name;
            configure(ai);

            // own Animator Controller from all clips in the pack (no transitions: the AI picks states by name)
            var anim = model.GetComponentInChildren<Animator>() ?? model.AddComponent<Animator>();
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            var clips = PackClips(src, keywords);
            if (clips.Count > 0)
            {
                var ctrlPath = $"{AnimatorDir}/{name}.controller";
                // reuse the asset (deleting it would leave loaded prefabs pointing at a destroyed controller)
                var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(ctrlPath) ?? AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
                var sm = ac.layers[0].stateMachine;
                foreach (var old in sm.states.ToArray()) sm.RemoveState(old.state);
                var used = new HashSet<string>();
                foreach (var c in clips)
                {
                    string baseName = c.name.Replace(".", "_"); string sn = baseName; int k = 1; while (!used.Add(sn)) sn = baseName + "_" + (++k);
                    var st = sm.AddState(sn); st.motion = c;
                }
                string Pick(params string[] keys)
                {
                    foreach (var key in keys)
                    {
                        var hit = sm.states.Select(s => s.state.name).Where(n => n.ToLowerInvariant().Contains(key)).OrderBy(n => n.Length).FirstOrDefault();
                        if (hit != null) return hit;
                    }
                    return null;
                }
                ai.idleState = Pick("idle", "stand", "breath", "look");
                ai.walkState = Pick("walk", "trot");
                ai.runState = Pick("run", "gallop", "sprint", "trot", "walk");
                ai.attackState = Pick("attack", "bite", "charge");
                ai.hitState = Pick("hit", "hurt", "damage");
                ai.deathState = Pick("death", "die", "dead", "dying");
                var idle = sm.states.FirstOrDefault(s => s.state.name == ai.idleState).state;
                if (idle != null) sm.defaultState = idle;
                EditorUtility.SetDirty(ac);
                AssetDatabase.SaveAssets();
                anim.runtimeAnimatorController = ac;
                ai.controller = ac;
                Debug.Log($"[Wildlife] {name} states: idle={ai.idleState} walk={ai.walkState} run={ai.runState} attack={ai.attackState} hit={ai.hitState} death={ai.deathState} (from {clips.Count} clips)");
            }
            else Debug.LogWarning($"[Wildlife] {name}: no animation clips found in the pack - it will slide.");
            ai.animator = anim;

            SetLayer(root, 0);   // Default layer (the game camera doesn't render Ignore Raycast)
            var path = $"{PrefabDir}/{name}.prefab";
            AssetDatabase.DeleteAsset(path);   // fresh prefab, never a stale in-memory copy
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            return prefab;
        }

        static GameObject FindAnimalModel(string[] keywords)
        {
            var cands = new List<(GameObject go, int score)>();
            foreach (var key in keywords)
            foreach (var type in new[] { "t:Prefab", "t:Model" })
            foreach (var guid in AssetDatabase.FindAssets($"{key} {type}"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.StartsWith(Root) || !path.StartsWith("Assets/")) continue;
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null || go.GetComponentInChildren<SkinnedMeshRenderer>(true) == null) continue;
                string lp = path.ToLowerInvariant();
                int score = 0;
                if (type == "t:Prefab") score += 5;
                if (lp.Contains("hdrp")) score += 8;
                if (lp.Contains("urp") || lp.Contains("built")) score -= 3;
                if (lp.Contains("demo") || lp.Contains("scene") || lp.Contains("ragdoll")) score -= 4;
                if (lp.Contains("lod")) score += 1;
                if (lp.Contains("mobile")) score -= 2;
                if (lp.Contains("source")) score -= 3;
                if (Path.GetFileNameWithoutExtension(lp).Contains("@")) score -= 10;   // animation-only fbx
                cands.Add((go, score));
            }
            return cands.OrderByDescending(c => c.score).Select(c => c.go).FirstOrDefault();
        }

        static List<AnimationClip> PackClips(GameObject model, string[] keywords)
        {
            var path = AssetDatabase.GetAssetPath(model);
            var parts = path.Split('/');
            string top = parts.Length > 2 ? parts[0] + "/" + parts[1] : Path.GetDirectoryName(path);
            var list = new List<AnimationClip>();
            foreach (var guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { top }))
            {
                var p = AssetDatabase.GUIDToAssetPath(guid);
                foreach (var c in AssetDatabase.LoadAllAssetsAtPath(p).OfType<AnimationClip>())
                    if (!c.name.StartsWith("__preview__") && !list.Contains(c)) list.Add(c);
            }
            // a pack with several animals: keep clips that mention this animal, if any do
            var mine = list.Where(c => keywords.Any(k => (c.name + AssetDatabase.GetAssetPath(c)).ToLowerInvariant().Contains(k))).ToList();
            return mine.Count >= 3 ? mine : list;
        }

        static void SetLayer(GameObject go, int layer) { go.layer = layer; foreach (Transform t in go.transform) SetLayer(t.gameObject, layer); }

        // ------------------------------------------------------------------ HDRP materials
        static readonly string[] AlbedoProps = { "_BaseColorMap", "_BaseMap", "_MainTex", "_Albedo", "_AlbedoMap", "_Diffuse", "_DiffuseMap", "_Texture" };
        static readonly string[] NormalProps = { "_NormalMap", "_BumpMap", "_Normal", "_NormalTex" };

        static bool NeedsConvert(Material m)
        {
            if (m == null || m.shader == null) return false;
            var n = m.shader.name;
            if (!m.shader.isSupported || n.Contains("InternalError")) return true;
            // only replace shaders that can't render in HDRP; custom HDRP-capable shaders (fur shells etc.) stay
            return n == "Standard" || n.StartsWith("Standard (") || n.StartsWith("Universal Render Pipeline") || n.StartsWith("Legacy Shaders")
                || n.StartsWith("Mobile/") || n.StartsWith("Nature/") || n.StartsWith("Particles/") || n.StartsWith("Unlit/");
        }

        static readonly Dictionary<Material, Material> converted = new Dictionary<Material, Material>();

        public static Material ToHdrp(Material m, string suffix = "_HDRP", bool force = false)
        {
            if (m == null) return null;
            if (!force && !NeedsConvert(m)) return m;
            if (converted.TryGetValue(m, out var done) && done != null) return done;
            var path = $"{MatDir}/{m.name}{suffix}.mat";
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing != null) { converted[m] = existing; return existing; }

            var hd = new Material(Shader.Find("HDRP/Lit")) { name = m.name + suffix };
            Texture albedo = AlbedoProps.Where(m.HasProperty).Select(m.GetTexture).FirstOrDefault(t => t != null);
            Texture normal = NormalProps.Where(m.HasProperty).Select(m.GetTexture).FirstOrDefault(t => t != null);
            Color col = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : m.HasProperty("_Color") ? m.GetColor("_Color") : Color.white;
            if (albedo) hd.SetTexture("_BaseColorMap", albedo);
            hd.SetColor("_BaseColor", col);
            if (normal) { hd.SetTexture("_NormalMap", normal); hd.EnableKeyword("_NORMALMAP"); hd.SetFloat("_NormalScale", 1f); }
            hd.SetFloat("_Smoothness", m.HasProperty("_Glossiness") ? m.GetFloat("_Glossiness") * 0.6f : 0.25f);
            hd.SetFloat("_Metallic", 0f);
            bool cutout = (m.HasProperty("_Cutoff") && (m.renderQueue >= 2400 || m.IsKeywordEnabled("_ALPHATEST_ON"))) || m.name.ToLowerInvariant().Contains("fur");
            if (cutout)
            {
                hd.SetFloat("_AlphaCutoffEnable", 1f); hd.SetFloat("_AlphaCutoff", m.HasProperty("_Cutoff") ? m.GetFloat("_Cutoff") : 0.4f);
                hd.EnableKeyword("_ALPHATEST_ON"); hd.SetFloat("_DoubleSidedEnable", 1f);
            }
            ResetHdrpKeywords(hd);
            AssetDatabase.CreateAsset(hd, path);
            converted[m] = hd;
            return hd;
        }

        static void ResetHdrpKeywords(Material m)
        {
            var t = UnityEditor.TypeCache.GetTypesDerivedFrom<object>().FirstOrDefault(x => x.FullName == "UnityEditor.Rendering.HighDefinition.HDShaderUtils");
            var mi = t?.GetMethod("ResetMaterialKeywords", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            try { mi?.Invoke(null, new object[] { m }); } catch (Exception e) { Debug.LogWarning("[Wildlife] HDRP keyword reset failed: " + e.Message); }
        }

        static void ConvertMaterials(GameObject go)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++) { var c = ToHdrp(mats[i]); if (c != mats[i]) { mats[i] = c; changed = true; } }
                if (changed) r.sharedMaterials = mats;
            }
        }

        // ------------------------------------------------------------------ scene
        static void WireScene(GameObject wolf, GameObject boar)
        {
            var pc = Object.FindAnyObjectByType<PlayerController>();
            if (pc == null) { Debug.LogError("[Wildlife] No PlayerController in the open scene - open SmileMap and run again."); return; }
            var p = pc.gameObject;
            var melee = p.GetComponent<PlayerMelee>() ?? Undo.AddComponent<PlayerMelee>(p);
            if (p.GetComponent<AudioSource>() == null) { var a = Undo.AddComponent<AudioSource>(p); a.playOnAwake = false; a.spatialBlend = 0f; }
            melee.swingSound = AssetDatabase.LoadAssetAtPath<AudioClip>("Assets/Devion Games/Third Person Controller/Example/Sounds/Swing.wav");
            melee.hitSound = AssetDatabase.FindAssets("t:AudioClip hit", new[] { "Assets/Devion Games" }).Select(g => AssetDatabase.LoadAssetAtPath<AudioClip>(AssetDatabase.GUIDToAssetPath(g))).FirstOrDefault();
            EditorUtility.SetDirty(melee);

            var old = GameObject.Find("Wildlife");
            if (old != null) Undo.DestroyObjectImmediate(old);
            var root = new GameObject("Wildlife");
            Undo.RegisterCreatedObjectUndo(root, "Wildlife");

            void Spawner(string n, GameObject prefab, int max, Vector2Int group, int extraNight, float minD, float maxD)
            {
                if (prefab == null) return;
                var go = new GameObject(n); go.transform.SetParent(root.transform, false);
                var s = go.AddComponent<AnimalSpawner>();
                s.prefab = prefab; s.maxAlive = max; s.groupSize = group; s.extraAtNight = extraNight; s.minDistance = minD; s.maxDistance = maxD;
            }
            Spawner("Wolf Packs", wolf, 3, new Vector2Int(2, 3), 3, 60f, 130f);
            Spawner("Boars", boar, 4, new Vector2Int(1, 3), 0, 45f, 110f);

            // ---- ambient life from the NVJOB Boids meshes (HDRP materials)
            var life = new GameObject("Ambient Life"); life.transform.SetParent(root.transform, false);
            foreach (var f in new[] { "Bird Mesh", "Butterfly", "Fish Mesh" })
                if (AssetImporter.GetAtPath($"{Boids}/Mesh/{f}.fbx") is ModelImporter mi && !mi.isReadable) { mi.isReadable = true; mi.SaveAndReimport(); }
            Mesh M(string file) => AssetDatabase.LoadAllAssetsAtPath($"{Boids}/Mesh/{file}.fbx").OfType<Mesh>().FirstOrDefault();
            Material Mat(string file, string suffix, Color tint)
            {
                var src = AssetDatabase.LoadAssetAtPath<Material>($"{Boids}/Materials/{file}.mat");
                if (src == null) return null;
                var hd = ToHdrp(src, suffix, true);   // NVJOB surface shaders don't render in HDRP
                if (hd != null && hd != src) { hd.SetColor("_BaseColor", tint); hd.SetFloat("_DoubleSidedEnable", 1f); ResetHdrpKeywords(hd); EditorUtility.SetDirty(hd); }
                return hd;
            }
            void Flock(string n, FlockKind k, string mesh, Material mat, int count, Vector2 scale, float speed, float radius, Vector2 height, float flapSpeed, float flapAmount, bool dayOnly, Vector3 at = default)
            {
                var m = M(mesh);
                if (m == null || mat == null) { Debug.LogWarning($"[Wildlife] {n}: mesh or material missing"); return; }
                var go = new GameObject(n); go.transform.SetParent(life.transform, false); go.transform.position = at;
                var f = go.AddComponent<AmbientFlock>();
                f.kind = k; f.mesh = m; f.material = mat; f.count = count; f.scale = scale; f.speed = speed; f.radius = radius; f.height = height;
                f.flapSpeed = flapSpeed; f.flapAmount = flapAmount; f.dayOnly = dayOnly;
            }
            var birdDark = Mat("Bird/Bird B", "_HDRP", new Color(0.25f, 0.23f, 0.22f));
            var birdLight = Mat("Bird/Bird W", "_HDRP", new Color(0.85f, 0.83f, 0.8f));
            var butterfly = Mat("Butterfly/Butterfly", "_HDRP", Color.white);
            var dragon = Mat("Butterfly/Butterfly", "_Dragonfly_HDRP", new Color(0.3f, 0.75f, 0.9f));
            Flock("Crows", FlockKind.Birds, "Bird Mesh", birdDark, 14, new Vector2(0.8f, 1.0f), 9f, 35f, new Vector2(22f, 45f), 11f, 0.45f, false);
            Flock("Songbirds", FlockKind.Birds, "Bird Mesh", birdLight, 18, new Vector2(0.22f, 0.3f), 7f, 20f, new Vector2(14f, 28f), 16f, 0.5f, true);
            Flock("Butterflies", FlockKind.Butterflies, "Butterfly", butterfly, 14, new Vector2(0.07f, 0.11f), 1.6f, 14f, new Vector2(0.4f, 1.8f), 22f, 0.6f, true);

            var lake = GameObject.Find("Lake");
            if (lake != null && lake.GetComponent<Renderer>() != null)
            {
                var lb = lake.GetComponent<Renderer>().bounds;
                string[] fishMats = { "Fish 0/Fish 0", "Fish 1/Fish 1", "Fish 2/Fish 2" };
                for (int i = 0; i < 3; i++)
                {
                    var at = lb.center + new Vector3((i - 1) * lb.extents.x * 0.4f, 0f, (i % 2 == 0 ? 1 : -1) * lb.extents.z * 0.25f);
                    Flock($"Fish School {i + 1}", FlockKind.Fish, "Fish Mesh", Mat(fishMats[i], "_HDRP", Color.white), 16, new Vector2(0.22f, 0.4f), 2.2f, Mathf.Min(8f, lb.extents.x * 0.3f), new Vector2(0.8f, 2.5f), 7f, 0.25f, false, at);
                }
                Flock("Dragonflies", FlockKind.Dragonflies, "Butterfly", dragon, 8, new Vector2(0.08f, 0.11f), 4f, 10f, new Vector2(0.6f, 1.6f), 40f, 0.4f, true, lb.center);
            }
            else Debug.LogWarning("[Wildlife] No 'Lake' object found - fish and dragonflies skipped.");

            Bugs(life.transform, "Fireflies", true, new Color(0.75f, 1f, 0.35f), 60f, 0.07f, 30f);
            Bugs(life.transform, "Gnats", false, new Color(0.08f, 0.08f, 0.06f), 0f, 0.025f, 18f);

            EditorSceneManager.MarkSceneDirty(p.scene);
            EditorSceneManager.SaveScene(p.scene);
        }

        static void Bugs(Transform parent, string name, bool night, Color color, float glow, float size, float rate)
        {
            var go = new GameObject(name); go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4f, 8f);
            main.startSpeed = 0.2f; main.startSize = new ParticleSystem.MinMaxCurve(size * 0.7f, size);
            main.maxParticles = 300; main.startColor = color;
            var shape = ps.shape; shape.shapeType = ParticleSystemShapeType.Box; shape.scale = night ? new Vector3(30f, 3f, 30f) : new Vector3(12f, 2f, 12f);
            var noise = ps.noise; noise.enabled = true; noise.strength = night ? 0.6f : 1.2f; noise.frequency = 0.6f; noise.scrollSpeed = 0.3f;
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      night ? new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.2f), new GradientAlphaKey(0.2f, 0.5f), new GradientAlphaKey(1f, 0.7f), new GradientAlphaKey(0f, 1f) }
                            : new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(1f, 0.85f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var mat = new Material(Shader.Find("HDRP/Unlit")) { name = name };
            var tex = AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd");
            mat.SetTexture("_UnlitColorMap", tex);
            mat.SetColor("_UnlitColor", color);
            mat.SetFloat("_AlphaCutoffEnable", 1f); mat.SetFloat("_AlphaCutoff", 0.35f); mat.EnableKeyword("_ALPHATEST_ON");
            if (glow > 0f) mat.SetColor("_EmissiveColor", color * glow);
            ResetHdrpKeywords(mat);
            var mpath = $"{MatDir}/{name}.mat";
            AssetDatabase.DeleteAsset(mpath);
            AssetDatabase.CreateAsset(mat, mpath);
            var pr = go.GetComponent<ParticleSystemRenderer>(); pr.sharedMaterial = mat; pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var ff = go.AddComponent<Fireflies>(); ff.nightOnly = night; ff.dayOnly = !night; ff.rate = rate; ff.followHeight = night ? 1.5f : 1.2f;
        }
    }
}
