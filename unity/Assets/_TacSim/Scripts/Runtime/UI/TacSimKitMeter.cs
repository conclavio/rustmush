using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A bar with its name and its figure over it, such as the points of a section. A second part can say what work brings back, with words of its own
    /// under the bar. Of what nobody told it has a dashed track and no fill, and never one that looks empty or full.
    /// </summary>
    internal sealed class TacSimKitMeter
    {
        internal const float Track = 10f, Height = TextLine + UnderText + Track;
        internal const string Name = "Meter", TrackName = "MeterTrack", FillName = "MeterFill", MoreName = "MeterMore";
        internal const string Unknown = "unknown";
        private const float TextLine = 17f, UnderText = 6f, Gap = 10f, WordGap = 6f, UnderTrack = 4f, SmallLine = 16f, Radius = 2f;

        private readonly Text _name, _figure, _word, _more;
        private readonly TacSimChrome _track;
        private readonly Image _fill, _hatch;

        internal TacSimKitMeter(Transform parent, Font font)
        {
            Root = TacSimKitChoices.Root(parent, Name);
            Text Word(int size, TacSimFace face, Color ink)
            {
                var text = TacSimBarParts.Word(Root, font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, TextAnchor.UpperLeft, ink);
                TacSimFonts.Wear(text, face);
                TacSimKitWords.OpenLines(text);
                return text;
            }
            _name = Word(13, TacSimFace.Body, TacSimPalette.Text);
            _figure = Word(13, TacSimFace.Number, TacSimPalette.Text);
            _word = Word(12, TacSimFace.Body, TacSimPalette.TextMuted);
            _more = Word(12, TacSimFace.Body, TacSimPalette.TextMuted);
            _more.horizontalOverflow = HorizontalWrapMode.Wrap;
            var track = TacSimLogPanel.Framed(Root, TrackName, Radius, TacSimPalette.Track, TacSimBarParts.Clear);
            TrackRoot = track;
            _track = track.GetComponent<TacSimChrome>();
            _hatch = Box(MoreName);
            _hatch.sprite = TacSimKitBar.Hatch(mirrored: false, dark: false);
            _hatch.type = Image.Type.Tiled;
            _hatch.color = Color.white;
            _fill = Box(FillName);
            _fill.color = TacSimPalette.TextSecondary;
        }

        internal RectTransform Root { get; }
        private RectTransform TrackRoot { get; }
        /// <summary>All of it as it reads.</summary>
        internal string Says { get; private set; } = string.Empty;
        /// <summary>Nobody told how full it is.</summary>
        internal bool IsUnknown { get; private set; }

        private Image Box(string name)
        {
            var image = TacSimBarParts.Box(Root, name).gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            return image;
        }

        /// <param name="figure">`200 of 1,350`. Nothing reads `unknown`.</param>
        /// <param name="share01">How full it is, or null for what nobody told: the track is dashed then, also when there is a figure.</param>
        /// <param name="more01">How full it is with the second part, or null for none.</param>
        /// <param name="moreWords">What the second part is, whole and under the bar: a hatch says nothing by itself.</param>
        /// <param name="word">A quiet word behind the figure, such as a state.</param>
        /// <returns>Its height.</returns>
        internal float Show(string name, string figure, float? share01, float? more01, string moreWords, float width, string word = null)
        {
            IsUnknown = share01 == null;
            bool hasFigure = !string.IsNullOrEmpty(figure), hasWord = !string.IsNullOrEmpty(word), hasMore = share01 is { } from && more01 > from && !string.IsNullOrEmpty(moreWords);
            _figure.text = hasFigure ? figure : Unknown;
            _figure.color = hasFigure ? TacSimPalette.Text : TacSimPalette.TextOff;
            _word.text = word ?? string.Empty;
            float its = Mathf.Ceil(_figure.preferredWidth), behind = hasWord ? WordGap + Mathf.Ceil(_word.preferredWidth) : 0f, room = Mathf.Max(0f, width - its - behind - Gap);
            _name.text = TacSimKitWords.Cut(name, room, words =>
            {
                _name.text = words;
                return Mathf.Ceil(_name.preferredWidth);
            });
            Says = string.Join(" ", new[] { name, _figure.text, word, hasMore ? moreWords : null }.Where(one => !string.IsNullOrEmpty(one)));
            TacSimPanelColumn.Stand(_name.rectTransform, 0f, 0f, room, TextLine);
            TacSimPanelColumn.Stand(_figure.rectTransform, width - its - behind, 0f, its, TextLine);
            TacSimKitWords.Switch(_word, hasWord);
            TacSimPanelColumn.Stand(_word.rectTransform, width - behind + WordGap, 1f, Mathf.Max(0f, behind - WordGap), TextLine - 1f);

            const float top = TextLine + UnderText;
            TacSimPanelColumn.Stand(TrackRoot, 0f, top, width, Track);
            _track.Wear(IsUnknown ? new TacSimSkin(TacSimBarParts.Clear, TacSimPalette.Raised(0.40f)) : new TacSimSkin(TacSimPalette.Track, TacSimBarParts.Clear), IsUnknown);
            float full = Mathf.Round(width * Mathf.Clamp01(share01 ?? 0f)), end = hasMore ? Mathf.Round(width * Mathf.Clamp01(more01.Value)) : full;
            TacSimKitWords.Switch(_fill, full > 0f);
            TacSimPanelColumn.Stand(_fill.rectTransform, 0f, top, full, Track);
            TacSimKitWords.Switch(_hatch, end > full);
            TacSimPanelColumn.Stand(_hatch.rectTransform, full, top, end - full, Track);

            float high = Height;
            TacSimKitWords.Switch(_more, hasMore);
            if (hasMore)
            {
                float words = SmallLine * TacSimKitWords.Lines(_more, moreWords, width);
                TacSimPanelColumn.Stand(_more.rectTransform, 0f, high + UnderTrack, width, words);
                high += UnderTrack + words;
            }
            var size = new Vector2(width, high);
            if (Root.sizeDelta != size) Root.sizeDelta = size;
            return high;
        }
    }
}
