#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// TEMPORARY diagnostic (editor only): 6 s after Play starts, samples every robot Animator under the cyberfarm and the
    /// lost robots twice, 1 s apart, and writes SmileReports/cyberfarm/robot_diag.txt: does anything actually move,
    /// which controller / state / clip is playing, avatar, culling, and lost-robot state & speed.
    /// </summary>
    public class SFRobotDiagnostics : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var go = new GameObject("~RobotDiagnostics") { hideFlags = HideFlags.HideAndDontSave };
            go.AddComponent<SFRobotDiagnostics>();
        }

        IEnumerator Start()
        {
            yield return new WaitForSeconds(6f);
            var targets = new List<Animator>();
            foreach (var a in FindObjectsByType<Animator>(FindObjectsInactive.Include))
            {
                if (a == null || a.GetComponentInParent<SmileCharacter.PlayerController>() != null) continue;
                string path = Path(a.transform);
                if (path.Contains("MadScientistCyberfarm") || path.Contains("LostRobot")) targets.Add(a);
            }
            var robots = FindObjectsByType<SFLostRobot>(FindObjectsInactive.Include);

            var snap1 = new List<Quaternion[]>(); var pos1 = new List<Vector3[]>();
            foreach (var a in targets) { var tr = a.GetComponentsInChildren<Transform>(true); var q = new Quaternion[tr.Length]; var p = new Vector3[tr.Length]; for (int i = 0; i < tr.Length; i++) { q[i] = tr[i].localRotation; p[i] = tr[i].localPosition; } snap1.Add(q); pos1.Add(p); }
            var rpos = new Vector3[robots.Length]; for (int i = 0; i < robots.Length; i++) rpos[i] = robots[i].transform.position;

            yield return new WaitForSeconds(1f);

            var sb = new StringBuilder();
            sb.AppendLine($"Robot diagnostics  {System.DateTime.Now}   animators: {targets.Count}   lost robots: {robots.Length}");
            for (int k = 0; k < targets.Count; k++)
            {
                var a = targets[k];
                var tr = a.GetComponentsInChildren<Transform>(true);
                int moved = 0;
                for (int i = 0; i < tr.Length && i < snap1[k].Length; i++)
                    if (Quaternion.Angle(tr[i].localRotation, snap1[k][i]) > 0.05f || (tr[i].localPosition - pos1[k][i]).sqrMagnitude > 1e-8f) moved++;
                var st = a.isActiveAndEnabled && a.runtimeAnimatorController ? a.GetCurrentAnimatorStateInfo(0) : default;
                var clips = a.isActiveAndEnabled && a.runtimeAnimatorController ? a.GetCurrentAnimatorClipInfo(0) : new AnimatorClipInfo[0];
                string clip = clips.Length > 0 && clips[0].clip ? $"{clips[0].clip.name} len={clips[0].clip.length:0.00} loop={clips[0].clip.isLooping} legacy={clips[0].clip.legacy} curves={clips[0].clip.empty == false}" : "NO CLIP";
                int skinned = a.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length, meshes = a.GetComponentsInChildren<MeshRenderer>(true).Length;
                sb.AppendLine($"{(moved > 0 ? "MOVES " : "FROZEN")}  {Path(a.transform)}");
                sb.AppendLine($"     moved {moved}/{tr.Length} transforms | enabled={a.isActiveAndEnabled} ctrl={(a.runtimeAnimatorController ? a.runtimeAnimatorController.name : "NONE")} avatar={(a.avatar ? a.avatar.name + (a.avatar.isValid ? "" : " INVALID") + (a.avatar.isHuman ? " human" : " generic") : "none")} cull={a.cullingMode} speed={a.speed:0.00} skinned={skinned} meshes={meshes}");
                sb.AppendLine($"     state t={st.normalizedTime:0.00} len={st.length:0.00} | clip {clip} | hasBound={a.hasBoundPlayables}");
            }
            sb.AppendLine();
            for (int i = 0; i < robots.Length; i++)
            {
                var r = robots[i];
                float d = (r.transform.position - rpos[i]).magnitude;
                sb.AppendLine($"LostRobot {r.name}: moved {d:0.00} m in 1 s  active={r.isActiveAndEnabled}  pos={r.transform.position}");
            }
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "SmileReports", "cyberfarm"));
            Directory.CreateDirectory(dir);
            File.WriteAllText(System.IO.Path.Combine(dir, "robot_diag.txt"), sb.ToString());
            Debug.Log("[SmileFarm] robot diagnostics written to SmileReports/cyberfarm/robot_diag.txt");
        }

        static string Path(Transform t) { var s = t.name; for (var p = t.parent; p; p = p.parent) s = p.name + "/" + s; return s; }
    }
}
#endif
