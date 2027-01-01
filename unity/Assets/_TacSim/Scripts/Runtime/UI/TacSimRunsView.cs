using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The page Runs from here: every run of the free bulletin that starts where the ship lies, by the time of its flight, and the one that the player
    /// has opened beside it. Nothing is marked, sorted or opened for the player. The time that they have only sets heads of groups into the list.
    /// </summary>
    internal sealed class TacSimRunsView : ITacSimSailingView
    {
        /// <summary>The names in the scene of the choices of a time, each with its name behind it, and of the field for an hour.</summary>
        internal const string TimesName = "RunTimes", HourName = "RunBackAt";
        internal const string Question = "How long do you have?", OrBackAt = "or back at", HourHint = "07:10, your time";
        private const float Under = 52f, CardWide = 352f, Between = 24f, FieldWide = 150f, Gap = 12f, FootLine = 16f, FootAir = 12f, LineAir = 10f;

        private readonly TacSimHudController _hud;
        private readonly RectTransform _root, _box;
        private readonly TacSimKitDesk _desk;
        private readonly Text _question, _orBack, _foot, _notOpened;
        private readonly TacSimKitSegments _times;
        private readonly TacSimKitField _hour;
        private readonly TacSimKitLine _line;
        private readonly TacSimKitButton _act;
        private readonly TacSimTextLink _openPlan;
        private readonly TacSimKitList _list;

        private TacSimRunTime? _time;
        private string _typed = string.Empty, _opened, _says, _saidBad;
        private long? _backAt;
        private bool _isShown, _isDrawing, _saidNoChart;
        private float _looksAt, _high;
        private int _within;
        private List<TacSimSpreadRun> _runs = new List<TacSimSpreadRun>();
        private List<TacSimRunSites> _sites = new List<TacSimRunSites>();

        internal TacSimRunsView(TacSimHudController hud, RectTransform into, Font font)
        {
            _hud = hud;
            _root = TacSimKitChoices.Root(into, "RunsView");
            _desk = new TacSimKitDesk(_ => { }, () => hud.WhyNothingGoes, () => hud.Terminal.IsSeen && hud.Sailing.Page == TacSimSailingPage.Runs);
            _question = TacSimBarParts.Word(_root, font, Question, 16, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _orBack = TacSimBarParts.Word(_root, font, OrBackAt, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            _times = new TacSimKitSegments(_root, TimesName, font, id => Pick((TacSimRunTime)Enum.Parse(typeof(TacSimRunTime), id)));
            // It changes the page alone, and nothing of it is sent.
            _hour = new TacSimKitField(_root, HourName, font, () => null);
            _line = new TacSimKitLine(_root, font);
            _act = new TacSimKitButton(_root, "RunsAct", font, _desk, TacSimKitButton.InCard, ownLine: false);
            _openPlan = new TacSimTextLink(_root, "RunsOpenPlan", font, () => hud.OpenSailing(TacSimSailingPage.Plan), "Open the plan");
            _box = TacSimBarParts.Box(_root, "RunsTable");
            _list = new TacSimKitList(_box, font, _desk, () => hud.AskAgainFor(TacSimSailingPage.Runs), Columns, TacSimKitTable.Low);
            _foot = Small(font);
            _notOpened = Small(font);
            Card = new TacSimRunCard(hud, _root, font, _desk, key => hud.OpenTonight(key, _typed, _backAt));
            _desk.OnChanged += Redraw;
            SetShown(false);
        }

        private Text Small(Font font)
        {
            var text = TacSimBarParts.Word(_root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(text);
            return text;
        }

        private static readonly TacSimKitColumn[] Columns =
        {
            new TacSimKitColumn { Head = "Run, by flight time", Least = 306f, Grows = true }, new TacSimKitColumn { Head = "Load", Least = 92f, IsRight = true }, new TacSimKitColumn { Head = "Flight, fuel", Least = 104f, IsRight = true },
            new TacSimKitColumn { Head = "Is left", Least = 96f, IsRight = true }, new TacSimKitColumn { Head = "An hour", Least = 92f, IsRight = true }, new TacSimKitColumn(),
        };

        // ---- What the player picks ----------------------------------------------------------------------------------

        internal TacSimRunTime? PickedTime => _time;
        internal string Opened => _opened;

        /// <summary>A second press on the same time takes it away.</summary>
        internal void Pick(TacSimRunTime time)
        {
            _time = _time == time ? (TacSimRunTime?)null : time;
            (_typed, _backAt) = (string.Empty, null);
            _desk.RowsMoved();
            Redraw();
        }

        /// <summary>The hour that the player wants to be back at, in their own time. It is the next such hour from the moment that it was typed, and stays that one.</summary>
        internal void BackAt(string typed)
        {
            _typed = typed ?? string.Empty;
            long now = TacSimOwnTime.Now;
            long? today = TacSimOwnTime.MomentOf(_typed, 0, now);
            _backAt = today > now ? today : TacSimOwnTime.MomentOf(_typed, 1, now);
            if (_typed.Trim().Length > 0) _time = null;
            Redraw();
        }

        /// <summary>A press on a row opens its run, and the next one closes it.</summary>
        internal void Open(string key)
        {
            _opened = _opened == key ? null : key;
            Redraw();
        }

        // ---- The page -----------------------------------------------------------------------------------------------

        public void SetShown(bool on)
        {
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
            if (!on) _hour.Leave();
            // Each time that it comes it can ask again for what is old.
            _hud.MarketAsk.Begin();
        }

        public void Reset()
        {
            (_time, _typed, _backAt, _opened) = (null, string.Empty, null, null);
            _hour.Empty();
            _desk.Forget();
            _list.ToTop();
            _hud.MarketAsk.Begin();
        }

        /// <summary>It has no list that opens. The field gives the keys back.</summary>
        public bool Leaves()
        {
            _hour.Leave();
            return false;
        }

        internal TacSimRunCard Card { get; }
        internal TacSimKitList List => _list;
        internal IReadOnlyList<TacSimSpreadRun> Runs => _runs;
        internal TacSimKitField HourField => _hour;
        internal TacSimKitButton Act => _act;
        internal TacSimTextLink OpenPlan => _openPlan;

        public string Words
        {
            get
            {
                static bool IsOn(Component part) => part.gameObject.activeSelf;
                var says = new List<string>();
                if (IsOn(_question)) says.Add(_question.text);
                says.Add(_says);
                if (IsOn(_act.Root)) says.Add(_act.Says);
                if (IsOn(_openPlan.Root)) says.Add(_openPlan.Words);
                if (IsOn(_box))
                {
                    if (_list.Table.Shown.Count > 0) says.AddRange(_list.Table.Shown);
                    else says.Add(_list.Shown);
                }
                if (IsOn(_foot)) says.Add(_foot.text);
                if (Card.IsShown) says.Add(Card.Frame.Shown);
                else if (IsOn(_notOpened)) says.Add(_notOpened.text);
                return string.Join("\n", says.Where(one => !string.IsNullOrEmpty(one)));
            }
        }

        private void Redraw()
        {
            if (_isShown && !_isDrawing) _hud.Sailing.Draw();
        }

        public void Draw(Vector2 size)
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
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            string none = TacSimRunWords.WhyNone(trade);
            bool isListed = none == null;
            foreach (var part in new Component[] { _question, _times.Root, _orBack, _hour.Root, _box, _foot }) TacSimKitWords.Switch(part, isListed);
            TacSimKitWords.Switch(_openPlan.Root, trade.HasPassage);
            if (!isListed)
            {
                (_runs, _sites) = (new List<TacSimSpreadRun>(), new List<TacSimRunSites>());
                TacSimKitWords.Switch(_notOpened, false);
                Card.Draw(null, false, 0f, 0f, 0f, 0f);
                float high = Say(none, TacSimKitLine.Tone.Reason, trade.IsOnPad ? new TacSimAct { Id = "runs:departure", Label = "Departure", Local = () => _hud.OpenSailing(TacSimSailingPage.Departure) } : null, 0f, size.x);
                _openPlan.Stand(0f, high + LineAir);
                return;
            }

            DrawQuestion();
            _hud.MarketAsk.Note(trade);
            _runs = TacSimSpreads.Runs(trade, true, null, TacSimSpreadOrder.ByFlight);
            _sites = TacSimRunWords.Sites(trade);
            bool hasNoChart = _saidNoChart = _hud.MarketAsk.HasNoChart;
            long now = TacSimOwnTime.Now;
            var limit = TacSimRunLimit.Of(_time, _backAt, now);
            _within = CountWithin(limit);

            float wide = size.x - Between - CardWide, top = Under;
            float strip = DrawLine(trade, limit, hasNoChart, now, top, wide);
            if (strip > 0f) top += strip + LineAir;
            float foot = FootAir + FootLine * TacSimKitWords.Lines(_foot, TacSimRunWords.Foot(trade), wide), most = Mathf.Max(0f, size.y - top - foot);
            var rows = Rows(trade, limit, hasNoChart);
            // The words under the list stand right under its last row, and at the lower edge when the rows need more room than there is.
            DrawList(trade, rows, top, wide, _high <= 0f ? most : Mathf.Min(_high, most));
            float needs = Mathf.Min(most, _list.Needs);
            if (needs != _high) DrawList(trade, rows, top, wide, needs);
            TacSimPanelColumn.Stand(_foot.rectTransform, 0f, top + _high + FootAir, wide, foot - FootAir);

            var opened = _runs.Find(run => run.Key == _opened);
            if (opened == null) _opened = null;
            TacSimKitWords.Switch(_notOpened, opened == null && _runs.Count > 0);
            _notOpened.text = _time == TacSimRunTime.Night || _backAt > now ? TacSimRunWords.NotOpenedForNight : TacSimRunWords.NotOpened;
            TacSimPanelColumn.Stand(_notOpened.rectTransform, wide + Between, Under + 7f, CardWide, 2f * FootLine);
            Card.Draw(opened, hasNoChart, wide + Between, Under, CardWide, Mathf.Max(0f, size.y - Under));
        }

        private void DrawList(TacSimTradeAndShipState trade, List<TacSimKitTableRow> rows, float top, float width, float height)
        {
            _high = height;
            _list.Place(0f, top, width, height);
            _list.Draw(TacSimSpreadsView.Bulletin(trade), rows, trade.BulletinByGood.Count == 0 ? TacSimRunWords.NoPrices : TacSimRunWords.NoGain);
        }

        private void DrawQuestion()
        {
            float x = Mathf.Ceil(_question.preferredWidth);
            TacSimPanelColumn.Stand(_question.rectTransform, 0f, 0f, x, TacSimKitSegments.Height);
            x += Gap;
            _times.Show(new[]
            {
                new TacSimKitChoice(nameof(TacSimRunTime.AnHour), "About an hour"), new TacSimKitChoice(nameof(TacSimRunTime.Evening), "An evening · up to 3 h"), new TacSimKitChoice(nameof(TacSimRunTime.Night), "A night · 6 to 10 h"),
            }, _time?.ToString());
            // As wide as its words: with the letters of the font that is the 402 of the board.
            float times = -_times.LayOut(0f, 0f);
            _times.LayOut(x + times, 0f);
            x += times + Gap;
            float or = Mathf.Ceil(_orBack.preferredWidth);
            TacSimPanelColumn.Stand(_orBack.rectTransform, x, 0f, or, TacSimKitSegments.Height);
            x += or + Gap;
            _hour.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = TacSimKitSegments.Height, Hint = HourHint, Words = _typed, OnEdit = BackAt, Most = 5, IsWrong = WhyBadHour(TacSimOwnTime.Now) != null }, FieldWide);
            TacSimKitChoices.Place(_hour.Root, x, 0f, FieldWide, TacSimKitSegments.Height);
        }

        private string WhyBadHour(long now) => _typed.Trim().Length == 0 ? null : _backAt == null ? TacSimRunWords.NoHour : _backAt <= now ? TacSimRunWords.HourIsOver : null;

        /// <summary>One sentence over the list, with an act under it where there is one.</summary>
        /// <returns>Its height, or 0 without one.</returns>
        private float DrawLine(TacSimTradeAndShipState trade, TacSimRunLimit limit, bool hasNoChart, long now, float top, float width)
        {
            _saidBad = WhyBadHour(now);
            if (_saidBad is { } bad) return Say(bad, TacSimKitLine.Tone.Refused, null, top, width);
            if (trade.KnowsPort && trade.ShipHullId.Length == 0)
                return Say(TacSimTreasury.NoCharter, TacSimKitLine.Tone.Reason, new TacSimAct { Id = "runs:coop", Label = "Open the Co-op desk", Local = () => _hud.SendCommand("ui:open_coop_enrol") }, top, width);
            if (hasNoChart && _runs.Count > 0)
                return Say(TacSimSpreadsView.NoAnswer, TacSimKitLine.Tone.Reason, _desk.WhyNot == null ? new TacSimAct { Id = "runs:chart", Label = TacSimKitList.TryAgain, Local = AskForTheChart } : null, top, width);
            return Say(TacSimRunWords.NoneFits(_runs, limit), TacSimKitLine.Tone.Reason, null, top, width);
        }

        private void AskForTheChart()
        {
            _hud.MarketAsk.Begin();
            _hud.AskForSkyChart();
            Redraw();
        }

        private float Say(string words, TacSimKitLine.Tone tone, TacSimAct act, float top, float width)
        {
            _says = words;
            float high = _line.Show(words, tone, width);
            _line.Root.anchoredPosition = new Vector2(0f, -top);
            _act.Show(act, act == null ? 0f : _act.WidthFor(act));
            if (act == null) return high;
            _act.Root.anchoredPosition = new Vector2(0f, -top - high - LineAir);
            return high + LineAir + TacSimKitButton.InCard;
        }

        // ---- The rows -----------------------------------------------------------------------------------------------

        private int CountWithin(TacSimRunLimit limit) => limit.Within == null ? 0 : _runs.Select(run => run.Seconds).Concat(_sites.Select(site => site.Seconds)).Count(secs => secs.HasValue && limit.Holds(secs.Value));

        private List<TacSimKitTableRow> Rows(TacSimTradeAndShipState trade, TacSimRunLimit limit, bool hasNoChart)
        {
            // By seconds, and of two that take as long the sites stand first, as nothing else says which.
            var all = _sites.Select(site => (site.Seconds, Name: site.Body, Rank: 0, Row: RowOf(site))).Concat(_runs.Select((run, at) => (run.Seconds, Name: string.Empty, Rank: 1 + at, Row: RowOf(trade, run, hasNoChart))))
                .OrderBy(one => one.Seconds ?? double.MaxValue).ThenBy(one => one.Rank).ThenBy(one => one.Name, StringComparer.Ordinal).ToList();
            // With nothing so short the line over the list says it, and a group with nothing in it says no more.
            if (_within == 0) return all.Select(one => one.Row).ToList();
            var rows = new List<TacSimKitTableRow>();
            string group = null;
            foreach (var one in all)
            {
                string head = one.Seconds == null ? TacSimRunWords.NoFlight : limit.Holds(one.Seconds.Value) ? limit.Inside : limit.Beyond;
                if (head != group) rows.Add(new TacSimKitTableRow { Key = $"group:{(one.Seconds == null ? "none" : limit.Holds(one.Seconds.Value) ? "within" : "beyond")}", Group = head });
                group = head;
                rows.Add(one.Row);
            }
            return rows;
        }

        private static TacSimKitCell Figure(string words, TacSimKitInk ink = TacSimKitInk.Plain) => new TacSimKitCell { Words = words, IsFigure = true, Ink = ink };
        private static TacSimKitCell Gain(long? minor) => minor == null ? null : Figure(TacSimTradeWords.Signed(minor.Value), minor > 0L ? TacSimKitInk.Gain : minor < 0L ? TacSimKitInk.Loss : TacSimKitInk.Plain);
        private static TacSimKitCell Sentence(string words, int span) => new TacSimKitCell { Words = words, Ink = TacSimKitInk.Quiet, Span = span };

        private TacSimKitTableRow RowOf(TacSimTradeAndShipState trade, TacSimSpreadRun run, bool hasNoChart)
        {
            var cells = new TacSimKitCell[5];
            cells[0] = new TacSimKitCell
            {
                IsStrong = true, Parts = new[] { (run.ToName, _hud.CanSailTo(run.To) ? () => _hud.OpenSailing(TacSimSailingPage.Departure, run.To) : (Action)null), ($" · {run.GoodName}", null) },
                Second = $"buy at {TacSimTradeWords.Number(run.AskMinor)}, sells at {TacSimTradeWords.Number(run.BidMinor)} · buyer takes {TacSimTradeWords.Amount(run.Takes, run.Unit)}",
            };
            if (trade.ShipHullId.Length > 0)
            {
                cells[1] = Figure(run.Load == null ? TacSimFeedWords.Unknown : TacSimTradeWords.Amount(run.Load.Value, run.Unit), run.Load == null ? TacSimKitInk.Quiet : TacSimKitInk.Plain);
                cells[1].Second = run.Load == null ? null : TacSimSpreads.LimitWord(run.Limit);
            }
            if (run.Seconds == null) cells[2] = Sentence(TacSimSpreads.NoFlightWords(run, hasNoChart), 3);
            else
            {
                cells[2] = Figure(TacSimSpreads.FlightWords(run.Seconds.Value));
                (cells[2].Second, cells[2].SecondIsFigure) = ($"{run.BurnT} t", true);
                cells[3] = Gain(run.LeftMinor);
                cells[4] = Gain(run.HourMinor);
            }
            return new TacSimKitTableRow { Key = run.Key, Cells = cells, IsPicked = run.Key == _opened, Open = () => Open(run.Key) };
        }

        private TacSimKitTableRow RowOf(TacSimRunSites sites)
        {
            var cells = new TacSimKitCell[5];
            cells[0] = new TacSimKitCell { Parts = new[] { (TacSimRunWords.SitesWords(sites), (Action)(() => _hud.OpenSailing(TacSimSailingPage.Departure, opensPlaces: true))), (" · mining ground", null) } };
            if (sites.Seconds == null) cells[2] = Sentence(TacSimChartRows.NotPlannable, 3);
            else
            {
                // On one line, over the column of the load, which these have none of.
                cells[1] = Figure($"{(sites.IsLeast ? "from " : string.Empty)}{TacSimSpreads.FlightWords(sites.Seconds.Value)} · {sites.BurnT} t");
                cells[1].Span = 2;
            }
            return new TacSimKitTableRow { Key = sites.Key, Cells = cells };
        }

        // ---- What moves by itself -----------------------------------------------------------------------------------

        /// <summary>In each frame while the page is open. Once a second it looks whether a run went over the hour that was typed, and asks for what is old.</summary>
        public void Follow()
        {
            _hour.Follow();
            if (Time.unscaledTime < _looksAt || !_isShown || _hud.Trade == null) return;
            _looksAt = Time.unscaledTime + 1f;
            var trade = _hud.Trade;
            if (_box.gameObject.activeSelf && _hud.Terminal.IsSeen && _desk.WhyNot == null) _hud.MarketAsk.Look(trade);
            long now = TacSimOwnTime.Now;
            string none = TacSimRunWords.WhyNone(trade);
            bool isOther = none != null ? none != _says
                : _foot.text != TacSimRunWords.Foot(trade) || _hud.MarketAsk.HasNoChart != _saidNoChart || WhyBadHour(now) != _saidBad || CountWithin(TacSimRunLimit.Of(_time, _backAt, now)) != _within;
            if (isOther) Redraw();
        }
    }
}
