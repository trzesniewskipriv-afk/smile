using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using SmileMap;

namespace SmileWater.EditorTools
{
    /// <summary>
    /// Builds a waterfall's falling water as many 3D strands instead of flat sheets.
    /// Each strand leaves the lip with the river's speed and is flown with gravity (9.81 m/s²) and air drag.
    /// When it meets rock it loses most of its speed into the rock, spreads and slides along it, and leaves
    /// again wherever the rock falls away, so the water detaches from edges by itself.
    /// Continuity (flow = cross-section × speed) thins every strand as it accelerates. Breakup and aeration
    /// (the white water) come only from flight time, thinning, sliding and impact speed, and are baked into
    /// the mesh for Smile/Water/FallingWater. Nothing paints foam where the water did not churn.
    /// </summary>
    public static class SmileWaterfallBuilder
    {
        const string Root = "Assets/SmileWater/";
        public const string NodeName = "Falling water";
        const string GeneratedRoot = "Cascade - rebuilt";
        const float Gravity = 9.81f;
        const float AirDrag = 0.0025f;   // quadratic drag of a coherent sheet, 1/m (spray gets more)
        const float Step = 1f / 120f;    // simulation step, s
        const int FaceSteps = 6;         // segments across each broad face of a strand
        const int PerRing = 2 * (FaceSteps + 1);   // front and back face, edge vertices split so the faces stay flat
        const float FaceTilt = 0.35f;    // how much a face normal leans out towards the strand's edges

        /// <summary>Waterfalls that use strand water. Waterfall_1 keeps the old sheets until it is approved.</summary>
        public static bool UsesStrands(int id) => id == 2;

        struct Sample
        {
            public Vector3 position, velocity;
            public float tau, aeration, breakup, halfWidth, halfDepth;
            public bool impact;
        }

        struct Ring
        {
            public Vector3 position, tangent, lateral, depthAxis;
            public float tau, speed, aeration, breakup, halfWidth, halfDepth, skyFront, skyBack, fade;
            public Vector4 horizonA, horizonB;   // sine of the rock horizon in 8 compass directions (sun shadows)
        }

        sealed class Strand
        {
            public float lipCoordinate, seed, halfWidth0, depthOrder;
            public readonly List<Ring> rings = new List<Ring>();
        }

        public struct Report
        {
            public int strands, skipped, vertices, impacts;
            public float maxImpact, meanFallTime, meanEntrySpeed, whiteShare;
            public override string ToString() =>
                $"strands {strands} (skipped {skipped}), vertices {vertices}, rock impacts {impacts} (max {maxImpact:F1} m/s), " +
                $"mean fall {meanFallTime:F2} s, mean speed into the pool {meanEntrySpeed:F1} m/s, white share {whiteShare:P0}";
        }

        [MenuItem("Tools/Smile Water/Waterfalls/Rebuild falling water - Waterfall 2")]
        static void MenuWaterfall2() => Debug.Log("[SmileWaterfall] " + BuildFromScene(2));

