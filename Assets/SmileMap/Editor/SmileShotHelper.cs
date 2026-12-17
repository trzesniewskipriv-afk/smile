#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace SmileMap.EditorTools
{
    /// <summary>Editor-only helper that points the Scene View at a spot from a side with a clear view (used for review screenshots).</summary>
    public static class SmileShotHelper
    {
        /// <param name="lowAngle">camera height above the target relative to distance (0.05 = almost ground level)</param>
        public static string Frame(Vector3 target, float dist, float lowAngle, float yawOffset = 0f)
        {
            var sv = SceneView.lastActiveSceneView; sv.orthographic = false;
            Vector3 best = Vector3.zero; float bestScore = float.MinValue;
            for (int i = 0; i < 16; i++)
            {
                float a = i * 22.5f + yawOffset;
                var dir = Quaternion.Euler(0, a, 0) * Vector3.forward;
                var cam = target + dir * dist + Vector3.up * dist * lowAngle;
                var t = Terrain.activeTerrains;
                float ground = float.MinValue;
                foreach (var tr in t) { var p = tr.transform.position; var s = tr.terrainData.size; if (cam.x >= p.x && cam.z >= p.z && cam.x < p.x + s.x && cam.z < p.z + s.z) ground = Mathf.Max(ground, tr.SampleHeight(cam) + p.y); }
                if (cam.y < ground + 1.5f) cam.y = ground + 1.5f;
                // clear line: sample terrain along the ray
                bool clear = true;
                for (float f = 0.05f; f < 0.95f; f += 0.05f)
                {
                    var q = Vector3.Lerp(cam, target, f);
                    foreach (var tr in t) { var p = tr.transform.position; var s = tr.terrainData.size; if (q.x >= p.x && q.z >= p.z && q.x < p.x + s.x && q.z < p.z + s.z && tr.SampleHeight(q) + p.y > q.y) clear = false; }
                }
                float score = (clear ? 1000 : 0) - (cam.y - target.y);
                if (score > bestScore) { bestScore = score; best = cam; }
            }
            var rot = Quaternion.LookRotation(target - best);
            sv.LookAtDirect(target, rot, 1f); float d1 = sv.cameraDistance;
            sv.LookAtDirect(target, rot, (best - target).magnitude / d1);
            sv.Repaint();
            return "cam " + best.ToString("F0") + (bestScore >= 0 ? " clear" : " BLOCKED");
        }
    }
}
#endif
