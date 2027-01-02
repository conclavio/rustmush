using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The prices of one good (board 10b-1): the box that picks it, four figures, and under them one list that scrolls. Over its rows stand the chart of past
    /// prices and the order book, which are only read. Its rows are what the player has on offer and on order of that good, and what the other ports ask and pay.
    /// It says which order each list has, and nothing of what is worth it.
    /// </summary>
    internal sealed class TacSimPricesView : ITacSimDeskPage
    {
        internal const string PageName = "PricesPage", BoxName = "PricesGood", PickerName = "PricesGoods", FindName = "PricesExchange", ListName = "PricesList", AloneName = "PricesAlone", ChartName = "PriceChart", BookName = "PriceBook";
        internal const string NoBulletinYet = "The bulletin has not come yet.", NoneKnown = "No prices are known here.", NothingInBulletin = "The bulletin has nothing on it.", NoRoute = "no route from here", NoHistory = "No answer on past prices.";
        private const string FindId = "prices:exchange", OwnNone = "You have nothing of it on offer, on order or sold.";
        internal const float BoxWide = 300f, BookWide = 278f, BetweenChartAndBook = 24f;
        private const float BesideBox = 14f, FiguresAt = 46f, FiguresHigh = 62f, ListAt = 118f, HeadHigh = 22f, UnderChart = 6f, SmallLine = 16f, UnderOver = 12f, LeastChart = 320f, PieceWide = 30f;
        /// <summary>How long the bulletin can take before the page says that there is none.</summary>
        internal const float GivesUpAfter = 15f;

        private static readonly TacSimKitColumn[] OwnColumns = TacSimListingRows.Columns.Select(column => new TacSimKitColumn { Least = column.Least, Grows = column.Grows, IsRight = column.IsRight, Air = column.Air }).ToArray();
        private static readonly TacSimKitColumn[] PortColumns =
        {
            new TacSimKitColumn { Grows = true }, new TacSimKitColumn { Least = 190f }, new TacSimKitColumn { Least = 190f }, new TacSimKitColumn { Least = 210f }, new TacSimKitColumn { Air = 0f },
        };

        private readonly TacSimHudController _hud;
        private readonly TacSimDeskTab _tab;
        private readonly TacSimPricesState _state;
        private readonly Font _font;
        private readonly RectTransform _root, _listBox, _aloneBox;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitBox _box;
        private readonly TacSimKitPicker _picker;
        private readonly TacSimKitButton _find;
        private readonly TacSimKitList _list, _alone;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        /// <summary>The parts over the rows, which are made once in the box that the list gives.</summary>
        private TacSimPagePen _overPen;
        private TacSimKitPriceChart _chart;
        private TacSimChartLines _legend;
        private TacSimKitTable _book;
        private RectTransform _bookBox;
        private bool _isShown, _counts;
        private float _looksAt, _waitsSince;
        private Vector2 _size;

        internal TacSimPricesView(TacSimHudController hud, TacSimDeskTab tab, TacSimPricesState state, Font font)
        {
            (_hud, _tab, _state, _font) = (hud, tab, state, font);
            _root = TacSimKitChoices.Root(tab.Host.Into, PageName);
            _pen = new TacSimPagePen(_root, font);
            _listBox = TacSimBarParts.Box(_root, ListName);
            _list = new TacSimKitList(_listBox, font, tab.Acts, AskTheBoard, OwnColumns, TacSimKitTable.Low);
            _list.Table.MoreColumns = new IReadOnlyList<TacSimKitColumn>[] { PortColumns };
            _aloneBox = TacSimBarParts.Box(_root, AloneName);
            _alone = new TacSimKitList(_aloneBox, font, tab.Acts, AskTheBoard, OwnColumns, TacSimKitTable.Low);
            _box = new TacSimKitBox(_root, BoxName, font, OpenGoods);
            _find = new TacSimKitButton(_root, FindName, font, tab.Acts, TacSimKitButton.Wide, ownLine: false, listens: false);
            _picker = new TacSimKitPicker(tab.Host.Lists, PickerName, font, Pick);
            _picker.OnLeft += Redraw;
            TacSimKitWords.Switch(_root, false);
        }

        // ---- For the tests ----------------------------------------------------------------------------------------------

        internal TacSimKitBox Box => _box;
        internal TacSimKitPicker Picker => _picker;
        internal TacSimKitList List => _list;
        internal TacSimKitList Alone => _alone;
        internal TacSimKitPriceChart Chart => _chart;
        internal TacSimKitTable Book => _book;
        internal TacSimKitButton Find => _find;

        // ---- The pick ---------------------------------------------------------------------------------------------------

        internal void Pick(string good)
        {
            if (good != _state.Picked)
            {
                _state.Pick(good);
                _tab.Acts.Disarm();
                _tab.Acts.RowsMoved();
                _list.ToTop();
            }
            Redraw();
        }

        private void OpenGoods()
        {
            if (_picker.Leave()) return;
            _picker.Open(new Vector2(0f, TacSimKitBox.Height + TacSimKitBox.UnderBox), BoxWide, Page, TacSimGoodsHere.Groups(_state.Goods()), _state.Picked);
            Redraw();
        }

        private Rect Page => new Rect(0f, 0f, _size.x, _size.y);

        private void Redraw()
        {
            if (_root != null && _isShown) _tab.Draw();
        }

        // ---- As a page --------------------------------------------------------------------------------------------------

        public string Title => TacSimMoneySections.NameOf(TacSimPricesSection.Prices);
        public string Line => _state.IsAway || _state.View(TacSimPricesState.Depth).Frame is not { } frame || frame["port_name"].IsNull ? null : $"at {frame.Str("port_name", TacSimFeedWords.Unknown)}";
        public string Words => TacSimPlanView.WordsOn(_root);

        public void SetShown(bool on)
        {
            bool comes = on && !_isShown;
            _isShown = on;
            if (!on) Leaves();
            else if (comes)
            {
                _hud.MarketAsk.Begin();
                _waitsSince = Time.unscaledTime;
            }
            TacSimKitWords.Switch(_root, on);
        }

        public void Follow()
        {
            _picker.Follow();
            if (Time.unscaledTime < _looksAt) return;
            _looksAt = Time.unscaledTime + 1f;
            // The times run, and a bulletin that does not come is given up.
            if (_counts) _tab.Draw();
        }

        public bool Leaves() => _picker.Leave();

        /// <summary>The state of the tab asks for all that it shows.</summary>
        public void Ask() => _waitsSince = Time.unscaledTime;

        public void Reset()
        {
            Leaves();
            foreach (var list in new[] { _list, _alone }) list.ToTop();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            _size = size;
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var depth = _state.View(TacSimPricesState.Depth);
            string good = _state.Picked;
            // Before the first answer, without one and after a refusal one list stands over the whole page.
            bool stands = (_state.IsAway || depth.Data != null) && good != null;
            TacSimKitWords.Switch(_listBox, stands);
            TacSimKitWords.Switch(_aloneBox, !stands);
            _pen.Begin();
            float top = DrawBox(good, depth, stands);
            if (stands && !_state.IsAway) DrawFigures(good, depth, size.x);
            _pen.End();
            if (!stands)
            {
                _find.Show(null);
                DrawAlone(depth, top, size);
                return;
            }
            DrawList(good, depth, _state.IsAway ? FiguresAt : ListAt, size);
        }

        /// <returns>Where what is under the box begins.</returns>
        private float DrawBox(string good, PortSectionView depth, bool stands)
        {
            bool isOff = good == null, has = _state.IsAway || depth.Data != null;
            TacSimKitWords.Switch(_box.Root, has);
            if (!has)
            {
                _picker.Leave();
                return 0f;
            }
            var goods = _state.Goods();
            if (_picker.IsOpen) _picker.Show(TacSimGoodsHere.Groups(goods), good);
            _box.Show(new TacSimKitBoxLook { Words = isOff ? null : TacSimGoodsHere.NameOf(_state.Trade, _state.IsAway ? null : depth.Data, good), Hint = "No good is known", WhyOff = isOff ? " " : null, IsOpen = _picker.IsOpen });
            _box.LayOut(0f, 0f, BoxWide);
            string many = null;
            if (_state.IsAway) many = isOff ? null : $"{TacSimTradeWords.Count(goods.Count)} goods in the bulletin and the hold";
            else if (depth.Data != null && depth.Data["total"].IsNumber)
            {
                long total = depth.Data.Long("total");
                string here = total == 1L ? "1 good here" : $"{TacSimTradeWords.Count(total)} goods here";
                many = TacSimPriceBook.RowOf(depth.Data, good) != null ? $"1 of {here}" : $"not on the board now · {here}";
            }
            if (many != null) _pen.Text(many, BoxWide + BesideBox, 10f, _size.x - BoxWide - BesideBox, 12, ink: TacSimPalette.TextMuted, line: SmallLine);
            var find = stands ? new TacSimAct { Id = FindId, Label = "On the Exchange", Local = _state.IsAway ? (Action)null : () => _hud.FindOnExchange(good, null) } : null;
            // Away from a port the line over the rows says why.
            float wide = find == null ? 0f : _find.WidthFor(find);
            _find.Show(find, wide);
            _find.Root.anchoredPosition = new Vector2(_size.x - wide, 0f);
            return FiguresAt;
        }

        /// <summary>What a page says without a good: that the book is on its way, was refused, or that nobody has a price for anything.</summary>
        private void DrawAlone(PortSectionView depth, float top, Vector2 size)
        {
            _counts = false;
            _alone.Place(0f, top, size.x, Mathf.Max(0f, size.y - top));
            if (!_state.IsAway && depth.Data == null)
            {
                _alone.Draw(depth, (List<TacSimKitTableRow>)null, string.Empty);
                return;
            }
            bool waits = _state.IsAway && _state.Trade?.HasMarketBulletin != true && Time.unscaledTime - _waitsSince < GivesUpAfter;
            _counts = waits;
            _alone.Draw(Plain(PortSectionView.Loading), new List<TacSimKitTableRow>(), waits ? NoBulletinYet : NoneKnown, waits ? null : new TacSimAct { Label = TacSimKitList.TryAgain, Local = AskTheBoard });
        }

        private void AskTheBoard()
        {
            Ask();
            _state.ActWent();
            Redraw();
        }

        /// <summary>A view for rows of more than one feed: the cut and the rows of each are said in their own place.</summary>
        private static PortSectionView Plain(params PortSectionView[] of)
        {
            var old = of.FirstOrDefault(view => view.Data != null && view.Trouble != null);
            return new PortSectionView(PortSectionState.Data, JsonNode.NewObject(), old?.Frame, old != null, old?.Trouble, old?.FailedAsk ?? 0);
        }

        // ---- The four figures -------------------------------------------------------------------------------------------

        private void DrawFigures(string good, PortSectionView depth, float width)
        {
            string unit = TacSimPriceBook.UnitOf(good), per = TacSimTradeWords.PerUnit(unit);
            var history = _state.View(TacSimPricesState.History);
            var series = TacSimPriceBook.RowOf(history.Data, good);
            var (isKnown, book) = TacSimPriceBook.Of(depth.Data, good);
            float wide = width / 4f;
            int at = 0;
            void Put(string label, string figure, string words, string under)
            {
                float x = Mathf.Floor(wide * at++);
                _pen.Box(x, FiguresAt, 1f, FiguresHigh, TacSimPalette.Hairline);
                _pen.Label(label, x + 13f, FiguresAt + 3f);
                float room = wide - 21f;
                if (figure != null)
                {
                    _pen.Text(figure, x + 13f, FiguresAt + 20f, room, 18, TacSimFace.Number, line: 24f);
                    _pen.Text(under, x + 13f, FiguresAt + 45f, room, 12, ink: TacSimPalette.TextMuted, line: SmallLine);
                }
                else _pen.Text(words, x + 13f, FiguresAt + 21f, room, ink: TacSimPalette.TextSecondary);
            }
            // These two are of the houses alone. A player can sell it all the same, and stands in the book.
            string Lacks(string none) => history.Data != null ? none : history.State == PortSectionState.Loading ? "not read yet" : TacSimFeedWords.Unknown;
            string Price(string key) => TacSimPriceBook.Minor(series, key) is { } minor ? TacSimKitWords.Credits(minor) : null;
            string NotSaid(JsonNode row, string key, string none) => row == null || row.ContainsKey(key) ? none : TacSimFeedWords.Unknown;
            Put("A house asks", Price("latest_ask_minor"), Lacks(NotSaid(series, "latest_ask_minor", TacSimPriceWords.NoSeller)), per);
            Put("A house pays", Price("latest_bid_minor"), Lacks(NotSaid(series, "latest_bid_minor", TacSimPriceWords.NoBuyer)), per);
            var (last, sum, days) = Traded(isKnown, book, depth.Data, unit);
            Put("Last sale", last.Figure, last.Words, per);
            Put("Traded", sum.Figure, sum.Words, days);
        }

        /// <summary>The last sale here and what was traded, which the server rounds down. Without a last sale there was none in that time, and with one a sum of 0 is less than the server counts.</summary>
        internal static ((string Figure, string Words) Last, (string Figure, string Words) Sum, string Days) Traded(bool isKnown, JsonNode book, JsonNode depth, string unit)
        {
            long days = Math.Max(1L, (depth?.Long("window_utc_secs") ?? 0L) / 86_400L);
            string window = depth == null || !depth["window_utc_secs"].IsNumber ? "lately" : days == 1L ? "in 1 real day" : $"in {days} real days";
            if (!isKnown) return ((null, TacSimFeedWords.Unknown), (null, TacSimFeedWords.Unknown), window);
            string none = $"no sale {window}";
            if (TacSimPriceBook.Minor(book, "last_trade_minor") is not { } last)
            {
                string says = book != null && !book.ContainsKey("last_trade_minor") ? TacSimFeedWords.Unknown : none;
                return ((null, says), (null, says), window);
            }
            string figure = TacSimKitWords.Credits(last);
            if (TacSimPriceBook.Minor(book, "traded_minor") is not { } traded) return ((figure, null), (null, TacSimFeedWords.Unknown), window);
            string few = unit == "each" || TacSimTradeWords.PerUnit(unit).Length == 0 ? "10 pieces" : TacSimTradeWords.Amount(10, unit);
            return ((figure, null), traded > 0L ? ($"about {TacSimKitWords.Credits(traded)}", null) : (null, $"less than {few} {window}"), window);
        }

        // ---- The chart, the book, and the rows under them ----------------------------------------------------------------

        private void DrawList(string good, PortSectionView depth, float top, Vector2 size)
        {
            var asks = _state.ListingAsks;
            var (listings, orders, sales) = (_state.View(TacSimListingRows.Listings), _state.View(TacSimListingRows.Orders), _state.View(TacSimListingRows.Sales));
            var own = TacSimListingRows.Of(good, listings.Data, orders.Data, sales.Data, asks);
            _counts = own.Count > 0;
            var rows = new List<TacSimKitTableRow>();
            if (_state.IsAway) rows.Add(new TacSimKitTableRow { Key = "prices:away", Says = TacSimPriceWords.NoneAway });
            if (asks.IsRunOut) rows.Add(new TacSimKitTableRow { Key = "prices:run", Says = TacSimListingRows.RunOut });
            bool has = listings.Data != null && orders.Data != null && sales.Data != null;
            rows.Add(new TacSimKitTableRow { Key = "prices:own", Group = "Yours, for this good", Aside = own.Count == 0 ? null : own.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) });
            rows.AddRange(own);
            if (!has) rows.Add(new TacSimKitTableRow { Key = "prices:own notice", Says = new[] { listings, orders, sales }.First(view => view.Data == null).Notice });
            else if (own.Count == 0) rows.Add(new TacSimKitTableRow { Key = "prices:own none", Says = OwnNone });
            rows.AddRange(OtherPorts(good));

            var view = Plain(_state.IsAway ? PortSectionView.Loading : depth, listings);
            float high = Mathf.Max(0f, size.y - top);
            _list.Place(0f, top, size.x, high);
            if (_state.IsAway) _list.Over(0f, null);
            else
            {
                _list.Over(_overHigh, (into, width) => PutOver(into, width, good, depth));
            }
            _isOtherHeight = false;
            _list.Draw(view, rows, string.Empty);
            if (_isOtherHeight && !_state.IsAway)
            {
                _list.Over(_overHigh, (into, width) => PutOver(into, width, good, depth));
                _list.Draw(view, rows, string.Empty);
            }
            _armed.Look(_list, high);
        }

        private void MakeOver(RectTransform into)
        {
            if (_overPen != null) return;
            _overPen = new TacSimPagePen(into, _font);
            _legend = TacSimChartLines.Make(into, "PriceLegend");
            _chart = new TacSimKitPriceChart(into, ChartName, _font);
            _bookBox = TacSimKitChoices.Root(into, BookName);
            var head = TacSimKitChoices.Root(_bookBox, "BookHead");
            var rows = TacSimKitChoices.Root(_bookBox, "BookRows");
            _book = new TacSimKitTable(head, rows, _font, _tab.Acts, TacSimKitTable.Low) { Columns = TacSimPriceBook.Columns };
        }

        private float _overHigh = TacSimKitPriceChart.Height + HeadHigh + 3f * SmallLine;

        /// <summary>The chart at the left, which grows with the window, and the book beside it. How high both are is known once they are drawn: when that is another height than the list was told of, the page draws it once more.</summary>
        private void PutOver(RectTransform into, float width, string good, PortSectionView depth)
        {
            MakeOver(into);
            _overPen.Begin();
            float high = Mathf.Max(DrawChart(good, Mathf.Max(LeastChart, width - BookWide - BetweenChartAndBook)), DrawBook(good, depth, width - BookWide)) + UnderOver;
            _overPen.End();
            if (Mathf.Abs(high - _overHigh) < 0.5f) return;
            (_overHigh, _isOtherHeight) = (high, true);
        }

        private bool _isOtherHeight;

        private float DrawChart(string good, float width)
        {
            var view = _state.View(TacSimPricesState.History);
            var series = TacSimPriceBook.RowOf(view.Data, good);
            var record = TacSimPriceRecord.Of(series, view.Frame);
            string per = TacSimTradeWords.PerUnit(TacSimPriceBook.UnitOf(good));
            long weeks = record == null ? 0L : record.Last - record.First + 1L;
            string head = record == null ? "Past prices here" : weeks == 1L ? "Here, 1 game week" : $"Here, {weeks} game weeks";
            _overPen.Label(head, 0f, 4f);
            if (record == null)
            {
                _chart.Show(null, 0f);
                _legend.Show(new List<TacSimChartLines.Line>());
                string says = view.Data != null ? TacSimPriceWords.NotKept : view.State == PortSectionState.Loading ? view.Notice : NoHistory;
                float high = HeadHigh + _overPen.Text(says, 0f, HeadHigh + 4f, width, ink: TacSimPalette.TextSecondary) + 8f;
                if (view.Data == null && view.State != PortSectionState.Loading)
                {
                    high += _overPen.Text(view.Notice == NoHistory ? null : view.Notice, 0f, high, width, 12, ink: TacSimPalette.TextMuted, line: SmallLine);
                    _overPen.Link(TacSimKitList.TryAgain, _overPen.WidthOf(TacSimKitList.TryAgain, face: TacSimFace.Strong), high + 2f, AskTheBoard);
                    high += TacSimPagePen.Body + 4f;
                }
                return high;
            }

            bool hasAsk = record.Weeks.Any(week => week.Ask != null), hasBid = record.Weeks.Any(week => week.Bid != null);
            var (ask, bid) = (TacSimPriceBook.Minor(series, "latest_ask_minor"), TacSimPriceBook.Minor(series, "latest_bid_minor"));
            var all = record.Weeks.SelectMany(week => new[] { week.Ask, week.Bid }).Concat(new[] { ask, bid }).Where(minor => minor != null).Select(minor => minor.Value).ToList();
            var scale = TacSimPriceScale.Of(all);
            var look = new TacSimPriceChartLook { Scale = scale, First = record.First, Last = record.Last, Axis = record.Marked.ConvertAll(week => (week, record.WordsOf(week))), Gaps = record.Gaps.ConvertAll(gap => (gap.From, gap.To, gap.Words)) };
            string End(long? now, string verb, string key, string none) => now is { } minor ? $"{verb} {TacSimTradeWords.Number(minor)}" : series.ContainsKey(key) ? none : TacSimFeedWords.Unknown;
            var lines = new List<TacSimPriceChartLine>();
            if (hasAsk || ask != null) lines.Add(new TacSimPriceChartLine { Words = TacSimPriceWords.Asks, End = End(ask, "asks", "latest_ask_minor", TacSimPriceWords.NoSeller), EndMinor = ask, Points = record.Weeks.Where(week => week.Ask != null).Select(week => (week.Week, week.Ask.Value)).ToList() });
            if (hasBid || bid != null) lines.Add(new TacSimPriceChartLine { Words = TacSimPriceWords.Pays, End = End(bid, "pays", "latest_bid_minor", TacSimPriceWords.NoBuyer), EndMinor = bid, IsDashed = true, Points = record.Weeks.Where(week => week.Bid != null).Select(week => (week.Week, week.Bid.Value)).ToList() });
            look.Lines = lines;

            // The names of the lines over the chart, each behind a piece of its line.
            TacSimPanelColumn.Stand((RectTransform)_legend.transform, 0f, 0f, width, HeadHigh);
            var pieces = new List<TacSimChartLines.Line>();
            float x = _overPen.WidthOf(head.ToUpperInvariant(), 11, TacSimFace.Label) + 18f;
            foreach (var line in lines)
            {
                TacSimKitPriceChart.Piece(pieces, line.IsDashed, x, 11f, PieceWide);
                x += PieceWide + 8f;
                _overPen.Text(line.Words, x, 3f, 0f, 12, ink: TacSimPalette.TextSecondary, line: SmallLine, rightEnd: x + _overPen.WidthOf(line.Words, 12));
                x += _overPen.WidthOf(line.Words, 12) + 18f;
            }
            _legend.Show(pieces);

            TacSimKitChoices.Place(_chart.Root, 0f, HeadHigh, width, TacSimKitPriceChart.Height);
            float y = HeadHigh + _chart.Show(look, width) + UnderChart;
            string caption = TacSimPriceWords.Caption(record, scale, per, view.Frame);
            // What failed here is the smaller half of the page, and says so in its own place.
            if (view.Trouble != null) caption += $" · {view.Notice}";
            return y + _overPen.Text(caption, 0f, y, width, 12, ink: TacSimPalette.TextMuted, line: SmallLine);
        }

        private float DrawBook(string good, PortSectionView depth, float left)
        {
            _overPen.Label("The book here", left, 4f);
            var (isKnown, row) = TacSimPriceBook.Of(depth.Data, good);
            var board = TacSimPriceBook.Board.Of(_state.Trade, depth.Frame?.Str("venue", string.Empty), good, _state.Data(TacSimListingRows.Listings));
            float high = _book.Draw(TacSimPriceBook.Rows(isKnown, row, board, good), BookWide, false);
            TacSimKitChoices.Place(_bookBox, left, HeadHigh, BookWide, high + 1f);
            TacSimKitChoices.Place((RectTransform)_bookBox.Find("BookRows"), 0f, 1f, BookWide, high);
            return HeadHigh + high + 1f;
        }

        // ---- The other ports --------------------------------------------------------------------------------------------

        private List<TacSimKitTableRow> OtherPorts(string good)
        {
            var rows = new List<TacSimKitTableRow>();
            var trade = _state.Trade;
            if (trade == null) return rows;
            bool hasChart = trade.HasChartHere && !TacSimSpreads.IsAtSea(trade);
            string age = TacSimSpreads.AgeSeconds(trade, trade.Rigs.Clock.Now) is { } secs ? $"from the free bulletin, {TacSimSpreads.Old(secs)}" : null;
            rows.Add(new TacSimKitTableRow { Key = "prices:ports", Group = hasChart ? "Other ports, by flight time" : "Other ports, by name", Aside = age });
            if (!trade.HasMarketBulletin)
            {
                rows.Add(new TacSimKitTableRow { Key = "prices:ports none", Says = NoBulletinYet });
                return rows;
            }
            var ports = TacSimOtherPorts.Of(trade, good, hasChart);
            string unit = TacSimPriceBook.UnitOf(good);
            foreach (var port in ports)
            {
                var flight = !hasChart ? null : new TacSimKitCell { Words = port.Seconds is { } flies ? TacSimChartWords.Span(flies) : NoRoute, IsWhole = true, Ink = port.Seconds == null ? TacSimKitInk.Quiet : TacSimKitInk.Plain, Second = port.Seconds is { } ic ? $"({TacSimChartWords.Game(ic)})" : null };
                var name = new TacSimKitCell { Words = port.Name };
                TacSimKitCell Side(long? minor, int many, string verb, string amount, string none) => minor is { } price && price > 0L
                    ? new TacSimKitCell { Words = $"{verb} {TacSimKitWords.Credits(price)}", IsWhole = true, Second = $"{amount} {TacSimTradeWords.Amount(many, unit)}" } : new TacSimKitCell { Words = none, Ink = TacSimKitInk.Quiet };
                rows.Add(new TacSimKitTableRow
                {
                    Key = $"port:{port.Id}", Set = 1,
                    Cells = port.Quote == null ? new[] { name, flight, new TacSimKitCell { Words = NothingInBulletin, Ink = TacSimKitInk.Quiet, Span = 2 }, null }
                        : new[] { name, flight, Side(port.Quote.BestAskMinor, port.Quote.AskQuantity, "asks", "has", "nobody sells it there"), Side(port.Quote.BestBidMinor, port.Quote.BidQuantity, "pays", "takes", "nobody buys it there") },
                });
            }
            if (ports.Count == 0) rows.Add(new TacSimKitTableRow { Key = "prices:ports empty", Says = NothingInBulletin });
            return rows;
        }
    }

    /// <summary>A port of the bulletin other than the one here, with its row for a good, if it has one.</summary>
    internal sealed class TacSimOtherPort
    {
        public string Id, Name;
        /// <summary>How long the flight takes in seconds of the game, or null without a route.</summary>
        public double? Seconds;
        public PortBulletinQuote Quote;
    }

    internal static class TacSimOtherPorts
    {
        /// <summary>Every port that the bulletin names, but that where the player is: those with a route by the time of the flight, and behind them the others by name.</summary>
        internal static List<TacSimOtherPort> Of(TacSimTradeAndShipState trade, string good, bool hasChart)
        {
            string here = TacSimSpreads.Here(trade), from = trade.PlanningPort;
            if (here.Length == 0 && trade.ActiveVenue.Length > 0) here = TacSimTradeAndShipState.VenueNamed(trade.ActiveVenue, out _);
            var ports = new Dictionary<string, TacSimOtherPort>(StringComparer.Ordinal);
            foreach (var quote in trade.BulletinByGood.Values.Where(list => list != null).SelectMany(list => list).Where(quote => quote != null))
            {
                string id = TacSimSpreads.PortOf(quote);
                if (id.Length == 0 || id == here || ports.ContainsKey(id)) continue;
                ports.Add(id, new TacSimOtherPort { Id = id, Name = string.IsNullOrEmpty(quote.PortName) ? id : quote.PortName, Seconds = hasChart && trade.ClearsFor(id) ? trade.PassageInView(from, id)?.Seconds : null });
            }
            foreach (var quote in TacSimSpreads.Quotes(trade, good))
                if (ports.TryGetValue(TacSimSpreads.PortOf(quote), out var port)) port.Quote ??= quote;
            return ports.Values.OrderBy(port => port.Seconds ?? double.MaxValue).ThenBy(port => port.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
