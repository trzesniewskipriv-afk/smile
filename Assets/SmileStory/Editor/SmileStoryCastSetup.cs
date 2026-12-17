#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Rendering.HighDefinition;
using UnityEngine;

namespace SmileStory.EditorTools
{
    /// <summary>
    /// Builds the main-story human cast as clean prefabs in Assets/SmileStory/Characters.
    /// Purchased packs are never edited: each prefab nests the pack's own prefab and overrides
    /// only the Animator and the materials (HDRP copies live in our own Materials folder).
    /// Re-runnable: Tools > Smile Story > Build story characters.
    /// </summary>
    public static class SmileStoryCastSetup
    {
        private const string Root = "Assets/SmileStory/Characters";
        private const string PrefabDir = Root + "/Prefabs";
        private const string MaterialDir = Root + "/Materials";
        private const string ControllerPath = Root + "/Animators/StoryNpc.controller";
        private const string Mixamo = "Assets/SmileCharacter/Mixamo/Smile/";

        // Idle clips for each StoryNpcPose, borrowed from Alex's Mixamo set (humanoid, so they retarget).
        private static readonly string[] PoseClips =
        {
            Mixamo + "loco_idle.fbx",
            Mixamo + "loco_idle_look.fbx",
            Mixamo + "act_warm_hands.fbx",
            Mixamo + "act_sit_idle.fbx",
            Mixamo + "loco_idle_injured.fbx",
            Mixamo + "act_work_bench.fbx",
        };

        private sealed class CastEntry
        {
            public string Id, DisplayName, Role, Source, AvatarFbx;
            public string IdleClip; // optional own idle (MoCap Central), replaces the shared Idle clip
            public StoryNpcPose Pose;
            public string[] Clothes; // only for assembled (Tafi) characters
        }

        private const string MC = "Assets/MoCapCentral/MC_Sample/Animations/";
        private const string Tafi = "Assets/Tafi/Characters/Male/Starter Bundle/";
        private const string Settler = Tafi + "SciFi Settler Outfit Male from Tafi/";

        private static readonly CastEntry[] Cast =
        {
            new CastEntry { Id = "Winston", IdleClip = MC + "Spellbook/MCU_am_SpellBook_02_Read_Loop_01.FBX", DisplayName = "Professor Winston", Pose = StoryNpcPose.Idle,
                Role = "The mad but good-hearted scientist who built Adam and gave up just before finishing him. Opening cutscene; later hides in the woods.",
                Source = "Assets/Winston/prefab/Winston.prefab" },
            new CastEntry { Id = "Bubba", IdleClip = MC + "Drill/MCU_am_StandDrillLow_01_Drill.FBX", DisplayName = "Bubba", Pose = StoryNpcPose.Idle,
                Role = "Mechanic at the roadside diner. Quest giver; helps Alex repair the small underwater boat for the lake caves.",
                Source = "Assets/Bubba_The_Handyman/HDRP/Prefabs/Handyman_ver_1.prefab" },
            new CastEntry { Id = "Scavenger", IdleClip = MC + "Moonshine/MCU_am_Moonshine_01_Drink_Loop.FBX", DisplayName = "Old Scrap", Pose = StoryNpcPose.WarmHands,
                Role = "Trader by the fire. Swaps scraps, fibres and needle & thread, and sells rumours about the scientist's lost tech.",
                Source = "Assets/Homeless_people/Free_Scavenger/Prefab/Scavenger Variant.prefab" },
            new CastEntry { Id = "Butcher", IdleClip = MC + "Idle/MCU_am_Stand_Idle_06_ScratchArm.FBX", DisplayName = "The Butcher", Pose = StoryNpcPose.LookAround,
                Role = "Creepy hermit in the woods. Gives the 'hunt 10 wolves, bring the meat' quest. Butcher_Dirty is his dark secret.",
                Source = "Assets/Butcher/Prefabs/Butcher_Clean.prefab" },
            new CastEntry { Id = "Bandit", IdleClip = MC + "Idle/MCU_am_Stand_Idle_03_LookAround.FBX", DisplayName = "Bandit", Pose = StoryNpcPose.LookAround,
                Role = "Hostile gang member. Robs travellers and works with the bad robots; enemy camp or mini-boss.",
                Source = "Assets/Bandit/Prefabs/BanditMask.prefab" },
            new CastEntry { Id = "Mara", DisplayName = "Mara", Pose = StoryNpcPose.LookAround,
                Role = "Cave explorer and diver who mapped part of the lake caves. Gives the submarine / cave-system rumour.",
                Source = "Assets/Adventures_woman/Prefabs/Adventures_woman_01.prefab",
                AvatarFbx = "Assets/Adventures_woman/Mesh/Adventures_woman.FBX" },
            new CastEntry { Id = "Lena", IdleClip = MC + "Idle/MCU_am_Stand_Conv_Talk_05_Generic.FBX", DisplayName = "Lena", Pose = StoryNpcPose.Idle,
                Role = "Owner of the roadside diner. Hub quest giver: food, gossip and rumours from travellers.",
                Source = "Assets/civilian_girl/Prefabs/civilian_girl.prefab" },
            new CastEntry { Id = "Seb", IdleClip = MC + "Injured/MCU_am_InjuredBelly_Idle_01.FBX", DisplayName = "Seb", Pose = StoryNpcPose.Idle,
                Role = "Settler from Science City in the sky (background townsfolk). Can be reused with other Tafi outfits.",
                Source = Tafi + "SebHD.fbx",
                Clothes = new[]
                {
                    Settler + "SciFiSettlerPants/SciFiSettlerPants.fbx",
                    Settler + "SciFiSettlerBoots/SciFiSettlerBoots.fbx",
                    Settler + "SciFiSettlerCoat/SciFiSettlerCoat.fbx",
                    Settler + "SciFiSettlerGloves/SciFiSettlerGloves.fbx",
                    Tafi + "NikanHair/NikanHairGenesis8Male/NikanHairGenesis8Male.fbx",
                    Tafi + "NikanHair/NikanBeardGenesis8Male/NikanBeardGenesis8Male.fbx",
                } },
        };

