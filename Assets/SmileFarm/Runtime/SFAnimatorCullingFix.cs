using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileFarm
{
    /// <summary>
    /// Runs automatically when a scene loads (no component needed). An Animator set to "Cull Update Transforms" or
    /// "Cull Completely" only counts as visible through its SkinnedMeshRenderers. Robots, drones and mechs built from
    /// rigid parts parented to bones have none, so Unity treats them as always off screen and they never move -
    /// that froze most of the cyberfarm robots. Those Animators are switched to "Always Animate".
    /// </summary>
    public static class SFAnimatorCullingFix
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Init()
        {
            SceneManager.sceneLoaded -= OnLoaded;
            SceneManager.sceneLoaded += OnLoaded;
            FixAll();
        }

        static void OnLoaded(Scene s, LoadSceneMode m) => FixAll();

        public static int FixAll()
        {
            int n = 0;
            foreach (var a in Object.FindObjectsByType<Animator>(FindObjectsInactive.Include))
            {
                if (a == null || a.cullingMode == AnimatorCullingMode.AlwaysAnimate) continue;
                if (a.GetComponentInChildren<SkinnedMeshRenderer>(true) != null) continue;   // skinned: culling works, keep it
                a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                n++;
            }
#if UNITY_EDITOR || DEBUG
            if (n > 0) Debug.Log($"[SmileFarm] {n} Animator(s) without skinned meshes switched to Always Animate (culling froze them).");
#endif
            return n;
        }
    }
}
