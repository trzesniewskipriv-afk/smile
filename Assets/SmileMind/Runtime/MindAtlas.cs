using System.Diagnostics;
using SmileFarm;
using UnityEngine;

namespace SmileMind
{
    /// <summary>What <see cref="MindAtlas.FindPath"/> answered.</summary>
    public enum MindRoute { Found, Busy, NotReady, Unreachable }

    /// <summary>
    /// The robots' map of the whole world, so they can walk anywhere without a NavMesh. The map is cut into
    /// 256 x 256 squares (16 m each on the 4 km Smile map); every square knows whether it is dry land and whether it is
    /// too steep for legs. The map is learned in the first seconds of play, a little every frame, then never again.
    /// A robot that wants to go far asks for a route (A* over the squares, one search per frame at most) and gets a
    /// handful of waypoints back; the robot's own steering handles trees, rocks and houses on the way. A robot that
    /// gets stuck marks the square in front of it as blocked for a while, so the next route goes round.
    /// About 2 MB of tables shared by all robots, nothing allocated after start.
    /// </summary>
    public static class MindAtlas
    {
        public const int N = 256;
        const int Cells = N * N;
        const byte Known = 1, Dry = 2, Gentle = 4, Blocked = 8;
        const int MaxExpand = 40000;

        static readonly byte[] s_cell = new byte[Cells];
        static readonly ushort[] s_walkRegion = new ushort[Cells];    // connected walkable area a square belongs to (0 = none)
        static readonly ushort[] s_hoverRegion = new ushort[Cells];   // the same for robots that fly

        // A* scratch
        static readonly float[] s_g = new float[Cells];
        static readonly int[] s_parent = new int[Cells];
        static readonly int[] s_seen = new int[Cells];     // == s_search: has a cost in this search
        static readonly int[] s_closed = new int[Cells];   // == s_search: finished
        static readonly long[] s_heap = new long[Cells * 2];
        static readonly int[] s_chain = new int[2048];
        static readonly int[] s_stack = new int[Cells];
        static int s_search, s_heapCount, s_pathFrame = -1;

        // squares robots got stuck at; the oldest is forgiven when the list is full
        static readonly int[] s_stuck = new int[48];
        static int s_stuckNext;

        static readonly Stopwatch s_watch = new Stopwatch();
        static float s_minX, s_minZ, s_size = 16f, s_water = 40.4f, s_maxSlope = 30f;
        static int s_bake, s_openCells;
        static bool s_started, s_ready;

        /// <summary>True once the whole map has been learned.</summary>
        public static bool Ready => s_ready;
        /// <summary>How much of the map has been learned, 0..1.</summary>
        public static float Progress => s_ready ? 1f : s_bake / (float)Cells;
        /// <summary>Side of one map square in metres.</summary>
        public static float CellSize => s_size;
        /// <summary>Number of squares a walking robot can stand on.</summary>
        public static int WalkableCells => s_openCells;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_started = s_ready = false;
            s_bake = s_openCells = 0;
            s_search = 0;
            s_pathFrame = -1;
            System.Array.Clear(s_cell, 0, Cells);
            System.Array.Clear(s_seen, 0, Cells);
            System.Array.Clear(s_closed, 0, Cells);
            for (int i = 0; i < s_stuck.Length; i++) s_stuck[i] = -1;
            s_stuckNext = 0;
        }

        // ================================================================ learning the map
        static bool Begin(float waterLevel, float maxSlope)
        {
            Terrain[] tiles = Terrain.activeTerrains;   // once, at start
            if (tiles == null || tiles.Length == 0) return false;
            float minX = float.PositiveInfinity, minZ = float.PositiveInfinity, maxX = float.NegativeInfinity, maxZ = float.NegativeInfinity;
            for (int i = 0; i < tiles.Length; i++)
            {
                Terrain t = tiles[i];
                if (!t || !t.terrainData) continue;
                Vector3 p = t.GetPosition(), sz = t.terrainData.size;
                minX = Mathf.Min(minX, p.x); minZ = Mathf.Min(minZ, p.z);
                maxX = Mathf.Max(maxX, p.x + sz.x); maxZ = Mathf.Max(maxZ, p.z + sz.z);
            }
            if (float.IsInfinity(minX)) return false;
            s_minX = minX; s_minZ = minZ;
            s_size = Mathf.Max(1f, Mathf.Max(maxX - minX, maxZ - minZ) / N);
            s_water = waterLevel;
            s_maxSlope = maxSlope;
            s_started = true;
            return true;
        }