        [MenuItem("Tools/Smile Story/Build story characters")]
        public static void BuildAll()
        {
            var report = Build();
            Debug.Log(report);
        }

        public static string Build()
        {
            var log = new System.Text.StringBuilder("[SmileStory] Story cast\n");
            EnsureFolder(PrefabDir);
            EnsureFolder(MaterialDir);
            EnsureFolder(Path.GetDirectoryName(ControllerPath).Replace('\\', '/'));
            var controller = BuildController(log);

            foreach (var c in Cast)
            {
                try { log.AppendLine(BuildOne(c, controller)); }
                catch (System.Exception e) { log.AppendLine($"  {c.Id}: FAILED {e.Message}"); }
            }
            AssetDatabase.SaveAssets();
            return log.ToString();
        }

        // ---------------------------------------------------------------- placeholder swap

        // Robot-helper placeholder (by its MindHuman name) -> story character that takes its place.
        private static readonly (string placeholder, string id, string role)[] Swaps =
        {
            ("Diner Cook", "Lena", "Diner owner"),
            ("Gas Station Mechanic", "Bubba", "Mechanic"),
            ("Factory Foreman", "Scavenger", "Scrap trader"),
            ("Town Settler", "Seb", "Settler"),
            ("Lakeside Fisher", "Mara", "Cave explorer"),
        };

        /// <summary>
        /// Puts the story characters where the SmileMind grey capsules stand. The capsules are only switched off
        /// (Ctrl+Z or ticking them back on undoes it); each character gets its own MindHuman, so helper robots
        /// now work for Lena, Bubba and friends instead of a capsule. Re-runnable.
        /// </summary>
        [MenuItem("Tools/Smile Story/Swap robot-helper placeholders for story characters")]
        public static void SwapPlaceholdersMenu() => Debug.Log(SwapPlaceholders(true));