        /// <summary>Rebuilds only the falling water of one waterfall, leaving the lake and rivers alone.</summary>
        public static Report BuildFromScene(int id)
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != "Assets/SmileMap/SmileMap.unity" || Application.isPlaying)
                throw new System.InvalidOperationException("Open SmileMap (not in Play Mode) to rebuild the waterfalls.");
            if (!FindDrop(id, out var l, out var r, out var bl, out var br))
                throw new System.InvalidOperationException("Waterfall " + id + " not found in the river mesh.");
            var falls = GameObject.Find("SmileMap/Waterfalls");
            var parent = falls ? falls.transform.Find(id == 1 ? "Waterfall_1 (32 m)" : "Waterfall_2 (26 m)") : null;
            var root = parent ? parent.Find(GeneratedRoot) : null;
            if (!root) throw new System.InvalidOperationException("Waterfall " + id + " has no '" + GeneratedRoot + "' (run Tools/Smile Water/Rebuild lake, rivers and cascades once).");
            var report = Build(root, l, r, bl, br, id);
            EditorSceneManager.MarkSceneDirty(scene);
            return report;
        }

        /// <summary>The lip (l, r) and the foot (bl, br) of a waterfall, found the same way SmileWatershed finds them.</summary>
        public static bool FindDrop(int id, out Vector3 l, out Vector3 r, out Vector3 bl, out Vector3 br)
        {
            l = r = bl = br = Vector3.zero;
            var map = GameObject.Find("SmileMap");
            if (!map) return false;
            Transform river = null;
            foreach (var w in map.GetComponentsInChildren<WaterSurface>(true))
                if (w.name == "River_Upstream") river = w.transform;
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/SmileMap/Meshes/RiverCave/River_Upstream_Cut.asset");
            if (!river || !mesh) return false;
            var v = mesh.vertices;
            int count = 0;
            for (int i = 0; i < v.Length - 5; i += 2)
            {
                if (v[i].y - v[i + 2].y < 6f || v[i + 2].y - v[i + 4].y < 6f) continue;
                if (++count != id) continue;
                l = river.TransformPoint(v[i]);
                r = river.TransformPoint(v[i + 1]);
                bl = river.TransformPoint(v[i + 4]);
                br = river.TransformPoint(v[i + 5]);
                return true;
            }
            return false;
        }

        /// <summary>Builds the strands under the waterfall's generated root and switches the old falling sheets off.</summary>
        public static Report Build(Transform root, Vector3 l, Vector3 r, Vector3 bl, Vector3 br, int id)
        {
            var shader = Shader.Find("Smile/Water/FallingWater");
            if (!shader || ShaderUtil.ShaderHasError(shader)) throw new System.InvalidOperationException("Falling water shader unavailable");

            // The old flat sheets of the fall itself; the pool foam (layer 2) stays until the lake impact is redone.
            for (int layer = 0; layer < 2; layer++)
            {
                var sheet = root.Find("Cascade" + id + "_" + layer);
                if (sheet && sheet.gameObject.activeSelf)
                {
                    Undo.RecordObject(sheet.gameObject, "Falling water");
                    sheet.gameObject.SetActive(false);
                }
            }
            var old = root.Find(NodeName);
            if (old) Undo.DestroyObjectImmediate(old.gameObject);

            // Most map rocks are GPU instanced and only get colliders on demand.
            var rockObject = GameObject.Find("SmileMap/WaterfallRocks");
            var rocks = rockObject ? rockObject.GetComponent<InstancedRockField>() : null;
            bool tempColliders = rocks && !rocks.HasColliders;
            if (tempColliders) rocks.BuildColliders();
            Physics.SyncTransforms();

            var report = new Report();
            var strands = new List<Strand>();
            try
            {
                Simulate(l, r, bl, br, id, strands, ref report);
            }
            finally
            {
                if (tempColliders) rocks.DestroyColliders();
            }

            var go = new GameObject(NodeName);
            Undo.RegisterCreatedObjectUndo(go, "Falling water");
            go.transform.SetParent(root, false);
            var mesh = BuildMesh(go.transform, strands, id, ref report);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mr.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
            var material = MaterialFor(shader, id);
            // Which way the fall faces (towards the pool): the shader tells the open front from the cliff side with it.
            Vector3 front = Vector3.Cross(Vector3.up, (r - l).normalized).normalized;
            material.SetVector("_FallFront", new Vector4(front.x, front.y, front.z, 0f));
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            mr.sharedMaterial = material;

            // root = Waterfalls/Waterfall_N/Cascade - rebuilt; the sun feeder sits once on Waterfalls.
            var falls = root.parent ? root.parent.parent : null;
            if (falls && !falls.GetComponent<SmileFallingWaterLight>())
                Undo.AddComponent<SmileFallingWaterLight>(falls.gameObject);
            return report;
        }

        static void Simulate(Vector3 l, Vector3 r, Vector3 bl, Vector3 br, int id, List<Strand> strands, ref Report report)
        {
            Vector3 across = r - l;
            float width = across.magnitude;
            across /= width;
            Vector3 flow = Vector3.Cross(Vector3.up, across).normalized;
            float poolY = (bl.y + br.y) * 0.5f + 0.05f;
            int mask = Physics.DefaultRaycastLayers & ~LayerMask.GetMask("Water", "UI");
            var random = new System.Random(4100 + id);
            float Rand() => (float)random.NextDouble();

            const float spacing = 0.5f;
            int count = Mathf.CeilToInt(width / spacing);
            float fallTimes = 0f, entrySpeeds = 0f, whiteRings = 0f, rings = 0f;
            int landed = 0;
            for (int k = 0; k < count; k++)
            {
                float s = (k + 0.5f + (Rand() - 0.5f) * 0.6f) * spacing;
                // Banks carry less water; Perlin lanes make some parts of the lip heavy and others a thin veil.
                float bank = Mathf.SmoothStep(0f, 1f, s / 3.5f) * Mathf.SmoothStep(0f, 1f, (width - s) / 3.5f);
                float lane = Mathf.PerlinNoise(s * 0.16f + id * 7.3f, 0.37f);
                float discharge = bank * Mathf.Lerp(0.2f, 1f, lane) * Mathf.Lerp(0.8f, 1.2f, Rand());
                if (discharge < 0.07f) { report.skipped++; continue; }

                var strand = new Strand
                {
                    lipCoordinate = s,
                    seed = Rand(),
                    halfWidth0 = spacing * 0.5f * Mathf.Lerp(1.15f, 1.85f, Rand()),
                };
                float halfDepth0 = Mathf.Lerp(0.025f, 0.16f, discharge);
                float speed0 = Mathf.Lerp(1.6f, 3.4f, discharge) * Mathf.Lerp(0.9f, 1.1f, Rand());
                // The strand's top sits at the river surface, so it grows out of it instead of lying on it.
                Vector3 start = Vector3.Lerp(l, r, s / width) - flow * 0.35f + Vector3.down * halfDepth0;
                // A strand that would start inside or under rock (overhangs at the banks) is left out.
                if (Physics.Raycast(start + Vector3.up * 6f, Vector3.down, 5.95f, mask, QueryTriggerInteraction.Ignore))
                {
                    report.skipped++;
                    continue;
                }
                Vector3 velocity = flow * speed0 + across * ((Rand() - 0.5f) * 0.25f);

                float maxReach = 4f + 0.45f * (start.y - poolY);
                var samples = Fly(start, velocity, strand.halfWidth0, halfDepth0, strand.seed, poolY, flow, across, maxReach, mask, ref report);
                if (samples.Count < 4) { report.skipped++; continue; }
                var last = samples[samples.Count - 1];
                if (last.position.y <= poolY + 0.01f)
                {
                    landed++;
                    fallTimes += last.tau;
                    entrySpeeds += last.velocity.magnitude;
                }
                MakeRings(strand, samples, across, flow, mask);
                foreach (var ring in strand.rings)
                {
                    rings++;
                    if (ring.aeration > 0.45f) whiteRings++;
                    strand.depthOrder += Vector3.Dot(ring.position - l, flow);
                }
                strand.depthOrder /= Mathf.Max(1, strand.rings.Count);
                strands.Add(strand);
            }
            // Back (cliff side) strands first, so the front ones blend over them when seen from the lake.
            strands.Sort((a, b) => a.depthOrder.CompareTo(b.depthOrder));
            report.strands = strands.Count;
            report.meanFallTime = landed > 0 ? fallTimes / landed : 0f;
            report.meanEntrySpeed = landed > 0 ? entrySpeeds / landed : 0f;
            report.whiteShare = rings > 0 ? whiteRings / rings : 0f;
        }

        /// <summary>Flies one strand from the lip to the pool.</summary>
        static List<Sample> Fly(Vector3 start, Vector3 velocity, float halfWidth0, float halfDepth0, float seed, float poolY,
            Vector3 flow, Vector3 across, float maxReach, int mask, ref Report report)
        {
            var samples = new List<Sample>(400);
            float flowRate = Mathf.PI * halfWidth0 * halfDepth0 * velocity.magnitude;   // m³/s carried by this strand
            // Thin strands become unstable sooner; thick tongues of water stay glassy longer (a few metres at most:
            // the river arrives turbulent, so its surface roughens and drags air in soon after the lip).
            float onset = 0.25f + 0.6f * Mathf.Clamp01(halfDepth0 / 0.17f) + (seed - 0.5f) * 0.3f;
            float impactWhite = 0f, impactBreak = 0f, slideWhite = 0f, spread = 1f, still = 0f;
            Vector3 p = start, v = velocity;
            float tau = 0f;
            for (int step = 0; step < 720; step++)
            {
                // Water thrown far out or sideways by a rock has become spray (the splash effects' job),
                // and water that pools on a ledge stops being part of the fall.
                Vector3 offset = p - start;
                still = v.sqrMagnitude < 0.25f ? still + Step : 0f;
                if (Vector3.Dot(offset, flow) > maxReach || Mathf.Abs(Vector3.Dot(offset, across)) > 5f || still > 0.3f) break;
                float freeBreak = Mathf.Pow(Mathf.Clamp01((tau - onset) / 1.4f), 1.2f);
                float breakup = Mathf.Clamp01(freeBreak + impactBreak);
                float speed = v.magnitude;
                float halfWidth = Mathf.Min(1.2f, halfWidth0 * spread * (1f + 0.1f * tau + 0.25f * breakup));
                float halfDepth = Mathf.Clamp(flowRate / (Mathf.PI * halfWidth * Mathf.Max(speed, 0.5f)), 0.004f, halfDepth0 * 1.5f);
                // Air is dragged in through a broken surface; rock impacts and sliding churn it in.
                float aeration = Mathf.Clamp01(Mathf.Max(0.75f * breakup, impactWhite) + slideWhite);
                var sample = new Sample
                {
                    position = p, velocity = v, tau = tau, aeration = aeration, breakup = breakup,
                    halfWidth = halfWidth, halfDepth = halfDepth,
                };

                Vector3 accel = Vector3.down * Gravity - v * (speed * AirDrag * (1f + 3f * breakup));
                Vector3 vNext = v + accel * Step;
                Vector3 move = (v + vNext) * 0.5f * Step;
                float length = move.magnitude;
                float radius = Mathf.Clamp(halfDepth, 0.03f, 0.1f);
                bool hit = false;
                if (length > 1e-5f && Physics.SphereCast(p, radius, move / length, out var contact, length, mask, QueryTriggerInteraction.Ignore))
                {
                    float vn = Vector3.Dot(vNext, contact.normal);
                    if (vn < 0f)
                    {
                        hit = true;
                        float impact = -vn;
                        // Water barely bounces: most of the normal speed goes into spray and spreading.
                        vNext -= 1.08f * vn * contact.normal;
                        if (impact > 1.5f)
                        {
                            // A real hit (not just sliding): the water shatters, whitens and splays out.
                            // Part of it leaves as spray, so the strand that goes on is thinner and slower.
                            report.impacts++;
                            report.maxImpact = Mathf.Max(report.maxImpact, impact);
                            sample.impact = true;
                            float strength = Mathf.Clamp01((impact - 1.5f) / 8f);
                            Vector3 tangential = vNext - Vector3.Dot(vNext, contact.normal) * contact.normal;
                            vNext -= tangential * (0.55f * strength);
                            flowRate *= 1f - 0.35f * strength;
                            impactWhite = Mathf.Max(impactWhite, Mathf.Clamp01((impact - 1.5f) / 7f));
                            impactBreak = Mathf.Min(0.8f, impactBreak + 0.45f * strength);
                            spread = Mathf.Min(2.2f, spread * (1f + 0.3f * strength));
                        }
                        // Sliding over rock shears the water and slowly churns air into it.
                        slideWhite = Mathf.Min(0.6f, slideWhite + Step * speed * 0.04f);
                        vNext *= Mathf.Exp(-0.6f * Step);
                        p = p + move / length * contact.distance + contact.normal * 0.01f;
                    }
                }
                if (!hit) p += move;
                samples.Add(sample);
                v = vNext;
                tau += Step;
                // White water from an impact fades as the bubbles rise out, but never below what the breakup sustains.
                impactWhite *= Mathf.Exp(-Step / 0.9f);
                slideWhite *= Mathf.Exp(-Step / 1.2f);
                if (p.y <= poolY)
                {
                    float back = (sample.position.y - poolY) / Mathf.Max(1e-4f, sample.position.y - p.y);
                    var final = sample;
                    final.position = Vector3.Lerp(sample.position, p, Mathf.Clamp01(back));
                    final.velocity = v;
                    final.tau = tau;
                    samples.Add(final);
                    break;
                }
            }
            return samples;
        }

        static readonly Vector2[] SkyRays =
        {
            new Vector2(-65f, 12f), new Vector2(-22f, 12f), new Vector2(22f, 12f), new Vector2(65f, 12f),
            new Vector2(-50f, 45f), new Vector2(0f, 35f), new Vector2(50f, 45f), new Vector2(0f, 75f),
        };

        /// <summary>How much open sky a point sees towards one side of the fall (0 = rock or cave everywhere).</summary>
        static float SkyVisibility(Vector3 p, Vector3 side, int mask)
        {
            float open = 0f;
            foreach (var ray in SkyRays)
            {
                Vector3 dir = Quaternion.AngleAxis(ray.x, Vector3.up) * side;
                dir = Vector3.Slerp(dir, Vector3.up, ray.y / 90f).normalized;
                if (!Physics.Raycast(p + dir * 0.3f, dir, 70f, mask, QueryTriggerInteraction.Ignore)) open++;
            }
            return open / SkyRays.Length;
        }

        /// <summary>
        /// The rock horizon around a point in 8 compass directions (0°, 45°, … from world +X towards +Z), as the sine
        /// of its elevation. The shader compares the sun's elevation with it, so the cliff and the rocks shade the
        /// water for any time of day without shadow maps.
        /// </summary>
        static void Horizon(Vector3 p, int mask, out Vector4 a, out Vector4 b)
        {
            var sines = new float[8];
            Vector3 origin = p + Vector3.up * 0.02f;
            for (int k = 0; k < 8; k++)
            {
                float azimuth = k * Mathf.PI / 4f;
                var flat = new Vector3(Mathf.Cos(azimuth), 0f, Mathf.Sin(azimuth));
                float low = -0.1f, high = 1.45f;   // radians, about -6° to 83°
                if (!Blocked(origin, flat, low, mask)) { sines[k] = Mathf.Sin(low); continue; }
                for (int it = 0; it < 7; it++)
                {
                    float mid = (low + high) * 0.5f;
                    if (Blocked(origin, flat, mid, mask)) low = mid; else high = mid;
                }
                sines[k] = Mathf.Sin(high);
            }
            a = new Vector4(sines[0], sines[1], sines[2], sines[3]);
            b = new Vector4(sines[4], sines[5], sines[6], sines[7]);
        }

        static bool Blocked(Vector3 origin, Vector3 flat, float elevation, int mask)
        {
            Vector3 dir = flat * Mathf.Cos(elevation) + Vector3.up * Mathf.Sin(elevation);
            return Physics.Raycast(origin, dir, 150f, mask, QueryTriggerInteraction.Ignore);
        }

        static void MakeRings(Strand strand, List<Sample> samples, Vector3 across, Vector3 flow, int mask)
        {
            float travelled = 0f, sinceRing = float.MaxValue, total = 0f, lastTau = 0f;
            Vector3 lateral = Vector3.zero;
            for (int i = 1; i < samples.Count; i++) total += (samples[i].position - samples[i - 1].position).magnitude;
            for (int i = 0; i < samples.Count; i++)
            {
                if (i > 0)
                {
                    float d = (samples[i].position - samples[i - 1].position).magnitude;
                    travelled += d;
                    sinceRing += d;
                }
                var s = samples[i];
                float spacing = Mathf.Clamp(0.22f + 0.025f * s.velocity.magnitude, 0.22f, 0.6f);
                bool lastSample = i == samples.Count - 1;
                if (sinceRing < spacing && !s.impact && !lastSample) continue;
                sinceRing = 0f;

                Vector3 ahead = samples[Mathf.Min(i + 1, samples.Count - 1)].position;
                Vector3 behind = samples[Mathf.Max(i - 1, 0)].position;
                Vector3 tangent = (ahead - behind).sqrMagnitude > 1e-8f ? (ahead - behind).normalized : s.velocity.normalized;
                // The ribbon's width starts along the lip and is carried along the path (parallel transport),
                // so it never flips when a rock throws the water sideways.
                Vector3 previous = lateral == Vector3.zero ? across : lateral;
                Vector3 carried = previous - tangent * Vector3.Dot(previous, tangent);
                lateral = carried.sqrMagnitude > 1e-6f ? carried.normalized : Vector3.Cross(tangent, Vector3.up).normalized;
                // A slow twist makes the ribbons turn their edges to the viewer now and then.
                float twist = (strand.seed - 0.5f) * 1.2f * (s.tau - lastTau) * Mathf.Rad2Deg;
                lastTau = s.tau;
                lateral = Quaternion.AngleAxis(twist, tangent) * lateral;
                Vector3 depthAxis = Vector3.Cross(tangent, lateral).normalized;
                float fade = Mathf.Clamp01(travelled / 0.6f) * Mathf.Clamp01((total - travelled) / 0.5f + 0.15f);
                Horizon(s.position, mask, out var horizonA, out var horizonB);
                strand.rings.Add(new Ring
                {
                    position = s.position, tangent = tangent, lateral = lateral, depthAxis = depthAxis,
                    tau = s.tau, speed = s.velocity.magnitude, aeration = s.aeration, breakup = s.breakup,
                    halfWidth = s.halfWidth, halfDepth = s.halfDepth, fade = fade,
                    skyFront = SkyVisibility(s.position, flow, mask),
                    skyBack = SkyVisibility(s.position, -flow, mask),
                    horizonA = horizonA, horizonB = horizonB,
                });
            }
        }

        static Mesh BuildMesh(Transform space, List<Strand> strands, int id, ref Report report)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            var uv0 = new List<Vector2>();
            var uv1 = new List<Vector4>();
            var uv2 = new List<Vector4>();
            var uv3 = new List<Vector4>();
            var uv4 = new List<Vector4>();
            var uv5 = new List<Vector4>();
            var colors = new List<Color>();
            var triangles = new List<int>();
            foreach (var strand in strands)
            {
                int first = vertices.Count;
                foreach (var ring in strand.rings)
                {
                    // Two broad faces (towards and away from the depth axis), each a gentle arc. Their normals stay
                    // close to the sheet normal, so side-by-side strands shade like one sheet, not like pipes.
                    for (int face = 0; face < 2; face++)
                    {
                        float side = face == 0 ? 1f : -1f;
                        for (int j = 0; j <= FaceSteps; j++)
                        {
                            float angle = Mathf.PI * j / FaceSteps;
                            float c = Mathf.Cos(angle), s = Mathf.Sin(angle) * side;
                            Vector3 offset = ring.lateral * (c * ring.halfWidth) + ring.depthAxis * (s * ring.halfDepth);
                            Vector3 normal = (ring.lateral * (c * FaceTilt) + ring.depthAxis * side).normalized;
                            vertices.Add(space.InverseTransformPoint(ring.position + offset));
                            normals.Add(space.InverseTransformDirection(normal));
                            tangents.Add((Vector4)space.InverseTransformDirection(ring.tangent) + new Vector4(0, 0, 0, 1));
                            uv0.Add(new Vector2(strand.lipCoordinate + c * strand.halfWidth0, ring.tau));
                            uv1.Add(new Vector4(strand.seed, ring.speed, ring.halfWidth, ring.halfDepth));
                            // w: 0 on the centre line, 1 at the side edges, where neighbours overlap and cross-fade.
                            Vector3 local = space.InverseTransformVector(offset);
                            uv2.Add(new Vector4(local.x, local.y, local.z, Mathf.Abs(c)));
                            Vector3 lateral = space.InverseTransformDirection(ring.lateral);
                            uv3.Add(new Vector4(lateral.x, lateral.y, lateral.z, ring.skyBack));
                            uv4.Add(ring.horizonA);
                            uv5.Add(ring.horizonB);
                            colors.Add(new Color(ring.aeration, ring.breakup, ring.skyFront, ring.fade));
                        }
                    }
                }
                for (int k = 0; k < strand.rings.Count - 1; k++)
                {
                    for (int face = 0; face < 2; face++)
                    {
                        for (int j = 0; j < FaceSteps; j++)
                        {
                            int a = first + k * PerRing + face * (FaceSteps + 1) + j;
                            int b = a + 1;
                            int c = a + PerRing, d = b + PerRing;
                            AddFacingOut(vertices, normals, triangles, a, c, b);
                            AddFacingOut(vertices, normals, triangles, b, c, d);
                        }
                    }
                }
            }
            // The mesh asset is refilled through the Mesh API. Copying a new mesh over it (CopySerialized) left
            // the GPU reading the old vertex layout, which drew the strands as huge stray sheets.
            string path = Root + "Meshes/FallingWater" + id + ".asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool created = !mesh;
            if (created) mesh = new Mesh();
            mesh.Clear();
            mesh.name = "FallingWater" + id;
            mesh.indexFormat = vertices.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTangents(tangents);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetUVs(2, uv2);
            mesh.SetUVs(3, uv3);
            mesh.SetUVs(4, uv4);
            mesh.SetUVs(5, uv5);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            var bounds = mesh.bounds;
            bounds.Expand(1f);   // room for the swelling and sway done in the vertex shader
            mesh.bounds = bounds;
            mesh.UploadMeshData(false);
            report.vertices = vertices.Count;
            if (created) AssetDatabase.CreateAsset(mesh, path);
            EditorUtility.SetDirty(mesh);
            AssetDatabase.SaveAssetIfDirty(mesh);
            return mesh;
        }

        // Unity's front face is the one whose Cross(b - a, c - a) points at the viewer: keep every face pointing outwards.
        static void AddFacingOut(List<Vector3> v, List<Vector3> n, List<int> tris, int a, int b, int c)
        {
            Vector3 face = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            if (Vector3.Dot(face, n[a] + n[b] + n[c]) < 0f) { int t = b; b = c; c = t; }
            tris.Add(a); tris.Add(b); tris.Add(c);
        }

        static Material MaterialFor(Shader shader, int id)
        {
            string path = Root + "Materials/FallingWater" + id + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat) { if (mat.shader != shader) mat.shader = shader; return mat; }
            mat = new Material(shader) { name = "FallingWater" + id };
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }
    }
}
