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
    /// The view Spreads of the Exchange: every run of the free bulletin that sells for more than it costs, with its load, its flight and what is
    /// left. No run is marked, and a long flight stands there as a short one does. It buys nothing: `Load plan` writes a draft on the sailing desk.
    /// </summary>
    internal sealed class TacSimSpreadsView : ITacSimTradeView
    {
        /// <summary>The names in the scene of the tools. An id stands behind them.</summary>
        internal const string FromHereName = "ExchangeSpreadsFromHereBtn", OrderName = "ExchangeSpreadsOrder";
        internal const string LoadPlan = "Load plan", OutAndBack = "Out and back", NoAnswer = "No answer about the flight yet.";
        internal const string Foot = "\"Is left\" counts the fuel and the stores of the whole flight for one aboard. It leaves out the berth, duty and the Co-op's share. Fuel and provisions are not in this table.";
        private const string OnlyHere = "on";
        /// <summary>From this width on, the first column has room for the whole names of three ports.</summary>
        private const float WholeNamesFrom = 1300f;
        private const float LineHeight = 16f, FootLine = 18f, FootLeast = 47f, DotSize = 7f;
        /// <summary>In real seconds: how long the bulletin and the chart hold, and how long an answer can take.</summary>
        private const float ChartHolds = 3_600f, BulletinLate = 10f, AsksAfter = 5f, GivesUpAfter = 15f;

        private readonly TacSimHudController _hud;
        private readonly RectTransform _root;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimKitList _list;
        private readonly TacSimKitPills _fromHere;
        private readonly TacSimKitSegments _orders;
        private readonly Text _line, _legend, _foot;
        private readonly Image _dot, _footRule;
        private readonly TacSimKitLine _why;

        private TacSimSpreadOrder _order;
        private bool _fromHereOnly, _isShown, _isDrawing;
        private List<TacSimSpreadRun> _runs = new List<TacSimSpreadRun>();
        private List<TacSimRoundTrip> _trips = new List<TacSimRoundTrip>();
        private readonly Dictionary<string, TacSimKitTableRow> _rows = new Dictionary<string, TacSimKitTableRow>();
        /// <summary>What the player picked at the last draw: with another pick the table begins at its top.</summary>
        private (TacSimSpreadOrder Order, bool FromHereOnly, string Search) _drawn;

        internal TacSimSpreadsView(TacSimHudController hud, RectTransform into, RectTransform tools, Font font)
        {
            _hud = hud;
            _root = TacSimKitChoices.Root(into, "SpreadsView");
            _desk = new TacSimKitDesk(hud.SendTrade, () => hud.WhyNothingGoes, () => hud.Terminal.IsSeen && _root.gameObject.activeInHierarchy);
            _line = Says(font);
            _legend = Says(font);
            _foot = Says(font);
            _dot = TacSimBarParts.Box(_root, "Dot").gameObject.AddComponent<Image>();
            _dot.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Dot);
            _dot.color = TacSimPalette.Cyan;
            _dot.raycastTarget = false;
            _footRule = TacSimPanelColumn.Hairline(_root);
            _why = new TacSimKitLine(_root, font);
            _list = new TacSimKitList(TacSimBarParts.Box(_root, "SpreadsTable"), font, _desk, hud.AskForTrade, Columns(TacSimSpreadOrder.ByGood, false), TacSimKitTable.Low);
            _fromHere = new TacSimKitPills(tools, FromHereName, font, _ => FromHereOnly = !FromHereOnly);
            _orders = new TacSimKitSegments(tools, OrderName, font, id => Order = (TacSimSpreadOrder)Enum.Parse(typeof(TacSimSpreadOrder), id));
            // After the list: its acts are off without a connection, and only this one says so to them.
            _desk.OnChanged += Redraw;
            _root.gameObject.AddComponent<TacSimKitListFrame>().On = Look;
            Tools(TacSimTradeView.ForSale, 0f);
            SetShown(false);
        }

        private Text Says(Font font)
        {
            var text = TacSimBarParts.Word(_root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(text);
            return text;
        }

        /// <summary>What the rows go by. In a small window the column has no room for more words than these.</summary>
        private static string FirstHead(TacSimSpreadOrder order, bool isWide) => order == TacSimSpreadOrder.ByGood
            ? isWide ? "Good · run, by flight time" : "Good · run, by flight"
            : isWide ? "Good · run, by what is left an hour" : "Good · run, by cr an hour";

        private static IReadOnlyList<TacSimKitColumn> Columns(TacSimSpreadOrder order, bool isWide)
        {
            TacSimKitColumn Figure(string head, float least) => new TacSimKitColumn { Head = head, Least = least, IsRight = true };
            return new[]
            {
                new TacSimKitColumn { Head = FirstHead(order, isWide), Least = 212f, Grows = true },
                Figure("Buy at", 55f), Figure("Sell at", 59f), Figure("Difference", 100f), Figure("Takes", 71f), Figure("Load", 99f), Figure("Flight", 103f), Figure("Fuel, stores", 94f), Figure("Is left", 94f),
                Figure("An hour", 91f), new TacSimKitColumn { Head = string.Empty, Least = 88f },
            };
        }

        // ---- What the player picks ------------------------------------------------------------------------------

        internal TacSimSpreadOrder Order
        {
            get => _order;
            set
            {
                _order = value;
                Redraw();
            }
        }

        internal bool FromHereOnly
        {
            get => _fromHereOnly;
            set
            {
                _fromHereOnly = value;
                Redraw();
            }
        }

        /// <summary>The tools of this view, from the right: the order, a place for the search, and the pill before it.</summary>
        /// <returns>Where the order begins. The exchange puts the search there.</returns>
        internal float Tools(TacSimTradeView view, float right)
        {
            bool on = view == TacSimTradeView.Spreads;
            TacSimKitWords.Switch(_orders.Root, on);
            TacSimKitWords.Switch(_fromHere.Root, on);
            if (!on) return right;
            _orders.Show(new[] { new TacSimKitChoice(nameof(TacSimSpreadOrder.ByGood), "By good"), new TacSimKitChoice(nameof(TacSimSpreadOrder.ByHour), "By what is left an hour") }, _order.ToString());
            float begins = _orders.LayOut(right, 0f);
            string elsewhere = Elsewhere;
            _fromHere.Show(new[] { new TacSimKitChoice(OnlyHere, elsewhere == null ? "From here only" : $"From {elsewhere} only") }, _fromHereOnly ? OnlyHere : null);
            // It has to be laid out before its width is known.
            float wide = _fromHere.LayOut(0f, 4f), ends = begins - TacSimExchange.Gap - TacSimExchange.SearchWidth - TacSimExchange.Gap;
            _fromHere.LayOut(ends - wide, 4f);
            return begins;
        }

        // ---- The view ---------------------------------------------------------------------------------------------

        public void SetShown(bool on)
        {
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
            // Each time that it comes it can ask again for what is old.
            (_askedForBulletin, _askedForChart, _missedChartFor) = (null, null, null);
        }

        public void Moved() => _desk.RowsMoved();
        public void ToTop() => _list.ToTop();

        public void Reset()
        {
            (_order, _fromHereOnly, _drawn) = (TacSimSpreadOrder.ByGood, false, default);
            _desk.Forget();
            _list.ToTop();
            (_askedForBulletin, _askedForChart, _missedChartFor) = (null, null, null);
        }

        public string Words
        {
            get
            {
                bool rows = _list.Table.Shown.Count > 0;
                var says = new List<string> { _line.text, _legend.gameObject.activeSelf ? _legend.text : null, _whySays };
                if (rows) says.AddRange(_list.Table.Shown);
                else says.Add(_list.Shown);
                says.Add(_foot.text);
                return string.Join("\n", says.Where(one => !string.IsNullOrEmpty(one)));
            }
        }

        internal TacSimKitList List => _list;
        internal IReadOnlyList<TacSimSpreadRun> Runs => _runs;
        internal IReadOnlyList<TacSimRoundTrip> Trips => _trips;
        internal TacSimKitTableRow RowOf(string key) => _rows.TryGetValue(key, out var row) ? row : null;

        private string _whySays;
        private string Search => _hud.Exchange.Search;

        /// <summary>The short name of the port where her ship lies while the player stands at another one, or null.</summary>
        private string Elsewhere
        {
            get
            {
                var trade = _hud.Trade;
                if (trade == null || trade.ActiveVenue.Length == 0) return null;
                string here = TacSimSpreads.Here(trade);
                return here.Length == 0 || here == TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade.ActiveVenue) ? null : Short(here, null);
            }
        }

        private string Short(string id, string name)
        {
            var markets = TacSimReference.MarketPortIds.Concat(_hud.Trade.BulletinByGood.Values.SelectMany(quotes => quotes.Select(quote => quote.PortName)));
            return TacSimTradeWords.ShortPort(id, name, markets);
        }

        private void Redraw()
        {
            if (_isShown && !_isDrawing && _hud.Terminal.IsOpen && _hud.ActiveTradeTab == TradeTerminalTab.Exchange) _hud.DrawTerminal();
        }

        public void Draw(TacSimTradeView view, Vector2 size)
        {
            _isDrawing = true;
            try
            {
                DrawAll(size);
            }
            finally
            {
                _isDrawing = false;
            }
        }

        private void DrawAll(Vector2 size)
        {
            var trade = _hud.Trade;
            TacSimPanelColumn.Stand(_root, 0f, 0f, size.x, size.y);
            _runs = TacSimSpreads.Runs(trade, _fromHereOnly, Search, _order);
            _trips = TacSimSpreads.Loops(trade, Search);
            NoteMissedChart(trade);

            float top = DrawLine(trade, size.x);
            // Why no run can be filed now stands here once. Without a connection the table says that by itself.
            string plan = _runs.Exists(run => TacSimSpreads.CanBePlanned(trade, run)) && _desk.WhyNot == null && _hud.ShipStop == null ? _hud.WhyNoRun(OrdersOf(1)) : null;
            _whySays = plan;
            float why = _why.Show(plan, TacSimKitLine.Tone.Reason, size.x);
            _why.Root.anchoredPosition = new Vector2(0f, -top);
            if (why > 0f) top += why + 10f;

            float foot = Mathf.Max(FootLeast, 11f + FootLine * TacSimKitWords.Lines(_foot, Foot, size.x)), table = Mathf.Max(0f, size.y - foot - top);
            TacSimPanelColumn.Stand(_footRule.rectTransform, 0f, size.y - foot, size.x, 1f);
            TacSimPanelColumn.Stand(_foot.rectTransform, 0f, size.y - foot + 11f, size.x, foot - 11f);

            _list.Place(0f, top, size.x, table);
            bool isWide = size.x >= WholeNamesFrom;
            if (_list.Table.Columns[0].Head != FirstHead(_order, isWide)) _list.Table.Columns = Columns(_order, isWide);
            var now = (_order, _fromHereOnly, Search);
            if (!now.Equals(_drawn)) _list.ToTop();
            _drawn = now;
            var rows = Rows(trade, isWide, plan != null);
            bool isNarrowed = Search.Length > 0 || _fromHereOnly;
            _list.Draw(Bulletin(trade), rows, Empty(trade), isNarrowed && trade.BulletinByGood.Count > 0 ? new TacSimAct { Id = "spreads:all", Label = "Show all", Local = ShowAll } : null);
        }

        /// <summary>The line over the table, and at its right what the disk of a row says.</summary>
        /// <returns>Where the table begins.</returns>
        private float DrawLine(TacSimTradeAndShipState trade, float width)
        {
            string here = TacSimSpreads.Here(trade), elsewhere = Elsewhere;
            string legend = here.Length == 0 || !_runs.Exists(run => run.StartsHere) ? string.Empty : elsewhere == null ? "starts here" : $"starts at {elsewhere}, where your ship lies";
            _legend.text = legend;
            float wide = legend.Length == 0 ? 0f : Mathf.Ceil(_legend.preferredWidth) + 2f;
            TacSimKitWords.Switch(_legend, legend.Length > 0);
            TacSimKitWords.Switch(_dot, legend.Length > 0);
            TacSimPanelColumn.Stand(_legend.rectTransform, width - wide, 0f, wide, LineHeight);
            TacSimPanelColumn.Stand(_dot.rectTransform, width - wide - 7f - DotSize, Mathf.Floor((LineHeight - DotSize) / 2f), DotSize, DotSize);
            float room = width - (wide > 0f ? wide + 7f + DotSize + 16f : 0f);
            float high = LineHeight * TacSimKitWords.Lines(_line, TacSimSpreads.BulletinLine(trade, trade.Rigs.Clock.Now), room);
            TacSimPanelColumn.Stand(_line.rectTransform, 0f, 0f, room, high);
            return high + 10f;
        }

        /// <summary>What was read holds until something else comes, also from a frame that no feed of the store has brought.</summary>
        private static PortSectionView Bulletin(TacSimTradeAndShipState trade)
        {
            var view = trade.BulletinView;
            return view.State == PortSectionState.Loading && trade.HasMarketBulletin ? new PortSectionView(PortSectionState.Data, JsonNode.NewObject(), JsonNode.NewObject()) : view;
        }

        private string Empty(TacSimTradeAndShipState trade)
        {
            if (trade.BulletinByGood.Count == 0) return "No bulletin has been published yet.";
            if (_fromHereOnly && TacSimSpreads.IsAtSea(trade)) return "Your ship is under way, so no run starts from it now.";
            if (Search.Length > 0) return _fromHereOnly ? $"No good or port of a run from {HereName(trade)} matches \"{Search}\"." : $"No good or port matches \"{Search}\".";
            return _fromHereOnly ? $"No run from {HereName(trade)} sells for more than it costs today." : "No run sells for more than it costs today.";
        }

        private static string HereName(TacSimTradeAndShipState trade)
        {
            string here = TacSimSpreads.Here(trade);
            return here.Length > 0 ? TacSimReference.PortName(here) : trade.PortHereName;
        }

        private void ShowAll()
        {
            _fromHereOnly = false;
            // It draws the window.
            _hud.Exchange.Find(string.Empty);
        }

        // ---- The rows ---------------------------------------------------------------------------------------------

        /// <summary>How many orders the runs take: to buy, to sail and to sell for each way, and one more to come here first when the filed plan and the new orders end elsewhere.</summary>
        private int OrdersOf(int ways)
        {
            string here = TacSimSpreads.Here(_hud.Trade);
            return 3 * ways + (TacSimEconomyParsers.DepartureToBuyPort(_hud.PlanAhead, here, here) == null ? 0 : 1);
        }

        private List<TacSimKitTableRow> Rows(TacSimTradeAndShipState trade, bool wholeNames, bool isPlanShut)
        {
            _rows.Clear();
            var rows = new List<TacSimKitTableRow>();
            void Add(TacSimKitTableRow row)
            {
                rows.Add(row);
                _rows[row.Key] = row;
            }
            string Port(string id, string name) => wholeNames ? string.IsNullOrEmpty(name) ? Short(id, null) : name : Short(id, name);
            string here = TacSimSpreads.Here(trade);
            Action To(string port) => port != here && _hud.CanSailTo(port) ? () => _hud.PlanTripTo(port) : (Action)null;

            string good = null;
            foreach (var run in _runs)
            {
                if (run.Good != good) Add(Head(trade, run));
                good = run.Good;
                Add(new TacSimKitTableRow
                {
                    Key = run.Key, Dot = run.StartsHere, Cells = Cells(trade, run, Port(run.From, run.FromName), Port(run.To, run.ToName), To(run.From), To(run.To)),
                    Second = TacSimSpreads.Under(run, Port(run.To, run.ToName)), SecondSpan = 10,
                    Acts = TacSimSpreads.CanBePlanned(trade, run) ? new[] { Plan(run.Key, isPlanShut, () => Load(run.To, $"{run.GoodName} → {run.ToName}", TacSimSpreads.Orders(_hud.Trade, _hud.PlanAhead, run))) } : null,
                });
            }
            if (_trips.Count == 0) return rows;
            // The longer run can be the only one that has no room in the plan.
            string why = isPlanShut || _desk.WhyNot != null || _hud.ShipStop != null ? null : _hud.WhyNoRun(OrdersOf(2));
            Add(new TacSimKitTableRow { Key = "group:loops", Group = OutAndBack, Aside = why });
            foreach (var trip in _trips)
            {
                string from = Port(trip.Out.From, trip.Out.FromName), to = Port(trip.Out.To, trip.Out.ToName);
                var cells = new TacSimKitCell[4];
                cells[0] = new TacSimKitCell { IsStrong = true, Span = 3, Parts = new[] { (from, (Action)null), (" → ", null), (to, To(trip.Out.To)), (" → ", null), (from, null) } };
                // No column has a figure here, so the sentence begins early enough for two lines.
                cells[3] = Sentence(TacSimSpreads.TripWords(trip), 7);
                Add(new TacSimKitTableRow
                {
                    Key = trip.Key, Dot = true, Cells = cells,
                    Acts = new[] { Plan(trip.Key, isPlanShut || why != null, () => Load(trip.Out.To, $"{trip.Out.FromName} → {trip.Out.ToName} → {trip.Out.FromName}", TacSimSpreads.Orders(_hud.Trade, _hud.PlanAhead, trip))) },
                });
            }
            return rows;
        }

        /// <summary>A good leads to its offers while the player stands where it is for sale.</summary>
        private TacSimKitTableRow Head(TacSimTradeAndShipState trade, TacSimSpreadRun run)
        {
            bool isSold = trade.ActiveVenue.Length > 0 && trade.Listings.Exists(row => !row.IsWantedBid && row.Quantity > 0 && TacSimTradeAndShipState.CanonicalGoodSlug(row.GoodCode) == run.Good);
            string name = run.GoodName;
            return new TacSimKitTableRow
            {
                Key = $"group:{run.Good}", Group = name, Aside = isSold ? "for sale here" : null,
                Cells = isSold ? new[] { new TacSimKitCell { IsStrong = true, Parts = new[] { (name, (Action)(() => _hud.JumpFromHistoryToExchange(name))) } } } : null,
            };
        }

        private static TacSimKitCell Figure(string words, TacSimKitInk ink = TacSimKitInk.Plain, string unit = null) => new TacSimKitCell { Words = words, Unit = unit, IsFigure = true, Ink = ink };
        private static TacSimKitCell Sentence(string words, int span) => new TacSimKitCell { Words = words, Ink = TacSimKitInk.Quiet, Span = span };
        private static TacSimKitCell Gain(long? minor) => minor == null ? null : Figure(TacSimTradeWords.Signed(minor.Value), minor > 0L ? TacSimKitInk.Gain : minor < 0L ? TacSimKitInk.Loss : TacSimKitInk.Plain);

        private TacSimKitCell[] Cells(TacSimTradeAndShipState trade, TacSimSpreadRun run, string from, string to, Action openFrom, Action openTo)
        {
            var cells = new TacSimKitCell[10];
            cells[0] = new TacSimKitCell { IsStrong = true, Parts = new[] { (from, openFrom), (" → ", null), (to, openTo) } };
            cells[1] = Figure(TacSimTradeWords.Number(run.AskMinor));
            cells[2] = Figure(TacSimTradeWords.Number(run.BidMinor));
            cells[3] = Figure($"{'+'}{TacSimTradeWords.Number(run.GainMinor)} · {run.Percent}%");
            cells[4] = Figure(TacSimTradeWords.Amount(run.Takes, run.Unit));
            // In place of the figures: without a flight from here there is nothing to work out.
            if (run.Flight == TacSimFlightState.NoRoute) cells[5] = Sentence($"No route from {run.FromName}, so no flight and nothing to work out.", 5);
            else if (run.Flight == TacSimFlightState.FromElsewhere)
                cells[5] = Sentence(Elsewhere is { } lies ? $"Flight not known. Times are known only from {lies}, where your ship lies." : "Flight not known from here. Times are known only from this port.", 5);
            if (cells[5] != null) return cells;

            cells[5] = run.Load == null ? trade.HasNoShip ? null : Figure(TacSimFeedWords.Unknown, TacSimKitInk.Quiet) : Figure(TacSimTradeWords.Amount(run.Load.Value, run.Unit), unit: $"· {TacSimSpreads.LimitWord(run.Limit)}");
            if (run.Flight == TacSimFlightState.NotRead) cells[6] = Sentence(HasNoChart ? NoAnswer : "The flight is being read.", 4);
            else if (run.Flight == TacSimFlightState.NotPlanned) cells[6] = Sentence("This passage cannot be planned now.", 4);
            if (run.Flight != TacSimFlightState.Known) return cells;
            cells[6] = Figure(TacSimSpreads.FlightWords(run.Seconds.Value));
            cells[7] = Figure(TacSimKitWords.Credits(run.CostMinor.Value), TacSimKitInk.Second);
            cells[8] = Gain(run.LeftMinor);
            cells[9] = Gain(run.HourMinor);
            return cells;
        }

        /// <summary>One press: it writes a draft and spends nothing. It is off without a word where one line over the table says why.</summary>
        private TacSimAct Plan(string key, bool isShut, Action load)
        {
            var act = _desk.WhyNot is { } why ? TacSimAct.Off(LoadPlan, why)
                : _hud.ShipStop is { } word ? TacSimAct.Off(word, null)
                : isShut ? TacSimAct.Off(LoadPlan, null)
                : new TacSimAct { Label = LoadPlan, Local = load };
            act.Id = $"{key}:plan";
            return act;
        }

        private void Load(string to, string label, List<string> orders) => _hud.LoadSpread(to, label, orders);

        // ---- What is old --------------------------------------------------------------------------------------------

        private long? _askedForBulletin;
        private float? _askedForChart;
        private string _missedChartFor;
        private float _missedSince, _looksAt;
        private bool _askedForMissed;

        /// <summary>Whether the chart of this port was asked for and did not come.</summary>
        private bool HasNoChart => _missedChartFor != null && Time.unscaledTime - _missedSince >= GivesUpAfter;

        private void NoteMissedChart(TacSimTradeAndShipState trade)
        {
            string here = TacSimSpreads.Here(trade);
            if (here.Length == 0 || trade.HasChartHere) _missedChartFor = null;
            else if (_missedChartFor != here) (_missedChartFor, _missedSince, _askedForMissed) = (here, Time.unscaledTime, false);
        }

        /// <summary>In each frame while it is on the screen, and it looks once a second: the bulletin gets older, and what is old is asked for again, once.</summary>
        internal void Look()
        {
            if (Time.unscaledTime < _looksAt || !_isShown || _hud.Trade == null) return;
            _looksAt = Time.unscaledTime + 1f;
            var trade = _hud.Trade;
            if (_hud.Terminal.IsSeen && _desk.WhyNot == null) AskAgain(trade);
            if (_line.text != TacSimSpreads.BulletinLine(trade, trade.Rigs.Clock.Now) || HasNoChart != _saidNoChart) Redraw();
            _saidNoChart = HasNoChart;
        }

        private bool _saidNoChart;

        private void AskAgain(TacSimTradeAndShipState trade)
        {
            double holds = TacSimSpreads.Day / TacSimIcRate.Now + BulletinLate;
            if (TacSimSpreads.AgeSeconds(trade, trade.Rigs.Clock.Now) > holds && _askedForBulletin != trade.BulletinPublishedIcSecs)
            {
                _askedForBulletin = trade.BulletinPublishedIcSecs;
                _hud.AskForTrade();
            }
            NoteMissedChart(trade);
            if (_missedChartFor != null && !_askedForMissed && Time.unscaledTime - _missedSince >= AsksAfter)
            {
                _askedForMissed = true;
                _hud.AskForSkyChart();
            }
            else if (trade.HasChartHere && Time.unscaledTime - trade.ChartReadAt >= ChartHolds && _askedForChart != trade.ChartReadAt)
            {
                _askedForChart = trade.ChartReadAt;
                _hud.AskForSkyChart();
            }
        }

        // ---- For the tests ------------------------------------------------------------------------------------------

        /// <summary>Presses the act of a row as the player does, when it is on.</summary>
        internal bool Press(string key)
        {
            var act = _rows.TryGetValue(key, out var row) ? row.Acts?.FirstOrDefault() : null;
            if (!_desk.CanGo(act)) return false;
            act.Local();
            return true;
        }

        /// <summary>Opens the port where a run begins or ends, or the offers of its good.</summary>
        internal bool Open(string key, int part)
        {
            var open = _rows.TryGetValue(key, out var row) && row.Cells?[0]?.Parts is { } parts && part < parts.Count ? parts[part].Open : null;
            open?.Invoke();
            return open != null;
        }
    }
}
