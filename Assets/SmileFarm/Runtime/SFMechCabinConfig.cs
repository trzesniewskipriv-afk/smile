using UnityEngine;

namespace SmileFarm
{
    /// <summary>
    /// What a glass cockpit needs: the ISO mech's top mesh split into metal + glass sub-meshes (LOD0 and LOD1),
    /// the glass material and the cabin interior prefab, plus where the interior sits on the Top_M bone.
    /// Lives in SmileFarm/Resources so <see cref="SFMechCabin"/> can find it at runtime. Built by
    /// Smile > Mech Cabins > Glass cockpit on all mechs.
    /// </summary>
    public class SFMechCabinConfig : ScriptableObject
    {
        [Header("Split top meshes (sub-mesh 0 = metal, 1 = glass)")]
        public Mesh topLod0Glass;
        public Mesh topLod1Glass;

        [Header("Materials / interior")]
        public Material glass;
        public GameObject interiorPrefab;

        [Header("Interior pose on the Top_M bone (local)")]
        public Vector3 interiorLocalPosition;
        public Quaternion interiorLocalRotation = Quaternion.identity;

        [Header("Alex's drivable mech (walker on land, octopus submarine in water)")]
        [Tooltip("Name of the mech Alex can pilot (the farm builder re-creates it, so it is found by name).")]
        public string pilotMechName = "ParkedMech";
        public RuntimeAnimatorController drivingController;
    }
}
