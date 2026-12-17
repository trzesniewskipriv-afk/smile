using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using SmileMapRuntime;
using SmileCharacter;

namespace SmileWater
{
    [System.Serializable]
    public class SmileWaterUnderwaterPass : CustomPass
    {
        /// <summary>
        /// A box where the camera counts as underwater (or, with dry = true, as above water: air pockets in caves).
        /// The first zone that holds the camera wins; the lake area below is the fallback.
        /// </summary>
        [System.Serializable]
        public struct Zone
        {
            public string name;
            public Vector3 min;
            public Vector3 max;
            public bool dry;
            [Tooltip("Water surface y. NaN = sealed tunnel: a fake surface this far above the camera (surfaceOffset).")]
            public float surfaceY;
            public float surfaceOffset;
            public float causticMult;
            public float shaftMult;
            [Tooltip("True: light comes straight down (sky holes, sealed tunnels). False: refracted sun.")]
            public bool lightFromAbove;
        }

        [SerializeField] private Material _underwaterMaterial;
        [SerializeField] private float _surfaceY = 40f;
        [SerializeField] private Vector2 _areaCenter = new Vector2(2048f, 2048f);
        [SerializeField] private Vector2 _areaHalfExtents = new Vector2(205f, 205f);
        [SerializeField] private bool _limitToArea = true;
        [SerializeField] private MeshFilter _branchPool;
        private Mesh _branchMesh;
        private Vector3[] _vertices;
        private int[] _triangles;
#if UNITY_EDITOR
        private readonly Collider[] _overlaps = new Collider[32];
#endif

        [SerializeField] private List<Zone> _zones = new List<Zone>();
        [SerializeField] private float _depthFadePerMeter = 0.03f;
        [SerializeField] private Color _lakeLightTint = new Color(0.75f, 0.95f, 1f);
        [SerializeField] private Color _caveLightTint = new Color(0.55f, 0.85f, 1f);

        private static readonly int SurfaceId = Shader.PropertyToID("_SmileUWSurface");
        private static readonly int LightDirId = Shader.PropertyToID("_SmileUWLightDir");
        private static readonly int LightColorId = Shader.PropertyToID("_SmileUWLightColor");
        private static readonly int PoolId = Shader.PropertyToID("_SmilePool");
        private static readonly int OpeningId = Shader.PropertyToID("_SmileOpening");
        public static int DebugExecCount;
        public static string DebugLastCamera;
        private MaterialPropertyBlock _props;
        private Light _sun;

        public void SetMaterial(Material material)
        {
            _underwaterMaterial = material;
        }

        public void Configure(float surfaceY, Vector2 areaCenter, Vector2 areaHalfExtents)
        {
            _surfaceY = surfaceY;
            _areaCenter = areaCenter;
            _areaHalfExtents = areaHalfExtents;
        }

        public void SetZones(List<Zone> zones)
        {
            _zones = zones ?? new List<Zone>();
        }

        public void SetBranchPool(MeshFilter pool) => _branchPool = pool;

        // The small fork of the river has no swim volumes. Use its actual footprint,
        // so the dry gaps between branches stay clear even below the water line.
        private bool InBranch(Vector3 p, out float top)
        {
            top = 0f;
            if (!_branchPool || !_branchPool.sharedMesh) return false;
            Mesh mesh = _branchPool.sharedMesh;
            Bounds bounds = mesh.bounds;
            var t = _branchPool.transform;
            Vector3 q = t.InverseTransformPoint(p);
            top = t.TransformPoint(bounds.center).y;
            q.y = bounds.center.y;
            if (p.y >= top || p.y < top - 14f || !bounds.Contains(q) || !mesh.isReadable) return false;
            if (_branchMesh != mesh)
            {
                _branchMesh = mesh;
                _vertices = mesh.vertices;
                _triangles = mesh.triangles;
            }
            static float Cross(Vector3 a, Vector3 b) => a.x * b.z - a.z * b.x;
            for (int i = 0; i < _triangles.Length; i += 3)
            {
                Vector3 a = _vertices[_triangles[i]] - q;
                Vector3 b = _vertices[_triangles[i + 1]] - q;
                Vector3 c = _vertices[_triangles[i + 2]] - q;
                float x = Cross(a, b), y = Cross(b, c), z = Cross(c, a);
                if (Mathf.Abs(x + y + z) > 1e-6f &&
                    ((x >= 0 && y >= 0 && z >= 0) || (x <= 0 && y <= 0 && z <= 0))) return true;
            }
            return false;
        }

