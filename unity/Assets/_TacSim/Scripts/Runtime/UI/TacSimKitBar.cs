using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    internal enum TacSimKitBarKind
    {
        /// <summary>What is used.</summary>
        Solid,
        /// <summary>What is held back.</summary>
        Hatched,
        /// <summary>What is counted beside the two.</summary>
        Quiet
    }

    /// <summary>A part of a bar: its words and its figure in the legend, and how much of the bar it takes.</summary>
    internal readonly struct TacSimKitBarPart
    {
        internal readonly string Words, Figure;
        internal readonly float Amount;
        internal readonly TacSimKitBarKind Kind;

        internal TacSimKitBarPart(string words, string figure, float amount, TacSimKitBarKind kind = TacSimKitBarKind.Solid) => (Words, Figure, Amount, Kind) = (words, figure, amount, kind);
    }

    /// <summary>
    /// A bar with its parts one behind the other, and a mark at an amount, such as what a trip takes and what is in the tank. Under it stands what
    /// each of them is. Its owner says how much the whole bar is, and all figures are the owner's: nothing is added up here.
    /// </summary>
    internal sealed class TacSimKitBar
    {
        internal const float BarHeight = 10f, LegendGap = 7f, LegendLine = 16f;
        /// <summary>The names of its parts in the scene, with a number behind the first.</summary>
        internal const string PartName = "Part_", MarkName = "Mark";
        private const float MarkWidth = 2f, MarkHeight = 20f, Point = 8f, SignGap = 5f, WordGap = 5f, Between = 14f;

        private sealed class Entry
        {
            public Image Sign;
            public Text Words, Figure;
        }

        private readonly Font _font;
        private readonly Image _track, _mark, _point;
        private readonly List<Image> _parts = new List<Image>();
        private readonly List<Entry> _legend = new List<Entry>();
        private static readonly Sprite[] Hatches = new Sprite[4];
        private static Sprite _down;

        internal TacSimKitBar(Transform parent, Font font)
        {
            _font = font;
            Root = TacSimBarParts.Box(parent, "FuelBar");
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _track = Part("Track", TacSimPalette.Track);
            _mark = Part(MarkName, TacSimPalette.Cyan);
            _point = Part("MarkPoint", TacSimPalette.Cyan);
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

        private static void Fill(Image image, TacSimKitBarKind kind)
        {
            image.color = kind == TacSimKitBarKind.Solid ? TacSimPalette.TextSecondary : kind == TacSimKitBarKind.Quiet ? TacSimPalette.QuietRule : Color.white;
            image.sprite = kind == TacSimKitBarKind.Hatched ? Hatch(mirrored: false, dark: false) : null;
            image.type = kind == TacSimKitBarKind.Hatched ? Image.Type.Tiled : Image.Type.Simple;
        }

        /// <summary>
        /// The fuel of a trip to a landing site: what the way out burns, what is held back for the way home, and a mark at what is in the tank. It is
        /// as long as the larger of the need and the tank. Where the need of the server is more than these, the rest has a part of its own.
        /// </summary>
        /// <param name="keptT">What stays aboard for maneuvers, which is in the need.</param>
        /// <returns>Its height with the legend.</returns>
        internal float Show(int outT, int homeT, int keptT, int needT, int tankT, float width)
        {
            var parts = new List<TacSimKitBarPart> { new TacSimKitBarPart("out", $"{outT} t", outT), new TacSimKitBarPart("held back for home", $"{homeT} t", homeT, TacSimKitBarKind.Hatched) };
            if (keptT > 0) parts.Add(Kept($"{keptT} t", keptT));
            int rest = needT - outT - homeT - keptT;
            if (rest > 0) parts.Add(new TacSimKitBarPart("also counted", $"{rest} t", rest, TacSimKitBarKind.Quiet));
            return Show(parts, ("in the tank", $"{tankT} t", tankT), Mathf.Max(needT, tankT), width);
        }

        /// <summary>The part for the fuel that stays aboard for maneuvers.</summary>
        internal static TacSimKitBarPart Kept(string figure, int keptT) => new TacSimKitBarPart("kept for maneuvers", figure, keptT, TacSimKitBarKind.Quiet);

        /// <param name="mark">Where the mark stands, with its words, or null for none.</param>
        /// <param name="whole">How much the whole bar is, such as the larger of the need and what is there.</param>
        /// <returns>Its height with the legend, which goes on under itself where it has no room.</returns>
        internal float Show(IReadOnlyList<TacSimKitBarPart> parts, (string Words, string Figure, float Amount)? mark, float whole, float width)
        {
            whole = Mathf.Max(1f, whole);
            float Of(float amount) => Mathf.Round(width * Mathf.Clamp01(amount / whole));
            TacSimPanelColumn.Stand(_track.rectTransform, 0f, 0f, width, BarHeight);
            float sum = 0f, from = 0f;
            for (int i = 0; i < Mathf.Max(_parts.Count, parts.Count); i++)
            {
                if (i == _parts.Count)
                {
                    _parts.Add(Part($"{PartName}{i}", Color.white));
                    // The mark lies over all of them.
                    _mark.transform.SetAsLastSibling();
                    _point.transform.SetAsLastSibling();
                }
                TacSimKitWords.Switch(_parts[i], i < parts.Count);
                if (i >= parts.Count) continue;
                sum += parts[i].Amount;
                Fill(_parts[i], parts[i].Kind);
                TacSimPanelColumn.Stand(_parts[i].rectTransform, from, 0f, Of(sum) - from, BarHeight);
                from = Of(sum);
            }
            TacSimKitWords.Switch(_mark, mark != null);
            TacSimKitWords.Switch(_point, mark != null);
            if (mark is { } at)
            {
                float x1 = Mathf.Clamp(Of(at.Amount) - MarkWidth / 2f, 0f, Mathf.Max(0f, width - MarkWidth)), over = (MarkHeight - BarHeight) / 2f;
                TacSimPanelColumn.Stand(_mark.rectTransform, x1, -over, MarkWidth, MarkHeight);
                TacSimPanelColumn.Stand(_point.rectTransform, x1 + MarkWidth / 2f - Point / 2f, -over - Point / 2f, Point, Point / 2f);
            }

            float x = 0f, y = BarHeight + LegendGap;
            int used = 0;
            void Say(string words, string says, float signWide, float signHigh, TacSimKitBarKind? kind)
            {
                if (used == _legend.Count) _legend.Add(Make());
                var entry = _legend[used++];
                Fill(entry.Sign, kind ?? TacSimKitBarKind.Solid);
                if (kind == null) entry.Sign.color = TacSimPalette.Cyan;
                entry.Words.text = words;
                entry.Figure.text = says;
                float wide = Mathf.Ceil(entry.Words.preferredWidth), figure = Mathf.Ceil(entry.Figure.preferredWidth), all = signWide + SignGap + wide + WordGap + figure;
                if (x > 0f && x + all > width) (x, y) = (0f, y + LegendLine);
                TacSimPanelColumn.Stand(entry.Sign.rectTransform, x, y + Mathf.Floor((LegendLine - signHigh) / 2f), signWide, signHigh);
                TacSimPanelColumn.Stand(entry.Words.rectTransform, x + signWide + SignGap, y, wide, LegendLine);
                TacSimPanelColumn.Stand(entry.Figure.rectTransform, x + signWide + SignGap + wide + WordGap, y, figure, LegendLine);
                x += all + Between;
            }
            foreach (var part in parts) Say(part.Words, part.Figure, 10f, 6f, part.Kind);
            if (mark is { } its) Say(its.Words, its.Figure, 2f, 10f, null);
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

        /// <summary>
        /// Stripes of about 3 and 3 that lean to the right, in the color of a solid part and in one half as bright. The picture repeats. The bar of a
        /// flight has them too.
        /// </summary>
        /// <param name="mirrored">They lean to the left.</param>
        /// <param name="dark">For what is still ahead: in a color near that of the track.</param>
        internal static Sprite Hatch(bool mirrored, bool dark)
        {
            int at = (mirrored ? 1 : 0) + (dark ? 2 : 0);
            if (Hatches[at] != null) return Hatches[at];
            const int size = Period * Fine;
            Color light = dark ? TacSimPalette.Raised(0.40f) : TacSimPalette.TextSecondary, between = dark ? TacSimPalette.Track : TacSimPalette.Mix(TacSimPalette.TextSecondary, 0.5f, TacSimPalette.PanelSolid);
            return Hatches[at] = Draw("ChartHatch", size, size, TextureWrapMode.Repeat, 100f * Fine, (x, y) =>
            {
                float along = Mathf.Repeat(mirrored ? x + y : x - y, size) / size;
                // An edge of one pixel on both sides of a stripe.
                float covered = Mathf.Clamp01((0.25f - Mathf.Abs(along - 0.25f)) * size + 0.5f) + Mathf.Clamp01((0.25f - Mathf.Abs(along - 1.25f)) * size + 0.5f);
                return TacSimPalette.Mix(light, Mathf.Clamp01(covered), between);
            });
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
