using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What the line and the words of a state pill say beside the word itself.</summary>
    internal enum TacSimKitTone
    {
        Plain,
        /// <summary>It goes on right now, or is the next.</summary>
        Live,
        Good, Bad,
        /// <summary>Nobody knows yet: its line has gaps.</summary>
        Open
    }

    /// <summary>The state of a row in one or two words: a small pill with a line, which takes no press. It is drawn in capitals.</summary>
    internal sealed class TacSimKitTag
    {
        internal const float Height = 20f;
        private const float Pad = 8f;

        private readonly TacSimChrome _chrome;
        private readonly Text _text;

        internal TacSimKitTag(Transform parent, Font font)
        {
            Root = TacSimLogPanel.Framed(parent, "Tag", Height / 2f, TacSimBarParts.Clear, TacSimPalette.ControlBorder);
            Root.GetComponent<Image>().raycastTarget = false;
            _chrome = Root.GetComponent<TacSimChrome>();
            _text = TacSimBarParts.Word(Root, font, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleCenter, TacSimPalette.TextSecondary);
            TacSimFonts.Wear(_text, TacSimFace.Label);
            TacSimBarParts.Place(_text.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        }

        internal RectTransform Root { get; }
        internal float Width { get; private set; }
        /// <summary>As its owner wrote it, or empty while it is not there.</summary>
        internal string Says { get; private set; } = string.Empty;

        /// <returns>Its width, and 0 without words: then it is not there.</returns>
        internal float Show(string words, TacSimKitTone tone)
        {
            Says = words ?? string.Empty;
            TacSimKitWords.Switch(Root, Says.Length > 0);
            if (Says.Length == 0) return Width = 0f;
            var ink = InkOf(tone);
            _text.text = Says.ToUpperInvariant();
            _text.color = ink;
            var line = tone == TacSimKitTone.Plain ? TacSimPalette.Raised(0.30f) : tone == TacSimKitTone.Open ? TacSimPalette.ControlBorder : ink;
            _chrome.Wear(new TacSimSkin(new Color(0f, 0f, 0f, 0f), line), dashed: tone == TacSimKitTone.Open);
            return Width = Mathf.Ceil(_text.preferredWidth) + 2f * Pad;
        }

        internal void Stand(float x, float y) => TacSimPanelColumn.Stand(Root, x, y, Width, Height);

        private static Color InkOf(TacSimKitTone tone)
        {
            switch (tone)
            {
                case TacSimKitTone.Live: return TacSimPalette.Cyan;
                case TacSimKitTone.Good: return TacSimPalette.Green;
                case TacSimKitTone.Bad: return TacSimPalette.Red;
                case TacSimKitTone.Open: return TacSimPalette.TextMuted;
                default: return TacSimPalette.TextSecondary;
            }
        }
    }
}
