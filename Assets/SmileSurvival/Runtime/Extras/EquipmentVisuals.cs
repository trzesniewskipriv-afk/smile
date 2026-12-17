using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SmileSurvival
{
    /// <summary>
    /// Shows worn / carried items on Alex (ported from Devion's VisibleItem + EquipmentHandler):
    /// an item's visualPrefab is attached to its bone while equipped, or an object already on the character
    /// (visualChild, e.g. the backpack) is shown only while that item is worn. Rarity tints the model's emission a little.
    /// </summary>
    [RequireComponent(typeof(PlayerInventory))]
    public class EquipmentVisuals : MonoBehaviour
    {
        PlayerInventory inv; Animator anim;
        readonly Dictionary<EquipSlot, (ItemStack stack, GameObject go)> shown = new Dictionary<EquipSlot, (ItemStack, GameObject)>();
        readonly HashSet<string> managedChildren = new HashSet<string>();

        void Start()
        {
            inv = GetComponent<PlayerInventory>();
            anim = GetComponentInChildren<Animator>();
            // every visualChild named in the database is hidden unless its item is worn
            if (ItemDatabase.Instance) foreach (var d in ItemDatabase.Instance.items) if (!string.IsNullOrEmpty(d.visualChild)) managedChildren.Add(d.visualChild);
            inv.Changed += Refresh;
            Refresh();
        }

        void OnDestroy() { if (inv) inv.Changed -= Refresh; }

        Transform Find(string n) => GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);

        public void Refresh()
        {
            if (inv == null) return;
            var wanted = new HashSet<string>();
            foreach (var kv in inv.equipped) if (kv.Value?.Def != null && !string.IsNullOrEmpty(kv.Value.Def.visualChild)) wanted.Add(kv.Value.Def.visualChild);
            foreach (var n in managedChildren) { var t = Find(n); if (t) t.gameObject.SetActive(wanted.Contains(n)); }

            foreach (var slot in shown.Keys.ToList())
            {
                inv.equipped.TryGetValue(slot, out var now);
                if (now != shown[slot].stack) { if (shown[slot].go) Destroy(shown[slot].go); shown.Remove(slot); }
            }
            foreach (var kv in inv.equipped)
            {
                var s = kv.Value; var d = s?.Def;
                if (d?.visualPrefab == null || shown.ContainsKey(kv.Key)) continue;
                Transform bone = anim && anim.isHuman ? anim.GetBoneTransform(d.attachBone) : null;
                var go = Instantiate(d.visualPrefab, bone ? bone : transform);
                go.name = "Visual_" + d.id;
                go.transform.localPosition = d.attachOffset; go.transform.localRotation = Quaternion.Euler(d.attachEuler);
                foreach (var c in go.GetComponentsInChildren<Collider>()) Destroy(c);
                foreach (var rb in go.GetComponentsInChildren<Rigidbody>()) Destroy(rb);
                if (s.rarity >= Rarity.Rare)
                    foreach (var r in go.GetComponentsInChildren<Renderer>())
                    {
                        var m = r.material; m.EnableKeyword("_EMISSION");
                        m.SetColor("_EmissiveColor", Rarities.Tint(s.rarity) * 0.6f); m.SetColor("_EmissionColor", Rarities.Tint(s.rarity) * 0.6f);
                    }
                shown[kv.Key] = (s, go);
            }
        }
    }
}
