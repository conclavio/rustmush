using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The card at the top of the right column of the ship bay: the order that the bay works on, with the time that is left and the one act that is on
    /// then, or that nothing needs doing.
    /// </summary>
    internal sealed class TacSimBayOrderCard
    {
        internal const string Name = "BayCard", Kicker = "Work under way";
        private const float TitleLine = 24f, UnderTitle = 2f, UnderLine = 10f, BarHigh = 6f, OverBar = 6f, UnderBar = 2f, Whole = 88f;

        private readonly TacSimKitBlock _block;

        internal TacSimBayOrderCard(RectTransform into, Font font, TacSimKitDesk desk) => _block = new TacSimKitBlock(into, Name, font, desk) { Foot = { SaysWhyNot = false } };

        internal string Words => _block.Words;
        internal TacSimKitButton ButtonOf(string id) => _block.Root.gameObject.activeSelf ? _block.ButtonOf(id) : null;
        internal void Hide() => _block.Hide();

        /// <returns>Its height.</returns>
        internal float Show(TacSimBayOrder order, float x, float y, float width)
        {
            _block.Begin(width);
            _block.Label(Kicker);
            var pen = _block.Pen;
            _block.Y += pen.Text(order.Title, TacSimKitBlock.Pad, _block.Y, _block.Room, 18, TacSimFace.Title, line: TitleLine) + UnderTitle;
            _block.Y += pen.Text(order.Line, TacSimKitBlock.Pad, _block.Y, _block.Room, ink: TacSimPalette.TextMuted) + UnderLine;
            _block.Y += pen.Text(order.Time, TacSimKitBlock.Pad, _block.Y, _block.Room);
            if (order.Share is { } share)
            {
                _block.Y += OverBar;
                pen.Box(TacSimKitBlock.Pad, _block.Y, _block.Room, BarHigh, TacSimPalette.Track);
                float full = Mathf.Round(_block.Room * Mathf.Clamp01(share));
                if (full > 0f) pen.Box(TacSimKitBlock.Pad, _block.Y, full, BarHigh, TacSimPalette.TextSecondary);
                _block.Y += BarHigh + UnderBar;
            }
            _block.Foot.Button(order.Cancel, height: TacSimKitButton.InCard);
            _block.Foot.Why(order.Refused, TacSimKitLine.Tone.Refused);
            // It says why all else on the page is off, and its words name the act over it.
            _block.Foot.Why(order.Why);
            float high = _block.High();
            _block.Place(x, y, high);
            return high;
        }

        /// <param name="walk">The way to the workshop, or null.</param>
        internal float ShowWhole(string label, TacSimAct walk, float x, float y, float width)
        {
            _block.Begin(width);
            _block.Label(label);
            _block.Beside(walk);
            _block.Y += _block.Pen.Text(TacSimBayTable.NothingToDo, TacSimKitBlock.Pad, _block.Y, _block.Room, 18, TacSimFace.Title, line: TitleLine);
            float high = Mathf.Max(Whole, _block.High());
            _block.Place(x, y, high);
            return high;
        }
    }
}
