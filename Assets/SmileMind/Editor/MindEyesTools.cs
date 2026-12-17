#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using SmileFarm;

namespace SmileMind.EditorTools
{
    /// <summary>
    /// Editor side of the robots' eye screens (Tools > Smile Mind > Eye screens):
    /// - measures where the screen goes on each robot model and stores it in Resources/SmileMindEyeMounts.asset. This also
    ///   runs by itself when you press Play and a model has no entry yet (or the placement code got a new version);
    /// - checks every robot for a screen that is hidden inside the body;
    /// - takes a photo sheet of the robots (front and close-up) into SmileReports/eyes.
    /// Outside Play mode the check and the photos use throw-away preview screens; nothing is saved into the scene.
    /// </summary>
    [InitializeOnLoad]
    public static class MindEyesTools
    {
        const string ResourcesFolder = "Assets/SmileMind/Resources";
        const string AssetPath = ResourcesFolder + "/" + MindEyeMounts.ResourceName + ".asset";

        static MindEyesTools()
        {
            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorApplication.playModeStateChanged += OnPlayMode;
        }

        static void OnPlayMode(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.ExitingEditMode) return;
            try { MeasureMissing(false); }
            catch (System.Exception e)
            {
                Debug.LogWarning("SmileMind eye screens: could not measure the robots before Play (" + e.Message + "). They measure themselves in the game instead.");
            }
        }

        // ------------------------------------------------------------------ menu
        static void MenuMeasure() => Debug.Log(MeasureMissing(true));

        static void MenuCheck() => Debug.Log(Check());

        static void MenuPhotos() => Debug.Log(PhotoSheet("check"));

        // ------------------------------------------------------------------ robots in the scene
        struct Bot { public Transform robot, model; }

        static List<Bot> Robots(bool onePerModel)
        {
            var list = new List<Bot>();
            var seen = new HashSet<string>();
            MindRobot[] minds = Object.FindObjectsByType<MindRobot>(FindObjectsInactive.Exclude);
            System.Array.Sort(minds, (a, b) => string.CompareOrdinal(a.name, b.name));
            foreach (MindRobot mind in minds)
            {
                Transform model = ModelOf(mind.transform);
                if (!model) continue;
                if (onePerModel && !seen.Add(model.name)) continue;
                list.Add(new Bot { robot = mind.transform, model = model });
            }
            if (onePerModel) list.Sort((a, b) => string.CompareOrdinal(a.model.name, b.model.name));
            return list;
        }

        static Transform ModelOf(Transform robot)
        {
            var body = robot.GetComponent<SFLostRobot>();
            if (body && body.model) return body.model;
            return robot.childCount > 0 ? robot.GetChild(0) : null;
        }

        static Transform ScreenOf(Transform robot)
        {
            foreach (Transform t in robot.GetComponentsInChildren<Transform>(true))
                if (t.name == "MindEyes") return t;
            return null;
        }

        // ------------------------------------------------------------------ measuring
        static MindEyeMounts LoadOrCreate()
        {
            var mounts = AssetDatabase.LoadAssetAtPath<MindEyeMounts>(AssetPath);
            if (mounts) return mounts;
            if (!AssetDatabase.IsValidFolder(ResourcesFolder)) AssetDatabase.CreateFolder("Assets/SmileMind", "Resources");
            mounts = ScriptableObject.CreateInstance<MindEyeMounts>();
            AssetDatabase.CreateAsset(mounts, AssetPath);
            return mounts;
        }