        /// <summary>Learns a bit more of the map; call every frame until <see cref="Ready"/>. Costs at most <paramref name="budgetMs"/> per call.</summary>
        public static void BakeStep(float budgetMs, float waterLevel, float maxSlope)
        {
            if (s_ready) return;
            if (!s_started && !Begin(waterLevel, maxSlope)) return;
            s_watch.Restart();
            while (s_bake < Cells)
            {
                BakeCell(s_bake++);
                if ((s_bake & 7) == 0 && s_watch.Elapsed.TotalMilliseconds >= budgetMs) return;
            }
            LabelRegions(s_walkRegion, false);
            LabelRegions(s_hoverRegion, true);
            s_ready = true;
        }

        static void BakeCell(int i)
        {
            float x = s_minX + (i % N + 0.5f) * s_size, z = s_minZ + (i / N + 0.5f) * s_size;
            if (!SFTerrain.Sample(x, z, out float h)) { s_cell[i] = 0; return; }
            byte c = Known;
            float o = s_size * 0.3f;
            bool dry = h >= s_water && SFTerrain.Height(x - o, z - o, h) >= s_water && SFTerrain.Height(x + o, z - o, h) >= s_water
                       && SFTerrain.Height(x - o, z + o, h) >= s_water && SFTerrain.Height(x + o, z + o, h) >= s_water;
            if (dry)
            {
                c |= Dry;
                int steep = 0;
                if (SFTerrain.SlopeDeg(x, z) > s_maxSlope) steep++;
                if (SFTerrain.SlopeDeg(x - o, z - o) > s_maxSlope) steep++;
                if (SFTerrain.SlopeDeg(x + o, z - o) > s_maxSlope) steep++;
                if (SFTerrain.SlopeDeg(x - o, z + o) > s_maxSlope) steep++;
                if (SFTerrain.SlopeDeg(x + o, z + o) > s_maxSlope) steep++;
                if (steep <= 1) { c |= Gentle; s_openCells++; }   // one steep corner is fine: the robot steers round it
            }
            s_cell[i] = c;
        }

        /// <summary>Flood fill: gives every connected patch of open squares its own number.</summary>
        static void LabelRegions(ushort[] region, bool hover)
        {
            System.Array.Clear(region, 0, Cells);
            ushort next = 1;
            for (int start = 0; start < Cells; start++)
            {
                if (region[start] != 0 || !Open(start, hover)) continue;
                if (next == ushort.MaxValue) break;
                int top = 0;
                s_stack[top++] = start;
                region[start] = next;
                while (top > 0)
                {
                    int cur = s_stack[--top];
                    int cx = cur % N, cz = cur / N;
                    if (cx > 0) Visit(cur - 1, region, next, hover, ref top);
                    if (cx < N - 1) Visit(cur + 1, region, next, hover, ref top);
                    if (cz > 0) Visit(cur - N, region, next, hover, ref top);
                    if (cz < N - 1) Visit(cur + N, region, next, hover, ref top);
                }
                next++;
            }
        }

        static void Visit(int i, ushort[] region, ushort label, bool hover, ref int top)
        {
            if (region[i] != 0 || !Open(i, hover)) return;
            region[i] = label;
            s_stack[top++] = i;
        }

        // ================================================================ lookups
        static bool Open(int i, bool hover)
        {
            byte c = s_cell[i];
            return hover ? (c & (Known | Dry | Blocked)) == (Known | Dry)
                         : (c & (Known | Dry | Gentle | Blocked)) == (Known | Dry | Gentle);
        }

        static int CellOf(float x, float z)
        {
            int cx = Mathf.FloorToInt((x - s_minX) / s_size), cz = Mathf.FloorToInt((z - s_minZ) / s_size);
            return cx < 0 || cz < 0 || cx >= N || cz >= N ? -1 : cz * N + cx;
        }

        static Vector2 Centre(int i) => new Vector2(s_minX + (i % N + 0.5f) * s_size, s_minZ + (i / N + 0.5f) * s_size);

