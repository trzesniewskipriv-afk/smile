// Converts Built-in / URP / broken materials to HDRP/Lit IN PLACE (the material asset keeps its GUID, so every
// prefab using it is fixed at once). Reads the old values from the material's saved properties, so it also works
// when the old shader is missing (URP shaders in this HDRP project show up as the pink error shader).
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace SmileFarm.EditorTools
{
    public static class CyberfarmMaterials
    {
        static readonly string[] HdrpModes = { "GBuffer", "Forward", "ForwardOnly" };

        public static bool HdrpReady(Shader s)
        {
            if (s == null || !s.isSupported || s.name == "Hidden/InternalErrorShader") return false;
            for (int i = 0; i < s.passCount; i++)
                if (HdrpModes.Contains(s.FindPassTagValue(i, new ShaderTagId("LightMode")).name)) return true;
            return false;
        }

        class Saved
        {
            public readonly Dictionary<string, (Texture tex, Vector2 scale, Vector2 offset)> tex = new Dictionary<string, (Texture, Vector2, Vector2)>();
            public readonly Dictionary<string, float> floats = new Dictionary<string, float>();
            public readonly Dictionary<string, Color> colors = new Dictionary<string, Color>();
            public readonly HashSet<string> keywords = new HashSet<string>();
            public Texture T(params string[] names) { foreach (var n in names) if (tex.TryGetValue(n, out var v) && v.tex) return v.tex; return null; }
            public string TName(params string[] names) { foreach (var n in names) if (tex.TryGetValue(n, out var v) && v.tex) return n; return null; }
            public float F(string n, float d) => floats.TryGetValue(n, out var v) ? v : d;
            public Color C(string n, Color d) => colors.TryGetValue(n, out var v) ? v : d;
            public bool Has(string n) => floats.ContainsKey(n) || colors.ContainsKey(n) || tex.ContainsKey(n);
        }

        static Saved Read(Material m)
        {
            var s = new Saved();
            var so = new SerializedObject(m);
            var texEnvs = so.FindProperty("m_SavedProperties.m_TexEnvs");
            if (texEnvs != null)
                for (int i = 0; i < texEnvs.arraySize; i++)
                {
                    var el = texEnvs.GetArrayElementAtIndex(i);
                    var name = el.FindPropertyRelative("first");
                    var second = el.FindPropertyRelative("second");
                    if (name == null || second == null) continue;
                    var tp = second.FindPropertyRelative("m_Texture");
                    var sc = second.FindPropertyRelative("m_Scale");
                    var of = second.FindPropertyRelative("m_Offset");
                    s.tex[name.stringValue] = (tp != null ? tp.objectReferenceValue as Texture : null, sc != null ? sc.vector2Value : Vector2.one, of != null ? of.vector2Value : Vector2.zero);
                }
            var floats = so.FindProperty("m_SavedProperties.m_Floats");
            if (floats != null)
                for (int i = 0; i < floats.arraySize; i++)
                {
                    var el = floats.GetArrayElementAtIndex(i);
                    var name = el.FindPropertyRelative("first"); var v = el.FindPropertyRelative("second");
                    if (name != null && v != null) s.floats[name.stringValue] = v.floatValue;
                }
            var colors = so.FindProperty("m_SavedProperties.m_Colors");
            if (colors != null)
                for (int i = 0; i < colors.arraySize; i++)
                {
                    var el = colors.GetArrayElementAtIndex(i);
                    var name = el.FindPropertyRelative("first"); var v = el.FindPropertyRelative("second");
                    if (name != null && v != null) s.colors[name.stringValue] = v.colorValue;
                }
            foreach (var kwProp in new[] { "m_ValidKeywords", "m_InvalidKeywords" })
            {
                var kw = so.FindProperty(kwProp);
                if (kw != null && kw.isArray) for (int i = 0; i < kw.arraySize; i++) s.keywords.Add(kw.GetArrayElementAtIndex(i).stringValue);
            }
            var old = so.FindProperty("m_ShaderKeywords");
            if (old != null && old.propertyType == SerializedPropertyType.String)
                foreach (var k in old.stringValue.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) s.keywords.Add(k);
            return s;
        }

        static TextureImporter ImporterOf(Texture t) => t == null ? null : AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)) as TextureImporter;

        static bool LooksNormal(Texture t)
        {
            if (!t) return false;
            var ti = ImporterOf(t);
            if (ti != null && ti.textureType == TextureImporterType.NormalMap) return true;
            var n = t.name.ToLowerInvariant();
            return n.Contains("normal") || n.EndsWith("_n") || n.EndsWith("_nrm") || n.Contains("_nor") || n.Contains("bump");
        }

        static readonly string[] BaseNames = { "_BaseColorMap", "_BaseMap", "_MainTex", "_Albedo", "_AlbedoMap", "_AlbedoTexture", "_Diffuse", "_DiffuseMap", "_ColorMap", "_BaseTexture", "_MainTexture", "_Texture", "_Tex" };
        static readonly string[] NormalNames = { "_NormalMap", "_BumpMap", "_Normal", "_NormalTex", "_NormalTexture", "_MainNormal" };
        static readonly string[] MetalNames = { "_MetallicGlossMap", "_MetallicSmoothness", "_MetallicMap", "_MetalicMap", "_Metallic_Smoothness" };
        static readonly string[] EmisNames = { "_EmissionMap", "_EmissiveColorMap", "_EmissiveMap", "_Emission", "_EmissionTex" };

        /// <summary>Converts one material to HDRP if it does not render in HDRP. Returns a one-line description, or null when nothing was done.</summary>
        public static string ConvertIfNeeded(Material m)
        {
            if (!m || HdrpReady(m.shader)) return null;
            string sn0 = m.shader ? m.shader.name : "";
            if (sn0.StartsWith("Skybox") || (sn0.StartsWith("Hidden/") && sn0 != "Hidden/InternalErrorShader") || sn0.StartsWith("UI/") || sn0.StartsWith("Sprites/") || sn0.StartsWith("TextMeshPro")) return null;
            string path = AssetDatabase.GetAssetPath(m);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase)) return null;   // embedded (read-only) materials
            var s = Read(m);
            string oldShader = m.shader ? m.shader.name : "missing";
            string lname = (m.name + " " + oldShader).ToLowerInvariant();
            bool particle = lname.Contains("particle") || lname.Contains("additive") || lname.Contains("smoke") || lname.Contains("spark") || lname.Contains("flare") || lname.Contains("glow");
            bool unlit = oldShader.ToLowerInvariant().Contains("unlit") && !particle;

            // ---- gather
            string baseProp = s.TName(BaseNames);
            if (baseProp == null)
                baseProp = s.tex.Where(kv => kv.Value.tex && !LooksNormal(kv.Value.tex))
                    .Select(kv => kv.Key)
                    .FirstOrDefault(n => { var x = n.ToLowerInvariant(); return (x.Contains("albedo") || x.Contains("base") || x.Contains("diff") || x.Contains("color") || x.Contains("main")) && !x.Contains("mask") && !x.Contains("emis") && !x.Contains("detail"); });
            Texture baseTex = baseProp != null ? s.tex[baseProp].tex : null;
            Vector2 baseScale = baseProp != null ? s.tex[baseProp].scale : Vector2.one;
            Vector2 baseOffset = baseProp != null ? s.tex[baseProp].offset : Vector2.zero;
            Color baseCol = s.C("_BaseColor", s.C("_Color", s.C("_TintColor", s.C("_MainColor", Color.white))));
            Texture nrm = s.T(NormalNames);
            if (nrm && !LooksNormal(nrm) && s.TName(NormalNames) != "_NormalMap" && s.TName(NormalNames) != "_BumpMap") nrm = null;
            float bumpScale = s.F("_BumpScale", s.F("_NormalScale", 1f));
            Texture metal = s.T(MetalNames);
            float metallic = s.F("_Metallic", 0f);
            float smooth = s.F("_Smoothness", s.F("_Glossiness", 0.4f));
            float glossScale = s.F("_GlossMapScale", s.F("_Smoothness", 1f));
            Texture emis = s.T(EmisNames);
            Color emisCol = s.C("_EmissionColor", s.C("_EmissiveColor", Color.black));
            bool emissive = (s.keywords.Contains("_EMISSION") || emis) && emisCol.maxColorComponent > 0.01f;
            float mode = s.F("_Mode", 0f);                       // built-in Standard: 1 cutout, 2 fade, 3 transparent
            bool cutout = mode == 1f || s.F("_AlphaClip", 0f) > 0.5f || s.keywords.Contains("_ALPHATEST_ON");
            bool transparent = mode >= 2f || s.F("_Surface", 0f) > 0.5f || s.keywords.Contains("_SURFACE_TYPE_TRANSPARENT") || s.keywords.Contains("_ALPHABLEND_ON");
            float cut = s.F("_Cutoff", s.F("_AlphaCutoff", 0.5f));

            Undo.RecordObject(m, "Cyberfarm HDRP convert");
            if (particle || unlit)
            {
                var sh = Shader.Find("HDRP/Unlit");
                if (!sh) return null;
                m.shader = sh;
                if (baseTex) { m.SetTexture("_UnlitColorMap", baseTex); m.SetTextureScale("_UnlitColorMap", baseScale); m.SetTextureOffset("_UnlitColorMap", baseOffset); }
                var c = baseCol; if (particle) c *= 2f;
                m.SetColor("_UnlitColor", c);
                if (particle)
                {
                    HDMaterial.SetSurfaceType(m, true);
                    if (m.HasProperty("_BlendMode")) m.SetFloat("_BlendMode", lname.Contains("additive") || lname.Contains("glow") || lname.Contains("spark") || lname.Contains("flare") ? 1f : 0f);
                    if (m.HasProperty("_DoubleSidedEnable")) m.SetFloat("_DoubleSidedEnable", 1f);
                }
                else if (cutout) { m.SetFloat("_AlphaCutoffEnable", 1f); m.SetFloat("_AlphaCutoff", cut); }
                if (m.HasProperty("_EmissiveExposureWeight")) m.SetFloat("_EmissiveExposureWeight", 0f);
            }
            else
            {
                var sh = Shader.Find("HDRP/Lit");
                if (!sh) return null;
                m.shader = sh;
                if (baseTex) { m.SetTexture("_BaseColorMap", baseTex); m.SetTextureScale("_BaseColorMap", baseScale); m.SetTextureOffset("_BaseColorMap", baseOffset); }
                else m.SetTexture("_BaseColorMap", null);
                baseCol.a = transparent ? baseCol.a : 1f;
                m.SetColor("_BaseColor", baseCol);
                if (nrm)
                {
                    var ti = ImporterOf(nrm);
                    if (ti != null && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; ti.SaveAndReimport(); }
                    m.SetTexture("_NormalMap", nrm);
                    m.SetFloat("_NormalScale", Mathf.Clamp(bumpScale, 0f, 2f));
                }
                if (metal)
                {
                    m.SetTexture("_MaskMap", metal);
                    m.SetFloat("_MetallicRemapMin", 0f); m.SetFloat("_MetallicRemapMax", 1f);
                    m.SetFloat("_SmoothnessRemapMin", 0f); m.SetFloat("_SmoothnessRemapMax", Mathf.Clamp01(glossScale));
                    m.SetFloat("_AORemapMin", 1f); m.SetFloat("_AORemapMax", 1f);   // the G channel of a metallic map is not AO
                }
                else
                {
                    m.SetTexture("_MaskMap", null);
                    m.SetFloat("_Metallic", Mathf.Clamp01(metallic));
                    m.SetFloat("_Smoothness", Mathf.Clamp(smooth, 0f, 0.95f));
                }
                if (emissive)
                {
                    m.SetTexture("_EmissiveColorMap", emis);
                    m.SetFloat("_UseEmissiveIntensity", 0f);
                    m.SetColor("_EmissiveColor", emisCol);
                    m.SetFloat("_EmissiveExposureWeight", 0f);   // keep the built-in look: glows show up in daylight too
                }
                else { m.SetTexture("_EmissiveColorMap", null); m.SetColor("_EmissiveColor", Color.black); }
                if (transparent) { HDMaterial.SetSurfaceType(m, true); m.SetFloat("_BlendMode", 0f); }
                else HDMaterial.SetSurfaceType(m, false);
                if (cutout)
                {
                    m.SetFloat("_AlphaCutoffEnable", 1f); m.SetFloat("_AlphaCutoff", Mathf.Clamp(cut, 0.1f, 0.9f));
                    m.SetFloat("_DoubleSidedEnable", 1f);
                }
            }
            try { HDMaterial.ValidateMaterial(m); } catch (Exception e) { Debug.LogWarning($"[Cyberfarm] ValidateMaterial {m.name}: {e.Message}"); }
            EditorUtility.SetDirty(m);
            return $"{path}: {oldShader} -> {m.shader.name}{(baseTex ? "" : " (no base texture)")}{(nrm ? " +normal" : "")}{(metal ? " +mask" : "")}{(emissive ? " +emissive" : "")}{(cutout ? " cutout" : "")}{(transparent ? " transparent" : "")}";
        }

        /// <summary>Converts every material under the folders. Returns the log lines.</summary>
        public static List<string> ConvertFolders(IEnumerable<string> folders)
        {
            var log = new List<string>();
            var list = folders.Where(AssetDatabase.IsValidFolder).Distinct().ToArray();
            if (list.Length == 0) return log;
            var guids = AssetDatabase.FindAssets("t:Material", list);
            for (int i = 0; i < guids.Length; i++)
            {
                if (i % 25 == 0) EditorUtility.DisplayProgressBar("Cyberfarm", "HDRP materials", i / (float)guids.Length);
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guids[i]));
                try { var r = ConvertIfNeeded(m); if (r != null) log.Add("  mat " + r); }
                catch (Exception e) { log.Add("  !! mat " + AssetDatabase.GUIDToAssetPath(guids[i]) + ": " + e.Message); }
            }
            AssetDatabase.SaveAssets();
            EditorUtility.ClearProgressBar();
            return log;
        }

        /// <summary>A shared emissive "neon" material (HDRP/Lit, black base, glow independent of exposure).</summary>
        public static Material Neon(Color glow, string folder = "Assets/SmileFarm/Materials")
        {
            EnsureFolder(folder);
            string name = $"SF_Neon_{(int)(glow.r * 100)}_{(int)(glow.g * 100)}_{(int)(glow.b * 100)}";
            string path = $"{folder}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m) return m;
            m = new Material(Shader.Find("HDRP/Lit")) { name = name };
            m.SetColor("_BaseColor", new Color(0.02f, 0.02f, 0.02f, 1f));
            m.SetFloat("_Smoothness", 0.7f);
            m.SetFloat("_UseEmissiveIntensity", 0f);
            m.SetColor("_EmissiveColor", glow);
            m.SetFloat("_EmissiveExposureWeight", 0f);
            HDMaterial.ValidateMaterial(m);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        /// <summary>A plain HDRP/Lit material (metal, rubber, painted panels...).</summary>
        public static Material Plain(string name, Color baseColor, float metallic, float smoothness, string folder = "Assets/SmileFarm/Materials")
        {
            EnsureFolder(folder);
            string path = $"{folder}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m) return m;
            m = new Material(Shader.Find("HDRP/Lit")) { name = name };
            m.SetColor("_BaseColor", baseColor);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smoothness);
            HDMaterial.ValidateMaterial(m);
            AssetDatabase.CreateAsset(m, path);
            return m;
        }

        public static void EnsureFolder(string path)
        {
            path = path.TrimEnd('/');
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
