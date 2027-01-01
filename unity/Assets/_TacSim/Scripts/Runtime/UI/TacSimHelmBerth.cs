using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The panel of the helm at a berth: the next trip, what it takes and `Depart`, or after an arrival what is aboard.</summary>
    internal sealed class TacSimHelmBerth : TacSimHelmTripPage
    {
        internal const string SailId = "helm:sail", CargoId = "helm:cargo", EmptyHold = "The hold is empty.", InTheBar = "Step ashore, in the bar";
        private const int MostGoods = 3;
        private const float LineHigh = 40f, Side = 12f, Mark = 10f, MarkGap = 10f, Apart = 12f, TextTop = 11f;

        private readonly RectTransform _quest;
        private readonly TacSimPagePen _onQuest;

        internal TacSimHelmBerth(TacSimHudController hud, Font font) : base(hud, font, "HelmBerth")
        {
            _quest = TacSimLogPanel.Framed(Root, "HelmAshoreLine", 4f, TacSimPalette.QuestFill, TacSimPalette.OnPanel(TacSimPalette.Amber, 0.5f));
            _quest.anchorMin = _quest.anchorMax = _quest.pivot = Vector2.up;
            _onQuest = new TacSimPagePen(_quest, font);
        }

        /// <summary>
        /// The port for the amber step `Sail to`, or null: the quest's next step is a flight from here, and nothing is picked. Then the tracker leaves
        /// that act to the panel.
        /// </summary>
        internal static string QuestFlight(TacSimHudController hud) => hud.ShipStop != null || TacSimHelmTrip.IsBerthOpen(hud.Trade) || TacSimHelmTrip.VenueOf(hud) != null || hud.QuestAshore != null ? null : TacSimHelmTrip.QuestFlight(hud);

        protected override void Write(TacSimHelmTrip trip)
        {
            var trade = Hud.Trade;
            bool isArrived = trade.RecentArrivalPort.Length > 0;
            string port = trade.ShipPortName;
            Head(isArrived ? "Arrived" : "At a berth", port.Length == 0 ? "Docked" : $"Docked at {port}", trip);
            var ashore = Hud.QuestAshore;
            if (trip != null)
            {
                Pen.Space(2f);
                Needs(trip.Passage);
                Pen.Say(TacSimTripActs.Joined(OnTheFuelAboard(trip.Passage), TacSimTripActs.Duty(trip.Passage)));
                Pen.Say(trade.RigWarning(trip.Venue), TacSimPalette.TextMuted);
                SayPlan(trip);
            }
            else if (isArrived) SayCargo();
            TacSimKitWords.Switch(_quest, ashore != null);
            if (ashore != null) Say(ashore);

            string sailsTo = QuestFlight(Hud);
            var sail = sailsTo == null ? null : new TacSimAct { Id = SailId, Label = $"Sail to {NameOf(sailsTo)}", Kind = TacSimKitKind.Quest, IsOfQuest = true, Local = () => PickTrip(sailsTo) };
            // After an arrival nobody has asked for a flight yet, and the next one is made on its page.
            if (trip == null && isArrived)
                Foot(null, (sail, TacSimKitButton.Primary, TacSimHelmPen.StepWidth), (new TacSimAct { Id = CargoId, Label = "Cargo and bids", Local = () => Hud.SendCommand(TacSimShops.OpenHold) }, TacSimKitButton.Normal, 0f));
            else Foot(TacSimHelmDepart.Of(Hud, trip, trip != null && ashore == null && TacSimHelmTrip.QuestFlight(Hud) == trip.Venue), (sail, TacSimKitButton.Primary, TacSimHelmPen.StepWidth));
        }

        private string NameOf(string venue) => Hud.Trade.Passages.Ports?.Find(port => port.Venue == venue)?.Name ?? TacSimTradeAndShipState.FormatArrivalPortDisplayName(venue);

        /// <summary>
        /// `With the fuel aboard: there about 21:46 (04:46 UTC) tomorrow, on 42 t. It takes 12 crew-days of provisions.` It is one of the arrivals that
        /// the server offers, and only while the trip as it is picked lacks fuel.
        /// </summary>
        internal static string OnTheFuelAboard(TacSimPassage passage)
        {
            if (!(passage.TankShortT > 0) || !(passage.Arrivals.Find(row => row.Fits) is { } fits)) return null;
            long now = TacSimOwnTime.Now, there = (long)System.Math.Floor(now + fits.IcSecs / TacSimIcRate.Now);
            return $"With {(fits.TankShortT > 0 ? "a full tank" : "the fuel aboard")}: there about {TacSimOwnTime.Clock(there)} {TacSimOwnTime.Day(there, now)}, on {fits.BurnT} t. It takes {TacSimChartWords.CrewDays(fits.CrewDays)} of provisions.";
        }

        // ---- After an arrival ---------------------------------------------------------------------------------------

        private void SayCargo()
        {
            if (!(AboardWords(Hud.Trade) is { } aboard)) return;
            float label = Pen.Pen.WidthOf("Aboard") + 14f, y = Pen.Y;
            Pen.Pen.Text("Aboard", TacSimHelmPen.Pad, y, label, ink: TacSimPalette.TextMuted);
            Pen.Take(Pen.Pen.Text(aboard, TacSimHelmPen.Pad + label, y, Pen.Room - label));
            Pen.Space();
        }

        /// <summary>`76 t of metal concentrate, 10 t of metal ore and 2 more`, or null while nobody has said what is in the hold.</summary>
        internal static string AboardWords(TacSimTradeAndShipState trade)
        {
            if (!trade.HasAuthoritativeStowage) return null;
            var goods = trade.CargoLots.Where(lot => lot.Quantity > 0).GroupBy(lot => lot.GoodId).Select(lots => TacSimTradeWords.Goods(lots.Sum(lot => (long)lot.Quantity), lots.First().Unit, TacSimTradeWords.NameOf(trade, lots.Key, lots.First().Label, isAsset: false))).ToList();
            if (goods.Count == 0) return trade.HoldMassKg > 0L ? null : EmptyHold;
            var said = goods.Take(MostGoods).ToList();
            if (goods.Count > MostGoods) return $"{string.Join(", ", said)} and {goods.Count - MostGoods} more";
            return TacSimChartWords.And(said);
        }

        // ---- The quest goes on ashore -------------------------------------------------------------------------------

        private void Say(TacSimHelmAshore ashore)
        {
            Pen.Space(4f);
            var pen = _onQuest;
            pen.Begin();
            float x = Side + Mark + MarkGap, room = Pen.Room - x - Side, high;
            string what = string.IsNullOrEmpty(ashore.What) ? null : $"· {ashore.What}";
            float title = pen.WidthOf(ashore.Title, face: TacSimFace.Strong), its = pen.WidthOf(what), bar = pen.WidthOf(InTheBar);
            pen.Mark(TacSimBarParts.Of(TacSimBarParts.Shape.Diamond), TacSimPalette.Amber, Side, TextTop + 4f, Mark);
            if (title + Apart + its + Apart + bar <= room)
            {
                pen.Text(ashore.Title, x, TextTop, title + 2f, 13, TacSimFace.Strong, TacSimPalette.Amber, says: false);
                pen.Text(what, x + title + 6f, TextTop, its + 2f, joins: ashore.Title);
                if (what == null) pen.Says.Add(ashore.Title);
                pen.Text(InTheBar, 0f, TextTop, 0f, ink: TacSimPalette.TextMuted, rightEnd: Pen.Room - Side);
                high = LineHigh;
            }
            else
            {
                float y = TextTop + pen.Text(ashore.Title, x, TextTop, room, 13, TacSimFace.Strong, TacSimPalette.Amber);
                y += pen.Text(ashore.What, x, y, room);
                y += pen.Text(InTheBar, x, y, room, ink: TacSimPalette.TextMuted);
                high = y + TextTop;
            }
            pen.End();
            TacSimKitChoices.Place(_quest, TacSimHelmPen.Pad, Pen.Take(high), Pen.Room, high);
            Pen.Pen.Says.AddRange(pen.Says);
            Pen.Space(4f);
        }
    }
}