        /// <summary>
        /// Measures every robot model in the open scene that has no mount yet (all of them when <paramref name="all"/> is
        /// set or the code's MountVersion changed) and saves the asset. Outside Play mode only: that is when Unity lets
        /// us read which bone moves which part of a mesh.
        /// </summary>
        public static string MeasureMissing(bool all)
        {
            if (Application.isPlaying) return "Stop Play mode first: robots are measured in their resting pose.";
            MindEyeMounts mounts = LoadOrCreate();
            bool changed = false;
            if (all || mounts.Version != MindEyes.MountVersion) { mounts.Clear(MindEyes.MountVersion); changed = true; }
            var sb = new StringBuilder();
            foreach (Bot bot in Robots(true))
            {
                if (mounts.TryGet(bot.model.name, out _)) continue;
                List<Saved> pose = Pose(bot);
                bool ok;
                MindEyeMounts.Mount m;
                try { ok = MindEyes.Measure(bot.robot.gameObject, bot.model, out m); }
                finally { Restore(pose); }
                if (!ok) { sb.AppendLine("  " + bot.model.name + ": no visible mesh, skipped"); continue; }
                mounts.Set(m);
                changed = true;
                sb.AppendLine("  " + Describe(m) + (pose != null ? " (measured in its moving pose)" : ""));
            }
            if (changed)
            {
                EditorUtility.SetDirty(mounts);
                AssetDatabase.SaveAssetIfDirty(mounts);
            }
            return sb.Length == 0 ? "Eye screens: every robot model is already measured." : "Eye screens measured:\n" + sb;
        }

        /// <summary>Measures one model again with hand-picked wishes (height 0..1, width fraction, sideways shift) and saves it.</summary>
        public static string Tune(string modelName, float height, float size, float x, string anchor = null)
        {
            if (Application.isPlaying) return "Stop Play mode first.";
            MindEyeMounts mounts = LoadOrCreate();
            foreach (Bot bot in Robots(true))
            {
                if (bot.model.name != modelName) continue;
                List<Saved> pose = Pose(bot);
                bool ok;
                MindEyeMounts.Mount m;
                try { ok = MindEyes.Measure(bot.robot.gameObject, bot.model, height, size, x, anchor, MindEyes.Placement(bot.robot.name).bare, out m); }
                finally { Restore(pose); }
                if (!ok) return modelName + ": no visible mesh";
                mounts.Set(m);
                EditorUtility.SetDirty(mounts);
                AssetDatabase.SaveAssetIfDirty(mounts);
                return Describe(m);
            }
            return "No robot with the model '" + modelName + "' in the open scene.";
        }

        static string Describe(in MindEyeMounts.Mount m)
        {
            if (m.bare)
                return m.model + ": bare eyes " + (m.height * 100f).ToString("F1") + " cm, " + ((m.eyeR - m.eyeL).magnitude * 100f).ToString("F1") + " cm apart, on '"
                    + (string.IsNullOrEmpty(m.anchorPath) ? "(model)" : m.anchorPath) + "'" + (m.onBody ? "" : "  << NOT ON THE BODY (bounding box)");
            return m.model + ": " + (m.width * 100f).ToString("F0") + " x " + (m.height * 100f).ToString("F0") + " cm, casing " + (m.depth * 100f).ToString("F0")
                + " cm deep, on '" + (string.IsNullOrEmpty(m.anchorPath) ? "(model)" : m.anchorPath) + "'" + (m.onBody ? "" : "  << NOT ON THE BODY (bounding box)");
        }

        // ------------------------------------------------------------------ throw-away previews (outside Play mode)
        static readonly List<List<Saved>> s_posed = new List<List<Saved>>();

        static void BuildPreviews(List<Bot> bots, List<GameObject> made)
        {
            if (Application.isPlaying) return;   // in Play mode the robots carry their real screens
            MindEyeMounts mounts = AssetDatabase.LoadAssetAtPath<MindEyeMounts>(AssetPath);
            int n = 0;
            foreach (Bot bot in bots)
            {
                n++;
                if (ScreenOf(bot.robot)) continue;
                List<Saved> pose = Pose(bot);   // shown the way it was measured; put back in DestroyPreviews
                if (pose != null) s_posed.Add(pose);
                MindEyeMounts.Mount m = default;
                bool have = mounts && mounts.TryGet(bot.model.name, out m);
                if (!have) have = MindEyes.Measure(bot.robot.gameObject, bot.model, out m);
                if (have && MindEyes.BuildScreen(bot.model, m, n % 6, HideFlags.HideAndDontSave, out MindEyes.Built built)) made.Add(built.root.gameObject);
            }
        }

