using System;
using System.Collections.Generic;
using SmileSurvival;
using SmileWildlife;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SmileQuest
{
    public enum QuestStatus { NotStarted, Active, Done }

    /// <summary>A conversation the talk window shows: who speaks, what they say, and the answers Alex can pick.</summary>
    public class Conversation
    {
        public string speaker = "";
        public readonly List<QuestLine> lines = new List<QuestLine>();
        public readonly List<KeyValuePair<string, Action>> choices = new List<KeyValuePair<string, Action>>();
        /// <summary>Shown under the last line in small print (rewards, missing items).</summary>
        public string note = "";
        public Conversation Choice(string label, Action act) { choices.Add(new KeyValuePair<string, Action>(label, act)); return this; }
    }

    /// <summary>
    /// Runs the quests written in the Quest Book: who offers what, which step Alex is on, counting items and kills,
    /// checking arrival at places, paying rewards and rumours, and saving it all with the game.
    /// Created by itself when a level with Alex loads (no scene setup needed).
    /// </summary>
    public sealed class QuestManager : MonoBehaviour
    {
        [Serializable] class QuestRec { public string id; public int status, step, progress; }
        [Serializable] class SaveRec { public List<QuestRec> quests = new List<QuestRec>(); public List<string> rumours = new List<string>(); public string tracked = ""; }

        class State { public QuestStatus status; public int step, progress; }

        public static QuestManager Instance { get; private set; }

        /// <summary>Anything changed (quest started, step done, rewards): redraw the tracker / journal / map.</summary>
        public event Action Changed;
        /// <summary>(text, isBig) for the on-screen announcements.</summary>
        public event Action<string, bool> Announce;

        public QuestBook Book { get; private set; }
        public string Tracked { get; private set; } = "";
        /// <summary>Quest ids whose rumours Alex has heard, oldest first.</summary>
        public IReadOnlyList<string> Rumours => _rumours;

        readonly Dictionary<string, State> _states = new Dictionary<string, State>();
        readonly List<string> _rumours = new List<string>();
        readonly Dictionary<Damageable, System.Action<GameObject>> _watched = new Dictionary<Damageable, System.Action<GameObject>>();
        Transform _player;
        float _tick, _bindTick;
        bool _started;

        // ---------------------------------------------------------------- bootstrap
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Ensure();
        }

        static void OnSceneLoaded(Scene s, LoadSceneMode m) => Ensure();

        static void Ensure()
        {
            if (Instance) return;
            if (!QuestBook.Load()) return;
            if (!FindAnyObjectByType<SmileCharacter.PlayerController>()) return;
            var go = new GameObject("Smile Quests");
            go.AddComponent<QuestManager>();
            go.AddComponent<QuestUI>();
            go.AddComponent<QuestMap>();
        }

        void Awake()
        {
            if (Instance && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            Book = QuestBook.Load();
            SaveSystem.CapturingWorld += OnCapture;
            SaveSystem.AppliedWorld += OnApplied;
        }

        void OnDestroy()
        {
            SaveSystem.CapturingWorld -= OnCapture;
            SaveSystem.AppliedWorld -= OnApplied;
            foreach (var kv in _watched) if (kv.Key) kv.Key.Died -= kv.Value;
            if (Instance == this) Instance = null;
        }

        void Start()
        {
            var pc = FindAnyObjectByType<SmileCharacter.PlayerController>();
            _player = pc ? pc.transform : null;
            BindPeople();
            Changed?.Invoke();
        }

        public Transform Player => _player;

        // ---------------------------------------------------------------- people in the scene
        /// <summary>Gives every person of the Quest Book a QuestActor (found by scene object name).</summary>
        void BindPeople()
        {
            if (Book == null) return;
            foreach (var p in Book.people)
            {
                if (string.IsNullOrEmpty(p.id) || QuestActor.Find(p.id)) continue;
                string objName = string.IsNullOrEmpty(p.sceneObject) ? "NPC_" + char.ToUpperInvariant(p.id[0]) + p.id.Substring(1) : p.sceneObject;
                var go = GameObject.Find(objName);
                if (!go) continue;
                var a = go.GetComponent<QuestActor>();
                if (!a) a = go.AddComponent<QuestActor>();
                a.Setup(p.id, string.IsNullOrEmpty(p.displayName) ? p.id : p.displayName);
            }
        }

        // ---------------------------------------------------------------- queries
        State Get(string id)
        {
            if (!_states.TryGetValue(id, out var s)) { s = new State(); _states[id] = s; }
            return s;
        }

        public QuestStatus Status(string id) => _states.TryGetValue(id, out var s) ? s.status : QuestStatus.NotStarted;
        public int StepIndex(string id) => _states.TryGetValue(id, out var s) ? s.step : 0;
        public int Progress(string id) => _states.TryGetValue(id, out var s) ? s.progress : 0;

        public bool RequirementsMet(QuestDef q)
        {
            foreach (var r in q.requires) if (!string.IsNullOrEmpty(r) && Status(r) != QuestStatus.Done) return false;
            return true;
        }

        public bool Available(QuestDef q) => Status(q.id) == QuestStatus.NotStarted && RequirementsMet(q);

        public IEnumerable<QuestDef> Active()
        {
            if (Book == null) yield break;
            foreach (var q in Book.quests) if (Status(q.id) == QuestStatus.Active) yield return q;
        }

        public IEnumerable<QuestDef> Finished()
        {
            if (Book == null) yield break;
            foreach (var q in Book.quests) if (Status(q.id) == QuestStatus.Done) yield return q;
        }

        public QuestStep CurrentStep(QuestDef q)
        {
            if (q == null || Status(q.id) != QuestStatus.Active) return null;
            int i = StepIndex(q.id);
            return i >= 0 && i < q.steps.Count ? q.steps[i] : null;
        }

        public string PersonName(string id)
        {
            var a = QuestActor.Find(id);
            if (a) return a.DisplayName;
            var p = Book ? Book.Person(id) : null;
            return p != null && !string.IsNullOrEmpty(p.displayName) ? p.displayName : id;
        }

        public static string ItemName(string id)
        {
            var d = ItemDatabase.Instance ? ItemDatabase.Instance.Get(id) : null;
            return d != null ? d.displayName : id;
        }

        /// <summary>What the tracker shows for a step, e.g. "Collect Scrap Metal 3/6".</summary>
        public string StepText(QuestDef q, QuestStep s)
        {
            if (s == null) return "";
            string head = !string.IsNullOrEmpty(s.text) ? s.text : s.kind switch
            {
                StepKind.TalkTo => "Talk to " + PersonName(s.target),
                StepKind.HandIn => "Bring it to " + PersonName(s.target),
                StepKind.Collect => "Collect " + ItemName(s.target),
                StepKind.Kill => "Hunt " + s.target,
                StepKind.GoTo => "Go to " + (string.IsNullOrEmpty(s.target) ? "the marked place" : s.target),
                _ => "",
            };
            if (s.kind == StepKind.Collect || s.kind == StepKind.Kill)
                head += $"  {Mathf.Min(Progress(q.id), s.count)}/{s.count}";
            return head;
        }

        /// <summary>Where the current step of a quest points on the map. False = nowhere in particular (collect, hunt).</summary>
        public bool TargetPosition(QuestDef q, out Vector3 pos, out float radius)
        {
            pos = default; radius = 0f;
            var s = CurrentStep(q);
            if (s == null) return false;
            switch (s.kind)
            {
                case StepKind.TalkTo:
                case StepKind.HandIn:
                {
                    var a = QuestActor.Find(s.target);
                    if (!a) return false;
                    pos = a.Position; radius = 3f;
                    return true;
                }
                case StepKind.GoTo:
                {
                    var l = string.IsNullOrEmpty(s.target) ? null : QuestLocation.Find(s.target);
                    pos = l ? l.transform.position : s.position;
                    radius = l ? l.Radius : s.radius;
                    return true;
                }
            }
            return false;
        }

        /// <summary>For the "!" and "?" above heads and on the map: 2 = has something to hand in / talk about now, 1 = offers a quest, 0 = nothing.</summary>
        public int Mark(QuestActor a)
        {
            if (!a || Book == null) return 0;
            foreach (var q in Active())
            {
                var s = CurrentStep(q);
                if (s != null && (s.kind == StepKind.TalkTo || s.kind == StepKind.HandIn) && Same(s.target, a.Id)) return 2;
            }
            foreach (var q in Book.quests) if (Same(q.giver, a.Id) && Available(q)) return 1;
            return 0;
        }

        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // ---------------------------------------------------------------- changes
        public void Accept(QuestDef q)
        {
            if (q == null || Status(q.id) != QuestStatus.NotStarted) return;
            var s = Get(q.id);
            s.status = QuestStatus.Active; s.step = 0; s.progress = 0;
            Tracked = q.id;
            Announce?.Invoke("NEW QUEST:  " + q.title, true);
            Evaluate(q);
            Changed?.Invoke();
        }

        public void Track(string id) { Tracked = id; Changed?.Invoke(); }

        void Advance(QuestDef q)
        {
            var s = Get(q.id);
            s.step++; s.progress = 0;
            if (s.step >= q.steps.Count) { Complete(q); return; }
            Announce?.Invoke(StepText(q, q.steps[s.step]), false);
            Evaluate(q);
            Changed?.Invoke();
        }

        void Complete(QuestDef q)
        {
            var s = Get(q.id);
            s.status = QuestStatus.Done;
            var inv = PlayerInventory.Instance;
            foreach (var r in q.items)
                if (inv && !string.IsNullOrEmpty(r.item) && ItemDatabase.Instance && ItemDatabase.Instance.Get(r.item) != null)
                    inv.Give(r.item, r.count, true);
            if (q.xp > 0f && CharacterProgression.Instance) CharacterProgression.Instance.AddXp(q.xp);
            Announce?.Invoke("QUEST COMPLETE:  " + q.title, true);
            if (!string.IsNullOrEmpty(q.rumour) && !_rumours.Contains(q.id))
            {
                _rumours.Add(q.id);
                Announce?.Invoke("New rumour in your journal [L]", false);
            }
            if (Tracked == q.id) { Tracked = ""; foreach (var a in Active()) { Tracked = a.id; break; } }
            AutoStart();
            Changed?.Invoke();
        }

        /// <summary>Quests without a giver start by themselves once their requirements are done.</summary>
        void AutoStart()
        {
            if (!_started || Book == null) return;
            foreach (var q in Book.quests)
                if (string.IsNullOrEmpty(q.giver) && Available(q)) Accept(q);
        }

        /// <summary>Checks the current step right now (items in pockets, arrival).</summary>
        void Evaluate(QuestDef q)
        {
            var step = CurrentStep(q);
            if (step == null) return;
            var st = Get(q.id);
            switch (step.kind)
            {
                case StepKind.Collect:
                {
                    var inv = PlayerInventory.Instance;
                    int have = inv ? inv.Count(step.target) : 0;
                    if (have != st.progress) { st.progress = have; Changed?.Invoke(); }
                    if (have >= step.count) Advance(q);
                    break;
                }
                case StepKind.Kill:
                    if (st.progress >= step.count) Advance(q);
                    break;
                case StepKind.GoTo:
                    if (_player && TargetPosition(q, out var p, out var r))
                    {
                        Vector3 d = p - _player.position; d.y = 0f;
                        if (d.sqrMagnitude <= r * r) Advance(q);
                    }
                    break;
            }
        }

        void Update()
        {
            if (Book == null) return;
            // wait until a saved game has been continued / loaded, then start the quests that start by themselves
            if (!_started && (SaveSystem.Instance == null || SaveSystem.Instance.Ready)) { _started = true; AutoStart(); Changed?.Invoke(); }
            _bindTick -= Time.unscaledDeltaTime;
            if (_bindTick <= 0f)
            {
                _bindTick = 2f;
                BindPeople();
                WatchAnimals();
            }
            _tick -= Time.deltaTime;
            if (_tick > 0f) return;
            _tick = 0.25f;
            // copy first: Evaluate can finish a quest and start another
            _scratch.Clear();
            foreach (var q in Active()) _scratch.Add(q);
            for (int i = 0; i < _scratch.Count; i++) Evaluate(_scratch[i]);
        }
        readonly List<QuestDef> _scratch = new List<QuestDef>();

        // ---------------------------------------------------------------- kills
        void WatchAnimals()
        {
            var all = WildAnimal.All;
            for (int i = 0; i < all.Count; i++)
            {
                var w = all[i];
                if (!w) continue;
                var d = w.GetComponent<Damageable>();
                if (!d || _watched.ContainsKey(d)) continue;
                var animal = w;
                System.Action<GameObject> h = killer => OnAnimalDied(animal, killer);
                _watched[d] = h;
                d.Died += h;
            }
            _dead.Clear();
            foreach (var kv in _watched) if (!kv.Key) _dead.Add(kv.Key);
            foreach (var d in _dead) _watched.Remove(d);
        }
        readonly List<Damageable> _dead = new List<Damageable>();

        void OnAnimalDied(WildAnimal animal, GameObject killer)
        {
            if (!animal || killer == null || killer.GetComponentInParent<SmileCharacter.PlayerController>() == null) return;
            ReportKill(animal.displayName);
        }

        /// <summary>Something Alex killed (animals report by themselves; bad robots can call this later).</summary>
        public void ReportKill(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            foreach (var q in Active())
            {
                var s = CurrentStep(q);
                if (s == null || s.kind != StepKind.Kill || string.IsNullOrEmpty(s.target)) continue;
                if (name.IndexOf(s.target, StringComparison.OrdinalIgnoreCase) < 0) continue;
                Get(q.id).progress++;
                Changed?.Invoke();
            }
        }

        // ---------------------------------------------------------------- talking
        /// <summary>What happens when Alex talks to this person. Never null.</summary>
        public Conversation Talk(QuestActor a)
        {
            var c = new Conversation { speaker = a ? a.DisplayName : "?" };
            if (!a || Book == null) { c.lines.Add(new QuestLine("...")); c.Choice("Goodbye", null); return c; }

            // 1) a running quest wants Alex to talk to (or hand things to) this person
            foreach (var q in Active())
            {
                var s = CurrentStep(q);
                if (s == null || !Same(s.target, a.Id)) continue;
                if (s.kind == StepKind.TalkTo)
                {
                    AddLines(c, s.lines, "...");
                    var quest = q;
                    c.Choice("Continue", () => { Advance(quest); QuestUI.Instance?.ShowFinale(quest, a); });
                    return c;
                }
                if (s.kind == StepKind.HandIn)
                {
                    var missing = Missing(q);
                    if (missing.Length == 0)
                    {
                        AddLines(c, s.lines, "Is that for me?");
                        c.note = "Hand over: " + Needed(q);
                        var quest = q;
                        c.Choice("Hand it over", () => { TakeNeeded(quest); Advance(quest); QuestUI.Instance?.ShowFinale(quest, a); });
                        c.Choice("Not yet", null);
                    }
                    else
                    {
                        c.lines.Add(!string.IsNullOrEmpty(q.waiting.text) ? q.waiting : new QuestLine("You haven't got it all yet."));
                        c.note = "Still missing: " + missing;
                        c.Choice("I'll be back", null);
                    }
                    return c;
                }
            }

            // 1b) things that write their own talk window (fishing spots, terminals...)
            var custom = a.GetComponent<IQuestTalk>();
            if (custom != null)
            {
                var cc = custom.Talk(a);
                if (cc != null) return cc;
            }

            // 2) a new quest
            foreach (var q in Book.quests)
            {
                if (!Same(q.giver, a.Id) || !Available(q)) continue;
                AddLines(c, q.offer, q.description);
                c.note = "Quest: " + q.title;
                var quest = q;
                c.Choice("I'll do it", () => Accept(quest));
                c.Choice("Not now", null);
                return c;
            }

            // 3) a quest of theirs that is still running
            foreach (var q in Active())
            {
                if (!Same(q.giver, a.Id)) continue;
                c.lines.Add(!string.IsNullOrEmpty(q.waiting.text) ? q.waiting : new QuestLine("Any luck?"));
                c.note = StepText(q, CurrentStep(q));
                c.Choice("Goodbye", null);
                return c;
            }

            // 4) small talk
            var p = Book.Person(a.Id);
            if (p != null && p.greetings.Count > 0) c.lines.Add(p.greetings[UnityEngine.Random.Range(0, p.greetings.Count)]);
            else c.lines.Add(new QuestLine("Nice day for it. Whatever \"it\" is."));
            c.Choice("Goodbye", null);
            return c;
        }

        /// <summary>What the quest-giver says at the end, plus the reward summary.</summary>
        public Conversation Finale(QuestDef q, QuestActor a)
        {
            if (Status(q.id) != QuestStatus.Done) return null;
            var c = new Conversation { speaker = a ? a.DisplayName : PersonName(q.giver) };
            AddLines(c, q.complete, "Thanks. I mean it.");
            if (!string.IsNullOrEmpty(q.rumour)) c.lines.Add(new QuestLine(q.rumour));
            var sb = new System.Text.StringBuilder();
            foreach (var r in q.items) { if (sb.Length > 0) sb.Append(", "); sb.Append(r.count).Append(' ').Append(ItemName(r.item)); }
            if (q.xp > 0f) { if (sb.Length > 0) sb.Append(", "); sb.Append(q.xp.ToString("0")).Append(" XP"); }
            if (!string.IsNullOrEmpty(q.rumour)) { if (sb.Length > 0) sb.Append(", "); sb.Append("a rumour"); }
            c.note = sb.Length > 0 ? "Reward: " + sb : "";
            c.Choice("Goodbye", null);
            return c;
        }

        static void AddLines(Conversation c, List<QuestLine> lines, string fallback)
        {
            foreach (var l in lines) if (l != null && !string.IsNullOrEmpty(l.text)) c.lines.Add(l);
            if (c.lines.Count == 0) c.lines.Add(new QuestLine(string.IsNullOrEmpty(fallback) ? "..." : fallback));
        }

        /// <summary>The Collect steps before the current HandIn step: what must be handed over.</summary>
        IEnumerable<QuestStep> NeededSteps(QuestDef q)
        {
            int cur = StepIndex(q.id);
            for (int i = cur - 1; i >= 0; i--)
            {
                var s = q.steps[i];
                if (s.kind == StepKind.HandIn) yield break;
                if (s.kind == StepKind.Collect) yield return s;
            }
        }

        string Needed(QuestDef q)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var s in NeededSteps(q)) { if (sb.Length > 0) sb.Append(", "); sb.Append(s.count).Append(' ').Append(ItemName(s.target)); }
            return sb.ToString();
        }

        string Missing(QuestDef q)
        {
            var inv = PlayerInventory.Instance;
            var sb = new System.Text.StringBuilder();
            foreach (var s in NeededSteps(q))
            {
                int have = inv ? inv.Count(s.target) : 0;
                if (have >= s.count) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(s.count - have).Append(' ').Append(ItemName(s.target));
            }
            return sb.ToString();
        }

        void TakeNeeded(QuestDef q)
        {
            var inv = PlayerInventory.Instance;
            if (!inv) return;
            foreach (var s in NeededSteps(q)) inv.Consume(s.target, s.count);
        }

        // ---------------------------------------------------------------- save / load
        void OnCapture(SaveData d)
        {
            var rec = new SaveRec { tracked = Tracked };
            foreach (var kv in _states) rec.quests.Add(new QuestRec { id = kv.Key, status = (int)kv.Value.status, step = kv.Value.step, progress = kv.Value.progress });
            rec.rumours.AddRange(_rumours);
            d.quests = JsonUtility.ToJson(rec);
        }

        void OnApplied(SaveData d)
        {
            _states.Clear(); _rumours.Clear(); Tracked = "";
            if (d != null && !string.IsNullOrEmpty(d.quests))
            {
                var rec = JsonUtility.FromJson<SaveRec>(d.quests);
                if (rec != null)
                {
                    foreach (var r in rec.quests) _states[r.id] = new State { status = (QuestStatus)r.status, step = r.step, progress = r.progress };
                    _rumours.AddRange(rec.rumours);
                    Tracked = rec.tracked ?? "";
                }
            }
            if (_started) AutoStart();
            Changed?.Invoke();
        }
    }
}