        public static string SwapPlaceholders(bool save)
        {
            var log = new System.Text.StringBuilder("[SmileStory] Placeholder swap\n");
            var humans = Object.FindObjectsByType<SmileMind.MindHuman>(FindObjectsInactive.Include);
            var spots = Object.FindObjectsByType<SmileMind.MindSpot>(FindObjectsInactive.Include);
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Swap placeholder humans");

            GameObject castRoot = GameObject.Find("Story Cast");
            if (castRoot == null)
            {
                castRoot = new GameObject("Story Cast");
                Undo.RegisterCreatedObjectUndo(castRoot, "Story Cast");
            }

            foreach (var (placeholderName, id, role) in Swaps)
            {
                var ph = humans.FirstOrDefault(h => h != null && h.DisplayName == placeholderName && h.GetComponent<StoryNpc>() == null);
                if (ph == null) { log.AppendLine($"  {placeholderName}: no placeholder in this scene, skipped"); continue; }
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{PrefabDir}/NPC_{id}.prefab");
                if (prefab == null) { log.AppendLine($"  {id}: prefab missing, run Build story characters first"); continue; }

                // Replace an earlier swap of the same character, so re-running doesn't stack copies.
                var old = castRoot.transform.Find("NPC_" + id);
                if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

                Undo.RecordObject(ph.gameObject, "Hide placeholder");
                ph.gameObject.SetActive(false);

                Vector3 p = ph.transform.position;
                if (Physics.Raycast(p + Vector3.up * 5f, Vector3.down, out var hit, 30f, ~0, QueryTriggerInteraction.Ignore)) p = hit.point;
                else p.y -= 0.9f; // capsule centre to feet

                var npc = (GameObject)PrefabUtility.InstantiatePrefab(prefab, castRoot.scene);
                Undo.RegisterCreatedObjectUndo(npc, "Story character");
                npc.transform.SetParent(castRoot.transform, true);
                npc.transform.position = p;

                // Face the landmark they belong to (diner, gas station...).
                var spot = spots.Where(sp => sp != null).OrderBy(sp => (sp.transform.position - p).sqrMagnitude).FirstOrDefault();
                if (spot != null)
                {
                    var look = spot.transform.position - p; look.y = 0f;
                    if (look.sqrMagnitude > 0.01f) npc.transform.rotation = Quaternion.LookRotation(look);
                }

                var mh = npc.AddComponent<SmileMind.MindHuman>();
                mh.EditorSetup(npc.GetComponent<StoryNpc>().DisplayName, role, ph.HelperSlots, ph.WorkRadius);
                log.AppendLine($"  {placeholderName} -> NPC_{id} at ({p.x:0}, {p.y:0.0}, {p.z:0})");
            }

            Undo.CollapseUndoOperations(group);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(castRoot.scene);
            if (save) UnityEditor.SceneManagement.EditorSceneManager.SaveScene(castRoot.scene);
            return log.ToString();
        }

        // ---------------------------------------------------------------- animator

        private static AnimatorController BuildController(System.Text.StringBuilder log)
        {
            var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (ctrl == null) ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

            ctrl.parameters = new[] { new AnimatorControllerParameter { name = "Pose", type = AnimatorControllerParameterType.Int } };
            var sm = ctrl.layers[0].stateMachine;
            foreach (var s in sm.states.ToArray()) sm.RemoveState(s.state);
            foreach (var t in sm.anyStateTransitions.ToArray()) sm.RemoveAnyStateTransition(t);

            var names = System.Enum.GetNames(typeof(StoryNpcPose));
            for (int i = 0; i < PoseClips.Length; i++)
            {
                var clip = LoadClip(PoseClips[i]);
                if (clip == null) { log.AppendLine("  missing clip " + PoseClips[i]); continue; }
                var state = sm.AddState(names[i], new Vector3(300, 60 * i));
                state.motion = clip;
                if (i == 0) sm.defaultState = state;
                var t = sm.AddAnyStateTransition(state);
                t.AddCondition(AnimatorConditionMode.Equals, i, "Pose");
                t.canTransitionToSelf = false;
                t.hasExitTime = false;
                t.duration = 0.25f;
                if (!clip.isLooping) log.AppendLine($"  note: {clip.name} is not set to loop");
            }
            EditorUtility.SetDirty(ctrl);
            return ctrl;
        }

