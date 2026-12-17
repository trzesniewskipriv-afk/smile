// Terrain work for the cyberfarm, all reversible:
//  * Capture/Restore: the first build saves heights, holes, grass, trees (+ instanced rocks) around the farm to
//    SmileReports/cyberfarm/terrain_backup, every later build restores that first, so builds never stack up.
//  * RemoveTrees keeps every rock / stone prototype. Flatten moves the instanced rocks up/down with the ground.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SmileMap;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SmileFarm.EditorTools
{
    public static class CyberfarmTerrain
    {
        public const float Region = 320f;
        static string Dir => Path.Combine(CyberfarmScan.ReportDir, "terrain_backup");
        public static bool HasBackup => File.Exists(Path.Combine(Dir, "region.txt"));

        public static List<Terrain> TilesNear(Vector3 c, float r)
        {
            var list = new List<Terrain>();
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t || !t.terrainData) continue;
                var p = t.GetPosition(); var s = t.terrainData.size;
                if (c.x + r < p.x || c.x - r > p.x + s.x || c.z + r < p.z || c.z - r > p.z + s.z) continue;
                list.Add(t);
            }
            return list;
        }

        // samples=true: heightmap (index = u * (res-1)); samples=false: cell maps (holes, details: index = u * res)
        static void Idx(Terrain t, float wx0, float wx1, float wz0, float wz1, int res, bool samples, out int x0, out int z0, out int w, out int h)
        {
            var p = t.GetPosition(); var s = t.terrainData.size;
            float k = samples ? res - 1 : res;
            int lim = res - 1;
            x0 = Mathf.Clamp(Mathf.FloorToInt((wx0 - p.x) / s.x * k), 0, lim);
            int x1 = Mathf.Clamp(Mathf.CeilToInt((wx1 - p.x) / s.x * k), 0, lim);
            z0 = Mathf.Clamp(Mathf.FloorToInt((wz0 - p.z) / s.z * k), 0, lim);
            int z1 = Mathf.Clamp(Mathf.CeilToInt((wz1 - p.z) / s.z * k), 0, lim);
            w = Mathf.Max(0, x1 - x0 + 1); h = Mathf.Max(0, z1 - z0 + 1);
        }

        static bool Overlaps(Terrain t, float wx0, float wx1, float wz0, float wz1)
        {
            var p = t.GetPosition(); var s = t.terrainData.size;
            return !(wx1 < p.x || wx0 > p.x + s.x || wz1 < p.z || wz0 > p.z + s.z);
        }

        public static float RectDist(FRect r, float x, float z)
        {
            float a = r.rot * Mathf.Deg2Rad;
            float dx = x - r.x, dz = z - r.z;
            float lx = dx * Mathf.Cos(a) - dz * Mathf.Sin(a);
            float lz = dx * Mathf.Sin(a) + dz * Mathf.Cos(a);
            float ox = Mathf.Max(0f, Mathf.Abs(lx) - r.w * 0.5f), oz = Mathf.Max(0f, Mathf.Abs(lz) - r.d * 0.5f);
            return Mathf.Sqrt(ox * ox + oz * oz);
        }

        static void RectBox(FRect r, float extra, out float x0, out float x1, out float z0, out float z1)
        {
            float a = r.rot * Mathf.Deg2Rad;
            float hx = (Mathf.Abs(Mathf.Cos(a)) * r.w + Mathf.Abs(Mathf.Sin(a)) * r.d) * 0.5f + extra;
            float hz = (Mathf.Abs(Mathf.Sin(a)) * r.w + Mathf.Abs(Mathf.Cos(a)) * r.d) * 0.5f + extra;
            x0 = r.x - hx; x1 = r.x + hx; z0 = r.z - hz; z1 = r.z + hz;
        }

        static string Key(Transform t) { var s = t.name; while (t.parent) { t = t.parent; s = t.name + "_" + s; } return CyberfarmScan.Safe(s); }

        static List<KeyValuePair<string, InstancedRockField>> RockFields()
        {
            var raw = Object.FindObjectsByType<InstancedRockField>(FindObjectsInactive.Include)
                .Select(f => new KeyValuePair<string, InstancedRockField>(Key(f.transform), f)).OrderBy(kv => kv.Key).ToList();
            var seen = new Dictionary<string, int>();
            var res = new List<KeyValuePair<string, InstancedRockField>>();
            foreach (var kv in raw)
            {
                int n = seen.TryGetValue(kv.Key, out int c) ? c + 1 : 0;
                seen[kv.Key] = n;
                res.Add(new KeyValuePair<string, InstancedRockField>(kv.Key + "_" + n, kv.Value));
            }
            return res;
        }

        // ------------------------------------------------------------------ backup / restore
        public static void Capture(Vector3 c, StringBuilder log)
        {
            Directory.CreateDirectory(Dir);
            foreach (var t in TilesNear(c, Region))
            {
                var td = t.terrainData;
                using (var bw = new BinaryWriter(File.Create(Path.Combine(Dir, CyberfarmScan.Safe(t.name) + ".bin"))))
                {
                    Idx(t, c.x - Region, c.x + Region, c.z - Region, c.z + Region, td.heightmapResolution, true, out int hx, out int hz, out int hw, out int hh);
                    var H = td.GetHeights(hx, hz, hw, hh);
                    bw.Write(hx); bw.Write(hz); bw.Write(hw); bw.Write(hh);
                    for (int z = 0; z < hh; z++) for (int x = 0; x < hw; x++) bw.Write(H[z, x]);

                    Idx(t, c.x - Region, c.x + Region, c.z - Region, c.z + Region, td.holesResolution, false, out int ox, out int oz, out int ow, out int oh);
                    var O = td.GetHoles(ox, oz, ow, oh);
                    bw.Write(ox); bw.Write(oz); bw.Write(ow); bw.Write(oh);
                    for (int z = 0; z < oh; z++) for (int x = 0; x < ow; x++) bw.Write(O[z, x]);

                    int layers = td.detailPrototypes.Length;
                    Idx(t, c.x - Region, c.x + Region, c.z - Region, c.z + Region, td.detailResolution, false, out int dx, out int dz, out int dw, out int dh);
                    bw.Write(layers); bw.Write(dx); bw.Write(dz); bw.Write(dw); bw.Write(dh);
                    for (int l = 0; l < layers; l++)
                    {
                        var D = td.GetDetailLayer(dx, dz, dw, dh, l);
                        for (int z = 0; z < dh; z++) for (int x = 0; x < dw; x++) bw.Write(D[z, x]);
                    }

                    var trees = td.treeInstances;
                    bw.Write(trees.Length);
                    foreach (var ti in trees)
                    {
                        bw.Write(ti.position.x); bw.Write(ti.position.y); bw.Write(ti.position.z);
                        bw.Write(ti.widthScale); bw.Write(ti.heightScale); bw.Write(ti.rotation);
                        bw.Write(ti.color.r); bw.Write(ti.color.g); bw.Write(ti.color.b); bw.Write(ti.color.a);
                        bw.Write(ti.lightmapColor.r); bw.Write(ti.lightmapColor.g); bw.Write(ti.lightmapColor.b); bw.Write(ti.lightmapColor.a);
                        bw.Write(ti.prototypeIndex);
                    }
                }
                log.AppendLine("  terrain backup: " + t.name);
            }
            foreach (var kv in RockFields())
            {
                if (kv.Value.data == null) continue;
                using (var bw = new BinaryWriter(File.Create(Path.Combine(Dir, "rocks_" + kv.Key + ".bin"))))
                {
                    bw.Write(kv.Value.data.Length);
                    foreach (var f in kv.Value.data) bw.Write(f);
                }
            }
            File.WriteAllText(Path.Combine(Dir, "region.txt"), $"{c.x} {c.z} {Region}");
        }

        public static void Restore(StringBuilder log)
        {
            if (!HasBackup) return;
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t || !t.terrainData) continue;
                string f = Path.Combine(Dir, CyberfarmScan.Safe(t.name) + ".bin");
                if (!File.Exists(f)) continue;
                var td = t.terrainData;
                using (var br = new BinaryReader(File.OpenRead(f)))
                {
                    int hx = br.ReadInt32(), hz = br.ReadInt32(), hw = br.ReadInt32(), hh = br.ReadInt32();
                    var H = new float[hh, hw];
                    for (int z = 0; z < hh; z++) for (int x = 0; x < hw; x++) H[z, x] = br.ReadSingle();
                    if (hw > 0 && hh > 0) td.SetHeights(hx, hz, H);

                    int ox = br.ReadInt32(), oz = br.ReadInt32(), ow = br.ReadInt32(), oh = br.ReadInt32();
                    var O = new bool[oh, ow];
                    for (int z = 0; z < oh; z++) for (int x = 0; x < ow; x++) O[z, x] = br.ReadBoolean();
                    if (ow > 0 && oh > 0) td.SetHoles(ox, oz, O);

                    int layers = br.ReadInt32(), dx = br.ReadInt32(), dz = br.ReadInt32(), dw = br.ReadInt32(), dh = br.ReadInt32();
                    for (int l = 0; l < layers; l++)
                    {
                        var D = new int[dh, dw];
                        for (int z = 0; z < dh; z++) for (int x = 0; x < dw; x++) D[z, x] = br.ReadInt32();
                        if (l < td.detailPrototypes.Length && dw > 0 && dh > 0) td.SetDetailLayer(dx, dz, l, D);
                    }

                    int n = br.ReadInt32();
                    var trees = new TreeInstance[n];
                    for (int i = 0; i < n; i++)
                    {
                        var ti = new TreeInstance();
                        ti.position = new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
                        ti.widthScale = br.ReadSingle(); ti.heightScale = br.ReadSingle(); ti.rotation = br.ReadSingle();
                        ti.color = new Color32(br.ReadByte(), br.ReadByte(), br.ReadByte(), br.ReadByte());
                        ti.lightmapColor = new Color32(br.ReadByte(), br.ReadByte(), br.ReadByte(), br.ReadByte());
                        ti.prototypeIndex = br.ReadInt32();
                        trees[i] = ti;
                    }
                    td.SetTreeInstances(trees, false);
                }
                EditorUtility.SetDirty(td);
                log.AppendLine("  terrain restored: " + t.name);
            }
            foreach (var kv in RockFields())
            {
                string f = Path.Combine(Dir, "rocks_" + kv.Key + ".bin");
                if (!File.Exists(f)) continue;
                using (var br = new BinaryReader(File.OpenRead(f)))
                {
                    int n = br.ReadInt32();
                    var arr = new float[n];
                    for (int i = 0; i < n; i++) arr[i] = br.ReadSingle();
                    kv.Value.data = arr;
                }
                EditorUtility.SetDirty(kv.Value);
                kv.Value.Build();
            }
        }

        // ------------------------------------------------------------------ edits
        public static int RemoveTrees(FCircle[] circles, FRect[] rects)
        {
            if (circles.Length == 0 && rects.Length == 0) return 0;
            float bx0 = float.MaxValue, bx1 = float.MinValue, bz0 = float.MaxValue, bz1 = float.MinValue;
            foreach (var c in circles) { bx0 = Mathf.Min(bx0, c.x - c.r); bx1 = Mathf.Max(bx1, c.x + c.r); bz0 = Mathf.Min(bz0, c.z - c.r); bz1 = Mathf.Max(bz1, c.z + c.r); }
            foreach (var r in rects) { RectBox(r, 0f, out float a0, out float a1, out float c0, out float c1); bx0 = Mathf.Min(bx0, a0); bx1 = Mathf.Max(bx1, a1); bz0 = Mathf.Min(bz0, c0); bz1 = Mathf.Max(bz1, c1); }
            int removed = 0;
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t || !t.terrainData || !Overlaps(t, bx0, bx1, bz0, bz1)) continue;
                var td = t.terrainData; var p = t.GetPosition(); var s = td.size;
                var protos = td.treePrototypes;
                var arr = td.treeInstances;
                var keep = new List<TreeInstance>(arr.Length);
                int before = removed;
                foreach (var ti in arr)
                {
                    float x = p.x + ti.position.x * s.x, z = p.z + ti.position.z * s.z;
                    bool inside = false;
                    foreach (var c in circles) { float dx = x - c.x, dz = z - c.z; if (dx * dx + dz * dz < c.r * c.r) { inside = true; break; } }
                    if (!inside) foreach (var r in rects) if (RectDist(r, x, z) <= 0f) { inside = true; break; }
                    if (inside)
                    {
                        var pf = ti.prototypeIndex >= 0 && ti.prototypeIndex < protos.Length ? protos[ti.prototypeIndex].prefab : null;
                        if (pf && CyberfarmScan.IsRockName(pf.name)) inside = false;   // keep the rocks
                    }
                    if (inside) removed++; else keep.Add(ti);
                }
                if (removed > before) { td.SetTreeInstances(keep.ToArray(), false); EditorUtility.SetDirty(td); }
            }
            return removed;
        }

        static float AverageGround(FRect r)
        {
            float sum = 0f; int n = 0;
            float a = r.rot * Mathf.Deg2Rad;
            for (float u = -r.w * 0.5f; u <= r.w * 0.5f; u += 1f)
                for (float v = -r.d * 0.5f; v <= r.d * 0.5f; v += 1f)
                {
                    float x = r.x + u * Mathf.Cos(a) + v * Mathf.Sin(a);
                    float z = r.z - u * Mathf.Sin(a) + v * Mathf.Cos(a);
                    sum += CyberfarmScan.GroundY(x, z); n++;
                }
            return n > 0 ? sum / n : CyberfarmScan.GroundY(r.x, r.z);
        }

        public static string Flatten(FRect[] rects)
        {
            if (rects.Length == 0) return "flatten: none";
            var sb = new StringBuilder();
            var adj = new List<(InstancedRockField f, int i, float before)>();
            foreach (var kv in RockFields())
            {
                var f = kv.Value;
                if (f.data == null) continue;
                for (int i = 0; i < f.Count; i++)
                {
                    var pos = (Vector3)f.InstanceMatrix(i).GetColumn(3);
                    foreach (var r in rects)
                        if (RectDist(r, pos.x, pos.z) < r.blend) { adj.Add((f, i, CyberfarmScan.GroundY(pos.x, pos.z))); break; }
                }
            }
            var touched = new HashSet<TerrainData>();
            foreach (var r in rects)
            {
                float target = r.y > -9000f ? r.y : AverageGround(r);
                RectBox(r, r.blend, out float x0w, out float x1w, out float z0w, out float z1w);
                foreach (var t in Terrain.activeTerrains)
                {
                    if (!t || !t.terrainData || !Overlaps(t, x0w, x1w, z0w, z1w)) continue;
                    var td = t.terrainData; int res = td.heightmapResolution; var p = t.GetPosition(); var s = td.size;
                    Idx(t, x0w, x1w, z0w, z1w, res, true, out int x0, out int z0, out int w, out int h);
                    if (w <= 0 || h <= 0) continue;
                    var H = td.GetHeights(x0, z0, w, h);
                    bool ch = false;
                    for (int iz = 0; iz < h; iz++)
                        for (int ix = 0; ix < w; ix++)
                        {
                            float wx = p.x + (x0 + ix) / (float)(res - 1) * s.x, wz = p.z + (z0 + iz) / (float)(res - 1) * s.z;
                            float d = RectDist(r, wx, wz);
                            if (d >= r.blend && d > 0f) continue;
                            float k = d <= 0f ? 1f : 1f - Mathf.SmoothStep(0f, 1f, d / Mathf.Max(0.01f, r.blend));
                            float cur = H[iz, ix] * s.y + p.y;
                            H[iz, ix] = Mathf.Clamp01((Mathf.Lerp(cur, target, k) - p.y) / s.y);
                            ch = true;
                        }
                    if (ch) { td.SetHeights(x0, z0, H); touched.Add(td); }
                }
                sb.AppendLine($"  flatten ({r.x:0.0},{r.z:0.0}) {r.w}x{r.d} rot {r.rot} -> y {target:0.00}");
            }
            foreach (var td in touched) { td.SetTreeInstances(td.treeInstances, true); EditorUtility.SetDirty(td); }
            var dirty = new HashSet<InstancedRockField>();
            foreach (var a in adj)
            {
                var pos = (Vector3)a.f.InstanceMatrix(a.i).GetColumn(3);
                float delta = CyberfarmScan.GroundY(pos.x, pos.z) - a.before;
                if (Mathf.Abs(delta) < 0.005f) continue;
                float sy = a.f.transform.lossyScale.y;
                a.f.data[a.i * InstancedRockField.Stride + 2] += delta / (Mathf.Abs(sy) < 1e-4f ? 1f : sy);
                dirty.Add(a.f);
            }
            foreach (var f in dirty) { EditorUtility.SetDirty(f); f.Build(); }
            sb.Append($"  rocks near pads: {adj.Count}, fields updated: {dirty.Count}");
            return sb.ToString();
        }

        public static string ClearDetails(FRect[] rects, FCircle[] circles)
        {
            if (rects.Length == 0 && circles.Length == 0) return "grass: none";
            float bx0 = float.MaxValue, bx1 = float.MinValue, bz0 = float.MaxValue, bz1 = float.MinValue;
            foreach (var c in circles) { bx0 = Mathf.Min(bx0, c.x - c.r); bx1 = Mathf.Max(bx1, c.x + c.r); bz0 = Mathf.Min(bz0, c.z - c.r); bz1 = Mathf.Max(bz1, c.z + c.r); }
            foreach (var r in rects) { RectBox(r, 0f, out float a0, out float a1, out float c0, out float c1); bx0 = Mathf.Min(bx0, a0); bx1 = Mathf.Max(bx1, a1); bz0 = Mathf.Min(bz0, c0); bz1 = Mathf.Max(bz1, c1); }
            long cleared = 0;
            foreach (var t in Terrain.activeTerrains)
            {
                if (!t || !t.terrainData || !Overlaps(t, bx0, bx1, bz0, bz1)) continue;
                var td = t.terrainData; int res = td.detailResolution; int layers = td.detailPrototypes.Length;
                if (layers == 0) continue;
                var p = t.GetPosition(); var s = td.size;
                Idx(t, bx0, bx1, bz0, bz1, res, false, out int x0, out int z0, out int w, out int h);
                if (w <= 0 || h <= 0) continue;
                var mask = new bool[h, w]; bool any = false;
                for (int iz = 0; iz < h; iz++)
                    for (int ix = 0; ix < w; ix++)
                    {
                        float wx = p.x + (x0 + ix + 0.5f) / res * s.x, wz = p.z + (z0 + iz + 0.5f) / res * s.z;
                        bool inside = false;
                        foreach (var c in circles) { float dx = wx - c.x, dz = wz - c.z; if (dx * dx + dz * dz < c.r * c.r) { inside = true; break; } }
                        if (!inside) foreach (var r in rects) if (RectDist(r, wx, wz) <= 0f) { inside = true; break; }
                        mask[iz, ix] = inside; any |= inside;
                    }
                if (!any) continue;
                for (int l = 0; l < layers; l++)
                {
                    var D = td.GetDetailLayer(x0, z0, w, h, l);
                    bool ch = false;
                    for (int iz = 0; iz < h; iz++) for (int ix = 0; ix < w; ix++) if (mask[iz, ix] && D[iz, ix] != 0) { D[iz, ix] = 0; ch = true; cleared++; }
                    if (ch) td.SetDetailLayer(x0, z0, l, D);
                }
                EditorUtility.SetDirty(td);
            }
            return $"grass cleared: {cleared} cells";
        }

        public static string CutHoles(FRect[] rects)
        {
            if (rects.Length == 0) return "holes: none";
            int cells = 0;
            foreach (var r in rects)
            {
                RectBox(r, 0f, out float x0w, out float x1w, out float z0w, out float z1w);
                foreach (var t in Terrain.activeTerrains)
                {
                    if (!t || !t.terrainData || !Overlaps(t, x0w, x1w, z0w, z1w)) continue;
                    var td = t.terrainData; int res = td.holesResolution; var p = t.GetPosition(); var s = td.size;
                    Idx(t, x0w, x1w, z0w, z1w, res, false, out int x0, out int z0, out int w, out int h);
                    if (w <= 0 || h <= 0) continue;
                    var O = td.GetHoles(x0, z0, w, h);
                    bool ch = false;
                    for (int iz = 0; iz < h; iz++)
                        for (int ix = 0; ix < w; ix++)
                        {
                            float wx = p.x + (x0 + ix + 0.5f) / res * s.x, wz = p.z + (z0 + iz + 0.5f) / res * s.z;
                            if (RectDist(r, wx, wz) <= 0f && O[iz, ix]) { O[iz, ix] = false; ch = true; cells++; }
                        }
                    if (ch) { td.SetHoles(x0, z0, O); EditorUtility.SetDirty(td); }
                }
            }
            return $"terrain holes: {cells} cells";
        }

        /// <summary>Removes instanced rocks smaller than maxSize inside the rects (building interiors only).</summary>
        public static string RemoveRocks(FRect[] rects, float maxSize = 6f)
        {
            if (rects.Length == 0) return "rocks removed: none";
            int removed = 0;
            foreach (var kv in RockFields())
            {
                var f = kv.Value;
                if (f.data == null || f.protos == null) continue;
                var keep = new List<float>(f.data.Length);
                int before = removed;
                for (int i = 0; i < f.Count; i++)
                {
                    var m = f.InstanceMatrix(i);
                    var pos = (Vector3)m.GetColumn(3);
                    var pr = f.protos[Mathf.Clamp(f.InstanceProto(i), 0, f.protos.Length - 1)];
                    float size = pr.localBounds.size.magnitude * m.lossyScale.x;
                    if (size < maxSize && rects.Any(r => RectDist(r, pos.x, pos.z) <= 0f)) { removed++; continue; }
                    for (int k = 0; k < InstancedRockField.Stride; k++) keep.Add(f.data[i * InstancedRockField.Stride + k]);
                }
                if (removed > before) { f.data = keep.ToArray(); EditorUtility.SetDirty(f); f.Build(); }
            }
            return $"small rocks removed inside interiors: {removed}";
        }
    }
}
