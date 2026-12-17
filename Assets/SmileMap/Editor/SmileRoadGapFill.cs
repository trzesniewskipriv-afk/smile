#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Dec 14: sky showing through a gap east of the map1->map2 road. The background rock mountains east of x 5120
    /// (z -2048..0) have no ground under their open edge. Two filler terrain tiles sit just under the mountain surface there.
    /// Lives in SmileMap_TerrainSample under RoadGapFill. Undo = delete that object and Assets/SmileMap/RoadGround/Fill_*.asset.
    /// </summary>
    public static class SmileRoadGapFill
    {
        const string ScenePath = "Assets/SmileMap/SmileMap_TerrainSample.unity";

        public static string Run()
        {
            var scene = SceneManager.GetSceneByPath(ScenePath);
            var all = Terrain.activeTerrains;
            var ref42 = all.First(t => t.name == "Terrain_4_-2");
            var west = all.Where(t => t.name == "Terrain_4_-1" || t.name == "Terrain_4_-2").ToArray();
            var south = all.Where(t => t.name.StartsWith("Sample_") && t.transform.position.z < -2047 - 1000 + 1 + 0.5f && t.transform.position.z > -3100).ToArray();
            var forest = AssetDatabase.LoadAssetAtPath<TerrainLayer>("Assets/SmileMap/RoadGround/Ravibio_Forest2.terrainlayer");
            var rock = all.First(t => t.name == "Terrain_3_0").terrainData.terrainLayers.First(l => l.name == "Rock_Canyon");

            // temporary colliders on big meshes so we can read the mountain surface
            var area = new Bounds(new Vector3(5632, 0, -1024), new Vector3(1400, 10000, 2400));
            var temp = new List<MeshCollider>();
            foreach (var mr in Object.FindObjectsByType<MeshRenderer>())
            {
                if (!mr.enabled || !mr.gameObject.activeInHierarchy || !mr.bounds.Intersects(area) || mr.bounds.size.magnitude < 100) continue;
                if (mr.GetComponent<Collider>()) continue; var mf = mr.GetComponent<MeshFilter>(); if (!mf || !mf.sharedMesh) continue;
                var c = mr.gameObject.AddComponent<MeshCollider>(); c.sharedMesh = mf.sharedMesh; temp.Add(c);
            }
            Physics.SyncTransforms();
            var sb = new System.Text.StringBuilder(); sb.AppendLine("temp colliders " + temp.Count);
            var root = GameObject.Find("RoadGapFill");
            if (root == null) { root = new GameObject("RoadGapFill"); SceneManager.MoveGameObjectToScene(root, scene); Undo.RegisterCreatedObjectUndo(root, "RoadGapFill"); }
            try
            {
                foreach (var iz in new[] { -1, -2 })
                {
                    string name = "Fill_5_" + iz; float ox = 5120, oz = iz * 1024;
                    string path = "Assets/SmileMap/RoadGround/" + name + ".asset";
                    var td = AssetDatabase.LoadAssetAtPath<TerrainData>(path);
                    if (td == null) { td = new TerrainData { heightmapResolution = 1025, alphamapResolution = 512, baseMapResolution = 512 }; td.size = new Vector3(1024, 1000, 1024); td.SetDetailResolution(256, 16); AssetDatabase.CreateAsset(td, path); }
                    td.terrainLayers = new[] { forest, rock };
                    int R = td.heightmapResolution; var h = new float[R, R]; int meshHits = 0;
                    for (int j = 0; j < R; j++) for (int i = 0; i < R; i++)
                    {
                        float x = ox + i * 1024f / (R - 1), z = oz + j * 1024f / (R - 1);
                        float we = Sample(west, 5120f, Mathf.Clamp(z, -2048f, 0f));
                        float se = Sample(south, Mathf.Clamp(x, 4448f, 8448f), -2048f);
                        float baseH = float.NaN;
                        if (Physics.Raycast(new Vector3(x, 4000f, z), Vector3.down, out var hit, 6000f) && !(hit.collider is TerrainCollider)) { baseH = hit.point.y - 4f; meshHits++; }
                        if (float.IsNaN(baseH)) baseH = Mathf.Max(float.IsNaN(we) ? 0 : we, float.IsNaN(se) ? 0 : se);
                        float H = baseH;
                        if (!float.IsNaN(we)) H = Mathf.Lerp(we, H, Mathf.SmoothStep(0, 1, Mathf.Clamp01((x - 5120f) / 120f)));
                        if (iz == -2 && !float.IsNaN(se)) H = Mathf.Lerp(se, H, Mathf.SmoothStep(0, 1, Mathf.Clamp01((z + 2048f) / 120f)));
                        h[j, i] = Mathf.Clamp01(H / 1000f);
                    }
                    td.SetHeights(0, 0, h);
                    int A = td.alphamapResolution; var a = new float[A, A, 2];
                    for (int j = 0; j < A; j++) for (int i = 0; i < A; i++) { float s = td.GetSteepness((i + 0.5f) / A, (j + 0.5f) / A); float r = Mathf.Clamp01((s - 32f) / 8f); a[j, i, 0] = 1 - r; a[j, i, 1] = r; }
                    td.SetAlphamaps(0, 0, a); EditorUtility.SetDirty(td);
                    var go = GameObject.Find(name);
                    if (go == null) { go = Terrain.CreateTerrainGameObject(td); go.name = name; SceneManager.MoveGameObjectToScene(go, scene); go.transform.SetParent(root.transform, true); Undo.RegisterCreatedObjectUndo(go, "gap fill"); }
                    go.transform.position = new Vector3(ox, 0, oz);
                    var t = go.GetComponent<Terrain>();
                    t.materialTemplate = ref42.materialTemplate; t.drawInstanced = true; t.heightmapPixelError = ref42.heightmapPixelError; t.basemapDistance = ref42.basemapDistance;
                    t.groupingID = ref42.groupingID; t.allowAutoConnect = true; t.shadowCastingMode = ref42.shadowCastingMode;
                    GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(ref42.gameObject));
                    sb.AppendLine(name + " mesh hits " + meshHits + "/" + (R * R));
                }
            }
            finally { foreach (var c in temp) Object.DestroyImmediate(c); }
            Terrain.SetConnectivityDirty();
            AssetDatabase.SaveAssets();
            return sb.ToString();
        }

        static float Sample(Terrain[] arr, float x, float z)
        {
            foreach (var t in arr)
            {
                var o = t.transform.position; var s = t.terrainData.size;
                if (x >= o.x - 0.01f && x <= o.x + s.x + 0.01f && z >= o.z - 0.01f && z <= o.z + s.z + 0.01f) return t.SampleHeight(new Vector3(x, 0, z)) + o.y;
            }
            return float.NaN;
        }
    }
}
#endif
