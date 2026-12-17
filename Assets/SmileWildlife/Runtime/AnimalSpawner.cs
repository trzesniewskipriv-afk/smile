using System.Collections.Generic;
using SmileCharacter;
using SmileSurvival;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SmileWildlife
{
    /// <summary>
    /// Keeps a living population of one animal type around the player on a big open map:
    /// spawns groups out of sight (in a ring around the player), on dry ground, and removes animals that drift far away.
    /// </summary>
    public class AnimalSpawner : MonoBehaviour
    {
        public GameObject prefab;
        public int maxAlive = 4;
        public Vector2Int groupSize = new Vector2Int(1, 3);
        public float minDistance = 55f;
        public float maxDistance = 120f;
        public float despawnDistance = 170f;
        public float checkInterval = 4f;
        [Tooltip("Only spawn at night (wolves get bolder) — 0 = any time, 1 = night only, 2 = day only")]
        public int timeOfDay;
        [Tooltip("Extra animals at night (predators).")]
        public int extraAtNight;
        public float minHeightAboveWater = 0.5f;
        [Header("Wolf-free farm zone (predators only)")]
        [Tooltip("Centre of the mad scientist's farm.")]
        public Vector3 safeCenter = new Vector3(1745f, 0f, 1165f);
        [Tooltip("Predators never spawn, wander or hunt inside this radius (m). 0 = off.")]
        public float safeRadius = 150f;
        [Tooltip("Extra distance from the zone's edge for spawning (m).")]
        public float safeSpawnMargin = 30f;

        readonly List<WildAnimal> alive = new List<WildAnimal>();
        float timer;
        Transform player;
        float nextPlayerSearch;

        void TryFindPlayer()
        {
            if (Time.time < nextPlayerSearch) return;
            nextPlayerSearch = Time.time + 1f;
            var pc = FindAnyObjectByType<PlayerController>();
            if (pc) player = pc.transform;
        }

        void Update()
        {
            if (prefab == null) return;
            WildAnimal.SafeCenter = safeCenter;
            WildAnimal.SafeRadius = safeRadius;
            DebugKeys();
            timer -= Time.deltaTime;
            if (timer > 0f) return;
            timer = checkInterval;
            if (player == null) { TryFindPlayer(); if (player == null) return; }

            alive.RemoveAll(a => a == null);
            foreach (var a in alive.ToArray())
                if (!a.IsDead && (a.transform.position - player.position).sqrMagnitude > despawnDistance * despawnDistance) { alive.Remove(a); Destroy(a.gameObject); }

            bool night = SurvivalClock.Instance != null && SurvivalClock.Instance.IsNight;
            if (timeOfDay == 1 && !night) return;
            if (timeOfDay == 2 && night) return;
            int cap = Mathf.RoundToInt((maxAlive + (night ? extraAtNight : 0)) * SmileSurvival.Options.Difficulty.Animals);
            int living = 0; foreach (var a in alive) if (!a.IsDead) living++;
            if (living >= cap) return;
            SpawnGroup(Mathf.Min(cap - living, Random.Range(groupSize.x, groupSize.y + 1)));
        }

        /// <summary>TESTING: F7 spawns a wolf, F8 a boar, 8 m in front of Alex.</summary>
        void DebugKeys()
        {
            var kb = Keyboard.current; if (kb == null) return;
            bool wolf = kb.f7Key.wasPressedThisFrame && prefab.name.ToLower().Contains("wolf");
            bool boar = kb.f8Key.wasPressedThisFrame && prefab.name.ToLower().Contains("boar");
            if (!wolf && !boar) return;
            if (player == null) { TryFindPlayer(); if (player == null) return; }
            Vector3 p = player.position + player.forward * 8f;
            if (Physics.Raycast(p + Vector3.up * 20f, Vector3.down, out var hit, 60f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) p = hit.point;
            var go = Instantiate(prefab, p, Quaternion.LookRotation(-player.forward), transform);
            var a = go.GetComponent<WildAnimal>(); if (a != null) { a.Home = p; alive.Add(a); }
            SmileSurvival.UI.SurvivalUI.Instance?.Toast($"[Test] Spawned {prefab.name}");
        }

        void SpawnGroup(int count)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                Vector2 dir = Random.insideUnitCircle.normalized;
                Vector3 c = player.position + new Vector3(dir.x, 0f, dir.y) * Random.Range(minDistance, maxDistance);
                if (!GroundOk(c, out var y)) continue;
                if (IsPredator && WildAnimal.InSafeZone(c, safeSpawnMargin)) continue;   // no wolves at the farm
                var cam = Camera.main;
                if (cam != null)
                {
                    Vector3 vp = cam.WorldToViewportPoint(new Vector3(c.x, y + 1f, c.z));
                    if (vp.z > 0f && vp.x > -0.1f && vp.x < 1.1f && vp.y > -0.1f && vp.y < 1.1f && !Physics.Linecast(cam.transform.position, new Vector3(c.x, y + 1f, c.z))) continue;   // in plain sight
                }
                Vector3 home = new Vector3(c.x, y, c.z);
                for (int i = 0; i < count; i++)
                {
                    Vector3 p = home + new Vector3(Random.Range(-3f, 3f), 0f, Random.Range(-3f, 3f));
                    if (!GroundOk(p, out var py)) p = home; else p.y = py;
                    var go = Instantiate(prefab, p, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), transform);
                    var a = go.GetComponent<WildAnimal>();
                    if (a != null) { a.Home = home; alive.Add(a); }
                }
                return;
            }
        }

        bool IsPredator
        {
            get
            {
                if (_predatorChecked) return _predator;
                _predatorChecked = true;
                var a = prefab ? prefab.GetComponent<WildAnimal>() : null;
                _predator = a && a.temperament == Temperament.Predator;
                return _predator;
            }
        }
        bool _predator, _predatorChecked;

        bool GroundOk(Vector3 p, out float y)
        {
            y = p.y;
            if (!Physics.Raycast(new Vector3(p.x, 2000f, p.z), Vector3.down, out var hit, 4000f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;
            if (hit.collider.GetComponent<Terrain>() == null && hit.collider is not TerrainCollider) return false;   // only on open ground, not on roofs/rocks
            if (Vector3.Angle(hit.normal, Vector3.up) > 32f) return false;
            y = hit.point.y;
            float water = SurvivalClock.Instance != null ? SurvivalClock.Instance.waterLevel : float.MinValue;
            return y > water + minHeightAboveWater;
        }
    }
}
