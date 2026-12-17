using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace SmileCharacter
{
    /// <summary>Builds the on-screen loot buttons and a message line at runtime (uGUI).</summary>
    public class LootHUD : MonoBehaviour
    {
        public LootActions actions;
        public System.Action onInventoryButton;   // set by the inventory bridge

        Text message;
        float messageUntil;
        // labels follow the rebindable keys (Esc menu > Settings > Controls)
        static readonly string[] Names = { "Pick up", "Search", "Open", "Gather", "Drink", "Eat" };
        static readonly string[] ActionIds = { "pickup", "search", "open", "gather", "drink", "eat" };
        readonly Text[] buttonTexts = new Text[7];
        Text helpText;
        float labelTimer;

        void Start()
        {
            if (actions == null) actions = FindAnyObjectByType<LootActions>();
            EnsureEventSystem();

            var canvasGo = new GameObject("LootHUD Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 0.5f;

            var bar = new GameObject("Buttons", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            bar.transform.SetParent(canvasGo.transform, false);
            var rt = (RectTransform)bar.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = new Vector2(0, 24);
            rt.sizeDelta = new Vector2(1150, 56);
            var hl = bar.GetComponent<HorizontalLayoutGroup>();
            hl.spacing = 8; hl.childForceExpandWidth = true; hl.childForceExpandHeight = true;

            for (int i = 0; i < Names.Length; i++)
            {
                int idx = i;
                buttonTexts[i] = MakeButton(bar.transform, Names[i], () => actions.PerformIndex(idx));
            }
            buttonTexts[6] = MakeButton(bar.transform, "Inventory", () => onInventoryButton?.Invoke());

            var msgGo = new GameObject("Message", typeof(RectTransform), typeof(Text));
            msgGo.transform.SetParent(canvasGo.transform, false);
            var mrt = (RectTransform)msgGo.transform;
            mrt.anchorMin = mrt.anchorMax = new Vector2(0.5f, 0f);
            mrt.pivot = new Vector2(0.5f, 0f);
            mrt.anchoredPosition = new Vector2(0, 96);
            mrt.sizeDelta = new Vector2(900, 40);
            message = msgGo.GetComponent<Text>();
            message.font = DefaultFont();
            message.fontSize = 28;
            message.alignment = TextAnchor.MiddleCenter;
            message.color = Color.white;
            var outline = msgGo.AddComponent<Outline>();
            outline.effectColor = new Color(0, 0, 0, 0.8f);

            var help = new GameObject("Help", typeof(RectTransform), typeof(Text));
            help.transform.SetParent(canvasGo.transform, false);
            var hrt = (RectTransform)help.transform;
            hrt.anchorMin = hrt.anchorMax = new Vector2(0f, 1f);
            hrt.pivot = new Vector2(0f, 1f);
            hrt.anchoredPosition = new Vector2(16, -12);
            hrt.sizeDelta = new Vector2(700, 60);
            var ht = help.GetComponent<Text>();
            ht.font = DefaultFont(); ht.fontSize = 18; ht.color = new Color(1, 1, 1, 0.85f);
            helpText = ht;
            RefreshLabels();
            help.AddComponent<Outline>().effectColor = new Color(0, 0, 0, 0.7f);

            LootActions.Message += Show;
        }

        void OnDestroy() => LootActions.Message -= Show;

        void Show(string text)
        {
            if (message == null) return;
            message.text = text;
            messageUntil = Time.time + 2.5f;
        }

        void Update()
        {
            if (message != null && message.text.Length > 0 && Time.time > messageUntil) message.text = "";
            labelTimer -= Time.unscaledDeltaTime;
            if (labelTimer <= 0f) { labelTimer = 1f; RefreshLabels(); }
        }

        void RefreshLabels()
        {
            string K(string id) => SmileSurvival.Options.SmileInput.Name(SmileSurvival.Options.SmileInput.GetCode(id, 0));
            for (int i = 0; i < Names.Length; i++) if (buttonTexts[i]) buttonTexts[i].text = $"{Names[i]} [{K(ActionIds[i])}]";
            if (buttonTexts[6]) buttonTexts[6].text = $"Inventory [{K("inventory")}]";
            if (helpText)
                helpText.text = $"{K("move_forward")}{K("move_left")}{K("move_back")}{K("move_right")} move · {K("sprint")} sprint · {K("walk_hold")}/{K("walk_toggle")} walk · " +
                                $"{K("jump")} jump · {K("crouch")} crouch · {K("free_look")} orbit · Wheel zoom · Esc menu";
        }

        public static Font DefaultFont() => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        static Text MakeButton(Transform parent, string label, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = new Color(0.03f, 0.06f, 0.14f, 0.82f); go.GetComponent<Image>().sprite = SmileSurvival.UI.Neon.PanelSym; go.GetComponent<Image>().type = Image.Type.Sliced; go.GetComponent<Image>().pixelsPerUnitMultiplier = 1.6f;
            var b = go.GetComponent<Button>();
            var colors = b.colors;
            colors.highlightedColor = new Color(0.4f, 1.6f, 2.2f, 1f);
            colors.pressedColor = new Color(1.6f, 0.4f, 1.2f, 1f);
            b.colors = colors;
            b.onClick.AddListener(onClick);
            // keep keyboard focus off the button so Space/Enter don't re-click it
            b.navigation = new Navigation { mode = Navigation.Mode.None };

            var t = new GameObject("Text", typeof(RectTransform), typeof(Text));
            t.transform.SetParent(go.transform, false);
            var trt = (RectTransform)t.transform;
            trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = trt.offsetMax = Vector2.zero;
            var text = t.GetComponent<Text>();
            text.font = DefaultFont(); text.fontSize = 20; text.alignment = TextAnchor.MiddleCenter; text.color = SmileSurvival.UI.Neon.Cyan;
            text.text = label;
            return text;
        }

        public static void EnsureEventSystem()
        {
            if (EventSystem.current != null || FindAnyObjectByType<EventSystem>() != null) return;
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        }
    }
}
