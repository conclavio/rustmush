using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>What the Exchange shows. The order is that of the pills.</summary>
    internal enum TacSimTradeView { ForSale, Wanted, InHold, Spreads }

    /// <summary>One or two views of the Exchange.</summary>
    internal interface ITacSimTradeView
    {
        /// <summary>
        /// Draws all of it in one call, into <see cref="TacSimExchange.Into"/>, whose upper left corner is 0, 0. For another view, search or
        /// shop than the last time it begins at the top.
        /// </summary>
        void Draw(TacSimTradeView view, Vector2 size);

        /// <summary>It comes on the screen or goes. After it came, <see cref="Draw"/> follows.</summary>
        void SetShown(bool on);

        /// <summary>
        /// <see cref="TacSimExchange.Into"/> lies higher or lower on the screen now, with all that is in it, and only the exchange knows that.
        /// The desk of the view holds its presses (<see cref="TacSimKitDesk.RowsMoved"/>): another button lies under the mouse. The next draw follows.
        /// </summary>
        void Moved();

        /// <summary>The window opens, so the list begins at its top, whatever was read in it the last time.</summary>
        void ToTop();

        /// <summary>Another character plays, or the player trades at another port: nothing of before stays.</summary>
        void Reset();

        /// <summary>What stands there, plain, a line each.</summary>
        string Words { get; }
    }

    /// <summary>What the quest has to say over all views.</summary>
    internal interface ITacSimTradeCall
    {
        /// <summary>Draws it into <see cref="TacSimExchange.CallBox"/>.</summary>
        /// <returns>The height, and 0 when there is nothing to say.</returns>
        float Draw(TacSimTradeView view, float width);

        string Words { get; }
    }

    /// <summary>
    /// The Exchange tab of the trade terminal: the row with the views, the search, the shop and the lot, the callout under it, and the view that
    /// is open. It holds what the player picked there. Each view draws itself (<see cref="Put"/>).
    /// </summary>
    internal sealed class TacSimExchange
    {
        /// <summary>The names in the scene of the pills, the lots, the shops and the search. An id stands behind the first two.</summary>
        internal const string PillName = "ExchangeFilter", LotName = "ExchangeLot", ShopName = "ExchangeShopBtn", SearchName = "ExchangeSearchInput", RunsName = "ExchangeRunsLink";
        /// <summary>The width of the search, and what lies between two parts of the row.</summary>
        internal const float SearchWidth = 190f, Gap = 6f;
        private const float RunsGap = 8f;
        /// <summary>From the head of the body: the row with its pills in the middle, and what comes under it.</summary>
        private const float RowTop = -2f, RowHeight = 36f, PillTop = 4f, UnderRow = 46f, UnderCall = 10f;
        private const string Max = "Max", Whole = "port";
        private static readonly int[] Lots = { 1, 5, 10, 25 };

        private readonly TacSimHudController _hud;
        private readonly Dictionary<TacSimTradeView, ITacSimTradeView> _views = new Dictionary<TacSimTradeView, ITacSimTradeView>();
        private readonly TacSimKitPills _pills;
        private readonly TacSimKitSegments _lots;
        private readonly TacSimKitChooser _shops;
        private readonly TacSimKitField _search;
        private readonly TacSimTextLink _runs;
        private readonly List<TacSimKitFieldTag> _fields = new List<TacSimKitFieldTag>();
        private readonly RectTransform _body;
        private ITacSimTradeCall _call;
        private ITacSimTradeView _shown;
        private string _typed = string.Empty, _port = string.Empty;
        private bool _drawing, _again, _hadKeys;
        /// <summary>How far down the open view stood at the last draw.</summary>
        private float _top;

        internal TacSimExchange(TacSimHudController hud, RectTransform body, Font font)
        {
            _hud = hud;
            _body = body;
            Into = TacSimKitChoices.Root(body, "ExchangeView");
            CallBox = TacSimKitChoices.Root(body, "ExchangeCall");
            Row = TacSimKitChoices.Root(body, "ExchangeRow");
            _pills = new TacSimKitPills(Row, PillName, font, id => Pick((TacSimTradeView)Enum.Parse(typeof(TacSimTradeView), id)));
            _lots = new TacSimKitSegments(Row, LotName, font, PickLot);
            _shops = new TacSimKitChooser(Row, ShopName, font, id => _hud.ShowShop(id == Whole ? null : id));
            _search = new TacSimKitField(Row, SearchName, font, () => _hud.WhyNothingGoes) { SaysWhy = false };
            _runs = new TacSimTextLink(Row, RunsName, font, () => _hud.OpenSailing(TacSimSailingPage.Runs));
            Refusals = new TacSimTradeRefusals(() => _hud.Trade, Redraw);
        }

        // ---- What the player picked ---------------------------------------------------------------------------

        internal TacSimTradeView View { get; private set; }

        /// <summary>The player goes to another view, or a window of the client opens this one. The search and the lot stay.</summary>
        internal void Pick(TacSimTradeView view)
        {
            if (view == TacSimTradeView.Spreads && _hud.Trade != null) _hud.Trade.OpenShopId = null;
            if (view != View)
            {
                // The first press of a row that nobody sees any more does not wait on.
                TacSimSecondPress.DropWaiting();
                Refusals.Forget();
                _shops.Leave();
            }
            View = view;
            Redraw();
        }

        /// <summary>Lists the rows of one shop, or of the whole port for null. Only what is for sale and what is wanted stand by shop.</summary>
        internal void ShowShop(string shopId)
        {
            if (_hud.Trade == null) return;
            TacSimSecondPress.DropWaiting();
            Refusals.Forget();
            _hud.Trade.OpenShopId = shopId;
            _typed = Search = string.Empty;
            if (shopId != null && (View == TacSimTradeView.InHold || View == TacSimTradeView.Spreads)) View = TacSimTradeView.ForSale;
            Redraw();
        }

        /// <summary>What the search looks for, without the spaces around it. One for all views.</summary>
        internal string Search { get; private set; } = string.Empty;

        internal void Find(string words)
        {
            _typed = words ?? string.Empty;
            Search = _typed.Trim();
            Redraw();
        }

        internal TacSimKitField SearchField => _search;

        /// <summary>The amount that a row begins with. The sailing desk reads the same one.</summary>
        internal int Lot => Math.Max(1, _hud.Trade?.SelectedTradeQuantity ?? 1);
        internal bool IsMax => _hud.Trade?.SelectedSellAll ?? false;

        internal void SetLot(int lot)
        {
            if (_hud.Trade == null) return;
            (_hud.Trade.SelectedSellAll, _hud.Trade.SelectedTradeQuantity) = (false, Math.Max(1, lot));
            Redraw();
        }

        internal void SetMax()
        {
            if (_hud.Trade == null) return;
            _hud.Trade.SelectedSellAll = true;
            Redraw();
        }

        /// <summary>The player picked a lot: amounts that were typed go, and that of the quest gives way.</summary>
        internal event Action OnLotPicked;

        private void PickLot(string id)
        {
            if (_hud.Trade == null) return;
            // A view hears of it before it is drawn with the new lot.
            OnLotPicked?.Invoke();
            if (id == Max) SetMax();
            else SetLot(int.Parse(id, CultureInfo.InvariantCulture));
        }

        // ---- The parts of the views ---------------------------------------------------------------------------

        /// <summary>Where a view builds. It is told its size with each draw.</summary>
        internal RectTransform Into { get; }
        /// <summary>Where the callout builds, over the view.</summary>
        internal RectTransform CallBox { get; }
        /// <summary>The row with the pills, where <see cref="Tools"/> builds. It is as wide as the body and 36 high, and a pill stands 4 under its upper edge.</summary>
        internal RectTransform Row { get; }

        internal void Put(ITacSimTradeView shown, params TacSimTradeView[] views)
        {
            foreach (var view in views)
            {
                if (_views.TryGetValue(view, out var before) && before == _shown && view == View) Show(null);
                _views[view] = shown;
            }
        }

        internal ITacSimTradeCall Call
        {
            set => _call = value;
        }

        /// <summary>
        /// For the tools of one view. It is called at each draw with the view that is open and the x where they end, and returns where they
        /// begin. For any other view it hides them and returns the same x. The search stands <see cref="Gap"/> at their left.
        /// </summary>
        internal Func<TacSimTradeView, float, float> Tools;

        /// <summary>What the server said against the last trade of this window.</summary>
        internal TacSimTradeRefusals Refusals { get; }

        private void Show(ITacSimTradeView view)
        {
            if (_shown == view) return;
            _shown?.SetShown(false);
            _shown = view;
            _shown?.SetShown(true);
        }

        // ---- Drawing ------------------------------------------------------------------------------------------

        /// <summary>The player picked something: the head of the window can read otherwise too.</summary>
        private void Redraw()
        {
            if (_hud.Terminal.IsOpen) _hud.DrawTerminal();
            else Draw();
        }

        /// <summary>Draws the row, the callout and the open view. A view that changes something while it is drawn is drawn once more.</summary>
        internal void Draw()
        {
            if (_hud.Trade == null) return;
            _again = true;
            if (_drawing) return;
            _drawing = true;
            try
            {
                for (int i = 0; i < 2 && _again; i++)
                {
                    _again = false;
                    DrawOnce();
                }
            }
            finally
            {
                _drawing = false;
            }
        }

        private void DrawOnce()
        {
            FollowPort();
            var trade = _hud.Trade;
            float width = _hud.Terminal.BodyWidth, height = _hud.Terminal.BodyHeight;
            TacSimPanelColumn.Stand(Row, 0f, RowTop, width, RowHeight);

            var pills = new List<TacSimKitChoice>(4) { new TacSimKitChoice(nameof(TacSimTradeView.ForSale), "For sale"), new TacSimKitChoice(nameof(TacSimTradeView.Wanted), "Wanted") };
            int lots = trade.CargoLots.Count;
            pills.Add(new TacSimKitChoice(nameof(TacSimTradeView.InHold), "In hold", trade.HasAuthoritativeStowage ? $"{lots} {(lots == 1 ? "lot" : "lots")}" : null));
            // The runs are about the whole port. Who goes there leaves the open shop.
            pills.Add(new TacSimKitChoice(nameof(TacSimTradeView.Spreads), "Spreads"));
            _pills.Show(pills, View.ToString());
            float pillsEnd = _pills.LayOut(0f, PillTop);

            // From the right: the lot, the shop or the tools of the view, and the search.
            float right = width;
            bool trades = View == TacSimTradeView.ForSale || View == TacSimTradeView.Wanted;
            // Aboard and at sea there is nothing to pick an amount for.
            bool picksLot = trades && (!trade.KnowsPort || trade.ActiveVenue.Length > 0);
            TacSimKitWords.Switch(_lots.Root, picksLot);
            if (picksLot)
            {
                _lots.Show(Lots.Select(lot => new TacSimKitChoice(lot.ToString(CultureInfo.InvariantCulture), lot.ToString(CultureInfo.InvariantCulture))).Append(new TacSimKitChoice(Max, Max)).ToList(),
                    IsMax ? Max : Lots.Contains(Lot) ? Lot.ToString(CultureInfo.InvariantCulture) : null);
                right = _lots.LayOut(right, 0f) - Gap;
            }
            bool shops = trades && trade.Shops.Count > 0;
            if (!shops) _shops.Leave();
            TacSimKitWords.Switch(_shops.Root, shops);
            if (shops)
            {
                _shops.Show(trade.Shops.Select(shop => new TacSimKitChoice(shop.Id, shop.Name, shop.KeeperName)).Prepend(new TacSimKitChoice(Whole, "Whole port")).ToList(), trade.OpenShop?.Id ?? Whole);
                right = _shops.LayOut(right, PillTop) - Gap;
            }
            if (Tools != null)
            {
                float begins = Tools(View, right);
                if (begins < right) right = begins - Gap;
            }
            _search.LayOut(new TacSimKitFieldLook
            {
                IsSearch = true, Height = TacSimKitPills.Height, Words = _typed, OnEdit = Find,
                Hint = View == TacSimTradeView.InHold ? "good" : View == TacSimTradeView.Spreads ? "good or port" : "good, seller or #id",
            }, SearchWidth);
            var at = new Vector2(right - SearchWidth, -PillTop);
            if (_search.Root.anchoredPosition != at) _search.Root.anchoredPosition = at;

            float call = _call?.Draw(View, width) ?? 0f, top = UnderRow + (call > 0f ? call + UnderCall : 0f);
            top += StandRuns(pillsEnd, at.x, width, top);
            TacSimKitWords.Switch(CallBox, call > 0f);
            TacSimPanelColumn.Stand(CallBox, 0f, UnderRow, width, call);
            TacSimPanelColumn.Stand(Into, 0f, top, width, Mathf.Max(0f, height - top));
            _views.TryGetValue(View, out var view);
            bool stays = view == _shown;
            Show(view);
            if (stays && Mathf.Abs(top - _top) > 0.5f) view?.Moved();
            _top = top;
            view?.Draw(View, new Vector2(width, Mathf.Max(0f, height - top)));
        }

        /// <summary>How much of the first line of the open view the link to the runs takes, at its right end, or 0 while it stands behind the pills.</summary>
        internal float LineTaken { get; private set; }

        /// <summary>
        /// The link to the runs from here stands behind the pills. Where the search leaves it no room it stands under the row, at the right: in the
        /// line that Spreads begins with, and in one of its own for the other views.
        /// </summary>
        /// <returns>How much lower the view stands.</returns>
        private float StandRuns(float pillsEnd, float searchAt, float width, float top)
        {
            float wide = _runs.Width, x = pillsEnd + RunsGap;
            bool isBehind = x + wide + RunsGap <= searchAt, isInLine = !isBehind && View == TacSimTradeView.Spreads;
            LineTaken = isInLine ? wide + 16f : 0f;
            // The row hangs a little over the body, and the link hangs in the row.
            if (isBehind) _runs.Stand(x, PillTop + (TacSimKitPills.Height - TacSimTextLink.Height) / 2f);
            else _runs.Stand(width - wide, top - RowTop - 1f);
            return isBehind || isInLine ? 0f : TacSimTextLink.Height + 4f;
        }

        /// <summary>What stands there, plain, a line each.</summary>
        internal string Words => string.Join("\n", new[] { _call?.Words, _shown?.Words }.Where(words => !string.IsNullOrEmpty(words)));

        // ---- Which view opens ---------------------------------------------------------------------------------

        /// <summary>
        /// The window opens. The view is the one that is asked for, and else goes by how things stand now. Afterwards nothing but the player
        /// changes it, also not a step aboard.
        /// </summary>
        /// <param name="shopId">The shop to open, or null for the whole port.</param>
        internal void Open(string shopId, TacSimTradeView? view)
        {
            // First what was picked at another port goes, and then the shop is one of this port.
            FollowPort();
            _shops.Leave();
            Refusals.Forget();
            _typed = Search = string.Empty;
            if (_hud.Trade != null) _hud.Trade.OpenShopId = view == TacSimTradeView.Spreads ? null : shopId;
            View = view ?? ViewNow();
            // The shop has picked the view, and these two do not stand by shop.
            if (_hud.Trade != null && (View == TacSimTradeView.InHold || View == TacSimTradeView.Spreads)) _hud.Trade.OpenShopId = null;
            foreach (var one in _views.Values.Distinct()) one.ToTop();
        }

        private TacSimTradeView ViewNow()
        {
            var trade = _hud.Trade;
            if (trade == null || !trade.KnowsPort) return TacSimTradeView.ForSale;
            // Aboard and at sea nothing is for sale.
            if (trade.ActiveVenue.Length == 0)
                return trade.HasNoShip || trade.HasAuthoritativeStowage && trade.CargoLots.Count == 0 ? TacSimTradeView.Spreads : TacSimTradeView.InHold;
            // Who asked for a shop that does not buy the good of the quest gets that shop.
            if (_hud.QuestOnlySellsHere && (trade.OpenShop == null || _hud.QuestSellsInOpenShop)) return TacSimTradeView.InHold;
            return trade.OpenShop is { OwnList: true } ? TacSimTradeView.Wanted : TacSimTradeView.ForSale;
        }

        /// <summary>
        /// The port whose board counts now, or nothing: the one where the player stands, and aboard the one where the ship lies at a berth. So a
        /// step ashore is no other port. A pad is none.
        /// </summary>
        private string PortNow
        {
            get
            {
                var trade = _hud.Trade;
                if (trade == null) return string.Empty;
                bool lies = trade.AtBerth && trade.BerthState != "settled";
                return TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade.ActiveVenue.Length > 0 ? trade.ActiveVenue : lies ? trade.AboardDockedPortHint : string.Empty);
            }
        }

        /// <summary>What the player picked was for the board of one port. Away from every port nothing of it changes.</summary>
        internal void FollowPort()
        {
            string port = PortNow;
            if (port.Length == 0 || port == _port) return;
            bool isOther = _port.Length > 0;
            _port = port;
            if (!isOther) return;
            Forget();
            View = ViewNow();
        }

        private void Forget()
        {
            _typed = Search = string.Empty;
            if (_hud.Trade != null) (_hud.Trade.OpenShopId, _hud.Trade.SelectedSellAll, _hud.Trade.SelectedTradeQuantity) = (null, false, 1);
            Refusals.Forget();
            _shops.Leave();
            foreach (var view in _views.Values.Distinct().ToList()) view.Reset();
        }

        /// <summary>Another character plays, or nobody.</summary>
        internal void Reset()
        {
            foreach (var field in Fields()) field.Leave();
            Forget();
            _search.Empty();
            _port = string.Empty;
            View = TacSimTradeView.ForSale;
        }

        // ---- The keys -----------------------------------------------------------------------------------------

        /// <summary>The fields of the kit that stand in this tab, also those that a view has made.</summary>
        private IEnumerable<TacSimKitField> Fields()
        {
            _body.GetComponentsInChildren(false, _fields);
            foreach (var tag in _fields) yield return tag.Field;
        }

        /// <summary>In each frame while the tab is on the screen, after the keys were heard.</summary>
        internal void Follow()
        {
            if (!_hud.Terminal.IsSeen) _shops.Leave();
            // A field is told once more after it has let go of the keys.
            bool keys = TacSimTextFields.AnyFocused;
            if (keys || _hadKeys)
                foreach (var field in Fields()) field.Follow();
            _hadKeys = keys;
        }

        /// <summary>A field that had the keys gives them back, and keeps its words.</summary>
        internal void LeavesField()
        {
            foreach (var field in Fields()) field.Leave();
        }

        /// <summary>Esc while no field has the keys: the list of the shops closes.</summary>
        internal bool LeavesList() => _shops.Leave();
    }

    /// <summary>
    /// What the server says against a trade of the terminal, so that its row can say it. The log has it too. It is the first line with the tag
    /// of an error while the trade is on its way and nothing else is: which trade such a line is about, the server does not say. So while two of
    /// them are out, no row claims it.
    /// </summary>
    internal sealed class TacSimTradeRefusals
    {
        private const string ErrorTag = "error";

        private readonly Func<TacSimTradeAndShipState> _trade;
        private readonly Action _changed;
        private string _actId, _lines, _words;
        private int _pressesThen;
        private bool _listens;
        /// <summary>The trades that went out and were not refused, from whichever window. One that the board has answered is taken out when the next one goes.</summary>
        private readonly List<string> _out = new List<string>();

        internal TacSimTradeRefusals(Func<TacSimTradeAndShipState> trade, Action changed) => (_trade, _changed) = (trade, changed);

        /// <summary>
        /// The act that was refused, by its id, and the words of the server, or null. It holds until any act is pressed, another view opens,
        /// or the board has the row no more.
        /// </summary>
        internal (string ActId, string Words)? Last => _words == null || TacSimKitDesk.Presses != _pressesThen || IsGone ? ((string, string)?)null : (_actId, _words);

        /// <summary>The words for the row of this act, or null.</summary>
        internal string Of(string actId) => Last is { } last && last.ActId == actId ? last.Words : null;

        private bool IsGone
        {
            get
            {
                // A lot of the hold can go into a bid on a page that was not read, so only a whole board tells.
                var trade = _trade();
                ulong id = TacSimTradeActs.NumberOf(_lines.Split('\n')[0]);
                return trade != null && id > 0UL && !trade.NextAfterListingId.HasValue && !trade.Listings.Exists(row => row.ListingId == id);
            }
        }

        /// <summary>A trade goes out now, sent by the act with this id.</summary>
        internal void Went(string actId, string lines)
        {
            var trade = _trade();
            _out.RemoveAll(one => trade == null || !trade.IsSent(one));
            (_actId, _lines, _words, _pressesThen, _listens) = (actId ?? string.Empty, lines, null, TacSimKitDesk.Presses, _out.Count == 0);
            _out.Add(lines);
        }

        /// <summary>A line of the client went to the server.</summary>
        internal void Sent(string line)
        {
            line = line?.Trim();
            if (_out.Exists(lines => Array.Exists(lines.Split('\n'), one => one.Trim() == line))) return;
            _listens = false;
            // The cargo window sells too, and what the server says against that is not about the next row.
            if (TacSimTradeActs.IsTrade(line)) _out.Add(line);
        }

        internal void Hear(in TacSimLogLine line)
        {
            if (!_listens || line.Source != LogSource.System || line.Topic != ErrorTag) return;
            _listens = false;
            _out.Clear();
            var trade = _trade();
            if (trade == null || !trade.IsTradeOut(_lines)) return;
            _words = line.Plain;
            _changed();
        }

        internal void Forget() => (_words, _listens) = (null, false);
    }
}
