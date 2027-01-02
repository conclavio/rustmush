using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The charter of the Co-op as a card on the page `Ship` (board 12-3): what it takes, how much is saved for the buyout, and the button that buys the ship.
    /// One that is over is a single line with its state. What it says is in <see cref="TacSimShipRows.CharterOf"/>.
    /// </summary>
    internal sealed class TacSimCharterCard
    {
        internal const string Name = "ShipCharter", Label = "Charter of the Co-op";
        private const float RowHigh = 24f, UnderLine = 10f, UnderBar = 10f, TagUp = 3f, Gap = 12f;

        private readonly TacSimKitBlock _block;
        private readonly TacSimKitMeter _saved;
        private readonly TacSimKitTag _state;

        internal TacSimCharterCard(RectTransform into, Font font, TacSimKitDesk desk)
        {
            _block = new TacSimKitBlock(into, Name, font, desk) { Foot = { SaysWhyNot = false } };
            _saved = new TacSimKitMeter(_block.Root, font);
            _state = new TacSimKitTag(_block.Root, font);
        }

        internal string Words => _block.Words;
        internal TacSimKitMeter Saved => _saved;
        internal TacSimKitTag State => _state;
        internal void Hide() => _block.Hide();

        /// <param name="its">Null while nobody has told of it: then the notice of the section stands alone.</param>
        /// <param name="of">Whose charter it is, where the page shows another ship or none, or null.</param>
        /// <param name="walk">The way to the desk beside the button, or null.</param>
        /// <param name="refused">What the server has against the buyout.</param>
        /// <returns>Its height.</returns>
        internal float Draw(TacSimCharterSheet its, PortSectionView view, string of, TacSimAct walk, string refused, float x, float y, float width)
        {
            _block.Begin(width);
            float top = _block.Y;
            _block.Label(of == null ? Label : $"Charter of the {of}");
            var pen = _block.Pen;
            float wide = its == null ? _state.Show(null, TacSimKitTone.Plain) : _state.Show(its.State, its.Tone);
            if (wide > 0f)
            {
                _state.Stand(width - TacSimKitBlock.Pad - wide, top - TagUp);
                pen.Says.Add(its.State);
            }
            if (view.Notice != null) _block.Y += pen.Line(view.Notice, TacSimKitLine.Tone.Reason, TacSimKitBlock.Pad, _block.Y, _block.Room) + UnderLine;
            if (its?.Line != null) _block.Y += pen.Text(its.Line, TacSimKitBlock.Pad, _block.Y, _block.Room) + UnderLine;
            bool isOpen = its?.IsOpen == true;
            TacSimKitWords.Switch(_saved.Root, isOpen);
            if (isOpen)
            {
                float high = _saved.Show("Saved for the buyout", its.Saved, its.Share, null, null, _block.Room);
                _saved.Root.anchoredPosition = new Vector2(TacSimKitBlock.Pad, -_block.Y);
                pen.Says.Add(_saved.Says);
                _block.Y += high + UnderBar;
                Row("Buyout", its.Buyout, true);
                Row("Still to save", its.Gap, !its.HasEnough);
                Row("Sales so far", its.Sales, false);
                Row("The Co-op's share so far", its.Shares, true);
                _block.Foot.Button(its.Buy);
                _block.Foot.Button(walk);
                _block.Foot.Why(refused, TacSimKitLine.Tone.Refused);
            }
            float all = _block.High();
            foreach (string id in new[] { TacSimShipRows.BuyId, walk?.Id })
                if (id != null && _block.Foot.ButtonOf(id) is { } button) button.OnRaised = true;
            _block.Place(x, y, all);
            return all;
        }

        private void Row(string name, string words, bool isFigure)
        {
            var pen = _block.Pen;
            float its = pen.Text(words, 0f, _block.Y, 0f, face: isFigure && words != TacSimFeedWords.Unknown ? TacSimFace.Number : TacSimFace.Body, rightEnd: TacSimKitBlock.Pad + _block.Room, joins: name);
            pen.Text(name, TacSimKitBlock.Pad, _block.Y, Mathf.Max(0f, _block.Room - its - Gap), ink: TacSimPalette.TextMuted, says: false);
            _block.Y += RowHigh;
        }
    }
}
