using System;
using UnityEngine;

namespace SmileWeather
{
    /// <summary>
    /// Lightning. Picks when and where it strikes, builds the jagged bolt (one small mesh, reused), and gives the
    /// flash its flicker: a first bright stroke and a few weaker ones right after, like the real thing. Some
    /// strikes stay inside the clouds and only light up the sky. The picture is drawn by
    /// <see cref="SmileWeatherOverlayPass"/>; thunder is asked for through <see cref="Struck"/>.
    /// </summary>
    internal sealed class SmileWeatherLightning : IDisposable
    {
        private const int MainSegments = 28;
        private const int Branches = 3;
        private const int BranchSegments = 8;
        private const int MaxPulses = 5;
        private const float PulseFade = 0.075f;         // seconds for one stroke to fade to about a third
        private const float CloudBase = 1050f;          // metres above sea level where the bolt leaves the clouds
        private const float InCloudChance = 0.35f;

        private static readonly int FlashId = Shader.PropertyToID("_SmileWeatherFlash");
        private static readonly int FlashDirectionId = Shader.PropertyToID("_SmileWeatherFlashDir");
        private static readonly int BoltColorId = Shader.PropertyToID("_SmileBoltColor");

        private readonly SmileWeatherSettings _settings;
        private readonly System.Random _random;
        private readonly Mesh _mesh;
        private readonly Vector3[] _points = new Vector3[PointCount];
        private readonly Vector3[] _positions = new Vector3[PointCount * 2 + 4];
        private readonly Vector3[] _tangents = new Vector3[PointCount * 2 + 4];
        private readonly Vector4[] _uvs = new Vector4[PointCount * 2 + 4];
        private readonly float[] _pulseTime = new float[MaxPulses];
        private readonly float[] _pulsePeak = new float[MaxPulses];

        private int _pulses;
        private float _age = 100f;
        private float _strength;
        private float _countdown;
        private bool _armed;
        private bool _hasBolt;
        private Vector3 _strikeTop;
        private Vector3 _strikeGround;

        private const int PointCount = MainSegments + 1 + Branches * (BranchSegments + 1);

        /// <summary>A strike just happened: where it hit, how far from the camera, and 0..1 how strong.</summary>
        public event Action<Vector3, float, float> Struck;

        /// <summary>How much the flash lights the picture right now (0 = none).</summary>
        public float Flash { get; private set; }
        /// <summary>True while a bolt should be drawn.</summary>
        public bool BoltVisible { get; private set; }
        public Mesh BoltMesh => _mesh;

        public SmileWeatherLightning(SmileWeatherSettings settings, System.Random random)
        {
            _settings = settings;
            _random = random;
            _mesh = new Mesh { name = "SmileWeatherBolt", hideFlags = HideFlags.HideAndDontSave };
            _mesh.MarkDynamic();
            _mesh.SetVertices(_positions);
            _mesh.SetNormals(_tangents);
            _mesh.SetUVs(0, _uvs);
            _mesh.SetIndices(BuildIndices(), MeshTopology.Triangles, 0, false);
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
            Shader.SetGlobalVector(FlashId, Vector4.zero);
        }

