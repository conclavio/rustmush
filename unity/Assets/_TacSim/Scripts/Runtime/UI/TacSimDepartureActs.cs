using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.UI
{
    /// <summary>
    /// The foot of the card of the picked place on the page Departure (board B5): whether the ship can leave, why not in the lines of the server,
    /// and what the player can do about it. The reasons and the supplies are those of the solar chart (<see cref="TacSimTripActs"/>).
    /// </summary>
    internal sealed class TacSimDepartureActs
    {
        private const string Window = "sail";
        internal const string UndockId = "sail:undock", AddId = "sail:add", HoldId = "sail:hold", GroundId = "sail:ground";
        internal const string SuppliesId = Window + TacSimTripActs.Supplies, AshoreId = Window + TacSimTripActs.Ashore, ExchangeId = Window + TacSimTripActs.Exchange, RigId = Window + TacSimTripActs.Rig;
        internal const string Undock = "Clear and undock", Ready = "Ready to leave", TypeAnother = "Type another hour.", InAMoment = "Asking again in a moment", AsIfAboard = "Figures as if aboard.", GroundChart = "Ground chart", Walk = "Walk to the berth";
        /// <summary>From so far ahead on, the question also says how far that is.</summary>
        private const long FarSecs = 12L * 3_600L;

        internal string Verdict { get; private set; }
        internal TacSimAct Main { get; private set; }
        internal TacSimAct Left { get; private set; }
        internal TacSimAct Right { get; private set; }
        /// <summary>The one of the two that puts the departure under "To file".</summary>
        internal TacSimAct Add { get; private set; }
        internal List<(string Plain, TacSimKitLine.Tone Tone)> Why { get; } = new List<(string, TacSimKitLine.Tone)>();
        internal string Under { get; private set; }
        internal (string Words, Action Open)? Link { get; private set; }

        private string _thenUndock = string.Empty, _thenSupplies = string.Empty;

        /// <summary>What stands behind the deed of the act that waits: all that moves by itself.</summary>
        internal string Then(TacSimAct act) => act.Id == UndockId ? _thenUndock : act.Id == SuppliesId ? _thenSupplies : string.Empty;

        /// <param name="isNextOfQuest">The flight to this place is what the quest wants now.</param>
        internal static TacSimDepartureActs Of(TacSimHudController hud, string venue, string name, TacSimPassage passage, bool isNextOfQuest)
        {
            var it = new TacSimDepartureActs();
            var trade = hud.Trade;
            string stop = hud.ShipStop, command = trade.Passages.Command("+ship/undock", venue);
            bool canLeave = stop == null && passage.CanDepart == true, isTooSoon = passage.IsMet == false;
            if (canLeave) it.Verdict = Ready;
            it.Main = new TacSimAct
            {
                Id = UndockId, Label = stop ?? Undock, Kind = canLeave && isNextOfQuest ? TacSimKitKind.Quest : TacSimKitKind.Normal,
                Command = canLeave ? command : null, Names = canLeave ? TacSimServerAct.Of(command)?.Says : null,
            };
            it._thenUndock = canLeave ? TacSimTripActs.Joined(Flight(name, passage), TacSimTripActs.Duty(passage), trade.RigWarning(venue), FarOff(passage)) : string.Empty;

            string notAdded = hud.WhyNotAdd(1);
            var add = new TacSimAct
            {
                // The word of a wreck stands on the button over it already.
                Id = AddId, Label = "Add to the plan", Reason = notAdded == stop ? null : notAdded,
                Local = notAdded != null ? (Action)null : () => hud.AddDeparture(trade.Passages.Command("+ship/order depart", venue), venue),
            };
            it.Add = add;
            if (stop != null)
            {
                it.Left = add;
                return it;
            }

            // What the hour lacks stands at its field, whole and once.
            if (isTooSoon) it.Why.Add((TypeAnother, TacSimKitLine.Tone.Reason));
            else it.Why.AddRange(TacSimTripActs.WhyNot(trade, passage).Where(line => line.Plain != passage.Advice));
            if (passage.IsOld) it.Why.Add((InAMoment, TacSimKitLine.Tone.Reason));

            bool isOnPad = trade.IsOnPad;
            var helps = isOnPad ? TacSimTripActs.RigOf(hud, Window)
                : passage.IsTooHeavy ? new TacSimAct { Id = HoldId, Label = "Open the hold", Local = () => OpenHold(hud) }
                : TacSimTripActs.SuppliesOf(hud, trade, passage, venue, Window, () => hud.OpenTerminal(TradeTerminalTab.Exchange), out it._thenSupplies);
            var ground = GroundOf(hud, venue);
            (it.Left, it.Right) = helps != null ? (helps, add) : (add, ground);

            if (isOnPad) it.Under = TacSimChartActs.NoMarket;
            else if (!trade.IsAboard && trade.IsShipDockedHere)
            {
                if (passage.TankNeededT.HasValue) it.Under = AsIfAboard;
                it.Link = WayToTheShip(hud);
            }
            if (it.Link == null && helps != null && ground != null) it.Link = (GroundChart, ground.Local);
            return it;
        }

        /// <summary>`Stickney Yards: 8 h 00 min (8.0 game days), there about 11:29 (18:29 UTC) today. Takes 9 of 30 t of fuel and 8 of 60 crew-days of provisions.`</summary>
        internal static string Flight(string name, TacSimPassage passage)
        {
            if (!(passage.IcSecs is { } secs)) return string.Empty;
            var takes = new List<string>(2);
            if (passage.BurnT.HasValue && passage.TankT.HasValue) takes.Add($"{passage.BurnT} of {passage.TankT} t of fuel");
            if (passage.CrewDays.HasValue && passage.StoresDays.HasValue) takes.Add($"{passage.CrewDays} of {passage.StoresDays} crew-days of provisions");
            return TacSimTripActs.Joined($"{name}: {TacSimTripActs.There(TacSimChartWords.Flight(secs), passage)}", takes.Count > 0 ? $"Takes {string.Join(" and ", takes)}." : null);
        }

        /// <summary>For an hour of the clock that is far off: another day can be meant, and the server asks once more for it.</summary>
        internal static string FarOff(TacSimPassage passage)
        {
            if (!(passage.ArrivesUtc is { } there)) return null;
            long secs = there - TacSimOwnTime.Now;
            return secs <= FarSecs ? null : $"That is {secs / 3_600L} h {secs % 3_600L / 60L:00} min from now.";
        }

        private static void OpenHold(TacSimHudController hud)
        {
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange);
            hud.ShowFor(TacSimTradeView.InHold);
        }

        /// <summary>None for a port, and none for a body that the Registry has not surveyed. While nobody has said, the chart itself will.</summary>
        private static TacSimAct GroundOf(TacSimHudController hud, string venue)
        {
            var map = hud.SolarMap;
            if (map == null || !IsSite(hud, venue)) return null;
            string body = BodyOf(hud, venue);
            if (string.IsNullOrEmpty(body) || map.Surveys.SurveyOf(body).State == PortSectionState.Refused) return null;
            return new TacSimAct
            {
                Id = GroundId, Label = GroundChart, Local = () =>
                {
                    hud.CloseTradeTerminal();
                    map.OpenGroundChart(body, venue);
                },
            };
        }

        internal static bool IsSite(TacSimHudController hud, string venue) => hud.Trade.Passages.Ports?.Find(port => port.Venue == venue)?.IsSite == true || Ref.IsSite(venue);
        internal static string BodyOf(TacSimHudController hud, string venue) => hud.SolarMap?.CurrentFrame?.FindPlace(venue)?.Body ?? Ref.BodyOfPort(venue);

        /// <summary>Nobody walks while a window is open, so it closes first.</summary>
        private static (string, Action)? WayToTheShip(TacSimHudController hud)
        {
            var at = hud.CoopDesk == null ? default : hud.CoopDesk.Place();
            if (at.HullHere == null || at.HullHere != hud.Trade.ShipHullId) return null;
            string line = at.IsAtBerths ? "+ship/board" : at.Walk;
            if (line == null) return null;
            return (at.IsAtBerths ? "Go aboard" : Walk, () =>
            {
                hud.CloseTradeTerminal();
                hud.SendCommand(line);
            });
        }
    }
}
