using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace SmileWeather
{
    /// <summary>
    /// The falling rain. One mesh of about 55,000 thin streaks, built once; the graphics card moves every streak
    /// (fall, wind tilt, wrap around the camera, hide under roofs), so the CPU only sends a handful of numbers per
    /// frame. Drawn by <see cref="SmileWeatherOverlayPass"/> in a single draw call.
    /// </summary>
    internal sealed class SmileWeatherRain : IDisposable
    {
        // Three boxes of streaks around the camera: a few big close ones, many small far ones. Sizes in metres.
        // The loop lengths below are common multiples of these sizes, which keeps the motion seamless forever.
        private static readonly Vector4[] Boxes =
        {
            new Vector4(8f, 8f, 8f, 0f),
            new Vector4(24f, 16f, 24f, 0f),
            new Vector4(56f, 32f, 56f, 0f),
        };
        private static readonly int[] Streaks = { 2500, 12000, 32000 };
        private const double HorizontalLoop = 168.0;    // multiple of 8, 24 and 56
        private const double VerticalLoop = 32.0;       // multiple of 8, 16 and 32
        private const double FallLoop = 512.0;          // 16 x 32: streak speeds differ in steps of 1/16
        private const float ForwardBias = 0.3f;         // boxes sit a little ahead of the camera, where the player looks

        private static readonly int BoxesId = Shader.PropertyToID("_SmileRainBoxes");
        private static readonly int ParamsId = Shader.PropertyToID("_SmileRainParams");
        private static readonly int FallId = Shader.PropertyToID("_SmileRainFall");
        private static readonly int CameraId = Shader.PropertyToID("_SmileRainCamera");
        private static readonly int MotionId = Shader.PropertyToID("_SmileRainMotion");
        private static readonly int ForwardId = Shader.PropertyToID("_SmileRainForward");
        private static readonly int LookId = Shader.PropertyToID("_SmileRainLook");
        private static readonly int WindId = Shader.PropertyToID("_SmileWindDirection");

        private readonly SmileWeatherSettings _settings;
        private readonly Mesh _mesh;
        private double _fall;
        private double _driftX;
        private double _driftZ;
        private Vector2 _forward = new Vector2(0f, 1f);

        public Mesh Mesh => _mesh;
        public Material Material => _settings.RainMaterial;
        /// <summary>True when there is rain to draw this frame.</summary>
        public bool Visible { get; private set; }

        public SmileWeatherRain(SmileWeatherSettings settings)
        {
            _settings = settings;
            _mesh = BuildMesh();
            Shader.SetGlobalVectorArray(BoxesId, Boxes);
            Shader.SetGlobalVector(ParamsId, Vector4.zero);
        }

        public void Apply(in SmileWeatherState state, Camera camera, float flash, float dt)
        {
            float rain = Mathf.Clamp01(state.Rain);
            Visible = rain > 0.002f && camera != null && _settings.RainMaterial != null;
            if (!Visible) return;

            // Wind from SmileWind pushes the rain sideways (x, z = direction, w = strength).
            Vector4 wind = Shader.GetGlobalVector(WindId);
            float push = wind.w * _settings.RainWindPush;
            float windX = wind.x * push;
            float windZ = wind.z * push;
            float fallSpeed = Mathf.Lerp(5.5f, _settings.RainSpeed, rain);

            _fall = Wrap(_fall + dt * fallSpeed, FallLoop);
            _driftX = Wrap(_driftX + dt * windX, HorizontalLoop);
            _driftZ = Wrap(_driftZ + dt * windZ, HorizontalLoop);

            Transform view = camera.transform;
            Vector3 position = view.position;
            Vector3 forward = view.forward;
            var flat = new Vector2(forward.x, forward.z);
            if (flat.sqrMagnitude > 0.01f) _forward = flat.normalized;

            float pixel = 2f * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, camera.pixelHeight);
            float length = Mathf.Lerp(0.3f, 1f, rain) * _settings.StreakLength;
            Color look = new Color(0.3f, 0.33f, 0.37f) * (_settings.RainBrightness * (1f + flash * 2f));

            Shader.SetGlobalVector(ParamsId, new Vector4(rain, length, _settings.StreakWidth * 0.5f, pixel));
            Shader.SetGlobalVector(FallId, new Vector4((float)_fall, (float)_driftX, (float)_driftZ, 0f));
            Shader.SetGlobalVector(CameraId, new Vector4(
                (float)Wrap(position.x, HorizontalLoop), (float)Wrap(position.y, VerticalLoop), (float)Wrap(position.z, HorizontalLoop), 0f));
            Shader.SetGlobalVector(MotionId, new Vector4(windX, fallSpeed, windZ, 0f));
            Shader.SetGlobalVector(ForwardId, new Vector4(_forward.x, _forward.y, ForwardBias, 0f));
            Shader.SetGlobalVector(LookId, new Vector4(look.r, look.g, look.b, _settings.RainOpacity));
        }

        public void Dispose()
        {
            Shader.SetGlobalVector(ParamsId, Vector4.zero);
            if (_mesh != null) UnityEngine.Object.Destroy(_mesh);
        }

        private static double Wrap(double value, double loop)
        {
            value %= loop;
            return value < 0.0 ? value + loop : value;
        }

        // Every streak is a quad of four vertices that all carry the same random seed. The shader turns the seed
        // into a place in the box and stretches the quad into a streak facing the camera.
        //   position = seed (0..1 on each axis)      uv = (side -1/+1, along 0..1, box index, random 0..1)
        private static Mesh BuildMesh()
        {
            int total = 0;
            for (int i = 0; i < Streaks.Length; i++) total += Streaks[i];

            var positions = new Vector3[total * 4];
            var uvs = new Vector4[total * 4];
            var indices = new int[total * 6];
            var random = new System.Random(20261212);
            int quad = 0;
            for (int box = 0; box < Streaks.Length; box++)
            {
                for (int i = 0; i < Streaks[box]; i++, quad++)
                {
                    var seed = new Vector3((float)random.NextDouble(), (float)random.NextDouble(), (float)random.NextDouble());
                    float pick = (float)random.NextDouble();
                    int v = quad * 4;
                    positions[v] = positions[v + 1] = positions[v + 2] = positions[v + 3] = seed;
                    uvs[v] = new Vector4(-1f, 0f, box, pick);
                    uvs[v + 1] = new Vector4(1f, 0f, box, pick);
                    uvs[v + 2] = new Vector4(-1f, 1f, box, pick);
                    uvs[v + 3] = new Vector4(1f, 1f, box, pick);
                    int t = quad * 6;
                    indices[t] = v;
                    indices[t + 1] = v + 2;
                    indices[t + 2] = v + 1;
                    indices[t + 3] = v + 1;
                    indices[t + 4] = v + 2;
                    indices[t + 5] = v + 3;
                }
            }

            var mesh = new Mesh
            {
                name = "SmileWeatherRain",
                indexFormat = IndexFormat.UInt32,
                hideFlags = HideFlags.HideAndDontSave,
            };
            mesh.SetVertices(positions);
            mesh.SetUVs(0, uvs);
            mesh.SetIndices(indices, MeshTopology.Triangles, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
