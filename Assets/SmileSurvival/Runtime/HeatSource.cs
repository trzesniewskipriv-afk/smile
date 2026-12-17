using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>Warms anything within range (campfire, stove). Body temperature reads these.</summary>
    public class HeatSource : MonoBehaviour
    {
        public static readonly List<HeatSource> All = new List<HeatSource>();
        public float radius = 4f;
        public float heat = 18f;          // °C added to the felt temperature at the centre
        public bool isFire = true;        // enables cooking / boiling recipes
        public float burnHours = 3f;      // in-game hours of fuel (0 = forever)
        public Light flickerLight;
        [System.NonSerialized] public bool spawned;   // placed by the player (saved & re-created by the save system)
        float baseIntensity;

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        void Update()
        {
            // read the light's own brightness the first time we see it: placed campfires assign the light after
            // AddComponent (OnEnable already ran), which left baseIntensity at 0 and the fire with no light
            if (flickerLight && baseIntensity <= 0f) baseIntensity = flickerLight.intensity;
            if (flickerLight) flickerLight.intensity = baseIntensity * (0.85f + 0.15f * Mathf.PerlinNoise(Time.time * 6f, 0.3f));
            if (burnHours > 0f && SurvivalClock.Instance != null)
            {
                burnHours -= SurvivalClock.Instance.GameHoursThisFrame;
                if (burnHours <= 0f) { heat = 0f; isFire = false; if (flickerLight) flickerLight.enabled = false; enabled = false; }
            }
        }

        static Material s_wood, s_stone, s_ember;

        public static float HeatAt(Vector3 p, out bool nearFire)
        {
            float h = 0; nearFire = false;
            foreach (var s in All)
            {
                if (!s.isActiveAndEnabled || s.heat <= 0) continue;
                float d = Vector3.Distance(p, s.transform.position);
                if (d > s.radius) continue;
                h += s.heat * (1f - d / s.radius);
                if (s.isFire && d < s.radius * 0.75f) nearFire = true;
            }
            return h;
        }

        /// <summary>Builds a simple campfire (logs + stones + light) - used by the "Campfire kit" item.</summary>
        public static HeatSource SpawnCampfire(Vector3 pos, bool snap = true)
        {
            if (snap && Physics.Raycast(pos + Vector3.up * 2f, Vector3.down, out var hit, 6f, ~0, QueryTriggerInteraction.Ignore)) pos = hit.point;
            var root = new GameObject("Campfire");
            root.transform.position = pos;
            // shared materials: every campfire used to create 3 new ones (never freed)
            if (s_wood == null)
            {
                var lit = Shader.Find("HDRP/Lit");
                Material Mat(Color c, Color emit)
                {
                    var m = new Material(lit); m.SetColor("_BaseColor", c); m.SetFloat("_Smoothness", 0.15f);
                    if (emit.maxColorComponent > 0) { m.EnableKeyword("_EMISSIVE_COLOR_MAP"); m.SetColor("_EmissiveColor", emit * 40f); }
                    return m;
                }
                s_wood = Mat(new Color(0.3f, 0.2f, 0.12f), Color.black);
                s_stone = Mat(new Color(0.45f, 0.45f, 0.43f), Color.black);
                s_ember = Mat(new Color(1f, 0.45f, 0.1f), new Color(1f, 0.35f, 0.05f));
            }
            var wood = s_wood; var stone = s_stone; var ember = s_ember;
            for (int i = 0; i < 4; i++)
            {
                var log = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Object.Destroy(log.GetComponent<Collider>());
                log.transform.SetParent(root.transform, false);
                log.transform.localScale = new Vector3(0.08f, 0.32f, 0.08f);
                log.transform.localRotation = Quaternion.Euler(60f, i * 90f, 0f);
                log.transform.localPosition = log.transform.localRotation * new Vector3(0, -0.12f, 0) + Vector3.up * 0.2f;
                log.GetComponent<Renderer>().sharedMaterial = wood;
            }
            for (int i = 0; i < 9; i++)
            {
                var st = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Object.Destroy(st.GetComponent<Collider>());
                st.transform.SetParent(root.transform, false);
                float a = i / 9f * Mathf.PI * 2f;
                st.transform.localPosition = new Vector3(Mathf.Cos(a) * 0.45f, 0.05f, Mathf.Sin(a) * 0.45f);
                st.transform.localScale = new Vector3(0.18f, 0.12f, 0.16f);
                st.GetComponent<Renderer>().sharedMaterial = stone;
            }
            var core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(core.GetComponent<Collider>());
            core.transform.SetParent(root.transform, false);
            core.transform.localPosition = Vector3.up * 0.1f; core.transform.localScale = new Vector3(0.3f, 0.15f, 0.3f);
            core.GetComponent<Renderer>().sharedMaterial = ember;

            var lg = new GameObject("Fire light");
            lg.transform.SetParent(root.transform, false);
            lg.transform.localPosition = Vector3.up * 0.6f;
            var light = lg.AddComponent<Light>();
            light.type = LightType.Point; light.color = new Color(1f, 0.55f, 0.2f); light.range = 9f; light.intensity = 3000f;   // lumen-ish (HDRP)
            light.shadows = LightShadows.None;

            var hs = root.AddComponent<HeatSource>();
            hs.spawned = true;
            hs.flickerLight = light;
            return hs;
        }
    }

}
