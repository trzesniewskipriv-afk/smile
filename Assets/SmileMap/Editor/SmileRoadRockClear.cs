#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SmileMap.EditorTools
{
    /// <summary>
    /// Dec 14: remove all rocks blocking the map1->map2 street (Tarmac_Mountain) and all big rocks within 25 m of it.
    /// Covers terrain tree-instance rocks and rock GameObjects. Restore list: Assets/SmileMap/Backups/RoadRocks_20261214/removed_rocks.asset
    /// </summary>
    public static class SmileRoadRockClear
    {
        public static float BigSize = 4f, BigDist = 25f, BlockMargin = 1f;

        static bool IsRockName(string n) { n = n.ToLower(); return n.Contains("rock") || n.Contains("boulder") || n.Contains("stone"); }

        class RoadHash
        {
            readonly Dictionary<long, List<Vector2>> cells = new Dictionary<long, List<Vector2>>(); const float C = 32f;
            static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
            public RoadHash(IEnumerable<Vector2> pts) { foreach (var p in pts) { var k = Key(Mathf.FloorToInt(p.x / C), Mathf.FloorToInt(p.y / C)); if (!cells.TryGetValue(k, out var l)) cells[k] = l = new List<Vector2>(); l.Add(p); } }
            public float Dist(Vector2 q, float max)
            {
                int r = Mathf.CeilToInt(max / C); int cx = Mathf.FloorToInt(q.x / C), cz = Mathf.FloorToInt(q.y / C); float best = float.MaxValue;
                for (int a = -r; a <= r; a++) for (int b = -r; b <= r; b++) if (cells.TryGetValue(Key(cx + a, cz + b), out var l)) foreach (var p in l) { float d = (p - q).sqrMagnitude; if (d < best) best = d; }
                return Mathf.Sqrt(best);
            }
        }

        public static string Run(bool apply)
        {
            var road = Object.FindObjectsByType<MeshFilter>().First(m => m.name == "Tarmac_Mountain"); var rtr = road.transform;
            var rh = new RoadHash(road.sharedMesh.vertices.Select(v => rtr.TransformPoint(v)).Select(p => new Vector2(p.x, p.z)));
            var rb = road.GetComponent<Renderer>().bounds; rb.Expand(new Vector3(80, 2000, 80));
            var log = new System.Text.StringBuilder(); var restore = new System.Text.StringBuilder();
            int tBlock = 0, tBig = 0, gBlock = 0, gBig = 0;

            // terrain rock instances
            foreach (var t in Terrain.activeTerrains)
            {
                var d = t.terrainData; var o = t.transform.position; var s = d.size;
                if (!rb.Intersects(new Bounds(o + s * 0.5f, s))) continue;
                var protos = d.treePrototypes; var protoSize = new float[protos.Length]; var isRock = new bool[protos.Length];
                for (int i = 0; i < protos.Length; i++)
                {
                    var pf = protos[i].prefab; if (!pf || !IsRockName(pf.name)) continue; isRock[i] = true;
                    var rs = pf.GetComponentsInChildren<Renderer>(); if (rs.Length == 0) continue;
                    var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); protoSize[i] = Mathf.Max(b.size.x, b.size.z);
                }
                var ti = d.treeInstances; var keep = new List<TreeInstance>(ti.Length); int rem = 0;
                foreach (var x in ti)
                {
                    if (!isRock[x.prototypeIndex]) { keep.Add(x); continue; }
                    var wp = new Vector2(o.x + x.position.x * s.x, o.z + x.position.z * s.z);
                    float size = protoSize[x.prototypeIndex] * x.widthScale; float dist = rh.Dist(wp, BigDist + size);
                    bool block = dist <= size * 0.5f + BlockMargin; bool big = size >= BigSize && dist <= BigDist;
                    if (block || big)
                    {
                        if (block) tBlock++; else tBig++; rem++;
                        restore.AppendLine("tree|" + t.name + "|" + x.prototypeIndex + "|" + protos[x.prototypeIndex].prefab.name + "|" + x.position.x + "," + x.position.y + "," + x.position.z + "|" + x.widthScale + "," + x.heightScale + "|" + x.rotation);
                        continue;
                    }
                    keep.Add(x);
                }
                if (rem > 0)
                {
                    log.AppendLine(t.name + ": rock instances removed " + rem);
                    if (apply) { Undo.RegisterCompleteObjectUndo(d, "Clear road rocks"); d.SetTreeInstances(keep.ToArray(), false); EditorUtility.SetDirty(d); }
                }
            }

            // rock GameObjects
            var units = new HashSet<GameObject>();
            foreach (var r in Object.FindObjectsByType<Renderer>())
            {
                if (!r.gameObject.activeInHierarchy || !rb.Intersects(r.bounds)) continue;
                var go = r.gameObject; var root = PrefabUtility.GetOutermostPrefabInstanceRoot(go);
                if (root == null) { var lg = go.GetComponentInParent<LODGroup>(); root = lg ? lg.gameObject : go; }
                if (!IsRockName(root.name) || root.name.ToLower().Contains("mountain")) continue;
                if (root.transform.root.name == "BackgroundMountains" || root.GetComponentInParent<Terrain>()) continue;
                units.Add(root);
            }
            foreach (var u in units)
            {
                var rs = u.GetComponentsInChildren<Renderer>(); if (rs.Length == 0) continue;
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                float size = Mathf.Max(b.size.x, b.size.z); var c = new Vector2(b.center.x, b.center.z); float dist = rh.Dist(c, BigDist + size);
                bool block = dist <= size * 0.5f + BlockMargin; bool big = size >= BigSize && dist <= BigDist;
                if (!(block || big)) continue;
                if (block) gBlock++; else gBig++;
                var src = PrefabUtility.GetCorrespondingObjectFromSource(u);
                restore.AppendLine("go|" + u.scene.name + "|" + GetPath(u.transform) + "|" + (src ? AssetDatabase.GetAssetPath(src) : "") + "|" + u.transform.position.ToString("F3") + "|" + u.transform.rotation.eulerAngles.ToString("F2") + "|" + u.transform.lossyScale.ToString("F3"));
                if (apply) Undo.DestroyObjectImmediate(u);
            }
            log.AppendLine("terrain rocks: blocking " + tBlock + ", big within 25 m " + tBig + " | rock objects: blocking " + gBlock + ", big within 25 m " + gBig);
            if (apply)
            {
                if (!AssetDatabase.IsValidFolder("Assets/SmileMap/Backups/RoadRocks_20261214")) AssetDatabase.CreateFolder("Assets/SmileMap/Backups", "RoadRocks_20261214");
                AssetDatabase.CreateAsset(new TextAsset(restore.ToString()), "Assets/SmileMap/Backups/RoadRocks_20261214/removed_rocks.asset");
                AssetDatabase.SaveAssets();
            }
            return log.ToString();
        }

        static string GetPath(Transform t) { var s = t.name; while (t.parent) { t = t.parent; s = t.name + "/" + s; } return s; }
    }
}
#endif
