using System;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace SmileDiagnostics
{
    /// <summary>Writes plain-text performance reports and counts the scene's expensive things.</summary>
    internal static class PerfReport
    {
        /// <summary>Editor: &lt;project&gt;/SmileDiagnosticsReports (outside Assets, so Unity never imports it). Builds: persistentDataPath.</summary>
        public static string Folder =>
            Application.isEditor
                ? Path.GetFullPath(Path.Combine(Application.dataPath, "..", "SmileDiagnosticsReports"))
                : Path.Combine(Application.persistentDataPath, "SmileDiagnosticsReports");

        public static string Write(string fileName, string text)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, fileName);
                File.WriteAllText(path, text);
                return path;
            }
            catch (Exception e)
            {
                Debug.LogError($"[Smile Diagnostics] Could not write report '{fileName}': {e.Message}");
                return null;
            }
        }

        public static void AppendSystem(StringBuilder sb)
        {
            var rp = GraphicsSettings.currentRenderPipeline;
            sb.Append("Date: ").AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.Append("Scene: ").AppendLine(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
            sb.Append("Running in: ").AppendLine(Application.isEditor ? "Unity Editor (Editor overhead included; a build is faster)" : "Player build");
            sb.Append("Screen: ").Append(Screen.width).Append('x').Append(Screen.height)
              .Append("  Quality: ").Append(QualitySettings.names[QualitySettings.GetQualityLevel()])
              .Append("  Pipeline asset: ").AppendLine(rp ? rp.name : "none");
            sb.Append("GPU: ").Append(SystemInfo.graphicsDeviceName).Append("  API: ").Append(SystemInfo.graphicsDeviceType)
              .Append("  Threading: ").AppendLine(SystemInfo.renderingThreadingMode.ToString());
            sb.Append("VSync count: ").Append(QualitySettings.vSyncCount).Append("  Target frame rate: ").AppendLine(Application.targetFrameRate.ToString());
        }

        /// <summary>Terrain trees are a classic CPU sink: every instance inside the draw distance is culled, LOD-ed and wind-animated each frame.</summary>
        public static void AppendTerrains(StringBuilder sb)
        {
            var terrains = Terrain.activeTerrains;
            if (terrains.Length == 0) return;
            long trees = 0;
            float treeDist = 0f, billboard = 0f, detailDist = 0f;
            bool shadows = false;
            foreach (var t in terrains)
            {
                if (!t || !t.terrainData) continue;
                trees += t.terrainData.treeInstanceCount;
                treeDist = Mathf.Max(treeDist, t.treeDistance);
                billboard = Mathf.Max(billboard, t.treeBillboardDistance);
                detailDist = Mathf.Max(detailDist, t.detailObjectDistance);
                shadows |= t.shadowCastingMode != ShadowCastingMode.Off;
            }
            sb.AppendLine("Terrains:");
            sb.Append("  ").Append(terrains.Length).Append(" terrains, ").Append(trees.ToString("N0")).Append(" tree instances. Tree draw distance ")
              .Append(treeDist.ToString("0")).Append(" m, full-3D trees up to ").Append(billboard.ToString("0")).Append(" m, grass up to ")
              .Append(detailDist.ToString("0")).Append(" m, terrain shadows ").AppendLine(shadows ? "on" : "off");
            if (trees > 100_000 && treeDist > 1500f)
                sb.Append("  - Many trees drawn very far (").Append(treeDist.ToString("0")).AppendLine(" m). Lowering 'Tree draw distance' (Options > Graphics) to ~800-1200 m is usually the biggest single FPS win.");
            if (billboard > 200f)
                sb.AppendLine("  - Full-3D trees beyond ~200 m cost a lot and look the same as billboards; try 'Tree detail distance' 120-180 m.");
            sb.AppendLine();
        }

        /// <summary>
        /// Counts the usual FPS suspects. Uses FindObjectsByType, which is slow, so only call it when writing a report.
        /// </summary>
        public static void AppendCensus(StringBuilder sb, out int shadowLights)
        {
            AppendTerrains(sb);
            int lights = 0, rtLights = 0;
            shadowLights = 0;
            foreach (var l in UnityEngine.Object.FindObjectsByType<Light>())
            {
                if (!l.isActiveAndEnabled) continue;
                lights++;
                if (l.lightmapBakeType == LightmapBakeType.Baked) continue;   // baked-only lights cost nothing at runtime
                rtLights++;
                if (l.shadows != LightShadows.None) shadowLights++;
            }

            int renderers = 0, visible = 0, shadowCasters = 0;
            foreach (var r in UnityEngine.Object.FindObjectsByType<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                renderers++;
                if (r.isVisible) visible++;
                if (r.shadowCastingMode != ShadowCastingMode.Off) shadowCasters++;
            }

            int skinned = 0;
            foreach (var s in UnityEngine.Object.FindObjectsByType<SkinnedMeshRenderer>())
                if (s.enabled && s.gameObject.activeInHierarchy) skinned++;

            int animators = 0, alwaysAnimate = 0;
            foreach (var a in UnityEngine.Object.FindObjectsByType<Animator>())
            {
                if (!a.isActiveAndEnabled) continue;
                animators++;
                if (a.cullingMode == AnimatorCullingMode.AlwaysAnimate) alwaysAnimate++;
            }

            int particles = 0;
            foreach (var p in UnityEngine.Object.FindObjectsByType<ParticleSystem>())
                if (p.isPlaying) particles++;

            int audio = 0;
            foreach (var a in UnityEngine.Object.FindObjectsByType<AudioSource>())
                if (a.isPlaying) audio++;

            int bodies = 0, awake = 0;
            foreach (var rb in UnityEngine.Object.FindObjectsByType<Rigidbody>())
            {
                bodies++;
                if (!rb.isKinematic && !rb.IsSleeping()) awake++;
            }

            int cameras = 0;
            foreach (var c in UnityEngine.Object.FindObjectsByType<Camera>())
                if (c.isActiveAndEnabled) cameras++;

            int rtProbes = 0;
            foreach (var p in UnityEngine.Object.FindObjectsByType<ReflectionProbe>())
                if (p.isActiveAndEnabled && p.mode == ReflectionProbeMode.Realtime) rtProbes++;

            sb.AppendLine("Scene census (active objects):");
            sb.Append("  GameObjects (transforms): ").AppendLine(UnityEngine.Object.FindObjectsByType<Transform>().Length.ToString("N0"));
            sb.Append("  Renderers: ").Append(renderers.ToString("N0")).Append("  (visible to a camera: ").Append(visible.ToString("N0"))
              .Append(", casting shadows: ").Append(shadowCasters.ToString("N0")).AppendLine(")");
            sb.Append("  Skinned meshes: ").AppendLine(skinned.ToString());
            sb.Append("  Lights: ").Append(lights).Append("  (realtime/mixed: ").Append(rtLights).Append(", realtime with shadows: ").Append(shadowLights).AppendLine(")");
            sb.Append("  Cameras: ").Append(cameras).Append("  Realtime reflection probes: ").AppendLine(rtProbes.ToString());
            sb.Append("  Animators: ").Append(animators).Append("  (always animating, even off-screen: ").Append(alwaysAnimate).AppendLine(")");
            sb.Append("  Particle systems playing: ").Append(particles).Append("  Audio sources playing: ").AppendLine(audio.ToString());
            sb.Append("  Rigidbodies: ").Append(bodies).Append("  (awake & simulating: ").Append(awake).AppendLine(")");
        }
    }
}
