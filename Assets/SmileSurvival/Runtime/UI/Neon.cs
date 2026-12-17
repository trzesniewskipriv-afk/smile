using System.Collections.Generic;
using UnityEngine;

namespace SmileSurvival.UI
{
    /// <summary>
    /// The cyberpunk look: neon cyan / magenta / yellow on deep navy glass, chamfered (cut-corner) panels and thin
    /// light lines instead of the old steampunk frames. All sprites are generated in code - no art to import,
    /// everything tints cleanly. Map() converts the old warm brass/brown colour literals to the neon palette.
    /// </summary>
    public static class Neon
    {
        public static readonly Color Cyan = new Color(0f, 0.94f, 1f);
        public static readonly Color Magenta = new Color(1f, 0.18f, 0.6f);
        public static readonly Color Yellow = new Color(0.99f, 0.93f, 0.18f);
        public static readonly Color Violet = new Color(0.62f, 0.36f, 1f);
        public static readonly Color Ink = new Color(0.015f, 0.02f, 0.05f);
        public static readonly Color Glass = new Color(0.03f, 0.05f, 0.11f, 0.86f);
        public static readonly Color Text = new Color(0.86f, 0.96f, 1f);
        public static readonly Color Mute = new Color(0.47f, 0.58f, 0.72f);

        static Sprite _panel, _panelSym, _outline, _rect, _cell, _glow, _hex;
        static readonly HashSet<Sprite> ours = new HashSet<Sprite>();

        /// <summary>Filled panel, top-left and bottom-right corners cut.</summary>
        public static Sprite Panel => _panel ? _panel : _panel = Make(64, 12, 0, true, false);
        /// <summary>Filled, all four corners cut (buttons, tabs).</summary>
        public static Sprite PanelSym => _panelSym ? _panelSym : _panelSym = Make(64, 9, 0, true, true);
        /// <summary>2 px line along the panel shape.</summary>
        public static Sprite Outline => _outline ? _outline : _outline = Make(64, 12, 1.6f, false, false);
        /// <summary>Plain square (bars, fills).</summary>
        public static Sprite Rect => _rect ? _rect : _rect = Make(8, 0, 0, true, false, 2);
        /// <summary>Inventory grid cell: faint fill + 1 px edge.</summary>
        public static Sprite Cell => _cell ? _cell : _cell = MakeCell();
        /// <summary>Soft radial glow (behind the emote wheel, badges).</summary>
        public static Sprite Glow => _glow ? _glow : _glow = MakeGlow();
        /// <summary>Hexagon badge (level).</summary>
        public static Sprite Hex => _hex ? _hex : _hex = MakeHex();

        public static bool IsOurs(Sprite s) => s != null && ours.Contains(s);

        // ------------------------------------------------------------------ colour mapping
        /// <summary>Warm steampunk colours -> neon equivalents. Saturated "meaning" colours (red, green, blue...) keep their hue.</summary>
        public static Color Map(Color c)
        {
            float a = c.a;
            Color.RGBToHSV(c, out float h, out float s, out float v);
            bool warm = h < 0.17f || h > 0.94f;
            Color o;
            if (s < 0.12f) o = Color.HSVToRGB(0.6f, 0.18f, Mathf.Min(v, 1f), true) * Mathf.Max(1f, v);
            else if (warm && v <= 0.56f) o = Color.HSVToRGB(0.64f, 0.55f, v * 0.62f);                      // brown panels -> deep navy
            else if (warm && s <= 0.66f)
            {
                if (s < 0.27f) o = Text * Mathf.Max(0.6f, v);                                               // parchment -> ice white
                else if (h > 0.02f && h < 0.085f) o = Color.HSVToRGB(0.92f, 0.85f, Mathf.Min(1f, v * 1.1f)); // copper -> magenta
                else o = Color.HSVToRGB(0.51f, 0.95f, Mathf.Min(1f, v * 1.05f)) * Mathf.Max(1f, v);         // brass -> cyan
            }
            else o = Color.HSVToRGB(h, Mathf.Min(1f, s * 1.1f), Mathf.Min(1f, v * 1.12f));                  // semantic: brighter, same hue
            o.a = a;
            return o;
        }

        // ------------------------------------------------------------------ sprite generation
        static Sprite Make(int size, int cut, float line, bool fill, bool sym, int border = -1)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "Neon" };
            var px = new Color32[size * size];
            float S = size, k = 0.70710678f;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float px_ = x + 0.5f, py = y + 0.5f;
                    float d = Mathf.Max(Mathf.Max(-px_, px_ - S), Mathf.Max(-py, py - S));
                    if (cut > 0)
                    {
                        d = Mathf.Max(d, ((py - px_) - (S - cut)) * k);       // top-left
                        d = Mathf.Max(d, ((px_ - py) - (S - cut)) * k);       // bottom-right
                        if (sym)
                        {
                            d = Mathf.Max(d, ((px_ + py) - (2 * S - cut)) * k); // top-right
                            d = Mathf.Max(d, (cut - (px_ + py)) * k);           // bottom-left
                        }
                    }
                    float aIn = Mathf.Clamp01(0.5f - d);
                    float al = fill ? aIn : aIn * Mathf.Clamp01(d + line + 0.5f);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(al * 255));
                }
            tex.SetPixels32(px); tex.Apply(false, true);
            int b = border >= 0 ? border : cut + 4;
            var sp = Sprite.Create(tex, new UnityEngine.Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
            sp.name = "Neon"; ours.Add(sp);
            return sp;
        }

        static Sprite MakeCell()
        {
            int n = 32; var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "NeonCell" };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    bool edge = x == 0 || y == 0 || x == n - 1 || y == n - 1;
                    bool corner = (x < 5 || x > n - 6) && (y < 5 || y > n - 6) && edge;
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(corner ? 255 : edge ? 110 : 40));
                }
            tex.SetPixels32(px); tex.Apply(false, true);
            var sp = Sprite.Create(tex, new UnityEngine.Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(6, 6, 6, 6));
            ours.Add(sp); return sp;
        }

        static Sprite MakeGlow()
        {
            int n = 128; var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "NeonGlow" };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(n / 2f, n / 2f)) / (n / 2f);
                    float a = Mathf.Clamp01(1f - d); a = a * a * (3f - 2f * a);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
            tex.SetPixels32(px); tex.Apply(false, true);
            var sp = Sprite.Create(tex, new UnityEngine.Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            ours.Add(sp); return sp;
        }

        static Sprite MakeHex()
        {
            int n = 96; var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "NeonHex" };
            var px = new Color32[n * n]; float r = n * 0.47f; var c = new Vector2(n / 2f, n / 2f);
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f) - c;
                    // pointy-top hexagon distance
                    p = new Vector2(Mathf.Abs(p.x), Mathf.Abs(p.y));
                    float d = Mathf.Max(p.x * 0.8660254f + p.y * 0.5f, p.y) - r;
                    float fill = Mathf.Clamp01(0.5f - d);
                    float rim = Mathf.Clamp01(0.5f - d) * Mathf.Clamp01(d + 3.5f);
                    byte a = (byte)(Mathf.Max(fill * 0.55f, rim) * 255);
                    px[y * n + x] = new Color32(255, 255, 255, a);
                }
            tex.SetPixels32(px); tex.Apply(false, true);
            var sp = Sprite.Create(tex, new UnityEngine.Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            ours.Add(sp); return sp;
        }
    }
}
