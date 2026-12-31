using System;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The one place that gives panels, buttons, fields and bars their look: flat, with a line of one pixel
    /// (<see cref="TacSimChrome"/>). The caller's color says what a thing is, and <see cref="TacSimSkin"/> finds its color in the
    /// palette. It also finds the icon of a good, from the bought icons when they are there.
    /// </summary>
    public static class TacSimUiTheme
    {
        public enum ChromeKind
        {
            Panel,
            Card,
            Button,
            Input,
            BarFill
        }

        private const float PanelRadius = 6f;
        private const float ControlRadius = 4f;
        internal const float BarRadius = 2f;
        private static readonly string[] MeasureNames = { "Fill", "Track", "Pip", "Tick", "Marker", "Accent", "Led" };

        private static TacSimAssetCatalog _catalog;
        private static bool _attemptedResourceLookup;

        private static readonly System.Collections.Generic.Dictionary<string, Sprite> _procCommodityIconCache =
            new System.Collections.Generic.Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

        public static void BindCatalog(TacSimAssetCatalog catalog)
        {
            _catalog = catalog;
            if (catalog != null)
                _attemptedResourceLookup = true;
        }

        public static void ResetForTests()
        {
            _catalog = null;
            _attemptedResourceLookup = false;
            _procCommodityIconCache.Clear();
        }

        private static TacSimAssetCatalog ResolveCatalog()
        {
            if (_catalog != null) return _catalog;
            if (!_attemptedResourceLookup)
            {
                _attemptedResourceLookup = true;
                _catalog = Resources.Load<TacSimAssetCatalog>(TacSimAssetCatalog.ResourcePath);
#if UNITY_EDITOR
                if (_catalog != null)
                    _catalog.EnsureEditorCatalogHydrated();
#endif
            }
            return _catalog;
        }

        /// <summary>
        /// Skins a panel. A transparent one, which only holds others, and a strip of 4 units or less, which is a line, stay as
        /// they are.
        /// </summary>
        public static void ApplyPanelChrome(Image img, Color bg, ChromeKind kind = ChromeKind.Panel)
        {
            if (img == null) return;
            img.color = bg;
            img.raycastTarget = bg.a > 0.01f;
            if (bg.a <= 0.01f)
                return;

            // The colored strip along the top of a window has no place in the flat look.
            if (img.gameObject.name == "TopAccent")
            {
                img.enabled = false;
                return;
            }

            var rt = img.rectTransform;
            if (rt != null)
            {
                float h = Mathf.Abs(rt.offsetMax.y - rt.offsetMin.y);
                float w = Mathf.Abs(rt.offsetMax.x - rt.offsetMin.x);
                bool thinHorizontalAccent = Mathf.Abs(rt.anchorMax.y - rt.anchorMin.y) < 0.001f &&
                                            h > 0.01f && h <= 4.5f;
                bool thinVerticalAccent = Mathf.Abs(rt.anchorMax.x - rt.anchorMin.x) < 0.001f &&
                                          w > 0.01f && w <= 4.5f;
                if (thinHorizontalAccent || thinVerticalAccent)
                    return;
            }

            if (kind == ChromeKind.BarFill || IsMeasure(img.gameObject.name))
                Skin(img, TacSimChrome.Kind.Bar, bg, BarRadius);
            else if (kind == ChromeKind.Input)
                Skin(img, TacSimChrome.Kind.Field, bg, ControlRadius);
            else if (kind == ChromeKind.Button || img.gameObject.name.EndsWith("Button", StringComparison.Ordinal))
                Skin(img, TacSimChrome.Kind.Button, bg, ControlRadius);
            else
                Skin(img, TacSimChrome.Kind.Panel, bg, PanelRadius, kind == ChromeKind.Panel ? TacSimChromeTexture.Panel : TacSimChromeTexture.Control);
            if (kind == ChromeKind.Button) AddTouch(img);
        }

        /// <summary>Bars, their tracks and small marks are made as panels too. Their color is a figure, so it stays.</summary>
        private static bool IsMeasure(string name)
        {
            foreach (string end in MeasureNames)
                if (name.EndsWith(end, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>
        /// Skins a button. Its color is on the Image, and may be set again later. <paramref name="tintViaColorBlock"/> once put it into
        /// the ColorBlock instead; it makes no difference now.
        /// </summary>
        /// <param name="accent">The main act of its window, with a brighter line.</param>
        public static void ApplyButtonChrome(
            Image img,
            Button btn,
            Color bg,
            bool tintViaColorBlock = true,
            bool accent = false)
        {
            if (img == null || btn == null) return;
            img.color = bg;
            img.raycastTarget = true;
            btn.targetGraphic = img;
            btn.colors = ButtonColors();
            if (btn.GetComponent<TacSimButtonWords>() == null) btn.gameObject.AddComponent<TacSimButtonWords>();
            // Beside black any color is a bright one, and gets the strong skin of its role.
            Skin(img, TacSimChrome.Kind.Button, accent ? Color.black : bg, ControlRadius);
            AddTouch(img);
        }

        /// <summary>A button whose color is a figure, such as a room on a plan: it keeps the color, and gets the line of a button.</summary>
        public static void KeepColor(Image img)
        {
            if (img != null) Skin(img, TacSimChrome.Kind.Tile, img.color, ControlRadius);
        }

        /// <summary>
        /// For a button that is off because it is the choice in force: it keeps the look of one, where any other that is off
        /// gets gray. A choice in cyan needs this only when it is off for that reason alone.
        /// </summary>
        public static void StayWhenOff(Image img, bool stay)
        {
            var chrome = img != null ? img.GetComponent<TacSimChrome>() : null;
            if (chrome != null) chrome.StayWhenOff(stay);
        }

        /// <summary>Skins a small badge or the number of a slot.</summary>
        public static void ApplySlotChrome(Image img, Color bg)
        {
            if (img == null) return;
            img.color = bg;
            Skin(img, TacSimChrome.Kind.Button, bg, ControlRadius);
        }

        /// <summary>Skins the box behind the icon of a good.</summary>
        public static void ApplyItemFrameChrome(Image img, Color bg)
        {
            if (img == null) return;
            img.color = bg;
            Skin(img, TacSimChrome.Kind.Panel, bg, ControlRadius);
        }

        private static void Skin(Image img, TacSimChrome.Kind kind, Color made, float radius, Sprite sprite = null)
        {
            img.sprite = sprite != null ? sprite : TacSimChromeTexture.Control;
            img.type = Image.Type.Sliced;
            TacSimChrome.Put(img, kind, made, radius);
        }

        private static void AddTouch(Image img)
        {
            if (img.GetComponent<TacSimButtonTouch>() == null) img.gameObject.AddComponent<TacSimButtonTouch>();
        }

        /// <summary>
        /// Resolves a crisp 64px sci-fi commodity icon from <see cref="TacSimAssetCatalog"/>
        /// (Kalamona Sci-Fi Icons) with a distinct cached procedural emblem fallback when commercial
        /// assets are absent (e.g. headless CI tests).
        /// </summary>
        public static Sprite GetCommodityIcon(string goodCodeOrName, out Color recommendedTint)
        {
            string key = NormalizeCommodityIconFamily(goodCodeOrName, out recommendedTint);
            var cat = ResolveCatalog();
            if (cat != null)
            {
                Sprite imported = null;
                switch (key)
                {
                    case "metals": imported = cat.iconMetals; break;
                    case "volatiles": imported = cat.iconVolatiles; break;
                    case "alloys": imported = cat.iconAlloys; break;
                    case "parts": imported = cat.iconIndustrialParts; break;
                    case "propellant": imported = cat.iconPropellant; break;
                    case "provisions": imported = cat.iconProvisions; break;
                    case "electronics": imported = cat.iconElectronics; break;
                    case "carbon": imported = cat.iconCarbon; break;
                    case "strategic_ore": imported = cat.iconStrategicOre; break;
                    case "ore": imported = cat.iconOre; break;
                    case "munitions": imported = cat.iconMunitions; break;
                    case "weapon_part": imported = cat.iconWeaponPart; break;
                    case "sensor_part": imported = cat.iconSensorPart; break;
                    case "power_part": imported = cat.iconPowerPart; break;
                }
                if (imported != null)
                {
                    // Imported Kalamona icons already carry full-color artwork; render untinted!
                    recommendedTint = Color.white;
                    return imported;
                }
            }

            if (_procCommodityIconCache.TryGetValue(key, out var proc) && proc != null)
                return proc;

            proc = BuildProceduralCommodityIcon(key);
            _procCommodityIconCache[key] = proc;
            return proc;
        }

        public static string NormalizeCommodityIconFamily(string goodCodeOrName, out Color familyTint)
        {
            string s = (goodCodeOrName ?? string.Empty).Trim().ToLowerInvariant();
            int colon = s.LastIndexOf(':');
            if (colon >= 0 && colon < s.Length - 1) s = s.Substring(colon + 1);
            s = s.Replace('-', '_').Replace(' ', '_');

            if (s.Contains("propellant") || s.Contains("reaction_mass"))
            {
                familyTint = new Color(0.98f, 0.66f, 0.24f, 1f);
                return "propellant";
            }
            if (s.Contains("provision"))
            {
                familyTint = new Color(0.76f, 0.62f, 0.98f, 1f);
                return "provisions";
            }
            if (s.Contains("strategic_ore"))
            {
                familyTint = new Color(0.98f, 0.48f, 0.88f, 1f);
                return "strategic_ore";
            }
            if (s.Contains("_ore") || s.EndsWith("ore"))
            {
                familyTint = new Color(0.86f, 0.64f, 0.44f, 1f);
                return "ore";
            }
            if (s.Contains("volatile") || s.Contains("water_ice"))
            {
                familyTint = new Color(0.42f, 0.88f, 1.0f, 1f);
                return "volatiles";
            }
            if (s.Contains("alloy"))
            {
                familyTint = new Color(0.70f, 0.82f, 0.94f, 1f);
                return "alloys";
            }
            if (s.Contains("industrial_part") || s.Contains("fitting"))
            {
                familyTint = new Color(0.94f, 0.80f, 0.36f, 1f);
                return "parts";
            }
            if (s.Contains("instrument") || s.Contains("electronic") || s.Contains("board"))
            {
                familyTint = new Color(0.34f, 0.94f, 0.72f, 1f);
                return "electronics";
            }
            if (s.Contains("carbon"))
            {
                familyTint = new Color(0.64f, 0.72f, 0.78f, 1f);
                return "carbon";
            }
            if (s.Contains("ammo") || s.Contains("missile") || s.Contains("torpedo") || s.Contains("round") || s.Contains("decoy"))
            {
                familyTint = new Color(0.98f, 0.44f, 0.36f, 1f);
                return "munitions";
            }
            if (s.Contains("part.weapon") || s.Contains("cannon") || s.Contains("laser") || s.Contains("coax"))
            {
                familyTint = new Color(0.96f, 0.52f, 0.32f, 1f);
                return "weapon_part";
            }
            if (s.Contains("part.sensor") || s.Contains("sight") || s.Contains("ecm") || s.Contains("eccm"))
            {
                familyTint = new Color(0.36f, 0.88f, 0.92f, 1f);
                return "sensor_part";
            }
            if (s.Contains("part.plant") || s.Contains("power"))
            {
                familyTint = new Color(0.98f, 0.82f, 0.28f, 1f);
                return "power_part";
            }
            familyTint = new Color(0.58f, 0.84f, 0.96f, 1f);
            return "metals";
        }

        private static Sprite BuildProceduralCommodityIcon(string familyKey)
        {
            const int Size = 32;
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                name = $"TacSimProcIcon_{familyKey}",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[Size * Size];
            int cx = Size / 2;
            int cy = Size / 2;
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int dx = Mathf.Abs(x - cx);
                    int dy = Mathf.Abs(y - cy);
                    bool draw = false;
                    switch (familyKey)
                    {
                        case "volatiles":
                        case "strategic_ore":
                            draw = (dx + dy <= 11) && (dx + dy >= 4 || (dx <= 2 && dy <= 2));
                            break;
                        case "propellant":
                            draw = (dx <= 6 && dy <= 11) && !(dy > 7 && dx > 3);
                            break;
                        case "provisions":
                            draw = (dx <= 10 && dy <= 10) && (dx <= 3 || dy <= 3);
                            break;
                        case "ore":
                            draw = (dx * dx + dy * dy <= 110) && ((x + y) % 5 != 0 || dx + dy < 6);
                            break;
                        case "munitions":
                        case "weapon_part":
                            draw = (dx + dy <= 11) && (y >= cy - 8) && (dx <= 5 || dy <= 2);
                            break;
                        default:
                            draw = (dx <= 10 && dy <= 9) && (dx >= 7 || dy >= 6 || (dx <= 4 && dy <= 4));
                            break;
                    }
                    if (draw)
                    {
                        byte v = (byte)((dx + dy <= 5) ? 255 : 215);
                        pixels[y * Size + x] = new Color32(v, v, v, 255);
                    }
                    else
                    {
                        pixels[y * Size + x] = new Color32(0, 0, 0, 0);
                    }
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            var sprite = Sprite.Create(tex, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f), 100f);
            sprite.name = $"TacSimProcIcon_{familyKey}";
            return sprite;
        }

        /// <summary>Skins the head of a window.</summary>
        public static void ApplyHeaderChrome(Image img, Color bg) => ApplyPanelChrome(img, bg, ChromeKind.Card);

        /// <summary>Skins the filled part of a bar. It keeps its color.</summary>
        public static void ApplyBarFillChrome(Image img, Color fillColor)
        {
            if (img == null) return;
            img.color = fillColor;
            img.raycastTarget = false;
            Skin(img, TacSimChrome.Kind.Bar, fillColor, BarRadius);
        }

        /// <summary>Skins a text field.</summary>
        public static void ApplyInputChrome(Image img, Color bg)
        {
            if (img == null) return;
            img.color = bg;
            img.raycastTarget = true;
            Skin(img, TacSimChrome.Kind.Field, bg, ControlRadius);
        }

        /// <summary>
        /// A ColorBlock multiplies the fill and the line together, so it leaves both as they are. The pointer, and a button that is
        /// off, are shown by <see cref="TacSimButtonTouch"/>.
        /// </summary>
        private static ColorBlock ButtonColors()
        {
            return new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = Color.white,
                pressedColor = Color.white,
                selectedColor = Color.white,
                disabledColor = Color.white,
                colorMultiplier = 1f,
                fadeDuration = 0.06f
            };
        }
    }
}
