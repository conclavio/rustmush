using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The kinds of orders that the form makes, in the order of its segments.</summary>
    internal enum TacSimOrderForm { Buy, Sell, Rigs, Depart }

    /// <summary>What stands in the form of a purchase or a sale.</summary>
    internal sealed class TacSimTradeOrderFields
    {
        internal const string Fill = "fill", Partial = "partial";
        internal readonly bool IsBuy;
        internal string Good, Amount = string.Empty, Limit = string.Empty, Short = Partial;
        /// <summary>A sale of an amount, and not of all that is aboard.</summary>
        internal bool IsCounted;

        internal TacSimTradeOrderFields(bool isBuy) => IsBuy = isBuy;

        /// <summary>The server fills up the tank and the locker alone.</summary>
        internal bool CanFill => IsBuy && (Good == "propellant" || Good == "provisions");
        internal bool IsFill => CanFill && Amount == Fill;
        internal bool IsAll => !IsBuy && !IsCounted;
        /// <summary>The typed amount, or null for none, and for one that cannot be sent.</summary>
        internal int? Count => IsFill || IsAll ? null : TacSimEconomyParsers.WholeOf(Amount, TacSimEconomyParsers.MaxOrderAmount);

        internal string WhyNot()
        {
            if (string.IsNullOrEmpty(Good)) return "Pick a good.";
            if (!IsFill && !IsAll && Count == null) return Amount.Length == 0 ? "Type an amount." : "An amount is a whole number from 1 to 100,000.";
            return TacSimDraftOrder.WhyBadLimit(Limit);
        }

        internal TacSimDraftOrder Order()
        {
            if (WhyNot() != null) return null;
            string line = TacSimEconomyParsers.FormatSailingOrderLegCommand(IsBuy ? "buy" : "sell", Good, Count ?? 1, IsFill ? "fill" : IsAll ? "all" : "count",
                TacSimEconomyParsers.WholeOf(Limit, TacSimEconomyParsers.MaxOrderLimit) ?? 0, Short);
            return line.Length == 0 ? null : TacSimDraftOrder.Of(line);
        }
    }

    /// <summary>
    /// The form at the right of the orders: a purchase, a sale, a wait for the rigs, or a departure. Its button puts one order under "To file" and
    /// sends nothing. It opens with empty fields and picks nothing for the player, and it is empty again after each order.
    /// </summary>
    internal sealed partial class TacSimPlanForm
    {
        internal const float Wide = 330f;
        private const float SegmentsHigh = 36f, UnderSegments = 12f, ListWide = 356f, ListGap = 12f, MoreHigh = 26f;
        /// <summary>Right of the fields, for the scroll bar: it stands at the outer end, 4 from them.</summary>
        private const float BarRoom = 12f;
        /// <summary>Over the button, and between its two sentences.</summary>
        private const float OverAdd = 10f, BetweenLines = 6f, OverLines = 12f;
        private static readonly int[] RigHours = { 12, 24, 48, 72, 288 };
        private static readonly string[] RigSpans = { "30 min", "1 h", "2 h", "3 h", "12 h" };
        private static readonly TacSimKitChoice[] Kinds = { new TacSimKitChoice(nameof(TacSimOrderForm.Buy), "Buy"), new TacSimKitChoice(nameof(TacSimOrderForm.Sell), "Sell"), new TacSimKitChoice(nameof(TacSimOrderForm.Rigs), "Wait for rigs"), new TacSimKitChoice(nameof(TacSimOrderForm.Depart), "Depart") };

        private readonly TacSimHudController _hud;
        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly Func<TacSimDeparting, TacSimPassage> _passageOf;
        private readonly Action _redraw;
        private readonly RectTransform _page, _root, _view, _content;
        private readonly ScrollRect _scroll;
        private readonly TacSimKitSegments _kinds;
        private readonly TacSimKitLine _figure, _reason;
        private readonly TacSimKitButton _add;
        /// <summary>One for the goods and one for the places, since each says what its search is for.</summary>
        private readonly TacSimKitPicker _goods, _places;
        private readonly TacSimKitMenu _menu;
        private readonly Dictionary<string, object> _parts = new Dictionary<string, object>();
        /// <summary>What this draw shows. The rest is taken off the screen at its end.</summary>
        private readonly HashSet<object> _used = new HashSet<object>();
        /// <summary>Where the list of a box opens, from the top of the fields down.</summary>
        private readonly Dictionary<string, (float X, float Under)> _boxes = new Dictionary<string, (float X, float Under)>();
        private TacSimTradeOrderFields _buy = new TacSimTradeOrderFields(true), _sell = new TacSimTradeOrderFields(false);
        private TacSimDepartFields _depart = new TacSimDepartFields();
        private int _rig, _hours = 288;
        private string _open;
        private Action<string> _onPick;
        /// <summary>Where the form begins on the page, how far down the next field begins, and where the controls of the last one end.</summary>
        private float _x, _y, _under;
        private Vector2 _pageSize;
        /// <summary>Puts the open list to its box, and the size of the page that it was last done for.</summary>
        private Action _standList;
        private Vector2 _listFor;

        /// <param name="page">The page that the form stands in. Its lists lie over all of it.</param>
        /// <param name="redraw">Draws the page anew.</param>
        internal TacSimPlanForm(TacSimHudController hud, RectTransform page, Font font, TacSimKitDesk desk, Func<TacSimDeparting, TacSimPassage> passageOf, Action redraw)
        {
            (_hud, _page, _font, _desk, _passageOf, _redraw) = (hud, page, font, desk, passageOf, redraw);
            _root = TacSimKitChoices.Root(page, "PlanForm");
            _kinds = new TacSimKitSegments(_root, "PlanKind", font, id => Show((TacSimOrderForm)Enum.Parse(typeof(TacSimOrderForm), id)), shares: true);
            _view = TacSimBarParts.Box(_root, "PlanFields");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimBarParts.Box(_view, "PlanFieldsContent");
            _content.anchorMin = _content.anchorMax = _content.pivot = Vector2.up;
            _scroll = TacSimKitScroll.Make(_view, _content);
            _figure = new TacSimKitLine(_root, font);
            _reason = new TacSimKitLine(_root, font);
            _add = new TacSimKitButton(_root, "PlanAdd", font, desk, TacSimKitButton.Primary, ownLine: false, listens: false) { Fills = true };
            int goods = TacSimReference.At("goods").AsObject().Keys.Count(TacSimEconomyParsers.IsStandingOrderEligibleGood);
            _goods = new TacSimKitPicker(page, "PlanGoods", font, Picked, $"type to filter {goods} goods");
            _places = new TacSimKitPicker(page, "PlanPlaces", font, Picked);
            _menu = new TacSimKitMenu(page, "PlanMenu", font, Picked);
            _goods.OnLeft += Left;
            _places.OnLeft += Left;
            _menu.OnLeft += Left;
        }

        internal TacSimOrderForm Kind { get; private set; }
        internal TacSimTradeOrderFields Trade => Kind == TacSimOrderForm.Sell ? _sell : _buy;
        internal TacSimDepartFields Departure => _depart;
        internal TacSimKitButton Add => _add;
        internal TacSimKitPicker Goods => _goods;
        internal TacSimKitPicker Places => _places;
        internal TacSimKitMenu Menu => _menu;
        /// <summary>A control of the open form, by its name, for the tests.</summary>
        internal T Part<T>(string key) where T : class => _parts.TryGetValue($"{Kind}:{typeof(T).Name}:{key}", out var part) && _used.Contains(part) ? (T)part : null;
        /// <summary>The player has scrolled the fields down by so much, and how high they are.</summary>
        internal (float Down, float High, float Room) Scrolled => (_content.anchoredPosition.y, _content.sizeDelta.y, _view.sizeDelta.y);

        internal void Show(TacSimOrderForm kind)
        {
            if (Kind == kind) return;
            Leave();
            Kind = kind;
            TacSimKitScroll.ScrollTo(_scroll, 0f, _content.sizeDelta.y, _view.sizeDelta.y);
            _redraw();
        }

        /// <summary>Closes the list that lies open over it.</summary>
        /// <returns>False when none did.</returns>
        internal bool Leave() => _goods.Leave() | _places.Leave() | _menu.Leave();

        private bool IsListOpen => _goods.IsOpen || _places.IsOpen || _menu.IsOpen;

        internal void Reset()
        {
            Leave();
            _goods.Search.Empty();
            _places.Search.Empty();
            Kind = TacSimOrderForm.Buy;
            foreach (TacSimOrderForm kind in Enum.GetValues(typeof(TacSimOrderForm))) Empty(kind);
        }

        private void Empty(TacSimOrderForm kind)
        {
            if (kind == TacSimOrderForm.Buy) _buy = new TacSimTradeOrderFields(true);
            else if (kind == TacSimOrderForm.Sell) _sell = new TacSimTradeOrderFields(false);
            else if (kind == TacSimOrderForm.Depart) _depart = new TacSimDepartFields { IsMoreOpen = _depart.IsMoreOpen };
            else (_rig, _hours) = (0, 288);
        }

        // ---- The order ----------------------------------------------------------------------------------------------

        /// <summary>The order that stands in the form, or null, and why there is none or why it cannot come under "To file" now.</summary>
        internal (TacSimDraftOrder Order, string Why) Made()
        {
            long now = TacSimOwnTime.Now;
            string why;
            TacSimDraftOrder order;
            switch (Kind)
            {
                case TacSimOrderForm.Depart: (why, order) = (_depart.WhyNot(now), _depart.Order(now)); break;
                case TacSimOrderForm.Rigs: (why, order) = (null, TacSimDraftOrder.Of(TacSimEconomyParsers.FormatSailingOrderLegCommand("await", awaitRigSlot: _rig, awaitUntilIcHours: _hours))); break;
                default: (why, order) = (Trade.WhyNot(), Trade.Order()); break;
            }
            bool trades = Kind == TacSimOrderForm.Buy || Kind == TacSimOrderForm.Sell;
            if (trades && _hud.SailingPlan.MayTradeHold == false) why = why ?? "You may fly this ship, but not trade from its hold.";
            return (order, why ?? _hud.WhyNotAdd(1));
        }

        private void AddIt()
        {
            var (order, why) = Made();
            if (order == null || why != null) return;
            var kind = Kind;
            if (!_hud.AddToPlan(TacSimOrderWords.SentenceOf(order, _hud.Trade, TacSimOwnTime.Now), new[] { order })) return;
            // A double click has nothing left to add.
            Empty(kind);
            _redraw();
        }

        // ---- Drawing ------------------------------------------------------------------------------------------------

        /// <param name="x">Of its left edge on the page.</param>
        internal void Draw(float x, Vector2 page)
        {
            (_x, _pageSize, _y) = (x, page, 0f);
            _used.Clear();
            _boxes.Clear();
            TacSimKitChoices.Place(_root, x, 0f, Wide, page.y);
            _kinds.Show(Kinds, Kind.ToString());
            _kinds.LayOut(0f, 0f, Wide);
            long now = TacSimOwnTime.Now;
            var figure = Kind switch
            {
                TacSimOrderForm.Depart => DepartWithFigure(now),
                TacSimOrderForm.Rigs => RigsWithFigure(now),
                _ => TradeWithFigure(),
            };
            foreach (var part in _parts.Values) TacSimKitWords.Switch(RootOf(part), _used.Contains(part));

            var (order, why) = Made();
            string stop = why != null && why == _hud.ShipStop ? why : null;
            _add.Show(new TacSimAct { Id = TacSimPlanActs.AddId, Label = stop ?? TacSimRunWords.Add, Local = why == null && order != null ? AddIt : (Action)null }, Wide);
            float foot = page.y - TacSimKitButton.Primary;
            _add.Root.anchoredPosition = new Vector2(0f, -foot);
            foot -= OverAdd;
            foot = Over(_reason, stop == null ? why : null, TacSimKitLine.Tone.Reason, foot);
            foot = Over(_figure, TacSimKitWords.WithUnits(figure.Words), figure.IsWrong ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, foot);

            float top = SegmentsHigh + UnderSegments, room = Mathf.Max(0f, foot + OverAdd - BetweenLines - OverLines - top);
            TacSimPanelColumn.Stand(_view, 0f, top, Wide + BarRoom, room);
            TacSimKitScroll.Fit(_scroll, Wide, Mathf.Max(0f, _y - TacSimKitFormField.Between), room);
            // The window has another size than when the list was opened, so its box is somewhere else.
            if (!IsListOpen || _listFor == page) return;
            _listFor = page;
            _standList();
        }

        /// <summary>Puts a sentence over what stands under it.</summary>
        /// <returns>Where the next one over it ends.</returns>
        private static float Over(TacSimKitLine line, string says, TacSimKitLine.Tone tone, float foot)
        {
            float high = line.Show(says, tone, Wide);
            if (high <= 0f) return foot;
            line.Root.anchoredPosition = new Vector2(0f, high - foot);
            return foot - high - BetweenLines;
        }

        // ---- The four forms -----------------------------------------------------------------------------------------

        private TacSimPlanFigures.Figure DepartWithFigure(long now)
        {
            DrawDepart(now);
            var order = _depart.Order(now);
            if (order == null) return default;
            int at = _hud.PlanDraft.Orders.Count;
            string soon = TacSimPlanFigures.TooSoon(_hud, at, order.LeavesUtc, now);
            if (soon.Length > 0) return new TacSimPlanFigures.Figure(soon, isWrong: true);
            return _hud.PlanAhead.IsNext(at) ? TacSimPlanFigures.Departure(_passageOf(order.Voyage(now)), _hud.Trade.RigWarning(_depart.To)) : new TacSimPlanFigures.Figure(TacSimPlanFigures.LaterDeparture);
        }

        private TacSimPlanFigures.Figure RigsWithFigure(long now)
        {
            // While nobody has said which rigs the ship has, the form offers each place that the server knows.
            int known = _hud.Trade?.Rigs.Rigs.Select(rig => rig.Slot).DefaultIfEmpty(0).Max() ?? 0, bays = known > 0 ? known : TacSimEconomyParsers.MaxBayRigSlots;
            if (_rig > bays) _rig = 0;
            Segments(Field("rig", "Which", null), "rig", Enumerable.Range(0, bays + 1).Select(slot => new TacSimKitChoice(slot.ToString(CultureInfo.InvariantCulture), slot == 0 ? "Every rig" : $"Rig {slot}")).ToList(),
                _rig.ToString(CultureInfo.InvariantCulture), 0f, Wide, id => _rig = int.Parse(id, CultureInfo.InvariantCulture));
            Segments(Field("hours", "At most", "12 h is 288 game hours, the most. After that the plan runs on, also with a rig still out."), "hours", RigHours.Select((hours, at) => new TacSimKitChoice(hours.ToString(CultureInfo.InvariantCulture), RigSpans[at])).ToList(),
                _hours.ToString(CultureInfo.InvariantCulture), 0f, Wide, id => _hours = int.Parse(id, CultureInfo.InvariantCulture));
            var order = Made().Order;
            return new TacSimPlanFigures.Figure($"It writes: {TacSimOrderWords.SentenceOf(order, _hud.Trade, now)}");
        }

        private TacSimPlanFigures.Figure TradeWithFigure()
        {
            var it = Trade;
            bool buys = it.IsBuy;
            int at = _hud.PlanDraft.Orders.Count;
            string port = _hud.PlanAhead.PortAt(at), ledger = it.Good == null ? "t" : TacSimOrderWords.Ledger(it.Good);
            string each = TacSimTradeWords.PerUnit(ledger), unit = ledger.Length == 0 || ledger == "each" ? null : TacSimTradeWords.Amount(2, ledger).Substring(2);
            var row = it.Good == null ? null : TacSimOrderGoods.Of(_hud, buys, port).SelectMany(group => group.Rows).FirstOrDefault(pick => pick.Id == it.Good);
            // Of a sale the amount aboard comes before the price.
            string aside = (buys ? null : row?.Aside) ?? row?.Figure ?? row?.Word;
            if (buys && row?.Figure != null && TacSimPlanFigures.RunsHere(_hud, at)) aside += " here";
            Box(Field("good", "Good", null), "good", new TacSimKitBoxLook { Words = it.Good == null ? null : TacSimOrderWords.NameOf(_hud.Trade, it.Good), Hint = "Pick a good", Aside = aside }, 0f, Wide,
                () => OpenPicker(_goods, "good", TacSimOrderGoods.Of(_hud, buys, port), it.Good, good => PickGood(good)));

            var figure = it.Good != null && (it.Count.HasValue || it.IsFill || it.IsAll)
                ? TacSimPlanFigures.Trade(_hud, at, buys, it.Good, it.Count, TacSimEconomyParsers.WholeOf(it.Limit, TacSimEconomyParsers.MaxOrderLimit) ?? 0) : default;
            var amount = Field("amount", "Amount", buys && !it.CanFill ? "Fill: only for reaction mass and provisions." : null);
            bool isWrong = it.Amount.Length > 0 && it.Count == null && !it.IsFill && !it.IsAll;
            if (buys)
            {
                Typed(amount, "amount", new TacSimKitFieldLook { Unit = unit, Words = it.Amount, IsWrong = isWrong }, 0f, 120f, words => it.Amount = words);
                Press(amount, "fill", new TacSimAct { Id = "plan:fill", Label = "Fill", Local = !it.CanFill ? (Action)null : () => Change(() => it.Amount = it.IsFill ? string.Empty : TacSimTradeOrderFields.Fill) }, 128f, 48f);
            }
            else
            {
                Segments(amount, "all", new[] { new TacSimKitChoice("all", "All"), new TacSimKitChoice("count", "An amount") }, it.IsCounted ? "count" : "all", 0f, 168f, id => it.IsCounted = id == "count");
                // What is typed there is an amount, whatever was picked before.
                Typed(amount, "amount", new TacSimKitFieldLook { Unit = unit, Hint = it.IsAll && figure.Aboard > 0 ? figure.Aboard.ToString(CultureInfo.InvariantCulture) : null, Words = it.IsCounted ? it.Amount : string.Empty, IsWrong = isWrong }, 176f, 120f, words => (it.Amount, it.IsCounted) = (words, true));
            }
            // For a sale `All` is the same.
            if (buys && figure.CutTo > 0)
                Press(amount, "cut", new TacSimAct { Id = "plan:cut", Label = $"Cut to {TacSimTradeWords.Amount(figure.CutTo, ledger)}", Local = () => Change(() => it.Amount = figure.CutTo.ToString(CultureInfo.InvariantCulture)) }, 184f, 146f);

            string bad = TacSimDraftOrder.WhyBadLimit(it.Limit);
            Typed(Field("limit", buys ? "Not over" : "Not under", $"Whole credits for each {(ledger == "t" ? "tonne" : each.StartsWith("a ", StringComparison.Ordinal) ? each.Substring(2) : "one")}, or empty for no limit."), "limit",
                new TacSimKitFieldLook { Hint = "no limit", Unit = $"cr {each}".TrimEnd(), Words = it.Limit, IsWrong = bad != null }, 0f, Wide, words => it.Limit = words.Trim());
            Segments(Field("short", buys ? "If only a part can be had" : "If only a part can be sold", null), "short",
                new[] { new TacSimKitChoice(TacSimTradeOrderFields.Partial, buys ? "Take the part" : "Sell the part"), new TacSimKitChoice("skip", "Skip the order"), new TacSimKitChoice("hold", "Hold the plan") }, it.Short, 0f, Wide, id => it.Short = id);
            return figure;
        }

        /// <summary>Puts a good into the open form.</summary>
        internal void PickGood(string good)
        {
            bool wasFill = Trade.IsFill;
            Trade.Good = good;
            if (wasFill && !Trade.CanFill) Trade.Amount = string.Empty;
        }

        // ---- The controls -------------------------------------------------------------------------------------------

        /// <summary>A change by the player, and the page with it.</summary>
        private void Change(Action does)
        {
            does();
            _redraw();
        }

        private T Use<T>(string key, Func<T> make) where T : class
        {
            string name = $"{Kind}:{typeof(T).Name}:{key}";
            if (!_parts.TryGetValue(name, out var part)) _parts.Add(name, part = make());
            _used.Add(part);
            return (T)part;
        }

        private static Component RootOf(object part) => part switch
        {
            TacSimKitFormField field => field.Root, TacSimKitBox box => box.Root, TacSimKitField field => field.Root, TacSimKitSegments segments => segments.Root, TacSimKitButton button => button.Root, MoreRow more => more.Root, _ => throw new InvalidOperationException(),
        };

        /// <summary>The next field of the form under those before it.</summary>
        /// <returns>What its controls stand in.</returns>
        private RectTransform Field(string key, string label, string hint)
        {
            var field = Use(key, () => new TacSimKitFormField(_content, $"PlanField_{key}", _font));
            _under = _y + TacSimKitFormField.ControlTop + TacSimKitFormField.Control;
            _y += field.LayOut(label, hint, 0f, _y, Wide) + TacSimKitFormField.Between;
            return field.Root;
        }

        private void Box(RectTransform on, string key, TacSimKitBoxLook look, float x, float width, Action opens)
        {
            var box = Use(key, () => new TacSimKitBox(on, $"Plan_{key}", _font, () => OpenIt(key)));
            _boxes[key] = (x, _under);
            look.IsOpen = _open == key && IsListOpen;
            _opens[$"{Kind}:{key}"] = opens;
            box.Show(look);
            box.LayOut(x, TacSimKitFormField.ControlTop, width);
        }

        private readonly Dictionary<string, Action> _opens = new Dictionary<string, Action>();
        private void OpenIt(string key)
        {
            if (!_desk.IsHeld && _opens.TryGetValue($"{Kind}:{key}", out var opens)) opens();
        }

        private void Typed(RectTransform on, string key, TacSimKitFieldLook look, float x, float width, Action<string> edit)
        {
            var field = Use(key, () => new TacSimKitField(on, $"Plan_{key}", _font, () => null) { SaysWhy = false });
            (look.IsInForm, look.Height) = (true, TacSimKitFormField.Control);
            look.OnEdit = words => Change(() => edit(words.Trim()));
            field.LayOut(look, width);
            field.Root.anchoredPosition = new Vector2(x, -TacSimKitFormField.ControlTop);
        }

        private void Segments(RectTransform on, string key, IReadOnlyList<TacSimKitChoice> choices, string picked, float x, float width, Action<string> pick)
        {
            string name = $"{Kind}:{key}";
            _picks[name] = pick;
            var segments = Use(key, () => new TacSimKitSegments(on, $"Plan_{key}", _font, id => Change(() => _picks[name](id)), shares: true));
            segments.Show(choices, picked);
            segments.LayOut(x, TacSimKitFormField.ControlTop, width);
        }

        private readonly Dictionary<string, Action<string>> _picks = new Dictionary<string, Action<string>>();

        private void Press(RectTransform on, string key, TacSimAct act, float x, float most)
        {
            var button = Use(key, () => new TacSimKitButton(on, $"Plan_{key}", _font, _desk, TacSimKitButton.Wide, ownLine: false, listens: false));
            button.Show(act, key == "fill" ? most : Mathf.Min(most, button.WidthFor(act)));
            button.Root.anchoredPosition = new Vector2(x, -TacSimKitFormField.ControlTop);
        }

        /// <summary>The line that opens the rare fields of a departure.</summary>
        private sealed class MoreRow
        {
            internal RectTransform Root;
            internal Button Button;
            internal Text Word, Count;
            internal Image Chevron;
        }

        private void More(int fields)
        {
            var row = Use("more", () =>
            {
                var root = TacSimBarParts.Box(_content, "PlanMoreRow");
                TacSimPanelColumn.Stand(TacSimPanelColumn.Hairline(root).rectTransform, 0f, 0f, Wide, 1f);
                var press = TacSimBarParts.Flat(root, "PlanMore", () =>
                {
                    if (!_desk.IsHeld) Change(() => _depart.IsMoreOpen = !_depart.IsMoreOpen);
                });
                TacSimPanelColumn.Stand((RectTransform)press.transform, 0f, 1f, Wide, MoreHigh - 1f);
                return new MoreRow
                {
                    Root = root, Button = press, Word = TacSimBarParts.Word(root, _font, "More", 13, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text),
                    Count = TacSimBarParts.Word(root, _font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted), Chevron = TacSimPanelShapes.Put(root, TacSimPanelShape.ChevronDown, 15f, TacSimPalette.Text),
                };
            });
            row.Count.text = fields == 1 ? "1 rare field" : $"{fields} rare fields";
            row.Chevron.sprite = TacSimPanelShapes.Of(_depart.IsMoreOpen ? TacSimPanelShape.ChevronUp : TacSimPanelShape.ChevronDown);
            float word = Mathf.Ceil(row.Word.preferredWidth);
            TacSimPanelColumn.Stand(row.Word.rectTransform, 0f, 1f, word, MoreHigh - 1f);
            TacSimPanelColumn.Stand(row.Chevron.rectTransform, word + 6f, 1f + (MoreHigh - 16f) / 2f, 15f, 15f);
            TacSimPanelColumn.Stand(row.Count.rectTransform, Wide / 2f, 1f, Wide / 2f, MoreHigh - 1f);
            TacSimPanelColumn.Stand(row.Root, 0f, _y, Wide, MoreHigh);
            _y += MoreHigh + TacSimKitFormField.Between;
        }

        // ---- The lists ----------------------------------------------------------------------------------------------

        private void OpenPicker(TacSimKitPicker picker, string key, List<TacSimKitPickGroup> groups, string on, Action<string> pick)
        {
            Leave();
            (_open, _onPick) = (key, pick);
            // Beside the form, so that its fields stay in sight, with its top at the box.
            Vector2 At() => new Vector2(Mathf.Max(0f, _x - ListGap - ListWide), PlaceOf(key).y - TacSimKitBox.Height);
            (_standList, _listFor) = (() => picker.StandAt(At(), Page), _pageSize);
            picker.Open(At(), ListWide, Page, groups, on);
            _redraw();
        }

        private void OpenMenu(string key, IReadOnlyList<TacSimKitChoice> choices, string on, Action<string> pick)
        {
            Leave();
            (_open, _onPick) = (key, pick);
            Vector2 At() => PlaceOf(key) + new Vector2(0f, TacSimKitBox.UnderBox);
            (_standList, _listFor) = (() => _menu.StandAt(At(), Page), _pageSize);
            _menu.Open(At(), Page, null, choices, on);
            _redraw();
        }

        private Rect Page => new Rect(0f, 0f, _pageSize.x, _pageSize.y);

        /// <summary>The lower left corner of a box on the page.</summary>
        private Vector2 PlaceOf(string key)
        {
            var (x, under) = _boxes.TryGetValue(key, out var place) ? place : (0f, 0f);
            return new Vector2(_x + x, SegmentsHigh + UnderSegments + under - _content.anchoredPosition.y);
        }

        private void Picked(string id)
        {
            var pick = _onPick;
            _onPick = null;
            if (pick != null) Change(() => pick(id));
        }

        private void Left()
        {
            // The one before it lets go of its presses a moment later.
            if (_open == null || IsListOpen) return;
            _open = null;
            _redraw();
        }
    }
}
