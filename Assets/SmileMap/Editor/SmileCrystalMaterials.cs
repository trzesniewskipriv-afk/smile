#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Rendering.HighDefinition;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Replaces the Translucent Crystals pack's custom transparent shader (it writes no motion vectors,
    /// so HDRP's TAA leaves smears and streaks behind it) with opaque HDRP/Lit materials:
    /// translucent subsurface look + emissive glow, same colours and textures as the pack.
    /// Only the crystals placed by SmileCaveDressing are switched (per-instance material override);
    /// the pack's own prefabs and materials are untouched.
    /// Menu: Tools > Smile Map > Cave Dressing > Crystals: HDRP Glow Materials / Crystals: Back To Pack Shader.
    /// </summary>
    public static class SmileCrystalMaterials
    {
        const string PackMats = "Assets/SineVFX/TranslucentCrystals/Resources/Materials";
        const string OutDir = "Assets/SmileMap/Materials/Crystals";
        const string Profile = "Assets/SineVFX/TranslucentCrystals/Resources/Materials/New Diffusion Profile 1.asset";

        /// <summary>Emission strength in nits; caves run at a low exposure so this reads as a soft glow.</summary>
        public static float GlowNits = 900f;

        [MenuItem("Tools/Smile Map/Cave Dressing/Crystals: HDRP Glow Materials")]
        public static void ApplyMenu() => Debug.Log(ApplyToDressing());

        [MenuItem("Tools/Smile Map/Cave Dressing/Crystals: Back To Pack Shader")]
        public static void RevertMenu() => Debug.Log(RevertDressing());

        public static Material GetOrCreate(Material pack)
        {
            if (pack == null || !pack.name.StartsWith("TranslucentCrystalv")) return null;
            var id = pack.name.Replace("TranslucentCrystal", "").Replace("Gamma", "");
            var path = $"{OutDir}/SmileCrystal_{id}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m != null) return m;

            if (!AssetDatabase.IsValidFolder(OutDir)) AssetDatabase.CreateFolder("Assets/SmileMap/Materials", "Crystals");
            m = new Material(Shader.Find("HDRP/Lit")) { name = "SmileCrystal_" + id };

            Color t1 = pack.GetColor("_ColorTint1"), t2 = pack.GetColor("_ColorTint2"), e2 = pack.GetColor("_EmissionColor2");
            bool dark = t1.maxColorComponent < 0.05f && t2.maxColorComponent < 0.05f;
            var baseCol = dark ? e2 * 0.35f : Color.Lerp(t1, t2, 0.55f);
            baseCol.a = 1f;
            var glow = dark ? e2 : Color.Lerp(t2, e2, 0.5f);

            m.SetColor("_BaseColor", baseCol);
            m.SetTexture("_NormalMap", pack.GetTexture("_Normal"));
            m.SetFloat("_NormalScale", 1f);
            m.SetFloat("_Metallic", 0f);
            m.SetFloat("_Smoothness", 0.93f);
            // translucent (subsurface transmission) material type
            m.SetFloat("_MaterialID", 5f);
            m.SetFloat("_Thickness", 0.35f);
            m.SetTexture("_ThicknessMap", pack.GetTexture("_TranslucencyMask"));
            m.SetVector("_ThicknessRemap", new Vector4(0.1f, 0.7f, 0, 0));
            // glow
            m.SetTexture("_EmissiveColorMap", pack.GetTexture("_Emission"));
            m.SetFloat("_UseEmissiveIntensity", 1f);
            m.SetFloat("_EmissiveIntensityUnit", 0f);
            m.SetFloat("_EmissiveIntensity", GlowNits);
            m.SetColor("_EmissiveColorLDR", glow);
            m.SetColor("_EmissiveColor", glow.linear * GlowNits);
            m.SetFloat("_EmissiveExposureWeight", 0.6f);
            m.SetFloat("_AlbedoAffectEmissive", 0f);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            AssetDatabase.CreateAsset(m, path);
            var dp = AssetDatabase.LoadAssetAtPath<DiffusionProfileSettings>(Profile);
            if (dp != null) HDMaterial.SetDiffusionProfile(m, dp); // needs the material to be an asset first
            HDShaderUtils.ResetMaterialKeywords(m);
            EditorUtility.SetDirty(m);
            AssetDatabase.SaveAssetIfDirty(m);
            return m;
        }

        /// <summary>Puts the HDRP glow materials on one crystal instance.</summary>
        public static int ApplyTo(GameObject go)
        {
            int n = 0;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    var rep = GetOrCreate(mats[i]);
                    if (rep == null) continue;
                    mats[i] = rep; changed = true;
                }
                if (!changed) continue;
                Undo.RecordObject(r, "Crystal glow materials");
                r.sharedMaterials = mats;
                r.motionVectorGenerationMode = MotionVectorGenerationMode.Object;
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                n++;
            }
            return n;
        }

        static IEnumerable<GameObject> PlacedCrystals()
        {
            var root = GameObject.Find(SmileCaveDressing.RootPath);
            if (root == null) yield break;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.parent != null && t.parent.name == "Crystals") yield return t.gameObject;
        }

        public static string ApplyToDressing()
        {
            int c = 0, r = 0;
            foreach (var go in PlacedCrystals()) { c++; r += ApplyTo(go); }
            if (c > 0) EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return $"Crystal glow materials: {c} crystals, {r} renderers switched to HDRP/Lit (materials in {OutDir}).";
        }

        public static string RevertDressing()
        {
            int c = 0;
            foreach (var go in PlacedCrystals())
            {
                foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                {
                    var so = new SerializedObject(r);
                    PrefabUtility.RevertPropertyOverride(so.FindProperty("m_Materials"), InteractionMode.UserAction);
                    PrefabUtility.RevertPropertyOverride(so.FindProperty("m_MotionVectors"), InteractionMode.UserAction);
                }
                c++;
            }
            if (c > 0) EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            return $"Crystals back on the pack shader: {c}.";
        }
    }
}
#endif
