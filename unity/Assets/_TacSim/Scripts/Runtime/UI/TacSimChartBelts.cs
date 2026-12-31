using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The side `Belts` of the solar chart: the belts as a table, by distance, and the card of the one that is picked, with the flight there from
    /// `port.passage`, what its rocks have, and the license. The passage is asked for that belt alone. An act names the picked belt, so without a
    /// pick there is none.
    /// </summary>
    internal sealed class TacSimChartBelts : ITacSimChartView
    {
        internal const string FilterName = "ChartBelts", TableName = "ChartBeltsTable", CardName = "ChartBeltsCard";
        internal const string UndockId = "chart:undock", AutopilotId = "chart:autopilot", LicenseId = "chart:license", NearId = "chart:near";
        internal const string Caption = "Rocks to mine from space", ByDistance = "Belt, by distance", ByName = "Belt, by name";
        internal const string PickOne = "Pick a belt to see the flight and what its ore brings.";
        internal const string NoPort = "A belt is not a port: no market, no pad, no launch window. The value is an estimate from the bulletin, not a survey of the rocks.";
        internal const string NoLicense = "Strategic ore without a license and a claim is fined.";
        internal const string NoPrices = "no prices yet", NoBid = "no bid now";

        private const float CaptionTop = 11f, CaptionHeight = 14f, TableTop = 46f, UnderTable = 10f;
        /// <summary>The figures of a flight are a sentence with words of the game from a day of it on.</summary>
        private const long GameDay = 86_400L;

        /// <summary>Where the ship is, as far as it says how it gets to a belt.</summary>
        private enum Stands { NoShip, Cleared, UnderWay, InFlight, AtBerth }

        private readonly TacSimSolarSystemMap _map;
        private readonly RectTransform _root;
        private readonly Text _caption;
        private readonly TacSimKitSegments _filter;
        private readonly RectTransform _table;
        private readonly TacSimKitList _list;
        private readonly TacSimKitLine _missing;
        private readonly TacSimChartCard _card;
        private string _shownBelt;

        internal TacSimChartBelts(TacSimSolarSystemMap map)
        {
            _map = map;
            _root = TacSimBarParts.Box(map.Chart.Right, "ChartBeltsSide");
            _caption = TacSimBarParts.Word(_root, map.Font, Caption.ToUpperInvariant(), 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_caption, TacSimFace.Label);
            _filter = new TacSimKitSegments(_root, FilterName, map.Font, id => map.SetClusterZoneFilter((TacSimSolarSystemMap.OrbitalClusterZoneFilter)Enum.Parse(typeof(TacSimSolarSystemMap.OrbitalClusterZoneFilter), id)));
            _table = TacSimBarParts.Box(_root, TableName);
            _list = new TacSimKitList(_table, map.Font, map.Desk, map.AskForChart, Columns(true), TacSimKitTable.Tall);
            _missing = new TacSimKitLine(_root, map.Font);
            _card = new TacSimChartCard(_root, CardName, map.Font, map.Desk);
        }

        internal TacSimKitList List => _list;
        internal TacSimChartCard Card => _card;
        internal IReadOnlyList<string> Rows => _list.Table.Shown;
        /// <summary>The act that takes the ship to the picked belt, or null.</summary>
        internal TacSimKitButton WayThere => _card.ButtonOf(UndockId) ?? _card.ButtonOf(AutopilotId);
        internal TacSimKitButton License => _card.ButtonOf(LicenseId);
        /// <summary>What the card of a belt says of the license, and with it the deed or the reason of its button.</summary>
        internal string LicenseWords { get; private set; } = string.Empty;

        public string Words => string.Join("\n", new[] { Caption }.Concat(Rows).Concat(_missingWords).Append(_card.Shown));
        private string[] _missingWords = Array.Empty<string>();

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public void Reset() => _shownBelt = null;
        public bool Leaves() => false;

        private static IReadOnlyList<TacSimKitColumn> Columns(bool hasDistances) => new[]
        {
            new TacSimKitColumn { Head = hasDistances ? ByDistance : ByName, Least = 146f, Grows = true }, new TacSimKitColumn { Head = "Zone", Least = 122f },
            new TacSimKitColumn { Head = "Rocks", Least = 72f }, new TacSimKitColumn { Head = "Highest price", Least = 150f }, new TacSimKitColumn(),
        };

        public void Draw(TacSimChartState state, Vector2 size)
        {
            TacSimPanelColumn.Stand(_root, 0f, 0f, size.x, size.y);
            var on = _map.ClusterZoneFilter;
            _filter.Show(Enum.GetNames(typeof(TacSimSolarSystemMap.OrbitalClusterZoneFilter)).Select(name => new TacSimKitChoice(name, name)).ToList(), on.ToString());
            float left = _filter.LayOut(size.x, 0f);
            TacSimPanelColumn.Stand(_caption.rectTransform, 0f, CaptionTop, Mathf.Max(0f, left - 12f), CaptionHeight);

            var stands = StandsOf(state.Trade);
            var belts = TacSimBelts.Of(state.Trade, state.Frame);
            var picked = state.Pick.Kind == TacSimChartPicks.Belt ? belts.Find(belt => belt.Id == state.Pick.Belt) : null;
            var shown = belts.Where(belt => on == TacSimSolarSystemMap.OrbitalClusterZoneFilter.All || belt.IsCore == (on == TacSimSolarSystemMap.OrbitalClusterZoneFilter.Core)).ToList();
            float under = TableTop + DrawTable(state, shown, picked, stands, size) + UnderTable;
            DrawCard(state, picked, stands);
            _card.End(0f, under, size.x, Mathf.Max(0f, size.y - under));

            if (_shownBelt != picked?.Id && picked != null) _list.Show(picked.Id);
            _shownBelt = picked?.Id;
            LicenseWords = LicenseSays(state);
        }

        // ---- The table ------------------------------------------------------------------------------------------

        /// <returns>How high it is, with what stands under it.</returns>
        private float DrawTable(TacSimChartState state, List<TacSimBelt> belts, TacSimBelt picked, Stands stands, Vector2 size)
        {
            // The belts stand there without a chart too. Then nothing in the table has a distance, and a line says why, once.
            var data = JsonNode.NewObject();
            var view = state.Frame != null ? state.View : new PortSectionView(PortSectionState.Data, data, data);
            var missing = MissingOf(state).ToArray();
            _missingWords = missing;
            float high = 0f;
            if (missing.Length > 0) high = UnderTable + _missing.Show(string.Join("\n", missing), TacSimKitLine.Tone.Reason, size.x);
            else _missing.Show(null, TacSimKitLine.Tone.Reason, size.x);

            // The chart is of the port, and the ship is not there any more, or the player is not.
            bool isAtPort = stands == Stands.AtBerth && !state.Trade.IsShipKnownElsewhere || stands == Stands.NoShip;
            var rows = belts.ConvertAll(belt => RowOf(belt, belt == picked, isAtPort, state.Trade?.HasMarketBulletin == true));
            _list.Table.Columns = Columns(state.Frame != null);
            float needs = TacSimKitTable.HeadHeight + rows.Count * TacSimKitTable.Tall, room = size.y - TableTop - high;
            for (int i = 0; i < 2; i++)
            {
                float table = TacSimChartCard.Share(room, needs).Table;
                _list.Place(0f, TableTop, size.x, table);
                _list.Draw(view, rows, string.Empty);
                // Why nothing can be sent stands in it as well, and a row with more words is higher.
                float more = Needs;
                if (Mathf.Abs(more - needs) < 0.5f || i == 1)
                {
                    _missing.Root.anchoredPosition = new Vector2(0f, -(TableTop + table + UnderTable));
                    return table + high;
                }
                needs = more;
            }
            return 0f;
        }

        /// <summary>How high all of it is after a draw: down to its rows, and the rows.</summary>
        private float Needs => -((RectTransform)_table.Find("ListView")).offsetMax.y + _list.ContentHeight;

        /// <summary>Why there are no distances, or no prices, a line each.</summary>
        private static IEnumerable<string> MissingOf(TacSimChartState state)
        {
            if (state.Frame == null) yield return state.View.Trouble == null ? "The distances come with the chart." : $"No chart, and so no distances. {state.View.Trouble}";
            if (state.Trade?.BulletinView.Trouble is { } trouble) yield return $"{(state.Trade.HasMarketBulletin ? "The prices may be out of date." : "No prices.")} {trouble}";
        }

        private TacSimKitTableRow RowOf(TacSimBelt belt, bool isPicked, bool isAtPort, bool hasPrices)
        {
            string near = $"near {belt.AnchorName}";
            var most = belt.Highest;
            return new TacSimKitTableRow
            {
                Key = belt.Id, IsPicked = isPicked, Open = () => _map.Pick(pick => pick.PickBelt(belt.Id)),
                Cells = new[]
                {
                    new TacSimKitCell { Words = belt.Label, IsStrong = true, Second = belt.IsHere ? isAtPort ? $"{near}, here" : near : belt.FarAu is { } far ? $"{near} · {TacSimChartWords.Far(far)}" : near },
                    new TacSimKitCell { Words = belt.Zone, Second = belt.Ground }, new TacSimKitCell { Words = belt.RockWords, IsFigure = true },
                    most == null
                        ? new TacSimKitCell { Words = hasPrices ? NoBid : NoPrices, Ink = TacSimKitInk.Quiet }
                        : new TacSimKitCell { Words = most.Name, Second = $"{TacSimKitWords.Credits(most.BidMinor.Value)} at {most.PortName}" },
                },
            };
        }

        // ---- The card -------------------------------------------------------------------------------------------

        private static Stands StandsOf(TacSimTradeAndShipState trade)
        {
            if (trade == null || string.IsNullOrEmpty(trade.ShipHullId)) return Stands.NoShip;
            // Off the lanes the feed still names the passage that was left.
            if (trade.BerthState == "free_flight") return Stands.InFlight;
            if (trade.IsVoyageDeparting) return Stands.Cleared;
            if (trade.HasPassage) return Stands.UnderWay;
            return trade.BerthState.Length == 0 && !trade.AtBerth ? Stands.InFlight : Stands.AtBerth;
        }

        private void DrawCard(TacSimChartState state, TacSimBelt belt, Stands stands)
        {
            _card.Begin(belt?.Id ?? string.Empty);
            if (belt == null)
            {
                _card.Head(Caption, TacSimKitInk.Quiet, "No belt picked", null, false);
                _card.Words(PickOne, TacSimKitInk.Quiet);
                return;
            }
            var trade = state.Trade;
            _card.Head($"{belt.Zone} · {belt.Ground} · near {belt.AnchorName}", TacSimKitInk.Plain, belt.Label, null, false);
            // Only a ship at a berth has a flight to ask for, and only that of the picked belt is asked.
            var passage = stands == Stands.AtBerth ? trade.Passages.To(belt.Id) : null;
            bool isThere = stands == Stands.InFlight && state.Space != null && string.Equals(state.Space.AuthoritativeMiningClusterId, belt.Id, StringComparison.OrdinalIgnoreCase);
            if (isThere) _card.Line("The ship is at this belt.", TacSimKitLine.Tone.Reason);
            else _card.Figure("Flight from here", FlightWords(stands, passage), passage?.IcSecs == null ? TacSimKitInk.Quiet : TacSimKitInk.Plain);
            if (passage?.IcSecs != null) DrawPassage(passage);

            _card.Label("What the rocks have");
            foreach (var ore in belt.Ores)
                _card.Words(ore.BidMinor is { } bid
                    ? $"{TacSimFeedWords.Capital(ore.Name)}: {TacSimKitWords.Credits(bid)} a tonne at {ore.PortName}, which takes {TacSimTradeWords.Amount(ore.Takes, "t")}."
                    : $"{TacSimFeedWords.Capital(ore.Name)}: {(trade.HasMarketBulletin ? NoBid : NoPrices)}.");
            DrawLoad(TacSimBelts.LoadOf(trade, belt));
            DrawLicense(state.Trade, belt);
            _card.Line(TacSimBelts.HeldWords(belt), TacSimKitLine.Tone.Refused);
            _card.Small(TacSimBelts.ClassWords(trade, belt), underFigure: false);
            _card.Small(NoPort, underFigure: false);

            var way = isThere ? null : stands == Stands.InFlight ? Autopilot(state, belt) : stands == Stands.NoShip ? null : Undock(state, belt, stands, passage);
            _card.Foot(way?.Id == UndockId && way.Label == UndockWords(belt) && !way.IsOn ? WhyNot(trade, passage) : null, act => act.Id == UndockId ? ThenOf(passage) : null, new[] { way, PortNear(state, belt) }, new[] { LicenseOf(trade) });
        }

        private static string FlightWords(Stands stands, TacSimPassage passage)
        {
            switch (stands)
            {
                case Stands.NoShip: return "not known without a ship";
                case Stands.InFlight: return "not known before the press";
                case Stands.AtBerth when passage.IcSecs is { } secs:
                    var parts = new List<string> { TacSimPassage.OwnSpan(secs) };
                    if (passage.BurnT is { } burn) parts.Add($"{burn} t of fuel");
                    if (passage.CrewDays is { } days) parts.Add(TacSimChartWords.CrewDays(days));
                    return string.Join(" · ", parts);
                // Why stands over the buttons.
                case Stands.AtBerth: return "not known";
                default: return "not known until the next berth";
            }
        }

        private void DrawPassage(TacSimPassage passage)
        {
            const string left = "Fuel left on arrival";
            if (passage.TankShortT > 0) _card.Figure(left, $"{passage.TankShortT} t short", isShort: true);
            else if (passage.TankLeftT is { } tonnes) _card.Figure(left, $"{tonnes} of {passage.TankT} t");
            if (passage.StoresShortDays > 0) _card.Figure("Provisions", $"{passage.StoresDays} of {passage.StoresNeededDays} crew-days · {passage.StoresShortDays} short", isShort: true);
            if (!(passage.ThrottlePermille < 1000)) return;
            _card.Figure("Throttle", $"{passage.ThrottlePermille} of 1000");
            _card.Small("the server's choice");
        }

        private void DrawLoad(TacSimBeltLoad load)
        {
            const string name = "Your free hold would bring";
            switch (load.State)
            {
                case TacSimBeltLoads.NoShip: return;
                case TacSimBeltLoads.NoOre:
                    _card.Figure(name, "nothing", TacSimKitInk.Quiet);
                    _card.Small("This hull takes no ore.");
                    return;
                case TacSimBeltLoads.Known:
                    // An estimate, so in whole credits, and never more than it is.
                    _card.Figure(name, $"about {TacSimKitWords.Credits(load.NetMinor / 100L * 100L)}");
                    _card.Small($"for {TacSimTradeWords.Goods(load.Tonnes, "t", load.Ore.Name)}{(load.IsCut ? ", all that the buyer takes" : string.Empty)}{(load.ShareMinor > 0L ? ", after the share of the Co-op" : string.Empty)}");
                    return;
                default:
                    _card.Figure(name, load.State == TacSimBeltLoads.NoRoom ? "0 t free" : load.State == TacSimBeltLoads.NoBid ? NoBid : load.State == TacSimBeltLoads.NoPrices ? NoPrices : TacSimFeedWords.Unknown, TacSimKitInk.Quiet);
                    return;
            }
        }

        private static PortSectionView LicenseView(TacSimTradeAndShipState trade) => trade?.Charter.License ?? PortSectionView.Loading;

        private void DrawLicense(TacSimTradeAndShipState trade, TacSimBelt belt)
        {
            const string name = "Prospecting license";
            var view = LicenseView(trade);
            if (view.Data == null) _card.Figure(name, view.State == PortSectionState.Loading ? "not read yet" : TacSimFeedWords.Unknown, TacSimKitInk.Quiet);
            else
            {
                // The state, and behind it how long it holds. That goes under it where there is no room.
                string says = TacSimTreasury.LicenseWords(view.Data);
                int comma = says.IndexOf(", ", StringComparison.Ordinal);
                bool isInForce = view.Data.Str("status") == "in_force";
                _card.Figure(name, comma < 0 ? says : says.Substring(0, comma), isInForce ? TacSimKitInk.Gain : TacSimKitInk.Plain, comma < 0 ? null : says.Substring(comma + 2));
            }
            if (belt.HasStrategicOre && TacSimTreasury.LicenseStands(view).Valid == false) _card.Line(NoLicense, TacSimKitLine.Tone.Reason);
        }

        private string LicenseSays(TacSimChartState state)
        {
            var button = License;
            string line = button == null ? string.Empty : button.Line;
            return TacSimTreasury.LicenseLine(LicenseView(state.Trade)) + (line.Length > 0 ? $"\n{line}" : string.Empty);
        }

        // ---- The acts -------------------------------------------------------------------------------------------

        private static string UndockWords(TacSimBelt belt) => $"Undock for {belt.Label}";

        /// <summary>Why the ship goes nowhere, on the button itself, or null.</summary>
        private static string StopOf(TacSimChartState state) => state.Space == null ? null : state.Space.IsHullWrecked ? "Hull wrecked" : state.Space.IsDockingActive ? "Docking" : null;

        private static TacSimAct Undock(TacSimChartState state, TacSimBelt belt, Stands stands, TacSimPassage passage)
        {
            string stop = StopOf(state) ?? (stands == Stands.Cleared ? "Cleared to leave" : stands == Stands.UnderWay ? "Under way" : null);
            if (stop != null) return new TacSimAct { Id = UndockId, Label = stop };
            bool can = passage.CanDepart == true;
            return new TacSimAct
            {
                Id = UndockId, Label = UndockWords(belt), Command = can ? $"+ship/undock {belt.Id}" : null, IsUnknown = passage.CanDepart == null,
                Names = $"undocks for {belt.Label} now, and nothing is held back for the way home",
            };
        }

        /// <summary>The lines of the server, each whole. Ashore it says one thing, which is no fault: the player undocks from aboard.</summary>
        private static List<(string, TacSimKitLine.Tone)> WhyNot(TacSimTradeAndShipState trade, TacSimPassage passage)
        {
            var tone = passage.CanDepart == false && trade.IsAboard ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason;
            return new[] { passage.Reason, passage.Advice }.SelectMany(words => words.Split('\n')).Select(line => line.Trim()).Where(line => line.Length > 0).Select(line => (line, tone)).ToList();
        }

        /// <summary>What moves by itself, and so is no part of what the first press asked for.</summary>
        private static string ThenOf(TacSimPassage passage)
        {
            if (!(passage?.IcSecs is { } secs)) return null;
            long now = TacSimOwnTime.Now, there = (long)Math.Floor(now + secs / TacSimIcRate.Now);
            string says = $"{(secs >= GameDay ? passage.OwnTime : TacSimPassage.OwnSpan(secs))}, there about {TacSimOwnTime.Clock(there)} {TacSimOwnTime.Day(there, now)}.";
            if (passage.BurnT is { } burn && passage.TankT is { } tank) says += $" Takes {burn} of {tank} t of fuel{(passage.TankLeftT is { } left ? $", and {left} t are left on arrival" : string.Empty)}.";
            return passage.DutyText.Length > 0 ? $"{says} Duty about {passage.DutyText}." : says;
        }

        private static TacSimAct Autopilot(TacSimChartState state, TacSimBelt belt)
        {
            string line = $"+helm/autopilot {belt.Id}", stop = StopOf(state);
            if (stop != null) return new TacSimAct { Id = AutopilotId, Label = stop };
            var act = TacSimAct.From($"Autopilot to {belt.Label}", state.Space != null ? state.Space.OrderGate(line) : PortGateButton.From(JsonNode.Null, "can_give"), line,
                $"sets out for {belt.Label}, and takes fuel and stores now. Nobody can say beforehand how much");
            act.Id = AutopilotId;
            return act;
        }

        /// <summary>A port on the body near the belt, when a flight goes there. It picks that port and flies nowhere.</summary>
        private TacSimAct PortNear(TacSimChartState state, TacSimBelt belt)
        {
            var port = state.Frame?.Places.FirstOrDefault(place => !place.IsSite && !place.IsHere && place.Route != null && string.Equals(place.Body, belt.Anchor, StringComparison.OrdinalIgnoreCase));
            return port == null ? null : new TacSimAct { Id = NearId, Label = "Show the port near it", Local = () => _map.Pick(pick => pick.PickPort(port.Venue)) };
        }

        private static TacSimAct LicenseOf(TacSimTradeAndShipState trade)
        {
            var view = LicenseView(trade);
            if (view.Data == null) return null;
            string status = view.Data.Str("status");
            var act = TacSimPortActs.License(view, status == "in_force" || status == "grace" ? "Extend license" : "Buy license");
            act.Id = LicenseId;
            act.Reads = () => trade.Charter.License;
            act.After = () => trade.Charter.AskLicense();
            return act;
        }
    }
}
