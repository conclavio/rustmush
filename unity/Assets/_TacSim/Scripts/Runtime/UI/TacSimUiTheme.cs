using System;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Wave 192: Unified hard-sci-fi 9-slice UI chrome resolver for Unity HUD, modals, and action bars.
    /// Automatically binds imported commercial UI sprite packs from the user's local 3d_assets vault
    /// (`Space Gui Pack` / `Space Steel GUI`) via <see cref="TacSimAssetCatalog"/> when present, and
    /// otherwise synthesizes cached, crisp 64x64 9-sliced chamfered brushed-steel sci-fi sprites so
    /// every panel, button, hotkey slot, and input well replaces flat Tkinter-style rectangles cleanly.
    /// </summary>
    public static class TacSimUiTheme
    {
        public enum ChromeKind
        {
            Panel,
            Card,
            Button,
            ButtonAccent,
            Slot,
            Input,
            BarFill,
            ItemFrame
        }

        private static TacSimAssetCatalog _catalog;
        private static bool _attemptedResourceLookup;

        private static Sprite _procPanelSprite;
        private static Sprite _procCardSprite;
        private static Sprite _procButtonSprite;
        private static Sprite _procSlotSprite;
        private static Sprite _procInputSprite;
        private static Sprite _procBarFillSprite;
        private static readonly System.Collections.Generic.Dictionary<Sprite, Sprite> _neutralTintCache =
            new System.Collections.Generic.Dictionary<Sprite, Sprite>();
        private static readonly System.Collections.Generic.Dictionary<string, Sprite> _procCommodityIconCache =
            new System.Collections.Generic.Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

        public static void BindCatalog(TacSimAssetCatalog catalog)
        {
            _catalog = catalog;
            if (catalog != null)
                _attemptedResourceLookup = true;
        }

        public static bool IsUsingImportedAssetSprites
        {
            get
            {
                var cat = ResolveCatalog();
                return cat != null && (cat.uiPanelSprite != null || cat.uiButtonSprite != null);
            }
        }

        public static void ResetForTests()
        {
            _catalog = null;
            _attemptedResourceLookup = false;
            _neutralTintCache.Clear();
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

        public static Sprite GetSprite(ChromeKind kind)
        {
            var cat = ResolveCatalog();
            if (cat != null)
            {
                switch (kind)
                {
                    case ChromeKind.Panel:
                        if (cat.uiPanelSprite != null) return cat.uiPanelSprite;
                        break;
                    case ChromeKind.Card:
                        if (cat.uiCardSprite != null) return cat.uiCardSprite;
                        if (cat.uiPanelSprite != null) return cat.uiPanelSprite;
                        break;
                    case ChromeKind.Button:
                        if (cat.uiButtonSprite != null) return ResolveTintableSprite(cat.uiButtonSprite);
                        break;
                    case ChromeKind.ButtonAccent:
                        if (cat.uiButtonAccentSprite != null) return ResolveTintableSprite(cat.uiButtonAccentSprite);
                        if (cat.uiButtonSprite != null) return ResolveTintableSprite(cat.uiButtonSprite);
                        break;
                    case ChromeKind.Slot:
                        if (cat.uiSlotSprite != null) return ResolveTintableSprite(cat.uiSlotSprite);
                        if (cat.uiButtonSprite != null) return ResolveTintableSprite(cat.uiButtonSprite);
                        break;
                    case ChromeKind.Input:
                        if (cat.uiInputSprite != null) return cat.uiInputSprite;
                        if (cat.uiCardSprite != null) return cat.uiCardSprite;
                        break;
                    case ChromeKind.BarFill:
                        if (cat.uiBarFillSprite != null) return ResolveTintableSprite(cat.uiBarFillSprite, boostBrightness: true);
                        break;
                    case ChromeKind.ItemFrame:
                        if (cat.uiItemFrameSprite != null) return ResolveTintableSprite(cat.uiItemFrameSprite);
                        if (cat.uiIconHolderSprite != null) return ResolveTintableSprite(cat.uiIconHolderSprite);
                        if (cat.uiSlotSprite != null) return ResolveTintableSprite(cat.uiSlotSprite);
                        break;
                }
            }

            switch (kind)
            {
                case ChromeKind.Panel:
                    return _procPanelSprite ?? (_procPanelSprite = BuildChamferedSprite(
                        "TacSimProc_Panel", chamferPx: 8, borderPx: 2,
                        topTone: 0.94f, bottomTone: 0.80f, rimTone: 1.0f, rimAlpha: 1.0f,
                        cornerPip: true, recessed: false));
                case ChromeKind.Card:
                    return _procCardSprite ?? (_procCardSprite = BuildChamferedSprite(
                        "TacSimProc_Card", chamferPx: 6, borderPx: 1,
                        topTone: 0.96f, bottomTone: 0.85f, rimTone: 1.0f, rimAlpha: 0.96f,
                        cornerPip: false, recessed: false));
                case ChromeKind.Button:
                case ChromeKind.ButtonAccent:
                    return _procButtonSprite ?? (_procButtonSprite = BuildChamferedSprite(
                        "TacSimProc_Button", chamferPx: 6, borderPx: 2,
                        topTone: 1.0f, bottomTone: 0.76f, rimTone: 1.0f, rimAlpha: 1.0f,
                        cornerPip: true, recessed: false));
                case ChromeKind.Slot:
                case ChromeKind.ItemFrame:
                    return _procSlotSprite ?? (_procSlotSprite = BuildChamferedSprite(
                        "TacSimProc_Slot", chamferPx: 4, borderPx: 1,
                        topTone: 0.98f, bottomTone: 0.78f, rimTone: 1.0f, rimAlpha: 1.0f,
                        cornerPip: false, recessed: false));
                case ChromeKind.Input:
                    return _procInputSprite ?? (_procInputSprite = BuildChamferedSprite(
                        "TacSimProc_Input", chamferPx: 4, borderPx: 1,
                        topTone: 0.78f, bottomTone: 0.94f, rimTone: 1.0f, rimAlpha: 0.98f,
                        cornerPip: false, recessed: true));
                case ChromeKind.BarFill:
                    return _procBarFillSprite ?? (_procBarFillSprite = BuildChamferedSprite(
                        "TacSimProc_BarFill", chamferPx: 2, borderPx: 1,
                        topTone: 1.0f, bottomTone: 0.82f, rimTone: 1.0f, rimAlpha: 1.0f,
                        cornerPip: false, recessed: false));
                default:
                    return _procPanelSprite ?? (_procPanelSprite = BuildChamferedSprite(
                        "TacSimProc_Panel", chamferPx: 8, borderPx: 2,
                        topTone: 0.94f, bottomTone: 0.80f, rimTone: 1.0f, rimAlpha: 1.0f,
                        cornerPip: true, recessed: false));
            }
        }

        /// <summary>
        /// Skins a UI panel Image with 9-sliced sci-fi chrome while preserving its exact semantic
        /// background tint and raycastTarget. Transparent layout containers and thin <=4px accent
        /// dividers stay clean un-sliced fills so hairlines remain razor-sharp.
        /// </summary>
        public static void ApplyPanelChrome(Image img, Color bg, ChromeKind kind = ChromeKind.Panel)
        {
            if (img == null) return;
            img.color = bg;
            img.raycastTarget = bg.a > 0.01f;
            if (bg.a <= 0.01f)
                return;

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

            var sprite = GetSprite(kind);
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
                bool isImported = IsUsingImportedAssetSprites;
                img.pixelsPerUnitMultiplier = isImported
                    ? (kind == ChromeKind.BarFill ? 1.5f : 2.2f)
                    : 1f;
                if (isImported && (kind == ChromeKind.Panel || kind == ChromeKind.Card) && bg.a >= 0.65f)
                {
                    // Imported steel sprites already have dark interior shading; lift RGB gently so
                    // metallic bevel borders stay crisp while maintaining an opaque dark reading well.
                    img.color = new Color(
                        Mathf.Clamp01(bg.r * 2.2f + 0.12f),
                        Mathf.Clamp01(bg.g * 2.2f + 0.14f),
                        Mathf.Clamp01(bg.b * 2.2f + 0.16f),
                        Mathf.Max(bg.a, 0.94f));
                }
            }
        }

        /// <summary>
        /// Skins a clickable UI button with 9-sliced chamfered sci-fi sprite, tactile highlight/press
        /// ColorBlock, and crisp hairline luminous rim so buttons look like diegetic console controls.
        /// Set <paramref name="tintViaColorBlock"/> to false for buttons whose callers dynamically
        /// update <c>img.color</c> at runtime (e.g., active tab highlights).
        /// </summary>
        public static void ApplyButtonChrome(
            Image img,
            Button btn,
            Color bg,
            bool tintViaColorBlock = true,
            bool accent = false)
        {
            if (img == null || btn == null) return;
            var sprite = GetSprite(accent ? ChromeKind.ButtonAccent : ChromeKind.Button);
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = IsUsingImportedAssetSprites ? 2.2f : 1f;
            }
            img.raycastTarget = true;
            btn.targetGraphic = img;
            if (btn.GetComponent<TacSimButtonWords>() == null) btn.gameObject.AddComponent<TacSimButtonWords>();

            if (tintViaColorBlock)
            {
                img.color = Color.white;
                btn.colors = BuildButtonColorBlock(bg);
            }
            else
            {
                img.color = bg;
                btn.colors = BuildNeutralMultiplyColorBlock();
            }

            var rim = img.GetComponent<Outline>() ?? img.gameObject.AddComponent<Outline>();
            rim.effectColor = ComputeButtonRimColor(bg);
            rim.effectDistance = new Vector2(1f, -1f);
        }

        /// <summary>
        /// Skins a compact stance badge or numbered hotkey slot chip with 9-sliced slot chrome.
        /// </summary>
        public static void ApplySlotChrome(Image img, Color bg)
        {
            if (img == null) return;
            img.color = bg;
            var sprite = GetSprite(ChromeKind.Slot);
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = IsUsingImportedAssetSprites ? 2.0f : 1f;
            }
        }

        /// <summary>
        /// Skins an inventory/vendor item icon socket with imported `Item Frame` / `iconHolder` chrome.
        /// </summary>
        public static void ApplyItemFrameChrome(Image img, Color bg)
        {
            if (img == null) return;
            img.color = bg;
            var sprite = GetSprite(ChromeKind.ItemFrame);
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = IsUsingImportedAssetSprites ? 2.0f : 1f;
            }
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

        /// <summary>
        /// Wave 198: Skins a modal header bar with chamfered brushed-steel card chrome and a crisp
        /// luminous top rim accent so every dialog shares one hard-sci-fi header silhouette.
        /// </summary>
        public static void ApplyHeaderChrome(Image img, Color bg, Color accentRim)
        {
            if (img == null) return;
            ApplyPanelChrome(img, bg, ChromeKind.Card);
            var rim = img.GetComponent<Outline>() ?? img.gameObject.AddComponent<Outline>();
            rim.effectColor = new Color(accentRim.r, accentRim.g, accentRim.b, 0.55f);
            rim.effectDistance = new Vector2(1f, -1f);
        }

        /// <summary>
        /// Wave 198: Skins a progress / heat / armor / stowage gauge fill bar with 9-sliced metallic
        /// `BarFill` chrome instead of a raw flat Unity rectangle.
        /// </summary>
        public static void ApplyBarFillChrome(Image img, Color fillColor)
        {
            if (img == null) return;
            img.color = fillColor;
            img.raycastTarget = false;
            var sprite = GetSprite(ChromeKind.BarFill);
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = IsUsingImportedAssetSprites ? 1.5f : 1f;
            }
        }

        public static ColorBlock BuildNeutralMultiplyColorBlock()
        {
            return new ColorBlock
            {
                normalColor = Color.white,
                highlightedColor = new Color(1.22f, 1.24f, 1.28f, 1f),
                pressedColor = new Color(0.76f, 0.78f, 0.82f, 1f),
                selectedColor = new Color(1.12f, 1.14f, 1.18f, 1f),
                disabledColor = new Color(0.48f, 0.50f, 0.54f, 0.58f),
                colorMultiplier = 1f,
                fadeDuration = 0.06f
            };
        }

        /// <summary>
        /// Skins a text input field container with a recessed 9-sliced sci-fi terminal frame.
        /// </summary>
        public static void ApplyInputChrome(Image img, Color bg)
        {
            if (img == null) return;
            img.color = bg;
            img.raycastTarget = true;
            var sprite = GetSprite(ChromeKind.Input);
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 1f;
            }

            var rim = img.GetComponent<Outline>() ?? img.gameObject.AddComponent<Outline>();
            rim.effectColor = new Color(0.24f, 0.72f, 0.96f, 0.42f);
            rim.effectDistance = new Vector2(1f, -1f);
        }

        public static ColorBlock BuildButtonColorBlock(Color bg)
        {
            return new ColorBlock
            {
                normalColor = bg,
                highlightedColor = new Color(
                    Mathf.Clamp01(bg.r * 1.38f + 0.07f),
                    Mathf.Clamp01(bg.g * 1.38f + 0.08f),
                    Mathf.Clamp01(bg.b * 1.38f + 0.09f),
                    1f),
                pressedColor = new Color(
                    Mathf.Clamp01(bg.r * 0.66f),
                    Mathf.Clamp01(bg.g * 0.68f),
                    Mathf.Clamp01(bg.b * 0.72f),
                    1f),
                selectedColor = new Color(
                    Mathf.Clamp01(bg.r * 1.24f + 0.05f),
                    Mathf.Clamp01(bg.g * 1.24f + 0.05f),
                    Mathf.Clamp01(bg.b * 1.24f + 0.06f),
                    1f),
                disabledColor = new Color(0.18f, 0.21f, 0.25f, 0.58f),
                colorMultiplier = 1f,
                fadeDuration = 0.06f
            };
        }

        private static Color ComputeButtonRimColor(Color bg)
        {
            float r = Mathf.Clamp01(bg.r * 1.45f + 0.20f);
            float g = Mathf.Clamp01(bg.g * 1.45f + 0.28f);
            float b = Mathf.Clamp01(bg.b * 1.45f + 0.36f);
            return new Color(r, g, b, 0.46f);
        }

        /// <summary>
        /// Synthesizes a 64x64 RGBA32 9-sliced chamfered hard-sci-fi UI sprite in white/grayscale
        /// luminosity so Unity Image/Button tinting preserves semantic colors while rendering bevels,
        /// 45-degree corner notches, brushed top specular sheen, and subtle corner tech pips.
        /// </summary>
        private static Sprite BuildChamferedSprite(
            string name,
            int chamferPx,
            int borderPx,
            float topTone,
            float bottomTone,
            float rimTone,
            float rimAlpha,
            bool cornerPip,
            bool recessed)
        {
            const int Size = 64;
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                name = name,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[Size * Size];
            int maxIdx = Size - 1;

            for (int y = 0; y < Size; y++)
            {
                float ny = (float)y / maxIdx; // 0 = bottom, 1 = top
                float fillTone = Mathf.Lerp(bottomTone, topTone, ny);
                // Crisp subtle horizontal specular band near top edge (or bottom edge for recessed wells)
                if (!recessed && y >= Size - 6 && y <= Size - 3)
                    fillTone = Mathf.Clamp01(fillTone + 0.06f);
                else if (recessed && y >= Size - 5 && y <= Size - 2)
                    fillTone = Mathf.Clamp01(fillTone - 0.08f);

                for (int x = 0; x < Size; x++)
                {
                    int dx = Mathf.Min(x, maxIdx - x);
                    int dy = Mathf.Min(y, maxIdx - y);
                    int cornerDist = dx + dy;

                    if (cornerDist < chamferPx)
                    {
                        pixels[y * Size + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }

                    bool onDiagonalRim = cornerDist < chamferPx + borderPx;
                    bool onEdgeRim = dx < borderPx || dy < borderPx;
                    bool onTopInnerSheen = !recessed && y == maxIdx - borderPx && dx >= chamferPx;
                    bool onCornerPip = cornerPip &&
                                       ((x < chamferPx + 6 && y >= maxIdx - borderPx - 1) ||
                                        (x >= maxIdx - chamferPx - 5 && y <= borderPx + 1));

                    float lum;
                    float alpha;
                    if (onDiagonalRim || onEdgeRim)
                    {
                        lum = onCornerPip ? 1.0f : rimTone;
                        // Slightly brighter upper bevel vs darker lower bevel for real 3D console depth
                        if (!recessed && y < borderPx + 1)
                            lum *= 0.74f;
                        else if (recessed && y >= maxIdx - borderPx)
                            lum *= 0.72f;
                        alpha = rimAlpha;
                    }
                    else if (onTopInnerSheen)
                    {
                        lum = Mathf.Clamp01(fillTone + 0.12f);
                        alpha = 1.0f;
                    }
                    else
                    {
                        lum = fillTone;
                        alpha = 1.0f;
                    }

                    byte c = (byte)Mathf.RoundToInt(Mathf.Clamp01(lum) * 255f);
                    byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f);
                    pixels[y * Size + x] = new Color32(c, c, c, a);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);

            int slice = Mathf.Max(12, chamferPx + borderPx + 4);
            var sprite = Sprite.Create(
                tex,
                new Rect(0f, 0f, Size, Size),
                new Vector2(0.5f, 0.5f),
                100f,
                0u,
                SpriteMeshType.FullRect,
                new Vector4(slice, slice, slice, slice));
            sprite.name = name;
            return sprite;
        }

        /// <summary>
        /// Converts a pre-tinted commercial sci-fi button/bar sprite (e.g. cyan Space Gui Pack artwork)
        /// into a cached neutral-luminance silver sprite while preserving its exact 9-slice border,
        /// bevel shading, and honeycomb detail so red, gold, amber, emerald, and cyan UI tinting all
        /// render vividly instead of multiplying away the red channel.
        /// </summary>
        private static Sprite ResolveTintableSprite(Sprite src, bool boostBrightness = false)
        {
            if (src == null) return null;
            if (_neutralTintCache.TryGetValue(src, out var cached) && cached != null)
                return cached;

            var tex = src.texture;
            if (tex == null || !tex.isReadable)
            {
                _neutralTintCache[src] = src;
                return src;
            }

            try
            {
                Color32[] srcPixels = tex.GetPixels32();
                if (srcPixels == null || srcPixels.Length == 0)
                {
                    _neutralTintCache[src] = src;
                    return src;
                }

                // Only desaturate sprites that actually have a strong baked chroma tint (e.g. cyan Space Gui Pack
                // buttons/bars where R is near 0); already-neutral/grayscale sprites return directly untouched.
                long chromaSum = 0;
                int opaqueCount = 0;
                for (int i = 0; i < srcPixels.Length; i++)
                {
                    Color32 p = srcPixels[i];
                    if (p.a < 128) continue;
                    int maxC = p.r > p.g ? (p.r > p.b ? p.r : p.b) : (p.g > p.b ? p.g : p.b);
                    int minC = p.r < p.g ? (p.r < p.b ? p.r : p.b) : (p.g < p.b ? p.g : p.b);
                    chromaSum += (maxC - minC);
                    opaqueCount++;
                }
                if (opaqueCount == 0 || (chromaSum / opaqueCount) < 32)
                {
                    _neutralTintCache[src] = src;
                    return src;
                }

                var dstPixels = new Color32[srcPixels.Length];
                for (int i = 0; i < srcPixels.Length; i++)
                {
                    Color32 p = srcPixels[i];
                    if (p.a == 0)
                    {
                        dstPixels[i] = p;
                        continue;
                    }
                    // Peak-channel + luminance blend preserves dark metallic rims and bright bevel/honeycomb detail
                    int maxCh = p.r > p.g ? (p.r > p.b ? p.r : p.b) : (p.g > p.b ? p.g : p.b);
                    int avgCh = (p.r * 3 + p.g * 5 + p.b * 4) / 12;
                    float lum = ((maxCh * 0.72f + avgCh * 0.28f) / 255f);
                    float lifted = boostBrightness
                        ? Mathf.Clamp01(0.45f + lum * 0.65f)
                        : Mathf.Clamp01(0.26f + lum * 0.88f);
                    byte v = (byte)Mathf.RoundToInt(lifted * 255f);
                    dstPixels[i] = new Color32(v, v, v, p.a);
                }

                var neutralTex = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, mipChain: false)
                {
                    name = $"{src.name}_NeutralTint",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                neutralTex.SetPixels32(dstPixels);
                neutralTex.Apply(false, true);

                var neutralSprite = Sprite.Create(
                    neutralTex,
                    src.rect,
                    new Vector2(0.5f, 0.5f),
                    src.pixelsPerUnit > 0f ? src.pixelsPerUnit : 100f,
                    0u,
                    SpriteMeshType.FullRect,
                    src.border);
                neutralSprite.name = $"{src.name}_NeutralTint";
                _neutralTintCache[src] = neutralSprite;
                return neutralSprite;
            }
            catch
            {
                _neutralTintCache[src] = src;
                return src;
            }
        }
    }
}
