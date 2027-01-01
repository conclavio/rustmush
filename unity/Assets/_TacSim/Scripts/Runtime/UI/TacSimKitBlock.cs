using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A raised card that is a part of a page: a label, with a small button at its right end if it has one, what its owner writes under it, and a
    /// <see cref="TacSimKitFoot"/> at its lower edge. Its owner writes all of it anew at each draw, in this order: <see cref="Begin"/>, <see cref="Label"/>,
    /// <see cref="Beside"/>, its own lines with <see cref="Pen"/> from <see cref="Y"/> on, the buttons of the <see cref="Foot"/>, <see cref="High"/>, and
    /// <see cref="Place"/>. Nothing on it scrolls.
    /// </summary>
    internal sealed class TacSimKitBlock
    {
        /// <summary>The air at all sides.</summary>
        internal const float Pad = 16f;
        internal const string BesideName = "Beside";
        private const float LabelHigh = 14f, UnderLabel = 8f, UnderLine = 6f, UnderBody = 12f, LeastGap = 12f;

        private readonly TacSimKitDesk _desk;
        private readonly TacSimKitButton _beside;
        private float _width, _labelWide, _labelAt, _footHigh;
        private bool _hasBeside;

        /// <param name="name">Its name in the scene. Its buttons have it too, with the id of their act behind it.</param>
        internal TacSimKitBlock(RectTransform into, string name, Font font, TacSimKitDesk desk)
        {
            _desk = desk;
            Root = TacSimLogPanel.Framed(into, name, 5f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            Root.GetComponent<Image>().raycastTarget = false;
            Pen = new TacSimPagePen(Root, font);
            Foot = new TacSimKitFoot(Root, $"{name}_", font, desk, Pen);
            _beside = new TacSimKitButton(Root, $"{name}_{BesideName}", font, desk, TacSimKitButton.InTable, ownLine: false, listens: false) { OnRaised = true };
            Hide();
        }

        internal RectTransform Root { get; }
        /// <summary>It writes from the upper left corner of the card. The air at the sides is <see cref="Pad"/>.</summary>
        internal TacSimPagePen Pen { get; }
        internal TacSimKitFoot Foot { get; }
        /// <summary>The width between the air at both sides.</summary>
        internal float Room => Mathf.Max(0f, _width - 2f * Pad);
        /// <summary>How far down the next line stands. The label and the button beside it move it, and so does the owner with each line of its own.</summary>
        internal float Y { get; set; }
        /// <summary>All that it says, a line each.</summary>
        internal string Words => Root.gameObject.activeSelf ? string.Join("\n", Pen.Says) : string.Empty;
        /// <summary>The button with this act in the head or in the foot, or null.</summary>
        internal TacSimKitButton ButtonOf(string id) => _hasBeside && _beside.Id == id ? _beside : Foot.ButtonOf(id);

        internal void Hide() => TacSimKitWords.Switch(Root, false);

        internal void Begin(float width)
        {
            TacSimKitWords.Switch(Root, true);
            _width = width;
            Y = _labelAt = Pad;
            _labelWide = _footHigh = 0f;
            _hasBeside = false;
            Pen.Begin();
            Foot.Begin();
        }

        /// <summary>The caption of the card, or of a part of it.</summary>
        internal void Label(string words)
        {
            _labelAt = Y;
            _labelWide = Pen.WidthOf(words.ToUpperInvariant(), 11, TacSimFace.Label);
            Pen.Label(words, Pad, Y);
            Y += LabelHigh + UnderLabel;
        }

        /// <summary>
        /// A button at the right end of the label, and on a line under it where it has no room. Beside the label it takes no height, so nothing moves when it
        /// comes or goes. Its sentence, if it has one, stands under it. One for each card at most.
        /// </summary>
        /// <param name="act">Null for none.</param>
        internal void Beside(TacSimAct act)
        {
            if (act == null || !act.Offered) return;
            _hasBeside = true;
            float wide = Mathf.Min(_beside.WidthFor(act), Room), high = TacSimKitButton.InTable;
            _beside.Show(act, wide);
            Pen.Says.Add(_beside.Says);
            bool fits = _labelWide + LeastGap + wide <= Room;
            float top = fits ? _labelAt - (high - LabelHigh) / 2f : _labelAt + LabelHigh + UnderLine;
            _beside.Root.anchoredPosition = new Vector2(fits ? _width - Pad - wide : Pad, -top);
            if (!fits) Y = top + high + UnderLabel;
            if (_beside.Line.Length == 0 || !Foot.SaysWhyNot && _beside.Line == _desk.WhyNot) return;
            Y += Pen.Line(_beside.Line, _beside.State == TacSimKitState.Armed ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Reason, Pad, Y, Room) + UnderLabel;
        }

        /// <summary>
        /// How high the card has to be, with the foot and with room for the sentence of a second press in it, which it has before the press: so a card of this
        /// height never grows under the mouse. Ask after the last line and the last button.
        /// </summary>
        internal float High()
        {
            _footHigh = Foot.High(Room);
            return Y + (_footHigh > 0f ? UnderBody + _footHigh + Foot.RoomForDeed() : 0f) + Pad;
        }

        /// <summary>Puts it so far from the upper left corner of what it is in, with its foot at its lower edge, and ends the draw. <see cref="High"/> was asked right before.</summary>
        /// <param name="height">At least <see cref="High"/>, such as that of a higher card beside it.</param>
        internal void Place(float x, float y, float height)
        {
            TacSimPanelColumn.Stand(Root, x, y, _width, height);
            Foot.Lay(Pad, height - Pad - _footHigh);
            if (!_hasBeside) _beside.Show(null);
            Pen.End();
        }
    }
}
