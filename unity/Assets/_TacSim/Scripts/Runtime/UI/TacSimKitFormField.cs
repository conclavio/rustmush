using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A field of a form: a label, any control under it, and a quiet hint under that. Its owner puts the controls in <see cref="Root"/>, at
    /// <see cref="ControlTop"/>.
    /// </summary>
    internal sealed class TacSimKitFormField
    {
        /// <summary>Where the control begins, how high it is, and what lies between two fields.</summary>
        internal const float ControlTop = LabelHigh + Gap, Control = 36f, Between = 8f;
        private const float LabelHigh = 14f, Gap = 5f, HintLine = 16f;

        private readonly Text _label, _hint;

        internal TacSimKitFormField(Transform parent, string name, Font font)
        {
            Root = TacSimBarParts.Box(parent, name);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _label = TacSimBarParts.Word(Root, font, string.Empty, 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_label, TacSimFace.Label);
            _hint = TacSimBarParts.Word(Root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            _hint.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_hint);
        }

        internal RectTransform Root { get; }

        /// <summary>The label and the hint as they read, for the tests.</summary>
        internal string Shown => _hint.gameObject.activeSelf ? $"{_label.text} | {_hint.text}" : _label.text;

        /// <param name="hint">Under the control, or null.</param>
        /// <param name="isWrong">The hint says what is wrong with what stands there, and is as light as a reason.</param>
        /// <returns>The height of all of it.</returns>
        internal float LayOut(string label, string hint, float x, float y, float width, float control = Control, bool isWrong = false)
        {
            _label.text = (label ?? string.Empty).ToUpperInvariant();
            TacSimKitWords.Stand(_label.rectTransform, 0f, 0f, width, LabelHigh);
            float high = ControlTop + control;
            bool any = !string.IsNullOrEmpty(hint);
            TacSimKitWords.Switch(_hint, any);
            if (any)
            {
                float words = HintLine * TacSimKitWords.Lines(_hint, hint, width);
                _hint.color = isWrong ? TacSimPalette.TextOverWorld : TacSimPalette.TextMuted;
                TacSimKitWords.Stand(_hint.rectTransform, 0f, high + Gap, width, words);
                high += Gap + words;
            }
            TacSimPanelColumn.Stand(Root, x, y, width, high);
            return high;
        }
    }
}
