using System.Collections.Generic;
using SmileSurvival;
using UnityEngine;

namespace SmileMap
{
    /// <summary>
    /// Street lamps follow the SurvivalClock: on at dusk, off at dawn, flickering on one by one like a real street.
    /// Covers the tarmac StreetLights plus the gas-station Lamp/Streetlight groups and BP_Lamp props.
    /// (While SurvivalClock.alwaysDay is ticked it is always noon, so the lamps simply stay off.)
    /// </summary>
    public class StreetLampSchedule : MonoBehaviour
    {
        [Range(0, 24)] public float onHour = 19.5f;
        [Range(0, 24)] public float offHour = 6.5f;
        [Tooltip("Seconds over which the lamps switch one after another")] public float rippleSeconds = 4f;

        readonly List<Light> lamps = new List<Light>();
        bool? state;
        float nextCheck;

        void Start()
        {
            foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Include))
            {
                if (l.type == LightType.Directional) continue;
                for (var p = l.transform; p; p = p.parent)
                {
                    var n = p.name;
                    if (n == "StreetLights" || n.StartsWith("Streetlight") || n.StartsWith("BP_Lamp") ||
                        (n.StartsWith("Lamp") && p.parent && p.parent.name == "Lamp")) { lamps.Add(l); break; }
                }
            }
            Apply(ShouldBeOn(), instant: true);
        }

        bool ShouldBeOn()
        {
            var c = SurvivalClock.Instance;
            if (!c) return false;
            float h = c.hour;
            return onHour > offHour ? (h >= onHour || h < offHour) : (h >= onHour && h < offHour);
        }

        void Update()
        {
            if (Time.time < nextCheck) return;
            nextCheck = Time.time + 1f;
            bool want = ShouldBeOn();
            if (state != want) Apply(want, false);
        }

        void Apply(bool on, bool instant)
        {
            state = on;
            StopAllCoroutines();
            if (instant) { foreach (var l in lamps) if (l) l.enabled = on; }
            else StartCoroutine(Ripple(on));
        }

        System.Collections.IEnumerator Ripple(bool on)
        {
            var order = new List<Light>(lamps);
            for (int i = 0; i < order.Count; i++) { int j = Random.Range(i, order.Count); (order[i], order[j]) = (order[j], order[i]); }
            float step = order.Count > 0 ? rippleSeconds / order.Count : 0f;
            foreach (var l in order)
            {
                if (l) l.enabled = on;
                if (step > 0f) yield return new WaitForSeconds(step);
            }
        }
    }
}
