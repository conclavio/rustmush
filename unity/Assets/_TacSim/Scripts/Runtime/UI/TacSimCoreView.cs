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
    /// The core shop: the shop and the way to it, the cores to order, the registration, the cores in hand and the private offers, and under them the form
    /// for an offer. What the rows say is in <see cref="TacSimCoreTable"/>. Nothing is picked for the player.
    /// </summary>
    internal sealed class TacSimCoreView : ITacSimDeskPage
    {
        internal const string PageName = "CorePage", TargetName = "CoreOfferTarget", TargetsName = "CoreOfferTargets", BuyerName = "CoreOfferBuyer", PriceName = "CoreOfferPrice", ButtonName = "CoreFoot_";
        private const string FleetFeed = "port.fleet", Hulls = "hulls", RegisterFeed = "port.operations", RegisterSection = "end_user", ShopSection = "core_shop";
        private const float OverForm = 12f, HeadHigh = 20f, RowGap = 8f, TargetWide = 300f, BuyerWide = 200f, PriceWide = 130f, FieldsWide = 490f, OfferLeast = 170f, LeastList = 120f;

        private readonly TacSimHudController _hud;
        private readonly TacSimWorksTab _works;
        private readonly RectTransform _root, _form;
        private readonly TacSimKitList _list;
        private readonly Image _rule;
        private readonly Text _head;
        private readonly TacSimKitFormRow _targetRow, _buyerRow, _priceRow;
        private readonly TacSimKitBox _target;
        private readonly TacSimKitField _buyer, _price;
        private readonly TacSimKitPicker _picker;
        private readonly TacSimKitFoot _foot;
        private readonly PortFeedPane _shop = new PortFeedPane(TacSimBayDesk.Feed, ShopSection), _register = new PortFeedPane(RegisterFeed, RegisterSection), _fleet = new PortFeedPane(FleetFeed, Hulls);
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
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
            _list = new TacSimKitList(TacSimBarParts.Box(_root, "CoreList"), font, works.Acts, Ask, TacSimCoreTable.Columns, TacSimKitTable.Low);
            _list.Table.MoreColumns = new IReadOnlyList<TacSimKitColumn>[] { TacSimCoreTable.OfferColumns };
            _form = TacSimKitChoices.Root(_root, "CoreForm");
            _rule = TacSimPanelColumn.Hairline(_form);
            _head = TacSimBarParts.Word(_form, font, "OFFER A CORE TO ONE PLAYER", 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            TacSimFonts.Wear(_head, TacSimFace.Label);
            _targetRow = new TacSimKitFormRow(_form, "CoreForm_Target", font);
            _target = new TacSimKitBox(_targetRow.Root, TargetName, font, OpenTargets);
            _buyerRow = new TacSimKitFormRow(_form, "CoreForm_Buyer", font);
            _buyer = new TacSimKitField(_buyerRow.Root, BuyerName, font, () => null) { SaysWhy = false };
            _priceRow = new TacSimKitFormRow(_form, "CoreForm_Price", font);
            _price = new TacSimKitField(_priceRow.Root, PriceName, font, () => null) { SaysWhy = false };
            _foot = new TacSimKitFoot(_form, ButtonName, font, works.Acts);
            _picker = new TacSimKitPicker(works.Host.Lists, TargetsName, font, Pick);
            _picker.OnLeft += Redraw;
            TacSimKitWords.Switch(_root, false);
        }

        // ---- For the tests ----------------------------------------------------------------------------------------------

        internal TacSimKitList List => _list;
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
        public string Line => null;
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
            _list.ToTop();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        private PortSectionView ShopView => _shop.View(ShopSection);
        private PortSectionView RegisterView => _register.View(RegisterSection);

        private void Wire(TacSimAct act)
        {
            act.Reads = () => ShopView;
            act.After = Ask;
        }

        private void WireRegister(TacSimAct act)
        {
            act.Reads = () => RegisterView;
            act.After = Ask;
        }

        public void Draw(Vector2 size)
        {
            _size = size;
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var (view, register) = (ShopView, RegisterView);
            var shop = view.Data;
            if (shop != null && !ReferenceEquals(shop, _readFrom)) (_readFrom, _readAt) = (shop, Time.unscaledTime);
            List<TacSimKitTableRow> rows = null;
            if (shop != null)
            {
                var walk = _hud.WalkTo(shop.Str("place_entry", null), $"the {TacSimBayDesk.Said(shop, "place_name")}");
                rows = TacSimCoreTable.Of(shop, register.Data, register.Notice, new TacSimCoreAsks
                {
                    NowIc = TacSimBayDesk.Number(view.Frame, "now_ic"), Passed = Math.Max(0d, Time.unscaledTime - _readAt) * TacSimIcRate.Now, Refused = _works.State.Refusals.Of, Wire = Wire, WireRegister = WireRegister, Walk = walk,
                });
            }
            _counts = shop != null && TacSimFeedWords.PlainRows(shop["offers"]).Count > 0;
            float form = DrawForm(shop, size);
            float high = Mathf.Max(LeastList, size.y - form);
            _list.Place(0f, 0f, size.x, high);
            _list.Draw(view, rows, string.Empty);
            _armed.Look(_list, high);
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

            float y = OverForm;
            TacSimPanelColumn.Stand(_rule.rectTransform, 0f, 0f, size.x, 1f);
            TacSimPanelColumn.Stand(_head.rectTransform, 0f, y, size.x, 14f);
            y += HeadHigh;
            _target.Show(new TacSimKitBoxLook { Words = target?.Name, Hint = "Pick a core or a ship", IsOpen = _picker.IsOpen });
            _target.LayOut(0f, 0f, TargetWide);
            float box = y + TacSimKitBox.Height;
            y += _targetRow.LayOut("Core", _target.Root, TargetWide, target == null ? null : target.Value.IsShip ? TacSimCoreTable.WhereTheShipLies : TacSimCoreTable.WhereTheBuyerIs, 0f, y, size.x) + RowGap;
            // The two fields at the left, and the button with its words beside them: the rows over the form need the room.
            float fields = y;
            _buyer.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = TacSimKitFormRow.ControlHeight, Hint = "a name", Words = _who, OnEdit = typed => Typed(ref _who, typed) }, BuyerWide);
            y += _buyerRow.LayOut("Buyer", _buyer.Root, BuyerWide, null, 0f, y, FieldsWide) + RowGap;
            _price.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = TacSimKitFormRow.ControlHeight, Unit = "cr", Words = _credits, OnEdit = typed => Typed(ref _credits, typed) }, PriceWide);
            y += _priceRow.LayOut("Price", _price.Root, PriceWide, TacSimCoreTable.WhoPays, 0f, y, FieldsWide);

            var offer = TacSimCoreTable.OfferOf(shop, target, _who, _credits);
            Wire(offer);
            _foot.Begin();
            _foot.Button(offer, least: OfferLeast);
            _foot.Why(_works.State.Refusals.Of(TacSimCoreTable.OfferId), TacSimKitLine.Tone.Refused);
            const float left = FieldsWide + 20f;
            float foot = _foot.High(size.x - left), high = Mathf.Max(y, fields + foot), top = size.y - high;
            // At the lower edge, so that the button stays where it is when the sentence of its second press comes over it.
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
