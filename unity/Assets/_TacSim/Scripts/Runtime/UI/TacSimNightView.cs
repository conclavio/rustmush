using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The page Tonight of the tab Sailing plan (board E): what the ship does while the player is logged off. At the left the hour when they are back
    /// and the run, at the right the orders that come of it, what they do and when, and the button that puts them under "To file". Nothing is checked
    /// or filed here, and no run is picked for the player. The figures are those of <see cref="TacSimNight"/>.
    /// </summary>
    internal sealed class TacSimNightView : ITacSimSailingView
    {
        internal const string AddId = "night:add", BackName = "NightBack", OpenPlanName = "NightOpenPlan", WayName = "NightWay", RunsName = "NightRuns";
        private const float HeadHigh = 28f, UnderHead = 14f, LeftWide = 500f, RightAt = 536f, ListWide = 440f, LineAir = 6f, Gap = 8f;
        /// <summary>Right of the fields, for the scroll bar: it stands at the outer end, 4 from them.</summary>
        private const float BarRoom = 12f;
        private const float HourWide = 104f, RunWide = 240f, LoadWide = 92f, SaleWide = 160f, SentenceLine = 18f, SmallLine = 16f, LinkAir = 3f;
        /// <summary>Over the words under the orders, over the button, and under it.</summary>
        private const float OverWords = 12f, OverAdd = 10f, UnderAdd = 6f;
        /// <summary>The head and one whole row, when the words need the rest. The list scrolls.</summary>
        private const float LeastList = TacSimKitTable.GroupHeight + 50f;

        private readonly TacSimHudController _hud;
        private readonly Font _font;
        private readonly RectTransform _root, _left, _content, _right, _table;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimTextLink _toRuns, _openPlan, _way;
        private readonly Text _title, _about, _behindHour, _sells, _sentence, _quiet, _pickOne, _underAdd;
        private readonly ScrollRect _scroll;
        private readonly TacSimKitFormField _backAt, _runField, _short, _arrive, _onArrival;
        private readonly TacSimKitField _hour, _load, _buyLimit, _saleLimit;
        private readonly TacSimKitBox _runs;
        private readonly TacSimKitSegments _parts, _arrivals;
        private readonly TacSimKitPicker _picker;
        private readonly TacSimKitList _list;
        private readonly TacSimKitButton _add, _act, _tryAgain;
        private readonly TacSimKitLine _why;
        private readonly List<TacSimKitLine> _leftLines = new List<TacSimKitLine>(), _rightLines = new List<TacSimKitLine>();
        private readonly TacSimNight _night = new TacSimNight();

        private TacSimNightLook _look;
        private Action _opensWay;
        private Vector2 _size, _pickerFor;
        private float _y, _boxFoot, _looksAt;
        private int _leftUsed, _rightUsed;
        private bool _isShown, _isDrawing;
        private string _drawnFor, _runDrawn;

        internal TacSimNightView(TacSimHudController hud, RectTransform into, Font font)
        {
            (_hud, _font) = (hud, font);
            _root = TacSimKitChoices.Root(into, "NightView");
            _desk = new TacSimKitDesk(_ => { }, () => hud.WhyNothingGoes, () => hud.Terminal.IsSeen && hud.Sailing.Page == TacSimSailingPage.Tonight);
            _toRuns = new TacSimTextLink(_root, BackName, font, () => hud.Sailing.Show(TacSimSailingPage.Runs), "‹ Runs from here");
            _title = Word(_root, 20, FontStyle.Bold, TacSimPalette.Text, TextAnchor.MiddleLeft, TacSimNightWords.Title);
            _about = Word(_root, 13, FontStyle.Normal, TacSimPalette.TextMuted, TextAnchor.MiddleLeft, TacSimNightWords.About);

            _left = TacSimBarParts.Box(_root, "NightFields");
            _left.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _left.gameObject.AddComponent<RectMask2D>();
            _content = TacSimBarParts.Box(_left, "NightFieldsContent");
            _content.anchorMin = _content.anchorMax = _content.pivot = Vector2.up;
            _scroll = TacSimKitScroll.Make(_left, _content);

            _backAt = Field("BackAt");
            // All of these change the page alone, and nothing of them is sent.
            TacSimKitField Typed(TacSimKitFormField on, string name) => new TacSimKitField(on.Root, name, font, () => null) { SaysWhy = false };
            _hour = Typed(_backAt, "NightHour");
            _behindHour = Word(_backAt.Root, 13, FontStyle.Normal, TacSimPalette.TextMuted, TextAnchor.MiddleLeft);
            _runField = Field("Run");
            _runs = new TacSimKitBox(_runField.Root, RunsName, font, OpenRuns);
            _load = Typed(_runField, "NightLoad");
            _buyLimit = Typed(_runField, "NightBuyLimit");
            _short = Field("Short");
            _parts = new TacSimKitSegments(_short.Root, "NightShort", font, id => Change(() => _night.Short = id));
            _arrive = Field("Arrive");
            _arrivals = new TacSimKitSegments(_arrive.Root, "NightArrive", font, id => Change(() => _night.Arrival = id), wordsAlone: true);
            _onArrival = Field("OnArrival");
            _sells = Word(_onArrival.Root, 13, FontStyle.Bold, TacSimPalette.Text, TextAnchor.MiddleLeft);
            _saleLimit = Typed(_onArrival, "NightSaleLimit");

            _right = TacSimKitChoices.Root(_root, "NightOrders");
            _table = TacSimBarParts.Box(_right, "NightTable");
            _list = new TacSimKitList(_table, font, _desk, () => hud.AskAgainFor(TacSimSailingPage.Tonight), TacSimPlanRows.Columns, TacSimKitTable.Low);
            _sentence = Word(_right, 13, FontStyle.Normal, TacSimPalette.Text, TextAnchor.UpperLeft);
            _quiet = Word(_right, 12, FontStyle.Normal, TacSimPalette.TextMuted, TextAnchor.UpperLeft);
            _pickOne = Word(_right, 13, FontStyle.Normal, TacSimPalette.TextMuted, TextAnchor.UpperLeft);
            _underAdd = Word(_right, 12, FontStyle.Normal, TacSimPalette.TextMuted, TextAnchor.UpperLeft);
            foreach (var text in new[] { _sentence, _quiet, _pickOne, _underAdd }) text.horizontalOverflow = HorizontalWrapMode.Wrap;
            _why = new TacSimKitLine(_right, font);
            _add = new TacSimKitButton(_right, "NightAdd", font, _desk, TacSimKitButton.Primary, ownLine: false) { Fills = true };
            _openPlan = new TacSimTextLink(_right, OpenPlanName, font, () => hud.OpenSailing(TacSimSailingPage.Plan), "Open the plan");
            _way = new TacSimTextLink(_right, WayName, font, () => _opensWay?.Invoke(), TacSimDepartureActs.Walk);
            _tryAgain = new TacSimKitButton(_content, "NightTryAgain", font, _desk, TacSimKitButton.InCard, ownLine: false);
            _act = new TacSimKitButton(_root, "NightAct", font, _desk, TacSimKitButton.InCard, ownLine: false);
            // Last, so that it lies over all of the page.
            _picker = new TacSimKitPicker(_root, "NightRunList", font, Pick);
            _picker.OnLeft += Redraw;
            _desk.OnChanged += Redraw;
            SetShown(false);
        }

        private TacSimKitFormField Field(string name) => new TacSimKitFormField(_content, $"NightField_{name}", _font);

        private Text Word(Transform on, int size, FontStyle style, Color ink, TextAnchor align, string says = "")
        {
            var text = TacSimBarParts.Word(on, _font, says, size, style, align, ink);
            TacSimKitWords.OpenLines(text);
            return text;
        }

        // ---- For the tests and the pictures -------------------------------------------------------------------------

        internal TacSimNight Night => _night;
        internal TacSimNightLook Look => _look;
        internal TacSimKitField HourField => _hour;
        internal TacSimKitField LoadField => _load;
        internal TacSimKitField BuyLimitField => _buyLimit;
        internal TacSimKitField SaleLimitField => _saleLimit;
        internal TacSimKitPicker Picker => _picker;
        internal TacSimKitList List => _list;
        internal TacSimKitButton Add => _add;
        internal TacSimKitButton Act => _act;
        internal TacSimKitButton TryAgain => _tryAgain;
        internal RectTransform Right => _right;
        /// <summary>How high the fields are, and the room that they have.</summary>
        internal (float High, float Room) Fields => (_content.sizeDelta.y, _left.sizeDelta.y);
        public string Words => TacSimPlanView.WordsOn(_root);

        // ---- As a page ----------------------------------------------------------------------------------------------

        public void SetShown(bool on)
        {
            _isShown = on;
            if (!on) Leaves();
            TacSimKitWords.Switch(_root, on);
            // Each time that it comes it can ask again for what is old.
            _hud.MarketAsk.Begin();
        }

        public void Reset()
        {
            _night.Reset();
            _picker.Leave();
            foreach (var field in new[] { _hour, _load, _buyLimit, _saleLimit, _picker.Search }) field.Empty();
            _desk.Forget();
            TacSimKitScroll.ScrollTo(_scroll, 0f, _content.sizeDelta.y, _left.sizeDelta.y);
        }

        /// <summary>Closes the list of the runs. The fields give the keys back.</summary>
        public bool Leaves()
        {
            foreach (var field in new[] { _hour, _load, _buyLimit, _saleLimit }) field.Leave();
            return _picker.Leave();
        }

        /// <summary>In each frame while it is open. The hours move, so once a second it looks whether a word is another one.</summary>
        public void Follow()
        {
            foreach (var field in new[] { _hour, _load, _buyLimit, _saleLimit }) field.Follow();
            if (Time.unscaledTime < _looksAt || !_isShown || _hud.Trade == null || _size.x <= 0f) return;
            _looksAt = Time.unscaledTime + 1f;
            if (_hud.Terminal.IsSeen && _desk.WhyNot == null) _hud.MarketAsk.Look(_hud.Trade);
            if (Standing(_night.LookAt(_hud, TacSimOwnTime.Now)) != _drawnFor) Redraw();
        }

        /// <summary>All that the clock, the ship and the feeds change by themselves.</summary>
        private string Standing(TacSimNightLook look)
        {
            bool hasNoChart = _hud.MarketAsk.HasNoChart;
            var says = new List<string> { TacSimRunWords.WhyNone(_hud.Trade), look.WhyBadHour, TacSimNightWords.BehindHour(look), $"{hasNoChart} {look.Gate} {look.Runs.Count} {look.Run?.Key} {look.Load} {look.BuyLimit} {look.SaleLimit} {look.Trade.IsAboard}" };
            if (look.Run != null)
            {
                says.Add(string.Join("\n", TacSimNightWords.OfLoad(look).Concat(TacSimNightWords.OfArrival(look, hasNoChart)).Select(line => line.Words)));
                says.AddRange(new[] { TacSimNightWords.BuyHint(look), TacSimNightWords.SaleHint(look), TacSimNightWords.OfSale(look), TacSimNightWords.ArrivalHint(look), TacSimNightWords.Sentence(look), TacSimNightWords.Comparison(look), TacSimNightWords.StandBefore(look)?.Words, TacSimNightWords.WhenAshore(look), TacSimNightWords.WayBackLacks(look), TacSimNightWords.Places(look) });
                says.AddRange(TacSimNightWords.NotForSale(look));
                says.AddRange(look.Orders.Select((_, at) => Row(look, at)).Select(row => $"{row.Cells[0]?.Words} {row.Cells[1].Words} {row.Cells[1].Second}"));
            }
            if (_picker.IsOpen) says.AddRange(TacSimNightWords.Picks(look, hasNoChart)[0].Rows.Select(row => $"{row.Words} {row.Second} {row.Figure} {row.WhyOff}"));
            return string.Join("\n", says);
        }

        private void Redraw()
        {
            if (_root == null) _desk.OnChanged -= Redraw;
            else if (_isShown && !_isDrawing) _hud.Sailing.Draw();
        }

        // ---- What the player does -----------------------------------------------------------------------------------

        private void Change(Action does)
        {
            does();
            Redraw();
        }

        /// <summary>The page with this run, and with the hour of the page that it comes from, as its text and as the moment that it was there.</summary>
        internal void Take(string runKey, string backAt, long? backAtUtc)
        {
            if (!string.IsNullOrEmpty(backAt)) _night.TakeHour(backAt, backAtUtc);
            if (runKey != null) _night.PickRun(runKey, _hud.Trade);
        }

        internal void Pick(string key) => Change(() => _night.PickRun(key, _hud.Trade));

        private void OpenRuns()
        {
            if (_picker.IsOpen)
            {
                _picker.Leave();
                return;
            }
            if (_look == null) return;
            _pickerFor = _size;
            _picker.Open(PickerAt, ListWide, Page, TacSimNightWords.Picks(_look, _hud.MarketAsk.HasNoChart), _night.RunKey);
            Redraw();
        }

        private Rect Page => new Rect(0f, 0f, _size.x, _size.y);
        private Vector2 PickerAt => new Vector2(0f, HeadHigh + UnderHead + _boxFoot + TacSimKitBox.UnderBox - _content.anchoredPosition.y);

        /// <summary>One press: the orders go under "To file", and the page with them opens. The same night is not added twice.</summary>
        private void AddIt()
        {
            var look = _night.LookAt(_hud, TacSimOwnTime.Now);
            if (!look.Gate.IsOn || !_hud.AddToPlan($"{TacSimNightWords.Title}: {look.Run.GoodName} → {look.Run.ToName}", look.Orders, look.Run.To)) return;
            _night.DropRun();
        }

        // ---- The page -----------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            if (_hud.Trade == null || _isDrawing) return;
            _isDrawing = true;
            try
            {
                _size = size;
                TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
                (_leftUsed, _rightUsed) = (0, 0);
                DrawHead();
                _hud.MarketAsk.Note(_hud.Trade);
                _look = _night.LookAt(_hud, TacSimOwnTime.Now);
                _drawnFor = Standing(_look);
                bool hasFields = DrawNone() == null;
                TacSimKitWords.Switch(_left, hasFields);
                TacSimKitWords.Switch(_right, hasFields);
                if (hasFields)
                {
                    DrawFields(size.y - HeadHigh - UnderHead);
                    DrawOrders(size.x - RightAt, size.y - HeadHigh - UnderHead);
                }
                else _picker.Leave();
                foreach (var (lines, used) in new[] { (_leftLines, _leftUsed), (_rightLines, _rightUsed) })
                    for (int i = used; i < lines.Count; i++) lines[i].Show(null, TacSimKitLine.Tone.Quiet, 0f);
            }
            finally
            {
                _isDrawing = false;
            }
        }

        private void DrawHead()
        {
            _toRuns.Stand(0f, 5f);
            float x = _toRuns.Width + 14f, title = Mathf.Ceil(_title.preferredWidth);
            TacSimPanelColumn.Stand(_title.rectTransform, x, 0f, title, HeadHigh);
            x += title + 14f;
            TacSimPanelColumn.Stand(_about.rectTransform, x, 1f, Mathf.Max(0f, _size.x - x), HeadHigh);
        }

        /// <summary>One sentence in the place of the fields, where no run starts, without a ship, and where nothing gains.</summary>
        /// <returns>That sentence, or null.</returns>
        private string DrawNone()
        {
            var trade = _hud.Trade;
            string none = TacSimRunWords.WhyNone(trade);
            TacSimAct act = null;
            if (none != null)
            {
                if (trade.HasPassage) act = new TacSimAct { Id = "night:plan", Label = "Open the plan", Local = () => _hud.OpenSailing(TacSimSailingPage.Plan) };
                else if (trade.IsOnPad) act = new TacSimAct { Id = "night:departure", Label = "Departure", Local = () => _hud.OpenSailing(TacSimSailingPage.Departure) };
            }
            else if (trade.KnowsPort && trade.ShipHullId.Length == 0)
            {
                none = TacSimTreasury.NoCharter;
                act = new TacSimAct { Id = "night:coop", Label = "Open the Co-op desk", Local = () => _hud.SendCommand("ui:open_coop_enrol") };
            }
            else if (_look.Runs.Count == 0) none = trade.BulletinByGood.Count == 0 ? "No prices yet." : TacSimRunWords.NoGain;
            _act.Show(act, act == null ? 0f : _act.WidthFor(act));
            if (none == null) return null;
            float y = HeadHigh + UnderHead;
            y += Line(_leftLines, ref _leftUsed, _root, none, TacSimKitLine.Tone.Reason, 0f, y, LeftWide) + 10f;
            _act.Root.anchoredPosition = new Vector2(0f, -y);
            return none;
        }

        /// <summary>
        /// The next whole pixel of the screen. A text puts its letters on whole pixels when it is written, and not when it only moves: what stands under a
        /// line that came would be blurred at another scale than 1.
        /// </summary>
        private float Whole(float y)
        {
            float scale = _title.pixelsPerUnit;
            return scale > 0.01f ? Mathf.Ceil(y * scale - 0.01f) / scale : y;
        }

        /// <summary>A sentence of the kit in its place.</summary>
        /// <returns>Its height, and 0 for no words.</returns>
        private float Line(List<TacSimKitLine> lines, ref int used, RectTransform on, string says, TacSimKitLine.Tone tone, float x, float y, float width)
        {
            if (string.IsNullOrEmpty(says)) return 0f;
            if (used == lines.Count) lines.Add(new TacSimKitLine(on, _font));
            var line = lines[used++];
            if (line.Root.parent != on) line.Root.SetParent(on, worldPositionStays: false);
            float high = line.Show(TacSimKitWords.WithUnits(says), tone, width);
            line.Root.anchoredPosition = new Vector2(x, -Whole(y));
            return high;
        }

        // ---- The fields ---------------------------------------------------------------------------------------------

        private void DrawFields(float room)
        {
            var look = _look;
            var run = look.Run;
            _y = 0f;
            TacSimPanelColumn.Stand(_left, 0f, HeadHigh + UnderHead, LeftWide + BarRoom, room);

            Begin(_backAt, "Back at", null);
            Typed(_hour, new TacSimKitFieldLook { Hint = "07:10", Words = _night.Hour, IsWrong = look.WhyBadHour != null, Most = 5 }, 0f, HourWide, words => _night.TypeHour(words, TacSimOwnTime.Now));
            _behindHour.text = TacSimNightWords.BehindHour(look);
            TacSimPanelColumn.Stand(_behindHour.rectTransform, HourWide + 10f, TacSimKitFormField.ControlTop, LeftWide - HourWide - 10f, TacSimKitFormField.Control);
            Under(look.WhyBadHour, TacSimKitLine.Tone.Refused);
            End();

            bool has = run != null, hasNoChart = _hud.MarketAsk.HasNoChart;
            if (!has) Begin(_runField, "Run", null);
            else Begin(_runField, "Run and load", TacSimNightWords.BuyHint(look));
            _boxFoot = _y0 + TacSimKitFormField.ControlTop + TacSimKitFormField.Control;
            _runs.Show(new TacSimKitBoxLook { Words = has ? TacSimNightWords.NameOf(run) : null, Hint = "Pick a run", IsOpen = _picker.IsOpen });
            _runs.LayOut(0f, TacSimKitFormField.ControlTop, RunWide);
            foreach (var part in new Component[] { _load.Root, _buyLimit.Root, _short.Root, _arrive.Root, _onArrival.Root }) TacSimKitWords.Switch(part, has);
            if (has)
            {
                string unit = run.Unit == "each" || run.Unit.Length == 0 ? null : TacSimTradeWords.Amount(2, run.Unit).Substring(2);
                Typed(_load, new TacSimKitFieldLook { Unit = unit, Words = look.Load, IsWrong = look.Load.Length > 0 && look.Count == null }, RunWide + Gap, LoadWide, _night.TypeLoad);
                Typed(_buyLimit, new TacSimKitFieldLook { Before = "not over", Unit = "cr", Words = look.BuyLimit, IsWrong = !TacSimDraftOrder.IsGoodLimit(look.BuyLimit) }, RunWide + LoadWide + 2f * Gap, LeftWide - RunWide - LoadWide - 2f * Gap, _night.TypeBuyLimit);
                foreach (var (words, tone) in TacSimNightWords.OfLoad(look)) Under(words, tone);
            }
            else if (hasNoChart)
            {
                Under(TacSimSpreadsView.NoAnswer, TacSimKitLine.Tone.Reason);
            }
            End();
            if (has) DrawRest(look, hasNoChart);
            DrawTryAgain(hasNoChart);

            TacSimKitScroll.Fit(_scroll, LeftWide, Mathf.Max(0f, _y - TacSimKitFormField.Between), room);
            // Another run begins at its first field.
            if (_runDrawn != run?.Key) TacSimKitScroll.ScrollTo(_scroll, 0f, _content.sizeDelta.y, room);
            _runDrawn = run?.Key;
            if (!_picker.IsOpen) return;
            if (_pickerFor != _size) _picker.StandAt(PickerAt, Page);
            _pickerFor = _size;
            _picker.Show(TacSimNightWords.Picks(look, hasNoChart), _night.RunKey);
        }

        private void DrawRest(TacSimNightLook look, bool hasNoChart)
        {
            Begin(_short, "If only a part can be had", _night.Short == TacSimNight.Hold ? TacSimNightWords.HoldHint : TacSimNightWords.PartHint);
            _parts.Show(new[] { new TacSimKitChoice(TacSimNight.Hold, "Hold the plan"), new TacSimKitChoice(TacSimNight.Part, "Take the part") }, _night.Short);
            FromLeft(_parts);
            End();

            Begin(_arrive, "Arrive", TacSimNightWords.ArrivalHint(look));
            _arrivals.Show(TacSimNightWords.Arrivals(look), look.Arrival);
            FromLeft(_arrivals);
            foreach (var (words, tone) in TacSimNightWords.OfArrival(look, hasNoChart)) Under(words, tone);
            End();

            Begin(_onArrival, "On arrival", TacSimNightWords.SaleHint(look));
            _sells.text = TacSimNightWords.SaleWords(look);
            float sells = Mathf.Ceil(_sells.preferredWidth);
            TacSimPanelColumn.Stand(_sells.rectTransform, 0f, TacSimKitFormField.ControlTop, sells, TacSimKitFormField.Control);
            Typed(_saleLimit, new TacSimKitFieldLook { Before = "not under", Unit = "cr", Words = look.SaleLimit, IsWrong = !TacSimDraftOrder.IsGoodLimit(look.SaleLimit) }, sells + 10f, SaleWide, _night.TypeSaleLimit);
            Under(TacSimNightWords.OfSale(look), TacSimKitLine.Tone.Reason);
            End();
        }

        /// <summary>The chart did not come: the button that asks once more, under all fields.</summary>
        private void DrawTryAgain(bool hasNoChart)
        {
            var act = !hasNoChart ? null : new TacSimAct
            {
                Id = "night:chart", Label = TacSimKitList.TryAgain, Local = _desk.WhyNot != null ? (Action)null : () =>
                {
                    _hud.MarketAsk.Begin();
                    _hud.AskForSkyChart();
                    Redraw();
                },
            };
            _tryAgain.Show(act, act == null ? 0f : _tryAgain.WidthFor(act));
            if (act == null) return;
            _tryAgain.Root.anchoredPosition = new Vector2(0f, -_y);
            _y += TacSimKitButton.InCard + TacSimKitFormField.Between;
        }

        private float _y0;

        /// <summary>The next field under those before it. What stands under its control comes with <see cref="Under"/>.</summary>
        private void Begin(TacSimKitFormField field, string label, string hint)
        {
            _y0 = _y = Whole(_y);
            _y += field.LayOut(label, hint, 0f, _y, LeftWide);
        }

        private void Under(string says, TacSimKitLine.Tone tone)
        {
            if (!string.IsNullOrEmpty(says)) _y += LineAir + Line(_leftLines, ref _leftUsed, _content, says, tone, 0f, _y + LineAir, LeftWide);
        }

        private void End() => _y += TacSimKitFormField.Between;

        private void Typed(TacSimKitField field, TacSimKitFieldLook look, float x, float width, Action<string> edit)
        {
            (look.IsInForm, look.Height) = (true, TacSimKitFormField.Control);
            look.OnEdit = words => Change(() => edit(words));
            field.LayOut(look, width);
            field.Root.anchoredPosition = new Vector2(x, -TacSimKitFormField.ControlTop);
        }

        /// <summary>As wide as its words, from the left edge on.</summary>
        private static void FromLeft(TacSimKitSegments segments)
        {
            float wide = -segments.LayOut(0f, TacSimKitFormField.ControlTop);
            segments.LayOut(wide, TacSimKitFormField.ControlTop);
        }

        // ---- The orders ---------------------------------------------------------------------------------------------

        /// <summary>A row as the next page has it, without its acts.</summary>
        private static TacSimKitTableRow Row(TacSimNightLook look, int at)
        {
            int place = look.First + at;
            return new TacSimKitTableRow
            {
                Key = $"night{at}", FromTop = true, IsNew = true, LineFrom = 1,
                Cells = new[]
                {
                    look.Ahead.NumberOf(place) is int number ? new TacSimKitCell { Words = number.ToString(CultureInfo.InvariantCulture), IsFigure = true, Ink = TacSimKitInk.Quiet } : null,
                    new TacSimKitCell { Words = TacSimOrderWords.SentenceOf(look.Orders[at], look.Trade, look.Now), IsStrong = true, Second = TacSimPlanRows.WhereAndWhen(look.Ahead, place), Span = 2 }, null,
                },
            };
        }

        private static readonly PortSectionView Written = new PortSectionView(PortSectionState.Data, JsonNode.NewObject(), JsonNode.NewObject());

        private void DrawOrders(float width, float height)
        {
            var look = _look;
            TacSimKitChoices.Place(_right, RightAt, HeadHigh + UnderHead, width, height);
            bool has = look.Orders.Count > 0;
            foreach (var part in new Component[] { _table, _sentence, _quiet }) TacSimKitWords.Switch(part, has);
            bool hasRun = look.Run != null;
            TacSimKitWords.Switch(_pickOne, !has);
            TacSimKitWords.Switch(_underAdd, hasRun);
            if (!has)
            {
                _pickOne.text = hasRun ? TacSimNightWords.TypeOne : TacSimNightWords.PickOne;
                TacSimPanelColumn.Stand(_pickOne.rectTransform, 0f, TacSimKitFormField.ControlTop + 9f, width, SentenceLine);
            }
            float foot = hasRun ? DrawFoot(look, width, height) : height;
            if (!hasRun)
            {
                _add.Show(null);
                _why.Show(null, TacSimKitLine.Tone.Quiet, 0f);
            }
            float words = has ? DrawWords(look, width, 0f) : 0f;
            if (!has)
            {
                TacSimKitWords.Switch(_openPlan.Root, false);
                TacSimKitWords.Switch(_way.Root, false);
                return;
            }

            float most = Mathf.Max(LeastList, foot - OverAdd - words - OverWords);
            var rows = new List<TacSimKitTableRow> { new TacSimKitTableRow { Key = "group:night", Group = "Orders it writes", Aside = TacSimNightWords.Places(look) } };
            rows.AddRange(look.Orders.Select((_, at) => Row(look, at)));
            // The words stand right under the last row, and the list scrolls when it has no room for all of them.
            _list.Place(0f, 0f, width, most);
            _list.Draw(Written, rows, string.Empty);
            float high = Mathf.Min(most, _list.Needs);
            if (high != most)
            {
                _list.Place(0f, 0f, width, high);
                _list.Draw(Written, rows, string.Empty);
            }
            _rightUsed = 0;
            DrawWords(look, width, high + OverWords);
        }

        /// <summary>What the night is, under the orders.</summary>
        /// <returns>The height of all of it.</returns>
        private float DrawWords(TacSimNightLook look, float width, float top)
        {
            float y = top;
            float Write(Text text, string says, float line)
            {
                float high = line * TacSimKitWords.Lines(text, TacSimKitWords.WithUnits(says), width);
                TacSimPanelColumn.Stand(text.rectTransform, 0f, Whole(y), width, high);
                return high + LineAir;
            }
            y += Write(_sentence, TacSimNightWords.Sentence(look), SentenceLine);
            void Say(string says, TacSimKitLine.Tone tone)
            {
                if (!string.IsNullOrEmpty(says)) y += Line(_rightLines, ref _rightUsed, _right, says, tone, 0f, y, width) + LineAir;
            }
            void Link(TacSimTextLink link, bool on)
            {
                TacSimKitWords.Switch(link.Root, on);
                if (!on) return;
                // It belongs to the sentence over it.
                link.Stand(11f, Whole(y - LineAir + LinkAir));
                y += LinkAir + TacSimTextLink.Height;
            }
            Say(TacSimNightWords.Comparison(look), TacSimKitLine.Tone.Reason);
            var before = TacSimNightWords.StandBefore(look);
            Say(before?.Words, before?.Tone ?? TacSimKitLine.Tone.Reason);
            Link(_openPlan, before != null);
            Say(TacSimNightWords.WayBackLacks(look), TacSimKitLine.Tone.Reason);
            foreach (string says in TacSimNightWords.NotForSale(look)) Say(says, TacSimKitLine.Tone.Refused);
            string ashore = TacSimNightWords.WhenAshore(look);
            Say(ashore, TacSimKitLine.Tone.Refused);
            var way = ashore != null ? TacSimDepartureActs.WayToTheShip(_hud) : null;
            if (way != null) (_way.Says, _opensWay) = (way.Value.Words, way.Value.Open);
            Link(_way, way != null);
            y += Write(_quiet, TacSimNightWords.NoLimit, SmallLine);
            return y - LineAir - top;
        }

        /// <summary>At the lower edge: why the button is off, the button, and what it does not do.</summary>
        /// <returns>Where it begins.</returns>
        private float DrawFoot(TacSimNightLook look, float width, float height)
        {
            float under = SmallLine * TacSimKitWords.Lines(_underAdd, TacSimNightWords.UnderAdd, width), y = height - under;
            TacSimPanelColumn.Stand(_underAdd.rectTransform, 0f, y, width, under);
            y -= UnderAdd + TacSimKitButton.Primary;
            var (isOn, stop, why) = look.Gate;
            _add.Show(new TacSimAct { Id = AddId, Label = stop ?? TacSimRunWords.Add, Local = isOn ? AddIt : (Action)null }, width);
            _add.Root.anchoredPosition = new Vector2(0f, -y);
            float high = _why.Show(why, TacSimKitLine.Tone.Reason, width);
            if (high <= 0f) return y;
            y -= OverAdd + high;
            _why.Root.anchoredPosition = new Vector2(0f, -Whole(y));
            return y;
        }
    }
}
