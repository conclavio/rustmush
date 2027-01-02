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
    /// The sums and the sentences between the fields of a form and its foot. They alone scroll when they have no room: the fields, the button and the sentence of
    /// the second press stand still, and the fee is on the button.
    /// </summary>
    internal sealed class TacSimOfferSums
    {
        private const float Row = 22f, Small = 16f, Gap = 6f;

        private readonly TacSimPagePen _pen;
        private readonly ScrollRect _scroll;

        internal TacSimOfferSums(Transform into, string name, Font font)
        {
            Root = TacSimKitChoices.Root(into, name);
            Root.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            Root.gameObject.AddComponent<RectMask2D>();
            var content = TacSimBarParts.Box(Root, $"{name}_Content");
            content.anchorMin = content.anchorMax = content.pivot = Vector2.up;
            _scroll = TacSimKitScroll.Make(Root, content);
            _pen = new TacSimPagePen(content, font);
        }

        internal RectTransform Root { get; }
        internal IReadOnlyList<string> Says => _pen.Says;
        /// <summary>How high all of it is.</summary>
        internal float Needs { get; private set; }

        internal void Show(IReadOnlyList<(string Name, string Value)> sums, IReadOnlyList<string> says, float x, float y, float width, float height)
        {
            TacSimKitChoices.Place(Root, x, y, width, height);
            _pen.Begin();
            float at = 0f;
            foreach (var (name, value) in sums)
            {
                _pen.Text(name, 0f, at, width, ink: TacSimPalette.TextSecondary);
                // A figure that stands by itself, and words that do not.
                _pen.Text(value, 0f, at, width, face: char.IsDigit(value[0]) ? TacSimFace.Number : TacSimFace.Body, rightEnd: width, joins: name);
                at += Row;
            }
            foreach (string line in says)
            {
                if (at > 0f) at += Gap;
                at += _pen.Text(line, 0f, at, width, 12, ink: TacSimPalette.TextMuted, line: Small);
            }
            _pen.End();
            Needs = at;
            TacSimKitScroll.Fit(_scroll, width, at, height);
        }
    }

    /// <summary>
    /// The forms that post an offer to players (board 10b-3): an ask for something that the player holds, and a bid that waits for a seller. Two cards beside each
    /// other, each with its foot. What they say and send is in <see cref="TacSimOfferForms"/>. Nothing is filled in that the player did not pick.
    /// </summary>
    internal sealed class TacSimOfferView : ITacSimDeskPage
    {
        internal const string PageName = "OfferPage", AloneName = "OfferAlone", AskName = "OfferAsk", BidName = "OfferBid", ThingBox = "OfferThing", ThingList = "OfferThings", GoodBox = "OfferGood", GoodList = "OfferGoods", AshoreName = "OfferAshore";
        internal const string Away = "Offers are posted at a port, ashore.";
        /// <summary>What the empty field means is said as well.</summary>
        internal static readonly string DaysHint = $"1 to {TacSimOfferForms.MostDays}, real days; {TacSimOfferForms.UsualDays} when empty";
        private const float BetweenCards = 20f, RowGap = 8f, Row = TacSimKitFormRow.ControlHeight, LabelWide = TacSimKitFormRow.LabelWidth, PriceButtons = TacSimKitButton.InTable, PriceGap = 6f, Number = 120f, Small = 16f, OverSums = 10f;

        /// <summary>One of the two cards with its fields.</summary>
        private sealed class Card
        {
            public TacSimKitBlock Block;
            public TacSimKitFormRow WhatRow, AmountRow, PriceRow, DaysRow, ToRow;
            public TacSimKitBox What;
            public TacSimKitPicker List;
            public TacSimKitField Amount, Price, Days, To;
            public TacSimOfferSums Sums;
            public TacSimOfferDraft Draft = new TacSimOfferDraft();
            public string Act;
            /// <summary>Where the box ends on the page.</summary>
            public float BoxFoot;
            public IEnumerable<TacSimKitField> Fields => new[] { Amount, Price, Days, To }.Where(field => field != null);
        }

        private readonly TacSimHudController _hud;
        private readonly TacSimDeskTab _tab;
        private readonly TacSimPricesState _state;
        private readonly Font _font;
        private readonly RectTransform _root, _aloneBox;
        private readonly TacSimKitList _alone;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitButton _ashore;
        private readonly Card _ask, _bid;
        /// <summary>The price buttons only write into a field, so the presses on the rest of the tab do not hold them.</summary>
        private readonly TacSimKitDesk _tools = new TacSimKitDesk(_ => { }, () => null);
        private readonly List<TacSimKitButton> _prices = new List<TacSimKitButton>();
        private List<TacSimSaleThing> _things = new List<TacSimSaleThing>();
        private bool _isShown;
        private Vector2 _size;

        internal TacSimOfferView(TacSimHudController hud, TacSimDeskTab tab, TacSimPricesState state, Font font)
        {
            (_hud, _tab, _state, _font) = (hud, tab, state, font);
            _root = TacSimKitChoices.Root(tab.Host.Into, PageName);
            _pen = new TacSimPagePen(_root, font);
            _aloneBox = TacSimBarParts.Box(_root, AloneName);
            _alone = new TacSimKitList(_aloneBox, font, tab.Acts, state.ActWent, new[] { new TacSimKitColumn { Grows = true }, new TacSimKitColumn() }, TacSimKitTable.Low);
            _ashore = new TacSimKitButton(_root, AshoreName, font, tab.Acts, TacSimKitButton.InRow, ownLine: false, listens: false);
            _ask = Make(AskName, TacSimOfferForms.AskId, ThingBox, ThingList, hasAmount: false);
            _bid = Make(BidName, TacSimOfferForms.BidId, GoodBox, GoodList, hasAmount: true);
            for (int i = 0; i < 3; i++) _prices.Add(new TacSimKitButton(_ask.Block.Root, $"OfferPrice{i}", font, _tools, PriceButtons, ownLine: false, listens: false) { OnRaised = true });
            TacSimKitWords.Switch(_root, false);
        }

        private Card Make(string name, string act, string box, string list, bool hasAmount)
        {
            var card = new Card { Act = act, Block = new TacSimKitBlock(_root, name, _font, _tab.Acts) };
            var on = card.Block.Root;
            TacSimKitFormRow RowOf(string what) => new TacSimKitFormRow(on, $"{name}_{what}Row", _font);
            TacSimKitField Field(TacSimKitFormRow row, string what) => new TacSimKitField(row.Root, $"{name}_{what}", _font, () => null) { SaysWhy = false };
            card.WhatRow = RowOf("What");
            card.What = new TacSimKitBox(card.WhatRow.Root, box, _font, () => Toggle(card), onRaised: true);
            card.List = new TacSimKitPicker(_tab.Host.Lists, list, _font, id => PickFor(card, id));
            card.List.OnLeft += Redraw;
            if (hasAmount) card.Amount = Field(card.AmountRow = RowOf("Amount"), "Amount");
            card.Price = Field(card.PriceRow = RowOf("Price"), "Price");
            card.Days = Field(card.DaysRow = RowOf("Days"), "Days");
            card.To = Field(card.ToRow = RowOf("To"), "To");
            card.Sums = new TacSimOfferSums(on, $"{name}_Sums", _font);
            return card;
        }

        // ---- For the tests ----------------------------------------------------------------------------------------------

        internal TacSimKitBlock AskCard => _ask.Block;
        internal TacSimKitBlock BidCard => _bid.Block;
        internal TacSimKitPicker Things => _ask.List;
        internal TacSimKitPicker Goods => _bid.List;
        internal TacSimOfferSums AskSums => _ask.Sums;
        internal TacSimOfferSums BidSums => _bid.Sums;
        internal (TacSimKitField Price, TacSimKitField Days, TacSimKitField To) AskFields => (_ask.Price, _ask.Days, _ask.To);
        internal (TacSimKitField Amount, TacSimKitField Price, TacSimKitField Days, TacSimKitField To) BidFields => (_bid.Amount, _bid.Price, _bid.Days, _bid.To);
        internal TacSimKitList Alone => _alone;

        // ---- The picks --------------------------------------------------------------------------------------------------

        /// <summary>From `Sell it` of a lot, and from everywhere that names one. It sends nothing.</summary>
        internal void Sell(string thing) => PickFor(_ask, thing);
        internal void BidFor(string good) => PickFor(_bid, good);

        private void PickFor(Card card, string id)
        {
            // A price for one thing is none for another.
            if (card.Draft.What != id) card.Draft.Price = string.Empty;
            card.Draft.What = id;
            Turned(card);
        }

        private void Turned(Card card)
        {
            _tab.Refusals.Turned(card.Act);
            Redraw();
        }

        private void Redraw()
        {
            if (_root != null && _isShown) _tab.Draw();
        }

        private List<TacSimKitPickGroup> GroupsOf(Card card) => card == _ask ? TacSimOfferForms.Groups(_things)
            : TacSimGoodsHere.Groups(TacSimGoodsHere.ToBidFor(_state.Data(TacSimPricesState.Depth)).Select(good => (good, TacSimGoodsHere.NameOf(_state.Trade, _state.Data(TacSimPricesState.Depth), good))));

        private void Toggle(Card card)
        {
            if (card.List.Leave()) return;
            (card == _ask ? _bid : _ask).List.Leave();
            card.List.Open(At(card), card.Block.Room - LabelWide, new Rect(0f, 0f, _size.x, _size.y), GroupsOf(card), card.Draft.What);
            Redraw();
        }

        private Vector2 At(Card card) => new Vector2((card == _ask ? 0f : _size.x - Wide) + TacSimKitBlock.Pad + LabelWide, card.BoxFoot + TacSimKitBox.UnderBox);
        private float Wide => Mathf.Floor((_size.x - BetweenCards) / 2f);

        // ---- As a page --------------------------------------------------------------------------------------------------

        public string Title => TacSimMoneySections.NameOf(TacSimPricesSection.Offer);
        public string Line => "an ask sells what you hold · a bid waits for a seller";
        public string Words => TacSimPlanView.WordsOn(_root);

        public void SetShown(bool on)
        {
            _isShown = on;
            if (!on) Leaves();
            TacSimKitWords.Switch(_root, on);
        }

        public void Follow()
        {
            foreach (var card in new[] { _ask, _bid })
            {
                card.List.Follow();
                foreach (var field in card.Fields) field.Follow();
            }
        }

        public bool Leaves()
        {
            foreach (var field in _ask.Fields.Concat(_bid.Fields)) field.Leave();
            return _ask.List.Leave() | _bid.List.Leave();
        }

        /// <summary>The state of the tab asks for all that it shows.</summary>
        public void Ask() { }

        public void Reset()
        {
            Leaves();
            foreach (var card in new[] { _ask, _bid })
            {
                card.Draft = new TacSimOfferDraft();
                foreach (var field in card.Fields) field.Empty();
            }
            _things = new List<TacSimSaleThing>();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            _size = size;
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var (lots, mine) = (_state.View(TacSimPricesState.Lots), _state.View(TacSimListingRows.Listings));
            bool stands = !_state.IsAway && lots.Data != null && mine.Data != null;
            _pen.Begin();
            float top = 0f;
            _ashore.Show(null);
            if (_state.IsAway) DrawAway(size.x);
            else if (stands) top = DrawNotices(lots, mine, size.x);
            _pen.End();
            TacSimKitWords.Switch(_aloneBox, !stands && !_state.IsAway);
            if (!stands)
            {
                Leaves();
                _ask.Block.Hide();
                _bid.Block.Hide();
                if (_state.IsAway) return;
                // Before the first answer, without one and after a refusal: once, over the whole page.
                _alone.Place(0f, 0f, size.x, size.y);
                _alone.Draw(lots.Data == null ? lots : mine, (List<TacSimKitTableRow>)null, string.Empty);
                return;
            }
            _things = TacSimOfferForms.Things(lots.Data, _state.Data(TacSimPricesState.Assets), _state.Data(TacSimPricesState.Vaults), _state.Data(TacSimPricesState.Hulls), _state.Trade);
            var known = Known();
            DrawAsk(known, top);
            DrawBid(known, top);
            foreach (var card in new[] { _ask, _bid })
            {
                if (!card.List.IsOpen) continue;
                card.List.Show(GroupsOf(card), card.Draft.What);
                card.List.StandAt(At(card), new Rect(0f, 0f, size.x, size.y));
            }
        }

        private void DrawAway(float width)
        {
            var ashore = _state.Ashore;
            float wide = ashore == null ? 0f : _ashore.WidthFor(ashore);
            string says = ashore?.Reason == null ? Away : $"{Away} {ashore.Reason}";
            _pen.Line(says, TacSimKitLine.Tone.Reason, 0f, ashore == null ? 0f : 6f, width - wide - 16f);
            if (ashore == null) return;
            _ashore.Show(ashore, wide);
            _ashore.Root.anchoredPosition = new Vector2(width - wide, 0f);
        }

        /// <summary>That nothing can be sent, or that the answer is old, once over both cards.</summary>
        private float DrawNotices(PortSectionView lots, PortSectionView mine, float width)
        {
            float y = 0f;
            string why = _tab.Acts.WhyNot, old = lots.Trouble != null ? lots.Notice : mine.Trouble != null ? mine.Notice : null;
            if (why != null) y += _pen.Line(why, TacSimKitLine.Tone.Reason, 0f, y, width) + 8f;
            if (old == null) return y;
            float link = _pen.Link(TacSimKitList.TryAgain, width, y, _state.ActWent);
            return y + _pen.Line(old, TacSimKitLine.Tone.Reason, 0f, y, width - link - 16f) + 8f;
        }

        private TacSimOfferKnown Known()
        {
            var trade = _state.Trade;
            return new TacSimOfferKnown
            {
                CreditsMinor = trade?.KnownCreditsMinor, Listings = _state.Data(TacSimListingRows.Listings), Venue = trade?.ActiveVenue ?? string.Empty, IsRunOut = _state.IsRunOut,
                Locker = _state.LockerHere,
            };
        }

        private float LayField(Card card, TacSimKitFormRow row, TacSimKitField field, string label, string words, float wide, string hint, string unit, string inside, int most, Action<string> set)
        {
            field.LayOut(new TacSimKitFieldLook
            {
                IsInForm = true, Height = Row, Hint = inside, Unit = unit, Words = words, Most = most, OnEdit = typed =>
                {
                    set(typed ?? string.Empty);
                    Turned(card);
                },
            }, wide);
            return row.LayOut(label, field.Root, wide, hint, TacSimKitBlock.Pad, card.Block.Y, card.Block.Room) + RowGap;
        }

        private void LayBox(Card card, string label, string words, string aside, string hint, bool isOff)
        {
            float wide = card.Block.Room - LabelWide;
            card.What.Show(new TacSimKitBoxLook { Words = words, Aside = aside, Hint = hint, WhyOff = isOff ? " " : null, IsOpen = card.List.IsOpen });
            card.What.LayOut(0f, 0f, wide);
            // What has no room in the box stands whole under it: two lots can differ in their last word alone, or in whose they are.
            string whole = words == null || card.What.SaysAll ? null : aside == null ? words : $"{words}, {aside}";
            card.BoxFoot = _top + card.Block.Y + TacSimKitBox.Height;
            card.Block.Y += card.WhatRow.LayOut(label, card.What.Root, wide, whole, TacSimKitBlock.Pad, card.Block.Y, card.Block.Room);
            card.Block.Y += RowGap;
        }

        private float _top;

        private void DrawAsk(TacSimOfferKnown known, float top)
        {
            _top = top;
            var (card, draft) = (_ask, _ask.Draft);
            // It was sold, listed or moved out of reach.
            if (draft.What != null && !_things.Exists(one => one.Id == draft.What)) (draft.What, draft.Price) = (null, string.Empty);
            var thing = _things.Find(one => one.Id == draft.What);
            card.Block.Begin(Wide);
            string label = "Post an ask", port = $"Listed at {_state.Trade.PortHereName}, where you stand.";
            float beside = TacSimKitBlock.Pad + card.Block.Pen.WidthOf(label.ToUpperInvariant(), 11, TacSimFace.Label) + 12f, itsPort = card.Block.Pen.WidthOf(port, 12);
            card.Block.Label(label);
            if (itsPort <= Wide - TacSimKitBlock.Pad - beside) card.Block.Pen.Text(port, 0f, TacSimKitBlock.Pad - 1f, 0f, 12, ink: TacSimPalette.TextMuted, line: Small, rightEnd: Wide - TacSimKitBlock.Pad);
            var left = TacSimOfferForms.LeftOut(_state.View(TacSimPricesState.Lots), _state.View(TacSimPricesState.Assets));
            LayBox(card, "What", thing == null ? null : TacSimFeedWords.Capital(thing.Words), thing?.SellerName == null ? null : $"of {thing.SellerName}", _things.Count > 0 ? "Pick what to sell" : left.Count > 0 ? "Not all of it is known" : "You have nothing to sell", _things.Count == 0);
            float field = card.Block.Room - LabelWide;
            card.Block.Y += LayField(card, card.PriceRow, card.Price, "Price", draft.Price, field, null, thing == null ? "cr" : $"cr {thing.Per}", string.Empty, 12, typed => draft.Price = typed);
            var prices = DrawPrices(card, thing, known);
            card.Block.Y += LayField(card, card.DaysRow, card.Days, "Days", draft.Days, Number, DaysHint, null, TacSimOfferForms.UsualDays.ToString(CultureInfo.InvariantCulture), 3, typed => draft.Days = typed);
            card.Block.Y += LayField(card, card.ToRow, card.To, "For", draft.To, field, null, null, "one player, or empty for all", 40, typed => draft.To = typed) - RowGap;

            var (sums, says) = TacSimOfferForms.AskSums(thing, draft);
            if (itsPort > Wide - TacSimKitBlock.Pad - beside) says.Insert(0, port);
            if (TacSimOfferForms.WhyOff(prices) is { } why) says.Insert(0, why);
            says.InsertRange(0, left);
            var act = Wired(TacSimOfferForms.AskAct(thing, draft, known));
            var foot = card.Block.Foot;
            // Without anything to sell the form says what comes first.
            bool hasLoose = _things.Count == 0 && left.Count == 0 && TacSimLotRows.StoresHere(_state.Trade).Count > 0;
            if (_things.Count == 0) act.Reason = left.Count > 0 ? TacSimOfferForms.NotAllKnown : hasLoose ? TacSimOfferForms.LotsFirst : TacSimOfferForms.Nothing;
            if (hasLoose) foot.Link(TacSimMoneySections.NameOf(TacSimPricesSection.Lots), () => _hud.OpenPrices(TacSimPricesSection.Lots));
            Foot(card, act);
            Place(card, sums, says, 0f, top);
        }

        /// <summary>The three buttons under the price of a lot. For a ship or a facility there are none.</summary>
        private List<TacSimAct> DrawPrices(Card card, TacSimSaleThing thing, TacSimOfferKnown known)
        {
            var acts = new List<TacSimAct>();
            if (thing == null || thing.IsLot)
            {
                var depth = _state.View(TacSimPricesState.Depth);
                var (isKnown, row) = thing == null ? (false, null) : TacSimPriceBook.Of(depth.Data, thing.Good);
                string venue = depth.Frame?.Str("venue", string.Empty);
                acts = thing == null ? TacSimOfferForms.PriceActs(null, null, false, _ => { }) : TacSimOfferForms.PriceActs(TacSimPriceBook.LowestAsk(row, known.Listings, venue, thing.Good), TacSimPriceBook.HighestBid(row, known.Listings, venue, thing.Good), isKnown, price =>
                {
                    _ask.Draft.Price = price;
                    Turned(_ask);
                });
                // Before a pick there is no book to speak of.
                if (thing == null) acts.ForEach(act => act.Reason = null);
            }
            if (acts.Count == 0)
            {
                foreach (var button in _prices) button.Show(null);
                return acts;
            }
            var wide = acts.Select((act, i) => _prices[i].WidthFor(act)).ToList();
            float all = wide.Sum() + PriceGap * (wide.Count - 1), x = TacSimKitBlock.Pad + Mathf.Max(0f, Mathf.Min(LabelWide, card.Block.Room - all));
            for (int i = 0; i < acts.Count; i++)
            {
                _prices[i].Show(acts[i], wide[i]);
                _prices[i].Root.anchoredPosition = new Vector2(x, -(card.Block.Y - 2f));
                x += wide[i] + PriceGap;
            }
            card.Block.Y += PriceButtons + RowGap - 2f;
            return acts;
        }

        private void DrawBid(TacSimOfferKnown known, float top)
        {
            _top = top;
            var (card, draft) = (_bid, _bid.Draft);
            string name = draft.What == null ? null : TacSimGoodsHere.NameOf(_state.Trade, _state.Data(TacSimPricesState.Depth), draft.What), unit = draft.What == null ? string.Empty : TacSimPriceBook.UnitOf(draft.What);
            card.Block.Begin(Wide);
            card.Block.Label("Post a bid");
            LayBox(card, "Good", name, null, "Pick a good", isOff: false);
            float field = card.Block.Room - LabelWide;
            card.Block.Y += LayField(card, card.AmountRow, card.Amount, "Amount", draft.Amount, Number, null, unit == "t" ? "t" : null, string.Empty, 9, typed => draft.Amount = typed);
            card.Block.Y += LayField(card, card.PriceRow, card.Price, "Price", draft.Price, field, null, $"cr {TacSimTradeWords.PerUnit(unit)}".Trim(), string.Empty, 12, typed => draft.Price = typed);
            card.Block.Y += LayField(card, card.DaysRow, card.Days, "Days", draft.Days, Number, DaysHint, null, TacSimOfferForms.UsualDays.ToString(CultureInfo.InvariantCulture), 3, typed => draft.Days = typed);
            card.Block.Y += LayField(card, card.ToRow, card.To, "For", draft.To, field, null, null, "one player, or empty for all", 40, typed => draft.To = typed) - RowGap;

            var act = Wired(TacSimOfferForms.BidAct(draft, name, known));
            var foot = card.Block.Foot;
            if (TacSimOfferForms.HasBid(draft, known)) foot.Link(TacSimMoneySections.NameOf(TacSimPricesSection.Yours), () => _hud.OpenPrices(TacSimPricesSection.Yours));
            Foot(card, act);
            if (known.Locker == 0UL)
            {
                var locker = Wired(new TacSimAct { Id = TacSimOfferForms.LockerId, Label = "Open a locker", Command = known.IsRunOut ? null : TacSimOfferForms.OpenLocker, GoesOnce = true });
                // Only the board says that a locker is there.
                locker.Reads = null;
                foot.Button(locker);
                foot.Why(_state.Refusals.Of(locker.Id), TacSimKitLine.Tone.Refused);
            }
            Place(card, TacSimOfferForms.BidSums(draft, known), new List<string>(), _size.x - Wide, top);
        }

        private TacSimAct Wired(TacSimAct act)
        {
            _state.Wire(act, TacSimListingRows.Listings);
            act.WaitForNews(_state.View(TacSimPricesState.Lots));
            return act;
        }

        private void Foot(Card card, TacSimAct act)
        {
            card.Block.Foot.SaysWhyNot = false;
            card.Block.Foot.Button(act);
            card.Block.Foot.Why(_state.Refusals.Of(act.Id), TacSimKitLine.Tone.Refused);
        }

        /// <summary>Both cards are as high as the page. The foot has the room for the sentence of its second press from the start, so no button moves at the press.</summary>
        private void Place(Card card, IReadOnlyList<(string, string)> sums, IReadOnlyList<string> says, float x, float top)
        {
            float from = card.Block.Y + OverSums, height = _size.y - top, rest = card.Block.High() - card.Block.Y;
            card.Block.Pen.Hairline(TacSimKitBlock.Pad, from, card.Block.Room);
            card.Sums.Show(sums, says, TacSimKitBlock.Pad, from + OverSums, card.Block.Room, Mathf.Max(0f, height - rest - from - OverSums));
            card.Block.Place(x, top, height);
        }
    }
}
