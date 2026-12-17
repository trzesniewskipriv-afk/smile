using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SmileSurvival.UI
{
    /// <summary>Where a dragged item came from.</summary>
    public class DragInfo
    {
        public ItemStack stack;
        public GridContainer fromGrid;
        public Placed fromPlaced;
        public EquipSlot fromSlot;
        public bool rotated;
        public RectTransform ghost;
        public ItemView view;
    }

    /// <summary>Draws one stack: category-tinted backing, icon, count, charges/durability bar, condition marks.</summary>
    public class ItemView : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public ItemStack stack;
        [System.NonSerialized] public GridContainer grid;   // runtime-only: set by SurvivalUI when the view is built
        [System.NonSerialized] public Placed placed;
        public EquipSlot slot;           // when shown in an equipment slot
        Image back, icon;
        float lastClick;

        /// <summary>Deep, slightly hued glass per category so a grid reads at a glance.</summary>
        public static Color CategoryColor(ItemCategory c) => c switch
        {
            ItemCategory.Food => new Color(0.16f, 0.10f, 0.03f), ItemCategory.Drink => new Color(0.02f, 0.10f, 0.18f),
            ItemCategory.Medical => new Color(0.18f, 0.03f, 0.08f), ItemCategory.Tool => new Color(0.07f, 0.09f, 0.13f),
            ItemCategory.Weapon => new Color(0.16f, 0.04f, 0.10f), ItemCategory.Clothing => new Color(0.08f, 0.06f, 0.18f),
            ItemCategory.Backpack => new Color(0.05f, 0.09f, 0.16f), ItemCategory.Resource => new Color(0.04f, 0.12f, 0.08f),
            ItemCategory.Book => new Color(0.12f, 0.05f, 0.17f), ItemCategory.Placeable => new Color(0.15f, 0.08f, 0.02f),
            _ => new Color(0.06f, 0.07f, 0.1f)
        };
        public static Color CategoryAccent(ItemCategory c) => c switch
        {
            ItemCategory.Food => Pal.Food, ItemCategory.Drink => Pal.Water, ItemCategory.Medical => Pal.Health, ItemCategory.Tool => Neon.Mute,
            ItemCategory.Weapon => Neon.Magenta, ItemCategory.Clothing => Neon.Violet, ItemCategory.Backpack => Neon.Cyan, ItemCategory.Resource => Pal.Good,
            ItemCategory.Book => Pal.Xp, ItemCategory.Placeable => Neon.Yellow, _ => Neon.Mute
        };

        public static ItemView Create(Transform parent, ItemStack s, float cell, bool rotated, bool raycast = true)
        {
            var d = s.Def;
            var r = UIB.Rect(s.id, parent);
            var v = r.gameObject.AddComponent<ItemView>();
            v.stack = s;
            v.back = r.gameObject.AddComponent<Image>();
            v.back.sprite = UISkin.I.rounded; v.back.type = Image.Type.Sliced; v.back.pixelsPerUnitMultiplier = 2.2f;
            v.back.color = (d != null ? CategoryColor(d.category) : Color.gray) * new Color(1, 1, 1, 0.92f);
            bool filtered = d != null && SurvivalUI.CategoryFilter.HasValue && SurvivalUI.CategoryFilter.Value != d.category;
            v.back.raycastTarget = raycast;
            var edgeCol = s.rarity != Rarity.Common ? Rarities.Tint(s.rarity) : (d != null ? CategoryAccent(d.category) : Neon.Mute);
            edgeCol.a = s.rarity != Rarity.Common ? 0.95f : 0.45f;
            var frame = UIB.Img(r, "Frame", UISkin.I.slotFrame, edgeCol, true, 4.5f);
            frame.rectTransform.Stretch(); frame.raycastTarget = false;
            if (s.rarity >= Rarity.Rare) { var glow = UIB.Img(r, "Glow", Neon.Glow, new Color(edgeCol.r, edgeCol.g, edgeCol.b, 0.18f)); glow.rectTransform.Stretch(); glow.raycastTarget = false; glow.transform.SetSiblingIndex(0); }
            v.icon = UIB.Img(r, "Icon", d?.icon, d != null ? d.iconTint : Color.white);
            v.icon.preserveAspect = true; v.icon.raycastTarget = false;
            v.icon.rectTransform.Stretch(5, 5, 5, 5);
            if (rotated) { v.icon.rectTransform.localRotation = Quaternion.Euler(0, 0, 90); }
            if (d != null && d.icon == null)
            {
                var ab = UIB.Text(r, "Abbr", d.displayName, 12, Pal.Parchment, TextAlignmentOptions.Center);
                ab.rectTransform.Stretch(3, 3, 3, 3);
            }
            if (s.count > 1)
            {
                var c = UIB.Text(r, "Count", "x" + s.count, 15, Color.white, TextAlignmentOptions.BottomRight, true);
                c.rectTransform.Stretch(2, 2, 5, 1); c.outlineWidth = 0.25f; c.outlineColor = new Color32(0, 0, 0, 255);
            }
            if (d != null)
            {
                float frac = -1f; Color bc = Pal.Water;
                if (d.maxCharges > 1 || d.refillWith == "water") { frac = (float)s.charges / Mathf.Max(1, d.maxCharges); bc = s.dirtyWater ? Neon.Map(new Color(0.55f, 0.5f, 0.3f)) : Pal.Water; }
                else if (d.maxDurability > 0) { frac = s.durability / d.maxDurability; bc = Color.Lerp(Pal.Bad, Pal.Good, frac); }
                else if (d.spoilHours > 0) { frac = s.Freshness; bc = Color.Lerp(Neon.Map(new Color(0.45f, 0.5f, 0.2f)), Pal.Good, frac); }
                if (frac >= 0f)
                {
                    var bg = UIB.Img(r, "BarBack", null, Neon.Map(new Color(0, 0, 0, 0.6f)));
                    bg.rectTransform.anchorMin = new Vector2(0, 0); bg.rectTransform.anchorMax = new Vector2(0, 1); bg.rectTransform.pivot = new Vector2(0, 0);
                    bg.rectTransform.anchoredPosition = new Vector2(3, 0); bg.rectTransform.offsetMin = new Vector2(3, 4); bg.rectTransform.offsetMax = new Vector2(8, -4);
                    var fb = UIB.Img(bg.transform, "Bar", null, bc); fb.rectTransform.Stretch();
                    fb.rectTransform.anchorMax = new Vector2(1, Mathf.Clamp01(frac));
                    bg.raycastTarget = fb.raycastTarget = false;
                }
                if (s.Spoiled) { var x = UIB.Text(r, "Rot", "ROTTEN", 11, Pal.Bad, TextAlignmentOptions.Top, true); x.rectTransform.Stretch(0, 2, 0, 0); }
                if (s.contents != null && s.contents.items.Count > 0)
                {
                    var bt = UIB.Text(r, "Full", $"{s.contents.UsedCells}/{s.contents.width * s.contents.height}", 11, Pal.Brass, TextAlignmentOptions.TopLeft);
                    bt.rectTransform.Stretch(5, 3, 2, 0);
                }
            }
            if (filtered) { var cg = r.gameObject.AddComponent<CanvasGroup>(); cg.alpha = 0.18f; }
            return v;
        }

        // ------------- input -------------
        public void OnPointerEnter(PointerEventData e) => SurvivalUI.Instance?.ShowTooltip(stack, this);
        public void OnPointerExit(PointerEventData e) => SurvivalUI.Instance?.HideTooltip();

        public void OnPointerClick(PointerEventData e)
        {
            var ui = SurvivalUI.Instance; if (ui == null || ui.Drag != null) return;
            var kb = Keyboard.current;
            if (e.button == PointerEventData.InputButton.Right) { ui.OpenContextMenu(this); return; }
            if (e.button != PointerEventData.InputButton.Left) return;
            ui.Select(stack);
            if (kb != null && kb.leftShiftKey.isPressed) { ui.QuickTransfer(this); return; }
            if (kb != null && kb.leftCtrlKey.isPressed) { PlayerInventory.Instance.Split(stack); return; }
            if (Time.unscaledTime - lastClick < 0.3f) ui.DefaultAction(this);
            lastClick = Time.unscaledTime;
        }

        public void OnBeginDrag(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            SurvivalUI.Instance?.BeginDrag(this, e);
        }
        public void OnDrag(PointerEventData e) => SurvivalUI.Instance?.UpdateDrag(e);
        public void OnEndDrag(PointerEventData e) => SurvivalUI.Instance?.EndDrag(e);
    }

    /// <summary>A container drawn as a grid of cells with its items. Rebuilds itself when the container changes.</summary>
    public class GridView : MonoBehaviour
    {
        [System.NonSerialized] public GridContainer grid;   // runtime-only: set by SurvivalUI when the view is built
        public float cell = 52f;
        RectTransform itemsRoot, preview;
        Image previewImg;
        bool dirty;

        public static GridView Create(Transform parent, GridContainer g, float cell)
        {
            var r = UIB.Rect("Grid " + g.name, parent);
            r.sizeDelta = new Vector2(g.width * cell, g.height * cell);
            r.Size(g.width * cell, g.height * cell);
            var bg = r.gameObject.AddComponent<Image>(); bg.color = Neon.Map(new Color(0, 0, 0, 0.25f));
            var v = r.gameObject.AddComponent<GridView>();
            v.grid = g; v.cell = cell;
            for (int y = 0; y < g.height; y++)
                for (int x = 0; x < g.width; x++)
                {
                    var c = UIB.Img(r, "c", UISkin.I.cell ?? UISkin.I.rounded, Pal.Cell, true, 6f);
                    c.raycastTarget = false;
                    c.rectTransform.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(x * cell + 1, -y * cell - 1), new Vector2(cell - 2, cell - 2));
                }
            v.itemsRoot = UIB.Rect("Items", r).Stretch();
            v.preview = UIB.Rect("Preview", r); v.preview.anchorMin = v.preview.anchorMax = new Vector2(0, 1); v.preview.pivot = new Vector2(0, 1);
            v.previewImg = v.preview.gameObject.AddComponent<Image>(); v.previewImg.raycastTarget = false; v.preview.gameObject.SetActive(false);
            g.Changed += v.MarkDirty;
            v.Refresh();
            return v;
        }

        void OnDestroy() { if (grid != null) grid.Changed -= MarkDirty; }
        void MarkDirty() => dirty = true;
        void LateUpdate() { if (dirty && (SurvivalUI.Instance == null || SurvivalUI.Instance.Drag == null)) { dirty = false; Refresh(); } }

        public void Refresh()
        {
            UIB.Clear(itemsRoot);
            foreach (var p in grid.items.ToList())
            {
                if (p.stack.Def == null) continue;
                var v = ItemView.Create(itemsRoot, p.stack, cell, p.rotated);
                v.grid = grid; v.placed = p;
                var rt = (RectTransform)v.transform;
                rt.Place(new Vector2(0, 1), new Vector2(0, 1), new Vector2(p.x * cell + 2, -p.y * cell - 2), new Vector2(p.W * cell - 4, p.H * cell - 4));
                if (p.rotated)
                {
                    var ic = rt.Find("Icon") as RectTransform;
                    if (ic) { ic.anchorMin = ic.anchorMax = new Vector2(0.5f, 0.5f); ic.sizeDelta = new Vector2(p.H * cell - 14, p.W * cell - 14); ic.anchoredPosition = Vector2.zero; }
                }
            }
        }

        /// <summary>Grid cell under a screen point, for the top-left corner of a w×h item grabbed at its centre.</summary>
        public Vector2Int CellAt(Vector2 screen, int w, int h, Camera cam)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)transform, screen, cam, out var lp);
            var rt = (RectTransform)transform;
            float lx = lp.x + rt.pivot.x * rt.rect.width, ly = (1f - rt.pivot.y) * rt.rect.height - lp.y;
            return new Vector2Int(Mathf.RoundToInt(lx / cell - w * 0.5f), Mathf.RoundToInt(ly / cell - h * 0.5f));
        }

        public void ShowPreview(Vector2Int c, int w, int h, bool ok)
        {
            preview.gameObject.SetActive(true);
            preview.anchoredPosition = new Vector2(c.x * cell, -c.y * cell);
            preview.sizeDelta = new Vector2(w * cell, h * cell);
            previewImg.color = ok ? Neon.Map(new Color(0.4f, 1f, 0.4f, 0.25f)) : Neon.Map(new Color(1f, 0.3f, 0.25f, 0.25f));
        }
        public void HidePreview() { if (preview) preview.gameObject.SetActive(false); }
    }

    /// <summary>A paper-doll equipment slot.</summary>
    public class EquipSlotView : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public EquipSlot slot;
        public Image highlight;
        public void OnPointerEnter(PointerEventData e) { if (SurvivalUI.Instance?.Drag == null) SurvivalUI.Instance?.ShowText(slot.ToString(), "Drag clothing or a backpack here. Worn items add their pockets to your inventory.", (RectTransform)transform); }
        public void OnPointerExit(PointerEventData e) => SurvivalUI.Instance?.HideTooltip();
    }

    /// <summary>Quick-use slot 1-9 (stores a reference; the item stays in the inventory).</summary>
    public class HotbarSlotView : MonoBehaviour, IPointerClickHandler
    {
        public int index;
        public void OnPointerClick(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Right) { PlayerInventory.Instance.hotbar[index] = null; PlayerInventory.Instance.NotifyChanged(); }
            else SurvivalUI.Instance?.UseHotbar(index);
        }
    }
}
