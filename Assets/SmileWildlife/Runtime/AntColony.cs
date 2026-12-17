using SmileCharacter;
using UnityEngine;
using UnityEngine.Rendering;

namespace SmileWildlife
{
    /// <summary>
    /// A living ant colony around a mound. Every ant is a tiny 3D ant (mesh made in code) drawn with GPU instancing, and
    /// has a small brain:
    ///  - Forage: walks out along a wiggly path to one of the colony's food spots,
    ///  - Carry: picks up a crumb there (a pale speck on its back) and heads home,
    ///  - Home: disappears into the mound, rests a moment, comes out again,
    ///  - Explore: a few scouts wander about at random and sometimes find a new food spot,
    ///  - Panic: when Alex steps close, nearby ants scatter at double speed, then calm down and carry on.
    /// Ants follow the terrain, legs twitch while they walk. Only runs while Alex is within <see cref="activeDistance"/>.
    /// No per-frame allocations; one draw call per 1023 ants.
    /// </summary>
    public class AntColony : MonoBehaviour
    {
        [Tooltip("How many ants live here.")]
        public int count = 220;
        [Tooltip("Ant body length (m). Real wood ants are ~0.01; game ants need to be a bit bigger to be seen.")]
        public float antSize = 0.035f;
        public float speed = 0.12f;
        [Tooltip("Radius of the mound: ants enter / leave at its edge.")]
        public float moundRadius = 1.2f;
        [Tooltip("How far food spots can be from the mound (m).")]
        public float forageRadius = 7f;
        public int foodSpots = 4;
        public float activeDistance = 45f;
        public float panicRadius = 1.6f;

        enum State : byte { Forage, Carry, Home, Explore, Panic }

        struct Ant
        {
            public Vector2 pos, dir;
            public State state, before;
            public int food;
            public float timer, wiggle, phase;
        }

        Ant[] _ants;
        Vector2[] _food;
        Matrix4x4[] _matrices, _crumbs;
        int _crumbCount;
        // shared by every colony on the map (hundreds of mounds): one mesh, one material each
        static Mesh s_antMesh, s_crumbMesh;
        static Material s_antMat, s_crumbMat;
        static RenderParams s_rpAnt, s_rpCrumb;
        bool _ready;
        static Transform s_player;
        static float s_nextPlayerSearch;
        Transform _player => s_player;
        Terrain[] _terrains;
        // perf: hundreds of colonies run Update every frame, almost all of them only to find out Alex is far away.
        // Alex's position is read once per frame for all of them, and a sleeping colony uses its remembered position.
        static Vector3 s_playerPos;
        static bool s_hasPlayer;
        static int s_playerFrame = -1;
        Vector3 _pos;
        // terrain tiles as plain numbers, so an ant's height costs one terrain lookup instead of asking every tile
        Vector3[] _tileMin, _tileSize;
        int _lastTile;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { s_antMesh = s_crumbMesh = null; s_antMat = s_crumbMat = null; s_player = null; s_nextPlayerSearch = 0f; s_hasPlayer = false; s_playerFrame = -1; }

        void OnEnable() { _pos = transform.position; }

