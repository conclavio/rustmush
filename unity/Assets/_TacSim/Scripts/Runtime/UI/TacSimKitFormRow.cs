using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A row of a form: a label at the left, a control beside it, and a quiet hint behind that. The control is its owner's, and hangs from
    /// <see cref="Root"/> or from anything else: this says where it goes.
    /// </summary>
    internal sealed class TacSimKitFormRow
    {
        internal const float LabelWidth = 104f, ControlHeight = 36f;
        /// <summary>Between the control and the hint, and the least width that the hint stands beside it with.</summary>
        internal const float HintGap = 12f, LeastHint = 120f;
        private const float HintLine = 16f, UnderControl = 5f, LabelLine = 14f;

        private readonly Text _label, _hint;

        internal TacSimKitFormRow(Transform parent, string name, Font font)
        {
            Root = TacSimKitChoices.Root(parent, name);
            _label = TacSimBarParts.Word(Root, font, string.Empty, 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_label, TacSimFace.Label);
            _hint = TacSimBarParts.Word(Root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            _hint.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_hint);
        }

        internal RectTransform Root { get; }
        /// <summary>The label and the hint as they read.</summary>
        internal string Shown => _hint.gameObject.activeSelf ? $"{_label.text} | {_hint.text}" : _label.text;

        /// <summary>Puts the label, the control and the hint in their places. The hint is whole: with less room than it needs it wraps, and with too little it goes under the control.</summary>
        /// <param name="control">Null for one that the owner puts there itself.</param>
        /// <param name="hint">Null for none.</param>
        /// <param name="controlHeight">Of the control. The label stands beside its middle.</param>
        /// <returns>The height of the row.</returns>
        internal float LayOut(string label, RectTransform control, float controlWidth, string hint, float x, float y, float width, float controlHeight = ControlHeight)
        {
            _label.text = (label ?? string.Empty).ToUpperInvariant();
            TacSimPanelColumn.Stand(_label.rectTransform, 0f, Mathf.Floor((controlHeight - LabelLine) / 2f), LabelWidth, LabelLine);
            if (control != null)
            {
                // Its own size stays, since the control has laid itself out.
                if (control.parent == Root) control.anchoredPosition = new Vector2(LabelWidth, 0f);
                else control.anchoredPosition = new Vector2(x + LabelWidth, -y);
            }
            float high = controlHeight;
            bool any = !string.IsNullOrEmpty(hint);
            TacSimKitWords.Switch(_hint, any);
            if (any)
            {
                float left = LabelWidth + controlWidth + HintGap, room = width - left;
                bool beside = room >= LeastHint;
                if (!beside) (left, room) = (LabelWidth, width - LabelWidth);
                float words = HintLine * TacSimKitWords.Lines(_hint, hint, room);
                float top = beside ? Mathf.Max(0f, Mathf.Floor((controlHeight - words) / 2f)) : controlHeight + UnderControl;
                TacSimPanelColumn.Stand(_hint.rectTransform, left, top, room, words);
                high = Mathf.Max(high, top + words);
            }
            TacSimPanelColumn.Stand(Root, x, y, width, high);
            return high;
        }
    }
}