        /// <summary>Per-character copy of the shared animator whose Idle plays the character's own clip.</summary>
        private static AnimatorOverrideController OverrideIdle(string id, AnimatorController baseCtrl, AnimationClip idle)
        {
            var path = $"{Root}/Animators/StoryNpc_{id}.overrideController";
            var ov = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(path);
            if (ov == null)
            {
                ov = new AnimatorOverrideController(baseCtrl);
                AssetDatabase.CreateAsset(ov, path);
            }
            ov.runtimeAnimatorController = baseCtrl;
            var shared = LoadClip(PoseClips[0]);
            var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            ov.GetOverrides(pairs);
            for (int i = 0; i < pairs.Count; i++)
                pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(pairs[i].Key, pairs[i].Key == shared ? idle : null);
            ov.ApplyOverrides(pairs);
            EditorUtility.SetDirty(ov);
            return ov;
        }

        private static AnimationClip LoadClip(string fbx) =>
            AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview"));

        // ---------------------------------------------------------------- one character

        private static string BuildOne(CastEntry c, AnimatorController controller)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(c.Source);
            if (src == null) return $"  {c.Id}: source not found {c.Source}";

            var root = new GameObject("NPC_" + c.Id);
            try
            {
                var model = (GameObject)PrefabUtility.InstantiatePrefab(src, root.transform);
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;

                if (c.Clothes != null) Dress(model, c.Clothes);

                var anim = model.GetComponent<Animator>();
                if (anim == null) anim = model.AddComponent<Animator>();
                var ownIdle = c.IdleClip != null ? LoadClip(c.IdleClip) : null;
                anim.runtimeAnimatorController = ownIdle != null ? OverrideIdle(c.Id, controller, ownIdle) : (RuntimeAnimatorController)controller;
                if (anim.avatar == null || !anim.avatar.isHuman)
                {
                    var avPath = c.AvatarFbx ?? c.Source;
                    anim.avatar = AssetDatabase.LoadAllAssetsAtPath(avPath).OfType<Avatar>().FirstOrDefault();
                }
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

                int converted = ConvertMaterials(c.Id, root);
                if (c.Clothes != null) converted += PolishDazMaterials(c.Id, root);
                ClearEyeCovers(root);

                // Collider sized from the mesh so the player bumps into them, not through them.
                var bounds = new Bounds(root.transform.position, Vector3.zero);
                foreach (var r in root.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(r.bounds);
                var col = root.AddComponent<CapsuleCollider>();
                col.height = Mathf.Clamp(bounds.size.y, 1.2f, 2.3f);
                col.radius = 0.3f;
                col.center = new Vector3(0, col.height * 0.5f, 0);

                var npc = root.AddComponent<StoryNpc>();
                var so = new SerializedObject(npc);
                so.FindProperty("_displayName").stringValue = c.DisplayName;
                so.FindProperty("_storyRole").stringValue = c.Role;
                so.FindProperty("_pose").enumValueIndex = (int)(ownIdle != null ? StoryNpcPose.Idle : c.Pose);
                so.ApplyModifiedPropertiesWithoutUndo();

                var path = $"{PrefabDir}/NPC_{c.Id}.prefab";
                PrefabUtility.SaveAsPrefabAsset(root, path);
                var av = anim.avatar;
                return $"  {c.Id}: {path} height={bounds.size.y:F2}m avatar={(av ? (av.isHuman ? "humanoid" : "GENERIC") : "NONE")} materials converted={converted}";
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>Skins separate clothing FBXes onto the body's skeleton by matching bone names.</summary>
        private static void Dress(GameObject body, string[] clothes)
        {
            var bones = new Dictionary<string, Transform>();
            foreach (var t in body.GetComponentsInChildren<Transform>(true))
                if (!bones.ContainsKey(t.name)) bones.Add(t.name, t);

            foreach (var path in clothes)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null) { Debug.LogWarning("[SmileStory] missing clothing " + path); continue; }
                foreach (var smr in asset.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    var go = new GameObject(smr.name);
                    go.transform.SetParent(body.transform, false);
                    var dst = go.AddComponent<SkinnedMeshRenderer>();
                    dst.sharedMesh = smr.sharedMesh;
                    dst.sharedMaterials = smr.sharedMaterials;
                    dst.bones = smr.bones.Select(b => b == null ? null : FindOrGraft(b, bones)).ToArray();
                    dst.rootBone = smr.rootBone != null && bones.TryGetValue(smr.rootBone.name, out var rb) ? rb : null;
                    dst.updateWhenOffscreen = false;
                    dst.localBounds = smr.localBounds;
                }
            }
        }

