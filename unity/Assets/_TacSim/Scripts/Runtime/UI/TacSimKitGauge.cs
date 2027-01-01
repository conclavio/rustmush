using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A figure under its name, with a thin bar under it that fills: a hull, a heat, a charge. One without a share, such as a number of decoys, has no bar.</summary>
    internal sealed class TacSimKitGauge
    {
        internal const float Height = 44f;
        internal const string Name = "Gauge", TrackName = "GaugeTrack", FillName = "GaugeFill";
        private const float NameLine = 14f, ValueTop = 18f, ValueLine = 18f, BarHeight = 4f;

        private readonly Text _name, _figure, _words;
        private readonly Image _track, _fill;

        internal TacSimKitGauge(Transform parent, Font font)
        {
            Root = TacSimKitChoices.Root(parent, Name);
            _name = TacSimBarParts.Word(Root, font, string.Empty, 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_name, TacSimFace.Label);
            _figure = TacSimBarParts.Word(Root, font, string.Empty, 14, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            TacSimFonts.Wear(_figure, TacSimFace.Number);
            _words = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _track = Box(TrackName, TacSimPalette.Track);
            _fill = Box(FillName, TacSimPalette.Text);
        }

        internal RectTransform Root { get; }
        internal string Says { get; private set; } = string.Empty;

        private Image Box(string name, Color color)
        {
            var image = TacSimBarParts.Box(Root, name).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        /// <param name="value">`91%`, or words such as `Standard`. Nothing takes the gauge off the screen: what nobody told has none.</param>
        /// <param name="share01">How full the bar is, or null for no bar.</param>
        /// <param name="tone"><see cref="TacSimKitTone.Bad"/> is red. The words of the owner have to say it as well.</param>
        /// <param name="isWords">The value is a word and no figure.</param>
        /// <returns>Its height, which is the same without a bar, and 0 without a value.</returns>
        internal float Show(string name, string value, float? share01, TacSimKitTone tone, bool isWords, float width)
        {
            bool isThere = !string.IsNullOrEmpty(value);
            TacSimKitWords.Switch(Root, isThere);
            Says = isThere ? $"{name} {value}" : string.Empty;
            if (!isThere) return 0f;
            var (shown, other) = isWords ? (_words, _figure) : (_figure, _words);
            var ink = tone == TacSimKitTone.Bad ? TacSimPalette.Red : TacSimPalette.Text;
            _name.text = name.ToUpperInvariant();
            (shown.text, shown.color) = (value, ink);
            TacSimKitWords.Switch(shown, true);
            TacSimKitWords.Switch(other, false);
            TacSimKitWords.Stand(_name.rectTransform, 0f, 0f, width, NameLine);
            TacSimKitWords.Stand(shown.rectTransform, 0f, ValueTop, width, ValueLine);
            TacSimKitWords.Switch(_track, share01 != null);
            float full = Mathf.Round(width * Mathf.Clamp01(share01 ?? 0f));
            TacSimKitWords.Switch(_fill, full > 0f);
            TacSimKitWords.Stand(_track.rectTransform, 0f, Height - BarHeight, width, BarHeight);
            TacSimKitWords.Stand(_fill.rectTransform, 0f, Height - BarHeight, full, BarHeight);
            _fill.color = ink;
            var size = new Vector2(width, Height);
            if (Root.sizeDelta != size) Root.sizeDelta = size;
            return Height;
        }
    }
}
