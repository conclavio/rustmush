using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The run that the player has opened: what it costs, what its flight takes, and what is left. It opens none by itself.</summary>
    internal sealed class TacSimRunCard
    {
        internal const string AddId = "run:add", DepartureId = "run:departure";

        private readonly TacSimHudController _hud;

        internal TacSimRunCard(TacSimHudController hud, RectTransform into, Font font, TacSimKitDesk desk)
        {
            _hud = hud;
            Frame = new TacSimKitCard(into, "RunCard", font, desk, TacSimKitCardLook.Page);
        }

        internal TacSimKitCard Frame { get; }
        internal bool IsShown => Frame.Root.gameObject.activeSelf;

        /// <param name="run">Null: no run is open, and there is no card.</param>
        /// <param name="hasNoChart">The chart of this port was asked for and did not come.</param>
        internal void Draw(TacSimSpreadRun run, bool hasNoChart, float x, float y, float width, float height)
        {
            TacSimKitWords.Switch(Frame.Root, run != null);
            if (run == null) return;
            var trade = _hud.Trade;
            bool hasShip = trade.ShipHullId.Length > 0;
            Frame.Begin(run.Key);
            string kind = KindOf(run.To);
            Frame.Head(string.IsNullOrEmpty(kind) ? "Opened run" : $"Opened run · {kind}", TacSimKitInk.Plain, $"{run.ToName} · {run.GoodName}", null, false);
            Frame.Values(TacSimRunWords.Values(run, hasShip));
            Frame.Line(TacSimSpreads.NoFlightWords(run, hasNoChart), TacSimKitLine.Tone.Reason);
            Frame.Line(TacSimSpreads.Under(run, run.ToName), TacSimKitLine.Tone.Reason);
            bool canBePlanned = TacSimSpreads.CanBePlanned(trade, run);
            if (canBePlanned) Frame.Small(TacSimRunWords.Limits, underFigure: false);
            string why = hasShip ? TacSimRunWords.WhyNotPlanned(trade, run) : null;
            // The right half is the place of `Plan the night`.
            Frame.FootOfPage(null, canBePlanned ? Add(run) : null, why == null ? null : new[] { (why, TacSimKitLine.Tone.Reason) }, Departure(run), null);
            Frame.End(x, y, width, height);
        }

        /// <summary>What the port is, in the words of the server, else the body that it is on.</summary>
        private string KindOf(string port)
        {
            var place = _hud.SolarMap == null ? null : _hud.SolarMap.CurrentFrame?.FindPlace(port);
            string kind = (_hud.Trade.Passages.Ports?.Find(one => one.Venue == port)?.About ?? place?.About)?.Kind;
            if (!string.IsNullOrEmpty(kind)) return kind;
            string body = TacSimReference.BodyOfPort(port);
            return string.IsNullOrEmpty(body) ? null : char.ToUpperInvariant(body[0]) + body.Substring(1);
        }

        /// <summary>One press: the orders go under "To file", and nothing is sent.</summary>
        private TacSimAct Add(TacSimSpreadRun run)
        {
            TacSimAct act;
            if (_hud.ShipStop is { } stop) act = TacSimAct.Off(stop, null);
            else if (_hud.WhyNoRun(TacSimSpreads.Orders(_hud.Trade, _hud.PlanAhead, run).Count) is { } why) act = TacSimAct.Off(TacSimRunWords.Add, why);
            else act = new TacSimAct { Label = TacSimRunWords.Add, Local = () => _hud.AddToPlan($"{run.GoodName} → {run.ToName}", TacSimSpreads.Orders(_hud.Trade, _hud.PlanAhead, run), run.To) };
            act.Id = AddId;
            return act;
        }

        private TacSimAct Departure(TacSimSpreadRun run) =>
            _hud.CanSailTo(run.To) ? new TacSimAct { Id = DepartureId, Label = "Departure", Local = () => _hud.OpenSailing(TacSimSailingPage.Departure, run.To) } : null;
    }
}
