using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A green disk with what is done or ready behind it, such as `Ready to leave`. It wraps.</summary>
    internal sealed class TacSimKitVerdict
    {
        internal const float LineHeight = 20f;
        private const float Disk = 14f, Gap = 8f;

        private readonly Image _disk;
        private readonly Text _text;

        internal TacSimKitVerdict(Transform parent, Font font)
        {
            Root = TacSimBarParts.Box(parent, "Verdict");
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _disk = TacSimPanelShapes.Put(Root, TacSimPanelShape.Disc, Disk, TacSimPalette.Green);
            _text = TacSimBarParts.Word(Root, font, string.Empty, 14, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.Green);
            TacSimFonts.Wear(_text, TacSimFace.Strong);
            TacSimKitWords.OpenLines(_text);
            _text.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.Switch(Root, false);
        }

        internal RectTransform Root { get; }

        /// <returns>Its height, and 0 for empty words: then it is not there.</returns>
        internal float Show(string words, float width)
        {
            bool any = !string.IsNullOrEmpty(words);
            TacSimKitWords.Switch(Root, any);
            if (!any) return 0f;
            float room = width - Disk - Gap, high = LineHeight * TacSimKitWords.Lines(_text, words, room);
            TacSimKitWords.Stand(_disk.rectTransform, 0f, (LineHeight - Disk) / 2f, Disk, Disk);
            // The letters of a line of 20 stand in its middle.
            TacSimKitWords.Stand(_text.rectTransform, Disk + Gap, 1f, room, high);
            Root.sizeDelta = new Vector2(width, high);
            return high;
        }
    }
}
