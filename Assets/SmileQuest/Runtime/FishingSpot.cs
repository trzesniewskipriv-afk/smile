using System.Collections;
using SmileSurvival;
using UnityEngine;

namespace SmileQuest
{
    /// <summary>
    /// A spot on a pier or a shore where Alex can fish. Walk up, press the pick-up key ("Fish at Mara's pier"),
    /// cast the line and stay close until something bites. Needs an item with the "fishing" tool tag
    /// (the Fishing Rod) somewhere in the backpack or pockets; every cast wears the rod a little.
    /// Catches: mostly raw fish, sometimes junk (an old boot), sometimes nothing but a wet ego.
    /// Uses the quest talk window, so it shows up as a talkable spot and on the big map.
    /// </summary>
    [RequireComponent(typeof(QuestActor))]
    public sealed class FishingSpot : MonoBehaviour, IQuestTalk
    {
        [SerializeField] private string _spotName = "Fishing spot";
        [SerializeField] private string _toolTag = "fishing";
        [SerializeField] private string _fishItem = "raw_fish";
        [SerializeField] private string _junkItem = "old_boot";
        [SerializeField, Range(0f, 1f)] private float _fishChance = 0.7f;
        [SerializeField, Range(0f, 1f)] private float _junkChance = 0.12f;
        [Tooltip("Seconds until something bites (random between x and y).")]
        [SerializeField] private Vector2 _biteSeconds = new Vector2(3f, 7f);
        [Tooltip("Walk further than this from the spot while waiting and the fish win.")]
        [SerializeField] private float _stayRadius = 4.5f;
        [Tooltip("World height of the water surface, for the bobber.")]
        [SerializeField] private float _waterHeight = 40f;
        [Tooltip("How far out the bobber lands, along this object's forward axis (m).")]
        [SerializeField] private float _castDistance = 6f;
        [SerializeField] private float _xp = 4f;

        private bool _busy;
        private Transform _bobber;

        private static readonly string[] Calm =
        {
            "The water is calm. Somewhere down there, a fish is pretending you don't exist.",
            "Good spot. The planks creak like they know a secret.",
            "Ripples. Either fish, or the lake is thinking.",
        };
        private static readonly string[] NoRod =
        {
            "You'd need a fishing rod. Or very fast hands, and a lot of patience.",
            "Fish don't jump into pockets. You checked. Twice.",
        };
        private static readonly string[] Escaped =
        {
            "A nibble... and gone. The fish says thanks for the snack.",
            "Something tugged, then thought better of it.",
            "The line goes slack. Somewhere, a fish is laughing at you.",
        };

        private void Awake()
        {
            var actor = GetComponent<QuestActor>();
            if (string.IsNullOrEmpty(actor.Id)) actor.Setup("fishing_" + name.ToLowerInvariant().Replace(' ', '_'), _spotName, "Fish at");
        }

        private void OnDisable()
        {
            _busy = false;
            if (_bobber) _bobber.gameObject.SetActive(false);
        }

        public Conversation Talk(QuestActor actor)
        {
            var c = new Conversation { speaker = _spotName };
            if (_busy)
            {
                c.lines.Add(new QuestLine("Your line is already in the water. Patience. The fish are deciding."));
                c.Choice("Keep waiting", null);
                return c;
            }

            var inv = PlayerInventory.Instance;
            if (inv == null || !inv.HasTool(_toolTag))
            {
                c.lines.Add(new QuestLine(Pick(NoRod)));
                c.note = "Needs a Fishing Rod. Craft one in CRAFTING > Tools: 2 sticks, 2 rope, 1 nail and a knife.";
                c.Choice("Leave", null);
                return c;
            }

            c.lines.Add(new QuestLine(Pick(Calm)));
            c.note = "Uses your Fishing Rod. Stay close until something bites.";
            c.Choice("Cast the line", () => { if (isActiveAndEnabled && !_busy) StartCoroutine(Fish()); });
            c.Choice("Not now", null);
            return c;
        }

