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
    /// The core shop (board 34-1): beside each other a card with the cores to order and one with the cores in hand, under them the private offers, and at
    /// the lower edge the form for an offer, which stays in sight. What all of it says is in <see cref="TacSimCoreTable"/>. Nothing is picked for the player.
    /// </summary>
    internal sealed class TacSimCoreView : ITacSimDeskPage
    {
        internal const string PageName = "CorePage", AloneName = "CoreAlone", OrderName = "CoreOrder", HandName = "CoreHand", OffersName = "CoreOffers", ListName = "List", FormName = "CoreForm", TargetName = "CoreOfferTarget", TargetsName = "CoreOfferTargets", BuyerName = "CoreOfferBuyer", PriceName = "CoreOfferPrice", ButtonName = "CoreFoot_";
        private const string FleetFeed = "port.fleet", Hulls = "hulls", RegisterFeed = "port.operations", RegisterSection = "end_user", ShopSection = "core_shop";
        /// <summary>What the cards leave to the offers, and how high the form is at least: with room for a sentence of three lines over its button.</summary>
        internal const float LeastOffers = 100f, LeastForm = 174f;
        private const float BetweenCards = 20f, UnderCards = 16f, LeastCard = 96f, OffersHead = 22f, BesideLabel = 14f;
        private const float OverForm = 12f, HeadHigh = 20f, SmallLine = 16f, RowGap = 8f, TargetWide = 300f, BuyerWide = 200f, PriceWide = 130f, FieldsWide = 490f, FieldsToFoot = 20f, OfferLeast = 170f;

        /// <summary>A card with a list in it. The list scrolls and the card does not.</summary>
        private sealed class Card
        {
            public TacSimKitBlock Block;
            public TacSimKitList List;
            public readonly TacSimArmedRow Armed = new TacSimArmedRow();
            /// <summary>Where the list begins in it, how high the card has to be to show all its rows while nothing waits, and how high it was last.</summary>
            public float Top, Needs, High;
        }

        private readonly TacSimHudController _hud;
        private readonly TacSimWorksTab _works;
        private readonly RectTransform _root, _form, _aloneBox, _offersBox;
        private readonly TacSimKitList _alone, _offers;
        private readonly Card _order, _hand;
        private readonly TacSimPagePen _pen, _formPen;
        private readonly TacSimKitFormRow _targetRow, _buyerRow, _priceRow;
        private readonly TacSimKitBox _target;
        private readonly TacSimKitField _buyer, _price;
        private readonly TacSimKitPicker _picker;
        private readonly TacSimKitFoot _foot;
        private readonly PortFeedPane _shop = new PortFeedPane(TacSimBayDesk.Feed, ShopSection), _register = new PortFeedPane(RegisterFeed, RegisterSection), _fleet = new PortFeedPane(FleetFeed, Hulls);
        private readonly TacSimArmedRow _offersArmed = new TacSimArmedRow();
        private List<TacSimCoreTarget> _targets = new List<TacSimCoreTarget>();
        private string _picked, _who = string.Empty, _credits = string.Empty;
        private JsonNode _readFrom;
        private bool _isShown, _counts;
        private float _readAt, _looksAt, _boxFoot;
        private Vector2 _size;

        internal TacSimCoreView(TacSimHudController hud, TacSimWorksTab works, Font font)
        {
            (_hud, _works) = (hud, works);
            _root = TacSimKitChoices.Root(works.Host.Into, PageName);
            _pen = new TacSimPagePen(_root, font);
            _aloneBox = TacSimBarParts.Box(_root, AloneName);
            _alone = new TacSimKitList(_aloneBox, font, works.Acts, Ask, TacSimCoreTable.Columns, TacSimKitTable.Low);
            Card Make(string name, bool saysNotices)
            {
                var block = new TacSimKitBlock(_root, name, font, works.Acts) { Foot = { SaysWhyNot = false } };
                return new Card { Block = block, List = new TacSimKitList(TacSimBarParts.Box(block.Root, name + ListName), font, works.Acts, Ask, TacSimCoreTable.Columns, TacSimKitTable.Low) { SaysNotices = saysNotices } };
            }
            // The first list says for the whole page that nothing can be sent, or that the answer is old.
            (_order, _hand) = (Make(OrderName, true), Make(HandName, false));
            _order.List.Table.MoreColumns = new IReadOnlyList<TacSimKitColumn>[] { TacSimCoreTable.ClassColumns };
            _offersBox = TacSimBarParts.Box(_root, OffersName);
            _offers = new TacSimKitList(_offersBox, font, works.Acts, Ask, TacSimCoreTable.OfferColumns, TacSimKitTable.Low) { SaysNotices = false };
            _form = TacSimKitChoices.Root(_root, FormName);
            _formPen = new TacSimPagePen(_form, font);
            _targetRow = new TacSimKitFormRow(_form, "CoreForm_Target", font);
            _target = new TacSimKitBox(_targetRow.Root, TargetName, font, OpenTargets);
            _buyerRow = new TacSimKitFormRow(_form, "CoreForm_Buyer", font);
            _buyer = new TacSimKitField(_buyerRow.Root, BuyerName, font, () => null) { SaysWhy = false };
            _priceRow = new TacSimKitFormRow(_form, "CoreForm_Price", font);
            _price = new TacSimKitField(_priceRow.Root, PriceName, font, () => null) { SaysWhy = false };
            _foot = new TacSimKitFoot(_form, ButtonName, font, works.Acts) { SaysWhyNot = false };
            _picker = new TacSimKitPicker(works.Host.Lists, TargetsName, font, Pick);
            _picker.OnLeft += Redraw;
            TacSimKitWords.Switch(_root, false);
        }

        // ---- For the tests ----------------------------------------------------------------------------------------------

        internal TacSimKitList Alone => _alone;
        internal TacSimKitList OrderList => _order.List;
        internal TacSimKitList HandList => _hand.List;
        internal TacSimKitList OffersList => _offers;
        internal TacSimKitFoot Foot => _foot;
        internal TacSimKitPicker Picker => _picker;
        internal TacSimKitBox Target => _target;
        internal TacSimKitField Buyer => _buyer;
        internal TacSimKitField Price => _price;
        internal bool HasForm => _form.gameObject.activeSelf;

        // ---- The form ---------------------------------------------------------------------------------------------------

        internal void Pick(string id)
        {
            if (id != _picked) _works.State.Refusals.Turned(TacSimCoreTable.OfferId);
            _picked = id;
            Redraw();
        }

        /// <summary>A core in hand goes into the form, and the player writes next to whom.</summary>
        private void Offer(string core)
        {
            _picker.Leave();
            Pick(core);
            _buyer.Focus();
        }

        private void OpenTargets()
        {
            if (_picker.Leave()) return;
            var groups = new List<TacSimKitPickGroup>();
            void Group(string head, bool ships)
            {
                var rows = _targets.Where(one => one.IsShip == ships).Select(one => new TacSimKitPick { Id = one.Id, Words = one.Name }).ToList();
                if (rows.Count > 0) groups.Add(new TacSimKitPickGroup { Head = head, Rows = rows });
            }
            Group("Cores in your hands", false);
            Group("Your ships", true);
            _picker.Open(ListAt, TargetWide, Page, groups, _picked);
            Redraw();
        }

        private Rect Page => new Rect(0f, 0f, _size.x, _size.y);
        private Vector2 ListAt => new Vector2(TacSimKitFormRow.LabelWidth, _boxFoot + TacSimKitBox.UnderBox);

        private void Redraw()
        {
            if (_root != null && _isShown) _works.Draw();
        }

        // ---- As a page --------------------------------------------------------------------------------------------------

        public string Title => "Core shop";
        public string Line => ShopView.Data is { } shop && !TacSimCoreTable.IsUnreadable(shop) ? TacSimCoreTable.LineOf(shop, _hud.QuestJournal?.WayTo?.Invoke(shop.Str("place_entry", null)) is { IsHere: true }) : null;
        public string Words => TacSimPlanView.WordsOn(_root);

        public void SetShown(bool on)
        {
            _isShown = on;
            if (!on) Leaves();
            TacSimKitWords.Switch(_root, on);
            FollowFeeds();
        }

        private void FollowFeeds()
        {
            _shop.Follow(_isShown, _works.Feeds);
            _register.Follow(_isShown, _works.Feeds);
            // The own ships, which can be offered with their cores.
            _fleet.Follow(_isShown, _works.Feeds);
        }

        public void Follow()
        {
            FollowFeeds();
            _buyer.Follow();
            _price.Follow();
            _picker.Follow();
            if (!_counts || Time.unscaledTime < _looksAt) return;
            _looksAt = Time.unscaledTime + 1f;
            _works.Draw();
        }

        public bool Leaves()
        {
            _buyer.Leave();
            _price.Leave();
            return _picker.Leave();
        }

        /// <summary>Nobody tells of a change in the register, and whether a Class III core can be ordered hangs on it.</summary>
        public void Ask()
        {
            _shop.Refresh();
            _register.Refresh();
        }

        public void Reset()
        {
            Leaves();
            (_picked, _who, _credits, _readFrom) = (null, string.Empty, string.Empty, null);
            foreach (var list in new[] { _alone, _order.List, _hand.List, _offers }) list.ToTop();
            _order.Needs = _hand.Needs = 0f;
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        private PortSectionView ShopView => _shop.View(ShopSection);
        private PortSectionView RegisterView => _register.View(RegisterSection);

        private void Wire(TacSimAct act)
        {
            act.Reads = () => ShopView;
            act.After = Ask;
            // The first card says that this may be out of date, and offers to ask again. Until then nobody spends on figures of before.
            if (ShopView.Trouble != null && act.IsOn) act.Command = null;
        }

        private void WireRegister(TacSimAct act)
        {
            act.Reads = () => RegisterView;
            act.After = Ask;
            // The register is a feed of its own, so its row says it, unless the card says the same of the shop.
            if ((RegisterView.Trouble ?? ShopView.Trouble) != null && act.IsOn) (act.Command, act.Reason) = (null, ShopView.Trouble == null ? RegisterView.Notice : null);
        }

        public void Draw(Vector2 size)
        {
            _size = size;
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var (view, register) = (ShopView, RegisterView);
            var shop = view.Data;
            if (shop != null && !ReferenceEquals(shop, _readFrom)) (_readFrom, _readAt) = (shop, Time.unscaledTime);
            bool stands = shop != null && !TacSimCoreTable.IsUnreadable(shop);
            TacSimKitWords.Switch(_aloneBox, !stands);
            TacSimKitWords.Switch(_offersBox, stands);
            _counts = stands && TacSimFeedWords.PlainRows(shop["offers"]).Count > 0;
            float form = DrawForm(stands ? shop : null, size);
            _pen.Begin();
            if (stands) DrawShop(shop, view, register, size.x, form > 0f ? size.y - form - OverForm : size.y);
            else
            {
                // Loading, no answer, refused, no shop at this port, or records that nobody can read: once, over the whole page.
                _order.Block.Hide();
                _hand.Block.Hide();
                _alone.Place(0f, 0f, size.x, size.y);
                _alone.Draw(view, shop == null ? null : TacSimCoreTable.UnreadableRows, string.Empty);
            }
            _pen.End();
        }

        /// <param name="height">What the form leaves.</param>
        private void DrawShop(JsonNode shop, PortSectionView view, PortSectionView register, float width, float height)
        {
            var sheet = TacSimCoreTable.Of(shop, register.Data, register.Notice, new TacSimCoreAsks
            {
                NowIc = TacSimBayDesk.Number(view.Frame, "now_ic"), Passed = Math.Max(0d, Time.unscaledTime - _readAt) * TacSimIcRate.Now, Refused = _works.State.Refusals.Of, Wire = Wire, WireRegister = WireRegister, Offer = Offer,
            });
            float wide = Mathf.Floor((width - BetweenCards) / 2f);
            Write(_order, TacSimCoreTable.OrderLabel, null, view, sheet.Order, wide);
            // Fitting and selling want the player there, so the way stands beside them.
            Write(_hand, sheet.HandLabel, _hud.WalkTo(shop.Str("place_entry", null), $"the {TacSimBayDesk.Said(shop, "place_name")}"), view, sheet.Hand, wide);
            // Both are as high as the one that needs more. What the offers leave them no room for scrolls in its card.
            float high = Mathf.Min(Mathf.Max(_order.Needs, _hand.Needs), Mathf.Max(LeastCard, height - UnderCards - LeastOffers));
            Stand(_order, 0f, high, view, sheet.Order);
            Stand(_hand, width - wide, high, view, sheet.Hand);

            float y = high + UnderCards, beside = _pen.WidthOf(TacSimCoreTable.OffersLabel.ToUpperInvariant(), 11, TacSimFace.Label) + BesideLabel;
            _pen.Label(TacSimCoreTable.OffersLabel, 0f, y);
            _pen.Text(sheet.OffersAside, beside, y - 1f, width - beside, 12, ink: TacSimPalette.TextMuted, line: SmallLine);
            y += OffersHead;
            float room = Mathf.Max(0f, height - y);
            _offers.Place(0f, y, width, room);
            _offers.Draw(view, sheet.Offers, string.Empty);
            _offersArmed.Look(_offers, room);
        }

        /// <summary>Writes the card as high as it was, and finds out how high it has to be. While an act in it waits for its second press it keeps its height, and its list brings the sentence into view.</summary>
        private static void Write(Card card, string label, TacSimAct beside, PortSectionView view, List<TacSimKitTableRow> rows, float width)
        {
            card.Block.Begin(width);
            card.Block.Label(label);
            card.Block.Beside(beside);
            card.Top = card.Block.Y;
            DrawList(card, view, rows);
            if (card.List.Table.Armed == null || card.Needs <= 0f) card.Needs = Mathf.Ceil(card.Top + card.List.Needs) + TacSimKitBlock.Pad;
        }

        private static void DrawList(Card card, PortSectionView view, List<TacSimKitTableRow> rows)
        {
            // Its words stand under those of the label: the air of its cells lies in that of the card.
            card.List.Place(TacSimKitBlock.Pad - TacSimKitTable.Side, card.Top, card.Block.Room + 2f * TacSimKitTable.Side, Mathf.Max(0f, card.High - card.Top - TacSimKitBlock.Pad));
            card.List.Draw(view, rows, string.Empty);
        }

        private static void Stand(Card card, float x, float high, PortSectionView view, List<TacSimKitTableRow> rows)
        {
            if (card.High != high)
            {
                card.High = high;
                DrawList(card, view, rows);
            }
            card.Block.Place(x, 0f, high);
            card.Armed.Look(card.List, high - card.Top - TacSimKitBlock.Pad);
        }

        /// <returns>How high it is, and 0 while there is nothing that could be offered.</returns>
        private float DrawForm(JsonNode shop, Vector2 size)
        {
            _targets = shop == null ? new List<TacSimCoreTarget>() : TacSimCoreTable.Targets(shop, _fleet.View(Hulls).Data);
            bool any = _targets.Count > 0;
            TacSimKitWords.Switch(_form, any);
            if (!any)
            {
                _picker.Leave();
                return 0f;
            }
            // It was sold, or is no longer in hand.
            if (_picked != null && !_targets.Exists(one => one.Id == _picked))
            {
                _picked = null;
                _works.State.Refusals.Turned(TacSimCoreTable.OfferId);
            }
            TacSimCoreTarget? target = _picked == null ? (TacSimCoreTarget?)null : _targets.Find(one => one.Id == _picked);

            float y = OverForm, beside = _formPen.WidthOf(TacSimCoreTable.FormLabel.ToUpperInvariant(), 11, TacSimFace.Label) + BesideLabel;
            _formPen.Begin();
            _formPen.Hairline(0f, 0f, size.x);
            _formPen.Label(TacSimCoreTable.FormLabel, 0f, y);
            string where = target == null ? null : target.Value.IsShip ? TacSimCoreTable.WhereTheShipLies : TacSimCoreTable.WhereTheBuyerIs;
            y += Mathf.Max(HeadHigh, _formPen.Text(where, beside, y - 1f, size.x - beside, 12, ink: TacSimPalette.TextMuted, line: SmallLine) + 4f);
            _formPen.End();
            // The fields at the left, and the button with its words beside them: the offers over the form need the room.
            float fields = y;
            _target.Show(new TacSimKitBoxLook { Words = target?.Name, Hint = "Pick a core or a ship", IsOpen = _picker.IsOpen });
            _target.LayOut(0f, 0f, TargetWide);
            float box = y + TacSimKitBox.Height;
            y += _targetRow.LayOut("Core", _target.Root, TargetWide, null, 0f, y, FieldsWide) + RowGap;
            _buyer.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = TacSimKitFormRow.ControlHeight, Hint = "a name", Words = _who, OnEdit = typed => Typed(ref _who, typed) }, BuyerWide);
            y += _buyerRow.LayOut("Buyer", _buyer.Root, BuyerWide, null, 0f, y, FieldsWide) + RowGap;
            _price.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = TacSimKitFormRow.ControlHeight, Unit = "cr", Words = _credits, OnEdit = typed => Typed(ref _credits, typed) }, PriceWide);
            y += _priceRow.LayOut("Price", _price.Root, PriceWide, TacSimCoreTable.WhoPays, 0f, y, FieldsWide);

            var offer = TacSimCoreTable.OfferOf(shop, target, _who, _credits);
            Wire(offer);
            _foot.Begin();
            _foot.Button(offer, least: OfferLeast);
            _foot.Why(_works.State.Refusals.Of(TacSimCoreTable.OfferId), TacSimKitLine.Tone.Refused);
            const float left = FieldsWide + FieldsToFoot;
            // The sentence of the second press has its room before it comes. So nothing over the form gives way at the press, and the button, which hangs on
            // the lower edge, stays where it is. A longer name or a longer reason lets it grow upward.
            float foot = _foot.High(size.x - left), high = Mathf.Max(Mathf.Max(LeastForm, y), fields + foot + _foot.RoomForDeed()), top = size.y - high;
            _foot.Lay(left, high - foot);
            TacSimKitChoices.Place(_form, 0f, top, size.x, high);
            float at = top + box;
            bool moved = at != _boxFoot;
            _boxFoot = at;
            if (moved && _picker.IsOpen) _picker.StandAt(ListAt, Page);
            return high;
        }

        private void Typed(ref string field, string typed)
        {
            if (typed != field) _works.State.Refusals.Turned(TacSimCoreTable.OfferId);
            field = typed;
            Redraw();
        }
    }
}