        static void DestroyPreviews(List<GameObject> made)
        {
            foreach (GameObject go in made) if (go) Object.DestroyImmediate(go);
            made.Clear();
            foreach (List<Saved> pose in s_posed) Restore(pose);
            s_posed.Clear();
        }

        // ------------------------------------------------------------------ measuring pose
        struct Saved { public Transform t; public Vector3 p; public Quaternion r; public Vector3 s; }

        /// <summary>
        /// Puts the robot into the pose its table row asks for (a moment of the clip whose name contains that word) and
        /// returns what is needed to put every bone back. Null when the row asks for the resting pose, in Play mode, or
        /// when there is no such clip. The scene is not saved in between and is left exactly as it was.
        /// </summary>
        static List<Saved> Pose(Bot bot)
        {
            string word = MindEyes.Placement(bot.robot.name).pose;
            if (string.IsNullOrEmpty(word) || Application.isPlaying) return null;
            float at = 0.25f;   // "Walk@0.7" = 70% into the clip
            int cut = word.IndexOf('@');
            if (cut >= 0)
            {
                float.TryParse(word.Substring(cut + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out at);
                word = word.Substring(0, cut);
            }
            Animator anim = bot.robot.GetComponentInChildren<Animator>();
            if (!anim || !anim.runtimeAnimatorController) return null;
            AnimationClip clip = null;
            foreach (AnimationClip c in anim.runtimeAnimatorController.animationClips)
                if (c && c.name.IndexOf(word, System.StringComparison.OrdinalIgnoreCase) >= 0) { clip = c; break; }
            if (!clip) return null;

            var saved = new List<Saved>();
            foreach (Transform t in anim.GetComponentsInChildren<Transform>(true))
                saved.Add(new Saved { t = t, p = t.localPosition, r = t.localRotation, s = t.localScale });
            clip.SampleAnimation(anim.gameObject, clip.length * Mathf.Clamp01(at));
            // the game plays it without root motion: the model itself stays where it stands
            anim.transform.localPosition = saved[0].p;
            anim.transform.localRotation = saved[0].r;
            anim.transform.localScale = saved[0].s;
            return saved;
        }

        static void Restore(List<Saved> saved)
        {
            if (saved == null) return;
            foreach (Saved s in saved)
            {
                if (!s.t) continue;
                s.t.localPosition = s.p;
                s.t.localRotation = s.r;
                s.t.localScale = s.s;
            }
        }

        // ------------------------------------------------------------------ check
        /// <summary>
        /// For every robot: is any part of the body in front of its screen? Looks at the body from straight in front of
        /// the screen at 15 points (corners, edges, both eyes) in the pose the robot has right now.
        /// </summary>
        public static string Check()
        {
            List<Bot> bots = Robots(false);
            var made = new List<GameObject>();
            var sb = new StringBuilder();
            int good = 0, bad = 0, none = 0;
            try
            {
                BuildPreviews(bots, made);
                foreach (Bot bot in bots)
                {
                    Transform screen = ScreenOf(bot.robot);
                    if (!screen) { none++; sb.AppendLine("  " + bot.robot.name + ": NO SCREEN"); continue; }
                    Transform glass = screen.Find("Screen");
                    if (!glass)
                    {
                        string bad1 = CheckBare(bot, screen);
                        if (bad1 == null) good++; else { bad++; sb.AppendLine("  " + bot.robot.name + ": " + bad1); }
                        continue;
                    }
                    Vector3 size = glass ? glass.localScale : new Vector3(0.2f, 0.12f, 1f);
                    float front = glass ? glass.localPosition.z : 0.015f;
                    float k = Mathf.Abs(screen.lossyScale.x);
                    int hidden = 0, total = 0;
                    float worst = 0f, gap = float.NaN;
                    using (var probe = new MindBodyProbe(bot.robot.gameObject, screen.position, screen.rotation))
                    {
                        for (int iy = -1; iy <= 1; iy++)
                            for (int ix = -2; ix <= 2; ix++)
                            {
                                total++;
                                if (!probe.Cast(ix * 0.25f * size.x * k, iy * 0.5f * size.y * k, out float z)) continue;
                                if (ix == 0 && iy == 0) gap = front * k - z;
                                if (z > front * k + 0.002f) { hidden++; worst = Mathf.Max(worst, z - front * k); }
                            }
                    }
                    bool tilted = Vector3.Angle(screen.forward, bot.robot.forward) > 50f;   // a head that turns to look around is fine; one that faces sideways for good is not
                    if (hidden == 0 && !tilted) good++; else bad++;
                    if (hidden > 0 || tilted || float.IsNaN(gap) || gap > 0.25f)
                        sb.AppendLine("  " + bot.robot.name + ": " + (hidden > 0 ? hidden + " of " + total + " points hidden, up to " + (worst * 100f).ToString("F0") + " cm deep" : "nothing in front")
                            + (tilted ? ", turned " + Vector3.Angle(screen.forward, bot.robot.forward).ToString("F0") + " deg away from the front" : "")
                            + (float.IsNaN(gap) ? ", no body behind the middle" : gap > 0.25f ? ", body is " + (gap * 100f).ToString("F0") + " cm behind the glass" : ""));
                }
            }
            finally { DestroyPreviews(made); }
            return "Eye screens: " + good + " clear, " + bad + " with something in front, " + none + " missing (of " + bots.Count + ")"
                + (Application.isPlaying ? "" : " [previews, resting pose]") + (sb.Length > 0 ? "\n" + sb : "");
        }

        /// <summary>Bare eyes: is any of the surface in front of an eye, or does an eye float off the face? Null = fine.</summary>
        static string CheckBare(Bot bot, Transform screen)
        {
            var problems = new StringBuilder();
            using (var probe = new MindBodyProbe(bot.robot.gameObject, screen.position, screen.rotation))
            {
                Quaternion inv = Quaternion.Inverse(screen.rotation);
                foreach (string n in new[] { "EyeL", "EyeR" })
                {
                    Transform eye = screen.Find(n);
                    if (!eye) { problems.Append(n + " missing; "); continue; }
                    float sizeM = eye.lossyScale.x;
                    int hidden = 0;
                    float worst = 0f, gap = float.NaN;
                    for (int j = -1; j <= 1; j++)
                        for (int i = -1; i <= 1; i++)
                        {
                            Vector3 p = inv * (eye.TransformPoint(new Vector3(i * 0.4f, j * 0.4f, 0f)) - screen.position);
                            if (!probe.Cast(p.x, p.y, out float z)) continue;
                            if (i == 0 && j == 0) gap = p.z - z;
                            if (z > p.z + 0.001f) { hidden++; worst = Mathf.Max(worst, z - p.z); }
                        }
                    if (hidden > 0) problems.Append(n + ": " + hidden + " of 9 points under the surface, up to " + (worst * 1000f).ToString("F0") + " mm; ");
                    if (float.IsNaN(gap)) problems.Append(n + ": no surface behind it; ");
                    else if (gap > Mathf.Max(0.006f, sizeM * 0.35f)) problems.Append(n + ": floats " + (gap * 1000f).ToString("F0") + " mm off the surface; ");
                }
            }
            if (Vector3.Angle(screen.forward, bot.robot.forward) > 50f) problems.Append("turned " + Vector3.Angle(screen.forward, bot.robot.forward).ToString("F0") + " deg away from the front; ");
            return problems.Length == 0 ? null : problems.ToString();
        }

        // ------------------------------------------------------------------ photos
        /// <summary>
        /// Photographs the robots (one per model, or every robot) from the front and close up, and writes two sheets
        /// into SmileReports/eyes: sheet_&lt;tag&gt;_front.jpg and sheet_&lt;tag&gt;_close.jpg.
        /// </summary>
        public static string PhotoSheet(string tag, bool everyRobot = false, int cell = 320, int cols = 5)
        {
            List<Bot> bots = Robots(!everyRobot);
            if (bots.Count == 0) return "No robots with a mind in the open scene.";
            cols = Mathf.Clamp(cols, 1, bots.Count);
            int rows = (bots.Count + cols - 1) / cols;
            string dir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "SmileReports", "eyes");
            Directory.CreateDirectory(dir);
            var made = new List<GameObject>();
            var sb = new StringBuilder();
            string[] views = { "front", "close" };
            try
            {
                BuildPreviews(bots, made);
                for (int view = 0; view < views.Length; view++)
                {
                    var atlas = new Texture2D(cell * cols, cell * rows, TextureFormat.RGB24, false);
                    atlas.SetPixels32(new Color32[cell * cols * cell * rows]);
                    for (int i = 0; i < bots.Count; i++)
                        atlas.SetPixels32((i % cols) * cell, (rows - 1 - i / cols) * cell, cell, cell, Shoot(bots[i].robot, view, cell));
                    atlas.Apply();
                    string path = Path.Combine(dir, "sheet_" + tag + "_" + views[view] + ".jpg");
                    File.WriteAllBytes(path, atlas.EncodeToJPG(85));
                    Object.DestroyImmediate(atlas);
                    sb.AppendLine(path);
                }
            }
            finally { DestroyPreviews(made); }
            sb.Append("Order, left to right, top to bottom: ");
            for (int i = 0; i < bots.Count; i++) sb.Append(i + 1).Append(") ").Append(bots[i].robot.name).Append("  ");
            return sb.ToString();
        }

