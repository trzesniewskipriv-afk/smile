using System.Collections.Generic;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>
    /// A place that unlocks station recipes nearby (ported from NorthKit's StationMarker): workbench, campfire, forge,
    /// the scientist's lab... Recipes with Recipe.station = stationId can only be crafted within radius.
    /// Campfires count as "campfire" stations automatically (HeatSource with fire).
    /// </summary>
    public class CraftingStation : MonoBehaviour
    {
        public static readonly List<CraftingStation> All = new List<CraftingStation>();
        public string stationId = "workbench";
        public string displayName = "Workbench";
        public float radius = 3f;

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        public static bool Near(string id, Vector3 p)
        {
            if (string.IsNullOrEmpty(id)) return true;
            foreach (var s in All) if (s.stationId == id && (s.transform.position - p).sqrMagnitude < s.radius * s.radius) return true;
            if (id == "campfire") { HeatSource.HeatAt(p, out bool fire); return fire; }
            return false;
        }

        public static string NameOf(string id)
        {
            foreach (var s in All) if (s.stationId == id) return s.displayName;
            return string.IsNullOrEmpty(id) ? "" : char.ToUpper(id[0]) + id.Substring(1);
        }

        /// <summary>A simple workbench (table + vice) for placing from the inventory.</summary>
        public static CraftingStation SpawnWorkbench(Vector3 pos, Quaternion rot)
        {
            var root = new GameObject("Workbench");
            root.transform.SetPositionAndRotation(pos, rot);
            var sh = Shader.Find("HDRP/Lit");
            Material M(Color c, float sm) { var m = sh ? new Material(sh) : new Material(Shader.Find("Standard")); m.SetColor("_BaseColor", c); m.SetColor("_Color", c); m.SetFloat("_Smoothness", sm); return m; }
            var wood = M(new Color(0.42f, 0.28f, 0.16f), 0.15f); var metal = M(new Color(0.35f, 0.37f, 0.4f), 0.55f);
            void Box(string n, Vector3 p, Vector3 s, Material m) { var g = GameObject.CreatePrimitive(PrimitiveType.Cube); g.name = n; g.transform.SetParent(root.transform, false); g.transform.localPosition = p; g.transform.localScale = s; g.GetComponent<Renderer>().sharedMaterial = m; }
            Box("Top", new Vector3(0, 0.82f, 0), new Vector3(1.6f, 0.08f, 0.75f), wood);
            foreach (var x in new[] { -0.72f, 0.72f }) foreach (var z in new[] { -0.3f, 0.3f }) Box("Leg", new Vector3(x, 0.4f, z), new Vector3(0.08f, 0.8f, 0.08f), wood);
            Box("Shelf", new Vector3(0, 0.25f, 0), new Vector3(1.5f, 0.04f, 0.65f), wood);
            Box("Vice", new Vector3(0.6f, 0.93f, 0.25f), new Vector3(0.18f, 0.14f, 0.12f), metal);
            var st = root.AddComponent<CraftingStation>();
            st.stationId = "workbench"; st.displayName = "Workbench";
            return st;
        }
    }
}
