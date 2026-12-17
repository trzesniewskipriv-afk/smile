using System.Linq;
using SmileQuest;
using UnityEditor;
using UnityEngine;

namespace SmileQuest.DevTools
{
    // Dev only: jump Alex to story places while in Play mode.
    // Menu: Tools > Smile Dev > Teleport Alex > ...
    public static class SmileDevTeleport
    {
        [MenuItem("Tools/Smile Dev/Teleport Alex/Farm (Landmark - Farm)")]
        static void ToFarm() => Go("Farm", new Vector3(1726f, 122f, 1172f));

        [MenuItem("Tools/Smile Dev/Teleport Alex/Forge (Blacksmith)")]
        static void ToForge() => Go("Forge", new Vector3(1133f, 133f, 3392f));

        [MenuItem("Tools/Smile Dev/Teleport Alex/Town (Landmark - Town)")]
        static void ToTown() => Go("Town", new Vector3(3775f, 44f, 3020f));

        [MenuItem("Tools/Smile Dev/Teleport Alex/Doc Seb's Lab")]
        static void ToSeb() => Go("Doc Seb's lab", new Vector3(3784f, 44f, 3029f));

        [MenuItem("Tools/Smile Dev/Teleport Alex/Gas Station")]
        static void ToGas() => Go("Gas station", new Vector3(3440f, 44f, 1150f));

        [MenuItem("Tools/Smile Dev/Teleport Alex/Road End (Unit 42)")]
        static void ToRoadEnd() => Go("Road end", new Vector3(8440f, 318f, -4718f));

        static void Go(string label, Vector3 target)
        {
            if (!Application.isPlaying)
            {
                Debug.Log("[DevTeleport] Enter Play mode first.");
                return;
            }

            var qm = QuestManager.Instance;
            var player = qm && qm.Player ? qm.Player.gameObject : GameObject.Find("Alex");
            if (!player)
            {
                Debug.Log("[DevTeleport] No player found.");
                return;
            }

            var cc = player.GetComponent<CharacterController>();
            if (cc) cc.enabled = false;

            // Find ground under the target, ignoring Alex's own colliders.
            float y = target.y;
            var origin = new Vector3(target.x, target.y + 300f, target.z);
            var hits = Physics.RaycastAll(origin, Vector3.down, 600f, ~0, QueryTriggerInteraction.Ignore);
            var ground = hits
                .Where(h => !h.collider.transform.IsChildOf(player.transform))
                .OrderBy(h => h.distance)
                .FirstOrDefault();
            if (ground.collider != null) y = ground.point.y + 0.2f;

            player.transform.position = new Vector3(target.x, y, target.z);
            if (cc) cc.enabled = true;

            Debug.Log("[DevTeleport] Alex moved to " + label + ".");
        }
    }
}