        private bool TryWater(Vector3 p, out float top)
        {
            if (Application.isPlaying)
            {
                if (SmileWaterVolume.At(p, out top) && p.y < top) return true;
            }
#if UNITY_EDITOR
            else
            {
                // In Edit Mode the swim grid hasn't been populated by OnEnable yet.
                int count = Physics.OverlapSphereNonAlloc(p, 0.02f, _overlaps, ~0, QueryTriggerInteraction.Collide);
                top = float.MinValue;
                for (int i = 0; i < count; ++i)
                    if (_overlaps[i].TryGetComponent<SmileWaterVolume>(out var v) && v.enabled && v.ContainsXZ(p))
                        top = Mathf.Max(top, v.SurfaceY);
                if (p.y < top) return true;
                if (p.y < _surfaceY && (!_limitToArea ||
                    (Mathf.Abs(p.x - _areaCenter.x) <= _areaHalfExtents.x &&
                     Mathf.Abs(p.z - _areaCenter.y) <= _areaHalfExtents.y)))
                {
                    top = _surfaceY;
                    return true;
                }
            }
#endif
            return InBranch(p, out top);
        }

        protected override void Execute(CustomPassContext ctx)
        {
            DebugExecCount++;
            if (_underwaterMaterial == null || ctx.hdCamera.camera.cameraType == CameraType.Reflection ||
                ctx.hdCamera.camera.cameraType == CameraType.Preview)
                return;

            Vector3 p = ctx.hdCamera.camera.transform.position;
            if (Debug.isDebugBuild && DebugLastCamera == null) DebugLastCamera = ctx.hdCamera.camera.name;

            float surfaceY = _surfaceY;
            float caustic = 1f, shafts = 1f;
            bool nearPool = SmileCaveCaustics.TryFindPool(p, out var pool, out var opening);
            bool fromAbove = nearPool;
            bool found = false, submerged = false, tunnel = false;

            for (int i = 0; i < _zones.Count; i++)
            {
                Zone z = _zones[i];
                if (p.x < z.min.x || p.x > z.max.x || p.y < z.min.y || p.y > z.max.y || p.z < z.min.z || p.z > z.max.z)
                    continue;
                found = true;
                if (z.dry) break;
                tunnel = float.IsNaN(z.surfaceY);
                surfaceY = tunnel ? p.y + z.surfaceOffset : z.surfaceY;
                submerged = p.y < surfaceY;
                caustic = z.causticMult;
                shafts = z.shaftMult;
                fromAbove = z.lightFromAbove;
                break;
            }

            if (!found) submerged = TryWater(p, out surfaceY);
            if (!submerged && !nearPool) return;
            if (!submerged) surfaceY = pool.y;
            if (tunnel || (fromAbove && opening.w == 0f)) shafts = 0f;

            if (_sun == null)
                _sun = RenderSettings.sun;

            Vector3 lightDir = fromAbove ? new Vector3(0.13f, -1f, 0.06f).normalized : Vector3.down;
            float day = 0f;
            Color tint = fromAbove ? _caveLightTint : _lakeLightTint;
            if (_sun != null)
            {
                Vector3 f = _sun.transform.forward;
                day = _sun.isActiveAndEnabled ? Mathf.Clamp01(-f.y * 5f) * Mathf.Clamp01(_sun.intensity / 1000f) : 0f;
                if (!fromAbove && f.y < -0.01f)
                {
                    // Snell: sunlight bends towards straight down when it enters the water.
                    Vector3 r = Refract(f.normalized, Vector3.up, 1f / 1.33f);
                    if (r.sqrMagnitude > 0.01f)
                        lightDir = r.normalized;
                }
                tint *= Color.Lerp(Color.white, _sun.color, 0.5f);
            }
            // Caves keep a dim moonlit shimmer at night; the open lake follows the sun.
            float lightAmount = fromAbove ? Mathf.Max(day, 0.42f) : Mathf.Max(day, 0.08f);

            if (_props == null)
                _props = new MaterialPropertyBlock();
            _props.SetVector(SurfaceId, new Vector4(surfaceY, caustic, shafts * day, _depthFadePerMeter));
            _props.SetVector(LightDirId, new Vector4(lightDir.x, lightDir.y, lightDir.z, tunnel ? 1f : 0f));
            _props.SetVector(LightColorId, new Vector4(tint.r * lightAmount, tint.g * lightAmount, tint.b * lightAmount, 1f));
            _props.SetVector(PoolId, pool);
            _props.SetVector(OpeningId, opening);

            CoreUtils.DrawFullScreen(ctx.cmd, _underwaterMaterial, ctx.cameraColorBuffer, _props, submerged ? 0 : 1);
        }

        private static Vector3 Refract(Vector3 i, Vector3 n, float eta)
        {
            float cosi = -Vector3.Dot(n, i);
            float k = 1f - eta * eta * (1f - cosi * cosi);
            return k < 0f ? Vector3.zero : eta * i + (eta * cosi - Mathf.Sqrt(k)) * n;
        }
    }
}