        static Color32[] Shoot(Transform robot, int view, int cell)
        {
            Bounds b = default;
            bool any = false;
            foreach (Renderer r in robot.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                if (any) b.Encapsulate(r.bounds); else { b = r.bounds; any = true; }
            }
            if (!any) b = new Bounds(robot.position, Vector3.one);
            Vector3 centre = b.center;
            float radius = Mathf.Max(0.2f, b.extents.magnitude * 0.8f);
            Transform screen = ScreenOf(robot);
            if (view == 1 && screen)
            {
                Transform glass = screen.Find("Screen");
                centre = screen.position;
                Transform l = screen.Find("EyeL"), r = screen.Find("EyeR");
                if (!glass && l && r) radius = Mathf.Max(0.15f, Vector3.Distance(l.position, r.position) * 3f);   // bare eyes: the face around them
                else radius = Mathf.Max(0.25f, (glass ? glass.localScale.x : 0.3f) * Mathf.Abs(screen.lossyScale.x) * 1.5f);
            }

            Vector3 fwd = robot.forward; fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 0.0001f ? fwd.normalized : Vector3.forward;
            float yaw = view == 1 ? -12f : -22f;
            Vector3 d = (Quaternion.AngleAxis(yaw, Vector3.up) * fwd + Vector3.up * 0.12f).normalized;

            // a fresh camera for every photo: its auto exposure then settles at once instead of creeping
            var go = new GameObject("MindEyesPhotoCam") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            go.AddComponent<HDAdditionalCameraData>();
            cam.enabled = false;
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 3000f;
            RenderTexture rt = RenderTexture.GetTemporary(cell, cell, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            cam.targetTexture = rt;
            float dist = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            cam.transform.SetPositionAndRotation(centre + d * dist, Quaternion.LookRotation(-d, Vector3.up));
            for (int k = 0; k < 3; k++) cam.Render();

            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(cell, cell, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, cell, cell), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            Color32[] px = tex.GetPixels32();

            cam.targetTexture = null;
            RenderTexture.ReleaseTemporary(rt);
            Object.DestroyImmediate(tex);
            Object.DestroyImmediate(go);
            return px;
        }
    }
}
#endif
