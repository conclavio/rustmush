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
    /// The cargo window (boards 13-1 to 13-3): how full the ship is, what is aboard, what lies in the player's locker at this port, and the moves between
    /// the two. It opens everywhere, also at sea. It sells nothing and says nothing of what a good is worth: the Exchange does that, and the foot leads there.
    /// </summary>
    internal sealed class TacSimCargoWindow
    {
        /// <summary>The name in the scene, by which the stack, the room and the panel bar find it.</summary>
        internal const string Name = "InventoryManifestModal";
        internal const string AshoreId = "cargo:ashore", SellId = "cargo:sell", SuppliesId = "cargo:supplies", RefreshId = "cargo:refresh";
        /// <summary>The run of this window, unlike that of the Exchange, ends with it.</summary>
        internal const string MovesGo = "Goods are being moved. When this window closes, what has not gone out yet stays where it is.";
        private const string AshoreLine = "+ship/leave", LockerLine = "+locker/open";
        /// <summary>From the head of the body down: the bars, the bar of the hold, and the lists.</summary>
        private const float MetersTop = 17f, BarTop = 68f, ListsTop = 150f, UnderLabel = 21f, FootHigh = 72f, InFoot = 13f;
        private const float BetweenMeters = 18f, BesideLocker = 24f, HeadRow = 36f, LineRow = TacSimKitButton.InRow, Gap = 6f, SearchWide = 150f, BetweenButtons = 10f;

        private readonly TacSimHudController _hud;
        private readonly TacSimWindowFrame _frame;
        private readonly RectTransform _body, _listBox;
        /// <summary>The desk of the moves, which waits for the hold to be read again, and that of the way ashore, whose end no section tells.</summary>
        private readonly TacSimKitDesk _desk, _way;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitMeter[] _meters;
        private readonly TacSimHoldBar _bar;
        private readonly TacSimKitField _search;
        private readonly TacSimKitSegments _sorts;
        private readonly TacSimKitList _list;
        private readonly TacSimLockerCard _locker;
        private readonly TacSimKitButton _all, _refresh, _sell, _supplies, _ashore;
        private readonly PortFeedPane _work = new PortFeedPane("port.jobs", "work");
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        // `tools/tacsim-shot` and the exporter of the screens read these by name.
        private readonly GameObject _modalRoot;
        private readonly Text _titleText;
        private TacSimCargoSort _sort;
        private string _searchQuery = string.Empty, _typed = string.Empty;
        private string _openRow;
        /// <summary>The act whose lines the queue has, or had last.</summary>
        private string _runId;
        /// <summary>The hold and the locker that the amounts are for.</summary>
        private (ulong Hold, ulong Locker) _amountsFor;
        /// <summary>The amounts that the player set, by the id of the row, and how much of the good there was when one went out: what is done takes it away.</summary>
        private readonly Dictionary<string, int> _amounts = new Dictionary<string, int>(), _wentAt = new Dictionary<string, int>();
        private bool _isDrawing, _again, _ranThen;
        private float _headAt;

        internal TacSimCargoWindow(TacSimHudController hud, Transform into, Font font)
        {
            _hud = hud;
            _frame = new TacSimWindowFrame(into, Name, font, () => SetOpen(false), hud.OpenRent);
            (_modalRoot, _titleText) = (_frame.Root, _frame.TitleText);
            _frame.OnSized += Redraw;
            _body = (RectTransform)new GameObject("CargoBody", typeof(RectTransform)).transform;
            _frame.Seat(_body);
            _desk = new TacSimKitDesk(Send, () => hud.WhyNothingGoes, () => _frame.IsSeen, () => hud.Trade?.ShipView ?? PortSectionView.Loading);
            _way = new TacSimKitDesk(_ => hud.StepAshoreToTrade(), () => hud.WhyNothingGoes, () => _frame.IsSeen);
            // The desk takes an act as over with the next answer, and the run that it began goes on: each of its lines can be refused.
            Refusals = new TacSimActRefusals(id => _desk.IsOut(id) || Queue.IsInFlight && id == _runId, Redraw);
            _pen = new TacSimPagePen(_body, font);
            _meters = Enumerable.Range(0, 4).Select(_ => new TacSimKitMeter(_body, font)).ToArray();
            _bar = new TacSimHoldBar(_body, font, OpenRow);
            _search = new TacSimKitField(_body, "CargoSearch", font, () => null, _desk);
            _sorts = new TacSimKitSegments(_body, "CargoSort", font, PickSort);
            _all = new TacSimKitButton(_body, "CargoAllIn", font, _desk, LineRow, ownLine: false, listens: false);
            _listBox = TacSimBarParts.Box(_body, "CargoHoldList");
            _list = new TacSimKitList(_listBox, font, _desk, Ask, TacSimCargoRows.HoldColumns(_sort, false), TacSimKitTable.Tall);
            _list.Table.MoreColumns = TacSimCargoRows.HoldMore;
            _list.Table.MakePart = on => new TacSimMoveAmount(on, font, SetAmount);
            _locker = new TacSimLockerCard(hud, _body, font, _desk, SetAmount, Ask);
            TacSimKitButton Foot(string name, TacSimKitDesk desk = null) => new TacSimKitButton(_body, name, font, desk ?? _desk, TacSimKitButton.Wide, ownLine: false, listens: false);
            (_refresh, _sell, _supplies, _ashore) = (Foot("CargoRefresh"), Foot("CargoSell"), Foot("CargoSupplies"), Foot("CargoAshore", _way));
            _desk.OnChanged += Redraw;
            _way.OnChanged += Redraw;
        }

        /// <summary>The moves go out one after another: the server takes one act of a player at a time. It stops when the window closes.</summary>
        internal TacSimBatchCommandQueue Queue { get; } = new TacSimBatchCommandQueue();
        internal TacSimActRefusals Refusals { get; }
        internal TacSimWindowFrame Frame => _frame;
        internal bool IsOpen => _frame.IsOpen;

        // ---- For the tests ------------------------------------------------------------------------------------

        internal TacSimKitDesk Desk => _desk;
        internal TacSimKitList List => _list;
        internal TacSimLockerCard Locker => _locker;
        internal TacSimHoldBar Bar => _bar;
        internal TacSimKitField SearchField => _search;
        internal IReadOnlyList<TacSimKitMeter> Meters => _meters;
        internal TacSimKitButton AllIn => _all;
        internal string OpenedRow => _openRow;
        /// <summary>All that the player reads in the window, a line each.</summary>
        internal string Words => IsOpen ? TacSimPlanView.WordsOn(_frame.Root.transform) : string.Empty;
        /// <summary>The names of the buttons in the foot, from the left.</summary>
        internal string[] FootButtons => new[] { _refresh, _ashore, _supplies, _sell }.Where(one => one.Root.gameObject.activeSelf).Select(one => one.Says).ToArray();
        internal TacSimKitButton ButtonOf(string id) => new[] { _all, _refresh, _sell, _supplies, _ashore, _locker.All, _locker.Pay }.FirstOrDefault(one => one.Id == id && one.Root.gameObject.activeSelf)
            ?? _locker.Block.ButtonOf(id) ?? InList(_list, id) ?? InList(_locker.List, id);

        private static TacSimKitButton InList(TacSimKitList list, string id)
        {
            foreach (var row in list.Table.Standing)
                for (int i = 0; i < 2; i++)
                    if (list.Table.ButtonOf(row.Key, i) is { } button && button.Id == id) return button;
            return null;
        }

        // ---- As a window --------------------------------------------------------------------------------------

        internal void ToggleOpen() => SetOpen(!IsOpen);

        internal void SetOpen(bool open)
        {
            if (!open)
            {
                if (!IsOpen) return;
                _search.Leave();
                Queue.Stop("The window closed.");
                ForgetAmounts();
                _desk.Disarm();
                _frame.SetOpen(false);
                return;
            }
            _frame.LayOut(_hud.ScreenSize);
            _frame.SetOpen(true);
            Redraw();
            Ask();
        }

        /// <summary>Another character plays.</summary>
        internal void Reset()
        {
            Queue.Stop(null);
            SetOpen(false);
            _desk.Forget();
            _way.Forget();
            Refusals.Forget();
            (_openRow, _searchQuery, _typed, _sort) = (null, string.Empty, string.Empty, TacSimCargoSort.Name);
            _search.Empty();
            _list.ToTop();
            _locker.List.ToTop();
        }

        /// <summary>In each frame, after the keys were heard.</summary>
        internal void Follow()
        {
            if (!IsOpen) return;
            _frame.LayOut(_hud.ScreenSize);
            _search.Follow();
            // The time that is left goes on by itself, and a run ends between two answers.
            if (_ranThen != (_hud.Trade?.IsRunOut == true)) Redraw();
            else if (Time.unscaledTime >= _headAt) DrawHead();
        }

        /// <summary>In each frame: what this window asks for beside `port.trade`, and only while it needs it.</summary>
        internal void FollowFeeds(PortFeedStore feeds) => _work.Follow(NeedsReasons, feeds);

        /// <summary>A part of a good is held, or the ship is the player's own and lies here: then the jobs and the listings can say why something cannot move.</summary>
        internal bool NeedsReasons => IsOpen && _hud.Trade is { } trade &&
            (trade.IsShipDockedHere && !trade.ShipHoldCharterLocked || trade.CargoLots.Concat(trade.PortLockerItems).Any(lot => TacSimCargoMoves.Held(lot) > 0 && !TacSimTradeAndShipState.IsPartGood(lot.GoodId)));

        /// <summary>A ship lies here, and the list of the ships says whether the player may trade from its hold.</summary>
        internal bool NeedsHulls => IsOpen && _hud.Trade?.IsShipDockedHere == true;

        private void Ask()
        {
            _hud.AskForTrade();
            _hud.Trade?.RefreshLocker();
        }

        internal void Redraw()
        {
            if (_body == null)
            {
                _desk.OnChanged -= Redraw;
                _way.OnChanged -= Redraw;
                return;
            }
            if (!IsOpen || _hud.Trade == null) return;
            _again = true;
            if (_isDrawing) return;
            _isDrawing = true;
            try
            {
                for (int i = 0; i < 2 && _again; i++)
                {
                    _again = false;
                    Draw(_hud.Trade);
                }
            }
            finally
            {
                _isDrawing = false;
            }
        }

        // ---- What the player picks ----------------------------------------------------------------------------

        private void PickSort(string id)
        {
            _sort = (TacSimCargoSort)Enum.Parse(typeof(TacSimCargoSort), id);
            _list.ToTop();
            _locker.List.ToTop();
            Redraw();
        }

        private void Find(string words)
        {
            // The field keeps what was typed, with the space before the next word.
            _typed = words ?? string.Empty;
            _searchQuery = _typed.Trim();
            _list.ToTop();
            _locker.List.ToTop();
            Redraw();
        }

        private void Toggle(string key)
        {
            _openRow = _openRow == key ? null : key;
            Redraw();
        }

        private void OpenRow(string key)
        {
            _openRow = key;
            Redraw();
            _list.Show(key);
        }

        internal void SetAmount(string id, int amount)
        {
            if (_amounts.TryGetValue(id, out int set) && set == amount) return;
            _amounts[id] = amount;
            // What the server said was about the amount of before.
            Refusals.Turned(id);
            Redraw();
        }

        private void ForgetAmounts()
        {
            _amounts.Clear();
            _wentAt.Clear();
        }

        /// <summary>An amount was typed for this hold and this locker. In another port, or with another ship, the box begins with what fits. A store that is not told now is no other one.</summary>
        private void TellStores(TacSimTradeAndShipState trade)
        {
            var (hold, locker) = (trade.ShipHoldVaultId > 0UL ? trade.ShipHoldVaultId : _amountsFor.Hold, trade.PortLockerVaultId > 0UL ? trade.PortLockerVaultId : _amountsFor.Locker);
            if (_amountsFor == (hold, locker)) return;
            _amountsFor = (hold, locker);
            ForgetAmounts();
        }

        /// <summary>One that went out is over once there is another amount of the good. Then the box begins anew with what fits.</summary>
        private void SettleAmounts(TacSimTradeAndShipState trade)
        {
            foreach (string id in _wentAt.Keys.ToList())
            {
                if (UnitsOf(trade, id) == _wentAt[id]) continue;
                _wentAt.Remove(id);
                _amounts.Remove(id);
            }
        }

        private static int UnitsOf(TacSimTradeAndShipState trade, string id)
        {
            bool intoLocker = id.StartsWith(TacSimCargoRows.IdOf(string.Empty, true), StringComparison.Ordinal);
            string good = id.Substring(TacSimCargoRows.IdOf(string.Empty, intoLocker).Length);
            return TacSimTradeAndShipState.UnitsOf(intoLocker ? trade.HoldStock : trade.PortLockerItems, good, lot => lot.Quantity);
        }

        // ---- What it sends ------------------------------------------------------------------------------------

        private void Send(string lines)
        {
            string id = TacSimKitDesk.PressingAnywhere;
            Refusals.Went(id, lines);
            if (lines == LockerLine)
            {
                _hud.SendCommand(lines);
                _hud.Trade?.RefreshLocker();
                return;
            }
            var trade = _hud.Trade;
            if (trade == null || trade.IsRunOut) return;
            if (id != null && id != TacSimCargoRows.AllIn && id != TacSimCargoRows.AllOut)
            {
                string row = id.EndsWith(":all", StringComparison.Ordinal) ? id.Substring(0, id.Length - 4) : id;
                _wentAt[row] = UnitsOf(trade, row);
            }
            _runId = id;
            Queue.Enqueue(lines.Split('\n'), _hud.SendCommand, _ =>
            {
                _hud.ReadHoldAgain();
                _hud.Trade?.RefreshLocker();
                Redraw();
            });
            Redraw();
        }

        /// <summary>A line of the server. What it has against a move ends the run that the move is of.</summary>
        internal void Hear(in TacSimLogLine line)
        {
            if (!(Refusals.Hear(line) is { } id)) return;
            Queue.Stop("The server refused a move.");
            _desk.WasRead(id);
        }

        /// <summary>An act that sends something waits for the hold to be read, and for news while the last answer could not be read.</summary>
        private void Wire(TacSimAct act)
        {
            var trade = _hud.Trade;
            if (act.Id == TacSimLockerCard.OpenId) act.Reads = () => LockerView;
            // The server takes one act at a time.
            else if (trade.IsRunOut) act.Command = null;
            act.WaitForNews(trade.ShipView);
            act.WaitForNews(LockerView);
        }

        // ---- What it reads ------------------------------------------------------------------------------------

        private static readonly PortSectionView ByHand = new PortSectionView(PortSectionState.Data, JsonNode.Null);
        private PortSectionView LockerView => Queue.Feeds?.View("port.trade", "locker") ?? ByHand;

        private static IEnumerable<JsonNode> Rows(PortSectionView view) => view.Data == null ? Enumerable.Empty<JsonNode>() : view.Data["rows"].AsArray() ?? new List<JsonNode>();

        /// <summary>A haul that the player carries holds its goods in the hold.</summary>
        private bool IsForJob(string good, int held) => held > 0 && Rows(_work.View("work"))
            .Where(row => row.Str("kind") == "haul" && row.Str("stage") == "aboard" && (row["roles"].AsArray() ?? new List<JsonNode>()).Exists(role => role.AsString() == "taker") && TacSimTradeAndShipState.CanonicalCargoGoodSlug(row["haul"].Str("good", string.Empty)) == good)
            .Sum(row => row["haul"].Int("qty")) == held;

        private IEnumerable<JsonNode> OpenAsks => Rows(_hud.OwnListings).Where(row => row.Bool("is_open") && row.Str("side") == "ask");

        private bool IsListed(string good, int held) => held > 0 && OpenAsks
            .Where(row => row.Bool("is_personal") && TacSimTradeAndShipState.ResolveCanonicalVenuePortId(row.Str("venue", string.Empty)) == TacSimTradeAndShipState.ResolveCanonicalVenuePortId(_hud.Trade.ActiveVenue) && TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.Str("good", string.Empty)) == good)
            .Sum(row => row.Int("quantity")) == held;

        private bool IsForSale(TacSimTradeAndShipState trade) => trade.ShipHullId.Length > 0 && OpenAsks.Any(row => TacSimTradeAndShipState.NormalizeHullRef(row.Str("object_id", string.Empty)) == trade.ShipHullId);

        private bool? MayTrade(TacSimTradeAndShipState trade)
        {
            var row = Rows(_hud.HullsView).FirstOrDefault(one => TacSimTradeAndShipState.NormalizeHullRef(one.Str("hull_id", string.Empty)) == trade.ShipHullId);
            return row != null && row["may_trade_hold"].Kind == JsonKind.Bool ? row.Bool("may_trade_hold") : (bool?)null;
        }

        // ---- Drawing ------------------------------------------------------------------------------------------

        private void DrawHead()
        {
            var trade = _hud.Trade;
            if (trade == null) return;
            _headAt = trade.HasPassage ? Time.unscaledTime + 1f : float.MaxValue;
            bool hasShip = TacSimCargoMoves.HasShip(trade);
            string kicker = string.Join(" · ", new[] { "Cargo", hasShip ? trade.ShipHullClass : null, hasShip ? TacSimCargoMoves.WhereIs(trade, Time.unscaledTime) : trade.ActiveVenue.Length > 0 ? trade.PortHereName : null }.Where(words => !string.IsNullOrEmpty(words)));
            _frame.Show(kicker, hasShip && trade.ShipHullName.Length > 0 ? trade.ShipHullName : hasShip ? "Your ship" : "Cargo",
                trade.KnownCreditsMinor is { } minor ? TacSimKitWords.Credits(minor) : TacSimFeedWords.Unknown, trade.KnownCreditsMinor != null);
        }

        private void Draw(TacSimTradeAndShipState trade)
        {
            _ranThen = trade.IsRunOut;
            DrawHead();
            TellStores(trade);
            SettleAmounts(trade);
            float width = _frame.BodyWidth, height = _frame.BodyHeight, foot = height - FootHigh;
            _pen.Begin();
            var section = trade.HoldSection;
            // Of no ship the server sends null, and that is an answer.
            if (section.State == PortSectionState.NotHere) section = ByHand;
            bool isRead = section.State == PortSectionState.Data, atPort = trade.ActiveVenue.Length > 0;
            var stand = TacSimCargoMoves.StandOf(trade, IsForSale(trade), MayTrade(trade));
            var ask = new TacSimCargoAsk
            {
                Trade = trade, Stand = stand, Search = _searchQuery, Sort = _sort, Open = _openRow, Amounts = _amounts, IsForJob = IsForJob, IsListed = IsListed, Refused = Refusals.Of, Wire = Wire, Toggle = Toggle,
                InHand = () => _hud.OpenJobs(TacSimJobsSection.InHand), JobBoard = () => _hud.OpenJobs(TacSimJobsSection.Board), Exchange = atPort ? _hud.OpenExchangeFromCargo : (Action)null,
            };
            bool hasShip = stand != TacSimCargoStand.NoShip;
            List<HoldCargoLot> Found(IEnumerable<HoldCargoLot> lots) => TacSimCargoRows.Sorted(trade, lots, _sort).FindAll(lot => TacSimCargoRows.Matches(trade, lot, _searchQuery));
            var goods = TacSimCargoRows.Sorted(trade, trade.CargoLots, _sort);

            float y = isRead && hasShip ? DrawShip(trade, goods, width) : MetersTop;
            if (!isRead || !hasShip) HideShip();
            bool hasCard = isRead && atPort, hasList = !isRead || hasShip;
            // Else the list of the hold says it, over its rows.
            if (!hasList || isRead && !trade.HasAuthoritativeStowage) y += DrawTrouble(y, width);
            float card = !hasCard ? 0f : hasList ? TacSimLockerCard.Wide : width, left = hasList && hasCard ? width - card - BesideLocker : width;
            if (hasList) DrawHold(ask, section, isRead, goods, Found(trade.CargoLots), Found(trade.GetAllStowedItems().Where(lot => lot.IsSupply)), y, left, foot - Gap);
            else
            {
                HideHold();
                y += _pen.Text("You have no ship here.", 0f, y, width) + 12f;
                if (!atPort) _pen.Text(TacSimCargoMoves.Why(TacSimCargoStand.NoPort, trade), 0f, y, width, ink: TacSimPalette.TextMuted);
            }
            if (hasCard) _locker.Draw(ask, LockerView, Found(trade.PortLockerItems), width - card, y, card, foot - Gap - y);
            else _locker.Hide();
            DrawFoot(trade, stand, atPort, width, foot);
            _pen.End();
        }

        /// <summary>Why nothing can be sent now, and that what is here may be out of date: once, where the list of the hold does not stand to say it.</summary>
        private float DrawTrouble(float y, float width)
        {
            float high = 0f;
            foreach (string says in new[] { _desk.WhyNot, _hud.Trade.HoldSection.Trouble != null ? _hud.Trade.HoldSection.Notice : LockerView.Trouble != null ? LockerView.Notice : null })
                if (says != null) high += _pen.Line(says, TacSimKitLine.Tone.Reason, 0f, y + high, width) + 12f;
            return high;
        }

        private float DrawShip(TacSimTradeAndShipState trade, IReadOnlyList<HoldCargoLot> goods, float width)
        {
            float wide = Mathf.Floor((width - 3f * BetweenMeters) / 4f);
            void Put(int at, string name, (string Words, float? Share, string Full) gauge)
            {
                TacSimKitWords.Switch(_meters[at].Root, true);
                // The last one ends where the lists do.
                float x = at == 3 ? width - wide : at * (wide + BetweenMeters);
                _meters[at].Show(name, gauge.Words, gauge.Share, null, null, wide, gauge.Full);
                _meters[at].Root.anchoredPosition = new Vector2(x, -MetersTop);
            }
            Put(0, "Hold", TacSimCargoMoves.Gauge(trade.HoldMassKg, trade.HoldMassLimitKg, "t", trade.KnowsHoldMass));
            Put(1, "Volume", TacSimCargoMoves.Gauge(trade.HoldVolumeL, trade.HoldVolumeLimitL, "m³", trade.KnowsHoldVolume));
            Put(2, "Tank", TacSimCargoMoves.Gauge(trade.TankKg, trade.TankLimitTonnes * 1000L, "t", trade.KnowsTank));
            Put(3, "Stores", TacSimCargoMoves.Gauge(trade.StoresCrewDays, trade.StoresLimitCrewDays, "crew-days", trade.KnowsStores, counts: true));
            bool hasBar = goods.Count > 0 && trade.KnowsHoldMass;
            TacSimKitWords.Switch(_bar.Root, hasBar);
            if (!hasBar) return BarTop;
            _pen.Label("The hold, by good", 0f, BarTop);
            _bar.Draw(goods.Select(lot => new TacSimHoldBarPart(TacSimCargoRows.HoldName + TacSimCargoRows.GoodOf(lot), $"{TacSimCargoRows.NameOf(trade, lot)} {TacSimTradeWords.Amount(lot.Quantity, lot.Unit)}", lot.TotalMassKg)).ToList(),
                trade.HoldMassLimitKg, 0f, BarTop + UnderLabel, width);
            return ListsTop;
        }

        private void HideShip()
        {
            foreach (var meter in _meters) TacSimKitWords.Switch(meter.Root, false);
            TacSimKitWords.Switch(_bar.Root, false);
        }

        private void HideHold()
        {
            foreach (var part in new Component[] { _listBox, _search.Root, _sorts.Root }) TacSimKitWords.Switch(part, false);
            _all.Show(null);
        }

        private void DrawHold(TacSimCargoAsk ask, PortSectionView section, bool isRead, IReadOnlyList<HoldCargoLot> goods, IReadOnlyList<HoldCargoLot> found, IReadOnlyList<HoldCargoLot> supplies, float y, float width, float foot)
        {
            var trade = ask.Trade;
            bool isTold = trade.HasAuthoritativeStowage, hasTools = isRead && isTold;
            TacSimKitWords.Switch(_listBox, true);
            TacSimKitWords.Switch(_search.Root, hasTools);
            TacSimKitWords.Switch(_sorts.Root, hasTools);
            _all.Show(null);
            if (!isRead)
            {
                // Loading, no answer, refused: once, over the whole body.
                _list.Place(0f, y, width, foot - y);
                _list.Draw(section, (IReadOnlyList<TacSimKitTableRow>)null, string.Empty);
                return;
            }
            if (!hasTools)
            {
                y += _pen.Text($"What is in the hold of {TacSimCargoMoves.ShipName(trade)} is not known.", 0f, y, width) + Gap;
                TacSimKitWords.Switch(_listBox, false);
                return;
            }
            int count = goods.Count;
            string counted = $"{(found.Count < count ? $"{found.Count} of " : string.Empty)}{count} {(count == 1 ? "good" : "goods")}";
            _pen.Label($"In the hold · {(count == 0 ? "empty" : counted)}", 0f, y + 11f);
            _sorts.Show(new[] { new TacSimKitChoice(nameof(TacSimCargoSort.Name), "By name"), new TacSimKitChoice(nameof(TacSimCargoSort.Mass), "By mass"), new TacSimKitChoice(nameof(TacSimCargoSort.Paid), "By what was paid") }, _sort.ToString());
            float right = _sorts.LayOut(width, y) - Gap;
            _search.LayOut(new TacSimKitFieldLook { IsSearch = true, Height = TacSimKitPills.Height, Hint = "good", Words = _typed, OnEdit = Find }, SearchWide);
            _search.Root.anchoredPosition = new Vector2(right - SearchWide, -y - Mathf.Floor((HeadRow - TacSimKitPills.Height) / 2f));
            y += HeadRow + Gap;

            // One line: why nothing moves, or the button for all of it.
            bool moves = TacSimCargoMoves.Goes(ask.Stand, trade, intoLocker: true);
            string why = Queue.IsInFlight ? MovesGo : trade.IsRunOut ? "A run of trades is on its way. It goes on by itself." : TacSimCargoMoves.Why(ask.Stand, trade);
            if (why != null) y += Mathf.Max(LineRow, _pen.Line(why, TacSimKitLine.Tone.Reason, 0f, y + 6f, width) + 12f);
            else if (TacSimCargoRows.AllOf(ask, found, intoLocker: true) is { } all) y += LayAll(_all, all.Act, all.IsCut, ask, _desk, _pen, 0f, y, width);

            _list.Table.Columns = TacSimCargoRows.HoldColumns(_sort, moves);
            var rows = found.Count == 0 && supplies.Count == 0 && _searchQuery.Length > 0 ? new List<TacSimKitTableRow>() : TacSimCargoRows.OfHold(ask, found, supplies, isEmpty: count == 0 && _searchQuery.Length == 0);
            _list.Place(0f, y, width, Mathf.Max(0f, foot - y));
            _list.Draw(section, rows, _searchQuery.Length > 0 ? $"No good matches \"{_searchQuery}\"." : string.Empty, _searchQuery.Length == 0 ? null : new TacSimAct { Id = "cargo:show-all", Label = "Show all", Local = () => Find(string.Empty) });
            _armed.Look(_list, foot - y);
        }

        /// <summary>
        /// The button for all that fits, at the right end of a line of its own. Before it stands quietly that the order of the list decides, when the room ends
        /// before the list does, and under it what the second press does, why it is off, or what the server said.
        /// </summary>
        /// <returns>How high all of that is.</returns>
        internal static float LayAll(TacSimKitButton button, TacSimAct act, bool isCut, TacSimCargoAsk ask, TacSimKitDesk desk, TacSimPagePen pen, float x, float y, float width)
        {
            float wide = button.WidthFor(act);
            button.Show(act, wide);
            button.Root.anchoredPosition = new Vector2(x + width - wide, -y);
            pen.Says.Add(button.Says);
            if (isCut) pen.Text("in the order of this list", 0f, y + 7f, 0f, 12, ink: TacSimPalette.TextMuted, line: 16f, rightEnd: x + width - wide - 10f);
            float high = LineRow;
            if (button.Line.Length > 0 && button.Line != desk.WhyNot) high += Gap + pen.Line(button.Line, button.State == TacSimKitState.Armed ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Reason, x, y + high + Gap, width);
            if (ask.Refused(act.Id) is { } refused) high += Gap + pen.Line(refused, TacSimKitLine.Tone.Refused, x, y + high + Gap, width);
            return high;
        }

        private void DrawFoot(TacSimTradeAndShipState trade, TacSimCargoStand stand, bool atPort, float width, float y)
        {
            _pen.Hairline(0f, y, width);
            y += InFoot;
            float right = width;
            void Put(TacSimKitButton button, TacSimAct act)
            {
                button.Show(act);
                if (act == null) return;
                float wide = button.WidthFor(act);
                button.Show(act, wide);
                right -= wide;
                button.Root.anchoredPosition = new Vector2(right, -y);
                right -= BetweenButtons;
            }
            // Under way, on a pad and away from every port there is nothing to go to. Aboard at a berth the way ashore stands in their place.
            Put(_sell, atPort ? new TacSimAct { Id = SellId, Label = "Sell in the Exchange", Local = _hud.OpenHoldFromCargo } : null);
            Put(_supplies, atPort ? new TacSimAct { Id = SuppliesId, Label = "Fuel and stores", Local = _hud.OpenSuppliesFromCargo } : null);
            string why = _hud.NoWayAshore;
            Put(_ashore, stand != TacSimCargoStand.Aboard ? null : new TacSimAct { Id = AshoreId, Label = "Step ashore", Command = why == null ? AshoreLine : null, GoesOnce = true, Reason = why });
            var again = new TacSimAct { Id = RefreshId, Label = "Refresh", Local = _desk.WhyNot == null ? Ask : (Action)null };
            _refresh.Show(again, _refresh.WidthFor(again));
            _refresh.Root.anchoredPosition = new Vector2(0f, -y);
            if (stand == TacSimCargoStand.Aboard && why != null) _pen.Line($"{why}.", TacSimKitLine.Tone.Reason, _refresh.Root.sizeDelta.x + 16f, y + 9f, Mathf.Max(0f, right - _refresh.Root.sizeDelta.x - 32f));
        }
    }
}
