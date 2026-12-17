using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SmileMap
{
    /// <summary>
    /// Draws thousands of LOD'd rock prefabs with GPU instancing instead of one GameObject hierarchy per rock.
    /// Each rock is 8 floats in <see cref="data"/> (pos, rot, uniform scale), so the scene no longer has to load
    /// ~4 GameObjects + LODGroup + MeshCollider per rock. Built by Tools > Smile Map > Bake Rocks To Instanced;
    /// Tools > Smile Map > Unbake Instanced Rocks puts the prefab instances back.
    /// LODs are picked per camera like a LODGroup (size, screen-relative heights, QualitySettings.lodBias);
    /// rocks are bucketed into cells so cameras and shadow cascades cull whole cells by bounds.
    /// MeshColliders are created at runtime (play mode) from the same data, or on demand for editor tools.
    /// </summary>
    [ExecuteAlways]
    public class InstancedRockField : MonoBehaviour
    {
        [Serializable]
        public class Part
        {
            public Mesh mesh;
            public Material[] materials;
            public Matrix4x4 local = Matrix4x4.identity;   // part relative to the rock root
            public ShadowCastingMode shadows = ShadowCastingMode.On;
            public bool receiveShadows = true;
            public uint renderingLayerMask = 1;
        }

        [Serializable]
        public class Lod
        {
            public float screenHeight;   // LOD.screenRelativeTransitionHeight
            public Part[] parts;
        }

        [Serializable]
        public class Proto
        {
            public GameObject prefab;    // source prefab (for unbake)
            public string prefabName;
            public float lodSize = 1f;   // LODGroup.size (rock local space)
            public Vector3 lodCenter;    // LODGroup.localReferencePoint
            public Bounds localBounds;   // all renderers, rock local space
            public Lod[] lods;
            public Mesh colliderMesh;
            public Matrix4x4 colliderLocal = Matrix4x4.identity;
            public bool colliderConvex;
            public int staticFlags;
            public int layer;
        }

        public const int Stride = 9;     // proto, pos.xyz, rot.xyzw, scale
        public Proto[] protos = new Proto[0];
        [HideInInspector] public float[] data = new float[0];
        public float cellSize = 256f;
        public bool collidersInPlayMode = true;

        public int Count => data == null ? 0 : data.Length / Stride;

        // ---- runtime caches ----
        Matrix4x4[] world;
        int[] protoOf;
        Vector3[] refPos;
        float[] refSize;
        int[] cellOf;
        int cellCount;
        Bounds[] cellBounds;
        float[] cellReach;               // max(worldSize / lastLodHeight) in the cell
        List<int>[] cellItems;
        int maxLods;
        Matrix4x4[][] buckets;
        int[] bucketCount;
        readonly List<int> touched = new List<int>();
        Matrix4x4[] temp = new Matrix4x4[512];
        GameObject colliderRoot;
        bool built;

        public Matrix4x4 InstanceMatrix(int i)
        {
            int o = i * Stride;
            var p = new Vector3(data[o + 1], data[o + 2], data[o + 3]);
            var r = new Quaternion(data[o + 4], data[o + 5], data[o + 6], data[o + 7]);
            float s = data[o + 8];
            return transform.localToWorldMatrix * Matrix4x4.TRS(p, r, new Vector3(s, s, s));
        }

        public int InstanceProto(int i) => (int)data[i * Stride];

        void OnEnable()
        {
            Build();
            RenderPipelineManager.beginContextRendering += OnBeginContextRendering;
            if (Application.isPlaying && collidersInPlayMode) BuildColliders();
        }

        void OnDisable()
        {
            RenderPipelineManager.beginContextRendering -= OnBeginContextRendering;
            DestroyColliders();
            built = false;
        }

        void OnValidate() { built = false; }

        public void Build()
        {
            built = false;
            int n = Count;
            if (protos == null || protos.Length == 0 || n == 0) return;

            world = new Matrix4x4[n];
            protoOf = new int[n];
            refPos = new Vector3[n];
            refSize = new float[n];
            maxLods = 1;
            foreach (var p in protos) if (p != null && p.lods != null) maxLods = Mathf.Max(maxLods, p.lods.Length);

            // cell grid over the instances' xz extent
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            for (int i = 0; i < n; i++)
            {
                world[i] = InstanceMatrix(i);
                protoOf[i] = Mathf.Clamp(InstanceProto(i), 0, protos.Length - 1);
                var p = protos[protoOf[i]];
                refPos[i] = world[i].MultiplyPoint3x4(p.lodCenter);
                refSize[i] = p.lodSize * world[i].lossyScale.x;
                min = Vector2.Min(min, new Vector2(refPos[i].x, refPos[i].z));
                max = Vector2.Max(max, new Vector2(refPos[i].x, refPos[i].z));
            }
            int cx = Mathf.Max(1, Mathf.CeilToInt((max.x - min.x) / cellSize + 0.001f));
            int cz = Mathf.Max(1, Mathf.CeilToInt((max.y - min.y) / cellSize + 0.001f));
            cellCount = cx * cz;
            cellOf = new int[n];
            cellBounds = new Bounds[cellCount];
            cellReach = new float[cellCount];
            cellItems = new List<int>[cellCount];
            var hasBounds = new bool[cellCount];
            for (int i = 0; i < n; i++)
            {
                int gx = Mathf.Clamp((int)((refPos[i].x - min.x) / cellSize), 0, cx - 1);
                int gz = Mathf.Clamp((int)((refPos[i].z - min.y) / cellSize), 0, cz - 1);
                int c = gz * cx + gx;
                cellOf[i] = c;
                (cellItems[c] ??= new List<int>()).Add(i);
                var b = TransformBounds(world[i], protos[protoOf[i]].localBounds);
                if (!hasBounds[c]) { cellBounds[c] = b; hasBounds[c] = true; } else cellBounds[c].Encapsulate(b);
                var lods = protos[protoOf[i]].lods;
                float last = lods != null && lods.Length > 0 ? Mathf.Max(1e-4f, lods[lods.Length - 1].screenHeight) : 1e-4f;
                cellReach[c] = Mathf.Max(cellReach[c], refSize[i] / last);
            }
            buckets = new Matrix4x4[cellCount * protos.Length * maxLods][];
            bucketCount = new int[buckets.Length];
            built = true;
        }

        static Bounds TransformBounds(Matrix4x4 m, Bounds b)
        {
            var c = m.MultiplyPoint3x4(b.center);
            var e = b.extents;
            var ax = m.MultiplyVector(new Vector3(e.x, 0, 0));
            var ay = m.MultiplyVector(new Vector3(0, e.y, 0));
            var az = m.MultiplyVector(new Vector3(0, 0, e.z));
            var ext = new Vector3(Mathf.Abs(ax.x) + Mathf.Abs(ay.x) + Mathf.Abs(az.x),
                                  Mathf.Abs(ax.y) + Mathf.Abs(ay.y) + Mathf.Abs(az.y),
                                  Mathf.Abs(ax.z) + Mathf.Abs(ay.z) + Mathf.Abs(az.z));
            return new Bounds(c, ext * 2f);
        }

        void OnBeginContextRendering(ScriptableRenderContext ctx, List<Camera> cams)
        {
            if (!isActiveAndEnabled) return;
            if (!built) Build();
            if (!built) return;
            foreach (var cam in cams)
            {
                if (cam == null || cam.cameraType == CameraType.Preview) continue;
                RenderFor(cam);
            }
        }

        void RenderFor(Camera cam)
        {
            // LODGroup metric: relative height = size * lodBias / (distance * 2 * tan(fov / 2))
            float k = cam.orthographic
                ? QualitySettings.lodBias / Mathf.Max(1e-4f, cam.orthographicSize * 2f)
                : QualitySettings.lodBias / (2f * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad));
            Vector3 cp = cam.transform.position;
            int pc = protos.Length;

            touched.Clear();
            for (int c = 0; c < cellCount; c++)
            {
                var items = cellItems[c];
                if (items == null) continue;
                float reach = cellReach[c] * k;
                if (!cam.orthographic && cellBounds[c].SqrDistance(cp) > reach * reach) continue;

                foreach (int i in items)
                {
                    var p = protos[protoOf[i]];
                    var lods = p.lods;
                    float rel = cam.orthographic ? refSize[i] * k : refSize[i] * k / Mathf.Max(1e-3f, Vector3.Distance(cp, refPos[i]));
                    int lod = -1;
                    for (int l = 0; l < lods.Length; l++) if (rel >= lods[l].screenHeight) { lod = l; break; }
                    if (lod < 0) continue;
                    int b = (c * pc + protoOf[i]) * maxLods + lod;
                    var buf = buckets[b];
                    if (buf == null) buckets[b] = buf = new Matrix4x4[Mathf.Max(16, items.Count)];
                    if (bucketCount[b] == 0) touched.Add(b);
                    if (bucketCount[b] == buf.Length) Array.Resize(ref buckets[b], buf.Length * 2);
                    buckets[b][bucketCount[b]++] = world[i];
                }
            }

            foreach (int b in touched)
            {
                int count = bucketCount[b];
                bucketCount[b] = 0;
                int lod = b % maxLods, pi = (b / maxLods) % pc, c = b / maxLods / pc;
                foreach (var part in protos[pi].lods[lod].parts)
                    Draw(cam, part, buckets[b], count, cellBounds[c], protos[pi].layer);
            }
        }

        void Draw(Camera cam, Part part, Matrix4x4[] m, int count, Bounds bounds, int layer)
        {
            if (part.mesh == null || part.materials == null) return;
            bool identity = part.local == Matrix4x4.identity;
            for (int sub = 0; sub < part.materials.Length && sub < part.mesh.subMeshCount; sub++)
            {
                var mat = part.materials[sub];
                if (mat == null) continue;
                var rp = new RenderParams(mat)
                {
                    camera = cam,
                    worldBounds = bounds,
                    layer = layer,
                    shadowCastingMode = part.shadows,
                    receiveShadows = part.receiveShadows,
                    renderingLayerMask = part.renderingLayerMask,
                    motionVectorMode = MotionVectorGenerationMode.Camera,
                    lightProbeUsage = LightProbeUsage.BlendProbes,
                };
                for (int start = 0; start < count; start += 511)
                {
                    int len = Mathf.Min(511, count - start);
                    if (identity) Graphics.RenderMeshInstanced(rp, part.mesh, sub, m, len, start);
                    else
                    {
                        for (int j = 0; j < len; j++) temp[j] = m[start + j] * part.local;
                        Graphics.RenderMeshInstanced(rp, part.mesh, sub, temp, len, 0);
                    }
                }
            }
        }

        // ---------------- colliders ----------------
        public bool HasColliders => colliderRoot != null;

        /// <summary>One lightweight GameObject + MeshCollider per rock (shared, pre-cooked meshes).</summary>
        public void BuildColliders()
        {
            DestroyColliders();
            int n = Count;
            if (n == 0) return;
            colliderRoot = new GameObject(name + " Colliders");
            if (!Application.isPlaying) colliderRoot.hideFlags = HideFlags.DontSave | HideFlags.NotEditable;
            colliderRoot.transform.SetParent(transform, false);
            var parent = colliderRoot.transform;
            for (int i = 0; i < n; i++)
            {
                var p = protos[Mathf.Clamp(InstanceProto(i), 0, protos.Length - 1)];
                if (p.colliderMesh == null) continue;
                var m = InstanceMatrix(i) * p.colliderLocal;
                var go = new GameObject(p.prefabName);
                go.layer = p.layer;
                if (!Application.isPlaying) go.hideFlags = HideFlags.DontSave;
                go.transform.SetParent(parent, false);
                go.transform.SetPositionAndRotation(m.GetPosition(), m.rotation);
                go.transform.localScale = m.lossyScale;
                var mc = go.AddComponent<MeshCollider>();
                mc.convex = p.colliderConvex;
                mc.sharedMesh = p.colliderMesh;
            }
        }

        public void DestroyColliders()
        {
            if (colliderRoot == null) return;
            if (Application.isPlaying) Destroy(colliderRoot); else DestroyImmediate(colliderRoot);
            colliderRoot = null;
        }
    }
}
