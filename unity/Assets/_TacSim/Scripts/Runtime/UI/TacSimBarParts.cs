using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The small parts that the panel bar and the menu are made of.</summary>
    internal static class TacSimBarParts
    {
        internal static readonly Color Bright = TacSimPalette.Text;
        internal static readonly Color Plain = TacSimPalette.TextSecondary;
        internal static readonly Color Muted = TacSimPalette.TextMuted;
        /// <summary>Only for the quest and the next step.</summary>
        internal static readonly Color Amber = TacSimPalette.Amber;
        internal static readonly Color Cyan = TacSimPalette.Cyan;
        internal static readonly Color Green = TacSimPalette.Green;
        internal static readonly Color Red = TacSimPalette.Red;
        internal static readonly Color OnCyan = TacSimPalette.OnCyan;
        internal static readonly Color OnRed = TacSimPalette.OnRed;
        internal static readonly Color Panel = TacSimPalette.PanelFill;
        internal static readonly Color CapFill = new Color(0.17f, 0.21f, 0.27f, 0.96f);
        internal static readonly Color Clear = new Color(1f, 1f, 1f, 0f);

        internal static RectTransform Box(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        internal static void Place(RectTransform one, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            one.anchorMin = anchorMin;
            one.anchorMax = anchorMax;
            one.offsetMin = offsetMin;
            one.offsetMax = offsetMax;
        }

        internal static Text Word(Transform parent, Font font, string says, int size, FontStyle style, TextAnchor align, Color color)
        {
            var text = TacSimFonts.CreateText(parent, "Text", font, says, size, style, align, color);
            text.supportRichText = false;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }

        /// <summary>
        /// A button without a frame of its own: a word in a panel, with a light behind it under the mouse. The word is its first
        /// text, so that what looks for a button by its label finds it.
        /// </summary>
        internal static Button Flat(Transform parent, string name, Action press)
        {
            var box = Box(parent, name);
            var fill = box.gameObject.AddComponent<Image>();
            var button = box.gameObject.AddComponent<Button>();
            button.targetGraphic = fill;
            Fill(button, Clear);
            button.onClick.AddListener(() => press());
            return button;
        }

        /// <summary>Gives a flat button this color at rest.</summary>
        internal static void Fill(Button button, Color rest)
        {
            button.colors = new ColorBlock
            {
                normalColor = rest,
                selectedColor = rest,
                highlightedColor = rest.a > 0.5f ? rest : new Color(0.67f, 0.76f, 0.88f, rest.a + 0.10f),
                pressedColor = rest.a > 0.5f ? rest * 0.9f : new Color(0.67f, 0.76f, 0.88f, rest.a + 0.22f),
                disabledColor = rest,
                colorMultiplier = 1f,
                fadeDuration = 0.06f,
            };
        }

        /// <summary>The cap of a key. Its width goes by its letters.</summary>
        internal static RectTransform Cap(Transform parent, Font font, string key, out float width)
        {
            var cap = Box(parent, "Cap");
            var fill = cap.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(fill, CapFill);
            fill.raycastTarget = false;
            var letters = Word(cap, font, key, 11, FontStyle.Bold, TextAnchor.MiddleCenter, Bright);
            TacSimFonts.Wear(letters, TacSimFace.Readout);
            Place(letters.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            width = Mathf.Max(22f, Mathf.Ceil(letters.preferredWidth) + 10f);
            return cap;
        }

        /// <summary>The shapes beside a word. Each state has its own, so that nobody has to go by the color.</summary>
        internal enum Shape { Dot, Ring, DashedRing, Square, Cross }

        private const int ShapeSize = 24;
        private static readonly Dictionary<Shape, Sprite> Shapes = new Dictionary<Shape, Sprite>();

        internal static Sprite Of(Shape shape)
        {
            if (Shapes.TryGetValue(shape, out var made) && made != null) return made;
            var texture = new Texture2D(ShapeSize, ShapeSize, TextureFormat.RGBA32, false)
            {
                name = $"TacSimShape_{shape}", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[ShapeSize * ShapeSize];
            for (int y = 0; y < ShapeSize; y++)
                for (int x = 0; x < ShapeSize; x++)
                    pixels[y * ShapeSize + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * Covered(shape, x, y)));
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            made = Sprite.Create(texture, new Rect(0f, 0f, ShapeSize, ShapeSize), new Vector2(0.5f, 0.5f), 100f);
            Shapes[shape] = made;
            return made;
        }

        /// <summary>How much of a pixel the shape covers, from 4 by 4 points in it, so that its edge is smooth.</summary>
        internal static float Covered(Shape shape, int x, int y)
        {
            int inside = 0;
            for (int part = 0; part < 16; part++)
                if (Has(shape, (x + (part % 4 + 0.5f) / 4f) / ShapeSize * 2f - 1f, (y + (part / 4 + 0.5f) / 4f) / ShapeSize * 2f - 1f)) inside++;
            return inside / 16f;
        }

        /// <summary>Whether the shape has this point. The middle is 0, and the edges are at 1.</summary>
        private static bool Has(Shape shape, float x, float y)
        {
            float far = Mathf.Sqrt(x * x + y * y);
            switch (shape)
            {
                case Shape.Dot: return far <= 0.92f;
                case Shape.Ring: return far <= 0.96f && far >= 0.56f;
                case Shape.DashedRing:
                    // Four dashes with a gap between them as wide as half a dash.
                    float turn = Mathf.Atan2(y, x) / (Mathf.PI * 0.5f) + 4f;
                    return far <= 0.96f && far >= 0.50f && turn - Mathf.Floor(turn) < 0.64f;
                case Shape.Square: return Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) <= 0.78f;
                default: return Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) <= 0.86f && Mathf.Min(Mathf.Abs(x - y), Mathf.Abs(x + y)) <= 0.34f;
            }
        }
    }
}