        /// <summary>
        /// Returns the body's bone with this name. Extra bones the body lacks (a ponytail, cape tails)
        /// are copied over under their nearest matching parent, keeping their rest pose.
        /// </summary>
        private static Transform FindOrGraft(Transform bone, Dictionary<string, Transform> bones)
        {
            if (bones.TryGetValue(bone.name, out var found)) return found;
            if (bone.parent == null) return null;
            var parent = FindOrGraft(bone.parent, bones);
            if (parent == null) return null;
            var copy = new GameObject(bone.name).transform;
            copy.SetParent(parent, false);
            copy.localPosition = bone.localPosition;
            copy.localRotation = bone.localRotation;
            copy.localScale = bone.localScale;
            bones[bone.name] = copy;
            return copy;
        }

        // ---------------------------------------------------------------- materials

        private static bool NeedsConversion(Shader s) =>
            s == null || s.name == "Standard" || s.name == "Standard (Specular setup)" || s.name.StartsWith("Legacy Shaders/")
            || s.name == "Standard-DoubleSided" || s.name.StartsWith("Autodesk Interactive") || !s.isSupported;

        private static int ConvertMaterials(string id, GameObject root)
        {
            var dir = $"{MaterialDir}/{id}";
            EnsureFolder(dir);
            var map = new Dictionary<Material, Material>();
            int n = 0;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null || !NeedsConversion(m.shader)) continue;
                    if (!map.TryGetValue(m, out var hd))
                    {
                        hd = ConvertToLit(m, dir);
                        map[m] = hd;
                        n++;
                    }
                    mats[i] = hd;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
            return n;
        }

