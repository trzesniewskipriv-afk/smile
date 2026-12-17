using System.Collections.Generic;
using SmileCharacter;
using SmileSurvival;
using UnityEngine;

namespace SmileWildlife
{
    public enum FlockKind { Birds, Fish, Butterflies, Dragonflies }

    /// <summary>
    /// Cheap HDRP-friendly ambient life. Each agent is a plain mesh; wing flaps / tail swims are pre-baked into a few
    /// mesh frames at start (no custom shader needed, so it works with HDRP/Lit).
    ///  - Birds: flocks wheel above the treetops around the player and scatter when you sprint nearby.
    ///  - Fish: schools under the lake surface around a fixed point.
    ///  - Butterflies / Dragonflies: flutter low over the ground (dragonflies near water) during the day.
    /// </summary>
    public class AmbientFlock : MonoBehaviour
    {
        public FlockKind kind = FlockKind.Birds;
        public Mesh mesh;
        public Material material;
        public int count = 12;
        [Tooltip("Real size range in metres (longest side of the creature, e.g. a crow's wingspan).")]
        public Vector2 scale = new Vector2(0.8f, 1.2f);
        public float speed = 6f;
        public float radius = 25f;
        public float activeDistance = 140f;   // fish/bugs hide when the player is further away
        [Tooltip("Birds: height above ground. Fish: depth below the water surface.")]
        public Vector2 height = new Vector2(18f, 40f);
        public bool dayOnly;
        public Vector3 meshRotation;          // fix the model's forward axis
        public float flapSpeed = 10f;
        public float flapAmount = 0.35f;
        public int frames = 8;

        class Agent { public Transform t; public MeshFilter mf; public Vector3 vel; public Vector3 offset; public float phase, phaseSpeed, scale, groundY, groundAt; }

        readonly List<Agent> agents = new List<Agent>();
        Mesh[] flip;
        Vector3 center, centerGoal;
        float retarget;
        Transform player;
        PlayerController pc;
        float nextPlayerSearch;
        bool visible = true;

        void Start()
        {
            if (mesh == null || material == null) { enabled = false; return; }
            pc = FindAnyObjectByType<PlayerController>(); if (pc) player = pc.transform;
            flip = BakeFrames();
            var mb = mesh.bounds.size;
            float unit = 1f / Mathf.Max(0.0001f, Mathf.Max(mb.x, Mathf.Max(mb.y, mb.z)));   // mesh size -> 1 m
            center = centerGoal = kind == FlockKind.Fish ? transform.position : (player ? player.position : transform.position);
            for (int i = 0; i < count; i++)
            {
                var go = new GameObject($"{kind} {i}");
                go.transform.SetParent(transform, false);
                var mf = go.AddComponent<MeshFilter>();
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = material;
                mr.shadowCastingMode = kind == FlockKind.Birds ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;
                var a = new Agent
                {
                    t = go.transform, mf = mf,
                    offset = Random.insideUnitSphere * radius * (kind == FlockKind.Birds ? 0.35f : 0.6f),
                    phase = Random.value * Mathf.PI * 2f, phaseSpeed = flapSpeed * Random.Range(0.85f, 1.15f),
                    scale = Random.Range(scale.x, scale.y) * unit,
                };
                a.t.position = center + a.offset + Vector3.up * Random.Range(height.x, height.y);
                a.t.localScale = Vector3.one * a.scale;
                a.vel = Random.onUnitSphere * speed;
                agents.Add(a);
            }
        }

        Mesh[] BakeFrames()
        {
            // Can't bend a mesh we're not allowed to read: fly stiff-winged instead of spamming the Console.
            if (!mesh.isReadable)
            {
                Debug.LogWarning($"AmbientFlock '{name}': mesh '{mesh.name}' has Read/Write disabled in its import settings, so no flap animation. Enable Read/Write on the model to fix.", this);
                return new[] { mesh };
            }
            var src = mesh.vertices; var b = mesh.bounds;
            var result = new Mesh[Mathf.Max(2, frames)];
            for (int f = 0; f < result.Length; f++)
            {
                float s = Mathf.Sin(f / (float)result.Length * Mathf.PI * 2f);
                var v = new Vector3[src.Length];
                for (int i = 0; i < src.Length; i++)
                {
                    var p = src[i];
                    if (kind == FlockKind.Fish)
                    {
                        float along = Mathf.InverseLerp(b.max.z, b.min.z, p.z);           // 0 head .. 1 tail
                        p.x += s * flapAmount * b.extents.x * along * along * 2f;
                    }
                    else
                    {
                        float wing = Mathf.Max(0f, Mathf.Abs(p.x - b.center.x) - b.extents.x * 0.12f) / Mathf.Max(0.0001f, b.extents.x);
                        p.y += s * flapAmount * b.extents.x * wing * wing * 1.5f;
                    }
                    v[i] = p;
                }
                var m = Instantiate(mesh); m.name = mesh.name + "_f" + f; m.vertices = v; m.RecalculateNormals(); m.RecalculateBounds();
                result[f] = m;
            }
            return result;
        }

