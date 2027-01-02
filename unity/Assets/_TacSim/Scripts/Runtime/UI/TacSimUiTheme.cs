using System;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The one place that gives panels, buttons, fields and bars their look: flat, with a line of one pixel
    /// (<see cref="TacSimChrome"/>). The caller's color says what a thing is, and <see cref="TacSimSkin"/> finds its color in the
    /// palette.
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
