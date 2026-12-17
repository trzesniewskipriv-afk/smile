using System.Collections.Generic;
using SmileCharacter;
using SmileSurvival;
using SmileSurvival.UI;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SmileMind
{
    /// <summary>
    /// Robot talking, out loud. The robots have real (robotic) voices: every line comes out of the speaker on the
    /// robot itself, so Alex hears who is talking and from where. No speech bubbles.
    ///  - Alex walks up to a robot and presses the talk key (Q by default): the robot stops, faces him and answers with a
    ///    line picked by <see cref="MindVoice"/>. Talking scratches its loneliness and earns a little trust; pestering it
    ///    does the opposite. A helper robot that trusts him has a small present now and then.
    ///  - Barks and news: a robot near Alex says what it is up to ("Wolf! Nope!", "I'm off to the diner.").
    ///  - Chats: two robots that meet (or sit at the campfire meeting) talk to each other, one after the other:
    ///    friends are nice, rivals trade insults, and sometimes they make up.
    /// Only robots within earshot of Alex speak; the rest of the map stays silent and costs nothing.
    /// On screen there is only the small "[Q] Talk" prompt and, if switched on in the settings, one subtitle line at the
    /// bottom. Added to the SmileMind Director automatically.
    /// </summary>
    [DefaultExecutionOrder(60)]
    public class MindTalk : MonoBehaviour
    {
        const int MaxVoices = 6;          // robots speaking at the same time
        const float PartGap = 0.04f;      // lead time when a piece of a sentence is scheduled (s)
        const float NoiseVolume = 0.5f;   // beeps and jingles, next to the voice

        sealed class Utter
        {
            public MindRobot Robot;
            public AudioSource Source;
            public readonly MindSpeech.Part[] Parts = new MindSpeech.Part[MindSpeech.MaxParts];
            public int Count, Index;
            public double PartEnd;        // AudioSettings.dspTime when the piece that is playing ends
            public float Pitch, End, NextBlip;
            public bool Blips;            // no recording: beep instead
        }

        struct Pending
        {
            public MindRobot Speaker;
            public MindLine Line;
            public MindMood Mood;
            public float At;
        }

        // presents a helper robot may hand over (item id, how many)
        static readonly string[] GiftIds = { "scrap_metal", "nails", "firewood", "stick", "rope", "flint", "stone", "dry_grass" };
        static readonly int[] GiftCounts = { 2, 4, 2, 3, 1, 1, 2, 3 };

        static MindTalk s_instance;

        readonly Utter[] _utters = new Utter[MaxVoices];
        readonly List<Pending> _pending = new List<Pending>(8);
        Canvas _canvas;
        RectTransform _canvasRect, _promptRoot;
        TextMeshProUGUI _promptText, _subtitle;
        Camera _cam;
        AudioSource _ui;
        MindRobot _target, _lastTarget, _subRobot;
        Key _promptKey = Key.None;
        float _nextCamSearch, _nextBarkAt, _nextChatAt, _nextNewsAt, _nextSpotAt, _nextKeyAt, _subUntil;
        int _storyTurn;
        bool _hintShown;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_instance = null;

        /// <summary>Debug (monitor button): make this robot answer as if Alex had talked to it.</summary>
        public static void DebugSay(MindRobot r)
        {
            if (s_instance && r) s_instance.TalkTo(r, Time.time, MindDirector.Settings, MindDirector.World);
        }

        void Awake()
        {
            s_instance = this;
            for (int i = 0; i < MaxVoices; i++) _utters[i] = new Utter();
            MindSpeech.Load();   // the voice files load in the background from here on
        }

        void OnDestroy()
        {
            if (s_instance == this) s_instance = null;
            if (_canvas) Destroy(_canvas.gameObject);
        }

        void OnEnable()
        {
            MindRobot.ActionStarted += OnActionStarted;
            MindRobot.Rebooted += OnRebooted;
            MindRobot.SpottedAlex += OnSpottedAlex;
            MindRobot.News += OnNews;
            MindSocial.Chatted += OnChatted;
            MindGathering.StoryTold += OnStory;
        }

        void OnDisable()
        {
            MindRobot.ActionStarted -= OnActionStarted;
            MindRobot.Rebooted -= OnRebooted;
            MindRobot.SpottedAlex -= OnSpottedAlex;
            MindRobot.News -= OnNews;
            MindSocial.Chatted -= OnChatted;
            MindGathering.StoryTold -= OnStory;
            if (_canvas) _canvas.enabled = false;
        }

        // ================================================================ every frame: voices, input
        void Update()
        {
            if (!_canvas) Build();
            MindSettings s = MindDirector.Settings;
            MindWorld w = MindDirector.World;
            float now = Time.time;

            bool uiBusy = (SurvivalUI.Instance && SurvivalUI.Instance.WindowOpen) || EmoteWheel.Open || BuildMode.Active;
            _canvas.enabled = !uiBusy && Time.timeScale > 0f;

            UpdateVoices(now);

            // lines that wait for their turn (the answer in a chat, the first words after a reboot)
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                Pending p = _pending[i];
                if (now < p.At) continue;
                _pending.RemoveAt(i);
                MindRobot r = p.Speaker;
                if (!r || !r.isActiveAndEnabled || r.Action == MindAction.Flee || r.Action == MindAction.PowerDown) continue;
                if (!InEarshot(r, w, s)) continue;
                Say(r, p.Line, p.Mood, now, s, w, false);
            }

            // who would Alex talk to, and did he press the key?
            _target = uiBusy || w == null || !w.HasPlayer ? null : FindTarget(w, s);
            if (_target && _target != _lastTarget) MindVoiceSounds.Prompt(_ui, 0.5f);
            _lastTarget = _target;
            if (!_target) return;
            if (!_hintShown)
            {
                _hintShown = true;
                Hints.Show("smilemind.talk", $"Press {s.TalkKey} near a robot to talk to it. They have opinions.");
            }
            Keyboard kb = Keyboard.current;
            if (kb == null || s.TalkKey == Key.None || now < _nextKeyAt || !kb[s.TalkKey].wasPressedThisFrame || !PlayerFree(w)) return;
            _nextKeyAt = now + 0.35f;
            TalkTo(_target, now, s, w);
        }

        static bool PlayerFree(MindWorld w)
        {
            PlayerController pc = w.Controller;
            return pc && !pc.IsBusy && !pc.InputBlocked && !pc.InputBlockedByRest;
        }

        static bool InEarshot(MindRobot r, MindWorld w, MindSettings s) =>
            w != null && w.HasPlayer && (r.transform.position - w.PlayerPos).sqrMagnitude <= s.BarkRange * s.BarkRange;

        /// <summary>The robot within talk range that Alex is most facing (closest wins a tie).</summary>
        static MindRobot FindTarget(MindWorld w, MindSettings s)
        {
            MindRobot best = null;
            float bestScore = float.PositiveInfinity, range2 = s.TalkRange * s.TalkRange;
            IReadOnlyList<MindRobot> robots = MindDirector.Robots;
            for (int i = 0; i < robots.Count; i++)
            {
                MindRobot r = robots[i];
                if (!r || !r.isActiveAndEnabled) continue;
                Vector3 to = r.transform.position - w.PlayerPos; to.y = 0f;
                float d2 = to.sqrMagnitude;
                if (d2 > range2) continue;
                float d = Mathf.Sqrt(d2);
                float facing = d > 0.01f ? Vector3.Dot(w.PlayerForward, to / d) : 1f;
                float score = d - 2f * facing;
                if (score < bestScore) { bestScore = score; best = r; }
            }
            return best;
        }

        void TalkTo(MindRobot r, float now, MindSettings s, MindWorld w)
        {
            int pester = r.TalkedTo(now, s);
            MindMood mood = MindMoods.ForTalk(r, pester);
            MindLine line;
            if (r.TakeGift(w, s) && GiveGift(r))
            {
                line = MindVoice.Gift(r);
                mood = MindMood.Love;
            }
            else line = MindVoice.ForPlayer(r, pester, w, s);
            Say(r, line, mood, now, s, w, true);
        }

        /// <summary>A present from a helper robot: a few bits and pieces straight into Alex's pockets.</summary>
        static bool GiveGift(MindRobot r)
        {
            PlayerInventory inv = PlayerInventory.Instance;
            if (!inv || ItemDatabase.Instance == null) return false;
            int pick = (r.Unit + r.TalkCount) % GiftIds.Length;
            string id = GiftIds[pick];
            if (ItemDatabase.Instance.Get(id) == null) return false;
            inv.Give(id, GiftCounts[pick], true);
            if (SurvivalUI.Instance) SurvivalUI.Instance.Pickup(id, GiftCounts[pick]);
            return true;
        }

        // ================================================================ what the robots have to say
        void OnActionStarted(MindRobot r, MindAction a)
        {
            MindSettings s = MindDirector.Settings;
            MindWorld w = MindDirector.World;
            float now = Time.time;
            if (!InEarshot(r, w, s)) return;
            if (a == MindAction.PowerDown) MindVoiceSounds.PowerDown(r, NoiseVolume);   // the sad "pewww" plays even without words
            else if (a == MindAction.Flee) MindVoiceSounds.Panic(r, NoiseVolume);
            if (now < _nextBarkAt || now < r.NextLineAt) return;
            float chance = s.BarkChance * (0.5f + r.Personality.sociability);
            if (a == MindAction.Flee || a == MindAction.PowerDown) chance *= 2f;   // drama always gets a line
            if (Random.value > chance) return;
            MindLine line = MindVoice.Bark(r, a);
            if (line.IsEmpty) return;
            MindMood mood = a == MindAction.Flee ? MindMood.Scared : a == MindAction.PowerDown ? MindMood.Sleepy : MindMood.None;
            if (Say(r, line, mood, now, s, w, false)) _nextBarkAt = now + s.BarkCooldown;
        }

        /// <summary>A robot notices Alex: now and then it says so.</summary>
        void OnSpottedAlex(MindRobot r)
        {
            MindWorld w = MindDirector.World;
            MindSettings s = MindDirector.Settings;
            float now = Time.time;
            if (now < _nextSpotAt || now < r.NextLineAt || r.Speaking || !InEarshot(r, w, s)) return;
            if (Random.value > 0.35f + 0.4f * r.Personality.sociability) return;
            MindMood m = r.Needs.trust > 0.65f ? MindMood.Love : r.Needs.trust < 0.25f ? MindMood.Curious : MindMood.Alert;
            if (Say(r, MindVoice.Spotted(r), m, now, s, w, false)) _nextSpotAt = now + 6f;
        }

        void OnRebooted(MindRobot r)
        {
            MindWorld w = MindDirector.World;
            MindSettings s = MindDirector.Settings;
            if (!InEarshot(r, w, s)) return;
            MindVoiceSounds.Reboot(r, NoiseVolume);
            Queue(r, MindVoice.Rebooted(r), MindMood.Sleepy, Time.time + 1.2f);
        }

        /// <summary>Journeys, jobs, the meeting, walking off in a huff: said out loud when Alex is near.</summary>
        void OnNews(MindRobot r, MindNews what, int arg)
        {
            MindWorld w = MindDirector.World;
            MindSettings s = MindDirector.Settings;
            float now = Time.time;
            if (now < _nextNewsAt || r.Speaking || !InEarshot(r, w, s)) return;
            float chance = what == MindNews.Delivery || what == MindNews.GatherLeave ? 0.5f : 0.85f;
            if (Random.value > chance) return;
            MindMood mood = what == MindNews.AvoidRival ? MindMood.Angry
                : what == MindNews.GatherArrive || what == MindNews.TripEnd || what == MindNews.Delivery ? MindMood.Happy : MindMood.None;
            if (Say(r, MindVoice.News(r, what, arg), mood, now, s, w, false)) _nextNewsAt = now + 1.5f;
        }

        /// <summary>Two robots talk: the one who started says its line, the other answers when it has finished.</summary>
        void OnChatted(MindRobot a, MindRobot b, MindChat how, bool campfire)
        {
            MindSettings s = MindDirector.Settings;
            MindWorld w = MindDirector.World;
            float now = Time.time;
            if (!a || !b || a.Speaking || !InEarshot(a, w, s)) return;
            if (!campfire && now < _nextChatAt) return;   // the campfire keeps its own pace
            MindLine open = MindVoice.ChatOpen(a, b, how, out int topic);
            MindMood mood = topic != 0 ? MindMood.Curious : MindMoods.ForChat(how);
            if (!Say(a, open, mood, now, s, w, false)) return;
            _nextChatAt = now + s.BarkCooldown * 2f;
            Queue(b, MindVoice.ChatReply(b, a, how, topic), mood, a.SpeakingUntil + 0.35f);
        }

        /// <summary>A campfire story, and somebody's opinion of it.</summary>
        void OnStory(MindRobot teller, MindRobot listener)
        {
            MindSettings s = MindDirector.Settings;
            MindWorld w = MindDirector.World;
            float now = Time.time;
            if (!teller || teller.Speaking || !InEarshot(teller, w, s)) return;
            if (!Say(teller, MindVoice.Story(teller, _storyTurn++), MindMood.Happy, now, s, w, false)) return;
            if (listener) Queue(listener, MindVoice.StoryReaction(listener), MindMood.Happy, teller.SpeakingUntil + 0.3f);
        }

        void Queue(MindRobot speaker, in MindLine line, MindMood mood, float at)
        {
            if (line.IsEmpty || _pending.Count >= 8) return;
            _pending.Add(new Pending { Speaker = speaker, Line = line, Mood = mood, At = at });
        }

        // ================================================================ the voices
        /// <summary>
        /// The robot says the line out loud. <paramref name="force"/>: Alex asked it directly, so it always answers
        /// (somebody else may get cut off). Returns false when it stays silent (too many robots talking at once).
        /// </summary>
        bool Say(MindRobot r, in MindLine line, MindMood mood, float now, MindSettings s, MindWorld w, bool force)
        {
            if (line.IsEmpty || !r) return false;
            if (s.VoiceVolume <= 0f && !s.Subtitles) return false;   // silent robots

            // its own voice if it is already talking (it interrupts itself), else a free one, else the one nearly done
            Utter u = null;
            for (int i = 0; i < MaxVoices && u == null; i++) if (_utters[i].Robot == r) u = _utters[i];
            for (int i = 0; i < MaxVoices && u == null; i++) if (!_utters[i].Robot) u = _utters[i];
            if (u == null)
            {
                if (!force) return false;
                u = _utters[0];
                for (int i = 1; i < MaxVoices; i++) if (_utters[i].End < u.End) u = _utters[i];
            }
            Stop(u);

            string text = MindVoice.Fill(line, r);
            float pitch = MindSpeech.PitchOf(r);
            if (r.Action == MindAction.PowerDown) pitch *= 0.85f;   // a flat robot mumbles
            float seconds = 0f;
            int count = 0;
            if (s.VoiceVolume > 0f) count = MindSpeech.Build(line, r, u.Parts, out seconds);
            u.Robot = r;
            u.Source = r.Voice;
            u.Pitch = pitch;
            u.Count = count;
            u.Index = 0;
            u.Blips = count == 0;
            if (count > 0)
            {
                seconds = seconds / pitch + (count - 1) * (PartGap + 0.03f);
                StartPart(u);
            }
            else
            {
                seconds = Mathf.Clamp(text.Length * 0.045f, 0.6f, 4f);   // beep-speech (or just the subtitle)
                u.NextBlip = now;
            }
            u.End = now + seconds;
            r.Said(text, now, seconds, now + seconds + s.RobotLineCooldown, mood);

            if (s.Subtitles && _subtitle && w != null && w.HasPlayer
                && (r.transform.position - w.PlayerPos).sqrMagnitude <= s.SubtitleRange * s.SubtitleRange
                && (force || now >= _subUntil || _subRobot == r || !_subRobot))
            {
                _subRobot = r;
                _subUntil = now + seconds + 0.8f;
                _subtitle.text = $"<color=#{ColorUtility.ToHtmlStringRGB(Neon.Cyan)}><b>{r.DisplayName}</b></color>   {text}";
                _subtitle.gameObject.SetActive(true);
            }
            return true;
        }

        /// <summary>Plays the next piece of the sentence on the robot's speaker, timed on the audio clock.</summary>
        static void StartPart(Utter u)
        {
            MindSpeech.Part p = u.Parts[u.Index];
            AudioSource src = u.Source;
            if (!src || !p.Clip) { u.PartEnd = 0.0; return; }
            src.Stop();
            src.clip = p.Clip;
            src.pitch = u.Pitch;
            src.timeSamples = Mathf.Clamp(p.Start, 0, Mathf.Max(0, p.Clip.samples - 1));
            double start = AudioSettings.dspTime + PartGap;
            double length = p.Length / (double)p.Clip.frequency / Mathf.Max(0.1f, u.Pitch);
            src.PlayScheduled(start);
            src.SetScheduledEndTime(start + length);
            u.PartEnd = start + length;
        }

        void UpdateVoices(float now)
        {
            double dsp = AudioSettings.dspTime;
            for (int i = 0; i < MaxVoices; i++)
            {
                Utter u = _utters[i];
                if (!u.Robot) continue;
                if (!u.Robot.isActiveAndEnabled) { Stop(u); continue; }
                if (u.Blips)
                {
                    if (now >= u.End) { u.Robot = null; continue; }
                    if (now >= u.NextBlip && now < u.End - 0.1f && MindDirector.Settings.VoiceVolume > 0f)
                    {
                        u.NextBlip = now + MindVoiceSounds.BlipGap(u.Robot);
                        MindVoiceSounds.Blip(u.Robot, NoiseVolume);
                    }
                    continue;
                }
                if (dsp < u.PartEnd) continue;
                u.Index++;
                if (u.Index < u.Count) StartPart(u);
                else u.Robot = null;
            }
        }

        static void Stop(Utter u)
        {
            if (!u.Robot) return;
            if (!u.Blips && u.Source) u.Source.Stop();
            u.Robot.StoppedSpeaking();
            u.Robot = null;
        }

        // ================================================================ the talk prompt and the subtitle
        void LateUpdate()
        {
            if (!_canvas || !_canvas.enabled) return;
            MindSettings s = MindDirector.Settings;
            float now = Time.time;

            if (_subtitle && _subtitle.gameObject.activeSelf && (now >= _subUntil || !s.Subtitles)) _subtitle.gameObject.SetActive(false);

            if (_cam == null && now >= _nextCamSearch)
            {
                _nextCamSearch = now + 1f;
                _cam = Camera.main;
            }
            // "[Q] Talk" above the robot Alex would talk to (not while that robot is talking)
            if (!_cam || !_target || _target.Speaking)
            {
                if (_promptRoot.gameObject.activeSelf) _promptRoot.gameObject.SetActive(false);
                return;
            }
            if (_promptKey != s.TalkKey)
            {
                _promptKey = s.TalkKey;
                _promptText.text = $"<color=#{ColorUtility.ToHtmlStringRGB(Neon.Cyan)}><b>[{s.TalkKey}]</b></color> Talk";
                Vector2 pref = _promptText.GetPreferredValues(_promptText.text, 300f, 0f);
                _promptRoot.sizeDelta = new Vector2(pref.x + 28f, pref.y + 18f);
            }
            PlacePrompt(_target, s);
        }

        /// <summary>Puts the prompt over the robot's head on screen; hides it behind the camera.</summary>
        void PlacePrompt(MindRobot r, MindSettings s)
        {
            Vector3 head = r.transform.position + Vector3.up * r.TalkHeight;
            Vector3 sp = _cam.WorldToScreenPoint(head);
            float dist = sp.z;
            if (dist <= 0.3f || dist > s.TalkRange + 12f)
            {
                if (_promptRoot.gameObject.activeSelf) _promptRoot.gameObject.SetActive(false);
                return;
            }
            if (!_promptRoot.gameObject.activeSelf) _promptRoot.gameObject.SetActive(true);
            float k = 1f / Mathf.Max(0.01f, _canvas.scaleFactor);
            var pos = new Vector2(sp.x * k, sp.y * k);
            float scale = Mathf.Clamp(14f / dist, 0.55f, 1f);
            Vector2 size = _promptRoot.sizeDelta * scale;
            Vector2 canvas = _canvasRect.rect.size;
            pos.x = Mathf.Clamp(pos.x, size.x * 0.5f + 8f, Mathf.Max(size.x * 0.5f + 8f, canvas.x - size.x * 0.5f - 8f));
            pos.y = Mathf.Clamp(pos.y, 8f, Mathf.Max(8f, canvas.y - size.y - 8f));
            _promptRoot.anchoredPosition = pos;
            _promptRoot.localScale = new Vector3(scale, scale, 1f);
        }

        // ================================================================ building the canvas (once)
        void Build()
        {
            var go = new GameObject("SmileMind Talk Canvas", typeof(Canvas), typeof(CanvasScaler));
            go.transform.SetParent(transform, false);
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 10;   // under the survival UI (20), over the world
            var sc = go.GetComponent<CanvasScaler>();
            sc.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            sc.referenceResolution = new Vector2(1920f, 1080f);
            sc.matchWidthOrHeight = 0.5f;
            _canvasRect = (RectTransform)go.transform;
            _ui = go.AddComponent<AudioSource>();   // 2D source for the prompt blip (on the canvas: the options menu files it under UI sounds)
            _ui.playOnAwake = false;
            _ui.spatialBlend = 0f;

            // the talk prompt
            _promptRoot = UIB.Rect("Talk Prompt", _canvasRect);
            _promptRoot.anchorMin = _promptRoot.anchorMax = Vector2.zero;
            _promptRoot.pivot = new Vector2(0.5f, 0f);
            var group = _promptRoot.gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            Image bg = UIB.Img(_promptRoot, "Panel", Neon.Panel, Neon.Glass, true);
            bg.rectTransform.Stretch();
            bg.raycastTarget = false;
            Image edge = UIB.Img(_promptRoot, "Edge", Neon.Outline, Neon.Cyan, true);
            edge.rectTransform.Stretch();
            edge.raycastTarget = false;
            edge.color = new Color(Neon.Cyan.r, Neon.Cyan.g, Neon.Cyan.b, 0.7f);
            _promptText = UIB.Text(_promptRoot, "Text", "", 17f, Neon.Text, TextAlignmentOptions.Center);
            _promptText.rectTransform.Stretch(14f, 9f, 14f, 9f);
            _promptText.overflowMode = TextOverflowModes.Overflow;
            _promptText.richText = true;
            _promptText.raycastTarget = false;
            _promptRoot.gameObject.SetActive(false);

            // one subtitle line at the bottom (only shown when switched on in the settings)
            _subtitle = UIB.Text(_canvasRect, "Subtitle", "", 22f, Neon.Text, TextAlignmentOptions.Bottom);
            _subtitle.rectTransform.Place(new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 150f), new Vector2(1100f, 80f));
            _subtitle.richText = true;
            _subtitle.raycastTarget = false;
            _subtitle.textWrappingMode = TextWrappingModes.Normal;
            _subtitle.overflowMode = TextOverflowModes.Overflow;
            _subtitle.gameObject.SetActive(false);
        }
    }
}
