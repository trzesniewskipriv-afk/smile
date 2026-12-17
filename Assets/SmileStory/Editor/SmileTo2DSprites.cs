using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace SmileStory.EditorTools
{
    /// <summary>
    /// Smile cast (3D, HDRP) -> high quality 2D sprite animations for the smile2d project.
    ///
    /// Tools > Smile Story > 2D Sprite Studio opens the window (settings, character list, preview).
    /// Every character is posed with real Mixamo clips through a PlayableGraph, skinned on the CPU,
    /// and drawn by Smile2DCapture.shader into a 4x supersampled render texture with a fixed light rig.
    /// That gives true transparency (no colour keying), the same size and pivot in every frame
    /// (no jitter) and the same look for every character.
    ///
    /// Output (default): ../smile2d/Assets/Smile2D/Art/Characters/<Id>/<anim>_NN.png + <Id>.anims.txt
    /// Previews + log:   ../smile2d/Smile2DRenderPreviews/
    /// Nothing in the open scene or in your assets is changed (except FBX files you drop into
    /// Assets/SmileCharacter/Mixamo/Extra2D, which are set to Humanoid using Alex's avatar).
    /// </summary>
    public static class SmileTo2DSprites
    {
        [MenuItem("Tools/Smile Story/2D Sprite Studio (HQ sprites for smile2d)", false, 0)]
        public static void OpenStudio() => SmileSpriteStudio.Open();

        [MenuItem("Tools/Smile Story/Render characters to 2D sprites (smile2d)", false, 1)]
        public static void RenderAll() => S2DRenderer.Run(S2DJobs.All.Where(S2DSettings.IsOn).ToList(), false);

        [MenuItem("Tools/Smile Story/Choose 2D sprite output folder...", false, 2)]
        public static void ChooseFolder()
        {
            string picked = EditorUtility.OpenFolderPanel("2D sprite output folder (smile2d/Assets/Smile2D/Art/Characters)", S2DSettings.OutDir, "");
            if (!string.IsNullOrEmpty(picked)) S2DSettings.OutDir = picked;
        }
    }

    // ------------------------------------------------------------------ settings

    internal static class S2DSettings
    {
        private const string P = "Smile2D.Studio.";

        public static string DefaultOutDir =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "../../smile2d/Assets/Smile2D/Art/Characters"));

        public static string OutDir
        {
            get => EditorPrefs.GetString(P + "OutDir", DefaultOutDir);
            set => EditorPrefs.SetString(P + "OutDir", value);
        }

        /// <summary>Pixels per metre (= pixels per unit in smile2d). 180 makes Alex ~325 px tall.</summary>
        public static int Ppu { get => EditorPrefs.GetInt(P + "Ppu", 180); set => EditorPrefs.SetInt(P + "Ppu", Mathf.Clamp(value, 60, 400)); }
        public static int Supersample { get => EditorPrefs.GetInt(P + "SS", 4); set => EditorPrefs.SetInt(P + "SS", Mathf.Clamp(value, 1, 6)); }
        public static int Outline { get => EditorPrefs.GetInt(P + "Outline", 2); set => EditorPrefs.SetInt(P + "Outline", Mathf.Clamp(value, 0, 6)); }
        public static float Toon { get => EditorPrefs.GetFloat(P + "Toon", 0f); set => EditorPrefs.SetFloat(P + "Toon", Mathf.Clamp01(value)); }
        public static float Smoothness { get => EditorPrefs.GetFloat(P + "FpsScale", 1f); set => EditorPrefs.SetFloat(P + "FpsScale", Mathf.Clamp(value, 0.5f, 1.5f)); }

        public static bool IsOn(S2DJob j) => EditorPrefs.GetBool(P + "On." + j.Id, j.OnByDefault);
        public static void SetOn(S2DJob j, bool on) => EditorPrefs.SetBool(P + "On." + j.Id, on);

        /// <summary>smile2d/Smile2DRenderPreviews (outside Assets, so smile2d does not import it).</summary>
        public static string PreviewDir
        {
            get
            {
                var d = new DirectoryInfo(OutDir);
                for (var p = d; p != null; p = p.Parent)
                    if (p.Name == "Assets" && p.Parent != null)
                        return Path.Combine(p.Parent.FullName, "Smile2DRenderPreviews");
                return Path.Combine(OutDir, "_previews");
            }
        }
    }

    // ------------------------------------------------------------------ what gets rendered

    internal enum S2DAnchor { Ground, Rest, Hips, HipsTrend, None }
    internal enum S2DMode { Loop, Once, PingPong }

    internal sealed class S2DAnim
    {
        public string Name;
        public string[] Clips;
        public float Fps = 20f;
        public int MaxFrames = 40;
        public S2DMode Mode = S2DMode.Loop;
        public S2DAnchor Anchor = S2DAnchor.Ground;
        public bool DetrendX = true;
        public bool TrimLong;
        public bool Attack;
        public bool Takeoff;
        public bool Optional;
        public float Yaw = float.NaN;

        public S2DAnim(string name, float fps, int max, S2DMode mode, S2DAnchor anchor, params string[] clips)
        {
            Name = name; Fps = fps; MaxFrames = max; Mode = mode; Anchor = anchor; Clips = clips;
        }

        public S2DAnim Trim() { TrimLong = true; return this; }
        public S2DAnim Opt() { Optional = true; return this; }
        public S2DAnim Hit() { Attack = true; DetrendX = false; return this; }
        public S2DAnim Raw() { DetrendX = false; return this; }
        public S2DAnim Launch() { Takeoff = true; return this; }
        public S2DAnim Facing(float yaw) { Yaw = yaw; return this; }
    }

    internal sealed class S2DJob
    {
        public string Id, Prefab, Group, Note;
        public float Yaw = 112f;
        public float TargetHeight;
        public Color Tint = Color.white;
        public string Skin;            // optional texture that replaces the albedo of every material
        public bool OnByDefault = true;
        public S2DAnim[] Anims;
    }

    internal static class S2DJobs
    {
        private const string S = "Assets/SmileCharacter/Mixamo/Smile/";
        private const string M = "Assets/SmileCharacter/Mixamo/Anims/";
        private const string Cast = "Assets/SmileStory/Characters/Prefabs/";
        public const string ExtraDir = "Assets/SmileCharacter/Mixamo/Extra2D";
        public const string AlexAvatarFbx = "Assets/SmileCharacter/Mixamo/Ch42_nonPBR.fbx";
        public const string KenneyDir = "Assets/SmileCharacter/Kenney2D";
        private const string K = KenneyDir + "/";

        private static S2DAnim A(string name, float fps, int max, S2DMode mode, S2DAnchor anchor, params string[] clips) =>
            new S2DAnim(name, fps, max, mode, anchor, clips);

        private static S2DAnim[] AlexAnims() => new[]
        {
            A("idle", 12, 60, S2DMode.Loop, S2DAnchor.Ground, S + "loco_idle.fbx", M + "Idle.fbx").Trim(),
            A("idle_hurt", 12, 48, S2DMode.Loop, S2DAnchor.Ground, S + "loco_idle_injured.fbx").Trim().Opt(),
            A("walk", 24, 40, S2DMode.Loop, S2DAnchor.Ground, S + "loco_walk_fwd.fbx", M + "Walking.fbx"),
            A("run", 24, 32, S2DMode.Loop, S2DAnchor.Ground, S + "loco_run_fwd.fbx", M + "Running.fbx"),
            A("jump", 24, 16, S2DMode.Once, S2DAnchor.Hips, S + "air_jump_start.fbx", M + "Jumping Up.fbx").Launch(),
            A("fall", 15, 24, S2DMode.Loop, S2DAnchor.Hips, S + "air_fall_loop.fbx", M + "Falling Idle.fbx"),
            A("land", 24, 16, S2DMode.Once, S2DAnchor.Ground, S + "air_land_soft.fbx", M + "Falling To Landing.fbx"),
            A("punch", 24, 22, S2DMode.Once, S2DAnchor.Ground, S + "atk_punch.fbx").Hit(),
            A("kick", 24, 26, S2DMode.Once, S2DAnchor.Ground, S + "atk_kick.fbx").Hit(),
            A("swing", 24, 30, S2DMode.Once, S2DAnchor.Ground, S + "atk_melee_h.fbx", M + "Melee Attack.fbx").Hit(),
            A("hurt", 24, 16, S2DMode.Once, S2DAnchor.Ground, S + "hit_front.fbx", M + "Hit Reaction.fbx").Raw(),
            A("death", 20, 48, S2DMode.Once, S2DAnchor.Ground, S + "death_back.fbx", M + "Dying.fbx").Raw(),
            A("interact", 24, 36, S2DMode.Once, S2DAnchor.Ground, S + "act_lever.fbx", S + "act_button.fbx").Raw(),
            A("pickup", 24, 36, S2DMode.Once, S2DAnchor.Ground, S + "act_pickup.fbx").Raw(),
            A("climb", 20, 30, S2DMode.Loop, S2DAnchor.HipsTrend, S + "ladder_up.fbx").Facing(0f).Opt(),
            A("push", 20, 36, S2DMode.Loop, S2DAnchor.Ground, "find:push").Opt(),
            A("talk", 15, 48, S2DMode.Loop, S2DAnchor.Ground, "find:talk").Trim().Opt(),
            A("victory", 15, 48, S2DMode.Loop, S2DAnchor.Ground, "find:victory", "find:cheer", S + "emote_shuffle.fbx").Trim(),
        };

        private static S2DAnim[] NpcAnims() => new[]
        {
            A("idle", 12, 48, S2DMode.Loop, S2DAnchor.Ground, "state:Idle", S + "loco_idle.fbx", M + "Idle.fbx").Trim(),
            A("look", 12, 48, S2DMode.Loop, S2DAnchor.Ground, "state:LookAround").Trim().Opt(),
            A("talk", 15, 48, S2DMode.Loop, S2DAnchor.Ground, "find:talk").Trim().Opt(),
            // Undercroft: walking around the shelter and working in rooms
            A("walk", 24, 40, S2DMode.Loop, S2DAnchor.Ground, S + "loco_walk_fwd.fbx", M + "Walking.fbx"),
            A("work", 20, 40, S2DMode.Loop, S2DAnchor.Ground, S + "act_button.fbx", S + "act_lever.fbx", S + "act_pickup.fbx").Raw(),
            A("sit", 10, 40, S2DMode.Loop, S2DAnchor.Ground, S + "act_sit_idle.fbx").Trim().Opt(),
        };

        private static S2DJob Npc(string id, string note) => new S2DJob
        {
            Id = id, Prefab = Cast + "NPC_" + id + ".prefab", Group = "Friends", Note = note, Anims = NpcAnims()
        };

        public static readonly S2DJob[] All =
        {
            new S2DJob
            {
                Id = "Alex", Prefab = "Assets/SmileCharacter/Player.prefab", Group = "Hero",
                Note = "hero, full move set", Anims = AlexAnims()
            },
            new S2DJob
            {
                Id = "Adam", Prefab = "Assets/robot_metallic/prefab/robot_metallic.prefab", Group = "Hero",
                Note = "Winston's robot (humanoid, uses Alex's clips)", TargetHeight = 1.55f, Anims = new[]
                {
                    A("idle", 12, 48, S2DMode.Loop, S2DAnchor.Ground, S + "loco_idle.fbx", M + "Idle.fbx").Trim(),
                    A("walk", 24, 40, S2DMode.Loop, S2DAnchor.Ground, S + "loco_walk_fwd.fbx", M + "Walking.fbx"),
                    A("run", 24, 32, S2DMode.Loop, S2DAnchor.Ground, S + "loco_run_fwd.fbx", M + "Running.fbx"),
                    A("sit", 10, 40, S2DMode.Loop, S2DAnchor.Ground, S + "act_sit_idle.fbx").Trim(),
                    A("hurt", 24, 16, S2DMode.Once, S2DAnchor.Ground, S + "hit_front.fbx").Raw(),
                    A("dance", 15, 60, S2DMode.Loop, S2DAnchor.Ground, S + "emote_robot.fbx").Trim(),
                }
            },
            Npc("Winston", "good mad scientist"),
            Npc("Scavenger", "Old Scrap, trader"),
            Npc("Bubba", "mechanic"),
            Npc("Lena", "diner owner"),
            Npc("Mara", "cave explorer"),
            Npc("Seb", "Science City settler"),
            Npc("Butcher", "hermit"),
            new S2DJob
            {
                Id = "Bandit", Prefab = Cast + "NPC_Bandit.prefab", Group = "Enemies", Note = "human enemy", Anims = new[]
                {
                    A("idle", 12, 48, S2DMode.Loop, S2DAnchor.Ground, "state:Idle", S + "loco_idle.fbx").Trim(),
                    A("walk", 24, 40, S2DMode.Loop, S2DAnchor.Ground, S + "loco_walk_fwd.fbx"),
                    A("punch", 24, 22, S2DMode.Once, S2DAnchor.Ground, S + "atk_punch.fbx").Hit(),
                    A("hurt", 24, 16, S2DMode.Once, S2DAnchor.Ground, S + "hit_front.fbx").Raw(),
                    A("death", 20, 40, S2DMode.Once, S2DAnchor.Ground, S + "death_fwd.fbx", S + "death_back.fbx").Raw(),
                }
            },
            new S2DJob
            {
                Id = "Vexley", Prefab = Cast + "NPC_Seb.prefab", Group = "Enemies",
                Note = "Dr. Vexley (Seb's model, purple tint)", Tint = new Color(0.86f, 0.72f, 1f, 1f), Anims = new[]
                {
                    A("idle", 12, 48, S2DMode.Loop, S2DAnchor.Ground, S + "loco_idle_look.fbx", S + "loco_idle.fbx").Trim(),
                    A("walk", 24, 40, S2DMode.Loop, S2DAnchor.Ground, S + "loco_walk_fwd.fbx"),
                    A("throw", 24, 30, S2DMode.Once, S2DAnchor.Ground, S + "atk_throw.fbx").Hit(),
                    A("laugh", 15, 48, S2DMode.Loop, S2DAnchor.Ground, S + "emote_laugh.fbx").Trim(),
                    A("hurt", 24, 16, S2DMode.Once, S2DAnchor.Ground, S + "hit_heavy.fbx", S + "hit_front.fbx").Raw(),
                    A("defeat", 20, 48, S2DMode.Once, S2DAnchor.Ground, S + "death_collapse.fbx", S + "death_back.fbx").Raw(),
                }
            },
            new S2DJob
            {
                Id = "VexBot", Prefab = "Assets/Drone_Guard/Prefab/Drone_Guard Variant.prefab", Group = "Enemies",
                Note = "guard drone", Yaw = 110f, TargetHeight = 1.3f, Anims = new[]
                {
                    A("idle", 15, 32, S2DMode.Loop, S2DAnchor.Rest, "Assets/Drone_Guard/Model/Drone_Guard.fbx#DroneGuard|Idle", "static"),
                    A("wake", 15, 30, S2DMode.Once, S2DAnchor.Rest, "Assets/Drone_Guard/Model/Drone_Guard.fbx#DroneGuard|WakeUp").Opt(),
                    A("destroyed", 15, 32, S2DMode.Once, S2DAnchor.Rest, "Assets/Drone_Guard/Model/Drone_Guard.fbx#DroneGuard|Destroyed").Opt(),
                }
            },
            new S2DJob
            {
                Id = "RollerBot", Prefab = "Assets/RobotSphere/Assets/Prefab/robotSphere.prefab", Group = "Enemies",
                Note = "rolling sphere robot", Yaw = 110f, TargetHeight = 1.15f, Anims = new[]
                {
                    A("idle", 15, 40, S2DMode.Loop, S2DAnchor.Rest, "Assets/RobotSphere/Assets/Models/Animation/robotSphere@anim_open_Idle_F1.fbx", "Assets/RobotSphere/Assets/Models/Animation/robotSphere@anim_Idle_Loop_S.fbx", "static"),
                    A("walk", 20, 30, S2DMode.Loop, S2DAnchor.Rest, "Assets/RobotSphere/Assets/Models/Animation/robotSphere@anim_open_Walk_Loop.fbx").Opt(),
                    A("roll", 20, 30, S2DMode.Loop, S2DAnchor.Rest, "Assets/RobotSphere/Assets/Models/Animation/robotSphere@anim_cloed_Roll_Loop.fbx").Opt(),
                    A("toroll", 20, 30, S2DMode.Once, S2DAnchor.Rest, "Assets/RobotSphere/Assets/Models/Animation/robotSphere@anim_open_GoToRoll.fbx").Opt(),
                }
            },
            new S2DJob
            {
                Id = "SpiderBot", Prefab = "Assets/SpiderOrange/Prefab/SpiderOrange.prefab", Group = "Enemies",
                Note = "orange spider robot", Yaw = 100f, TargetHeight = 0.9f, Anims = new[]
                {
                    A("crawl", 10, 80, S2DMode.Loop, S2DAnchor.Rest, "Assets/SpiderOrange/Model/OrangeSpider.fbx", "static"),
                }
            },
            new S2DJob
            {
                Id = "Henchman", Prefab = K + "Models/character-medium.fbx", Group = "Enemies", Skin = K + "Skins/criminal-masculine.png",
                Note = "Vexley's henchman (Kenney model)", TargetHeight = 1.75f, Anims = new[]
                {
                    A("idle", 12, 40, S2DMode.Loop, S2DAnchor.Ground, K + "Animations/idle.fbx", S + "loco_idle.fbx").Trim(),
                    A("walk", 24, 40, S2DMode.Loop, S2DAnchor.Ground, K + "Animations/walk.fbx", S + "loco_walk_fwd.fbx"),
                    A("punch", 24, 22, S2DMode.Once, S2DAnchor.Ground, K + "Animations/punch.fbx", S + "atk_punch.fbx").Hit(),
                    A("shoot", 24, 24, S2DMode.Once, S2DAnchor.Ground, K + "Animations/shoot.fbx").Hit().Opt(),
                    A("hurt", 24, 16, S2DMode.Once, S2DAnchor.Ground, S + "hit_front.fbx").Raw(),
                    A("death", 20, 40, S2DMode.Once, S2DAnchor.Ground, K + "Animations/death.fbx", S + "death_back.fbx").Raw(),
                }
            },
            new S2DJob
            {
                Id = "Cyborg", Prefab = K + "Models/character-feminine.fbx", Group = "Enemies", Skin = K + "Skins/cyborg-feminine.png",
                Note = "cyborg guard (Kenney model)", TargetHeight = 1.75f, Anims = new[]
                {
                    A("idle", 12, 40, S2DMode.Loop, S2DAnchor.Ground, K + "Animations/idle.fbx", S + "loco_idle.fbx").Trim(),
                    A("run", 24, 32, S2DMode.Loop, S2DAnchor.Ground, K + "Animations/run.fbx", S + "loco_run_fwd.fbx"),
                    A("kick", 24, 26, S2DMode.Once, S2DAnchor.Ground, K + "Animations/kick.fbx", S + "atk_kick.fbx").Hit(),
                    A("shoot", 24, 24, S2DMode.Once, S2DAnchor.Ground, K + "Animations/shoot.fbx").Hit().Opt(),
                    A("hurt", 24, 16, S2DMode.Once, S2DAnchor.Ground, S + "hit_front.fbx").Raw(),
                    A("death", 20, 40, S2DMode.Once, S2DAnchor.Ground, K + "Animations/death.fbx", S + "death_back.fbx").Raw(),
                }
            },
            new S2DJob
            {
                Id = "ScoutDrone", Prefab = "Assets/Sci_fi_Drones/Prefabs/Robot_Scout.prefab", Group = "Enemies",
                Note = "small flying drone (still image)", Yaw = 110f, TargetHeight = 0.8f, Anims = new[]
                {
                    A("idle", 1, 1, S2DMode.Once, S2DAnchor.Rest, "static"),
                }
            },
        };
    }

    // ------------------------------------------------------------------ renderer

    internal static class S2DRenderer
    {
        public static string LastSummary = "";
        private static bool cancelled;

        public static void Run(IList<S2DJob> jobs, bool quick)
        {
            if (jobs == null || jobs.Count == 0)
            {
                EditorUtility.DisplayDialog("Smile 2D Sprite Studio", "No characters are ticked.", "OK");
                return;
            }
            var shader = Shader.Find("Hidden/SmileStory/Capture2D");
            if (shader == null)
            {
                EditorUtility.DisplayDialog("Smile 2D Sprite Studio",
                    "Smile2DCapture.shader is missing. Put it next to SmileTo2DSprites.cs (Assets/SmileStory/Editor).", "OK");
                return;
            }

            string outRoot = quick ? Path.Combine(S2DSettings.PreviewDir, "quick") : S2DSettings.OutDir;
            string previewDir = S2DSettings.PreviewDir;
            try
            {
                Directory.CreateDirectory(outRoot);
                Directory.CreateDirectory(previewDir);
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("Smile 2D Sprite Studio", "Cannot write to\n" + outRoot + "\n\n" + e.Message +
                    "\n\nUse Tools > Smile Story > Choose 2D sprite output folder.", "OK");
                return;
            }

            var log = new StringBuilder();
            log.AppendLine("Smile 2D Sprite Studio  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            log.AppendLine("Unity " + Application.unityVersion + ", " + SystemInfo.graphicsDeviceType + ", out: " + outRoot);
            log.AppendLine("ppu " + S2DSettings.Ppu + ", supersample " + S2DSettings.Supersample + ", outline " +
                           S2DSettings.Outline + ", toon " + S2DSettings.Toon.ToString("0.00", CultureInfo.InvariantCulture) + (quick ? ", QUICK TEST" : ""));

            bool prevAsync = ShaderUtil.allowAsyncCompilation;
            bool prevStream = Texture.streamingTextureForceLoadAll;
            cancelled = false;
            int done = 0, failed = 0;
            var t0 = DateTime.Now;
            S2DRig rig = null;
            try
            {
                ShaderUtil.allowAsyncCompilation = false;
                Texture.streamingTextureForceLoadAll = true;
                S2DExtras.Setup(log);
                S2DExtras.SetupKenney(log);

                rig = new S2DRig(shader);
                if (!rig.Calibrate(log))
                {
                    log.AppendLine("Calibration FAILED - nothing rendered.");
                    EditorUtility.DisplayDialog("Smile 2D Sprite Studio",
                        "The capture test failed on this graphics card, so nothing was rendered.\nDetails: " + WriteLog(previewDir, log), "OK");
                    return;
                }

                for (int i = 0; i < jobs.Count && !cancelled; i++)
                {
                    var job = jobs[i];
                    try
                    {
                        if (RenderJob(rig, job, outRoot, previewDir, quick, log, i, jobs.Count)) done++;
                        else failed++;
                    }
                    catch (Exception e)
                    {
                        failed++;
                        log.AppendLine(job.Id + ": FAILED " + e.GetType().Name + ": " + e.Message);
                        Debug.LogException(e);
                    }
                }
            }
            finally
            {
                rig?.Dispose();
                ShaderUtil.allowAsyncCompilation = prevAsync;
                Texture.streamingTextureForceLoadAll = prevStream;
                EditorUtility.ClearProgressBar();
            }

            log.AppendLine((cancelled ? "Cancelled. " : "") + "Done in " + (DateTime.Now - t0).TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s.");
            string logPath = WriteLog(previewDir, log);
            LastSummary = done + " character(s) rendered" + (failed > 0 ? ", " + failed + " with problems (see log)" : "") + ".";
            Debug.Log("[Smile2D] " + LastSummary + "\n" + log);
            SmileSpriteStudio.RefreshPreviews();
            if (!quick)
                EditorUtility.DisplayDialog("Smile 2D Sprite Studio",
                    LastSummary + "\n\nSprites: " + outRoot + "\nPreview sheets + log: " + previewDir +
                    "\n\nNext: open the smile2d project and run Smile 2D > Build All Chapters.\n\nLog: " + logPath, "OK");
        }

        private static string WriteLog(string dir, StringBuilder log)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string p = Path.Combine(dir, "render_log.txt");
                File.WriteAllText(p, log.ToString());
                return p;
            }
            catch { return "(log not written)"; }
        }

        private static bool Progress(string text, float p)
        {
            if (EditorUtility.DisplayCancelableProgressBar("Smile 2D Sprite Studio", text, Mathf.Clamp01(p))) cancelled = true;
            return cancelled;
        }

        private struct Plan
        {
            public S2DAnim Anim;
            public AnimationClip Clip;
        }

        private static bool RenderJob(S2DRig rig, S2DJob job, string outRoot, string previewDir, bool quick, StringBuilder log, int jobIndex, int jobCount)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(job.Prefab);
            if (prefab == null)
            {
                log.AppendLine(job.Id + ": prefab not found (" + job.Prefab + ") - skipped");
                return false;
            }

            using var inst = new S2DInstance(prefab, job, rig);
            if (inst.Draws.Count == 0)
            {
                log.AppendLine(job.Id + ": no visible meshes - skipped");
                return false;
            }

            var plans = new List<Plan>();
            var anims = quick ? job.Anims.Where(a => a.Name == "idle" || a.Name == "walk" || a.Name == "punch").ToArray() : job.Anims;
            foreach (var a in anims)
            {
                var clip = ResolveClip(a, inst, out bool isStatic);
                if (clip == null && !isStatic)
                {
                    log.AppendLine("  " + job.Id + "/" + a.Name + ": " + (a.Optional ? "optional clip not found - skipped" : "MISSING clip (" + string.Join(", ", a.Clips) + ")"));
                    continue;
                }
                plans.Add(new Plan { Anim = a, Clip = clip });
            }
            if (plans.Count == 0)
            {
                log.AppendLine(job.Id + ": nothing to render");
                return false;
            }

            // measure the rest pose (first animation, first frame)
            inst.SetYaw(job.Yaw);
            if (plans[0].Clip != null) { inst.Use(plans[0].Clip); inst.Sample(0f); }
            inst.Bake();
            float restMinY = inst.MinY;
            float height = Mathf.Max(inst.MaxY - inst.MinY, 0.05f);
            float width = Mathf.Max(inst.MaxX - inst.MinX, 0.05f);
            float standHipsY = inst.HipsRel().y - inst.MinY;

            int ppu = S2DSettings.Ppu;
            float ppm = ppu;
            if (job.TargetHeight > 0f) ppm = ppu * job.TargetHeight / height;
            float span = Mathf.Max(height, width);
            var canvas = PixelRect(-1.5f * span, 1.5f * span, -0.35f * span, 1.6f * span, ppm);
            int cw = Mathf.RoundToInt(canvas.width * ppm), ch = Mathf.RoundToInt(canvas.height * ppm);
            int ss = S2DSettings.Supersample;
            int maxTex = Mathf.Min(SystemInfo.maxTextureSize, 8192);
            while (ss > 1 && (cw * ss > maxTex || ch * ss > maxTex)) ss--;
            log.AppendLine(job.Id + ": height " + F(height) + " m, render " + F(ppm) + " px/m, canvas " + cw + "x" + ch + " x" + ss +
                           ", " + inst.Draws.Count + " mesh(es)" + (inst.IsHuman ? ", humanoid" : inst.HasAnimator ? ", generic rig" : ", no rig"));

            string charDir = Path.Combine(outRoot, job.Id);
            Directory.CreateDirectory(charDir);
            var manifest = new StringBuilder();
            manifest.AppendLine("smile2d-sprites 2");
            manifest.AppendLine("id " + job.Id);
            manifest.AppendLine("ppu " + ppu.ToString(CultureInfo.InvariantCulture));
            manifest.AppendLine("height " + F(height * ppm / ppu));
            manifest.AppendLine("note " + (job.Note ?? ""));
            var sheetRows = new List<(string name, List<Color32[]> frames, int w, int h)>();
            int rendered = 0;

            for (int p = 0; p < plans.Count && !cancelled; p++)
            {
                var a = plans[p].Anim;
                var clip = plans[p].Clip;
                inst.SetYaw(float.IsNaN(a.Yaw) ? job.Yaw : a.Yaw);
                if (clip != null) inst.Use(clip);

                float start = 0f;
                if (a.Takeoff && clip != null) start = inst.FindTakeoff(clip);
                var times = FrameTimes(a, clip, start, quick, out float fps, out S2DMode mode, out float loopSpan);

                Vector3 h0 = Vector3.zero, h1 = Vector3.zero;
                if (clip != null)
                {
                    inst.Sample(times[0]); h0 = inst.HipsRel();
                    float tEnd = mode == S2DMode.Loop ? times[0] + loopSpan : times[times.Count - 1];
                    inst.Sample(Mathf.Min(tEnd, clip.length)); h1 = inst.HipsRel();
                }

                var frames = new List<Color32[]>(times.Count);
                int hitFrame = -1;
                float reach = float.MinValue;
                for (int f = 0; f < times.Count; f++)
                {
                    float prog = (jobIndex + (p + (f + 1f) / times.Count) / plans.Count) / jobCount;
                    if (Progress(job.Id + "  " + a.Name + "  " + (f + 1) + "/" + times.Count, prog)) break;

                    float u = times.Count > 1
                        ? (mode == S2DMode.Loop && loopSpan > 0f ? (times[f] - times[0]) / loopSpan : (float)f / (times.Count - 1))
                        : 0f;
                    if (clip != null) inst.Sample(times[f]);
                    inst.Bake();
                    var hips = inst.HipsRel();

                    float dx = a.DetrendX ? -(h1.x - h0.x) * u : 0f;
                    float dy = 0f;
                    switch (a.Anchor)
                    {
                        case S2DAnchor.Ground: dy = -inst.MinY; break;
                        case S2DAnchor.Rest: dy = -restMinY; break;
                        case S2DAnchor.Hips: dy = standHipsY - hips.y; break;
                        case S2DAnchor.HipsTrend: dy = standHipsY - Mathf.Lerp(h0.y, h1.y, u); break;
                    }
                    var offset = new Vector3(dx, dy, 0f);

                    if (a.Attack)
                    {
                        float x = inst.MaxLimbX() + dx;
                        if (x > reach) { reach = x; hitFrame = f; }
                    }

                    frames.Add(rig.Render(inst, offset, canvas, ppm, ss));
                }
                if (frames.Count == 0) break;

                var crop = UnionCrop(frames, cw, ch, 2);
                if (crop.width <= 0)
                {
                    log.AppendLine("  " + job.Id + "/" + a.Name + ": EMPTY (nothing visible) - check materials");
                    continue;
                }
                if (crop.xMin <= 0 || crop.yMin <= 0 || crop.xMax >= cw || crop.yMax >= ch)
                    log.AppendLine("  " + job.Id + "/" + a.Name + ": warning, touches the canvas edge (may be cut off)");

                var cropped = frames.Select(img => Crop(img, cw, crop)).ToList();
                int digits = cropped.Count > 99 ? 3 : 2;
                for (int f = 0; f < cropped.Count; f++)
                    WritePng(cropped[f], crop.width, crop.height, Path.Combine(charDir, a.Name + "_" + f.ToString(new string('0', digits), CultureInfo.InvariantCulture) + ".png"));
                RemoveStale(charDir, a.Name, cropped.Count);

                float px = (-canvas.xMin * ppm - crop.xMin) / crop.width;
                float py = (-canvas.yMin * ppm - crop.yMin) / crop.height;
                var line = new StringBuilder();
                line.Append("anim ").Append(a.Name)
                    .Append(" frames ").Append(cropped.Count)
                    .Append(" fps ").Append(F(fps))
                    .Append(" mode ").Append(mode.ToString().ToLowerInvariant())
                    .Append(" pivot ").Append(F(px)).Append(' ').Append(F(py))
                    .Append(" size ").Append(crop.width).Append(' ').Append(crop.height);
                if (a.Attack && hitFrame >= 0)
                    line.Append(" hit ").Append(hitFrame).Append(" reach ").Append(F(Mathf.Max(0f, reach) * ppm / ppu));
                manifest.AppendLine(line.ToString());
                log.AppendLine("  " + job.Id + "/" + a.Name + ": " + cropped.Count + " frames @" + F(fps) + " fps (" + mode.ToString().ToLowerInvariant() + "), " +
                               crop.width + "x" + crop.height + (clip != null ? ", clip " + clip.name : ", still") +
                               (a.Attack && hitFrame >= 0 ? ", hit frame " + hitFrame : ""));
                sheetRows.Add((a.Name, cropped, crop.width, crop.height));
                rendered++;
            }

            if (rendered == 0) return false;
            File.WriteAllText(Path.Combine(charDir, job.Id + ".anims.txt"), manifest.ToString());
            WriteSheet(sheetRows, Path.Combine(previewDir, job.Id + (quick ? "_quick" : "") + "_sheet.png"));
            return true;
        }

        // ---- clips

        private static AnimationClip ResolveClip(S2DAnim a, S2DInstance inst, out bool isStatic)
        {
            isStatic = false;
            foreach (string c in a.Clips)
            {
                if (c == "static") { isStatic = true; return null; }
                AnimationClip clip;
                if (c.StartsWith("state:", StringComparison.Ordinal)) clip = ClipFromState(inst.Animator, c.Substring(6));
                else if (c.StartsWith("find:", StringComparison.Ordinal)) clip = S2DExtras.Find(c.Substring(5));
                else
                {
                    int hash = c.IndexOf('#');
                    clip = hash > 0 ? LoadClip(c.Substring(0, hash), c.Substring(hash + 1)) : LoadClip(c, null);
                }
                if (clip == null) continue;
                if (inst.IsHuman && !clip.humanMotion) continue;
                if (!inst.IsHuman && clip.humanMotion) continue;
                return clip;
            }
            return null;
        }

        internal static AnimationClip LoadClip(string path, string name)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)) return AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            var clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal)).ToArray();
            if (clips.Length == 0) return null;
            if (string.IsNullOrEmpty(name))
                return clips.FirstOrDefault(c => c.name.IndexOf("Targeting Pose", StringComparison.OrdinalIgnoreCase) < 0) ?? clips[0];
            return clips.FirstOrDefault(c => c.name == name) ??
                   clips.FirstOrDefault(c => c.name.EndsWith(name, StringComparison.OrdinalIgnoreCase));
        }

        private static AnimationClip ClipFromState(Animator anim, string state)
        {
            if (anim == null) return null;
            var rac = anim.runtimeAnimatorController;
            AnimatorOverrideController aoc = null;
            for (int guard = 0; rac is AnimatorOverrideController o && guard < 8; guard++)
            {
                if (aoc == null) aoc = o;
                rac = o.runtimeAnimatorController;
            }
            var ac = rac as AnimatorController;
            if (ac == null) return null;
            foreach (var layer in ac.layers)
            {
                var motion = FindState(layer.stateMachine, state);
                var clip = motion as AnimationClip;
                if (clip == null && motion is BlendTree bt)
                    clip = bt.children.Select(c => c.motion).OfType<AnimationClip>().FirstOrDefault();
                if (clip == null) continue;
                if (aoc != null)
                {
                    var over = aoc[clip];
                    if (over != null) clip = over;
                }
                return clip;
            }
            return null;
        }

        private static Motion FindState(AnimatorStateMachine sm, string name)
        {
            if (sm == null) return null;
            foreach (var cs in sm.states)
                if (cs.state != null && cs.state.name == name) return cs.state.motion;
            foreach (var csm in sm.stateMachines)
            {
                var m = FindState(csm.stateMachine, name);
                if (m != null) return m;
            }
            return null;
        }

        private static List<float> FrameTimes(S2DAnim a, AnimationClip clip, float start, bool quick,
            out float fps, out S2DMode mode, out float loopSpan)
        {
            var times = new List<float>();
            mode = a.Mode;
            fps = a.Fps * S2DSettings.Smoothness;
            loopSpan = 0f;
            int maxFrames = Mathf.Max(1, Mathf.RoundToInt(a.MaxFrames * S2DSettings.Smoothness));
            if (quick) maxFrames = Mathf.Min(maxFrames, 8);
            if (clip == null || clip.length < 0.02f || a.MaxFrames == 1)
            {
                times.Add(0f);
                mode = S2DMode.Once;
                fps = Mathf.Max(fps, 1f);
                return times;
            }

            float len = clip.length;
            start = Mathf.Clamp(start, 0f, len * 0.9f);
            float span = len - start;
            if (a.Mode == S2DMode.Loop)
            {
                int n = Mathf.Max(2, Mathf.RoundToInt(span * fps));
                if (n > maxFrames && a.TrimLong)
                {
                    n = maxFrames;
                    mode = S2DMode.PingPong;
                    for (int i = 0; i < n; i++) times.Add(start + i / fps);
                    loopSpan = n / fps;
                    return times;
                }
                n = Mathf.Min(n, maxFrames);
                for (int i = 0; i < n; i++) times.Add(start + span * i / n);   // the end equals the start: left out so the loop is seamless
                fps = n / span;
                loopSpan = span;
                return times;
            }

            int count = Mathf.Min(Mathf.Max(2, Mathf.RoundToInt(span * fps) + 1), maxFrames);
            for (int i = 0; i < count; i++) times.Add(start + span * i / (count - 1));
            fps = (count - 1) / span;
            return times;
        }

        // ---- images

        private static Rect PixelRect(float xMin, float xMax, float yMin, float yMax, float ppm)
        {
            float x0 = Mathf.Floor(xMin * ppm) / ppm, x1 = Mathf.Ceil(xMax * ppm) / ppm;
            float y0 = Mathf.Floor(yMin * ppm) / ppm, y1 = Mathf.Ceil(yMax * ppm) / ppm;
            return Rect.MinMaxRect(x0, y0, x1, y1);
        }

        private static RectInt UnionCrop(List<Color32[]> frames, int w, int h, int pad)
        {
            int minX = w, minY = h, maxX = -1, maxY = -1;
            foreach (var img in frames)
                for (int y = 0; y < h; y++)
                {
                    int row = y * w;
                    for (int x = 0; x < w; x++)
                    {
                        if (img[row + x].a < 2) continue;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            if (maxX < 0) return new RectInt(0, 0, 0, 0);
            minX = Mathf.Max(0, minX - pad); minY = Mathf.Max(0, minY - pad);
            maxX = Mathf.Min(w - 1, maxX + pad); maxY = Mathf.Min(h - 1, maxY + pad);
            return new RectInt(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }

        private static Color32[] Crop(Color32[] img, int w, RectInt r)
        {
            var o = new Color32[r.width * r.height];
            for (int y = 0; y < r.height; y++)
                Array.Copy(img, (y + r.y) * w + r.x, o, y * r.width, r.width);
            return o;
        }

        internal static void WritePng(Color32[] px, int w, int h, string path)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            tex.SetPixels32(px);
            tex.Apply(false);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }

        private static void RemoveStale(string dir, string anim, int count)
        {
            foreach (string f in Directory.GetFiles(dir, anim + "_*.png"))
            {
                string stem = Path.GetFileNameWithoutExtension(f);
                string num = stem.Substring(anim.Length + 1);
                if (!int.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx)) continue;
                bool keep = idx < count && num.Length == (count > 99 ? 3 : 2);
                if (keep) continue;
                File.Delete(f);
                if (File.Exists(f + ".meta")) File.Delete(f + ".meta");
            }
        }

        /// <summary>A contact sheet: one row per animation, up to 8 frames, on a dark checker.</summary>
        private static void WriteSheet(List<(string name, List<Color32[]> frames, int w, int h)> rows, string path)
        {
            if (rows.Count == 0) return;
            const int cellH = 150, cols = 8, gap = 6;
            int cellW = rows.Max(r => Mathf.CeilToInt(r.w * (float)cellH / r.h));
            cellW = Mathf.Clamp(cellW, 60, 260);
            int W = cols * (cellW + gap) + gap, H = rows.Count * (cellH + gap) + gap;
            var px = new Color32[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    bool c = ((x / 12) + (y / 12)) % 2 == 0;
                    px[y * W + x] = c ? new Color32(54, 58, 66, 255) : new Color32(62, 66, 75, 255);
                }
            for (int r = 0; r < rows.Count; r++)
            {
                var row = rows[r];
                int n = Mathf.Min(cols, row.frames.Count);
                float k = Mathf.Min((float)cellH / row.h, (float)cellW / row.w);
                int dw = Mathf.Max(1, Mathf.RoundToInt(row.w * k)), dh = Mathf.Max(1, Mathf.RoundToInt(row.h * k));
                int oy = H - (r + 1) * (cellH + gap);
                for (int i = 0; i < n; i++)
                {
                    int fi = n == 1 ? 0 : Mathf.RoundToInt(i * (row.frames.Count - 1) / (float)(n - 1));
                    var src = row.frames[fi];
                    int ox = gap + i * (cellW + gap) + (cellW - dw) / 2;
                    for (int y = 0; y < dh; y++)
                        for (int x = 0; x < dw; x++)
                        {
                            int sx = Mathf.Min(row.w - 1, (int)((x + 0.5f) / k)), sy = Mathf.Min(row.h - 1, (int)((y + 0.5f) / k));
                            var s = src[sy * row.w + sx];
                            if (s.a == 0) continue;
                            int di = (oy + y) * W + ox + x;
                            if (di < 0 || di >= px.Length) continue;
                            var d = px[di];
                            float a = s.a / 255f;
                            px[di] = new Color32((byte)(s.r * a + d.r * (1 - a)), (byte)(s.g * a + d.g * (1 - a)), (byte)(s.b * a + d.b * (1 - a)), 255);
                        }
                }
            }
            WritePng(px, W, H, path);
        }

        internal static string F(float v) => v.ToString("0.####", CultureInfo.InvariantCulture);
    }

    // ------------------------------------------------------------------ the posed character

    internal sealed class S2DDraw
    {
        public Renderer Renderer;
        public SkinnedMeshRenderer Skinned;
        public Mesh Shared;
        public Mesh Baked;
        public Material[] Opaque;
        public Material[] Blend;
        public bool UseFullMatrix = true;
        public bool MatrixChecked;
        public Vector3[] Verts;
        public Matrix4x4 M;
    }

    internal sealed class S2DInstance : IDisposable
    {
        public static readonly Vector3 Origin = new Vector3(0f, -5000f, 0f);

        public readonly GameObject Go;
        public readonly Animator Animator;
        public readonly List<S2DDraw> Draws = new List<S2DDraw>();
        public float MinX, MaxX, MinY, MaxY;
        public bool IsHuman { get; }
        public bool HasAnimator => Animator != null;

        private readonly Transform hips;
        private readonly Transform[] limbs;
        private readonly Transform[] feet;
        private PlayableGraph graph;
        private AnimationPlayableOutput output;
        private AnimationClipPlayable playable;
        private bool hasGraph;
        private AnimationClip current;

        public S2DInstance(GameObject prefab, S2DJob job, S2DRig rig)
        {
            Go = Object.Instantiate(prefab);
            Go.name = "Smile2D capture " + job.Id;
            foreach (var t in Go.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.HideAndDontSave;
            Go.transform.SetPositionAndRotation(Origin, Quaternion.Euler(0f, job.Yaw, 0f));
            foreach (var mb in Go.GetComponentsInChildren<MonoBehaviour>(true)) mb.enabled = false;
            foreach (var c in Go.GetComponentsInChildren<Camera>(true)) c.enabled = false;
            foreach (var l in Go.GetComponentsInChildren<Light>(true)) l.enabled = false;

            var animators = Go.GetComponentsInChildren<Animator>(true);
            Animator = animators.FirstOrDefault(a => a.avatar != null && a.avatar.isHuman) ??
                       animators.FirstOrDefault(a => a.avatar != null) ?? animators.FirstOrDefault();
            if (Animator != null)
            {
                Animator.enabled = true;
                Animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                Animator.applyRootMotion = false;
                IsHuman = Animator.avatar != null && Animator.avatar.isHuman;
            }

            if (IsHuman)
            {
                hips = Animator.GetBoneTransform(HumanBodyBones.Hips);
                limbs = new[] { HumanBodyBones.RightHand, HumanBodyBones.LeftHand, HumanBodyBones.RightFoot, HumanBodyBones.LeftFoot, HumanBodyBones.RightToes, HumanBodyBones.LeftToes }
                    .Select(b => Animator.GetBoneTransform(b)).Where(t => t != null).ToArray();
                feet = new[] { HumanBodyBones.RightFoot, HumanBodyBones.LeftFoot, HumanBodyBones.RightToes, HumanBodyBones.LeftToes }
                    .Select(b => Animator.GetBoneTransform(b)).Where(t => t != null).ToArray();
            }
            if (hips == null) hips = Go.transform;
            if (limbs == null) limbs = new Transform[0];
            if (feet == null) feet = new Transform[0];

            var skip = new HashSet<Renderer>();
            foreach (var lg in Go.GetComponentsInChildren<LODGroup>(true))
            {
                var lods = lg.GetLODs();
                for (int i = 1; i < lods.Length; i++)
                    foreach (var r in lods[i].renderers)
                        if (r != null) skip.Add(r);
            }

            foreach (var r in Go.GetComponentsInChildren<Renderer>(false))
            {
                if (!r.enabled || skip.Contains(r) || r.shadowCastingMode == ShadowCastingMode.ShadowsOnly) continue;
                var d = new S2DDraw { Renderer = r };
                if (r is SkinnedMeshRenderer smr)
                {
                    if (smr.sharedMesh == null) continue;
                    d.Skinned = smr;
                    d.Shared = smr.sharedMesh;
                    d.Baked = new Mesh { name = smr.sharedMesh.name + " (baked)", hideFlags = HideFlags.HideAndDontSave };
                }
                else if (r is MeshRenderer)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    d.Shared = mf.sharedMesh;
                }
                else continue;

                var mats = r.sharedMaterials;
                int subs = Mathf.Min(d.Shared.subMeshCount, mats.Length);
                d.Opaque = new Material[subs];
                d.Blend = new Material[subs];
                bool any = false;
                for (int s = 0; s < subs; s++)
                {
                    if (mats[s] == null) continue;
                    rig.MaterialsFor(mats[s], job.Tint, job.Skin, r.name, out d.Opaque[s], out d.Blend[s]);
                    any |= d.Opaque[s] != null || d.Blend[s] != null;
                }
                if (any) Draws.Add(d);
                else if (d.Baked != null) Object.DestroyImmediate(d.Baked);
            }
        }

        public void SetYaw(float yaw) => Go.transform.SetPositionAndRotation(Origin, Quaternion.Euler(0f, yaw, 0f));

        public void Use(AnimationClip clip)
        {
            current = clip;
            if (Animator == null || clip == null) return;
            if (!hasGraph)
            {
                graph = PlayableGraph.Create("Smile2D capture");
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                output = AnimationPlayableOutput.Create(graph, "pose", Animator);
                hasGraph = true;
            }
            if (playable.IsValid()) playable.Destroy();
            playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(IsHuman);
            output.SetSourcePlayable(playable);
        }

        public void Sample(float t)
        {
            if (current == null) return;
            if (Animator != null && hasGraph && playable.IsValid())
            {
                playable.SetTime(t);
                playable.SetTime(t);
                graph.Evaluate(0f);
            }
            else
            {
                current.SampleAnimation(Go, t);
            }
        }

        /// <summary>Skins every mesh on the CPU for the current pose and measures it (relative to Origin).</summary>
        public void Bake()
        {
            MinX = MinY = float.MaxValue;
            MaxX = MaxY = float.MinValue;
            foreach (var d in Draws)
            {
                if (d.Skinned != null)
                {
                    d.Skinned.BakeMesh(d.Baked, true);
                    if (!d.MatrixChecked) { d.UseFullMatrix = PickMatrix(d); d.MatrixChecked = true; }
                    var t = d.Skinned.transform;
                    d.M = d.UseFullMatrix ? t.localToWorldMatrix : Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                    d.Verts = d.Baked.vertices;
                }
                else
                {
                    d.M = d.Renderer.transform.localToWorldMatrix;
                    if (d.Verts == null) d.Verts = StaticVerts(d.Shared);
                }
                var m = d.M;
                foreach (var v in d.Verts)
                {
                    var p = m.MultiplyPoint3x4(v) - Origin;
                    if (p.x < MinX) MinX = p.x;
                    if (p.x > MaxX) MaxX = p.x;
                    if (p.y < MinY) MinY = p.y;
                    if (p.y > MaxY) MaxY = p.y;
                }
            }
            if (MinX > MaxX) { MinX = MinY = 0f; MaxX = MaxY = 1f; }
        }

        private static Vector3[] StaticVerts(Mesh mesh)
        {
            try
            {
                var v = mesh.vertices;
                if (v != null && v.Length > 0) return v;
            }
            catch { /* fall back to the bounds */ }
            var b = mesh.bounds;
            var c = new Vector3[8];
            for (int i = 0; i < 8; i++)
                c[i] = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            return c;
        }

        /// <summary>BakeMesh output space differs between versions; pick the matrix that puts the mesh around its bones.</summary>
        private static bool PickMatrix(S2DDraw d)
        {
            var t = d.Skinned.transform;
            if ((t.lossyScale - Vector3.one).sqrMagnitude < 1e-6f) return true;
            var bones = d.Skinned.bones;
            bool has = false;
            var bb = new Bounds();
            foreach (var b in bones)
            {
                if (b == null) continue;
                if (!has) { bb = new Bounds(b.position, Vector3.zero); has = true; }
                else bb.Encapsulate(b.position);
            }
            if (!has || bb.size.sqrMagnitude < 1e-8f) return true;
            d.Baked.RecalculateBounds();
            var mb = d.Baked.bounds;
            float Score(Matrix4x4 m)
            {
                var c = m.MultiplyPoint3x4(mb.center);
                var e = m.MultiplyVector(mb.extents);
                float size = Mathf.Max(e.magnitude * 2f, 1e-5f);
                float bs = Mathf.Max(bb.size.magnitude, 1e-5f);
                return (c - bb.center).magnitude / bs + Mathf.Abs(Mathf.Log(size / bs));
            }
            return Score(t.localToWorldMatrix) <= Score(Matrix4x4.TRS(t.position, t.rotation, Vector3.one));
        }

        public Vector3 HipsRel() => hips.position - Origin;

        public float MaxLimbX()
        {
            float x = float.MinValue;
            foreach (var l in limbs) x = Mathf.Max(x, l.position.x - Origin.x);
            return limbs.Length > 0 ? x : MaxX;
        }

        /// <summary>For jumps: start just before the feet leave the ground.</summary>
        public float FindTakeoff(AnimationClip clip)
        {
            if (feet.Length == 0 || clip == null) return 0f;
            float Lowest() => feet.Min(f => f.position.y);
            Sample(0f);
            float baseY = Lowest();
            for (float t = 1f / 30f; t < clip.length; t += 1f / 30f)
            {
                Sample(t);
                if (Lowest() > baseY + 0.08f) return Mathf.Max(0f, t - 0.12f);
            }
            return 0f;
        }

        public void Dispose()
        {
            if (hasGraph && graph.IsValid()) graph.Destroy();
            foreach (var d in Draws)
                if (d.Baked != null) Object.DestroyImmediate(d.Baked);
            if (Go != null) Object.DestroyImmediate(Go);
        }
    }

    // ------------------------------------------------------------------ GPU side

    internal sealed class S2DRig : IDisposable
    {
        private readonly Shader shader;
        private readonly Material down;
        private readonly Dictionary<string, Material> flat = new Dictionary<string, Material>();
        private readonly Dictionary<(Material, Color, string), (Material, Material)> cache = new Dictionary<(Material, Color, string), (Material, Material)>();
        private readonly List<Object> owned = new List<Object>();
        private readonly Mesh quad;
        private RenderTexture big, small;
        private Texture2D read;
        private readonly bool half;

        private bool gpuProj, flipY, cullFlip;
        private float faceSign = 1f, clearDepth = 1f;
        private CompareFunction zTest = CompareFunction.LessEqual;

        private static readonly string[] SkipTransparent = { "cornea", "tear", "occlusion", "moisture", "lens", "glass", "eye" };

        public S2DRig(Shader shader)
        {
            this.shader = shader;
            down = Own(new Material(shader) { name = "S2D downsample" });
            half = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf);
            quad = Own(new Mesh { name = "S2D quad" });
            quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0), new Vector3(-0.5f, 0.5f, 0), new Vector3(0.5f, 0.5f, 0), new Vector3(0.5f, -0.5f, 0) };
            quad.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            quad.RecalculateBounds();
        }

        private T Own<T>(T o) where T : Object
        {
            o.hideFlags = HideFlags.HideAndDontSave;
            owned.Add(o);
            return o;
        }

        public void Dispose()
        {
            foreach (var o in owned) if (o != null) Object.DestroyImmediate(o);
            owned.Clear();
            ReleaseTargets();
        }

        private void ReleaseTargets()
        {
            if (big != null) { big.Release(); Object.DestroyImmediate(big); big = null; }
            if (small != null) { small.Release(); Object.DestroyImmediate(small); small = null; }
            if (read != null) { Object.DestroyImmediate(read); read = null; }
        }

        private void EnsureTargets(int w, int h, int ss)
        {
            if (small != null && small.width == w && small.height == h && big.width == w * ss && big.height == h * ss) return;
            ReleaseTargets();
            var fmt = half ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.ARGB32;
            big = new RenderTexture(w * ss, h * ss, 24, fmt, RenderTextureReadWrite.Linear)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, antiAliasing = 1, hideFlags = HideFlags.HideAndDontSave, name = "S2D big" };
            big.Create();
            small = new RenderTexture(w, h, 0, fmt, RenderTextureReadWrite.Linear)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, antiAliasing = 1, hideFlags = HideFlags.HideAndDontSave, name = "S2D small" };
            small.Create();
            read = new Texture2D(w, h, half ? TextureFormat.RGBAHalf : TextureFormat.RGBA32, false, true) { hideFlags = HideFlags.HideAndDontSave };
        }

        // ---- materials

        public void MaterialsFor(Material src, Color tint, string skin, string rendererName, out Material opaque, out Material blend)
        {
            var key = (src, tint, skin ?? "");
            if (cache.TryGetValue(key, out var pair)) { opaque = pair.Item1; blend = pair.Item2; return; }
            opaque = null; blend = null;

            bool transparent = Num(src, 0f, "_SurfaceType", "_Surface") > 0.5f || src.renderQueue > 2500 || src.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT");
            string lname = (src.name + " " + rendererName).ToLowerInvariant();
            if (transparent && SkipTransparent.Any(lname.Contains))
            {
                cache[key] = (null, null);
                return;
            }

            var m = Own(new Material(shader) { name = "S2D " + src.name });
            var albedo = FindAlbedo(src, out string albedoProp);
            var skinTex = string.IsNullOrEmpty(skin) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>(skin);
            if (skinTex != null)
            {
                m.SetTexture("_MainTex", skinTex);
                m.SetColor("_Color", tint);
            }
            else if (albedo != null)
            {
                m.SetTexture("_MainTex", albedo);
                m.SetTextureScale("_MainTex", src.GetTextureScale(albedoProp));
                m.SetTextureOffset("_MainTex", src.GetTextureOffset(albedoProp));
            }
            if (skinTex == null)
            {
                Color baseCol = Col(src, Color.white, "_BaseColor", "_Color", "_MainColor", "_Tint", "_TintColor");
                m.SetColor("_Color", baseCol * tint);
            }

            var normal = Tex(src, "_NormalMap", "_BumpMap", "_Normal", "_NormalTex");
            if (normal != null)
            {
                m.SetTexture("_BumpMap", normal);
                m.SetFloat("_HasBump", 1f);
                m.SetFloat("_BumpScale", Num(src, 1f, "_NormalScale", "_BumpScale"));
            }

            var mask = Tex(src, "_MaskMap");
            if (mask != null)
            {
                m.SetTexture("_MaskTex", mask);
                m.SetFloat("_HasMask", 1f);
                m.SetVector("_MetalRemap", new Vector4(Num(src, 0f, "_MetallicRemapMin"), Num(src, 1f, "_MetallicRemapMax")));
                m.SetVector("_AORemap", new Vector4(Num(src, 0f, "_AORemapMin"), Num(src, 1f, "_AORemapMax")));
                m.SetVector("_SmoothRemap", new Vector4(Num(src, 0f, "_SmoothnessRemapMin"), Num(src, 1f, "_SmoothnessRemapMax")));
            }
            else
            {
                var mg = Tex(src, "_MetallicGlossMap");
                if (mg != null)
                {
                    m.SetTexture("_MaskTex", mg);
                    m.SetFloat("_HasMask", 1f);
                    m.SetVector("_MetalRemap", new Vector4(0f, 1f));
                    m.SetVector("_AORemap", new Vector4(1f, 1f));
                    m.SetVector("_SmoothRemap", new Vector4(0f, Num(src, 1f, "_GlossMapScale", "_Smoothness")));
                }
            }
            m.SetFloat("_Metallic", Num(src, 0f, "_Metallic"));
            m.SetFloat("_Smoothness", Mathf.Clamp(Num(src, 0.4f, "_Smoothness", "_Glossiness"), 0f, 0.9f));

            var emisTex = Tex(src, "_EmissiveColorMap", "_EmissionMap");
            Color emis = Col(src, Color.black, "_EmissiveColor", "_EmissionColor");
            if (MaxC(emis) < 0.001f) emis = Col(src, Color.black, "_EmissiveColorLDR");
            bool legacyEmission = src.HasProperty("_EmissionColor") && !src.HasProperty("_EmissiveColor");
            if (legacyEmission && !src.IsKeywordEnabled("_EMISSION")) emis = Color.black;
            float mx = MaxC(emis);
            if (mx > 1f) emis /= mx;
            emis.a = 1f;
            if (mx > 0.001f)
            {
                if (emisTex != null) m.SetTexture("_EmissionTex", emisTex);
                m.SetColor("_EmissionColor", emis);
            }
            else m.SetColor("_EmissionColor", Color.clear);

            bool cutout = Num(src, 0f, "_AlphaCutoffEnable", "_AlphaClip", "_AlphaTest") > 0.5f || src.IsKeywordEnabled("_ALPHATEST_ON") ||
                          (src.renderQueue >= 2450 && src.renderQueue <= 2500);
            float cutoff = Num(src, 0.5f, "_AlphaCutoff", "_Cutoff");
            bool twoSided = Num(src, 0f, "_DoubleSidedEnable") > 0.5f || src.IsKeywordEnabled("_DOUBLESIDED_ON") ||
                            (src.HasProperty("_CullMode") && src.GetFloat("_CullMode") < 0.5f) ||
                            (src.HasProperty("_Cull") && src.GetFloat("_Cull") < 0.5f);

            var cull = twoSided ? CullMode.Off : (cullFlip ? CullMode.Front : CullMode.Back);
            SetState(m, cull, zTest, true, BlendMode.One, BlendMode.Zero);
            m.SetFloat("_FaceSign", faceSign);
            m.SetFloat("_Blend01", 0f);

            if (transparent)
            {
                m.SetFloat("_Cutoff", 0.6f);
                var b = Own(new Material(m) { name = m.name + " (blend)" });
                b.SetFloat("_Cutoff", 0.004f);
                b.SetFloat("_Blend01", 1f);
                SetState(b, cull, zTest == CompareFunction.LessEqual ? CompareFunction.Less : CompareFunction.Greater, false, BlendMode.One, BlendMode.OneMinusSrcAlpha);
                opaque = m;
                blend = b;
            }
            else
            {
                m.SetFloat("_Cutoff", cutout ? cutoff : -1f);
                opaque = m;
            }
            cache[key] = (opaque, blend);
        }

        private static void SetState(Material m, CullMode cull, CompareFunction z, bool zWrite, BlendMode src, BlendMode dst)
        {
            m.SetFloat("_Cull", (float)cull);
            m.SetFloat("_ZTest", (float)z);
            m.SetFloat("_ZWrite", zWrite ? 1f : 0f);
            m.SetFloat("_SrcBlend", (float)src);
            m.SetFloat("_DstBlend", (float)dst);
        }

        private static Texture FindAlbedo(Material src, out string prop)
        {
            foreach (string p in new[] { "_BaseColorMap", "_BaseMap", "_MainTex", "_Albedo", "_AlbedoMap", "_Diffuse", "_DiffuseMap", "_BaseTexture", "_ColorMap" })
            {
                if (!src.HasProperty(p)) continue;
                var t = src.GetTexture(p);
                if (t != null) { prop = p; return t; }
            }
            foreach (string p in src.GetTexturePropertyNames())
            {
                string l = p.ToLowerInvariant();
                if (!(l.Contains("albedo") || l.Contains("base") || l.Contains("diffuse") || l.Contains("color") || l.Contains("main"))) continue;
                if (l.Contains("normal") || l.Contains("mask") || l.Contains("emiss") || l.Contains("detail") || l.Contains("height") ||
                    l.Contains("metal") || l.Contains("rough") || l.Contains("spec") || l.Contains("occl") || l.Contains("bump")) continue;
                var t = src.GetTexture(p);
                if (t != null) { prop = p; return t; }
            }
            prop = "_MainTex";
            return null;
        }

        private static Texture Tex(Material m, params string[] names)
        {
            foreach (string n in names)
                if (m.HasProperty(n))
                {
                    var t = m.GetTexture(n);
                    if (t != null) return t;
                }
            return null;
        }

        private static float Num(Material m, float fallback, params string[] names)
        {
            foreach (string n in names)
                if (m.HasProperty(n)) return m.GetFloat(n);
            return fallback;
        }

        private static Color Col(Material m, Color fallback, params string[] names)
        {
            foreach (string n in names)
                if (m.HasProperty(n)) return m.GetColor(n);
            return fallback;
        }

        private static float MaxC(Color c) => Mathf.Max(c.r, Mathf.Max(c.g, c.b));

        // ---- drawing

        private Material Flat(CullMode cull, CompareFunction z, bool zWrite, bool facingTest)
        {
            string key = cull + "|" + z + "|" + zWrite + "|" + facingTest;
            if (flat.TryGetValue(key, out var m)) return m;
            m = Own(new Material(shader) { name = "S2D flat " + key });
            SetState(m, cull, z, zWrite, BlendMode.One, BlendMode.Zero);
            m.SetFloat("_Mode", facingTest ? 1f : 0f);
            flat[key] = m;
            return m;
        }

        private static void SetLights(CommandBuffer cmd)
        {
            cmd.SetGlobalVector("_S2D_KeyDir", new Vector3(0.45f, 0.80f, -0.55f).normalized);
            cmd.SetGlobalVector("_S2D_KeyCol", new Vector4(1.00f, 0.96f, 0.90f, 1f) * 0.95f);
            cmd.SetGlobalVector("_S2D_FillDir", new Vector3(-0.75f, 0.15f, -0.60f).normalized);
            cmd.SetGlobalVector("_S2D_FillCol", new Vector4(0.62f, 0.70f, 0.90f, 1f) * 0.33f);
            cmd.SetGlobalVector("_S2D_RimDir", new Vector3(-0.60f, 0.40f, 0.70f).normalized);
            cmd.SetGlobalVector("_S2D_RimCol", new Vector4(0.80f, 0.88f, 1.00f, 1f) * 0.55f);
            cmd.SetGlobalVector("_S2D_Sky", new Vector4(0.40f, 0.44f, 0.52f, 1f));
            cmd.SetGlobalVector("_S2D_Ground", new Vector4(0.22f, 0.19f, 0.17f, 1f));
            cmd.SetGlobalVector("_S2D_Params", new Vector4(S2DSettings.Toon, 3f, 0.8f, 1.08f));
        }

        /// <summary>Draws into the supersampled target, resolves it and returns premultiplied linear pixels.</summary>
        private Color[] Execute(Rect canvas, float ppm, int ss, Action<CommandBuffer> draw)
        {
            int w = Mathf.Max(1, Mathf.RoundToInt(canvas.width * ppm));
            int h = Mathf.Max(1, Mathf.RoundToInt(canvas.height * ppm));
            EnsureTargets(w, h, ss);

            var cmd = new CommandBuffer { name = "Smile2D capture" };
            ShaderUtil.SetAsyncCompilation(cmd, false);
            cmd.SetRenderTarget(big);
            cmd.ClearRenderTarget(true, true, new Color(0f, 0f, 0f, 0f), clearDepth);
            var camPos = S2DInstance.Origin + new Vector3(0f, 0f, -20f);
            var view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(camPos, Quaternion.identity, Vector3.one).inverse;
            var proj = Matrix4x4.Ortho(canvas.xMin, canvas.xMax, canvas.yMin, canvas.yMax, 0.05f, 60f);
            if (gpuProj) proj = GL.GetGPUProjectionMatrix(proj, true);
            cmd.SetViewProjectionMatrices(view, proj);
            SetLights(cmd);
            draw(cmd);
            down.SetFloat("_SS", ss);
            cmd.Blit(big, small, down, 2);
            Graphics.ExecuteCommandBuffer(cmd);
            cmd.Release();

            var prev = RenderTexture.active;
            RenderTexture.active = small;
            read.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
            read.Apply(false);
            RenderTexture.active = prev;
            return read.GetPixels();
        }

        public Color32[] Render(S2DInstance inst, Vector3 offset, Rect canvas, float ppm, int ss)
        {
            var shift = Matrix4x4.Translate(offset);
            var px = Execute(canvas, ppm, ss, cmd =>
            {
                var blends = new List<(Mesh mesh, Matrix4x4 m, Material mat, int sub, float z)>();
                foreach (var d in inst.Draws)
                {
                    var mesh = d.Baked != null ? d.Baked : d.Shared;
                    var m = shift * d.M;
                    for (int s = 0; s < d.Opaque.Length; s++)
                    {
                        if (d.Opaque[s] != null) cmd.DrawMesh(mesh, m, d.Opaque[s], s, 0);
                        if (d.Blend[s] != null) blends.Add((mesh, m, d.Blend[s], s, m.MultiplyPoint3x4(mesh.bounds.center).z));
                    }
                }
                foreach (var b in blends.OrderByDescending(b => b.z)) cmd.DrawMesh(b.mesh, b.m, b.mat, b.sub, 0);
            });
            int w = small.width, h = small.height;
            var img = ToStraightSrgb(px, w, h, flipY);
            AddOutline(img, w, h, S2DSettings.Outline);
            return img;
        }

        private static Color32[] ToStraightSrgb(Color[] px, int w, int h, bool flip)
        {
            var o = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                int src = (flip ? h - 1 - y : y) * w, dst = y * w;
                for (int x = 0; x < w; x++)
                {
                    var c = px[src + x];
                    float a = Mathf.Clamp01(c.a);
                    if (a < 0.002f) { o[dst + x] = new Color32(0, 0, 0, 0); continue; }
                    o[dst + x] = new Color32(
                        ToByte(Mathf.LinearToGammaSpace(Mathf.Clamp01(c.r / a))),
                        ToByte(Mathf.LinearToGammaSpace(Mathf.Clamp01(c.g / a))),
                        ToByte(Mathf.LinearToGammaSpace(Mathf.Clamp01(c.b / a))),
                        ToByte(a));
                }
            }
            return o;
        }

        private static byte ToByte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);

        /// <summary>Soft dark outline behind the character (dilated alpha), for readability on busy backgrounds.</summary>
        private static void AddOutline(Color32[] img, int w, int h, int r)
        {
            if (r <= 0) return;
            var a = new byte[w * h];
            var tmp = new byte[w * h];
            for (int i = 0; i < a.Length; i++) a[i] = img[i].a;
            for (int y = 0; y < h; y++)
            {
                int row = y * w;
                for (int x = 0; x < w; x++)
                {
                    byte m = 0;
                    int x0 = Mathf.Max(0, x - r), x1 = Mathf.Min(w - 1, x + r);
                    for (int k = x0; k <= x1; k++) if (a[row + k] > m) m = a[row + k];
                    tmp[row + x] = m;
                }
            }
            const float olR = 0.09f * 255f, olG = 0.07f * 255f, olB = 0.11f * 255f;
            for (int x = 0; x < w; x++)
                for (int y = 0; y < h; y++)
                {
                    byte m = 0;
                    int y0 = Mathf.Max(0, y - r), y1 = Mathf.Min(h - 1, y + r);
                    for (int k = y0; k <= y1; k++) if (tmp[k * w + x] > m) m = tmp[k * w + x];
                    if (m == 0) continue;
                    int i = y * w + x;
                    var s = img[i];
                    if (s.a == 255) continue;
                    float sa = s.a / 255f, oa = m / 255f * 0.92f;
                    float outA = sa + oa * (1f - sa);
                    if (outA <= 0f) continue;
                    float k1 = sa / outA, k2 = oa * (1f - sa) / outA;
                    img[i] = new Color32(
                        (byte)Mathf.Clamp(s.r * k1 + olR * k2, 0, 255),
                        (byte)Mathf.Clamp(s.g * k1 + olG * k2, 0, 255),
                        (byte)Mathf.Clamp(s.b * k1 + olB * k2, 0, 255),
                        ToByte(outA));
                }
        }

        // ---- calibration: how this GPU/API wants matrices, depth, culling and readback

        public bool Calibrate(StringBuilder log)
        {
            var canvas = Rect.MinMaxRect(-1f, -1f, 1f, 1f);
            const float ppm = 32f;   // 64 x 64
            var o = S2DInstance.Origin;
            var red = new MaterialPropertyBlock(); red.SetColor("_Color", Color.red);
            var green = new MaterialPropertyBlock(); green.SetColor("_Color", Color.green);
            var blue = new MaterialPropertyBlock(); blue.SetColor("_Color", Color.blue);
            Matrix4x4 Q(float x, float y, float z, float size) => Matrix4x4.TRS(o + new Vector3(x, y, z), Quaternion.identity, new Vector3(size, size, 1f));
            bool Is(Color c, Color want) => Mathf.Abs(c.r - want.r) < 0.3f && Mathf.Abs(c.g - want.g) < 0.3f && Mathf.Abs(c.b - want.b) < 0.3f && c.a > 0.7f;
            Color At(Color[] px, float wx, float wy) => px[Mathf.Clamp((int)((wy + 1f) * ppm), 0, 63) * 64 + Mathf.Clamp((int)((wx + 1f) * ppm), 0, 63)];

            bool found = false;
            foreach (bool gpu in new[] { false, true })
            {
                gpuProj = gpu;
                clearDepth = 1f;
                var px = Execute(canvas, ppm, 2, cmd => cmd.DrawMesh(quad, Q(-0.5f, 0.5f, 0f, 1f), Flat(CullMode.Off, CompareFunction.Always, false, false), 0, 1, red));
                bool tl = Is(At(px, -0.5f, 0.5f), Color.red), bl = Is(At(px, -0.5f, -0.5f), Color.red);
                if (tl || bl) { flipY = bl && !tl; found = true; break; }
            }
            if (!found) { log.AppendLine("calibration: nothing was drawn"); return false; }

            bool depthOk = false;
            foreach (var (z, cd) in new[] { (CompareFunction.LessEqual, 1f), (CompareFunction.GreaterEqual, 0f), (CompareFunction.LessEqual, 0f), (CompareFunction.GreaterEqual, 1f) })
            {
                clearDepth = cd;
                var mat = Flat(CullMode.Off, z, true, false);
                var px = Execute(canvas, ppm, 2, cmd =>
                {
                    cmd.DrawMesh(quad, Q(0f, 0f, -1f, 0.6f), mat, 0, 1, green);
                    cmd.DrawMesh(quad, Q(0f, 0f, 1f, 1.2f), mat, 0, 1, blue);
                });
                if (Is(At(px, 0f, 0f), Color.green) && Is(At(px, 0.45f, 0f), Color.blue))
                {
                    zTest = z;
                    depthOk = true;
                    break;
                }
            }
            if (!depthOk)
            {
                log.AppendLine("calibration: depth test could not be verified, using defaults");
                zTest = CompareFunction.LessEqual;
                clearDepth = 1f;
            }

            {
                var px = Execute(canvas, ppm, 2, cmd => cmd.DrawMesh(quad, Q(0f, 0f, 0f, 1f), Flat(CullMode.Back, CompareFunction.Always, false, false), 0, 1, red));
                cullFlip = !Is(At(px, 0f, 0f), Color.red);
            }

            {
                var px = Execute(canvas, ppm, 2, cmd => cmd.DrawMesh(quad, Q(0f, 0f, 0f, 1f), Flat(CullMode.Off, CompareFunction.Always, false, true), 0, 1));
                faceSign = Is(At(px, 0f, 0f), Color.green) ? -1f : 1f;
            }

            log.AppendLine("calibration: gpuProj=" + gpuProj + " flipY=" + flipY + " zTest=" + zTest + " clearDepth=" + clearDepth +
                           " cullFlip=" + cullFlip + " faceSign=" + faceSign + " halfFloat=" + half);
            return true;
        }
    }

    // ------------------------------------------------------------------ extra Mixamo clips

    internal static class S2DExtras
    {
        /// <summary>FBX files dropped into Extra2D are set to Humanoid with Alex's avatar so they retarget to everyone.</summary>
        public static void Setup(StringBuilder log)
        {
            if (!AssetDatabase.IsValidFolder(S2DJobs.ExtraDir)) return;
            var avatar = AssetDatabase.LoadAllAssetsAtPath(S2DJobs.AlexAvatarFbx).OfType<Avatar>().FirstOrDefault(a => a.isHuman);
            if (avatar == null) { log.AppendLine("Extra2D: Alex avatar not found, extra clips left as they are"); return; }
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { S2DJobs.ExtraDir }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!(AssetImporter.GetAtPath(path) is ModelImporter mi)) continue;
                if (mi.animationType == ModelImporterAnimationType.Human && mi.avatarSetup == ModelImporterAvatarSetup.CopyFromOther && mi.sourceAvatar == avatar) continue;
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                mi.sourceAvatar = avatar;
                mi.importAnimation = true;
                var clips = mi.clipAnimations;
                if (clips == null || clips.Length == 0) clips = mi.defaultClipAnimations;
                string stem = Path.GetFileNameWithoutExtension(path);
                for (int i = 0; i < clips.Length; i++)
                {
                    clips[i].name = clips.Length == 1 ? stem : stem + "_" + i;
                    clips[i].lockRootRotation = true;
                    clips[i].keepOriginalOrientation = true;
                    clips[i].lockRootHeightY = true;
                    clips[i].keepOriginalPositionY = true;
                }
                mi.clipAnimations = clips;
                mi.SaveAndReimport();
                log.AppendLine("Extra2D: set up " + path + " as Humanoid (Alex avatar)");
            }
        }

        /// <summary>Kenney animated characters: models and their clips become Humanoid so they share animations with the Smile cast.</summary>
        public static void SetupKenney(StringBuilder log)
        {
            string dir = S2DJobs.KenneyDir;
            if (!AssetDatabase.IsValidFolder(dir)) return;
            string basePath = dir + "/Models/character-medium.fbx";
            var importers = AssetDatabase.FindAssets("t:Model", new[] { dir }).Select(AssetDatabase.GUIDToAssetPath)
                .Select(p => AssetImporter.GetAtPath(p) as ModelImporter).Where(mi => mi != null).ToList();
            // models first: each gets its own avatar
            foreach (var mi in importers.Where(i => i.assetPath.Contains("/Models/")))
            {
                if (mi.animationType == ModelImporterAnimationType.Human && mi.avatarSetup == ModelImporterAvatarSetup.CreateFromThisModel) continue;
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                mi.SaveAndReimport();
                log.AppendLine("Kenney: " + mi.assetPath + " set to Humanoid");
            }
            var avatar = AssetDatabase.LoadAllAssetsAtPath(basePath).OfType<Avatar>().FirstOrDefault();
            if (avatar == null || !avatar.isHuman) { log.AppendLine("Kenney: no valid humanoid avatar on " + basePath); return; }
            foreach (var mi in importers.Where(i => i.assetPath.Contains("/Animations/")))
            {
                if (mi.animationType == ModelImporterAnimationType.Human && mi.sourceAvatar == avatar) continue;
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                mi.sourceAvatar = avatar;
                mi.importAnimation = true;
                var clips = mi.clipAnimations;
                if (clips == null || clips.Length == 0) clips = mi.defaultClipAnimations;
                foreach (var c in clips)
                {
                    c.lockRootRotation = true;
                    c.keepOriginalOrientation = true;
                    c.lockRootHeightY = true;
                    c.keepOriginalPositionY = true;
                }
                mi.clipAnimations = clips;
                mi.SaveAndReimport();
                log.AppendLine("Kenney: " + mi.assetPath + " set to Humanoid (shared avatar)");
            }
        }

        public static AnimationClip Find(string keyword)
        {
            keyword = keyword.ToLowerInvariant();
            var folders = new[] { S2DJobs.ExtraDir, "Assets/SmileCharacter/Mixamo" }.Where(AssetDatabase.IsValidFolder).ToArray();
            if (folders.Length == 0) return null;
            var paths = AssetDatabase.FindAssets("t:Model", folders).Concat(AssetDatabase.FindAssets("t:AnimationClip", folders))
                .Select(AssetDatabase.GUIDToAssetPath).Distinct()
                .Where(p => Path.GetFileNameWithoutExtension(p).ToLowerInvariant().Contains(keyword))
                .OrderBy(p => p.StartsWith(S2DJobs.ExtraDir, StringComparison.Ordinal) ? 0 : 1);
            foreach (string p in paths)
            {
                var clip = S2DRenderer.LoadClip(p, null);
                if (clip != null && clip.humanMotion) return clip;
            }
            return null;
        }
    }
}