        private IEnumerator Fish()
        {
            _busy = true;
            var ui = SmileSurvival.UI.SurvivalUI.Instance;
            if (ui) ui.Toast("You cast the line...");
            ShowBobber(true);

            float wait = Random.Range(_biteSeconds.x, _biteSeconds.y);
            var player = QuestManager.Instance ? QuestManager.Instance.Player : null;
            for (float t = 0f; t < wait; t += Time.deltaTime)
            {
                if (player && FlatDistanceSqr(player.position, transform.position) > _stayRadius * _stayRadius)
                {
                    if (ui) ui.Toast("You wandered off. The fish are relieved.");
                    ShowBobber(false);
                    _busy = false;
                    yield break;
                }
                Bob(t, false);
                yield return null;
            }

            // the bite: a quick dip of the bobber
            for (float t = 0f; t < 0.6f; t += Time.deltaTime) { Bob(t, true); yield return null; }
            ShowBobber(false);

            var inv = PlayerInventory.Instance;
            if (inv != null && inv.HasTool(_toolTag))
            {
                float r = Random.value;
                if (r < _fishChance) Give(inv, _fishItem, "Fish on!");
                else if (r < _fishChance + _junkChance) Give(inv, _junkItem, "That's not a fish. That's... a boot.");
                else if (ui) ui.Toast(Pick(Escaped));

                var rod = inv.FindTool(_toolTag);
                if (rod != null && rod.Def != null && rod.Def.maxDurability > 0f)
                {
                    rod.durability = Mathf.Max(0f, rod.durability - 1f);
                    inv.NotifyChanged();
                }
                if (CharacterProgression.Instance) CharacterProgression.Instance.AddSkillXp("Survival", _xp);
            }
            _busy = false;
        }

        private void Give(PlayerInventory inv, string id, string toast)
        {
            var ui = SmileSurvival.UI.SurvivalUI.Instance;
            if (ItemDatabase.Instance == null || ItemDatabase.Instance.Get(id) == null)
            {
                if (ui) ui.Toast("Something wriggled free.");
                return;
            }
            inv.Give(id, 1, true);
            if (ui) { ui.Toast(toast); ui.Pickup(id, 1); }
        }

        // ---------------------------------------------------------------- bobber (a little red float on the water)
        private void ShowBobber(bool on)
        {
            if (on && !_bobber)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = "Bobber";
                Destroy(go.GetComponent<Collider>());
                go.transform.localScale = Vector3.one * 0.12f;
                var block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", new Color(0.95f, 0.15f, 0.1f));
                go.GetComponent<Renderer>().SetPropertyBlock(block);
                _bobber = go.transform;
            }
            if (!_bobber) return;
            _bobber.gameObject.SetActive(on);
            if (on) _bobber.position = BobberHome();
        }

        private void Bob(float t, bool bite)
        {
            if (!_bobber) return;
            Vector3 home = BobberHome();
            float y = bite ? -0.12f * Mathf.Sin(Mathf.Clamp01(t / 0.6f) * Mathf.PI) : 0.02f * Mathf.Sin(t * 2.2f);
            _bobber.position = home + new Vector3(0f, y, 0f);
        }

        private Vector3 BobberHome()
        {
            Vector3 f = transform.forward; f.y = 0f;
            if (f.sqrMagnitude < 0.01f) f = Vector3.forward;
            Vector3 p = transform.position + f.normalized * _castDistance;
            p.y = _waterHeight + 0.03f;
            return p;
        }

        private void OnDestroy()
        {
            if (_bobber) Destroy(_bobber.gameObject);
        }

        private static float FlatDistanceSqr(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return (a - b).sqrMagnitude; }
        private static string Pick(string[] a) => a[Random.Range(0, a.Length)];

        private void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.2f, 0.7f, 1f, 0.8f);
            Gizmos.DrawWireSphere(transform.position, 0.4f);
            Gizmos.DrawLine(transform.position, BobberHome());
        }
    }
}
