// Tools > Smile Mind > Monitor
// A live view into every robot's head: what it's doing, its six needs, whether it sees or hears Alex, and its thought.
// Click a robot to select it (the Scene view then shows its goal, route, sight cone and thought) and to see how it
// scored every action on its last think, who its friends and rivals are, where it is travelling and who it works for.
// The top bar shows the robots' calendar (their own clock: it keeps running while the game clock is frozen at noon),
// the next campfire meeting and how the meeting fires are doing. In Play mode there are test buttons:
//   +1 h / +6 h      skip time on the robots' calendar (grudges fade, the next meeting comes closer)
//   Meet now         hold a campfire meeting right now for 10 minutes, whatever the calendar says
//   Force night      robots behave as if it were night (doesn't touch the real clock)
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace SmileMind.EditorTools
{
    public class SmileMindMonitor : EditorWindow
    {
        static readonly string[] NeedNames = { "Battery", "Rust", "Fear", "Curious", "Lonely", "Trust" };
        static readonly Color[] NeedColors =
        {
            new Color(0.35f, 0.9f, 0.35f), new Color(0.8f, 0.45f, 0.2f), new Color(1f, 0.3f, 0.3f),
            new Color(0.3f, 0.85f, 1f), new Color(0.7f, 0.5f, 1f), new Color(1f, 0.82f, 0.25f)
        };
        static readonly System.Comparison<MindRobot> ByUnit = (a, b) => a.Unit.CompareTo(b.Unit);

        const float RowH = 18f, NameW = 64f, TypeW = 62f, ActionW = 92f, BarW = 44f, SenseW = 34f;

        readonly List<MindRobot> _list = new List<MindRobot>();
        readonly int[] _counts = new int[MindActions.Count];
        readonly StringBuilder _sb = new StringBuilder(256);
        Vector2 _scroll;
        MindRobot _selected;
        bool _editListDirty = true;
        GUIStyle _small, _chip, _wrap;

        [MenuItem("Tools/Smile Mind/Monitor", priority = 20)]
        public static void Open() => GetWindow<SmileMindMonitor>("SmileMind").Show();

        void OnEnable() { _editListDirty = true; EditorApplication.playModeStateChanged += OnPlayMode; }
        void OnDisable() => EditorApplication.playModeStateChanged -= OnPlayMode;
        void OnPlayMode(PlayModeStateChange _) { _editListDirty = true; _selected = null; Repaint(); }
        void OnHierarchyChange() => _editListDirty = true;
        void OnInspectorUpdate() { if (EditorApplication.isPlaying) Repaint(); }   // ~10x a second

        void Collect()
        {
            if (EditorApplication.isPlaying)
            {
                _list.Clear();
                IReadOnlyList<MindRobot> all = MindDirector.Robots;
                for (int i = 0; i < all.Count; i++) if (all[i]) _list.Add(all[i]);
            }
            else if (_editListDirty)
            {
                _editListDirty = false;
                _list.Clear();
                _list.AddRange(FindObjectsByType<MindRobot>(FindObjectsInactive.Include));
            }
            _list.RemoveAll(r => !r);
            _list.Sort(ByUnit);
        }

        void OnGUI()
        {
            if (_small == null)
            {
                _small = new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Clip };
                _chip = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold, clipping = TextClipping.Clip };
                _chip.normal.textColor = Color.black;
                _wrap = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
            }
            Collect();
            bool playing = EditorApplication.isPlaying;

            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label($"{_list.Count} robot mind(s){(playing ? "" : "  (Edit mode: start values)")}", EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(!playing))
                {
                    if (GUILayout.Button("+1 h", EditorStyles.toolbarButton)) MindWorld.DebugSkipHours += 1f;
                    if (GUILayout.Button("+6 h", EditorStyles.toolbarButton)) MindWorld.DebugSkipHours += 6f;
                    if (GUILayout.Button("Meet now", EditorStyles.toolbarButton)) MindGathering.DebugMeetNow(600f);
                    if (GUILayout.Button("End meeting", EditorStyles.toolbarButton)) MindGathering.DebugEndMeeting();
                    MindWorld.DebugForceNight = GUILayout.Toggle(MindWorld.DebugForceNight, "Force night", EditorStyles.toolbarButton);
                }
                if (!playing && GUILayout.Button("Give minds", EditorStyles.toolbarButton))
                {
                    EditorApplication.delayCall += SmileMindSetup.GiveMinds;   // not from inside OnGUI: it saves the scene
                    _editListDirty = true;
                }
            }

            if (_list.Count == 0)
            {
                EditorGUILayout.HelpBox("No robot minds in the open scene. Use Tools > Smile Mind > 1. Give minds to all robots.", MessageType.Info);
                return;
            }

            if (playing)
            {
                DrawWorld();
                DrawSummary();
            }
            DrawHeader();
            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            for (int i = 0; i < _list.Count; i++) DrawRow(_list[i], i);
            EditorGUILayout.EndScrollView();
            if (_selected) DrawDetail(_selected, playing);
        }

        /// <summary>The calendar, the map, the meeting fires and the humans, in two or three lines.</summary>
        void DrawWorld()
        {
            MindWorld w = MindDirector.World;
            MindSettings s = MindDirector.Settings;
            if (w == null) return;
            int hh = Mathf.FloorToInt(w.Hour), mm = Mathf.FloorToInt((w.Hour - hh) * 60f);
            float next = MindGathering.HoursToNext(w, s);
            string meeting = MindGathering.Burning ? "MEETING ON: the fires are lit"
                : MindGathering.Called ? $"meeting tonight, fires lit in {next:0.0} h (robots are setting off)"
                : next >= 0f ? $"next meeting in {next:0.0} game hours ({next / Mathf.Max(0.0001f, w.HoursPerSecond) / 60f:0} min)"
                : "meetings are switched off";
            string map = MindAtlas.Ready ? $"map learned ({MindAtlas.WalkableCells} walkable squares)" : $"learning the map {MindAtlas.Progress * 100f:0}%";
            EditorGUILayout.LabelField($"Robot calendar: day {w.Day}, {hh:00}:{mm:00}   |   {meeting}   |   {map}", EditorStyles.miniBoldLabel);

            _sb.Clear();
            IReadOnlyList<MindSpot> spots = MindSpot.All;
            int fires = 0;
            for (int i = 0; i < spots.Count; i++)
            {
                MindSpot sp = spots[i];
                if (!sp || sp.Kind != MindSpotKind.Gathering) continue;
                fires++;
                if (sp.Expected == 0 && !sp.Lit) continue;
                if (_sb.Length > 0) _sb.Append("   ");
                _sb.Append(ShortName(sp.name)).Append(": ").Append(sp.Seated).Append('/').Append(sp.Expected).Append(sp.Lit ? " lit" : "");
            }
            if (fires == 0) EditorGUILayout.HelpBox("No meeting fires in the scene. Use Tools > Smile Mind > 3. Build the social world.", MessageType.Warning);
            else if (_sb.Length > 0) EditorGUILayout.LabelField("Fires (seated/expected):  " + _sb, _wrap);

            IReadOnlyList<MindHuman> humans = MindHuman.All;
            if (humans.Count > 0)
            {
                _sb.Clear();
                for (int i = 0; i < humans.Count; i++)
                {
                    MindHuman h = humans[i];
                    if (!h) continue;
                    if (_sb.Length > 0) _sb.Append("   ");
                    _sb.Append(h.DisplayName).Append(": ").Append(h.HelperCount).Append(" helper(s), ").Append(h.Deliveries).Append(" delivered");
                }
                EditorGUILayout.LabelField("Humans:  " + _sb, _wrap);
            }
        }

        static string ShortName(string n)
        {
            int cut = n.IndexOf(" (", System.StringComparison.Ordinal);
            if (cut > 0) n = n.Substring(0, cut);
            return n.Replace("Meeting Fire", "Fire").Replace(" - ", " ");
        }

        void DrawSummary()
        {
            System.Array.Clear(_counts, 0, _counts.Length);
            for (int i = 0; i < _list.Count; i++) _counts[(int)_list[i].Action]++;
            Rect r = GUILayoutUtility.GetRect(0f, 16f, GUILayout.ExpandWidth(true));
            float x = r.x;
            for (int a = 0; a < MindActions.Count; a++)
            {
                if (_counts[a] == 0) continue;
                float w = Mathf.Max(70f, r.width * _counts[a] / _list.Count);
                var c = new Rect(x, r.y, w - 2f, r.height);
                EditorGUI.DrawRect(c, MindActions.ColorOf((MindAction)a));
                GUI.Label(c, $"{MindActions.Names[a]} {_counts[a]}", _chip);
                x += w;
                if (x > r.xMax) break;
            }
        }

        void DrawHeader()
        {
            Rect r = GUILayoutUtility.GetRect(0f, RowH, GUILayout.ExpandWidth(true));
            float x = r.x + 4f;
            GUI.Label(new Rect(x, r.y, NameW, RowH), "Robot", EditorStyles.miniBoldLabel); x += NameW;
            GUI.Label(new Rect(x, r.y, TypeW, RowH), "Type", EditorStyles.miniBoldLabel); x += TypeW;
            GUI.Label(new Rect(x, r.y, ActionW, RowH), "Doing", EditorStyles.miniBoldLabel); x += ActionW;
            for (int i = 0; i < NeedNames.Length; i++) { GUI.Label(new Rect(x, r.y, BarW, RowH), NeedNames[i], EditorStyles.miniBoldLabel); x += BarW + 2f; }
            GUI.Label(new Rect(x, r.y, SenseW, RowH), "Alex", EditorStyles.miniBoldLabel); x += SenseW;
            GUI.Label(new Rect(x, r.y, r.xMax - x, RowH), "Thought", EditorStyles.miniBoldLabel);
        }

        void DrawRow(MindRobot m, int index)
        {
            Rect r = GUILayoutUtility.GetRect(0f, RowH, GUILayout.ExpandWidth(true));
            if (m == _selected) EditorGUI.DrawRect(r, new Color(0.25f, 0.45f, 0.8f, 0.35f));
            else if (index % 2 == 1) EditorGUI.DrawRect(r, new Color(0f, 0f, 0f, 0.08f));
            if (Event.current.type == EventType.MouseDown && r.Contains(Event.current.mousePosition))
            {
                _selected = m;
                Selection.activeGameObject = m.gameObject;
                if (Event.current.clickCount == 2 && SceneView.lastActiveSceneView) SceneView.lastActiveSceneView.FrameSelected();
                Event.current.Use();
                Repaint();
            }

            float x = r.x + 4f, y = r.y + 1f, h = RowH - 2f;
            GUI.Label(new Rect(x, r.y, NameW, RowH), m.DisplayName, _small); x += NameW;
            GUI.Label(new Rect(x, r.y, TypeW, RowH), m.Personality.archetype.ToString(), _small); x += TypeW;

            var chip = new Rect(x, y, ActionW - 4f, h);
            EditorGUI.DrawRect(chip, MindActions.ColorOf(m.Action));
            GUI.Label(chip, MindActions.Names[(int)m.Action], _chip); x += ActionW;

            MindNeeds n = m.Needs;
            Bar(new Rect(x, y + 3f, BarW, h - 6f), n.battery, n.battery < 0.2f ? new Color(1f, 0.25f, 0.2f) : NeedColors[0]); x += BarW + 2f;
            Bar(new Rect(x, y + 3f, BarW, h - 6f), n.rust, NeedColors[1]); x += BarW + 2f;
            Bar(new Rect(x, y + 3f, BarW, h - 6f), n.fear, NeedColors[2]); x += BarW + 2f;
            Bar(new Rect(x, y + 3f, BarW, h - 6f), n.curiosity, NeedColors[3]); x += BarW + 2f;
            Bar(new Rect(x, y + 3f, BarW, h - 6f), n.loneliness, NeedColors[4]); x += BarW + 2f;
            Bar(new Rect(x, y + 3f, BarW, h - 6f), n.trust, NeedColors[5]); x += BarW + 2f;

            string sense = m.SeesAlex ? (m.HearsAlex ? "S+H" : "S") : m.HearsAlex ? "H" : "";
            GUI.Label(new Rect(x, r.y, SenseW, RowH), sense, _small); x += SenseW;
            // a line said out loud in the last 6 s beats the private thought
            string thought = !EditorApplication.isPlaying ? m.name
                : Time.time - m.LastLineTime < 6f ? "\"" + m.LastLine + "\"" : m.Thought;
            GUI.Label(new Rect(x, r.y, r.xMax - x, RowH), thought, _small);
        }

        void DrawDetail(MindRobot m, bool playing)
        {
            EditorGUILayout.Space(4f);
            MindPersonality p = m.Personality;
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                string kind = (m.StaysHome ? "   |   stays at home" : "") + (playing && m.HelperType ? "   |   helper type" : "");
                EditorGUILayout.LabelField($"{m.DisplayName}  ({m.name}){kind}", EditorStyles.boldLabel);
                EditorGUILayout.LabelField($"{p.archetype}:  bravery {p.bravery:0.00}   sociability {p.sociability:0.00}   curiosity {p.curiosity:0.00}   loyalty {p.loyalty:0.00}", EditorStyles.miniLabel);
                if (!playing) return;
                string alex = float.IsInfinity(m.AlexDistance) ? "no Alex" : $"Alex {m.AlexDistance:0} m{(m.SeesAlex ? ", seen" : "")}{(m.HearsAlex ? ", heard" : "")}";
                EditorGUILayout.LabelField($"{MindActions.Names[(int)m.Action]} for {m.ActionAge:0} s   |   {alex}{(m.HasThreat ? "   |   PREDATOR!" : "")}{(m.Charging ? "   |   charging" : "")}", EditorStyles.miniLabel);

                // its social life
                IReadOnlyList<MindRobot> robots = MindDirector.Robots;
                _sb.Clear();
                AppendTies(m, robots, true);
                EditorGUILayout.LabelField("Friends:  " + (_sb.Length > 0 ? _sb.ToString() : "none yet"), _wrap);
                _sb.Clear();
                AppendTies(m, robots, false);
                EditorGUILayout.LabelField("Rivals:  " + (_sb.Length > 0 ? _sb.ToString() : "none"), _wrap);
                _sb.Clear();
                if (m.HasTrip)
                {
                    Vector3 to = m.TripGoal - m.transform.position; to.y = 0f;
                    _sb.Append(m.TripFriend ? "travelling to " + m.TripFriend.DisplayName : "travelling").Append($" ({to.magnitude:0} m to go)");
                }
                else _sb.Append($"wanderlust {m.Wanderlust * 100f:0}%");
                if (m.Boss) _sb.Append("   |   works for ").Append(m.Boss.DisplayName);
                if (m.GatherSite) _sb.Append("   |   meeting fire: ").Append(ShortName(m.GatherSite.name)).Append(m.Seated ? " (seated)" : "");
                if (m.Detouring) _sb.Append("   |   walking round an obstacle");
                else if (m.PlanningDetour) _sb.Append("   |   stuck: working out a way round");
                if (m.LastChatUnit > 0 && m.LastChatAge < 900f) _sb.Append($"   |   last chat: {m.LastChat} with Unit {m.LastChatUnit}, {m.LastChatAge:0} s ago");
                EditorGUILayout.LabelField(_sb.ToString(), _wrap);

                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField($"Voice {MindSpeech.VoiceOf(m) + 1}, pitch {MindSpeech.PitchOf(m):0.00}   |   talked to {m.TalkCount}x   |   last said: {(m.LastLine.Length > 0 ? m.LastLine : "-")}", EditorStyles.miniLabel);
                    if (GUILayout.Button("Say something", EditorStyles.miniButton, GUILayout.Width(100f))) MindTalk.DebugSay(m);
                }
                EditorGUILayout.LabelField("Scores on the last think (the longest bar wins, the current action gets a small stay-put bonus):", EditorStyles.miniLabel);
                IReadOnlyList<float> scores = m.Scores;
                float max = 0.01f;
                for (int i = 0; i < MindActions.ScoredCount; i++) max = Mathf.Max(max, scores[i]);
                for (int i = 0; i < MindActions.ScoredCount; i++)
                {
                    Rect r = GUILayoutUtility.GetRect(0f, 14f, GUILayout.ExpandWidth(true));
                    bool chosen = i == (int)m.Action;
                    GUI.Label(new Rect(r.x, r.y, 90f, r.height), MindActions.Names[i], chosen ? EditorStyles.miniBoldLabel : EditorStyles.miniLabel);
                    var bar = new Rect(r.x + 92f, r.y + 2f, Mathf.Max(0f, r.width - 140f), r.height - 4f);
                    Bar(bar, Mathf.Max(0f, scores[i]) / max, chosen ? MindActions.ColorOf((MindAction)i) : new Color(0.55f, 0.55f, 0.55f));
                    GUI.Label(new Rect(bar.xMax + 4f, r.y, 44f, r.height), scores[i].ToString("0.00"), EditorStyles.miniLabel);
                }
            }
        }

        /// <summary>"Unit 9 (+62), Unit 30 (+45)": this robot's friends (or rivals), strongest first, at most six.</summary>
        void AppendTies(MindRobot m, IReadOnlyList<MindRobot> robots, bool friends)
        {
            int shown = 0, last = friends ? 101 : -101;
            while (shown < 6)
            {
                MindRobot pick = null;
                int best = friends ? MindSocial.FriendAt - 1 : MindSocial.RivalAt + 1;
                for (int i = 0; i < robots.Count; i++)
                {
                    MindRobot o = robots[i];
                    if (!o || o == m) continue;
                    int bond = MindSocial.Bond(m.Unit, o.Unit);
                    if (friends ? bond > best && bond < last : bond < best && bond > last) { best = bond; pick = o; }
                }
                if (!pick) break;
                if (shown > 0) _sb.Append(", ");
                _sb.Append(pick.DisplayName).Append(" (").Append(best > 0 ? "+" : "").Append(best).Append(')');
                last = best;
                shown++;
            }
        }

        static void Bar(Rect r, float v, Color c)
        {
            EditorGUI.DrawRect(r, new Color(0f, 0f, 0f, 0.35f));
            r.width *= Mathf.Clamp01(v);
            EditorGUI.DrawRect(r, c);
        }
    }
}