        public void Tick(in SmileWeatherState state, Camera camera, float shelter, float dt)
        {
            // ---- when ---------------------------------------------------------------------------------
            float perMinute = state.LightningPerMinute;
            if (perMinute > 0.01f && camera != null)
            {
                if (!_armed)
                {
                    _armed = true;
                    _countdown = NextGap(perMinute) * 0.5f;
                }
                _countdown -= dt;
                if (_countdown <= 0f)
                {
                    Strike(camera);
                    _countdown = NextGap(perMinute);
                }
            }
            else
            {
                _armed = false;
            }

            // ---- the flicker --------------------------------------------------------------------------
            _age += dt;
            float envelope = 0f;
            for (int i = 0; i < _pulses; i++)
            {
                float since = _age - _pulseTime[i];
                if (since >= 0f) envelope += _pulsePeak[i] * Mathf.Exp(-since / PulseFade);
            }
            if (_pulses > 0 && _age > _pulseTime[_pulses - 1] + 0.7f)
            {
                _pulses = 0;
                envelope = 0f;
            }
            envelope = Mathf.Min(envelope, 1.3f);

            Flash = envelope * _strength * _settings.FlashStrength * (1f - 0.6f * shelter);
            BoltVisible = _hasBolt && envelope > 0.03f;

            if (Flash > 0.0005f || BoltVisible)
            {
                Vector3 towards = camera != null ? (_strikeTop + _strikeGround) * 0.5f - camera.transform.position : Vector3.up;
                float distance = towards.magnitude;
                towards = distance > 0.01f ? towards / distance : Vector3.up;
                Shader.SetGlobalVector(FlashId, new Vector4(0.78f * Flash, 0.85f * Flash, Flash, Flash));
                Shader.SetGlobalVector(FlashDirectionId, new Vector4(towards.x, towards.y, towards.z, _hasBolt ? 1f : 0f));
                float bolt = _settings.BoltBrightness * envelope;
                Shader.SetGlobalVector(BoltColorId, new Vector4(0.8f * bolt, 0.88f * bolt, bolt, 1f));
            }
            else
            {
                Shader.SetGlobalVector(FlashId, Vector4.zero);
            }
        }

        public void Dispose()
        {
            Shader.SetGlobalVector(FlashId, Vector4.zero);
            if (_mesh != null) UnityEngine.Object.Destroy(_mesh);
        }

        // Strikes come at random, on average perMinute of them each minute, never closer than 1.5 s.
        private float NextGap(float perMinute)
        {
            double u = 1.0 - _random.NextDouble();
            return Mathf.Max(1.5f, (float)(-Math.Log(u)) * 60f / perMinute);
        }

        private float Range(float min, float max) => min + (max - min) * (float)_random.NextDouble();

        private void Strike(Camera camera)
        {
            Transform view = camera.transform;
            Vector3 origin = view.position;

            // Where: mostly in front of the player, so the show is seen.
            Vector2 range = _settings.StrikeDistance;
            float near = Mathf.Min(range.x, range.y);
            float far = Mathf.Max(range.x, range.y);
            float distance = Range(near, far);
            float heading = Mathf.Atan2(view.forward.x, view.forward.z) * Mathf.Rad2Deg;
            heading += _random.NextDouble() < 0.7 ? Range(-50f, 50f) : Range(-180f, 180f);
            float radians = heading * Mathf.Deg2Rad;
            var ground = new Vector3(origin.x + Mathf.Sin(radians) * distance, origin.y, origin.z + Mathf.Cos(radians) * distance);
            if (Physics.Raycast(new Vector3(ground.x, 6000f, ground.z), Vector3.down, out RaycastHit hit, 12000f, ~0, QueryTriggerInteraction.Ignore))
                ground.y = hit.point.y;

            _strikeGround = ground;
            _strikeTop = new Vector3(ground.x + Range(-160f, 160f), Mathf.Max(CloudBase, ground.y + 500f), ground.z + Range(-160f, 160f));
            _hasBolt = _random.NextDouble() >= InCloudChance;
            float closeness = 1f - Mathf.InverseLerp(near, far, distance);
            _strength = Mathf.Lerp(0.35f, 1f, closeness) * (_hasBolt ? 1f : 0.55f);

            // How: one bright stroke, then one to three weaker ones a moment later.
            _pulses = 2 + _random.Next(0, MaxPulses - 2);
            float time = 0f;
            for (int i = 0; i < _pulses; i++)
            {
                _pulseTime[i] = time;
                _pulsePeak[i] = i == 0 ? 1f : Range(0.35f, 0.9f);
                time += Range(0.06f, 0.19f);
            }
            _age = 0f;

            if (_hasBolt) BuildBolt();
            Struck?.Invoke(ground, distance, _strength);
        }

