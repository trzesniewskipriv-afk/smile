using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEngine.Rendering.HighDefinition;

namespace SmileWater.EditorTools
{
    /// <summary>
    /// Renders the same set of views of a waterfall to PNG files, so before/after looks can be compared.
    /// Views are placed from the waterfall's own lip and foot, so they follow the fall if it is rebuilt.
    /// </summary>
    public static class SmileWaterfallShots
    {
        /// <summary>One view from any pose, for checking water anywhere on the map.</summary>
        public static string ShootPose(Vector3 position, Quaternion rotation, string file, int width = 960, int height = 540)
        {
            var go = new GameObject("Water shot") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            var main = Camera.main;
            if (main) cam.CopyFrom(main);
            cam.enabled = false;
            var hd = go.AddComponent<HDAdditionalCameraData>();
            if (main && main.TryGetComponent<HDAdditionalCameraData>(out var mainHd)) EditorUtility.CopySerialized(mainHd, hd);
            cam.fieldOfView = 55f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 4000f;
            go.transform.SetPositionAndRotation(position, rotation);
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                cam.targetTexture = rt;
                for (int i = 0; i < 16; i++) cam.Render();
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllBytes(file, tex.EncodeToPNG());
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = previous;
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(rt);
            }
            return file;
        }

        public static string Shoot(int id, string folder, string prefix, int width = 1280, int height = 720, string only = null)
        {
            if (!SmileWaterfallBuilder.FindDrop(id, out var l, out var r, out var bl, out var br)) return "waterfall not found";
            Directory.CreateDirectory(folder);
            Vector3 across = (r - l).normalized;
            Vector3 flow = Vector3.Cross(Vector3.up, across).normalized;
            Vector3 lip = (l + r) * 0.5f, foot = (bl + br) * 0.5f;
            Vector3 middle = Vector3.Lerp(lip, foot, 0.45f) + flow * 2f;

            var go = new GameObject("Waterfall shots") { hideFlags = HideFlags.HideAndDontSave };
            var cam = go.AddComponent<Camera>();
            var main = Camera.main;
            if (main) cam.CopyFrom(main);
            cam.enabled = false;
            var hd = go.AddComponent<HDAdditionalCameraData>();
            if (main && main.TryGetComponent<HDAdditionalCameraData>(out var mainHd)) EditorUtility.CopySerialized(mainHd, hd);
            hd.allowDynamicResolution = false;
            cam.allowDynamicResolution = false;
            cam.fieldOfView = 55f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 4000f;
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            var log = new System.Text.StringBuilder();
            try
            {
                cam.targetTexture = rt;
                void Shot(string name, Vector3 position, Vector3 target)
                {
                    if (only != null && !only.Contains(name)) return;
                    go.transform.position = position;
                    go.transform.LookAt(target);
                    for (int i = 0; i < 16; i++) cam.Render();   // let auto exposure settle
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = previous;
                    string file = Path.Combine(folder, prefix + "_" + name + ".png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    var pixels = tex.GetPixels32();
                    double sum = 0;
                    foreach (var c in pixels) sum += 0.2126 * c.r + 0.7152 * c.g + 0.0722 * c.b;
                    log.AppendLine(file + "  mean " + (sum / pixels.Length).ToString("F1"));
                }
                Shot("front", foot + flow * 42f + Vector3.up * 8f, middle);
                Shot("close", foot + flow * 18f - across * 6f + Vector3.up * 3.5f, Vector3.Lerp(lip, foot, 0.6f) + flow * 3f);
                Shot("side", lip - across * 30f + flow * 22f + Vector3.down * 8f, middle);
                Shot("lip", lip - flow * 5f - across * 7f + Vector3.up * 5f, foot + flow * 7f);
                Shot("far", foot + flow * 80f + across * -25f + Vector3.up * 20f, middle);
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = previous;
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(tex);
                Object.DestroyImmediate(rt);
            }
            return log.ToString();
        }
    }
}
