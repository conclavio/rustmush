using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// What the drive does over a whole flight, in any number of parts: burn is hatched one way, brake the other, and a coast is flat. All that is
    /// over is light, all that is ahead is dark, also within a part, and a mark stands between the two. Each leg stands apart from the next one.
    /// </summary>
    internal sealed class TacSimKitFlightBar
    {
        internal const float BarHeight = 14f, WordsGap = 9f, WordsLine = 16f;
        /// <summary>The names of its parts in the scene: a part that is over, one that is ahead, and the mark.</summary>
        internal const string OverName = "Over_", AheadName = "Ahead_", MarkName = "Mark";
        private const float LegGap = 2f, MarkWidth = 2f, MarkHeight = 26f, Point = 8f, WordAir = 6f;

        private readonly Font _font;
        private readonly Image _mark, _point;
        private readonly List<Image> _over = new List<Image>(), _ahead = new List<Image>();
        private readonly List<Text> _words = new List<Text>();

        internal TacSimKitFlightBar(Transform parent, Font font)
        {
            _font = font;
            Root = TacSimKitChoices.Root(parent, "FlightBar");
            _mark = Box(MarkName, TacSimPalette.Cyan);
            _point = Box("MarkPoint", TacSimPalette.Cyan);
            _point.sprite = Down;
        }

        internal RectTransform Root { get; }

        /// <summary>The words under its parts, for the tests.</summary>
        internal string Shown => string.Join(" | ", _words.Where(text => text.gameObject.activeSelf).Select(text => text.text));

        private Image Box(string name, Color color)
        {
            var image = TacSimBarParts.Box(Root, name).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>Where each leg ends, as shares of the flight: a leg ends with its brake, and the next one burns again.</summary>
        internal static List<float> LegsOf(IReadOnlyList<(TacSimFlight.Part Kind, float From, float Until)> parts)
        {
            var ends = new List<float>();
            for (int i = 1; i < parts.Count; i++)
                if (parts[i - 1].Kind == TacSimFlight.Part.Brake) ends.Add(parts[i].From);
            ends.Add(1f);
            return ends;
        }

        /// <param name="parts">In order, each from and until which share of the flight. Null or none: nobody knows what the drive does, and each leg is one plain piece without words.</param>
        /// <param name="legs">Where each leg ends, as shares. Null for one leg.</param>
        /// <param name="progress">How much is over, or null for no mark, as for a ship that goes no further.</param>
        /// <param name="passed">Without a mark: how much of it is light all the same, such as the legs that a wreck has behind it. Null for none.</param>
        /// <returns>Its height, with the words under it when there are parts.</returns>
        internal float Show(IReadOnlyList<(TacSimFlight.Part Kind, float From, float Until)> parts, IReadOnlyList<float> legs, float? progress, float width, float? passed = null)
        {
            legs = legs == null || legs.Count == 0 ? new[] { 1f } : legs;
            bool isPlain = parts == null || parts.Count == 0;
            var pieces = isPlain
                ? legs.Select((end, at) => ((TacSimFlight.Part?)null, From: at == 0 ? 0f : legs[at - 1], Until: end)).ToList()
                : parts.Select(part => ((TacSimFlight.Part?)part.Kind, part.From, part.Until)).ToList();
            float X(float share) => Mathf.Round(width * Mathf.Clamp01(share));
            float mark = (progress ?? passed) is { } at01 ? X(at01) : 0f;
            for (int i = 0; i < Mathf.Max(pieces.Count, _over.Count); i++)
            {
                if (i == _over.Count)
                {
                    _over.Add(Box($"{OverName}{i}", Color.white));
                    _ahead.Add(Box($"{AheadName}{i}", Color.white));
                    _words.Add(TacSimBarParts.Word(Root, _font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted));
                    _mark.transform.SetAsLastSibling();
                    _point.transform.SetAsLastSibling();
                }
                bool isUsed = i < pieces.Count;
                if (!isUsed)
                {
                    foreach (var part in new Component[] { _over[i], _ahead[i], _words[i] }) TacSimKitWords.Switch(part, false);
                    continue;
                }
                var (kind, from, until) = pieces[i];
                float left = X(from), right = X(until);
                // The gap is taken from the end of a leg, and not from the last one.
                if (until < 1f && legs.Any(end => Mathf.Approximately(end, until))) right = Mathf.Max(left, right - LegGap);
                float split = Mathf.Clamp(mark, left, right);
                Put(_over[i], kind, isDark: false, left, split);
                Put(_ahead[i], kind, isDark: true, split, right);
                string says = kind == TacSimFlight.Part.Burn ? "Burn" : kind == TacSimFlight.Part.Coast ? "Coast" : kind == TacSimFlight.Part.Brake ? "Brake" : string.Empty;
                var words = _words[i];
                words.text = says;
                float wide = says.Length == 0 ? 0f : Mathf.Ceil(words.preferredWidth);
                // A word that would reach under the next part is left out.
                bool fits = wide > 0f && (wide + WordAir <= right - left || i == pieces.Count - 1 && wide <= right - left);
                TacSimKitWords.Switch(words, fits);
                if (fits) TacSimPanelColumn.Stand(words.rectTransform, left, BarHeight + WordsGap, wide, WordsLine);
            }
            TacSimKitWords.Switch(_mark, progress != null);
            TacSimKitWords.Switch(_point, progress != null);
            if (progress != null)
            {
                float x = Mathf.Clamp(mark - MarkWidth / 2f, 0f, Mathf.Max(0f, width - MarkWidth)), over = (MarkHeight - BarHeight) / 2f;
                TacSimPanelColumn.Stand(_mark.rectTransform, x, -over, MarkWidth, MarkHeight);
                TacSimPanelColumn.Stand(_point.rectTransform, x + MarkWidth / 2f - Point / 2f, -over - Point / 2f, Point, Point / 2f);
            }
            float height = isPlain ? BarHeight : BarHeight + WordsGap + WordsLine;
            var size = new Vector2(width, height);
            if (Root.sizeDelta != size) Root.sizeDelta = size;
            return height;
        }

        private static Sprite _down;
        /// <summary>A small triangle that points down, as over the mark of <see cref="TacSimKitBar"/>.</summary>
        private static Sprite Down
        {
            get
            {
                if (_down != null) return _down;
                const int wide = 32, high = 16;
                var texture = new Texture2D(wide, high, TextureFormat.RGBA32, false) { name = "FlightPoint", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                var pixels = new Color32[wide * high];
                for (int y = 0; y < high; y++)
                    for (int x = 0; x < wide; x++) pixels[y * wide + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(y + 1.5f - Mathf.Abs(x + 0.5f - wide / 2f)));
                texture.SetPixels32(pixels);
                texture.Apply(false, false);
                return _down = Sprite.Create(texture, new Rect(0f, 0f, wide, high), new Vector2(0.5f, 0.5f), 100f);
            }
        }

        private static void Put(Image image, TacSimFlight.Part? kind, bool isDark, float from, float until)
        {
            bool isThere = until - from > 0.01f;
            TacSimKitWords.Switch(image, isThere);
            if (!isThere) return;
            bool isFlat = kind == null || kind == TacSimFlight.Part.Coast;
            image.sprite = isFlat ? null : TacSimKitBar.Hatch(mirrored: kind == TacSimFlight.Part.Brake, dark: isDark);
            image.type = isFlat ? Image.Type.Simple : Image.Type.Tiled;
            image.color = !isFlat ? Color.white : isDark ? TacSimPalette.Track : TacSimPalette.TextSecondary;
            TacSimPanelColumn.Stand(image.rectTransform, from, 0f, until - from, BarHeight);
        }
    }
}
