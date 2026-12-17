using System.Diagnostics;
using SmileFarm;
using UnityEngine;

namespace SmileMind
{
    /// <summary>What <see cref="MindDetour.Collect"/> answers.</summary>
    public enum MindDetourState { None, Working, Found }

    /// <summary>
    /// The way round things the big map (<see cref="MindAtlas"/>) is too coarse to know: the wall of a hangar, a fence,
    /// a parked truck. A robot that walks but gets no closer to its goal asks here. The planner feels out the 80 m
    /// around the robot in 1.25 m squares (is there room for this robot's body?), searches for a way to the goal - or,
    /// when the goal is further away, to the edge of that area on the goal's side - and hands back a few corner points:
    /// out through the door, round the corner, on you go.
    /// Only one robot is served at a time and the work is spread over frames (the director gives it about a
    /// millisecond per frame), so a robot waits a moment for its answer and the game never hitches. Nothing is
    /// allocated after start.
    /// </summary>
    public static class MindDetour
    {
        public const int N = 64;
        public const float Cell = 1.25f;
        const int Cells = N * N;
        const byte Unknown = 0, Free = 1, Solid = 2;
        const float Timeout = 6f;          // an answer nobody collects is thrown away after this
        const int MaxCorners = 12;

        static readonly byte[] s_state = new byte[Cells];
        static readonly byte[] s_mark = new byte[Cells];      // 1 = has a cost, 2 = finished
        static readonly float[] s_g = new float[Cells];
        static readonly int[] s_parent = new int[Cells];
        static readonly long[] s_heap = new long[Cells * 8];
        static readonly int[] s_chain = new int[Cells];
        static readonly Vector2[] s_result = new Vector2[MaxCorners];
        static readonly Collider[] s_overlap = new Collider[16];
        static readonly Stopwatch s_watch = new Stopwatch();

        static MindRobot s_owner;
        static SFLostRobot s_body;
        static Transform s_self;
        static bool s_working, s_found, s_goalInside;
        static int s_heapCount, s_start, s_resultCount, s_bestCell, s_probes;
        static float s_minX, s_minZ, s_refY, s_radius, s_lo, s_hi, s_accept, s_bestDist, s_startDist, s_askedAt;
        static Vector2 s_goal;

        /// <summary>True while a robot's question is being worked on.</summary>
        public static bool Working => s_working;
        /// <summary>How many squares the last search had to feel out (monitor / tests).</summary>
        public static int LastProbes => s_probes;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_owner = null;
            s_body = null;
            s_self = null;
            s_working = s_found = false;
            s_resultCount = 0;
        }

        /// <summary>
        /// Asks for a way round from <paramref name="pos"/> to <paramref name="goal"/>. False when another robot's
        /// question is still being worked on (ask again a little later). The answer comes through <see cref="Collect"/>.
        /// </summary>
        public static bool Request(MindRobot owner, SFLostRobot body, CapsuleCollider capsule, Vector3 pos, Vector3 goal, float arrive)
        {
            if (!owner || !body) return false;
            float now = Time.time;
            if (s_owner && s_owner != owner && now - s_askedAt < Timeout) return false;
            s_owner = owner;
            s_body = body;
            s_self = body.transform;
            s_askedAt = now;
            s_working = true;
            s_found = false;
            s_resultCount = 0;
            s_probes = 0;

            // the robot's size: a capsule a bit slimmer than the real one (it may brush along walls), never thinner
            // than the squares are wide, and starting above kerbs, planks and floor slabs
            float half = N * Cell * 0.5f;
            s_minX = pos.x - half;
            s_minZ = pos.z - half;
            s_refY = pos.y;
            float lift = Mathf.Max(0f, pos.y - SFTerrain.Height(pos.x, pos.z, pos.y));
            float r = 0.4f, bottom = 0.3f, top = 1.6f;
            if (capsule)
            {
                Vector3 sc = capsule.transform.lossyScale;
                float sy = Mathf.Abs(sc.y);
                r = capsule.radius * Mathf.Max(Mathf.Abs(sc.x), Mathf.Abs(sc.z));
                float h = Mathf.Max(capsule.height * sy, r * 2f);
                bottom = capsule.center.y * sy - h * 0.5f;
                top = bottom + h;
            }
            s_radius = Mathf.Max(r * 0.8f, Cell * 0.5f + 0.05f);
            s_lo = Mathf.Max(lift + bottom, 0.45f);
            s_hi = Mathf.Max(lift + top, s_lo + s_radius * 2f);

            System.Array.Clear(s_state, 0, Cells);
            System.Array.Clear(s_mark, 0, Cells);
            s_goal = new Vector2(goal.x, goal.z);
            int gx = Mathf.FloorToInt((goal.x - s_minX) / Cell), gz = Mathf.FloorToInt((goal.z - s_minZ) / Cell);
            s_goalInside = gx >= 2 && gz >= 2 && gx < N - 2 && gz < N - 2;
            s_accept = Mathf.Max(arrive, Cell);
            s_startDist = Vector2.Distance(new Vector2(pos.x, pos.z), s_goal);
            s_bestCell = -1;
            s_bestDist = float.PositiveInfinity;

            s_start = (N / 2) * N + N / 2;
            s_state[s_start] = Free;       // wherever the robot stands, it stands there
            s_heapCount = 0;
            s_g[s_start] = 0f;
            s_parent[s_start] = -1;
            s_mark[s_start] = 1;
            Push(s_start, Heuristic(s_start));
            return true;
        }

