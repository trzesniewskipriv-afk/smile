using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SmileFarm
{
    /// <summary>
    /// Glass cockpit for every ISO mech (RSG SK_ISO_Mech): the yellow cabin dome becomes real see-through glass and a
    /// cabin interior (seat, console, screens, holo-HUD, light) is parked on the Top_M bone so it walks with the mech.
    /// Runs by itself when a scene loads, so mechs re-created by Tools > Smile Cyberfarm still get their glass.
    /// Already-upgraded mechs are skipped, so running it twice changes nothing.
    /// </summary>
    public static class SFMechCabin
    {
        // leading "_" = Cyberfarm auto-recorder (CyberfarmAutoRecord) ignores it, so farm rebuilds never double it
        public const string InteriorName = "_MechCabinInterior";
        const string TopLod0 = "SK_Mech_Top_LOD0";
        const string TopLod1 = "SK_Mech_Top_LOD1";

        static SFMechCabinConfig _config;
        public static SFMechCabinConfig Config => _config ? _config : (_config = Resources.Load<SFMechCabinConfig>("SFMechCabinConfig"));

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            ApplyAll();
        }

        static void OnSceneLoaded(Scene s, LoadSceneMode m) => ApplyAll();

        /// <summary>Upgrades every ISO mech in the loaded scenes. Returns how many mechs were touched.</summary>
        public static int ApplyAll(Action<Object> record = null, Func<GameObject, Transform, GameObject> spawn = null)
        {
            var cfg = Config;
            if (!cfg || !cfg.glass || !cfg.topLod0Glass) return 0;
            int n = 0;
            foreach (var lg in Object.FindObjectsByType<LODGroup>(FindObjectsInactive.Include))
                if (Apply(lg, cfg, record, spawn)) n++;
            return n;
        }

        /// <summary>
        /// One mech. <paramref name="record"/> is called before an object is changed and <paramref name="spawn"/>
        /// creates the interior (the editor passes Undo / prefab-linked versions; at runtime plain Instantiate is used).
        /// </summary>
        public static bool Apply(LODGroup lodGroup, SFMechCabinConfig cfg, Action<Object> record = null, Func<GameObject, Transform, GameObject> spawn = null)
        {
            if (!lodGroup || !cfg) return false;
            bool isMech = false;
            Transform topBone = null;

            foreach (var smr in lodGroup.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (!mesh) continue;
                Mesh glassMesh = null;
                if (mesh.name == TopLod0) glassMesh = cfg.topLod0Glass;
                else if (mesh.name == TopLod1) glassMesh = cfg.topLod1Glass;
                else if (mesh == cfg.topLod0Glass || mesh == cfg.topLod1Glass) glassMesh = mesh;   // already glass
                if (!glassMesh) continue;
                isMech = true;

                if (!topBone)
                    foreach (var b in smr.bones)
                        if (b && b.name == "Top_M") { topBone = b; break; }
                if (!topBone) topBone = smr.rootBone;

                var mats = smr.sharedMaterials;
                bool needsMesh = smr.sharedMesh != glassMesh;
                bool needsMats = mats.Length != 2 || mats[1] != cfg.glass;
                if (!needsMesh && !needsMats) continue;

                record?.Invoke(smr);
                smr.sharedMesh = glassMesh;
                var metal = mats.Length > 0 ? mats[0] : null;
                smr.sharedMaterials = new[] { metal, cfg.glass };
            }
            if (!isMech || !topBone || !cfg.interiorPrefab) return isMech;

            // interior on the Top_M bone (once)
            Transform interior = null;
            foreach (Transform c in topBone)
                if (c.name.StartsWith(InteriorName) || c.name.StartsWith("SF_MechCabinInterior")) { interior = c; break; }
            if (interior && interior.name != InteriorName) { record?.Invoke(interior.gameObject); interior.name = InteriorName; }
            if (!interior)
            {
                var go = spawn != null ? spawn(cfg.interiorPrefab, topBone) : Object.Instantiate(cfg.interiorPrefab, topBone, false);
                go.name = InteriorName;
                interior = go.transform;
                interior.localPosition = cfg.interiorLocalPosition;
                interior.localRotation = cfg.interiorLocalRotation;
                interior.localScale = Vector3.one;
            }

            // interior renderers ride along with the mech's LOD0 + LOD1 so they cull together
            var lods = lodGroup.GetLODs();
            var extra = interior.GetComponentsInChildren<Renderer>(true);
            bool changed = false;
            for (int i = 0; i < lods.Length && i < 2; i++)
            {
                var list = new List<Renderer>(lods[i].renderers);
                foreach (var r in extra) if (!list.Contains(r)) { list.Add(r); changed = true; }
                lods[i].renderers = list.ToArray();
            }
            if (changed)
            {
                record?.Invoke(lodGroup);
                lodGroup.SetLODs(lods);
            }
            return true;
        }
    }
}
