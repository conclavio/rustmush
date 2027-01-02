using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>On what a mind flies the ship while the crew has no link, with its three choices. One press orders another one.</summary>
    internal sealed class TacSimPostureCard
    {
        internal const string Name = "ShipPostureCard", SegmentsName = "ShipPosture", PostureId = "ship:posture";
        internal const string NotTold = "The posture is not told to you.";
        private const float Under = 8f;

        private static readonly string[] Postures = { "return", "guard", "hold" };

        private readonly TacSimKitDesk _desk;
        private readonly Func<PortSectionView> _ships;
        private readonly Func<string, string> _refusalOf;
        private readonly Action _again;
        private readonly TacSimKitBlock _block;
        private readonly TacSimKitSegments _segments;
        /// <summary>The ship that the card shows, when it is the one that the player commands.</summary>
        private JsonNode _row;

        /// <param name="ships">The section `hulls`.</param>
        /// <param name="again">Asks for it again, since no hint tells of an order that was taken.</param>
        internal TacSimPostureCard(RectTransform into, Font font, TacSimKitDesk desk, Func<PortSectionView> ships, Func<string, string> refusalOf, Action again)
        {
            (_desk, _ships, _refusalOf, _again) = (desk, ships, refusalOf, again);
            _block = new TacSimKitBlock(into, Name, font, desk);
            _segments = new TacSimKitSegments(_block.Root, SegmentsName, font, Order, shares: true, onRaised: true);
        }

        internal string Words => _block.Words;
        internal void Hide() => _block.Hide();

        private TacSimAct ActOf(JsonNode row, string posture)
        {
            var act = TacSimAct.From(TacSimFeedWords.Capital(posture), PortGateButton.From(row, "may_set_posture"), $"+ship/posture {posture}");
            (act.Id, act.GoesOnce, act.Reads, act.After) = (PostureId, true, _ships, _again);
            act.WaitForNews(_ships());
            return act;
        }

        private void Order(string posture)
        {
            if (_row != null && _row.Str("posture") != posture) _desk.Press(ActOf(_row, posture));
        }

        /// <param name="row">The ship, or null when there is none to speak of.</param>
        /// <param name="isCommanded">Only of the ship that the player commands is it told.</param>
        /// <param name="none">What stands there without a ship, or null.</param>
        /// <param name="saysNotice">No other part of the page says that the list of the ships is old, or that nothing can be sent now.</param>
        /// <returns>Its height.</returns>
        internal float Draw(JsonNode row, bool isCommanded, string none, bool saysNotice, string label, float x, float y, float width)
        {
            _row = isCommanded ? row : null;
            _block.Begin(width);
            _block.Label(label);
            TacSimKitWords.Switch(_segments.Root, false);
            string notice = saysNotice ? _ships().Notice : null;
            if (notice != null) _block.Y += _block.Pen.Line(notice, TacSimKitLine.Tone.Reason, TacSimKitBlock.Pad, _block.Y, _block.Room) + Under;
            if (row == null)
            {
                if (none != null) Say(none);
            }
            else if (!isCommanded) Say(NotTold);
            else DrawShip(row, saysNotice);
            float high = _block.High();
            _block.Place(x, y, high);
            return high;
        }

        private void Say(string words) => _block.Y += _block.Pen.Text(words, TacSimKitBlock.Pad, _block.Y, _block.Room);

        private void DrawShip(JsonNode row, bool saysNotice)
        {
            string now = row["posture"].Kind == JsonKind.String ? row.Str("posture") : null;
            Say(now != null ? $"While the crew has no link, a mind flies the ship on {TacSimFeedWords.Capital(now)}." : TacSimBayDesk.IsNullIn(row, "posture") ? NotTold : "The posture is unknown.");
            var gate = PortGateButton.From(row, "may_set_posture");
            if (!gate.Offered) return;
            _block.Y += Under;
            bool isOut = _desk.IsOut(PostureId), isOld = _ships().Trouble != null;
            // A posture that is in force stays marked while nothing can be ordered. Why, stands under it.
            _segments.Show(Postures.Select(one => new TacSimKitChoice(one, TacSimFeedWords.Capital(one), whyOff: !gate.Interactable || isOut || isOld || _desk.WhyNot != null ? "off" : null)).ToList(), now);
            TacSimKitWords.Switch(_segments.Root, true);
            _segments.LayOut(TacSimKitBlock.Pad, _block.Y, _block.Room);
            _block.Pen.Says.Add(string.Join(" ", Postures.Select(TacSimFeedWords.Capital)));
            _block.Y += TacSimKitSegments.Height + Under;
            string refused = _refusalOf(PostureId);
            // One line has its place from the start, so what stands under the card does not move at a press.
            _block.Y += Mathf.Max(TacSimKitLine.LineHeight, _block.Pen.Line(refused ?? (isOut ? "Sent. The ship has not answered yet."
                : gate.Reason ?? (saysNotice ? _desk.WhyNot : null)), refused != null ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, TacSimKitBlock.Pad, _block.Y, _block.Room));
        }
    }
}