        /// <summary>
        /// For the robot that asked: Working = not yet, Found = corner points copied into <paramref name="route"/>,
        /// None = walled in, nothing to walk round, or the question got lost.
        /// </summary>
        public static MindDetourState Collect(MindRobot owner, Vector2[] route, out int count)
        {
            count = 0;
            if (s_owner != owner) return MindDetourState.None;
            if (s_working) return MindDetourState.Working;
            s_owner = null;
            if (!s_found) return MindDetourState.None;
            count = Mathf.Min(s_resultCount, route.Length);
            for (int i = 0; i < count; i++) route[i] = s_result[i];
            return MindDetourState.Found;
        }

        /// <summary>Called by the director every frame: carries on with the search for at most <paramref name="budgetMs"/>.</summary>
        internal static void Step(float budgetMs)
        {
            if (!s_working) return;
            if (!s_owner || !s_body || !s_self || Time.time - s_askedAt > Timeout)
            {
                s_working = s_found = false;
                s_owner = null;
                return;
            }
            s_watch.Restart();
            int end = -1, pops = 0;
            while (s_heapCount > 0)
            {
                int cur = Pop();
                if (s_mark[cur] == 2) continue;
                s_mark[cur] = 2;
                int cx = cur % N, cz = cur / N;
                if (s_goalInside)
                {
                    float d = Vector2.Distance(Centre(cur), s_goal);
                    if (d <= s_accept) { end = cur; break; }
                    if (d < s_bestDist) { s_bestDist = d; s_bestCell = cur; }   // the closest it can get, should the goal be walled in
                }
                else if (cx <= 1 || cz <= 1 || cx >= N - 2 || cz >= N - 2) { end = cur; break; }   // out of the tangle, on the goal's side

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
                        if (s_mark[nb] == 2 || !IsFree(nb)) continue;
                        bool diag = dx != 0 && dz != 0;
                        if (diag && (!IsFree(cz * N + nx) || !IsFree(nz * N + cx))) continue;   // no squeezing past corners
                        float g = g0 + (diag ? 1.41421f : 1f);
                        if (s_mark[nb] == 1 && g >= s_g[nb]) continue;
                        s_mark[nb] = 1;
                        s_g[nb] = g;
                        s_parent[nb] = cur;
                        if (s_heapCount < s_heap.Length) Push(nb, g + Heuristic(nb));
                    }
                }
                if ((++pops & 3) == 0 && s_watch.Elapsed.TotalMilliseconds >= budgetMs) return;   // more next frame
            }

            // searched everything it could reach. A walled-in goal: go as close as possible, if that is any closer
            if (end < 0 && s_goalInside && s_bestCell >= 0 && s_bestDist < s_startDist - 1.5f) end = s_bestCell;
            Finish(end);
        }

        static void Finish(int end)
        {
            s_working = false;
            s_found = false;
            s_resultCount = 0;
            if (end < 0 || end == s_start) return;

            int len = 0;
            for (int c = end; c != s_start && c >= 0; c = s_parent[c]) len++;
            int k = len;
            for (int c = end; c != s_start && c >= 0; c = s_parent[c]) s_chain[--k] = c;

            // keep only the corners: from each point, skip ahead as far as a straight line stays free
            int at = s_start, idx = 0;
            while (idx < len && s_resultCount < MaxCorners)
            {
                int far = idx;
                int limit = Mathf.Min(len, idx + 48);
                for (int j = idx + 1; j < limit; j++)
                {
                    if (!LineFree(at, s_chain[j])) break;
                    far = j;
                }
                int cell = s_chain[far];
                s_result[s_resultCount++] = Centre(cell);
                at = cell;
                idx = far + 1;
            }
            // one straight line to where it was going anyway: there is nothing here to walk round
            s_found = s_resultCount > 1;
        }

        // ================================================================ feeling out the ground
        static Vector2 Centre(int i) => new Vector2(s_minX + (i % N + 0.5f) * Cell, s_minZ + (i / N + 0.5f) * Cell);

        static float Heuristic(int i) => Vector2.Distance(Centre(i), s_goal) / Cell;

        static bool IsFree(int i)
        {
            byte st = s_state[i];
            if (st != Unknown) return st == Free;
            Vector2 c = Centre(i);
            bool free = Probe(c.x, c.y);
            s_state[i] = free ? Free : Solid;
            return free;
        }

        /// <summary>Room for the robot's body here? Same rules as the body's own collisions (see SFLostRobot).</summary>
        static bool Probe(float x, float z)
        {
            s_probes++;
            if (!s_body.IsWalkable(new Vector3(x, 0f, z))) return false;   // water, a cliff, the end of the world
            float g = SFTerrain.Height(x, z, s_refY);
            var a = new Vector3(x, g + s_lo + s_radius, z);
            var b = new Vector3(x, Mathf.Max(g + s_hi - s_radius, a.y), z);
            int n = Physics.OverlapCapsuleNonAlloc(a, b, s_radius, s_overlap, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
            {
                Collider c = s_overlap[k];
                if (!c || c is TerrainCollider || c is CharacterController) continue;   // Alex steps aside
                Rigidbody rb = c.attachedRigidbody;
                if (rb)
                {
                    if (!rb.isKinematic) continue;                            // loose props get shoved
                    if (rb.TryGetComponent(out SFLostRobot _)) continue;      // other robots move on
                }
                if (c.transform.IsChildOf(s_self)) continue;                  // its own parts
                return false;
            }
            return true;
        }

        static bool LineFree(int a, int b)
        {
            int ax = a % N, az = a / N, bx = b % N, bz = b / N;
            int steps = Mathf.Max(Mathf.Abs(bx - ax), Mathf.Abs(bz - az)) * 3;
            for (int i = 1; i < steps; i++)
            {
                float t = i / (float)steps;
                int x = Mathf.RoundToInt(Mathf.Lerp(ax, bx, t)), z = Mathf.RoundToInt(Mathf.Lerp(az, bz, t));
                if (!IsFree(z * N + x)) return false;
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
    }
}
