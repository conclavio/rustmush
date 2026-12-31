using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// In hold (board Exchange-hold): a row for each lot aboard with what it cost, what it brings here and who else buys it, and at the foot the
    /// sale of all of them. It always has the whole hold, whatever shop is open. What the rows say is worked out by <see cref="TacSimHoldSales"/>.
    /// </summary>
    internal sealed class TacSimHoldView : ITacSimTradeView
    {
        /// <summary>The name of a row in the scene, with the code of its good behind it, and those of the buttons of the foot and over the table.</summary>
        internal const string RowName = "HoldRow_", AllName = "HoldSellAll", CargoName = "HoldCargo", AshoreName = "HoldAshore", ShowAllName = "HoldShowAll";
        /// <summary>The number of the sale of the whole hold.</summary>
        internal const string AllId = "hold:all";
        /// <summary>How often the hold is read again while the server says that a sale has to wait. No hint tells that it can go.</summary>
        internal const float AskEverySeconds = TacSimWaitingSale.AskEverySeconds;
        private const float ReadLinksEverySeconds = 30f;

        private const float ButtonHeight = TacSimKitButton.Wide, LineAir = 8f, UnderRule = 11f, Between = 16f, NoteLine = 17f;
        private static readonly TacSimKitColumn[] Columns =
        {
            new TacSimKitColumn { Head = "In hold", Least = 200f }, new TacSimKitColumn { Head = "Aboard", Least = 84f, IsRight = true }, new TacSimKitColumn { Head = "Cost each", Least = 96f, IsRight = true },
            new TacSimKitColumn { Head = "Sells here", Least = 150f, IsRight = true }, new TacSimKitColumn { Head = "Gain", Least = 130f, IsRight = true },
            new TacSimKitColumn { Head = "Where else it sells", Least = 246f, Grows = true }, new TacSimKitColumn { Least = 160f },
        };
        private static readonly PortSectionView Read = new PortSectionView(PortSectionState.Data, TacSim.Core.JsonNode.Null);

        private readonly TacSimHudController _hud;
        private readonly RectTransform _root;
        /// <summary>The desk of the sales, which waits for the hold to be read again, and that of what only asks or shows something.</summary>
        private readonly TacSimKitDesk _desk, _tools;
        private readonly TacSimKitList _list;
        private readonly TacSimKitLine[] _over = new TacSimKitLine[3], _lines = new TacSimKitLine[4];
        private readonly TacSimKitButton _ashore, _showAll, _cargo, _all;
        private readonly Text _note;
        private readonly Image _rule;
        private readonly List<string> _says = new List<string>();
        private readonly Dictionary<string, Rect> _places = new Dictionary<string, Rect>(), _placesBefore = new Dictionary<string, Rect>();
        private List<TacSimHoldRow> _rows = new List<TacSimHoldRow>();
        private Vector2 _size;
        /// <summary>What the search was at the last draw, how the last run ended, what the sale of all said while it waited, and why nothing could be sold then.</summary>
        private string _search = string.Empty, _ended, _askedFor, _drawnStop;
        private TacSimAct _allAct;
        private bool _isShown, _isDrawing;
        private float _pressedAt, _linksAt, _allWidth;
        private readonly TacSimWaitingSale _waiting = new TacSimWaitingSale();
        private (int At, int Of, bool Waits)? _drawnRun;

        internal TacSimHoldView(TacSimHudController hud, RectTransform into, Font font)
        {
            _hud = hud;
            _root = TacSimBarParts.Box(into, "HoldView");
            bool IsOpen() => _isShown && _hud.Terminal.IsSeen;
            _desk = new TacSimKitDesk(Send, () => _hud.WhyNothingGoes, IsOpen, () => _hud.Trade?.ShipView ?? PortSectionView.Loading);
            _tools = new TacSimKitDesk(_ => _hud.StepAshoreToTrade(), () => _hud.WhyNothingGoes, IsOpen);
            for (int i = 0; i < _over.Length; i++) _over[i] = new TacSimKitLine(_root, font);
            _ashore = new TacSimKitButton(_root, AshoreName, font, _tools, TacSimKitButton.InRow, ownLine: false, listens: false);
            _showAll = new TacSimKitButton(_root, ShowAllName, font, _tools, TacSimKitButton.InRow, ownLine: false, listens: false);
            _list = new TacSimKitList(TacSimBarParts.Box(_root, "HoldList"), font, _desk, _hud.AskForTrade, Columns, TacSimKitTable.Tall);
            _rule = TacSimPanelColumn.Hairline(_root);
            _note = TacSimBarParts.Word(_root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            _note.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_note);
            for (int i = 0; i < _lines.Length; i++) _lines[i] = new TacSimKitLine(_root, font);
            _cargo = new TacSimKitButton(_root, CargoName, font, _tools, ButtonHeight, ownLine: false, listens: false);
            _all = new TacSimKitButton(_root, AllName, font, _desk, ButtonHeight, ownLine: false, listens: false);
            _all.Button.onClick.RemoveAllListeners();
            _all.Button.onClick.AddListener(PressAll);
            _desk.OnChanged += Changed;
            _tools.OnChanged += Changed;
            _root.gameObject.AddComponent<TacSimHoldFrame>().On = Follow;
            _hud.Terminal.Root.AddComponent<TacSimHoldFrame>().Gone = Closed;
            SetShown(false);
        }

        // ---- For the tests, and the old names of the HUD ----------------------------------------------------------

        /// <summary>The rows as they were worked out for the last draw, also those that the search hides.</summary>
        internal IReadOnlyList<TacSimHoldRow> Rows => _rows;
        internal TacSimKitButton SellAll => _all;
        internal TacSimKitDesk Desk => _desk;
        internal TacSimKitList List => _list;
        /// <summary>The button that sells one or all of a good, or null.</summary>
        internal TacSimKitButton ButtonOf(string good, bool all) => new[] { _list.Table.ButtonOf(RowName + good), _list.Table.ButtonOf(RowName + good, 1) }.FirstOrDefault(one => one?.Id == IdOf(good, all));

        // ---- As a view of the Exchange ----------------------------------------------------------------------------

        public void SetShown(bool on)
        {
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
        }

        public void Moved()
        {
            _desk.RowsMoved();
            _tools.RowsMoved();
        }

        public void ToTop() => _list.ToTop();

        public void Reset()
        {
            _desk.Forget();
            _tools.Forget();
            _rows = new List<TacSimHoldRow>();
            (_ended, _linksAt, _allWidth) = (null, 0f, 0f);
            _waiting.Forget();
            _list.ToTop();
        }

        public string Words => string.Join("\n", _says.Concat(new[] { _list.Shown }).Where(words => !string.IsNullOrEmpty(words)));

        private void Changed()
        {
            if (_root == null)
            {
                _desk.OnChanged -= Changed;
                _tools.OnChanged -= Changed;
                return;
            }
            bool isArmed = _all.State == TacSimKitState.Armed;
            if (_isShown && !_isDrawing && _size.x > 0f) Draw(TacSimTradeView.InHold, _size);
            if (_all.State == TacSimKitState.Armed && !isArmed) _pressedAt = Time.unscaledTime;
        }

        /// <summary>The window closed: what the last run has said is over.</summary>
        private void Closed() => _ended = null;

        /// <summary>In each frame while it is on the screen.</summary>
        internal void Follow()
        {
            var trade = _hud.Trade;
            if (trade == null || !_isShown || _size.x <= 0f || !_hud.Terminal.IsSeen) return;
            // The answer about her passages is given up when nobody reads it for a while, and then no port would be a link.
            if (Time.unscaledTime >= _linksAt)
            {
                _linksAt = Time.unscaledTime + ReadLinksEverySeconds;
                _ = trade.Passages.Ports;
            }
            // The run goes on between two answers, and a hull can be wrecked without one.
            if (_drawnRun != _hud.BatchQueue.HoldRun || _drawnStop != _hud.ShipStop) Draw(TacSimTradeView.InHold, _size);
            _waiting.Follow(_hud, _rows.Exists(row => row.Waits));
        }

        // ---- What it sends ----------------------------------------------------------------------------------------

        /// <summary>A click right behind the first one is a double click, and no second press: nobody can bring back what it sells.</summary>
        private void PressAll()
        {
            if (_desk.IsArmed(_allAct) && Time.unscaledTime - _pressedAt < TacSimKitDesk.HoldSeconds) _pressedAt = Time.unscaledTime;
            else _desk.Press(_allAct);
        }

        /// <summary>The line of a lot, or the lines of the whole hold. It is called in the press.</summary>
        private void Send(string lines)
        {
            if (TacSimKitDesk.PressingAnywhere != AllId)
            {
                if (_hud.ShipStop != null) return;
                _ended = null;
                _hud.SendTrade(lines);
                return;
            }
            // Its own end is known better than how long a press is on its way.
            _desk.WasRead(AllId);
            // What was sold cannot be brought back, so it is worked out once more. The first press may have asked for something else than what is true now.
            var act = ActOfAll(Worked(), _hud.ShipStop);
            if (act?.Command != lines || act.Names != _askedFor) return;
            _ended = null;
            _hud.SellWholeHold(lines, _rows.Where(row => row.InSellAll).ToDictionary(CommandOf, row => new TacSimBatchCommandQueue.HoldSale { Good = row.Good, Label = row.Name }), stopped =>
            {
                // One that the close of the window has stopped says so in the log alone.
                if (_hud.Terminal.IsOpen) _ended = stopped;
            });
        }

        private List<TacSimHoldRow> Worked() => _rows = TacSimHoldSales.Of(_hud.Trade, _hud.QuestJournal?.CargoOfTheQuests(), _hud.QuestJournal?.CargoToKeep());

        private static string IdOf(string good, bool all) => $"{good}:{(all ? "all" : "one")}";

        /// <summary>The server says what "all" is, and sells as much as the buyer can pay for by then.</summary>
        private static string CommandOf(TacSimHoldRow row) => TacSimTradeAndShipState.SellCommandFor(row.Bid, row.Takes, sellAll: true);

        /// <summary>The sale of the whole hold, for two lots and more, or the one that is on. Null for none.</summary>
        private TacSimAct ActOfAll(List<TacSimHoldRow> rows, string stop)
        {
            if (_hud.BatchQueue.HoldRun is { } run)
                return new TacSimAct { Id = AllId, Label = $"Sell all {run.Of} lots", OutWords = $"Selling {run.At} of {run.Of} lots...", IsOut = true };
            var sells = rows.Where(row => row.InSellAll).ToList();
            if (sells.Count < 2) return null;
            if (stop != null) return TacSimAct.Off(stop, null);
            string lines = string.Join("\n", sells.Select(CommandOf));
            return new TacSimAct
            {
                Id = AllId, Label = $"Sell all {sells.Count} lots", Asks = $"Confirm sell all ({sells.Count})", OutWords = "Selling...", Price = TacSimTradeWords.Signed(TacSimHoldSales.NetOf(sells)), IsIncome = true,
                Names = TacSimHoldSales.Deed(rows), Command = _hud.Trade.IsTradeOut(lines) ? null : lines,
            };
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------

        public void Draw(TacSimTradeView view, Vector2 size)
        {
            var trade = _hud.Trade;
            if (trade == null || _isDrawing) return;
            _isDrawing = true;
            try
            {
                DrawAll(trade, size);
            }
            finally
            {
                _isDrawing = false;
            }
        }

        private void DrawAll(TacSimTradeAndShipState trade, Vector2 size)
        {
            _size = size;
            _drawnRun = _hud.BatchQueue.HoldRun;
            _drawnStop = _hud.ShipStop;
            TacSimPanelColumn.Stand(_root, 0f, 0f, size.x, size.y);
            _says.Clear();
            _placesBefore.Clear();
            foreach (var place in _places) _placesBefore.Add(place.Key, place.Value);
            _places.Clear();

            Worked();
            string search = _hud.Exchange.Search, stop = _drawnStop;
            if (search != _search)
            {
                _search = search;
                _list.ToTop();
            }
            var section = trade.HoldSection;
            string empty = EmptyWords(trade, section);
            if (section.State == PortSectionState.NotHere) section = Read;
            bool isRead = section.State == PortSectionState.Data && empty == null;
            var found = _rows.Where(Matches).ToList();
            if (isRead && found.Count == 0) empty = $"No lot matches \"{search}\".";

            float top = DrawOver(trade, isRead, found.Count);
            float foot = DrawFoot(trade, isRead, stop);
            _list.Place(0f, top, size.x, Mathf.Max(0f, foot - top));
            _list.Draw(section, isRead ? found.Select(row => RowOf(trade, row, stop)).ToList() : new List<TacSimKitTableRow>(), empty, isRead ? ShowAllAct() : null);
            HoldWhatMoved();
        }

        private bool Matches(TacSimHoldRow row) =>
            new[] { row.Name, row.Good, row.Good.Replace('_', ' ') }.Any(words => words.IndexOf(_search, StringComparison.OrdinalIgnoreCase) >= 0);

        /// <summary>Why there are no rows, also while no search is on, or null.</summary>
        private string EmptyWords(TacSimTradeAndShipState trade, PortSectionView section)
        {
            if (section.State == PortSectionState.NotHere || section.State == PortSectionState.Data && trade.HasNoShip) return "You have no ship here.";
            if (section.State != PortSectionState.Data) return null;
            if (!trade.HasAuthoritativeStowage) return $"What is in the hold of {ShipName(trade)} is not known.";
            return _rows.Count == 0 ? "The hold is empty." : null;
        }

        private static string ShipName(TacSimTradeAndShipState trade) => trade.ShipHullName.Length > 0 ? $"the {trade.ShipHullName}" : "your ship";

        private TacSimAct ShowAllAct() => new TacSimAct { Id = "hold:show-all", Label = "Show all", Local = () => _hud.Exchange.Find(string.Empty) };

        // ---- Over the table ---------------------------------------------------------------------------------------

        /// <returns>Where the table begins.</returns>
        private float DrawOver(TacSimTradeAndShipState trade, bool isRead, int found)
        {
            float y = 0f;
            int used = 0;
            void Put(string says, TacSimKitButton button, TacSimAct act)
            {
                button?.Show(act);
                if (says == null) return;
                float wide = act == null || button == null ? 0f : button.WidthFor(act), high = TacSimKitButton.InRow;
                if (wide > 0f)
                {
                    button.Show(act, wide);
                    Place(button, _size.x - wide, y);
                    if (button.Line.Length > 0 && button.Line != _hud.WhyNothingGoes) says += $" {button.Line}";
                }
                float line = _over[used].Show(says, TacSimKitLine.Tone.Reason, _size.x - (wide > 0f ? wide + Between : 0f));
                high = Mathf.Max(wide > 0f ? high : 0f, line);
                _over[used].Root.anchoredPosition = new Vector2(0f, -y - Mathf.Floor((high - line) / 2f));
                _says.Add(wide > 0f ? $"{says} [{button.Says}]" : says);
                used++;
                y += high + LineAir;
            }

            var (where, ashore) = isRead ? WhereWords(trade) : (null, null);
            Put(where, _ashore, ashore);
            int hidden = isRead && found > 0 ? _rows.Count - found : 0;
            Put(hidden == 0 ? null : $"{hidden} {(hidden == 1 ? "lot does" : "lots do")} not match \"{_search}\".", _showAll, hidden == 0 ? null : ShowAllAct());
            // Every sale is off meanwhile, and no button says why.
            Put(!isRead || !trade.IsRunOut ? null : _drawnRun != null ? "The hold is being sold. No other sale goes out until that is over." : "A run of trades is on its way. It goes on by itself.", null, null);
            for (int i = used; i < _over.Length; i++) _over[i].Show(null, TacSimKitLine.Tone.Quiet, 0f);
            return y;
        }

        /// <summary>Why nothing of the hold is sold where the player is, and what to do about it, or null.</summary>
        private (string Says, TacSimAct Act) WhereWords(TacSimTradeAndShipState trade)
        {
            bool isAway = trade.ActiveVenue.Length == 0;
            if (isAway && !trade.AtBerth) return ("Sold only in a port.", null);
            if (isAway && !trade.IsOnPad && (trade.IsAboard || trade.AboardDockedPortHint.Length > 0))
            {
                string why = _hud.NoWayAshore;
                return ("You are aboard.", new TacSimAct { Id = "hold:ashore", Label = "Step ashore to trade", GoesOnce = true, Command = why == null ? "+ship/leave" : null, Reason = why == null ? null : $"{why}." });
            }
            if (isAway) return ("There is no market here.", null);
            if (trade.IsShipElsewhere)
                return (trade.AtBerth && trade.ShipPortName.Length > 0 ? $"The cargo lies aboard {ShipName(trade)} at {trade.ShipPortName}." : $"The cargo lies aboard {ShipName(trade)}, which is in no port now.", null);
            return trade.HasActiveVoyage ? ($"{char.ToUpperInvariant(ShipName(trade)[0])}{ShipName(trade).Substring(1)} is cleared to leave, so nothing is sold out of the hold now.", null) : (null, null);
        }

        // ---- A row ------------------------------------------------------------------------------------------------

        private TacSimKitTableRow RowOf(TacSimTradeAndShipState trade, TacSimHoldRow row, string stop)
        {
            bool sells = TacSimHoldSales.SellsNow(trade);
            string one = IdOf(row.Good, false), all = IdOf(row.Good, true), refused = _hud.Exchange.Refusals.Of(one) ?? _hud.Exchange.Refusals.Of(all);
            return new TacSimKitTableRow
            {
                Key = RowName + row.Good, IsOfQuest = row.Quest != null, Under = refused, IsRefused = refused != null, Acts = ActsOf(trade, row, stop),
                Cells = new[]
                {
                    new TacSimKitCell { Words = row.Name, IsStrong = true, Second = NotesOf(trade, row) },
                    new TacSimKitCell { Words = TacSimTradeWords.Amount(row.Aboard, row.Unit), IsFigure = true, Second = AboardNote(row) },
                    row.CostWords != null ? new TacSimKitCell { Words = row.CostWords, Ink = TacSimKitInk.Quiet }
                        : new TacSimKitCell { Words = TacSimKitWords.Credits(row.CostMinor.Value), IsFigure = true, Ink = TacSimKitInk.Second, Second = row.IsPartlyMined ? "partly mined" : null },
                    row.Bid != null ? new TacSimKitCell { Words = TacSimKitWords.Credits(row.Bid.UnitPriceMinor), IsFigure = true, Second = row.Takes < row.Free ? $"takes {TacSimTradeWords.Amount(row.Takes, row.Unit)}" : null }
                        : sells && !row.IsSealed && !row.IsSold ? new TacSimKitCell { Words = "no buyer here", Ink = TacSimKitInk.Quiet } : null,
                    !row.Sells ? null : new TacSimKitCell
                    {
                        Words = row.GainMinor is { } gain ? TacSimTradeWords.Signed(gain) : null, IsFigure = true, Ink = row.GainMinor < 0L ? TacSimKitInk.Loss : row.GainMinor > 0L ? TacSimKitInk.Gain : TacSimKitInk.Plain,
                        Second = $"you get {(row.IsAbout ? "about " : string.Empty)}{TacSimKitWords.Credits(row.NetMinor)}",
                    },
                    ElsewhereOf(trade, row, sells),
                },
            };
        }

        private static string NotesOf(TacSimTradeAndShipState trade, TacSimHoldRow row)
        {
            var notes = new List<string>(3);
            string port = row.QuestPort is { Length: > 0 } ? TacSimTradeAndShipState.FormatArrivalPortDisplayName(row.QuestPort) : null;
            string here = TacSimTradeAndShipState.VenueNamed(trade.IsShipElsewhere ? trade.ActiveVenue : trade.PlanningPort, out _);
            switch (row.Quest)
            {
                case TacSimHoldNote.SellThere: notes.Add($"for the quest: sell it at {port}"); break;
                case TacSimHoldNote.TheWorksNeedsIt: notes.Add(port == null || row.QuestPort == here ? "for the quest: for the works" : $"for the quest: for the works at {port}"); break;
                case TacSimHoldNote.SellsHere: notes.Add("the quest sells it here"); break;
            }
            // The price in the row, and the sales beside it, are those of the bid that counts, where there is one.
            if (row.PaysMore != null) notes.Add($"a person pays {TacSimKitWords.Credits(row.PaysMore.UnitPriceMinor)}, and that does not count");
            else if (row.CountsForNothing && row.QuestPort == here) notes.Add("the buyer here is a person, and that does not count");
            if (row.IsSold) notes.Add("sold, and still in the hold");
            else if (row.IsSealed) notes.Add("a sealed lot");
            else if (row.IsPart) notes.Add("sold one at a time");
            else if (row.IsFind) notes.Add("a find is sold by itself");
            return notes.Count == 0 ? null : string.Join(" · ", notes);
        }

        /// <summary>What of it cannot be sold again, and what of it is loose when that is not all.</summary>
        private static string AboardNote(TacSimHoldRow row)
        {
            var notes = new List<string>(2);
            if (row.GoingOut > 0 && !row.IsSold) notes.Add($"{TacSimTradeWords.Amount(row.GoingOut, row.Unit)} going out");
            if (!row.IsPart && row.Free > 0 && row.Free < row.Aboard - row.GoingOut) notes.Add($"{TacSimTradeWords.Amount(row.Free, row.Unit)} loose");
            return notes.Count == 0 ? null : string.Join(", ", notes);
        }

        private TacSimKitCell ElsewhereOf(TacSimTradeAndShipState trade, TacSimHoldRow row, bool sells)
        {
            if (row.Elsewhere.Count == 0)
                return new TacSimKitCell { Words = !trade.HasMarketBulletin ? "the bulletin was not read" : sells ? "no other buyer in the bulletin" : "no buyer in the bulletin", Ink = TacSimKitInk.Quiet };
            return new TacSimKitCell
            {
                Ink = TacSimKitInk.Quiet, IsStacked = true,
                Parts = row.Elsewhere.Select(one =>
                {
                    string port = one.Port, where = !one.IsWhereTheShipLies ? string.Empty : trade.IsShipElsewhere ? ", where the ship lies" : ", here";
                    return ($"{one.Name} {TacSimKitWords.Credits(one.PriceMinor)}, takes {TacSimTradeWords.Amount(one.Takes, null)}{where}", !one.IsWhereTheShipLies && _hud.CanSailTo(port) ? () => _hud.PlanTripTo(port) : (Action)null);
                }).ToList(),
            };
        }

        private TacSimAct[] ActsOf(TacSimTradeAndShipState trade, TacSimHoldRow row, string stop)
        {
            if (!row.Sells) return null;
            if (stop != null) return new[] { TacSimAct.Off(stop, null) };
            var acts = new List<TacSimAct>(2) { TacSimTradeActs.Sell(trade, row.Bid, 1, all: false, IdOf(row.Good, false)) };
            if (row.Takes > 1)
            {
                var all = TacSimTradeActs.Sell(trade, row.Bid, row.Takes, all: true, IdOf(row.Good, true));
                // "All" of a lot of which a part is sealed would say too much.
                if (row.Takes < row.Aboard - row.GoingOut) all.Label = $"Sell {TacSimTradeWords.Count(row.Takes)}";
                acts.Add(all);
            }
            // The price stands under the gain. Both buttons sell the same lot, so one press puts both on their way. While the whole hold is sold the foot says it.
            bool isOut = _drawnRun == null && acts.Exists(act => act.IsOut || _desk.IsOut(act));
            foreach (var act in acts)
            {
                // No button shows it, but the click asks whether it is still what the button read (`TacSimKitButton.AimOf`).
                (act.Total, act.Price, act.IsOut) = (act.Price, null, isOut);
                if (row.BlockedText != null) act.Command = null;
                // While the hold is sold the foot says that it waits, and that it goes on by itself.
                if (_drawnRun == null || !row.Waits) act.Reason = row.BlockedText;
            }
            return acts.ToArray();
        }

        // ---- The foot ---------------------------------------------------------------------------------------------

        /// <summary>It grows up from its lower edge, so that a line never moves the button that was pressed.</summary>
        /// <returns>Where it begins.</returns>
        private float DrawFoot(TacSimTradeAndShipState trade, bool isRead, string stop)
        {
            var act = isRead || _drawnRun != null ? ActOfAll(_rows, stop) : null;
            _allAct = act;
            var cargo = new TacSimAct { Id = "hold:cargo", Label = "Cargo and locker", Local = _hud.OpenCargoWindow };
            float y = _size.y - ButtonHeight, right = _size.x;
            if (act == null)
            {
                _all.Show(null);
                _allWidth = 0f;
            }
            else
            {
                // While it goes the button stays as wide as it was.
                _allWidth = _drawnRun != null ? Mathf.Max(_allWidth, _all.WidthFor(act)) : _all.WidthFor(act);
                _all.Show(act, _allWidth);
                Place(_all, right - _allWidth, y);
                right -= _allWidth + TacSimKitTable.Between;
            }
            float wide = _cargo.WidthFor(cargo);
            _cargo.Show(cargo, wide);
            Place(_cargo, right - wide, y);
            right -= wide + Between;

            string note = isRead ? NoteOf(trade) : null;
            float words = 0f;
            TacSimKitWords.Switch(_note, note != null);
            if (note != null)
            {
                words = NoteLine * TacSimKitWords.Lines(_note, note, right);
                TacSimPanelColumn.Stand(_note.rectTransform, 0f, _size.y - words - Mathf.Max(0f, Mathf.Floor((ButtonHeight - words) / 2f)), right, words);
                _says.Add(note);
            }
            float top = _size.y - Mathf.Max(ButtonHeight, words);

            // The deed stands next to its button, and the rest over it.
            int used = 0;
            void Over(string says, TacSimKitLine.Tone tone)
            {
                if (string.IsNullOrEmpty(says)) return;
                var line = _lines[used++];
                float across = Mathf.Min(line.WidthOf(says) + 2f, _size.x), high = line.Show(says, tone, across);
                top -= high + LineAir;
                line.Root.anchoredPosition = new Vector2(_size.x - across, -top);
                _says.Add(says);
            }
            if (act != null && _all.State == TacSimKitState.Armed)
            {
                _askedFor = act.Names;
                Over(_all.Line, TacSimKitLine.Tone.Deed);
            }
            if (_drawnRun is { } run)
            {
                Over("If this window closes, the rest stays aboard.", TacSimKitLine.Tone.Reason);
                if (run.Waits) Over("Waiting: too many sales are open. It goes on by itself.", TacSimKitLine.Tone.Reason);
            }
            else Over(_ended, TacSimKitLine.Tone.Reason);
            Over(_hud.Exchange.Refusals.Of(AllId), TacSimKitLine.Tone.Refused);
            for (int i = used; i < _lines.Length; i++) _lines[i].Show(null, TacSimKitLine.Tone.Quiet, 0f);
            _says.Add(_cargo.Says);
            if (act != null) _says.Add(_all.Says);
            TacSimPanelColumn.Stand(_rule.rectTransform, 0f, top - UnderRule, _size.x, 1f);
            return top - UnderRule;
        }

        private string NoteOf(TacSimTradeAndShipState trade)
        {
            var notes = new List<string>(2);
            if (_rows.Exists(row => row.Sells))
                notes.Add(trade.CharterSharePermille > 0 ? "Gain is what you keep after the Co-op's share, less what you paid." : "Gain is what you keep after what the port takes, less what you paid.");
            if (trade.StaysAboardText.Length > 0) notes.Add(trade.StaysAboardText);
            return notes.Count == 0 ? null : string.Join(" ", notes);
        }

        // ---- What lies under the mouse ----------------------------------------------------------------------------

        private void Place(TacSimKitButton button, float x, float y)
        {
            var to = new Vector2(x, -y);
            if (button.Root.anchoredPosition != to) button.Root.anchoredPosition = to;
            _places[button.Id] = new Rect(x, y, button.Root.sizeDelta.x, button.Root.sizeDelta.y);
        }

        /// <summary>Another button of the view lies where something else was a moment ago, so no press counts for half a second. The table does that for its own.</summary>
        private void HoldWhatMoved()
        {
            bool HasMoved(KeyValuePair<string, Rect> place) => !_placesBefore.TryGetValue(place.Key, out var before) || Mathf.Abs(before.x - place.Value.x) > 0.5f || Mathf.Abs(before.y - place.Value.y) > 0.5f;
            if (!_desk.MovesRows && !_tools.MovesRows && _places.Any(HasMoved)) Moved();
        }
    }

    /// <summary>Tells the hold of each frame in which it can be seen, and that the window has closed.</summary>
    internal sealed class TacSimHoldFrame : MonoBehaviour
    {
        internal Action On, Gone;

        private void LateUpdate() => On?.Invoke();

        internal void OnDisable() => Gone?.Invoke();
    }
}