        /// <summary>
        /// The Tafi FBXes come with bare embedded materials: colour only, everything at 0.5 smoothness, which made
        /// Seb shine like a gold statue in the evening sun. Copy them and plug in the pack's own normal,
        /// metallic and roughness maps (found by name next to the colour map).
        /// </summary>
        private static int PolishDazMaterials(string id, GameObject root)
        {
            var dir = $"{MaterialDir}/{id}";
            EnsureFolder(dir);
            var map = new Dictionary<Material, Material>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var m = mats[i];
                    if (m == null || m.shader == null || m.shader.name != "HDRP/Lit") continue;
                    if (!AssetDatabase.GetAssetPath(m).EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase)) continue;
                    if (m.name == "Cornea" || m.name == "EyeMoisture") continue;
                    if (!map.TryGetValue(m, out var copy))
                    {
                        copy = PolishOne(m, dir, r.name);
                        map[m] = copy;
                    }
                    mats[i] = copy;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
            return map.Count;
        }

        private static Material PolishOne(Material src, string dir, string rendererName)
        {
            var path = $"{dir}/{Sanitize(rendererName.Split('_')[0])}_{Sanitize(src.name)}_HDRP.mat";
            var dst = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool fresh = dst == null;
            if (fresh) dst = new Material(src);
            else dst.CopyPropertiesFromMaterial(src);
            dst.name = Path.GetFileNameWithoutExtension(path);

            var baseMap = dst.GetTexture("_BaseColorMap");
            string lower = src.name.ToLowerInvariant();
            bool eye = lower.Contains("iris") || lower.Contains("pupil") || lower.Contains("sclera") || lower.Contains("teeth");
            bool hair = lower.Contains("hair") || lower.Contains("scalp") || lower.Contains("ties");
            dst.SetFloat("_Metallic", 0f);
            dst.SetFloat("_Smoothness", eye ? 0.6f : hair ? 0.3f : 0.35f);
            dst.SetTexture("_MaskMap", null);

            if (baseMap != null)
            {
                string texPath = AssetDatabase.GetAssetPath(baseMap);
                string folder = Path.GetDirectoryName(texPath).Replace('\\', '/');
                string n = Path.GetFileNameWithoutExtension(texPath);

                // Seb's skin: SebFace_1001 -> SebFaceN_1001 (normal) next to it.
                Texture2D normal = null, metal = null, rough = null;
                int us = n.LastIndexOf('_');
                if (us > 0) normal = FindTex(folder, n.Substring(0, us) + "N" + n.Substring(us));

                // Settler outfit: "Textures/SFS Coat Base Color 01" -> "Sci-Fi_Settler_Coat/SFS_Coat_Normal_01" etc.
                if (n.Contains("Base Color"))
                {
                    string key = n.Replace(' ', '_');
                    string outfitDir = Path.GetDirectoryName(folder).Replace('\\', '/');
                    foreach (var g in AssetDatabase.FindAssets("t:Texture2D", new[] { outfitDir }))
                    {
                        var p = AssetDatabase.GUIDToAssetPath(g);
                        var f = Path.GetFileNameWithoutExtension(p);
                        if (f == key.Replace("Base_Color", "Normal")) normal = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                        else if (f == key.Replace("Base_Color", "Metallic")) metal = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                        else if (f == key.Replace("Base_Color", "Roughness")) rough = AssetDatabase.LoadAssetAtPath<Texture2D>(p);
                    }
                }

                if (normal != null && MakeNormalMap(normal))
                {
                    dst.SetTexture("_NormalMap", normal);
                    dst.SetFloat("_NormalScale", 1f);
                }
                if (metal != null || rough != null)
                {
                    dst.SetTexture("_MaskMap", BuildMetalRoughMask(dir, dst.name, metal, rough));
                    dst.SetFloat("_MetallicRemapMin", 0f); dst.SetFloat("_MetallicRemapMax", 1f);
                    dst.SetFloat("_SmoothnessRemapMin", 0f); dst.SetFloat("_SmoothnessRemapMax", 1f);
                    dst.SetFloat("_AORemapMin", 0f); dst.SetFloat("_AORemapMax", 1f);
                }
            }

            if (fresh) AssetDatabase.CreateAsset(dst, path);
            HDShaderUtils.ResetMaterialKeywords(dst);
            EditorUtility.SetDirty(dst);
            return dst;
        }

        private static Texture2D FindTex(string folder, string name)
        {
            foreach (var g in AssetDatabase.FindAssets(name + " t:Texture2D", new[] { folder }))
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                if (Path.GetFileNameWithoutExtension(p) == name) return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
            }
            return null;
        }

        /// <summary>Tells Unity a texture is a normal map (the same as its own "Fix now" button).</summary>
        private static bool MakeNormalMap(Texture2D t)
        {
            if (!(AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)) is TextureImporter ti)) return false;
            if (ti.textureType != TextureImporterType.NormalMap)
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.SaveAndReimport();
            }
            return true;
        }

        /// <summary>Mask map from separate metallic + roughness maps: R metal, G 1 (no AO), A = 1 - roughness.</summary>
        private static Texture2D BuildMetalRoughMask(string dir, string name, Texture metal, Texture rough)
        {
            int size = 0;
            foreach (var t in new[] { metal, rough }) if (t != null) size = Mathf.Max(size, Mathf.Max(t.width, t.height));
            size = Mathf.Clamp(size, 256, 2048);
            var m = Read(metal, size);
            var r = Read(rough, size);
            var px = new Color32[size * size];
            for (int i = 0; i < px.Length; i++)
                px[i] = new Color32(m != null ? m[i].r : (byte)0, 255, 0, r != null ? (byte)(255 - r[i].r) : (byte)90);
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            tex.SetPixels32(px);
            tex.Apply();
            var path = $"{dir}/{name}_Mask.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(path) is TextureImporter ti)
            {
                ti.sRGBTexture = false;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.maxTextureSize = size;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>
        /// Daz eyes have a glossy shell (Cornea / EyeMoisture) over the iris. After HDRP conversion it
        /// turned opaque white (spooky, but not the brief), so swap it for a clear glossy coat.
        /// </summary>
        private static void ClearEyeCovers(GameObject root)
        {
            Material clear = null;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var n = mats[i] != null ? mats[i].name : "";
                    if (n != "Cornea" && n != "EyeMoisture") continue;
                    if (clear == null) clear = ClearCoat();
                    mats[i] = clear;
                    changed = true;
                }
                if (changed) r.sharedMaterials = mats;
            }
        }

        private static Material ClearCoat()
        {
            var path = MaterialDir + "/EyeClearCoat_HDRP.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;
            m = new Material(Shader.Find("HDRP/Lit")) { name = "EyeClearCoat_HDRP" };
            m.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0f));
            m.SetFloat("_SurfaceType", 1f);
            m.SetFloat("_BlendMode", 0f);
            m.SetFloat("_Smoothness", 0.95f);
            m.SetFloat("_Metallic", 0f);
            AssetDatabase.CreateAsset(m, path);
            HDShaderUtils.ResetMaterialKeywords(m);
            return m;
        }

        private static Material ConvertToLit(Material src, string dir)
        {
            var path = $"{dir}/{Sanitize(src.name)}_HDRP.mat";
            var dst = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool fresh = dst == null;
            if (fresh) dst = new Material(Shader.Find("HDRP/Lit"));
            else dst.shader = Shader.Find("HDRP/Lit");
            dst.name = Path.GetFileNameWithoutExtension(path);

            bool specularSetup = src.shader != null && src.shader.name.Contains("Specular");
            bool doubleSided = src.shader != null && src.shader.name.Contains("DoubleSided");

            var albedo = Tex(src, "_MainTex");
            dst.SetTexture("_BaseColorMap", albedo);
            dst.SetColor("_BaseColor", src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white);
            if (albedo != null)
            {
                dst.SetTextureScale("_BaseColorMap", src.GetTextureScale("_MainTex"));
                dst.SetTextureOffset("_BaseColorMap", src.GetTextureOffset("_MainTex"));
            }

            var normal = Tex(src, "_BumpMap");
            dst.SetTexture("_NormalMap", normal);
            if (src.HasProperty("_BumpScale")) dst.SetFloat("_NormalScale", src.GetFloat("_BumpScale"));

            float metallic = specularSetup ? 0f : F(src, "_Metallic", 0f);
            float smooth = F(src, "_Glossiness", 0.5f);
            float glossScale = F(src, "_GlossMapScale", 1f);
            var metalMap = specularSetup ? Tex(src, "_SpecGlossMap") : Tex(src, "_MetallicGlossMap");
            var occlusion = Tex(src, "_OcclusionMap");
            bool smoothFromAlbedo = F(src, "_SmoothnessTextureChannel", 0f) > 0.5f;

            if (metalMap != null || occlusion != null || (smoothFromAlbedo && albedo != null))
            {
                var mask = BuildMaskMap(dir, dst.name, metalMap, occlusion, smoothFromAlbedo ? albedo : null,
                    specularSetup, metallic, metalMap != null || smoothFromAlbedo ? 1f : smooth);
                dst.SetTexture("_MaskMap", mask);
                dst.SetFloat("_MetallicRemapMin", 0f);
                dst.SetFloat("_MetallicRemapMax", 1f);
                dst.SetFloat("_SmoothnessRemapMin", 0f);
                dst.SetFloat("_SmoothnessRemapMax", metalMap != null || smoothFromAlbedo ? glossScale : 1f);
                dst.SetFloat("_AORemapMin", 1f - F(src, "_OcclusionStrength", 1f));
                dst.SetFloat("_AORemapMax", 1f);
            }
            else
            {
                dst.SetTexture("_MaskMap", null);
                dst.SetFloat("_Metallic", metallic);
                dst.SetFloat("_Smoothness", smooth);
            }

            if (src.IsKeywordEnabled("_EMISSION"))
            {
                var e = src.GetColor("_EmissionColor");
                dst.SetTexture("_EmissiveColorMap", Tex(src, "_EmissionMap"));
                dst.SetColor("_EmissiveColorLDR", e);
                dst.SetColor("_EmissiveColor", e.linear);
                dst.SetFloat("_UseEmissiveIntensity", 0f);
            }

            // Standard rendering modes: 0 opaque, 1 cutout, 2 fade, 3 transparent.
            int mode = Mathf.RoundToInt(F(src, "_Mode", 0f));
            bool hairish = src.name.ToLowerInvariant().Contains("hair") || src.name.ToLowerInvariant().Contains("lash")
                           || src.name.ToLowerInvariant().Contains("brow") || src.name.ToLowerInvariant().Contains("beard");
            if (mode == 1 || (mode >= 2 && hairish))
            {
                dst.SetFloat("_SurfaceType", 0f);
                dst.SetFloat("_AlphaCutoffEnable", 1f);
                dst.SetFloat("_AlphaCutoff", mode == 1 ? F(src, "_Cutoff", 0.5f) : 0.35f);
                dst.SetFloat("_DoubleSidedEnable", 1f);
            }
            else if (mode >= 2)
            {
                dst.SetFloat("_SurfaceType", 1f);
                dst.SetFloat("_BlendMode", 0f);
                dst.SetFloat("_AlphaCutoffEnable", 0f);
                dst.SetFloat("_DoubleSidedEnable", 1f);
            }
            else
            {
                dst.SetFloat("_SurfaceType", 0f);
                dst.SetFloat("_AlphaCutoffEnable", 0f);
                dst.SetFloat("_DoubleSidedEnable", doubleSided ? 1f : 0f);
            }
            if (doubleSided) dst.SetFloat("_DoubleSidedEnable", 1f);

            if (fresh) AssetDatabase.CreateAsset(dst, path);
            HDShaderUtils.ResetMaterialKeywords(dst);
            EditorUtility.SetDirty(dst);
            return dst;
        }

        /// <summary>HDRP mask map: R metallic, G occlusion, B detail (unused), A smoothness.</summary>
        private static Texture2D BuildMaskMap(string dir, string name, Texture metalMap, Texture occlusion,
            Texture smoothFromAlbedo, bool specularSetup, float metallicValue, float smoothValue)
        {
            int size = 0;
            foreach (var t in new[] { metalMap, occlusion, smoothFromAlbedo })
                if (t != null) size = Mathf.Max(size, Mathf.Max(t.width, t.height));
            size = Mathf.Clamp(size, 256, 2048);

            var m = Read(metalMap, size);
            var o = Read(occlusion, size);
            var a = Read(smoothFromAlbedo, size);
            var px = new Color32[size * size];
            byte mv = (byte)Mathf.RoundToInt(Mathf.Clamp01(metallicValue) * 255f);
            byte sv = (byte)Mathf.RoundToInt(Mathf.Clamp01(smoothValue) * 255f);
            for (int i = 0; i < px.Length; i++)
            {
                byte metal = m != null && !specularSetup ? m[i].r : mv;
                byte ao = o != null ? o[i].g : (byte)255;
                byte sm = a != null ? a[i].a : m != null ? m[i].a : sv;
                px[i] = new Color32(metal, ao, 0, sm);
            }
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            tex.SetPixels32(px);
            tex.Apply();
            var path = $"{dir}/{name}_Mask.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(path) is TextureImporter ti)
            {
                ti.sRGBTexture = false;
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.maxTextureSize = size;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>Reads any texture's pixels at the given size without touching its import settings.</summary>
        private static Color32[] Read(Texture src, int size)
        {
            if (src == null) return null;
            bool srgb = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(src)) is TextureImporter ti && ti.sRGBTexture;
            var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32,
                srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            var prev = RenderTexture.active;
            Graphics.Blit(src, rt);
            RenderTexture.active = rt;
            var tmp = new Texture2D(size, size, TextureFormat.RGBA32, false, !srgb);
            tmp.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            tmp.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            var px = tmp.GetPixels32();
            Object.DestroyImmediate(tmp);
            return px;
        }

        private static Texture Tex(Material m, string p) => m.HasProperty(p) ? m.GetTexture(p) : null;
        private static float F(Material m, string p, float d) => m.HasProperty(p) ? m.GetFloat(p) : d;

        private static string Sanitize(string s)
        {
            foreach (var ch in Path.GetInvalidFileNameChars()) s = s.Replace(ch, '_');
            return s.Replace(' ', '_');
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
#endif
