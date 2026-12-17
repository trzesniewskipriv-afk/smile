// Tools > Smile Cyberfarm > 11. Bring idle robots to life
// Fixes the farm robots that stood still in Play mode (found with the robot diagnostics):
//  - YardSphereBot: its idle controller had lost its clip (empty state)        -> the working robotSphere idle/walk controller
//  - SpecimenScout: played a one-shot attack once and froze                     -> the scout bot's looping idle controller
//  - LabAndroid:    default state was a T-pose (overrode the arms-down pose)    -> humanoid idle that looks around
//  - ScarecrowBot:  had no Animator controller at all                           -> same humanoid look-around idle
//  - Animators sitting one level too high (on an empty parent, so the clip's bone paths don't resolve - the ISO mechs):
//    moved onto the model object the clip was made for. Checked for every farm robot and every wanderer.
//  - every farm robot (not the 40 wanderers) is set to Always Animate: there are only ~20 and culling froze some in plain view.
// Saves the scene. Undo with Ctrl+Z.
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SmileFarm.EditorTools
{
    public static class CyberfarmRobotLife
    {
        const string RootName = "MadScientistCyberfarm";

        public static void Run()
        {
            var root = GameObject.Find(RootName);
            if (!root) { Debug.LogWarning($"[Cyberfarm] '{RootName}' not found in the open scene."); return; }
            var log = new StringBuilder("[Cyberfarm] Bring idle robots to life\n");

            var sphere = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/SmileFarm/Animators/Wander_robotSphere.controller");
            var scout = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/SmileFarm/Animators/Wander_SR_01_Scout_Bot.controller");
            var look = CyberfarmBuild.MakeController("Clip_Humanoid_IdleLook", "Assets/SmileCharacter/Mixamo/Smile/loco_idle_look.fbx", null);

            Assign(root, "YardSphereBot", sphere, log);
            Assign(root, "SpecimenScout", scout, log);
            Assign(root, "LabAndroid", look, log);
            Assign(root, "ScarecrowBot", look, log);

            int moved = 0;
            foreach (var a in root.GetComponentsInChildren<Animator>(true).ToList())
                if (Rebind(a, log) != a) moved++;
            log.AppendLine($"  {moved} Animator(s) moved onto the model their clips belong to");

            int n = 0;
            foreach (var a in root.GetComponentsInChildren<Animator>(true))
            {
                if (a.GetComponentInParent<SFLostRobot>() != null) continue;      // wanderers keep culling (40 of them, they move anyway)
                if (a.cullingMode == AnimatorCullingMode.AlwaysAnimate) continue;
                Undo.RecordObject(a, "Robot culling");
                a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                if (PrefabUtility.IsPartOfPrefabInstance(a)) PrefabUtility.RecordPrefabInstancePropertyModifications(a);   // or the change is lost on save
                n++;
            }
            log.AppendLine($"  {n} farm Animators set to Always Animate");

            EditorSceneManager.MarkSceneDirty(root.scene);
            EditorSceneManager.SaveScene(root.scene);
            log.AppendLine("  scene saved");
            Debug.Log(log.ToString());
        }

        /// <summary>Fraction of the controller's transform curves whose bone path exists under 't' (-1 = nothing to check).</summary>
        static float Resolve(Transform t, List<string> paths)
        {
            if (paths.Count == 0) return -1f;
            int ok = 0;
            foreach (var p in paths) if (t.Find(p) != null) ok++;
            return ok / (float)paths.Count;
        }

        /// <summary>
        /// If the Animator's clips can't find their bones from where it sits, moves it to the descendant they do resolve from
        /// (same controller and settings). Returns the Animator now in use.
        /// </summary>
        public static Animator Rebind(Animator a, StringBuilder log = null)
        {
            if (a == null || a.runtimeAnimatorController == null || a.avatar != null && a.avatar.isHuman) return a;
            var paths = new HashSet<string>();
            foreach (var clip in a.runtimeAnimatorController.animationClips)
                if (clip) foreach (var b in AnimationUtility.GetCurveBindings(clip)) if (b.type == typeof(Transform) && !string.IsNullOrEmpty(b.path)) paths.Add(b.path);
            var list = paths.ToList();
            float here = Resolve(a.transform, list);
            if (here < 0f || here >= 0.5f) return a;

            Transform best = null; float bestScore = here;
            var queue = new Queue<(Transform t, int depth)>();
            foreach (Transform c in a.transform) queue.Enqueue((c, 1));
            while (queue.Count > 0)
            {
                var (t, d) = queue.Dequeue();
                float r = Resolve(t, list);
                if (r > bestScore + 0.25f) { bestScore = r; best = t; }
                if (d < 3) foreach (Transform c in t) queue.Enqueue((c, d + 1));
            }
            if (best == null || best.GetComponent<Animator>() != null) return a;

            var na = Undo.AddComponent<Animator>(best.gameObject);
            na.runtimeAnimatorController = a.runtimeAnimatorController;
            na.avatar = a.avatar;
            na.applyRootMotion = false;
            na.cullingMode = a.cullingMode;
            na.updateMode = a.updateMode;
            log?.AppendLine($"  moved Animator {a.name} -> {best.name}  (bones found {here:P0} -> {bestScore:P0})");
            // an Animator that came with the prefab can't be deleted from an instance: switch it off instead
            if (PrefabUtility.IsPartOfPrefabInstance(a) && !PrefabUtility.IsAddedComponentOverride(a))
            {
                Undo.RecordObject(a, "Disable misplaced Animator");
                a.enabled = false;
                PrefabUtility.RecordPrefabInstancePropertyModifications(a);
            }
            else Undo.DestroyObjectImmediate(a);
            return na;
        }

        static void Assign(GameObject root, string name, RuntimeAnimatorController ctrl, StringBuilder log)
        {
            var t = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(x => x.name == name);
            if (!t) { log.AppendLine($"  ?? {name} not found"); return; }
            if (!ctrl) { log.AppendLine($"  ?? no controller for {name}"); return; }
            var an = t.GetComponentInChildren<Animator>(true);
            if (!an) an = Undo.AddComponent<Animator>(t.gameObject);
            Undo.RecordObject(an, "Robot controller");
            an.runtimeAnimatorController = ctrl;
            an.applyRootMotion = false;
            an.enabled = true;
            an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            if (PrefabUtility.IsPartOfPrefabInstance(an)) PrefabUtility.RecordPrefabInstancePropertyModifications(an);
            log.AppendLine($"  {name}: {ctrl.name}");
        }
    }
}
