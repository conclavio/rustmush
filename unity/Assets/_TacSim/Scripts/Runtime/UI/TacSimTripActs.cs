using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Space;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>How the player's ship stands to the solar chart: whether there is one, whether it lies at a berth, and what stops it.</summary>
    internal readonly struct TacSimShipStand
    {
        internal readonly bool HasShip;
        /// <summary>Cleared to leave and still at the berth.</summary>
        internal readonly bool IsDeparting;
        internal readonly bool IsUnderWay, IsInFreeFlight;
        /// <summary>It lies at no berth and is on no passage: in free flight, or stopped at no port. No feed says where it is, no passage starts there, and the autopilot takes it on.</summary>
        internal readonly bool IsAtNoBerth;
        /// <summary>`Hull wrecked` or `Docking`, or null.</summary>
        internal readonly string Stop;

        internal TacSimShipStand(TacSimTradeAndShipState trade, SpaceFlightController space)
        {
            HasShip = trade != null && trade.ShipHullId.Length > 0;
            IsDeparting = trade != null && trade.IsVoyageDeparting && trade.HasPassage;
            IsUnderWay = trade != null && trade.HasPassage && !IsDeparting;
            IsInFreeFlight = trade != null && trade.BerthState == "free_flight";
            IsAtNoBerth = IsInFreeFlight || HasShip && !trade.AtBerth && !trade.HasPassage;
            Stop = space == null ? null : space.IsHullWrecked ? "Hull wrecked" : space.IsDockingActive ? "Docking" : null;
        }

        internal static TacSimShipStand Of(TacSimChartState state) => new TacSimShipStand(state.Trade, state.Space);

        /// <summary>The chart is of a port where the ship does not lie, so its flights start at the wrong port.</summary>
        internal bool IsAway => IsUnderWay || IsAtNoBerth;
        /// <summary>The fuel of the trip is out of the tank.</summary>
        internal bool HasPassage => IsUnderWay || IsDeparting;
    }

    /// <summary>
    /// What every window says and offers about a trip that is picked: the solar chart and the tab Sailing plan. The reasons are the lines of the
    /// server, and the figures are those of its passage.
    /// </summary>
    internal static class TacSimTripActs
    {
        /// <summary>What stands behind the name of the window in the id of an act.</summary>
        internal const string Supplies = ":supplies", Ashore = ":ashore", Exchange = ":exchange", Rig = ":rig";

        internal static string Joined(params string[] sentences) => string.Join(" ", sentences.Where(one => !string.IsNullOrEmpty(one)));

        /// <summary>The lines of the server why the ship cannot leave, each whole, or none. Ashore it says from where the player undocks, and that is no fault.</summary>
        internal static List<(string Plain, TacSimKitLine.Tone Tone)> WhyNot(TacSimTradeAndShipState trade, TacSimPassage passage)
        {
            if (passage.CanDepart == true) return new List<(string, TacSimKitLine.Tone)>();
            var tone = trade.IsAboard && (passage.CanDepart == false || passage.Tag == "[NO PASSAGE]") ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason;
            return passage.Reason.Split('\n').Append(passage.Advice).Select(line => line.Trim()).Where(line => line.Length > 0).Select(line => (line, tone)).ToList();
        }

        /// <summary>`3 h 05 min (3.1 game days), there about 14:05 (21:05 UTC) today. Takes 31 of 60 t of fuel and 6 of 60 crew-days. 1 t of fuel stays aboard for maneuvers. Duty about 20 cr.`</summary>
        internal static string Flight(TacSimPassage passage)
        {
            if (!(passage?.IcSecs is { } secs)) return string.Empty;
            var takes = new List<string>(2);
            if (passage.BurnT.HasValue && passage.TankT.HasValue) takes.Add($"{passage.BurnT} of {passage.TankT} t of fuel");
            if (passage.CrewDays.HasValue && passage.StoresDays.HasValue) takes.Add($"{passage.CrewDays} of {passage.StoresDays} crew-days");
            return Joined(There(TacSimChartWords.Flight(secs), passage), takes.Count > 0 ? $"Takes {string.Join(" and ", takes)}." : null, passage.StaysAboard, Duty(passage));
        }

        /// <summary>`1 min, there about 14:05 (21:05 UTC) today.` Of a passage with a time.</summary>
        internal static string There(string span, TacSimPassage passage)
        {
            long now = TacSimOwnTime.Now, there = passage.ArrivesUtc ?? (long)Math.Floor(now + passage.IcSecs.Value / TacSimIcRate.Now);
            return $"{span}, there about {TacSimOwnTime.Clock(there)} {TacSimOwnTime.Day(there, now)}.";
        }

        /// <summary>`Takes 9 of 30 t of fuel and 8 of 60 crew-days of provisions. 1 t of fuel stays aboard for maneuvers.`, or null while nobody has said it.</summary>
        internal static string Takes(TacSimPassage passage)
        {
            var takes = new List<string>(2);
            if (passage.BurnT.HasValue && passage.TankT.HasValue) takes.Add($"{passage.BurnT} of {passage.TankT} t of fuel");
            if (passage.CrewDays.HasValue && passage.StoresDays.HasValue) takes.Add($"{passage.CrewDays} of {passage.StoresDays} crew-days of provisions");
            return takes.Count > 0 ? Joined($"Takes {string.Join(" and ", takes)}.", passage.StaysAboard) : null;
        }

        internal static string Duty(TacSimPassage passage) => string.IsNullOrEmpty(passage?.DutyText) ? string.Empty : $"Duty about {passage.DutyText}.";

        /// <summary>
        /// What the player has picked on the sailing desk for this place, since the figures and the order count it in, or nothing. It says of which
        /// figures, for it stands apart from them.
        /// </summary>
        internal static string PickedWords(TacSimTradeAndShipState trade, string venue)
        {
            if (!(trade?.Passages.PickedFor(venue) is { } picked)) return string.Empty;
            var also = new List<string>(2);
            if (!string.IsNullOrEmpty(picked.Via)) also.Add($"by {trade.Passages.Ports?.Find(port => port.Venue == venue)?.Via.Find(way => way.Id == picked.Via).Label ?? "another way"}");
            if (picked.Throttle < 1000) also.Add($"at throttle {picked.Throttle} of 1000");
            if (picked.Arrive == null) return $"Fuel and provisions as picked under Departure: {string.Join(", ", also)}.";
            also.Insert(0, ArrivalWords(picked.Arrive));
            return $"Fuel and provisions for the arrival picked under Departure: {string.Join(", ", also)}.";
        }

        /// <summary>`8 h after leaving`, or `07:10 (14:10 UTC)` for an hour of the clock, which the desk holds in UTC.</summary>
        internal static string ArrivalWords(string arrive)
        {
            var span = Regex.Match(arrive, @"^\+([0-9]+)([hm])$");
            if (!span.Success) return TacSimOwnTime.Said($"{arrive} UTC", TacSimOwnTime.Now);
            long minutes = long.Parse(span.Groups[1].Value, CultureInfo.InvariantCulture) * (span.Groups[2].Value == "h" ? 60L : 1L);
            string says = minutes < 60L ? $"{minutes} min" : minutes % 60L == 0L ? $"{minutes / 60L} h" : $"{minutes / 60L} h {minutes % 60L:00} min";
            return $"{says} after leaving";
        }

        // ---- Fuel and provisions ------------------------------------------------------------------------------------

        /// <summary>The one act that brings what the ship lacks for the trip to <paramref name="venue"/>: it buys it, leads ashore, or leads to the Exchange. Null when nothing lacks, or nothing helps.</summary>
        /// <param name="window">The word before the colon of its id, such as `chart`.</param>
        /// <param name="then">What stands behind its deed while it waits: all that moves by itself.</param>
        internal static TacSimAct SuppliesOf(TacSimHudController hud, TacSimTradeAndShipState trade, TacSimPassage passage, string venue, string window, Action openExchange, out string then)
        {
            then = string.Empty;
            if (passage == null || !passage.IsShort) return null;
            // A full tank takes no more, however much the flight needs.
            bool takesFuel = passage.TankShortT > 0 && (!trade.KnowsTank || trade.TankTonnes < trade.TankLimitTonnes);
            bool takesStores = passage.StoresShortDays > 0 && (!trade.KnowsStores || trade.StoresCrewDays < trade.StoresLimitCrewDays);
            if (!takesFuel && !takesStores) return null;
            // Nobody aboard sells any.
            if (trade.AboardDockedPortHint.Length > 0) return new TacSimAct { Id = window + Ashore, Label = "Step ashore to restock", Command = "+ship/leave" };
            // While the ship lies elsewhere, goods that are bought here go to a locker.
            if (hud == null || !trade.IsShipDockedHere) return null;
            var trip = TacSimTradeTrip.For(hud, venue, window + Supplies);
            if (trip.TopUp != null)
            {
                trip.TopUp.Label = "Top up";
                if (trip.FuelBeyondTheTank > 0) then = $"The tank is full then, and {TacSimChartWords.TonnesAre(trip.FuelBeyondTheTank)} still missing.";
                return trip.TopUp;
            }
            // The passage can be from before a purchase. By what is aboard nothing is missing then, and the next answer says so too.
            bool isBought = trip.FuelMissing + trip.StoresMissing == 0 && (trade.KnowsTank || !(passage.TankShortT > 0)) && (trade.KnowsStores || !(passage.StoresShortDays > 0));
            return trip.CostMinor == 0L && !isBought ? new TacSimAct { Id = window + Exchange, Label = "Open the Exchange", Local = openExchange } : null;
        }

        /// <summary>Takes the rig in that stands on the ground, or null without one.</summary>
        internal static TacSimAct RigOf(TacSimHudController hud, string window) => TacSimRecoverRig.Slot is { } slot ? RigOf(hud, window, slot) : null;

        internal static TacSimAct RigOf(TacSimHudController hud, string window, int slot)
        {
            string order = TacSimRecoverRig.For(slot), busy = hud?.RigProgress == null ? null : hud.RigProgress.WhyNot(order);
            return new TacSimAct { Id = window + Rig, Label = $"Recover rig {slot}", Command = string.IsNullOrEmpty(busy) ? order : null, Reason = string.IsNullOrEmpty(busy) ? null : busy };
        }
    }
}
