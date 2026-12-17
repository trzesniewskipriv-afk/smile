using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SmileStory.EditorTools
{
    /// <summary>Window for SmileTo2DSprites: settings, which characters, render buttons and preview sheets.</summary>
    public class SmileSpriteStudio : EditorWindow
    {
        private Vector2 scroll;
        private readonly List<string> sheets = new List<string>();
        private int sheetIndex;
        private Texture2D sheetTex;
        private string sheetLoaded;

        public static void Open()
        {
            var w = GetWindow<SmileSpriteStudio>("2D Sprite Studio");
            w.minSize = new Vector2(420, 560);
            w.Scan();
        }

        public static void RefreshPreviews()
        {
            foreach (var w in Resources.FindObjectsOfTypeAll<SmileSpriteStudio>()) { w.Scan(); w.Repaint(); }
        }

        private void OnEnable() => Scan();

        private void OnDisable()
        {
            if (sheetTex != null) DestroyImmediate(sheetTex);
        }

        private void Scan()
        {
            sheets.Clear();
            string dir = S2DSettings.PreviewDir;
            if (Directory.Exists(dir))
                sheets.AddRange(Directory.GetFiles(dir, "*_sheet.png").OrderByDescending(File.GetLastWriteTimeUtc));
            sheetIndex = Mathf.Clamp(sheetIndex, 0, Mathf.Max(0, sheets.Count - 1));
            sheetLoaded = null;
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.LabelField("Smile cast  ->  smile2d sprites", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Renders every ticked character from its real 3D model and Mixamo animations into clean, smooth 2D frames " +
                "(transparent background, same size and feet position in every frame). Nothing in your scene changes.\n\n" +
                "Then open smile2d and run  Smile 2D > Build All Chapters.", MessageType.Info);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Output", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.SelectableLabel(S2DSettings.OutDir, EditorStyles.textField, GUILayout.Height(18));
                if (GUILayout.Button("...", GUILayout.Width(28))) { SmileTo2DSprites.ChooseFolder(); Scan(); }
                if (GUILayout.Button("Reset", GUILayout.Width(48))) { S2DSettings.OutDir = S2DSettings.DefaultOutDir; Scan(); }
            }
            if (!Directory.Exists(Path.GetDirectoryName(S2DSettings.OutDir) ?? ""))
                EditorGUILayout.HelpBox("The smile2d project was not found next to this project. Pick the folder smile2d/Assets/Smile2D/Art/Characters.", MessageType.Warning);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Quality", EditorStyles.boldLabel);
            S2DSettings.Ppu = EditorGUILayout.IntSlider(new GUIContent("Pixels per metre", "Alex is 1.8 m: 180 gives ~325 px. Must match nothing else - smile2d reads it."), S2DSettings.Ppu, 100, 320);
            S2DSettings.Supersample = EditorGUILayout.IntSlider(new GUIContent("Anti-aliasing (supersample)", "4 = 16 samples per pixel"), S2DSettings.Supersample, 1, 5);
            S2DSettings.Smoothness = EditorGUILayout.Slider(new GUIContent("Animation smoothness", "1 = ~24 fps for moves; lower = fewer frames"), S2DSettings.Smoothness, 0.5f, 1.5f);
            S2DSettings.Outline = EditorGUILayout.IntSlider(new GUIContent("Dark outline (px)", "0 = none"), S2DSettings.Outline, 0, 5);
            int look = S2DSettings.Toon > 0.5f ? 1 : 0;
            look = EditorGUILayout.Popup("Look", look, new[] { "Soft 3D (painted)", "Toon (cel shaded)" });
            S2DSettings.Toon = look == 1 ? 0.85f : 0f;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Characters", EditorStyles.boldLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("All")) foreach (var j in S2DJobs.All) S2DSettings.SetOn(j, true);
                if (GUILayout.Button("None")) foreach (var j in S2DJobs.All) S2DSettings.SetOn(j, false);
                if (GUILayout.Button("Alex only")) foreach (var j in S2DJobs.All) S2DSettings.SetOn(j, j.Id == "Alex");
            }
            foreach (var group in S2DJobs.All.GroupBy(j => j.Group))
            {
                EditorGUILayout.LabelField(group.Key, EditorStyles.miniBoldLabel);
                foreach (var j in group)
                {
                    bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(j.Prefab) != null;
                    using (new EditorGUI.DisabledScope(!exists))
                    {
                        bool on = EditorGUILayout.ToggleLeft(j.Id + "  (" + j.Anims.Length + " anims, " + j.Note + ")" + (exists ? "" : "  - not in project"),
                            exists && S2DSettings.IsOn(j));
                        if (exists) S2DSettings.SetOn(j, on);
                    }
                }
            }

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Quick look test\n(Alex, 3 anims, few frames)", GUILayout.Height(40)))
                    EditorApplication.delayCall += () => S2DRenderer.Run(S2DJobs.All.Where(j => j.Id == "Alex").ToList(), true);
                GUI.backgroundColor = new Color(0.6f, 1f, 0.6f);
                if (GUILayout.Button("Render ticked characters\n(full quality)", GUILayout.Height(40)))
                    EditorApplication.delayCall += () => S2DRenderer.Run(S2DJobs.All.Where(S2DSettings.IsOn).ToList(), false);
                GUI.backgroundColor = Color.white;
            }
            if (!string.IsNullOrEmpty(S2DRenderer.LastSummary)) EditorGUILayout.LabelField(S2DRenderer.LastSummary, EditorStyles.miniLabel);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Open sprite folder") && Directory.Exists(S2DSettings.OutDir)) EditorUtility.RevealInFinder(S2DSettings.OutDir);
                if (GUILayout.Button("Open previews + log") && Directory.Exists(S2DSettings.PreviewDir)) EditorUtility.RevealInFinder(Path.Combine(S2DSettings.PreviewDir, "render_log.txt"));
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("More animations from Mixamo (optional)", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "mixamo.com (free): pick an animation, Download, Format FBX for Unity, Skin: Without Skin, 30 fps. " +
                "Save into Assets/SmileCharacter/Mixamo/Extra2D. Names that are picked up: Pushing (push crates), Talking (dialogue), " +
                "Victory or Cheering (end of chapter). They are set up automatically on the next render.", MessageType.None);
            if (GUILayout.Button("Create / show the Extra2D folder"))
            {
                if (!AssetDatabase.IsValidFolder(S2DJobs.ExtraDir)) AssetDatabase.CreateFolder("Assets/SmileCharacter/Mixamo", "Extra2D");
                EditorUtility.FocusProjectWindow();
                Selection.activeObject = AssetDatabase.LoadAssetAtPath<Object>(S2DJobs.ExtraDir);
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Preview", EditorStyles.boldLabel);
            if (sheets.Count == 0) EditorGUILayout.LabelField("Nothing rendered yet.", EditorStyles.miniLabel);
            else
            {
                sheetIndex = EditorGUILayout.Popup(sheetIndex, sheets.Select(Path.GetFileNameWithoutExtension).ToArray());
                string path = sheets[Mathf.Clamp(sheetIndex, 0, sheets.Count - 1)];
                if (sheetLoaded != path)
                {
                    if (sheetTex != null) DestroyImmediate(sheetTex);
                    sheetTex = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
                    if (File.Exists(path)) sheetTex.LoadImage(File.ReadAllBytes(path));
                    sheetLoaded = path;
                }
                if (sheetTex != null && sheetTex.width > 2)
                {
                    float wAvail = position.width - 24;
                    float k = Mathf.Min(1f, wAvail / sheetTex.width);
                    var r = GUILayoutUtility.GetRect(sheetTex.width * k, sheetTex.height * k, GUILayout.ExpandWidth(false));
                    GUI.DrawTexture(r, sheetTex, ScaleMode.ScaleToFit);
                }
            }
            EditorGUILayout.EndScrollView();
        }
    }
}
