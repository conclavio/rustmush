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
    /// The views For sale and Wanted of the Exchange: over the table what the player has to know first, the table (<see cref="TacSimSaleBoard"/>),
    /// and in the foot the rest of the board and the supplies for a picked trip. All of it is drawn in one call.
    /// </summary>
    internal sealed class TacSimSaleView : ITacSimTradeView
    {
        internal const string Name = "SaleView";
        private const string AshoreLine = "+ship/leave", LockerLine = "+locker/open";
        /// <summary>The foot from its line down, and where its buttons begin in it.</summary>
        private const float Foot = 47f, InFoot = 11f;
        private const float Side = TacSimKitTable.Side, Gap = 8f, WordLine = 17f;

        /// <summary>A sentence over the table with the act that goes with it.</summary>
        private sealed class Notice
        {
            public TacSimKitLine Line, Deed;
            public TacSimKitButton Button;
            public string Says;
        }

        private readonly TacSimHudController _hud;
        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly RectTransform _root, _shopHead, _foot;
        private readonly Text _shopName, _shopAside, _footWords;
        private readonly TacSimKitButton _wholePort, _more, _topUp;
        private readonly TacSimKitLine _pageFailed, _topUpLine, _topUpRefused;
        private readonly RectTransform _listBox;
        private readonly TacSimKitList _list;
        private readonly TacSimKitField _field;
        private readonly CanvasGroup _fieldFade;
        private readonly List<Notice> _notices = new List<Notice>();
        private readonly List<string> _words = new List<string>();
        /// <summary>Where each act beside the table lies, and lay at the last draw.</summary>
        private Dictionary<string, Vector2> _acts = new Dictionary<string, Vector2>(), _actsBefore = new Dictionary<string, Vector2>();
        private int _noticesUsed;
        private bool _isShown;
        private bool _drawn;
        /// <summary>Why nothing could be sold out of the ship at the last draw.</summary>
        private string _drawnStop;
        private (TacSimTradeView View, string Shop, string Search)? _at;
        private TacSimSaleBoard _board;
        private TacSimTradeTrip _trip;
        private readonly TacSimWaitingSale _waiting = new TacSimWaitingSale();
        private ulong? _typingFor;
        private string _typing = string.Empty;

        internal TacSimSaleView(TacSimHudController hud, RectTransform into, Font font)
        {
            _hud = hud;
            _font = font;
            _desk = new TacSimKitDesk(Send, () => hud.WhyNothingGoes, () => _isShown && hud.Terminal.IsSeen, () => Board(hud.Trade));
            _root = Box(into, Name);
            _shopHead = Box(_root, "SaleShop");
            _shopName = Word(_shopHead, 15, FontStyle.Bold, TacSimPalette.Text);
            TacSimFonts.Wear(_shopName, TacSimFace.Title);
            _shopAside = Word(_shopHead, 12, FontStyle.Normal, TacSimPalette.TextMuted);
            _wholePort = Button(_shopHead, "SaleWholePort", TacSimKitButton.InRow);

            _listBox = Box(_root, "SaleList");
            _list = new TacSimKitList(_listBox, font, _desk, hud.AskForTrade, TacSimSaleBoard.ColumnsOf(TacSimTradeView.ForSale, 1, false, true), TacSimKitTable.Tall);
            _list.Table.MakePart = on => new TacSimSaleAmount(on, font, SetAmount, Type);

            _foot = Box(_root, "SaleFoot");
            var rule = TacSimPanelColumn.Hairline(_foot);
            rule.name = "SaleFootRule";
            _pageFailed = new TacSimKitLine(_foot, font);
            _topUpLine = new TacSimKitLine(_foot, font);
            _topUpRefused = new TacSimKitLine(_foot, font);
            _footWords = Word(_foot, 13, FontStyle.Normal, TacSimPalette.TextMuted);
            _footWords.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_footWords);
            _more = Button(_foot, "SaleLoadMore", TacSimKitButton.InRow);
            _topUp = Button(_foot, "SaleTopUp", TacSimKitButton.Wide);
            _topUp.Fills = false;

            // One field for all rows. It sends nothing, so it asks for no connection. It stands in the box of the row that it is for, and is only not seen without one: Esc is told to a field
            // a frame after the engine has taken its keys away, and one that is gone by then would leave that Esc to the window.
            _field = new TacSimKitField(_root, "SaleAmountField", font, () => null, _desk);
            _fieldFade = _field.Root.gameObject.AddComponent<CanvasGroup>();
            // Enter, Esc and a press elsewhere all end it. The amount is taken already, so nothing changes under a mouse that comes down on a button.
            _field.Input.onEndEdit.AddListener(_ => HideField());
            HideField();
            _root.gameObject.AddComponent<TacSimKitListFrame>().On = Follow;
            // After the list, which draws its rows at the same time and holds the presses for that.
            _desk.OnChanged += () =>
            {
                if (_isShown && _root != null && _drawn && hud.Terminal.IsOpen) hud.DrawTerminal();
            };
        }

        private static RectTransform Box(Transform on, string name)
        {
            var box = TacSimBarParts.Box(on, name);
            box.anchorMin = box.anchorMax = box.pivot = Vector2.up;
            return box;
        }

        private Text Word(Transform on, int size, FontStyle style, Color color) => TacSimBarParts.Word(on, _font, string.Empty, size, style, TextAnchor.MiddleLeft, color);
        private TacSimKitButton Button(Transform on, string name, float high) => new TacSimKitButton(on, name, _font, _desk, high, ownLine: false, listens: false);

        /// <summary>A trade goes out in the one way that all views have. The two other lines here are none.</summary>
        private void Send(string lines)
        {
            if (lines == AshoreLine) _hud.StepAshoreToTrade();
            else if (lines == LockerLine) _hud.SendCommand(lines);
            else _hud.SendTrade(lines);
        }

        /// <summary>In each frame while it is on the screen: a hull can be wrecked without an answer that draws the window, and a sale that waits can go again.</summary>
        internal void Follow()
        {
            if (!_isShown || !_drawn) return;
            if (_drawnStop != _hud.ShipStop && _hud.Terminal.IsOpen) _hud.DrawTerminal();
            if (_hud.Terminal.IsSeen) _waiting.Follow(_hud, _board?.Waits == true);
        }

        internal TacSimKitList List => _list;
        internal TacSimKitDesk Desk => _desk;
        internal TacSimKitField Field => _field;
        /// <summary>What it shows now, or null while it has no table.</summary>
        internal TacSimSaleBoard Shown => _isShown ? _board : null;
        internal TacSimKitButton LoadMore => _more;
        internal TacSimKitButton TopUp => _topUp;
        /// <summary>The act beside the sentence over the table that has these words, or null.</summary>
        internal TacSimKitButton ActOf(string words) => _notices.Take(_noticesUsed).FirstOrDefault(one => one.Says.Contains(words))?.Button;

        public void SetShown(bool on)
        {
            if (!on) HideField();
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
            if (on) return;
            (_drawn, _board) = (false, null);
            _waiting.Forget();
            _words.Clear();
            _rowDrawn = false;
        }

        public void Moved() => _desk.RowsMoved();
        public void ToTop() => _list.ToTop();

        public void Reset()
        {
            HideField();
            _hud.ForgetSaleAmounts();
            _desk.Forget();
            _list.ToTop();
            (_drawn, _at, _board) = (false, null, null);
            _waiting.Forget();
            _words.Clear();
            _rowDrawn = false;
        }

        public string Words
        {
            get
            {
                // A row that was drawn alone since then reads otherwise now.
                for (int i = 0; _rowDrawn && i < _list.Table.Shown.Count; i++) _words[_rowsSaidAt + i] = _list.Table.Shown[i];
                _rowDrawn = false;
                return string.Join("\n", _words);
            }
        }

        /// <summary>Where the words of the rows begin, and whether one of them was drawn alone since they were written.</summary>
        private int _rowsSaidAt;
        private bool _rowDrawn;

        // ---- Drawing ------------------------------------------------------------------------------------------

        public void Draw(TacSimTradeView view, Vector2 size)
        {
            var trade = _hud.Trade;
            if (trade == null) return;
            _drawn = true;
            _drawnStop = _hud.ShipStop;
            _words.Clear();
            _rowDrawn = false;
            _noticesUsed = 0;
            (_acts, _actsBefore) = (_actsBefore, _acts);
            _acts.Clear();
            TacSimPanelColumn.Stand(_root, 0f, 0f, size.x, size.y);
            var now = (view, trade.OpenShop?.Id, _hud.Exchange.Search);
            if (_at != now) _list.ToTop();
            _at = now;

            bool trades = !trade.KnowsPort || trade.ActiveVenue.Length > 0;
            TacSimKitWords.Switch(_listBox, trades);
            if (trades) DrawBoard(trade, view, size);
            else
            {
                _board = null;
                TacSimKitWords.Switch(_shopHead, false);
                TacSimKitWords.Switch(_foot, false);
                DrawNoMarket(trade, size.x);
            }
            foreach (var one in _notices.Skip(_noticesUsed))
            {
                one.Line.Show(null, TacSimKitLine.Tone.Quiet, 0f);
                one.Deed.Show(null, TacSimKitLine.Tone.Quiet, 0f);
                one.Button.Show(null);
            }
            PutField();
            // An act that has come, or that lies elsewhere now, can be under the mouse.
            if (_acts.Any(act => !_actsBefore.TryGetValue(act.Key, out var was) || (was - act.Value).sqrMagnitude > 0.25f)) _desk.RowsMoved();
        }

        private void DrawNoMarket(TacSimTradeAndShipState trade, float width)
        {
            if (trade.AboardDockedPortHint.Length == 0 || trade.IsOnPad)
            {
                Say("There is no market here.", null, 0f, width);
                return;
            }
            string why = _hud.NoWayAshore;
            Say("You are aboard.", why == null ? new TacSimAct { Id = "sale:ashore", Label = "Step ashore to trade", Command = AshoreLine, GoesOnce = true, Reads = SomeSeconds() } : new TacSimAct { Id = "sale:ashore", Label = why }, 0f, width);
        }

        /// <summary>What is known of the board. Without a feed there is nothing that loads: what a frame has brought is what there is.</summary>
        private static PortSectionView Board(TacSimTradeAndShipState trade)
        {
            var view = trade.BoardView;
            return view.State != PortSectionState.Data && trade.BoardNotice == null ? new PortSectionView(PortSectionState.Data, JsonNode.NewArray(), JsonNode.NewObject()) : view;
        }

        /// <summary>For an act that no section tells the end of: it is on its way for some seconds after the press.</summary>
        private static Func<PortSectionView> SomeSeconds()
        {
            float? until = null;
            return () =>
            {
                until ??= Time.unscaledTime + TacSimKitDesk.SentSeconds;
                return new PortSectionView(PortSectionState.Data, old: Time.unscaledTime < until);
            };
        }

        private void DrawBoard(TacSimTradeAndShipState trade, TacSimTradeView view, Vector2 size)
        {
            bool wanted = view == TacSimTradeView.Wanted;
            var shop = trade.OpenShop;
            var state = Board(trade);
            bool isRead = state.State == PortSectionState.Data;
            var trip = _trip = isRead && !wanted ? TacSimTradeTrip.Of(_hud) : null;
            _board = isRead ? TacSimSaleBoard.Of(trade, _hud.AskOfTheSale(view, trip)) : null;

            float y = LayShop(shop, size.x);
            _wordsOver = _words.Count;
            if (isRead) y = SayWhatComesFirst(trade, wanted, shop, state, y, size.x);

            float foot = DrawFoot(trade, wanted, isRead, trip, size);
            _list.Table.Columns = TacSimSaleBoard.ColumnsOf(view, _hud.Exchange.Lot, _hud.Exchange.IsMax, shop == null && trade.Shops.Count > 0);
            _list.Place(0f, y, size.x, Mathf.Max(0f, size.y - foot - y));
            var (empty, act) = _board == null || _board.Rows.Count > 0 ? (string.Empty, null) : Empty(trade, wanted, shop);
            _list.Draw(state, _board?.Rows, empty, act);

            // What stands over the table and what stands in it, before the foot.
            int at = _wordsOver;
            if (_list.Table.Shown.Count == 0) _words.Insert(at, _list.Shown);
            else
            {
                if (state.Trouble != null) _words.Insert(at++, state.Notice);
                if (_desk.WhyNot != null) _words.Insert(at++, _desk.WhyNot);
                _words.InsertRange(_rowsSaidAt = at, _list.Table.Shown);
            }
        }

        /// <summary>How many lines of the words stand over the table.</summary>
        private int _wordsOver;

        // ---- Over the table -----------------------------------------------------------------------------------

        /// <returns>How far down what follows begins.</returns>
        private float LayShop(TacSimShop shop, float width)
        {
            TacSimKitWords.Switch(_shopHead, shop != null);
            if (shop == null) return 0f;
            string aside = TacSimSaleBoard.Keeper(shop);
            var act = new TacSimAct { Id = "sale:whole-port", Label = "Whole port", Local = () => _hud.ShowShop(null) };
            _wholePort.Show(act, _wholePort.WidthFor(act));
            float right = width - Side - _wholePort.Root.sizeDelta.x;
            Put(_wholePort, right, 0f);
            _shopName.text = shop.Name;
            float name = Mathf.Min(Mathf.Ceil(_shopName.preferredWidth), right - Side - Gap);
            TacSimPanelColumn.Stand(_shopHead, 0f, 0f, width, TacSimKitButton.InRow);
            TacSimPanelColumn.Stand(_shopName.rectTransform, Side, 0f, name, TacSimKitButton.InRow);
            float from = Side + name + Gap;
            // Beside the larger letters of the name, on one line with them.
            float left = Mathf.Max(0f, right - Gap - from);
            _shopAside.text = TacSimKitWords.Cut(aside, left, words =>
            {
                _shopAside.text = words;
                return Mathf.Ceil(_shopAside.preferredWidth);
            });
            TacSimPanelColumn.Stand(_shopAside.rectTransform, from, 1f, left, TacSimKitButton.InRow);
            _words.Add(aside.Length > 0 ? $"{shop.Name} | {aside}" : shop.Name);
            return TacSimKitButton.InRow + Gap;
        }

        private float SayWhatComesFirst(TacSimTradeAndShipState trade, bool wanted, TacSimShop shop, PortSectionView state, float y, float width)
        {
            // A further page can be the one that is out of date. The board itself says that in the table.
            if (state.Notice == null && trade.BoardNotice is { } old)
                y = Say(old, new TacSimAct { Id = "sale:again", Label = TacSimKitList.TryAgain, Local = _desk.WhyNot == null ? _hud.AskForTrade : (Action)null }, y, width);
            if (trade.IsRunOut) y = Say("A run of trades is on its way. It goes on by itself.", null, y, width);
            if (!wanted && trade.CanTakeGoodsHere == false)
                y = Say($"No ship of yours is here. Buys need a locker. {RentWords}", new TacSimAct { Id = "sale:locker", Label = "Open a locker", Command = LockerLine, GoesOnce = true, Reads = SomeSeconds() }, y, width);
            var quest = shop != null ? _hud.QuestRow(shop.Id) : null;
            if (quest != null && quest.Shop != shop.Id)
                y = Say(TacSimShops.QuestLine(trade, quest, trade.ShopNamed(quest.Shop)), new TacSimAct { Id = "sale:quest-shop", Label = "Open shop", Kind = TacSimKitKind.Way, Local = () => _hud.ShowRowOfTheQuest(quest) }, y, width);
            string search = _hud.Exchange.Search;
            if (_board.Listings.Count > 0 && _board.Hidden > 0) y = Say(TacSimSaleBoard.HiddenWords(search, _board.Hidden, wanted), ShowAll, y, width);
            else if (_board.Listings.Count == 0 && search.Length > 0 && _board.FoundInOther > 0)
                y = Say(TacSimSaleBoard.FoundWords(_board.FoundInOther, wanted), new TacSimAct { Id = "sale:other", Label = "Show", Local = () => _hud.Exchange.Pick(Other(wanted)) }, y, width);
            _wordsOver = _words.Count;
            return y;
        }

        private static TacSimTradeView Other(bool wanted) => wanted ? TacSimTradeView.ForSale : TacSimTradeView.Wanted;
        private TacSimAct ShowAll => new TacSimAct { Id = "sale:show-all", Label = "Show all", Local = () => _hud.Exchange.Find(string.Empty) };

        /// <summary>What a locker costs. The player's own time goes first.</summary>
        private static string RentWords
        {
            get
            {
                string rent = TacSimKitWords.Credits(TacSimReference.Constant("locker_minor_per_t_day")), when = TacSimIcRate.Now == 24.0 ? "each hour (each game day)" : "each game day";
                return $"An empty one costs nothing. What lies in it costs {rent} a started tonne {when}.";
            }
        }

        /// <summary>A sentence with its act at the right, and under them what the second press does or why the act is off.</summary>
        private float Say(string says, TacSimAct act, float y, float width)
        {
            if (_noticesUsed == _notices.Count)
                _notices.Add(new Notice { Line = new TacSimKitLine(_root, _font), Deed = new TacSimKitLine(_root, _font), Button = Button(_root, $"SaleNotice_{_noticesUsed}", TacSimKitButton.InRow) });
            var notice = _notices[_noticesUsed++];
            notice.Says = says;
            float right = width - Side;
            if (act != null)
            {
                notice.Button.Show(act, notice.Button.WidthFor(act));
                right -= notice.Button.Root.sizeDelta.x;
            }
            else notice.Button.Show(null);
            float line = notice.Line.Show(says, TacSimKitLine.Tone.Reason, Mathf.Max(0f, right - Side - (act != null ? 12f : 0f)));
            float high = act != null ? Mathf.Max(line, TacSimKitButton.InRow) : line;
            notice.Line.Root.anchoredPosition = new Vector2(Side, -y - Mathf.Floor((high - line) / 2f));
            if (act != null) Put(notice.Button, right, y + Mathf.Floor((high - TacSimKitButton.InRow) / 2f));
            string under = act != null && notice.Button.Line != _desk.WhyNot ? notice.Button.Line : string.Empty;
            float deed = notice.Deed.Show(under, notice.Button.State == TacSimKitState.Armed ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Reason, width - 2f * Side);
            notice.Deed.Root.anchoredPosition = new Vector2(Side, -y - high - 4f);
            _words.Add(string.Join(" | ", new[] { says, notice.Button.Says, under }.Where(words => !string.IsNullOrEmpty(words))));
            _wordsOver = _words.Count;
            return y + high + (deed > 0f ? deed + 4f : 0f) + Gap;
        }

        /// <summary>Puts an act beside the table in its place, and notes where that is.</summary>
        private void Put(TacSimKitButton button, float x, float y, float over = 0f)
        {
            var to = new Vector2(x, -y);
            if (button.Root.anchoredPosition != to) button.Root.anchoredPosition = to;
            if (button.Id != null) _acts[button.Id] = new Vector2(x, y + over);
        }

        // ---- In place of the rows, and under them -------------------------------------------------------------

        /// <summary>Why there is no row. While there are pages to come, nobody knows yet that there is nothing.</summary>
        private (string Words, TacSimAct Act) Empty(TacSimTradeAndShipState trade, bool wanted, TacSimShop shop)
        {
            bool isWhole = !trade.NextAfterListingId.HasValue;
            if (_hud.Exchange.Search.Length > 0) return (isWhole ? "No listings match the current search." : "None of the rows that are read so far match the current search.", ShowAll);
            if (!isWhole)
                return (trade.FurtherPageNotice != null ? "The rest of the board was not read." : trade.IsReadingOn ? Reading : "None of the rows that are read so far stand here.", null);
            if (_board.InOther > 0)
                return (wanted ? "Nobody buys anything here now. What can be bought stands under For sale." : "Nothing is for sale here. What is bought here stands under Wanted.",
                    new TacSimAct { Id = "sale:other", Label = wanted ? "Show For sale" : "Show Wanted", Local = () => _hud.Exchange.Pick(Other(wanted)) });
            return (shop != null ? "This shop sells and buys nothing now." : wanted ? "Nobody buys anything here now." : "Nothing is for sale.", null);
        }

        private const string Reading = "Reading the rest of the board...";

        /// <returns>The height of the foot, and 0 without one.</returns>
        private float DrawFoot(TacSimTradeAndShipState trade, bool wanted, bool isRead, TacSimTradeTrip trip, Vector2 size)
        {
            bool more = isRead && trade.NextAfterListingId.HasValue, reads = more && trade.IsReadingOn && trade.FurtherPageNotice == null;
            var words = new List<string>(2);
            if (reads)
            {
                // Over an empty table these words stand in it.
                if (_board.Rows.Count > 0) words.Add(Reading);
            }
            else if (more) words.Add($"{TacSimTradeWords.Count(trade.Listings.Count)} {(trade.Listings.Count == 1 ? "row of this board is" : "rows of this board are")} read. More can be loaded.");
            if (isRead && _board.HasShares) words.Add("The figure on Sell is about what you get: what the port and the Co-op take is off it.");
            if (isRead && _board.Listings.Count > 0)
                words.Add(trade.HasMarketBulletin ? "What other ports pay is from the bulletin of the day." : "The bulletin was not read, so no row says what other ports pay.");
            var topUp = isRead ? trip?.TopUp : null;
            // What the server said against the supplies stands here until the next press, also when nothing of them can be bought any more.
            string refused = isRead && !wanted ? _hud.Exchange.Refusals.Of(TacSimTradeTrip.ActId) : null;
            bool any = more && !reads || words.Count > 0 || topUp != null && topUp.Offered || refused != null;
            TacSimKitWords.Switch(_foot, any);
            if (!any)
            {
                _more.Show(null);
                _topUp.Show(null);
                return 0f;
            }

            float width = size.x, right = width;
            _topUp.Show(topUp);
            if (topUp != null && topUp.Offered)
            {
                _topUp.Show(topUp, _topUp.WidthFor(topUp));
                right -= _topUp.Root.sizeDelta.x + 12f;
            }
            // What the second press does, and what the server said of a page, grow up over the row, so that the buttons stay.
            string deed = _topUp.Line != _desk.WhyNot ? _topUp.Line : string.Empty;
            float line = _topUpLine.Show(deed, _topUp.State == TacSimKitState.Armed ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Reason, Mathf.Min(_topUpLine.WidthOf(deed) + 2f, width - 2f * Side));
            float failed = _pageFailed.Show(more && !reads ? trade.FurtherPageNotice : null, TacSimKitLine.Tone.Refused, width - 2f * Side);
            float no = _topUpRefused.Show(refused, TacSimKitLine.Tone.Refused, Mathf.Min(_topUpRefused.WidthOf(refused ?? string.Empty) + 2f, width - 2f * Side));
            float over = (line > 0f ? line + Gap : 0f) + (failed > 0f ? failed + Gap : 0f) + (no > 0f ? no + Gap : 0f), high = Foot + over;
            TacSimPanelColumn.Stand(_foot, 0f, size.y - high, width, high);
            TacSimPanelColumn.Stand((RectTransform)_foot.GetChild(0), 0f, 0f, width, 1f);
            _pageFailed.Root.anchoredPosition = new Vector2(0f, -InFoot);
            float under = InFoot + (failed > 0f ? failed + Gap : 0f);
            _topUpRefused.Root.anchoredPosition = new Vector2(width - _topUpRefused.Root.sizeDelta.x, -under);
            _topUpLine.Root.anchoredPosition = new Vector2(width - _topUpLine.Root.sizeDelta.x, -under - (no > 0f ? no + Gap : 0f));
            float row = over + InFoot, left = 0f;
            if (topUp != null && topUp.Offered) Put(_topUp, right + 12f, row, size.y - high);
            // It can wait where it is while the page is read, and asks for the page that the board ends with now.
            ulong after = trade.NextAfterListingId ?? 0UL;
            _more.Show(more && !reads ? new TacSimAct { Id = "sale:more", Label = "Load more", Local = _desk.WhyNot == null ? () => _hud.AskForMoreOfTheBoard(after) : (Action)null } : null);
            if (more && !reads)
            {
                _more.LayOut(_more.PreferredWidth);
                Put(_more, 0f, row + Mathf.Floor((TacSimKitButton.Wide - TacSimKitButton.InRow) / 2f), size.y - high);
                left = _more.Root.sizeDelta.x + 12f;
            }
            string says = string.Join(" ", words);
            float wide = Mathf.Max(0f, right - left), lines = WordLine * TacSimKitWords.Lines(_footWords, says, wide);
            TacSimPanelColumn.Stand(_footWords.rectTransform, left, row + Mathf.Floor((TacSimKitButton.Wide - lines) / 2f), wide, lines);
            foreach (string one in new[] { more && !reads ? trade.FurtherPageNotice : null, _more.Says, says, refused, _topUp.Says, deed })
                if (!string.IsNullOrEmpty(one)) _words.Add(one);
            return high + Gap;
        }

        // ---- The amounts --------------------------------------------------------------------------------------

        /// <summary>The player sets the amount of a row. It holds until a lot is picked, or another port.</summary>
        internal void SetAmount(ulong id, int amount)
        {
            if (_typingFor == id) HideField();
            _hud.KeepSaleAmount(id, amount);
            DrawAmount(id);
        }

        /// <summary>
        /// The row reads another amount now. Nothing else does, so it alone is drawn. When it needs another place, such as one whose deed has gone with
        /// the amount, all of it is.
        /// </summary>
        private void DrawAmount(ulong id)
        {
            var row = _isShown && _drawn ? _board?.Renew(_hud.Trade, _hud.AskOfTheSale(_hud.Exchange.View, _trip), id) : null;
            if (row == null || !_list.DrawRow(row))
            {
                _hud.DrawTerminal();
                return;
            }
            _rowDrawn = true;
            PutField();
        }

        /// <summary>A press on the number of a row: the field stands there, empty, with the number for a hint.</summary>
        internal void Type(ulong id)
        {
            if (!(PartOf(id) is { IsShown: true })) return;
            _typingFor = id;
            _typing = string.Empty;
            PutField();
            _field.Focus();
        }

        private TacSimSaleAmount PartOf(ulong id) => _list.Table.PartOf(TacSimSaleBoard.RowName + id.ToString(CultureInfo.InvariantCulture)) as TacSimSaleAmount;

        private void PutField()
        {
            if (!(_typingFor is { } id)) return;
            var part = _board != null ? PartOf(id) : null;
            if (part == null || !part.IsShown)
            {
                HideField();
                return;
            }
            if (_field.Root.parent != part.Root)
            {
                _field.Root.SetParent(part.Root, false);
                _field.Root.anchoredPosition = Vector2.zero;
            }
            _field.LayOut(new TacSimKitFieldLook { Height = TacSimSaleAmount.High, Submit = string.Empty, Most = 7, Hint = part.Says, Words = _typing, OnEdit = Typed }, part.Width);
            (_fieldFade.alpha, _fieldFade.blocksRaycasts) = (1f, true);
        }

        /// <summary>
        /// The words are another amount with each key, and the button beside them reads it at once: a press on it ends the typing, and takes what stands
        /// there. While they are no amount the last one holds.
        /// </summary>
        private void Typed(string words)
        {
            _typing = words;
            if (!(_typingFor is { } id)) return;
            string digits = words.Replace(",", string.Empty).Replace(" ", string.Empty);
            var row = _hud.Trade?.Listings.Find(one => one.ListingId == id);
            if (row == null || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int amount) || amount <= 0) return;
            // More than there can be is the most: at a later draw it would grow by itself.
            _hud.KeepSaleAmount(id, Math.Min(amount, TacSimTradeActs.Most(_hud.Trade, row)));
            DrawAmount(id);
        }

        private void HideField()
        {
            bool had = _typingFor != null;
            _typingFor = null;
            _field.Input.SetTextWithoutNotify(string.Empty);
            (_fieldFade.alpha, _fieldFade.blocksRaycasts) = (0f, false);
            if (had && _field.Input.isFocused) _field.Leave();
        }
    }
}