        static void MakeShared()
        {
            if (s_antMesh) return;
            s_antMesh = BuildAntMesh();
            s_crumbMesh = BuildCrumbMesh();
            Shader lit = Shader.Find("HDRP/Lit") ?? Shader.Find("Standard");
            s_antMat = new Material(lit) { name = "Ant", enableInstancing = true, hideFlags = HideFlags.DontSave };
            s_antMat.SetColor("_BaseColor", new Color(0.09f, 0.05f, 0.03f));   // dark reddish-brown wood ant
            s_antMat.SetFloat("_Smoothness", 0.7f);
            s_crumbMat = new Material(lit) { name = "AntCrumb", enableInstancing = true, hideFlags = HideFlags.DontSave };
            s_crumbMat.SetColor("_BaseColor", new Color(0.85f, 0.78f, 0.6f));
            s_rpAnt = new RenderParams(s_antMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
            s_rpCrumb = new RenderParams(s_crumbMat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
        }

        /// <summary>Creates the ants the first time Alex comes near (hundreds of far-away colonies cost almost nothing).</summary>
        void Init()
        {
            _ready = true;
            MakeShared();
            count = Mathf.Clamp(count, 1, 1023);
            _terrains = Terrain.activeTerrains;

            Vector2 c = Center;
            _food = new Vector2[Mathf.Max(1, foodSpots)];
            for (int i = 0; i < _food.Length; i++) _food[i] = c + Random.insideUnitCircle.normalized * Random.Range(forageRadius * 0.45f, forageRadius);

            _ants = new Ant[count];
            _matrices = new Matrix4x4[count];
            _crumbs = new Matrix4x4[count];
            for (int i = 0; i < count; i++)
            {
                var a = new Ant { phase = Random.value * 10f, wiggle = Random.Range(-1f, 1f) };
                float r = Random.value;
                a.state = r < 0.12f ? State.Explore : r < 0.5f ? State.Forage : r < 0.85f ? State.Carry : State.Home;
                a.food = Random.Range(0, _food.Length);
                // start somewhere along their journey so the trails are already busy
                Vector2 f = _food[a.food];
                a.pos = Vector2.Lerp(c + (f - c).normalized * moundRadius, f, Random.value) + Random.insideUnitCircle * 0.3f;
                a.dir = Random.insideUnitCircle.normalized;
                a.timer = Random.Range(0f, 3f);
                _ants[i] = a;
            }
        }


        Vector2 Center => new Vector2(transform.position.x, transform.position.z);

        void Update()
        {
            int frame = Time.frameCount;
            if (frame != s_playerFrame)
            {
                // first colony of the frame: find / read Alex once for everybody
                s_playerFrame = frame;
                if (s_player == null && Time.time >= s_nextPlayerSearch)
                {
                    s_nextPlayerSearch = Time.time + 2f;   // one search shared by all colonies
                    s_player ??= FindAnyObjectByType<PlayerController>()?.transform;
                }
                s_hasPlayer = s_player != null;
                if (s_hasPlayer) s_playerPos = s_player.position;
            }
            if (s_hasPlayer && (s_playerPos - _pos).sqrMagnitude > activeDistance * activeDistance) return;   // nobody watching: sleep
            _pos = transform.position;   // awake: keep up if the mound was moved
            if (!_ready) Init();

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            float now = Time.time;
            Vector2 c = new Vector2(_pos.x, _pos.z);
            Vector2 alex = s_hasPlayer ? new Vector2(s_playerPos.x, s_playerPos.z) : new Vector2(1e9f, 1e9f);
            float panic2 = panicRadius * panicRadius;
            _crumbCount = 0;

            for (int i = 0; i < _ants.Length; i++)
            {
                ref Ant a = ref _ants[i];

                // Alex's feet: run!
                Vector2 fromAlex = a.pos - alex;
                if (a.state != State.Home && fromAlex.sqrMagnitude < panic2)
                {
                    if (a.state != State.Panic) { a.before = a.state; a.state = State.Panic; }
                    a.timer = Random.Range(1.5f, 3f);
                    a.dir = (fromAlex.normalized + Random.insideUnitCircle * 0.6f).normalized;
                }

                Vector2 target = a.pos + a.dir;
                float v = speed;
                switch (a.state)
                {
                    case State.Forage:
                        target = _food[a.food];
                        if ((a.pos - target).sqrMagnitude < 0.04f) { a.state = State.Carry; a.timer = Random.Range(0.3f, 1f); }   // grab a crumb
                        break;
                    case State.Carry:
                        target = c + (a.pos - c).normalized * moundRadius * 0.6f;
                        v *= 0.8f;   // crumbs are heavy
                        if ((a.pos - c).sqrMagnitude < moundRadius * moundRadius * 0.5f) { a.state = State.Home; a.timer = Random.Range(2f, 8f); }
                        break;
                    case State.Home:
                        a.timer -= dt;
                        if (a.timer <= 0f)
                        {
                            // back out at the mound's edge, off to a food spot (or scouting)
                            a.food = Random.Range(0, _food.Length);
                            Vector2 f = _food[a.food];
                            a.pos = c + ((f - c).normalized + Random.insideUnitCircle * 0.4f).normalized * moundRadius;
                            a.state = Random.value < 0.1f ? State.Explore : State.Forage;
                            a.timer = Random.Range(6f, 15f);
                        }
                        continue;   // inside: not drawn
                    case State.Explore:
                        a.timer -= dt;
                        if (Random.value < dt * 0.8f) a.dir = (a.dir + Random.insideUnitCircle * 1.2f).normalized;
                        target = a.pos + a.dir;
                        if ((a.pos - c).sqrMagnitude > forageRadius * forageRadius * 1.6f) a.dir = (c - a.pos).normalized;   // too far: turn back
                        if (a.timer <= 0f)
                        {
                            // found something? sometimes the scout's spot becomes a new food source for everyone
                            if (Random.value < 0.25f) _food[Random.Range(0, _food.Length)] = a.pos;
                            a.state = State.Carry;
                        }
                        break;
                    case State.Panic:
                        v *= 2.2f;
                        a.timer -= dt;
                        target = a.pos + a.dir;
                        if (a.timer <= 0f) a.state = a.before == State.Panic ? State.Forage : a.before;
                        break;
                }

                // steer towards the target with an ant's typical zig-zag
                Vector2 want = target - a.pos;
                if (want.sqrMagnitude > 1e-6f) want.Normalize(); else want = a.dir;
                float zig = Mathf.Sin(now * 9f + a.phase) * 0.55f + a.wiggle * 0.25f;
                want = Rotate(want, zig);
                a.dir = Vector2.Lerp(a.dir, want, 1f - Mathf.Exp(-8f * dt)).normalized;
                if (a.state == State.Carry && a.timer > 0f) { a.timer -= dt; }   // pausing to pick up the crumb
                else a.pos += a.dir * v * dt;

                // to the world
                float y = Height(a.pos);
                var rot = Quaternion.LookRotation(new Vector3(a.dir.x, 0f, a.dir.y), Vector3.up);
                float s = antSize * (0.85f + 0.3f * Mathf.Abs(a.wiggle));
                float legs = 1f + 0.08f * Mathf.Sin(now * 40f + a.phase);   // scuttling twitch
                var p = new Vector3(a.pos.x, y + s * 0.12f, a.pos.y);
                _matrices[i] = Matrix4x4.TRS(p, rot, new Vector3(s * legs, s, s));
                if (a.state == State.Carry) _crumbs[_crumbCount++] = Matrix4x4.TRS(p + Vector3.up * s * 0.35f + rot * Vector3.forward * s * 0.35f, rot, Vector3.one * s * 0.35f);
            }

            // ants at home are hidden: collapse their matrices to nothing
            for (int i = 0; i < _ants.Length; i++) if (_ants[i].state == State.Home) _matrices[i] = Matrix4x4.zero;
            Graphics.RenderMeshInstanced(s_rpAnt, s_antMesh, 0, _matrices, _ants.Length);
            if (_crumbCount > 0) Graphics.RenderMeshInstanced(s_rpCrumb, s_crumbMesh, 0, _crumbs, _crumbCount);
        }

        static Vector2 Rotate(Vector2 v, float rad)
        {
            float cs = Mathf.Cos(rad), sn = Mathf.Sin(rad);
            return new Vector2(v.x * cs - v.y * sn, v.x * sn + v.y * cs);
        }

        float Height(Vector2 p)
        {
            var w = new Vector3(p.x, 0f, p.y);
            var ts = _terrains ?? Terrain.activeTerrains;   // (gizmos can ask before the colony woke up)
            int n = ts.Length;
            if (_tileMin == null || _tileMin.Length != n) CacheTiles(ts);
            for (int k = 0; k < n; k++)
            {
                int i = _lastTile + k; if (i >= n) i -= n;   // start with the tile the previous ant stood on
                Vector3 o = _tileMin[i], s = _tileSize[i];
                if (p.x >= o.x && p.y >= o.z && p.x <= o.x + s.x && p.y <= o.z + s.z)
                {
                    var t = ts[i];
                    if (!t) continue;
                    _lastTile = i;
                    return o.y + t.SampleHeight(w);
                }
            }
            return transform.position.y;
        }

        void CacheTiles(Terrain[] ts)
        {
            _tileMin = new Vector3[ts.Length];
            _tileSize = new Vector3[ts.Length];
            _lastTile = 0;
            for (int i = 0; i < ts.Length; i++)
            {
                var t = ts[i];
                if (!t) { _tileSize[i] = new Vector3(-1f, -1f, -1f); continue; }   // missing tile: never matches
                _tileMin[i] = t.GetPosition();
                _tileSize[i] = t.terrainData.size;
            }
        }

        // ================================================================ meshes (built once)
        /// <summary>A little ant, 1 unit long: head, thorax, big abdomen and six legs (low-poly, ~300 triangles).</summary>
        static Mesh BuildAntMesh()
        {
            var cb = new CombineInstance[9];
            Mesh sphere = Resources.GetBuiltinResource<Mesh>("New-Sphere.fbx");
            Mesh cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            int k = 0;
            cb[k++] = new CombineInstance { mesh = sphere, transform = Matrix4x4.TRS(new Vector3(0f, 0.12f, 0.38f), Quaternion.identity, new Vector3(0.2f, 0.17f, 0.2f)) };    // head
            cb[k++] = new CombineInstance { mesh = sphere, transform = Matrix4x4.TRS(new Vector3(0f, 0.14f, 0.12f), Quaternion.identity, new Vector3(0.16f, 0.15f, 0.3f)) };   // thorax
            cb[k++] = new CombineInstance { mesh = sphere, transform = Matrix4x4.TRS(new Vector3(0f, 0.16f, -0.25f), Quaternion.identity, new Vector3(0.3f, 0.26f, 0.42f)) };  // abdomen
            for (int side = -1; side <= 1; side += 2)
                for (int leg = 0; leg < 3; leg++)
                {
                    float z = 0.2f - leg * 0.1f;
                    var rot = Quaternion.Euler(0f, side * (60f - leg * 30f) + (side < 0 ? 180f : 0f), side * 25f);
                    cb[k++] = new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(new Vector3(side * 0.15f, 0.08f, z), rot, new Vector3(0.32f, 0.025f, 0.025f)) };
                }
            var m = new Mesh { name = "Ant", hideFlags = HideFlags.DontSave };
            m.CombineMeshes(cb, true, true);
            m.RecalculateBounds();
            return m;
        }

        static Mesh BuildCrumbMesh()
        {
            var m = Instantiate(Resources.GetBuiltinResource<Mesh>("New-Sphere.fbx"));
            m.name = "AntCrumb";
            m.hideFlags = HideFlags.DontSave;
            return m;
        }

#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.6f, 0.35f, 0.1f, 0.5f);
            Gizmos.DrawWireSphere(transform.position, moundRadius);
            Gizmos.color = new Color(0.9f, 0.8f, 0.3f, 0.35f);
            Gizmos.DrawWireSphere(transform.position, forageRadius);
            if (_food != null) foreach (var f in _food) Gizmos.DrawSphere(new Vector3(f.x, Height(f) + 0.05f, f.y), 0.1f);
        }
#endif
    }
}
