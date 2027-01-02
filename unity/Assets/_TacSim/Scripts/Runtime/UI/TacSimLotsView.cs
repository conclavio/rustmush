using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>The amount before the acts of a row: how many units of a lot are split off.</summary>
    internal sealed class TacSimLotAmount : ITacSimKitPart
    {
        internal readonly struct Of : IEquatable<Of>
        {
            internal readonly string Lot;
            internal readonly int Value, Most;
            internal Of(string lot, int value, int most) => (Lot, Value, Most) = (lot, value, most);
            public bool Equals(Of other) => (Lot, Value, Most) == (other.Lot, other.Value, other.Most);
            public override bool Equals(object other) => other is Of of && Equals(of);
            public override int GetHashCode() => (Lot, Value, Most).GetHashCode();
        }

        private readonly TacSimKitAmount _amount;

        internal TacSimLotAmount(Transform into, string name, Font font, Action<string, int> set) => _amount = new TacSimKitAmount(into, name, font, set);

        internal TacSimKitAmount Amount => _amount;
        public RectTransform Root => _amount.Root;
        public float Width => TacSimKitAmount.Wide;

        public void Show(object what)
        {
            TacSimKitWords.Switch(Root, what is Of);
            if (what is Of of) _amount.Show(of.Lot, of.Value, of.Most);
            else _amount.Drop();
        }
    }

    /// <summary>What the rows of the lots need to know beside the lists.</summary>
    internal sealed class TacSimLotAsks
    {
        public JsonNode Vaults, Hulls;
        /// <summary>How many to split off a lot, or null for the half of it.</summary>
        public Func<string, int?> Parts = _ => null;
        /// <summary>The lot whose row is open.</summary>
        public string Open;
        public Action<string> Turn = _ => { };
        public Action<string> Sell = _ => { };
        public Func<string, string> Refused = _ => null;
        public Func<string, bool> IsOut = _ => false;
        public Action<TacSimAct> Wire = _ => { };
    }

    /// <summary>The lots of the player as rows of a table, and the act that makes one. The gates, the commands and which lots are alike stand in <see cref="TacSimLotActs"/>.</summary>
    internal static class TacSimLotRows
    {
        internal const string MakeId = "lot:make", InTheLog = "The answer comes in the log.", NoneLoose = "Nothing lies loose in your hold or your locker here.";
        private const string Unknown = TacSimFeedWords.Unknown;

        internal static readonly TacSimKitColumn[] Columns = { new TacSimKitColumn { Head = "Lot", Grows = true }, new TacSimKitColumn { Least = 400f } };
        /// <summary>Of the row under an open one: its button does not grow with those over it.</summary>
        internal static readonly TacSimKitColumn[] MoreColumns = { new TacSimKitColumn { Grows = true }, new TacSimKitColumn { Least = 100f } };

        internal static string SplitId(string lot) => $"{lot}:split";
        internal static string MergeId(string lot) => $"{lot}:merge";
        internal static string DissolveId(string lot) => $"{lot}:dissolve";
        internal static string SellId(string lot) => $"{lot}:sell";
        internal static string ShowId(string lot) => $"{lot}:show";

        /// <summary>`4 t metal concentrate, grade 4`. Goods without a grade have 0 there.</summary>
        internal static string WhatOf(JsonNode row)
        {
            string grade = !row["grade"].IsNumber ? $", grade {Unknown}" : row.Long("grade") > 0L ? $", grade {row.Long("grade")}" : string.Empty;
            return $"{TacSimListingRows.Goods(TacSimPriceBook.Minor(row, "quantity"), TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.Str("good", string.Empty)), Plain(row, "good_label"))}{grade}";
        }

        /// <summary>Where it lies: the store by what it is, and for a hold the port that its ship is docked at.</summary>
        internal static string StoreOf(JsonNode row, JsonNode vaults, JsonNode hulls)
        {
            string id = Plain(row, "vault_id");
            var stores = TacSimMoneyWords.StoresOf(vaults);
            if (!stores.TryGetValue(id, out var store)) return Plain(row, "vault_name");
            var vault = TacSimFeedWords.Rows(vaults).Find(one => Plain(one, "vault_id") == id);
            return $"{store.Words}{(store.Aside == null ? string.Empty : $" {store.Aside}")}{(TacSimMoneyWords.PortOf(vault, hulls) is { } port ? $" at {port}" : string.Empty)}";
        }

        internal static List<TacSimKitTableRow> Of(JsonNode lots, TacSimLotAsks asks)
        {
            var all = TacSimFeedWords.Rows(lots);
            var rows = new List<TacSimKitTableRow>();
            for (int i = 0; i < all.Count; i++)
            {
                var row = all[i];
                string lot = TacSimLotActs.LotIn(row), key = lot ?? $"lot without a word {i}";
                var notes = new List<string> { TacSimFeedWords.Capital(StoreOf(row, asks.Vaults, asks.Hulls)) };
                string whose = TacSimMoneyWords.OfOrganization(row);
                if (whose.Length > 0) notes.Add(whose);
                if (!IsNullField(row, "lost_ship_id")) notes.Add(row.ContainsKey("lost_ship_id") ? "aboard a lost ship" : $"whether it is aboard a lost ship is {Unknown}");
                if (IsTrue(row, "is_listed")) notes.Add("held by a listing");
                long? most = TacSimLotActs.MostToSplit(row);
                int part = most is { } m ? (int)Math.Min(m, Math.Max(1L, asks.Parts(lot) ?? row.Long("quantity") / 2L)) : 0;
                var acts = ActsOf(row, all, lot, part, asks);
                string refused = acts.Select(act => asks.Refused(act.Id)).FirstOrDefault(words => words != null);
                bool isOpen = lot != null && asks.Open == lot;
                rows.Add(new TacSimKitTableRow
                {
                    Key = key, IsPicked = isOpen, Open = lot == null ? (Action)null : () => asks.Turn(lot), Acts = acts, Under = refused, IsRefused = refused != null,
                    Part = most is { } top ? new TacSimLotAmount.Of(lot, part, (int)Math.Min(int.MaxValue, top)) : (object)null,
                    Cells = new[] { new TacSimKitCell { Words = WhatOf(row), IsStrong = true, Second = string.Join(" · ", notes) } },
                });
                if (isOpen) rows.Add(Opened(lot, asks));
            }
            return rows;
        }

        private static TacSimAct[] ActsOf(JsonNode row, List<JsonNode> rows, string lot, int part, TacSimLotAsks asks)
        {
            var split = PortGateButton.From(row, "can_split");
            string unit = TacSimPriceBook.UnitOf(TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.Str("good", string.Empty)));
            var acts = new List<TacSimAct>();
            // A lot of one unit has nothing to split off.
            if (part > 0) acts.Add(TacSimAct.From($"Split off {TacSimTradeWords.Amount(part, unit)}", split, TacSimLotActs.SplitCommand(row, part)));
            else if (!split.Interactable && split.Offered) acts.Add(TacSimAct.From("Split", split, null));
            if (acts.Count > 0) (acts[0].Id, acts[0].GoesOnce) = (SplitId(lot), true);

            var others = TacSimLotActs.AlikeOf(row, rows);
            var merge = PortGateButton.From(row, "can_merge");
            var joins = merge.Interactable && others.Count == 0 ? TacSimAct.Off("Merge", "The lot to merge it with is not in the list.") : TacSimAct.From(merge.Interactable ? $"Merge with {others.Count} alike" : "Merge", merge, TacSimLotActs.MergeCommand(row, others));
            (joins.Id, joins.GoesOnce) = (MergeId(lot), true);
            var ends = TacSimAct.From("Dissolve", PortGateButton.From(row, "can_dissolve"), lot == null ? null : $"@inv/dissolve {lot}", $"turns {WhatOf(row)} into a mere quantity");
            (ends.Id, ends.Kind, ends.Asks) = (DissolveId(lot), TacSimKitKind.Destructive, "Confirm dissolve");
            acts.Add(joins);
            acts.Add(ends);
            foreach (var act in acts) asks.Wire(act);

            bool isFree = IsFalse(row, "is_listed") && lot != null;
            acts.Add(new TacSimAct
            {
                Id = SellId(lot), Label = "Sell it", Local = isFree ? () => asks.Sell(lot) : (Action)null,
                // That a listing holds it stands in the row itself.
                Reason = isFree || lot == null || IsTrue(row, "is_listed") ? null : $"Whether a listing holds it {(IsNullField(row, "is_listed") ? "cannot be read" : $"is {Unknown}")}.",
            });
            return acts.Where(act => act.Offered).ToArray();
        }

        /// <summary>Under an open row: the word of the lot, as the commands take it, and where it came from.</summary>
        private static TacSimKitTableRow Opened(string lot, TacSimLotAsks asks)
        {
            var show = TacSimAct.Free("Where it came from", TacSimEconomyParsers.FormatInvLotInspectCommand(lot));
            (show.Id, show.GoesOnce) = (ShowId(lot), true);
            string refused = asks.Refused(show.Id);
            return new TacSimKitTableRow { Key = $"{lot}:more", Set = 1, Cells = new[] { new TacSimKitCell { Words = lot, IsFigure = true, Ink = TacSimKitInk.Second } }, Acts = new[] { show }, Under = refused ?? (asks.IsOut(show.Id) ? InTheLog : null), IsRefused = refused != null };
        }

        // ---- Make a lot -------------------------------------------------------------------------------------------------

        /// <summary>A store at the port here with what lies loose in it.</summary>
        internal sealed class Store
        {
            public ulong Vault;
            public string Words;
            public List<(string Good, string Name, int Free)> Loose;
        }

        /// <summary>The hold of the ship that is docked where the player is, and the locker there.</summary>
        internal static List<Store> StoresHere(TacSimTradeAndShipState trade)
        {
            var stores = new List<Store>();
            void Add(ulong vault, string words, IEnumerable<HoldCargoLot> lots)
            {
                var loose = lots.Where(lot => lot != null).GroupBy(lot => TacSimTradeAndShipState.CanonicalCargoGoodSlug(lot.GoodId))
                    .Select(same => (same.Key, TacSimTradeWords.NameOf(trade, same.Key, same.First().Label, false), same.Sum(lot => Math.Max(0, lot.MovableQuantity - lot.HandingOverQuantity)))).Where(one => one.Item3 > 0)
                    .OrderBy(one => one.Item2, StringComparer.OrdinalIgnoreCase).ToList();
                if (vault > 0UL && loose.Count > 0) stores.Add(new Store { Vault = vault, Words = words, Loose = loose });
            }
            if (trade == null) return stores;
            if (trade.AtBerth && (trade.IsShipDockedHere || trade.ActiveVenue.Length == 0)) Add(trade.ShipHoldVaultId, trade.ShipHullName.Length > 0 ? $"the hold of the {trade.ShipHullName}" : "the hold of your ship", trade.HoldStock);
            if (trade.ActiveVenue.Length > 0) Add(trade.PortLockerOpen ? trade.PortLockerVaultId : 0UL, $"the locker at {TacSimTradeAndShipState.FormatArrivalPortDisplayName(trade.PortLockerVenue.Length > 0 ? trade.PortLockerVenue : trade.ActiveVenue)}", trade.LockerStock);
            return stores;
        }

        /// <param name="amount">As it was typed.</param>
        /// <param name="grade">As it was typed. Empty is 0, which is no grade.</param>
        internal static TacSimAct MakeAct(Store store, string good, string amount, string grade)
        {
            string Why()
            {
                if (store == null) return NoneLoose;
                var loose = store.Loose.Find(one => one.Good == good);
                string unit = TacSimPriceBook.UnitOf(good);
                if (loose.Good == null || string.IsNullOrWhiteSpace(amount)) return "Pick a good that lies loose there, and an amount.";
                if (!(TacSimKitAmount.AmountIn(amount) is { } many)) return "An amount is a whole number.";
                if (many > loose.Free) return $"Only {TacSimTradeWords.Amount(loose.Free, unit)} of it {(loose.Free == 1 ? "lies" : "lie")} loose there.";
                return GradeIn(grade) == null ? "A grade is a whole number up to 100, or empty for none." : null;
            }
            string why = Why();
            string command = why == null ? TacSimEconomyParsers.FormatInvCrystallizeCommand(store.Vault, good, TacSimKitAmount.AmountIn(amount).Value, GradeIn(grade).Value) : null;
            return new TacSimAct { Id = MakeId, Label = "Make a lot", Command = string.IsNullOrEmpty(command) ? null : command, Reason = why ?? (string.IsNullOrEmpty(command) ? TacSimListingRows.NotAllSaid : null), GoesOnce = true };
        }

        private static int? GradeIn(string typed) => string.IsNullOrWhiteSpace(typed) ? 0 : int.TryParse(typed.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int grade) && grade <= 100 ? grade : (int?)null;
    }

    /// <summary>The lots in the stores of the player, and at the lower edge the form that makes one of loose goods. No board has it: it is the table of `Yours`.</summary>
    internal sealed class TacSimLotsView : ITacSimDeskPage
    {
        internal const string PageName = "LotsPage", ListName = "LotsList", FormName = "LotForm", FromName = "LotFrom", GoodName = "LotGood", FromsName = "LotFroms", GoodsName = "LotGoods", AmountName = "LotAmount", GradeName = "LotGrade", MakeName = "LotMake";
        private const float FormHigh = 124f, OverForm = 10f, LabelHigh = 22f, FieldGap = 10f, Small = 100f, UnderFields = 6f, Control = TacSimKitFormField.ControlTop;

        private readonly TacSimDeskTab _tab;
        private readonly TacSimPricesState _state;
        private readonly RectTransform _root, _form;
        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitFormField _fromField, _goodField, _amountField, _gradeField;
        private readonly TacSimKitBox _from, _good;
        private readonly TacSimKitPicker _froms, _goods;
        private readonly TacSimKitField _amount, _grade;
        private readonly TacSimKitButton _make;
        private readonly Dictionary<string, int> _parts = new Dictionary<string, int>();
        private string _open, _store, _picked, _many = string.Empty, _typedGrade = string.Empty;
        private bool _isShown;
        private Vector2 _size;
        private List<TacSimLotRows.Store> _stores = new List<TacSimLotRows.Store>();

        internal TacSimLotsView(TacSimDeskTab tab, TacSimPricesState state, Font font)
        {
            (_tab, _state) = (tab, state);
            _root = TacSimKitChoices.Root(tab.Host.Into, PageName);
            _list = new TacSimKitList(TacSimBarParts.Box(_root, ListName), font, tab.Acts, state.ActWent, TacSimLotRows.Columns, TacSimKitTable.Low);
            _list.Table.MoreColumns = new IReadOnlyList<TacSimKitColumn>[] { TacSimLotRows.MoreColumns };
            _list.Table.MakePart = into => new TacSimLotAmount(into, "LotPart", font, SetPart);
            _form = TacSimKitChoices.Root(_root, FormName);
            _pen = new TacSimPagePen(_form, font);
            _fromField = new TacSimKitFormField(_form, $"{FromName}_Field", font);
            _goodField = new TacSimKitFormField(_form, $"{GoodName}_Field", font);
            _amountField = new TacSimKitFormField(_form, $"{AmountName}_Field", font);
            _gradeField = new TacSimKitFormField(_form, $"{GradeName}_Field", font);
            _from = new TacSimKitBox(_fromField.Root, FromName, font, () => Toggle(_froms));
            _good = new TacSimKitBox(_goodField.Root, GoodName, font, () => Toggle(_goods));
            _amount = new TacSimKitField(_amountField.Root, AmountName, font, () => null) { SaysWhy = false };
            _grade = new TacSimKitField(_gradeField.Root, GradeName, font, () => null) { SaysWhy = false };
            _make = new TacSimKitButton(_form, MakeName, font, tab.Acts, TacSimKitButton.Wide, ownLine: false, listens: false);
            _froms = new TacSimKitPicker(tab.Host.Lists, FromsName, font, id => Turned(() => (_store, _picked) = (id, null)));
            _goods = new TacSimKitPicker(tab.Host.Lists, GoodsName, font, id => Turned(() => _picked = id));
            _froms.OnLeft += Redraw;
            _goods.OnLeft += Redraw;
            TacSimKitWords.Switch(_root, false);
        }

        // ---- For the tests ----------------------------------------------------------------------------------------------

        internal TacSimKitList List => _list;
        internal TacSimKitButton Make => _make;
        internal TacSimKitPicker Froms => _froms;
        internal TacSimKitPicker Goods => _goods;
        internal TacSimKitField Amount => _amount;
        internal TacSimKitField Grade => _grade;
        internal bool HasForm => _form.gameObject.activeSelf;
        internal TacSimLotAmount PartOf(string lot) => (TacSimLotAmount)_list.Table.PartOf(lot);

        // ---- The picks --------------------------------------------------------------------------------------------------

        private void SetPart(string lot, int part)
        {
            _parts[lot] = part;
            _tab.Refusals.Turned(TacSimLotRows.SplitId(lot));
            Redraw();
        }

        internal void Turn(string lot)
        {
            _open = _open == lot ? null : lot;
            _tab.Acts.RowsMoved();
            Redraw();
        }

        /// <summary>Another lot would be made now, so what was said against the last one goes.</summary>
        private void Turned(Action change)
        {
            change();
            _tab.Refusals.Turned(TacSimLotRows.MakeId);
            Redraw();
        }

        private TacSimLotRows.Store StoreNow => _stores.Find(one => Id(one) == _store) ?? (_stores.Count == 1 ? _stores[0] : null);
        private static string Id(TacSimLotRows.Store store) => store.Vault.ToString(CultureInfo.InvariantCulture);

        private void Toggle(TacSimKitPicker list)
        {
            if (list.Leave()) return;
            _froms.Leave();
            _goods.Leave();
            bool isFrom = list == _froms;
            var field = isFrom ? _fromField : _goodField;
            // The form stands at the lower edge, so a list ends over its box.
            float top = _size.y - FormHigh + OverForm + LabelHigh + Control - TacSimKitBox.UnderBox;
            list.Open(new Vector2(field.Root.anchoredPosition.x, top), field.Root.sizeDelta.x, new Rect(0f, 0f, _size.x, top), isFrom ? FromGroups() : GoodGroups(), isFrom ? _store : _picked);
            Redraw();
        }

        private List<TacSimKitPickGroup> FromGroups() => new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Rows = _stores.ConvertAll(one => new TacSimKitPick { Id = Id(one), Words = TacSimFeedWords.Capital(one.Words) }) } };
        private List<TacSimKitPickGroup> GoodGroups() => new List<TacSimKitPickGroup>
        {
            new TacSimKitPickGroup { Head = "Loose there", Aside = "by name", Rows = (StoreNow?.Loose ?? new List<(string Good, string Name, int Free)>()).ConvertAll(one => new TacSimKitPick { Id = one.Good, Words = one.Name, Figure = TacSimTradeWords.Amount(one.Free, TacSimPriceBook.UnitOf(one.Good)) }) },
        };

        private void Redraw()
        {
            if (_root != null && _isShown) _tab.Draw();
        }

        // ---- As a page --------------------------------------------------------------------------------------------------

        public string Title => TacSimMoneySections.NameOf(TacSimPricesSection.Lots);
        public string Line => "a lot has a grade and a history, and only a lot can be sold to players";
        public string Words => TacSimPlanView.WordsOn(_root);

        public void SetShown(bool on)
        {
            _isShown = on;
            if (!on) Leaves();
            TacSimKitWords.Switch(_root, on);
        }

        public void Follow()
        {
            _amount.Follow();
            _grade.Follow();
            _froms.Follow();
            _goods.Follow();
        }

        public bool Leaves()
        {
            _amount.Leave();
            _grade.Leave();
            return _froms.Leave() | _goods.Leave();
        }

        /// <summary>The state of the tab asks for all that it shows.</summary>
        public void Ask() { }

        public void Reset()
        {
            Leaves();
            _parts.Clear();
            (_open, _store, _picked, _many, _typedGrade) = (null, null, null, string.Empty, string.Empty);
            foreach (var field in new[] { _amount, _grade }) field.Empty();
            _stores = new List<TacSimLotRows.Store>();
            _list.ToTop();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            _size = size;
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var lots = _state.View(TacSimPricesState.Lots);
            bool has = lots.Data != null;
            float high = has ? Mathf.Max(0f, size.y - FormHigh) : size.y;
            _list.Place(0f, 0f, size.x, high);
            var rows = !has || lots.Data["rows"].AsArray() == null ? null : TacSimLotRows.Of(lots.Data, new TacSimLotAsks
            {
                Vaults = _state.Data(TacSimPricesState.Vaults), Hulls = _state.Data(TacSimPricesState.Hulls), Parts = lot => lot != null && _parts.TryGetValue(lot, out int part) ? part : (int?)null, Open = _open, Turn = Turn,
                Sell = lot => _state.Hud.OpenPrices(TacSimPricesSection.Offer, lot: lot), Refused = _state.Refusals.Of, IsOut = _tab.Acts.IsOut, Wire = act => _state.Wire(act, TacSimPricesState.Lots),
            });
            if (rows != null && IsTrue(lots.Data, "record_unreadable")) rows.Add(new TacSimKitTableRow { Key = "lots:unreadable", Says = "A record cannot be read, so there can be more." });
            _list.Draw(lots, rows, TacSimLotActs.NoLots);
            _armed.Look(_list, high);
            TacSimKitWords.Switch(_form, has);
            if (has) DrawForm(size, lots);
            else Leaves();
        }

        private void DrawForm(Vector2 size, PortSectionView lots)
        {
            TacSimKitChoices.Place(_form, 0f, size.y - FormHigh, size.x, FormHigh);
            _stores = TacSimLotRows.StoresHere(_state.Trade);
            var store = StoreNow;
            // It was sold or moved, or the player is somewhere else now.
            if (_picked != null && (store == null || !store.Loose.Exists(one => one.Good == _picked))) _picked = null;
            bool none = _stores.Count == 0;
            if (none) Leaves();

            _pen.Begin();
            _pen.Hairline(0f, 0f, size.x);
            _pen.Label("Make a lot of loose goods", 0f, OverForm);
            var act = TacSimLotRows.MakeAct(store, _picked, _many, _typedGrade);
            if (store == null && !none) act.Reason = "Pick the store that they lie in.";
            _state.Wire(act, TacSimPricesState.Lots);
            string command = act.Command;
            var after = act.After;
            act.After = () =>
            {
                // What went out is a lot now, and the next press would make another one.
                if (command != null) _many = string.Empty;
                after();
            };
            float button = _make.WidthFor(act), wide = Mathf.Floor((size.x - button - 2f * Small - 4f * FieldGap) / 2f), y = OverForm + LabelHigh, x = 0f;
            void Box(TacSimKitFormField field, TacSimKitBox box, TacSimKitPicker list, string label, string words, string aside, string hint)
            {
                field.LayOut(label, null, x, y, wide);
                box.Show(new TacSimKitBoxLook { Words = words, Aside = aside, Hint = hint, WhyOff = none ? " " : null, IsOpen = list.IsOpen });
                box.LayOut(0f, Control, wide);
                x += wide + FieldGap;
            }
            void Typed(TacSimKitFormField row, TacSimKitField field, string label, string words, string hint, string unit, Action<string> set)
            {
                row.LayOut(label, null, x, y, Small);
                field.Input.interactable = !none;
                field.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = TacSimKitFormField.Control, Hint = hint, Unit = unit, Words = words, Most = 7, OnEdit = typed => Turned(() => set(typed ?? string.Empty)) }, Small);
                field.Root.anchoredPosition = new Vector2(0f, -Control);
                x += Small + FieldGap;
            }
            var loose = store?.Loose.Find(one => one.Good == _picked);
            string of = _picked == null ? null : TacSimPriceBook.UnitOf(_picked);
            Box(_fromField, _from, _froms, "From", store == null ? null : TacSimFeedWords.Capital(store.Words), null, none ? "No store here" : "Pick a store");
            Box(_goodField, _good, _goods, "Good", _picked == null ? null : loose?.Name, _picked == null ? null : $"{TacSimTradeWords.Amount(loose?.Free ?? 0, of)} loose", none ? "Nothing loose" : "Pick a good");
            Typed(_amountField, _amount, "Amount", _many, string.Empty, of == "t" ? "t" : null, typed => _many = typed);
            Typed(_gradeField, _grade, "Grade", _typedGrade, "none", null, typed => _typedGrade = typed);
            _make.Show(act, button);
            _make.Root.anchoredPosition = new Vector2(size.x - button, -(y + Control));
            string refused = _state.Refusals.Of(act.Id);
            string why = refused ?? (act.Reason == null || act.IsOn || _tab.Acts.WhyNot != null ? null : act.Reason);
            _pen.Line(why, refused != null ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, 0f, y + Control + TacSimKitFormField.Control + UnderFields, size.x);
            _pen.End();
            foreach (var (list, groups, on) in new (TacSimKitPicker, Func<List<TacSimKitPickGroup>>, string)[] { (_froms, FromGroups, _store), (_goods, GoodGroups, _picked) })
                if (list.IsOpen) list.Show(groups(), on);
        }
    }
}