        void Update()
        {
            if (player == null)
            {
                if (Time.time >= nextPlayerSearch)
                {
                    nextPlayerSearch = Time.time + 1f;
                    if (pc == null) pc = FindAnyObjectByType<PlayerController>();   // ??= skips Unity's fake-null check
                    if (pc) player = pc.transform;
                }
                if (player == null) return;
            }
            var clock = SurvivalClock.Instance;
            bool night = clock != null && clock.IsNight;
            bool show = !(dayOnly && night);
            if (kind != FlockKind.Birds) show &= (player.position - center).sqrMagnitude < activeDistance * activeDistance;
            if (show != visible) { visible = show; foreach (var a in agents) a.t.gameObject.SetActive(show); }
            if (!visible) return;

            float dt = Time.deltaTime;
            UpdateCenter(dt);
            float water = clock != null ? clock.waterLevel : 0f;
            bool scare = pc != null && pc.IsSprinting;

            foreach (var a in agents)
            {
                Vector3 goal = center + a.offset;
                switch (kind)
                {
                    case FlockKind.Birds:
                        goal.y = AgentGround(a, goal) + Mathf.Lerp(height.x, height.y, 0.5f + 0.5f * Mathf.Sin(Time.time * 0.1f + a.phase));
                        if (scare && (a.t.position - player.position).sqrMagnitude < 900f) goal += (a.t.position - player.position).normalized * 30f + Vector3.up * 20f;
                        break;
                    case FlockKind.Fish:
                        goal.y = water - Mathf.Lerp(height.x, height.y, 0.5f + 0.5f * Mathf.Sin(Time.time * 0.2f + a.phase));
                        if ((a.t.position - player.position).sqrMagnitude < 9f) goal += (a.t.position - player.position).normalized * 6f;
                        break;
                    default:
                        a.offset += Random.insideUnitSphere * dt * 3f;
                        a.offset = Vector3.ClampMagnitude(a.offset, radius);
                        goal.y = AgentGround(a, goal) + Mathf.Lerp(height.x, height.y, 0.5f + 0.5f * Mathf.Sin(Time.time * 1.3f + a.phase));
                        if (kind == FlockKind.Dragonflies) goal.y = Mathf.Max(goal.y, water + height.x);
                        break;
                }
                Vector3 desired = (goal - a.t.position);
                float maxSpeed = kind == FlockKind.Fish || kind == FlockKind.Birds ? speed : speed * (0.5f + Mathf.PerlinNoise(a.phase, Time.time) );
                desired = Vector3.ClampMagnitude(desired, maxSpeed);
                float steer = kind == FlockKind.Birds ? 1.2f : kind == FlockKind.Fish ? 2f : 6f;
                a.vel = Vector3.Lerp(a.vel, desired, 1f - Mathf.Exp(-steer * dt));
                if (kind == FlockKind.Birds && a.vel.magnitude < speed * 0.6f) a.vel = a.vel.normalized * speed * 0.6f;   // birds don't hover
                a.t.position += a.vel * dt;
                if (kind == FlockKind.Fish && a.t.position.y > water - 0.25f) { var p = a.t.position; p.y = water - 0.25f; a.t.position = p; }
                if (a.vel.sqrMagnitude > 0.01f) a.t.rotation = Quaternion.LookRotation(a.vel.normalized) * Quaternion.Euler(meshRotation);

                a.phase += dt * a.phaseSpeed * (kind == FlockKind.Birds && a.vel.y < -0.5f ? 0.15f : 1f);   // birds glide when descending
                int frame = Mathf.FloorToInt(Mathf.Repeat(a.phase / (Mathf.PI * 2f), 1f) * flip.Length) % flip.Length;
                a.mf.sharedMesh = flip[frame];
            }
        }

        void UpdateCenter(float dt)
        {
            if (kind == FlockKind.Fish) { center = transform.position; return; }
            retarget -= dt;
            float wander = kind == FlockKind.Birds ? 90f : 18f;
            if (retarget <= 0f || (centerGoal - player.position).sqrMagnitude > wander * wander * 2.5f)
            {
                retarget = kind == FlockKind.Birds ? Random.Range(12f, 25f) : Random.Range(6f, 14f);
                Vector2 r = Random.insideUnitCircle * wander;
                centerGoal = player.position + new Vector3(r.x, 0f, r.y);
                if (kind == FlockKind.Dragonflies && transform.position != Vector3.zero) centerGoal = transform.position + new Vector3(r.x, 0f, r.y) * 0.5f;
            }
            center = Vector3.MoveTowards(center, centerGoal, (kind == FlockKind.Birds ? speed * 0.6f : speed * 0.3f) * dt);
        }

        /// <summary>Ground under an agent's goal, re-measured every ~0.4 s (staggered) instead of a 600 m raycast per agent per frame.</summary>
        static float AgentGround(Agent a, Vector3 goal)
        {
            if (Time.time >= a.groundAt)
            {
                a.groundY = GroundY(goal);
                a.groundAt = Time.time + Random.Range(0.3f, 0.5f);
            }
            return a.groundY;
        }

        static float GroundY(Vector3 p)
        {
            if (Physics.Raycast(new Vector3(p.x, p.y + 200f, p.z), Vector3.down, out var hit, 600f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return hit.point.y;
            var t = Terrain.activeTerrain; return t ? t.SampleHeight(p) + t.transform.position.y : p.y;
        }
    }
}