        /// <summary>The square itself if it is open, else the nearest open one within 4 squares, else -1.</summary>
        static int Snap(int i, bool hover)
        {
            if (i < 0) return -1;
            if (Open(i, hover)) return i;
            int cx = i % N, cz = i / N;
            for (int r = 1; r <= 4; r++)
                for (int dz = -r; dz <= r; dz++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Abs(dx) != r && Mathf.Abs(dz) != r) continue;   // only the ring
                        int nx = cx + dx, nz = cz + dz;
                        if (nx < 0 || nz < 0 || nx >= N || nz >= N) continue;
                        int n = nz * N + nx;
                        if (Open(n, hover)) return n;
                    }
            return -1;
        }

        /// <summary>Can a robot standing at <paramref name="from"/> walk (or fly) to <paramref name="to"/> at all?</summary>
        public static bool Reachable(Vector3 from, Vector3 to, bool hover)
        {
            if (!s_ready) return false;
            int a = Snap(CellOf(from.x, from.z), hover), b = Snap(CellOf(to.x, to.z), hover);
            if (a < 0 || b < 0) return false;
            ushort[] region = hover ? s_hoverRegion : s_walkRegion;
            return region[a] != 0 && region[a] == region[b];
        }

        /// <summary>A random spot between <paramref name="minDist"/> and <paramref name="maxDist"/> away that the robot can actually get to.</summary>
        public static bool RandomDestination(Vector3 from, float minDist, float maxDist, bool hover, out Vector3 dest)
        {
            dest = from;
            if (!s_ready) return false;
            int a = Snap(CellOf(from.x, from.z), hover);
            if (a < 0) return false;
            ushort[] region = hover ? s_hoverRegion : s_walkRegion;
            ushort mine = region[a];
            if (mine == 0) return false;
            for (int k = 0; k < 16; k++)
            {
                float ang = Random.value * Mathf.PI * 2f, d = Random.Range(minDist, maxDist);
                int c = CellOf(from.x + Mathf.Sin(ang) * d, from.z + Mathf.Cos(ang) * d);
                if (c < 0 || region[c] != mine || !Open(c, hover)) continue;
                Vector2 p = Centre(c);
                dest = new Vector3(p.x + Random.Range(-0.3f, 0.3f) * s_size, 0f, p.y + Random.Range(-0.3f, 0.3f) * s_size);
                return true;
            }
            return false;
        }

        /// <summary>
        /// A robot walked into something the map doesn't know (a house, a fence) on its way to <paramref name="toward"/>:
        /// the square ahead counts as blocked until 48 newer reports have pushed it out again.
        /// </summary>
        public static void ReportStuck(Vector3 pos, Vector3 toward)
        {
            if (!s_ready) return;
            Vector3 d = toward - pos; d.y = 0f;
            if (d.sqrMagnitude < 0.01f) return;
            d.Normalize();
            int here = CellOf(pos.x, pos.z);
            int c = CellOf(pos.x + d.x * s_size, pos.z + d.z * s_size);
            if (c < 0 || c == here || (s_cell[c] & Blocked) != 0) return;
            int old = s_stuck[s_stuckNext];
            if (old >= 0) s_cell[old] &= unchecked((byte)~Blocked);
            s_stuck[s_stuckNext] = c;
            s_stuckNext = (s_stuckNext + 1) % s_stuck.Length;
            s_cell[c] |= Blocked;
        }

        // ================================================================ routes (A*)
        /// <summary>
        /// Finds a route from <paramref name="from"/> to <paramref name="to"/> and writes its corner points (x, z) into
        /// <paramref name="route"/>. <paramref name="partial"/>: the buffer was too small for the whole trip, ask again
        /// at the last point. Only one search runs per frame; a second caller gets <see cref="MindRoute.Busy"/>.
        /// </summary>
        public static MindRoute FindPath(Vector3 from, Vector3 to, bool hover, Vector2[] route, out int count, out bool partial)
        {
            count = 0;
            partial = false;
            if (!s_ready) return MindRoute.NotReady;
            int frame = Time.frameCount;
            if (s_pathFrame == frame) return MindRoute.Busy;
            int a = Snap(CellOf(from.x, from.z), hover), b = Snap(CellOf(to.x, to.z), hover);
            if (a < 0 || b < 0) return MindRoute.Unreachable;
            ushort[] region = hover ? s_hoverRegion : s_walkRegion;
            if (region[a] == 0 || region[a] != region[b]) return MindRoute.Unreachable;
            Vector2 goal = CellOf(to.x, to.z) == b ? new Vector2(to.x, to.z) : Centre(b);
            if (a == b) { route[0] = goal; count = 1; return MindRoute.Found; }
            s_pathFrame = frame;

            if (++s_search == int.MaxValue) { s_search = 1; System.Array.Clear(s_seen, 0, Cells); System.Array.Clear(s_closed, 0, Cells); }
            s_heapCount = 0;
            int bx = b % N, bz = b / N;
            s_g[a] = 0f;
            s_parent[a] = -1;
            s_seen[a] = s_search;
            Push(a, 0f);
            bool found = false;
            int expanded = 0;
            while (s_heapCount > 0)
            {
                int cur = Pop();
                if (s_closed[cur] == s_search) continue;
                s_closed[cur] = s_search;
                if (cur == b) { found = true; break; }
                if (++expanded > MaxExpand) break;
                int cx = cur % N, cz = cur / N;
                float g0 = s_g[cur];
                for (int dz = -1; dz <= 1; dz++)
                {
                    int nz = cz + dz;
                    if (nz < 0 || nz >= N) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dz == 0) continue;
                        int nx = cx + dx;
                        if (nx < 0 || nx >= N) continue;
                        int nb = nz * N + nx;
                        if (s_closed[nb] == s_search || !Open(nb, hover)) continue;
                        bool diag = dx != 0 && dz != 0;
                        if (diag && (!Open(cz * N + nx, hover) || !Open(nz * N + cx, hover))) continue;   // no squeezing past corners
                        float g = g0 + (diag ? 1.41421f : 1f);
                        if (s_seen[nb] == s_search && g >= s_g[nb]) continue;
                        s_seen[nb] = s_search;
                        s_g[nb] = g;
                        s_parent[nb] = cur;
                        if (s_heapCount >= s_heap.Length) { expanded = MaxExpand + 1; break; }
                        int ax = Mathf.Abs(nx - bx), az = Mathf.Abs(nz - bz);
                        float h = (ax > az ? ax + 0.41421f * az : az + 0.41421f * ax) * 1.2f;   // a bit greedy: far fewer squares looked at
                        Push(nb, g + h);
                    }
                }
            }
            if (!found) return MindRoute.Unreachable;

            // the chain of squares from the start to the goal (only the first 2048 if the trip is very long)
            int len = 0;
            for (int c = b; c != a && c >= 0; c = s_parent[c]) len++;
            int keep = Mathf.Min(len, s_chain.Length);
            partial = keep < len;
            int k = len;
            for (int c = b; c != a && c >= 0; c = s_parent[c]) { k--; if (k < keep) s_chain[k] = c; }

            // keep only the corners: from each point, skip ahead as far as a straight line stays on open squares
            int at = a, idx = 0;
            while (idx < keep)
            {
                int far = idx;
                int limit = Mathf.Min(keep, idx + 64);
                for (int j = idx + 1; j < limit; j++)
                {
                    if (!LineOpen(at, s_chain[j], hover)) break;
                    far = j;
                }
                if (count == route.Length) { partial = true; break; }
                int cell = s_chain[far];
                route[count++] = cell == b ? goal : Centre(cell);
                at = cell;
                idx = far + 1;
            }
            return MindRoute.Found;
        }

        static bool LineOpen(int a, int b, bool hover)
        {
            int ax = a % N, az = a / N, bx = b % N, bz = b / N;
            int steps = Mathf.Max(Mathf.Abs(bx - ax), Mathf.Abs(bz - az)) * 2;
            if (steps == 0) return true;
            for (int i = 1; i < steps; i++)
            {
                float t = i / (float)steps;
                int x = Mathf.RoundToInt(Mathf.Lerp(ax, bx, t)), z = Mathf.RoundToInt(Mathf.Lerp(az, bz, t));
                if (!Open(z * N + x, hover)) return false;
            }
            return true;
        }

        // a binary heap of (cost, square) packed into one long, so the smallest cost comes out first
        static void Push(int cell, float cost)
        {
            long v = ((long)(int)(cost * 1024f) << 32) | (uint)cell;
            int i = s_heapCount++;
            while (i > 0)
            {
                int p = (i - 1) >> 1;
                if (s_heap[p] <= v) break;
                s_heap[i] = s_heap[p];
                i = p;
            }
            s_heap[i] = v;
        }

        static int Pop()
        {
            long top = s_heap[0];
            long last = s_heap[--s_heapCount];
            int i = 0;
            while (true)
            {
                int l = i * 2 + 1;
                if (l >= s_heapCount) break;
                int r = l + 1;
                int c = r < s_heapCount && s_heap[r] < s_heap[l] ? r : l;
                if (s_heap[c] >= last) break;
                s_heap[i] = s_heap[c];
                i = c;
            }
            s_heap[i] = last;
            return (int)(top & 0xffffffffL);
        }

#if UNITY_EDITOR
        /// <summary>Editor tools (outside Play mode): learn the whole map right now.</summary>
        public static bool EditorBake(float waterLevel, float maxSlope)
        {
            ResetStatics();
            BakeStep(1e9f, waterLevel, maxSlope);
            return s_ready;
        }

        /// <summary>Editor tools: is the map square at this point open for a walking robot?</summary>
        public static bool EditorOpenAt(Vector3 p)
        {
            int c = CellOf(p.x, p.z);
            return s_ready && c >= 0 && Open(c, false);
        }

        /// <summary>Monitor: 0 unknown, 1 water, 2 too steep for legs, 3 open, 4 blocked by experience.</summary>
        public static int DebugCell(int cx, int cz)
        {
            byte c = s_cell[cz * N + cx];
            if ((c & Known) == 0) return 0;
            if ((c & Dry) == 0) return 1;
            if ((c & Blocked) != 0) return 4;
            return (c & Gentle) != 0 ? 3 : 2;
        }
#endif
    }
}
