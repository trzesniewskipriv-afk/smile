using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using SmileWeather;

namespace SmileWater
{
    [DisallowMultipleComponent]
    public sealed class SmileLakeClimate : MonoBehaviour
    {
        WaterSurface lake;
        float gust;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Register()
        {
            SceneManager.sceneLoaded -= Install;
            SceneManager.sceneLoaded += Install;
        }

        static void Install(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != "SmileMap") return;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != "SmileMap") continue;
                var water = root.transform.Find("Water/Lake");
                if (water && water.GetComponent<WaterSurface>() && !water.GetComponent<SmileLakeClimate>())
                    water.gameObject.AddComponent<SmileLakeClimate>();
                var peaks = root.transform.Find("BackgroundMountains");
                if (peaks && !peaks.GetComponent<SmileMap.SmileAlpineRange>())
                    peaks.gameObject.AddComponent<SmileMap.SmileAlpineRange>();
            }
        }

        void Awake()
        {
            lake = GetComponent<WaterSurface>();
            Configure(lake, WaterSurfaceType.OceanSeaLake);
            SmileWaterRipples.EnsurePool(transform);
            ApplyWeather(0.22f);
        }

        // The HDRP pass draws MeshFilter geometry itself. A regular MeshRenderer
        // pass here would also draw the old opaque placeholder or RAM ribbon.
        public static void Configure(WaterSurface w, WaterSurfaceType kind)
        {
            bool river = kind == WaterSurfaceType.River;
            bool pool = kind == WaterSurfaceType.Pool;
            var renderer = w.GetComponent<MeshRenderer>();
            if (!renderer || !w.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh) return;
            renderer.enabled = false;
            w.meshRenderers = new System.Collections.Generic.List<MeshRenderer> { renderer };
            w.geometryType = WaterGeometryType.Custom;
            w.surfaceType = kind;
            w.repetitionSize = river ? 63f : 157f;
            w.largeOrientationValue = river ? 336f : 28f;
            w.largeWindSpeed = river ? 12.5f : 20f;
            w.largeChaos = river ? 0.74f : 0.9f;
            w.largeBand0Multiplier = river ? 0.28f : 0.26f;
            w.largeBand1Multiplier = river ? 0.35f : 0.49f;
            w.ripples = true;
            w.ripplesMotionMode = WaterPropertyOverrideMode.Custom;
            w.ripplesOrientationValue = pool ? 116f : river ? 12f : 101f;
            w.ripplesWindSpeed = pool ? 4.6f : river ? 13f : 11f;
            w.ripplesChaos = pool ? 0.94f : 0.88f;
            w.largeCurrentSpeedValue = river ? 4.2f : 0.36f;
            w.ripplesCurrentSpeedValue = pool ? 0.24f : river ? 3.65f : 0.84f;
            w.timeMultiplier = river ? 1f : pool ? 0.68f : 0.93f;
            w.tessellation = true;
            w.maxTessellationFactor = pool ? 5f : 3f;
            w.tessellationFactorFadeStart = 32f;
            w.tessellationFactorFadeRange = 140f;
            ApplyOptics(w);
            w.simulationFoamAmount = river ? 0.24f : 0.065f;
            w.underWater = !river && w.volumeBounds != null;
            w.underWaterRefraction = !river;
        }

        // Shared by the scene, the watershed builder and the runtime weather setup.
        public static void ApplyOptics(WaterSurface w)
        {
            bool river = w.surfaceType == WaterSurfaceType.River;
            bool pool = w.surfaceType == WaterSurfaceType.Pool;
            // HDRP uses the same scattering albedo on both sides of the interface.
            w.refractionColor = new Color(0.15f, 0.535f, 0.875f);
            w.scatteringColor = pool ? new Color(0.009f, 0.052f, 0.295f) : new Color(0.012f, 0.093f, 0.47f);
            w.ambientScattering = pool ? 0.17f : 0.25f;
            // The shallower river overlaps the lake by a few metres at each mouth.
            // Keep optical depth continuous and preserve the longer underwater sight line.
            w.absorptionDistance = pool ? 13f : river ? 9.4f : 7.1f;
            w.absorptionDistanceMultiplier = (pool ? 36f : 40f) / w.absorptionDistance;
            w.maxRefractionDistance = 5f;
            w.caustics = true;
            w.causticsBand = pool ? 0 : river ? 1 : 2;
            w.causticsIntensity = pool ? 0.72f : river ? 0.86f : 0.9f;
            w.causticsDirectionalShadow = true;
            w.causticsDirectionalShadowDimmer = 0.68f;
            w.startSmoothness = pool ? 0.967f : river ? 0.905f : 0.938f;
            w.endSmoothness = pool ? 0.91f : 0.84f;
        }

        void OnDisable() => Shader.SetGlobalFloat("_SmileCascadeNight", 0f);

        void Update()
        {
            var clock = SmileSurvival.SurvivalClock.Instance;
            if (clock) Shader.SetGlobalFloat("_SmileCascadeNight", Mathf.Max(Mathf.InverseLerp(19f, 21f, clock.hour), Mathf.InverseLerp(7f, 5f, clock.hour)));
            var weather = SmileWeatherRunner.Active;
            float target = weather ? Mathf.Clamp01(0.22f + (weather.State.Wind - 1f) * 0.36f + weather.State.Rain * 0.42f) : 0.22f;
            if (gust != target) ApplyWeather(Mathf.MoveTowards(gust, target, Time.deltaTime * 0.06f));
        }

        // Change wave amplitudes, keeping the simulation spectrum stable.
        void ApplyWeather(float strength)
        {
            gust = strength;
            lake.largeBand0Multiplier = Mathf.Lerp(0.16f, 0.62f, gust);
            lake.largeBand1Multiplier = Mathf.Lerp(0.38f, 0.89f, gust);
            lake.startSmoothness = Mathf.Lerp(0.96f, 0.86f, gust);
            lake.causticsIntensity = Mathf.Lerp(1.11f, 0.15f, gust);
            lake.simulationFoamAmount = Mathf.Lerp(0.035f, 0.28f, gust * gust);
        }
    }
}
