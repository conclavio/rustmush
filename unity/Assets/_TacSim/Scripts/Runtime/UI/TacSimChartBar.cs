using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The fuel of a trip to a landing site as a bar: what the way out burns, what is held back for the way home, and a mark at what is in the
    /// tank. It is as long as the larger of the need and the tank. The three figures are those of the server. Where its need is more than the two
    /// ways, the rest has a part and words of its own, and nothing here is added up into another figure.
    /// </summary>
    internal sealed class TacSimChartBar
    {
        internal const float BarHeight = 10f, LegendGap = 7f, LegendLine = 16f;
        private const float MarkWidth = 2f, MarkHeight = 20f, Point = 8f, SignGap = 5f, WordGap = 5f, Between = 14f;

        private sealed class Entry
        {
            public Image Sign;
            public Text Words, Figure;
        }

        private readonly Font _font;
        private readonly Image _track, _out, _home, _rest, _mark, _point;
        private readonly List<Entry> _legend = new List<Entry>();
        private static Sprite _hatch, _down;

        internal TacSimChartBar(Transform parent, Font font)
        {
            _font = font;
            Root = TacSimBarParts.Box(parent, "FuelBar");
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _track = Part("Track", TacSimPalette.Track);
            _out = Part("WayOut", TacSimPalette.TextSecondary);
            _home = Hatched(Part("WayHome", Color.white));
            _rest = Part("More", TacSimPalette.QuietRule);
            _mark = Part("Tank", TacSimPalette.Cyan);
            _point = Part("TankPoint", TacSimPalette.Cyan);
            _point.sprite = Down;
        }

        internal RectTransform Root { get; }

        /// <summary>The words of the legend, one behind the other, for the tests.</summary>
        internal string Shown
        {
            get
            {
                var says = new List<string>();
                foreach (var entry in _legend)
                    if (entry.Words.gameObject.activeSelf) says.Add($"{entry.Words.text} {entry.Figure.text}");
                return string.Join(" | ", says);
            }
        }

        private Image Part(string name, Color color)
        {
            var image = TacSimBarParts.Box(Root, name).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static Image Hatched(Image image)
        {
            image.sprite = Hatch;
            image.type = Image.Type.Tiled;
            return image;
        }

        /// <returns>Its height with the legend, which goes on under itself where it has no room.</returns>
        internal float Show(int outT, int homeT, int needT, int tankT, float width)
        {
            float whole = Mathf.Max(1f, Mathf.Max(needT, tankT));
            float Of(int tonnes) => Mathf.Round(width * Mathf.Clamp01(tonnes / whole));
            int rest = needT - outT - homeT;
            float first = Of(outT), second = Of(outT + homeT) - first, third = rest > 0 ? Of(needT) - first - second : 0f;
            TacSimPanelColumn.Stand(_track.rectTransform, 0f, 0f, width, BarHeight);
            TacSimPanelColumn.Stand(_out.rectTransform, 0f, 0f, first, BarHeight);
            TacSimPanelColumn.Stand(_home.rectTransform, first, 0f, second, BarHeight);
            TacSimPanelColumn.Stand(_rest.rectTransform, first + second, 0f, third, BarHeight);
            TacSimKitWords.Switch(_rest, third > 0f);
            float at = Mathf.Clamp(Of(tankT) - MarkWidth / 2f, 0f, Mathf.Max(0f, width - MarkWidth)), over = (MarkHeight - BarHeight) / 2f;
            TacSimPanelColumn.Stand(_mark.rectTransform, at, -over, MarkWidth, MarkHeight);
            TacSimPanelColumn.Stand(_point.rectTransform, at + MarkWidth / 2f - Point / 2f, -over - Point / 2f, Point, Point / 2f);

            float x = 0f, y = BarHeight + LegendGap;
            int used = 0;
            void Say(string words, int tonnes, float signWide, float signHigh, Color color, bool hatched)
            {
                if (used == _legend.Count) _legend.Add(Make());
                var entry = _legend[used++];
                entry.Sign.color = color;
                entry.Sign.sprite = hatched ? Hatch : null;
                entry.Sign.type = hatched ? Image.Type.Tiled : Image.Type.Simple;
                entry.Words.text = words;
                entry.Figure.text = $"{tonnes} t";
                float wide = Mathf.Ceil(entry.Words.preferredWidth), figure = Mathf.Ceil(entry.Figure.preferredWidth), all = signWide + SignGap + wide + WordGap + figure;
                if (x > 0f && x + all > width) (x, y) = (0f, y + LegendLine);
                TacSimPanelColumn.Stand(entry.Sign.rectTransform, x, y + Mathf.Floor((LegendLine - signHigh) / 2f), signWide, signHigh);
                TacSimPanelColumn.Stand(entry.Words.rectTransform, x + signWide + SignGap, y, wide, LegendLine);
                TacSimPanelColumn.Stand(entry.Figure.rectTransform, x + signWide + SignGap + wide + WordGap, y, figure, LegendLine);
                x += all + Between;
            }
            Say("out", outT, 10f, 6f, TacSimPalette.TextSecondary, false);
            Say("held back for home", homeT, 10f, 6f, Color.white, true);
            if (rest > 0) Say("more for the weight of the fuel", rest, 10f, 6f, TacSimPalette.QuietRule, false);
            Say("in the tank", tankT, 2f, 10f, TacSimPalette.Cyan, false);
            for (int i = 0; i < _legend.Count; i++)
                foreach (var part in new Component[] { _legend[i].Sign, _legend[i].Words, _legend[i].Figure }) TacSimKitWords.Switch(part, i < used);
            float height = y + LegendLine;
            var size = new Vector2(width, height);
            if (Root.sizeDelta != size) Root.sizeDelta = size;
            return height;
        }

        private Entry Make()
        {
            Text Word(TacSimFace face, Color color)
            {
                var text = TacSimBarParts.Word(Root, _font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, color);
                TacSimFonts.Wear(text, face);
                return text;
            }
            return new Entry { Sign = Part("Sign", Color.white), Words = Word(TacSimFace.Body, TacSimPalette.TextMuted), Figure = Word(TacSimFace.Number, TacSimPalette.TextSecondary) };
        }

        /// <summary>A period of the stripes in units, and in pixels of the picture, which is smaller than drawn so that it stays sharp at 200%.</summary>
        private const int Period = 8, Fine = 4;

        /// <summary>Stripes of about 3 and 3 that lean to the right, in the color of the way out and in one half as bright. The picture repeats.</summary>
        private static Sprite Hatch
        {
            get
            {
                if (_hatch != null) return _hatch;
                const int size = Period * Fine;
                Color light = TacSimPalette.TextSecondary, dark = TacSimPalette.Mix(TacSimPalette.TextSecondary, 0.5f, TacSimPalette.PanelSolid);
                return _hatch = Draw("ChartHatch", size, size, TextureWrapMode.Repeat, 100f * Fine, (x, y) =>
                {
                    float along = Mathf.Repeat(x - y, size) / size;
                    // An edge of one pixel on both sides of a stripe.
                    float covered = Mathf.Clamp01((0.25f - Mathf.Abs(along - 0.25f)) * size + 0.5f) + Mathf.Clamp01((0.25f - Mathf.Abs(along - 1.25f)) * size + 0.5f);
                    return TacSimPalette.Mix(light, Mathf.Clamp01(covered), dark);
                });
            }
        }

        /// <summary>A small triangle that points down.</summary>
        private static Sprite Down
        {
            get
            {
                if (_down != null) return _down;
                const int wide = 32, high = 16;
                return _down = Draw("ChartPoint", wide, high, TextureWrapMode.Clamp, 100f, (x, y) =>
                    new Color(1f, 1f, 1f, Mathf.Clamp01(y - Mathf.Abs(x - wide / 2f) + 1f)));
            }
        }

        private static Sprite Draw(string name, int wide, int high, TextureWrapMode wrap, float perUnit, System.Func<float, float, Color> of)
        {
            var texture = new Texture2D(wide, high, TextureFormat.RGBA32, false) { name = name, filterMode = FilterMode.Bilinear, wrapMode = wrap };
            var pixels = new Color32[wide * high];
            for (int y = 0; y < high; y++)
                for (int x = 0; x < wide; x++) pixels[y * wide + x] = of(x + 0.5f, y + 0.5f);
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return Sprite.Create(texture, new Rect(0f, 0f, wide, high), new Vector2(0.5f, 0.5f), perUnit);
        }
    }
}
