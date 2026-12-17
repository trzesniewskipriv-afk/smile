using System.Collections.Generic;
using UnityEngine;

namespace SmileMapRuntime
{
    /// <summary>
    /// The flooded cave system under SmileMap (built by Smile > Lake &amp; Caves > 2. Build flooded caves).
    /// Keeps it cheap: while the camera is up on the surface only the blue-hole pieces (visible through the lake)
    /// are drawn; the moment the camera goes under y = <see cref="undergroundY"/> everything is on.
    /// Also hands out the cave light layer so lights that should reach into the caves can opt in.
    /// </summary>
    public class SmileCaveSystem : MonoBehaviour
    {
        /// <summary>Rendering layer (bit) the caves sit on: the sun doesn't light it, cave lamps / headlights do.</summary>
        public const int CaveLayerBit = 6;
        public const uint CaveRenderingMask = (1u << CaveLayerBit) | (1u << 8);   // + default decal layer
        public const int LightMaskWithCaves = 1 | (1 << CaveLayerBit);

        public float undergroundY = -8f;
        public List<Renderer> alwaysOn = new List<Renderer>();     // blue hole: seen from the lake
        public List<Renderer> deepOnly = new List<Renderer>();
        public List<Light> deepLights = new List<Light>();
        [SerializeField] private GameObject _poolReflections;

        public static SmileCaveSystem Instance { get; private set; }
        bool deepShown = true;

        void OnEnable() { Instance = this; deepShown = true; Apply(false); }
        void OnDisable() { if (Instance == this) Instance = null; }

        Camera cam;   // Camera.main searches the scene each call, so remember it and only look again if it goes away

        void LateUpdate()
        {
            if (!cam || !cam.isActiveAndEnabled) cam = Camera.main;
            if (!cam) return;
            Apply(cam.transform.position.y < undergroundY);
            UpdatePlayerLayer();
        }

        // Alex: under the map he switches onto the cave light layer, so the sun doesn't light him through the rock
        SmileCharacter.PlayerController player;
        bool playerUnder;
        readonly List<(Renderer r, uint mask)> playerBackup = new List<(Renderer, uint)>();
        void UpdatePlayerLayer()
        {
            if (!player) { player = FindAnyObjectByType<SmileCharacter.PlayerController>(); if (!player) return; }
            bool under = IsUnderground(player.transform.position);
            if (under == playerUnder) return;
            playerUnder = under;
            if (under)
            {
                playerBackup.Clear();
                foreach (var r in player.GetComponentsInChildren<Renderer>(true)) { playerBackup.Add((r, r.renderingLayerMask)); r.renderingLayerMask = CaveRenderingMask; }
            }
            else { foreach (var (r, m) in playerBackup) if (r) r.renderingLayerMask = m; playerBackup.Clear(); }
        }

        void Apply(bool deep)
        {
            if (deep == deepShown) return;
            deepShown = deep;
            foreach (var r in deepOnly) if (r) r.enabled = deep;
            foreach (var l in deepLights) if (l) l.enabled = deep;
            // Capture only after the cavern walls and lamps are visible.
            if (_poolReflections) _poolReflections.SetActive(deep);
        }

        /// <summary>True when a world point is under the map in the cave zone (used e.g. to switch an object to cave lighting).</summary>
        public static bool IsUnderground(Vector3 p) => p.y < -14f;
    }
}