        // ---- the bolt mesh ----------------------------------------------------------------------------
        // A ribbon: every point of the path owns two vertices, the shader pushes them apart sideways.
        //   position = point on the path     normal = direction of the path
        //   uv = (side -1/+1, half width in metres, brightness, 0 at the cloud .. 1 at the ground)
        // The last four vertices are a wide, faint glow around the whole bolt (negative brightness marks it).
        private void BuildBolt()
        {
            // Main channel: a random walk pulled back so it ends exactly on the strike point.
            Vector3 walk = Vector3.zero;
            _points[0] = _strikeTop;
            float step = Mathf.Max(8f, (_strikeTop.y - _strikeGround.y) / MainSegments * 0.75f);
            for (int i = 1; i <= MainSegments; i++)
            {
                walk += new Vector3(Range(-step, step), 0f, Range(-step, step));
                _points[i] = Vector3.Lerp(_strikeTop, _strikeGround, i / (float)MainSegments) + walk;
            }
            Vector3 miss = walk;
            for (int i = 1; i <= MainSegments; i++) _points[i] -= miss * (i / (float)MainSegments);

            int vertex = 0;
            WriteRibbon(0, MainSegments + 1, ref vertex, 1.7f, 1.2f, 1f, 1f);

            // Side branches: start on the main channel, run down and away, fade out.
            int point = MainSegments + 1;
            for (int b = 0; b < Branches; b++)
            {
                int start = 3 + _random.Next(0, MainSegments - 10);
                float angle = Range(0f, Mathf.PI * 2f);
                var away = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                float reach = Range(0.5f, 1.1f) * step;
                Vector3 at = _points[start];
                _points[point] = at;
                for (int i = 1; i <= BranchSegments; i++)
                {
                    at += away * (reach * Range(0.6f, 1.6f)) + new Vector3(Range(-step, step) * 0.4f, -step * Range(0.5f, 1.1f), Range(-step, step) * 0.4f);
                    _points[point + i] = at;
                }
                WriteRibbon(point, BranchSegments + 1, ref vertex, 0.9f, 0.25f, 0.5f, 0.1f);
                point += BranchSegments + 1;
            }

            // Glow.
            Vector3 down = (_strikeGround - _strikeTop).normalized;
            float glowWidth = 0.45f * (_strikeTop.y - _strikeGround.y);
            for (int i = 0; i < 4; i++)
            {
                bool bottom = i >= 2;
                _positions[vertex + i] = bottom ? _strikeGround : _strikeTop;
                _tangents[vertex + i] = down;
                _uvs[vertex + i] = new Vector4((i & 1) == 0 ? -1f : 1f, glowWidth, -0.05f, bottom ? 1f : 0f);
            }

            _mesh.SetVertices(_positions);
            _mesh.SetNormals(_tangents);
            _mesh.SetUVs(0, _uvs);
        }

        private void WriteRibbon(int first, int count, ref int vertex, float widthStart, float widthEnd, float brightStart, float brightEnd)
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 before = _points[first + Mathf.Max(i - 1, 0)];
                Vector3 after = _points[first + Mathf.Min(i + 1, count - 1)];
                Vector3 tangent = (after - before).normalized;
                float t = i / (float)(count - 1);
                float along = first == 0 ? t : 0.5f;
                float width = Mathf.Lerp(widthStart, widthEnd, t);
                float bright = Mathf.Lerp(brightStart, brightEnd, t);
                _positions[vertex] = _positions[vertex + 1] = _points[first + i];
                _tangents[vertex] = _tangents[vertex + 1] = tangent;
                _uvs[vertex] = new Vector4(-1f, width, bright, along);
                _uvs[vertex + 1] = new Vector4(1f, width, bright, along);
                vertex += 2;
            }
        }

        private static int[] BuildIndices()
        {
            int quads = MainSegments + Branches * BranchSegments + 1;
            var indices = new int[quads * 6];
            int n = 0;
            int vertex = 0;
            n = RibbonIndices(indices, n, vertex, MainSegments);
            vertex += (MainSegments + 1) * 2;
            for (int b = 0; b < Branches; b++)
            {
                n = RibbonIndices(indices, n, vertex, BranchSegments);
                vertex += (BranchSegments + 1) * 2;
            }
            RibbonIndices(indices, n, vertex, 1);     // the glow quad
            return indices;
        }

        private static int RibbonIndices(int[] indices, int n, int vertex, int segments)
        {
            for (int i = 0; i < segments; i++)
            {
                int v = vertex + i * 2;
                indices[n++] = v;
                indices[n++] = v + 2;
                indices[n++] = v + 1;
                indices[n++] = v + 1;
                indices[n++] = v + 2;
                indices[n++] = v + 3;
            }
            return n;
        }
    }
}
