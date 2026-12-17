using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileShader.EditorTools
{
    // Tools > Smile Shader. Switches HDRP/Lit and HDRP/LayeredLit materials to the Smile shaders, with a backup of
    // every material file first, and restores the HDRP originals from those backups. Only the shader and the render
    // queue are changed; the properties are the same in both shaders, so values and textures stay as they are.
    public static class SmileShaderSetup
    {
        private const string SurfaceShader = "Smile/Surface";
        private const string CharacterShader = "Smile/Character";
        private const string LayeredShader = "Smile/Surface Layered";
        private const string BackupRootName = "smile_Backups";
        private const string BackupPrefix = "materials_before_smileshader_";
        private const string ManifestName = "manifest.json";
        private const string SettingsFolder = "Assets/SmileShader/Resources";
        private const string SettingsPath = SettingsFolder + "/SmileStyleSettings.asset";

        [Serializable]
        public class Entry
        {
            public string guid;
            public string assetPath;
            public string originalShader;
            public string newShader;
            public int renderQueue;
        }

        [Serializable]
        public class Manifest
        {
            public string created;
            public List<Entry> entries = new List<Entry>();
        }

        [MenuItem("Tools/Smile Shader/Dry run report")]
        public static void DryRun()
        {
            List<Entry> plan = BuildPlan(out int excluded);
            Debug.Log(Summary(plan, excluded) + " Nothing was changed.");
        }

        [MenuItem("Tools/Smile Shader/Switch materials to Smile shaders")]
        public static void Switch()
        {
            List<Entry> plan = BuildPlan(out int excluded);
            if (plan.Count == 0)
            {
                Debug.Log("Smile shader switch: no materials to switch.");
                return;
            }

            string backup = WriteBackup(plan);
            int switched = 0;
            foreach (Entry entry in plan)
            {
                Material material = AssetDatabase.LoadAssetAtPath<Material>(entry.assetPath);
                Shader target = Shader.Find(entry.newShader);
                if (material == null || target == null)
                    continue;

                Undo.RecordObject(material, "Smile shader switch");
                material.shader = target;
                material.renderQueue = entry.renderQueue;
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
                switched++;
            }

            Debug.Log(Summary(plan, excluded) + " Switched " + switched + " materials. Backup: " + backup +
                      " (Tools > Smile Shader > Undo restores the HDRP originals.)");
        }

        [MenuItem("Tools/Smile Shader/Undo: back to HDRP originals")]
        public static void RestoreOriginals()
        {
            string root = BackupRoot();
            if (!Directory.Exists(root))
            {
                Debug.LogWarning("Smile shader undo: no backup folder at " + root);
                return;
            }

            // The first backup that mentions a material holds its original shader, so earlier runs are undone too.
            Dictionary<string, Entry> originals = new Dictionary<string, Entry>();
            string[] folders = Directory.GetDirectories(root, BackupPrefix + "*");
            Array.Sort(folders, StringComparer.Ordinal);
            foreach (string folder in folders)
            {
                string manifestPath = Path.Combine(folder, ManifestName);
                if (!File.Exists(manifestPath))
                    continue;
                Manifest manifest = JsonUtility.FromJson<Manifest>(File.ReadAllText(manifestPath));
                foreach (Entry entry in manifest.entries)
                    if (!originals.ContainsKey(entry.guid))
                        originals[entry.guid] = entry;
            }

            int restored = 0;
            foreach (Entry entry in originals.Values)
            {
                string path = AssetDatabase.GUIDToAssetPath(entry.guid);
                if (string.IsNullOrEmpty(path))
                    continue;
                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                Shader original = Shader.Find(entry.originalShader);
                if (material == null || original == null || material.shader == null)
                    continue;
                if (!material.shader.name.StartsWith("Smile/", StringComparison.Ordinal))
                    continue;

                Undo.RecordObject(material, "Smile shader undo");
                material.shader = original;
                material.renderQueue = entry.renderQueue;
                EditorUtility.SetDirty(material);
                AssetDatabase.SaveAssetIfDirty(material);
                restored++;
            }

            Debug.Log("Smile shader undo: restored " + restored + " materials to their HDRP shaders.");
        }

        [MenuItem("Tools/Smile Shader/Create style settings asset")]
        public static void CreateSettingsAsset()
        {
            if (AssetDatabase.LoadAssetAtPath<SmileStyleSettings>(SettingsPath) != null)
            {
                Debug.Log("Smile style settings already exist at " + SettingsPath);
                return;
            }

            if (!AssetDatabase.IsValidFolder(SettingsFolder))
                AssetDatabase.CreateFolder("Assets/SmileShader", "Resources");

            SmileStyleSettings settings = ScriptableObject.CreateInstance<SmileStyleSettings>();
            AssetDatabase.CreateAsset(settings, SettingsPath);

            SerializedObject so = new SerializedObject(settings);
            so.FindProperty("_screenShader").objectReferenceValue = Shader.Find("Hidden/Smile/StyleScreen");
            so.ApplyModifiedPropertiesWithoutUndo();

            AssetDatabase.SaveAssetIfDirty(settings);
            Debug.Log("Created " + SettingsPath + ". Play Mode now runs the SMILE style.");
        }

        private static string Summary(List<Entry> plan, int excluded)
        {
            int surface = 0, character = 0, layered = 0;
            foreach (Entry entry in plan)
            {
                if (entry.newShader == SurfaceShader) surface++;
                else if (entry.newShader == CharacterShader) character++;
                else if (entry.newShader == LayeredShader) layered++;
            }
            return "Smile shader plan: " + surface + " Smile/Surface, " + character + " Smile/Character, " +
                   layered + " Smile/Surface Layered, " + excluded + " left alone (terrain trees and details, FBX-embedded).";
        }

        private static List<Entry> BuildPlan(out int excluded)
        {
            excluded = 0;
            HashSet<string> treePaths = TerrainPrototypeMaterialPaths();
            HashSet<string> characterPaths = SceneCharacterMaterialPaths();

            List<Entry> plan = new List<Entry>();
            string[] guids = AssetDatabase.FindAssets("t:Material", new[] { "Assets" });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                {
                    excluded++;
                    continue;
                }
                if (path.StartsWith("Assets/SmileShader/", StringComparison.Ordinal))
                    continue;

                Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (material == null || material.shader == null)
                    continue;

                string original = material.shader.name;
                string target = null;
                if (original == "HDRP/Lit")
                    target = characterPaths.Contains(path) ? CharacterShader : SurfaceShader;
                else if (original == "HDRP/LayeredLit")
                    target = LayeredShader;
                if (target == null)
                    continue;

                if (treePaths.Contains(path))
                {
                    excluded++;
                    continue;
                }

                plan.Add(new Entry
                {
                    guid = guid,
                    assetPath = path,
                    originalShader = original,
                    newShader = target,
                    renderQueue = material.renderQueue
                });
            }
            return plan;
        }

        // Materials of tree and detail prototypes belong to the foliage work (SmileTreeRenderer), so they stay as they are.
        private static HashSet<string> TerrainPrototypeMaterialPaths()
        {
            HashSet<string> paths = new HashSet<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:TerrainData"))
            {
                TerrainData data = AssetDatabase.LoadAssetAtPath<TerrainData>(AssetDatabase.GUIDToAssetPath(guid));
                if (data == null)
                    continue;
                foreach (TreePrototype tree in data.treePrototypes)
                    AddPrefabMaterials(paths, tree.prefab);
                foreach (DetailPrototype detail in data.detailPrototypes)
                    AddPrefabMaterials(paths, detail.prototype);
            }
            return paths;
        }

        private static void AddPrefabMaterials(HashSet<string> paths, GameObject prefab)
        {
            if (prefab == null)
                return;
            string prefabPath = AssetDatabase.GetAssetPath(prefab);
            if (string.IsNullOrEmpty(prefabPath))
                return;
            foreach (string dependency in AssetDatabase.GetDependencies(prefabPath, true))
                if (dependency.EndsWith(".mat", StringComparison.OrdinalIgnoreCase))
                    paths.Add(dependency);
        }

        // Characters get the rim glow: materials that only skinned meshes use in the open scene.
        private static HashSet<string> SceneCharacterMaterialPaths()
        {
            HashSet<string> skinned = new HashSet<string>();
            HashSet<string> plain = new HashSet<string>();
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>(true))
                {
                    bool isSkinned = renderer is SkinnedMeshRenderer;
                    foreach (Material material in renderer.sharedMaterials)
                    {
                        if (material == null)
                            continue;
                        string path = AssetDatabase.GetAssetPath(material);
                        if (string.IsNullOrEmpty(path))
                            continue;
                        if (isSkinned)
                            skinned.Add(path);
                        else
                            plain.Add(path);
                    }
                }
            }
            skinned.ExceptWith(plain);
            return skinned;
        }

        private static string BackupRoot()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return Path.GetFullPath(Path.Combine(projectRoot, "..", BackupRootName));
        }

        // Copies every material file (untouched) and writes the manifest before anything changes.
        private static string WriteBackup(List<Entry> plan)
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string folder = Path.Combine(BackupRoot(), BackupPrefix + stamp);
            Directory.CreateDirectory(folder);

            foreach (Entry entry in plan)
            {
                string source = Path.Combine(projectRoot, entry.assetPath.Replace('/', Path.DirectorySeparatorChar));
                File.Copy(source, Path.Combine(folder, entry.guid + ".mat"), true);
            }

            Manifest manifest = new Manifest { created = stamp, entries = plan };
            File.WriteAllText(Path.Combine(folder, ManifestName), JsonUtility.ToJson(manifest, true));
            return folder;
        }
    }
}
