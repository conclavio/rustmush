using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// Your orders (board 9a-2): a row for each open order with its state, the words of the server, and what can be done with it, and under one that is
    /// short a low row for each missing good. The finished ones stand behind a button. What the rows say is worked out by <see cref="TacSimWorksOrders"/>.
    /// </summary>
    internal sealed class TacSimWorksOrdersView : ITacSimDeskPage
    {
        /// <summary>The name of a row in the scene, with the number of its order behind it, and for a good its code behind that.</summary>
        internal const string RowName = "Order_", GoodName = "OrderGood_", FinishedKey = "FinishedOrders", AllName = "OrdersAll", FinishedName = "OrdersFinished";
        internal const string RunIsOut = "A run of several acts is on its way. Nothing else goes out until it is over.", FinishedId = "orders:finished";
        private const float AskLapsedEverySeconds = 5f, UnderList = 10f;
        /// <summary>As wide as the pill of a state needs, and as what is delivered of a good, so that what follows them stands on one line.</summary>
        private const float BesideState = 134f;
        private static readonly TacSimKitColumn[] Columns =
        {
            new TacSimKitColumn { Head = "Order, newest first", Least = 238f }, new TacSimKitColumn { Head = "State", Least = BesideState }, new TacSimKitColumn { Grows = true }, new TacSimKitColumn(),
        };
        private static readonly TacSimKitColumn[] OfGoods =
        {
            new TacSimKitColumn { Least = 16f, Air = 0f }, new TacSimKitColumn { Least = 222f }, new TacSimKitColumn { Least = BesideState }, new TacSimKitColumn { Grows = true }, new TacSimKitColumn(),
        };

        private readonly TacSimHudController _hud;
        private readonly TacSimWorksOrders _orders;
        private readonly RectTransform _root, _listBox;
        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private readonly TacSimKitButton _all, _finished;
        private readonly TacSimKitLine _says;
        private bool _showsFinished, _countsDown, _isCollecting;
        private string _ended, _foot;
        private float _nextDraw, _lapsedAskAt;

        internal TacSimWorksOrdersView(TacSimHudController hud, TacSimWorksOrders orders, Font font)
        {
            (_hud, _orders) = (hud, orders);
            var works = hud.Works;
            _root = TacSimKitChoices.Root(works.Host.Into, "WorksOrders");
            _listBox = TacSimBarParts.Box(_root, "OrdersList");
            _list = new TacSimKitList(_listBox, font, works.Acts, works.State.AskAgain, Columns, TacSimKitTable.Tall);
            _list.Table.MoreColumns = new IReadOnlyList<TacSimKitColumn>[] { OfGoods };
            _finished = new TacSimKitButton(_root, FinishedName, font, works.Acts, TacSimKitButton.InRow, ownLine: false, listens: false) { Fills = true };
            _says = new TacSimKitLine(_root, font);
            // It stands in the line of the title, which the frame draws. It is the first child, so that a list that opens still lies over everything.
            _all = new TacSimKitButton(works.Body, AllName, font, works.Acts, TacSimKitButton.InRow, ownLine: false, listens: false);
            _all.Root.SetSiblingIndex(0);
            SetShown(false);
        }

        internal TacSimKitList List => _list;
        internal TacSimKitButton CollectAll => _all;
        internal TacSimKitButton Finished => _finished;

        private TacSimWorksState State => _hud.Works.State;

        public string Title => TacSimWorksTab.NameOf(TacSimWorksSection.Orders);

        public string Line
        {
            get
            {
                var frame = State.Orders.Frame;
                if (State.Orders.Data == null || !(TacSimBayDesk.Number(frame, "max_open_contracts") is { } most)) return null;
                return TacSimBayDesk.Number(frame, "open_contract_count") is { } open ? $"{open} of {most} that may be open, over all ports and sections" : $"{most} may be open, over all ports and sections. How many are is unknown.";
            }
        }

        public void SetShown(bool on)
        {
            TacSimKitWords.Switch(_root, on);
            TacSimKitWords.Switch(_all.Root, on);
        }

        public bool Leaves() => false;
        public void Ask() { }

        public void Reset()
        {
            (_showsFinished, _isCollecting, _ended) = (false, false, null);
            _orders.Forget();
            _list.ToTop();
        }

        public string Words => string.Join("\n", new[] { _all.Says, _list.Shown, _finished.Says, _foot }.Where(words => !string.IsNullOrEmpty(words)));

        /// <summary>In each frame while it is on the screen: what counts down is drawn each second, and an offer that has lapsed is asked for again.</summary>
        public void Follow()
        {
            if (Time.unscaledTime < _nextDraw) return;
            _nextDraw = Time.unscaledTime + 1f;
            if (_orders.HasLapsed && Time.unscaledTime >= _lapsedAskAt)
            {
                _lapsedAskAt = Time.unscaledTime + AskLapsedEverySeconds;
                State.AskAgain();
            }
            if (_countsDown || _isCollecting) _hud.Works.Draw();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            TacSimPanelColumn.Stand(_root, 0f, 0f, size.x, size.y);
            if (!_hud.BatchQueue.IsInFlight) _isCollecting = false;
            var view = State.Orders;
            var open = _orders.Open;
            _countsDown = open.Exists(order => order.CountsDown);

            var all = ActOfAll(open);
            float wide = all == null ? 0f : _all.WidthFor(all);
            _all.Show(all, wide);
            _all.Root.anchoredPosition = new Vector2(TacSimDeskHost.ContentLeft + size.x - wide, 0f);

            var finished = view.Data == null ? new List<TacSimWorksOrder>() : _orders.Finished;
            float foot = DrawFoot(finished.Count > 0, size);
            float high = Mathf.Max(0f, size.y - foot - (foot > 0f ? UnderList : 0f));
            _list.Place(0f, 0f, size.x, high);
            var rows = view.Data == null ? new List<TacSimKitTableRow>() : RowsOf(view, open, _showsFinished ? finished : null);
            _list.Draw(view, view.Data != null && view.Data["rows"].AsArray() == null ? null : rows, "You have no open order.");
            _armed.Look(_list, high);
        }

        /// <summary>The button for the finished orders, and beside it what the last run said, or why nothing goes out. It stands while the list scrolls.</summary>
        private float DrawFoot(bool hasFinished, Vector2 size)
        {
            TacSimAct Act(bool hides) => new TacSimAct { Id = FinishedId, Label = hides ? "Hide finished orders" : "Show finished orders", Local = TurnFinished };
            float wide = hasFinished ? Mathf.Max(_finished.WidthFor(Act(true)), _finished.WidthFor(Act(false))) : 0f, left = hasFinished ? wide + 16f : 0f;
            _finished.Show(hasFinished ? Act(_showsFinished) : null, wide);
            _foot = _hud.Trade?.IsRunOut == true && !_isCollecting ? RunIsOut : _ended;
            float says = _says.Show(_foot, TacSimKitLine.Tone.Reason, size.x - left), high = Mathf.Max(hasFinished ? TacSimKitButton.InRow : 0f, says);
            _finished.Root.anchoredPosition = new Vector2(0f, high - size.y);
            _says.Root.anchoredPosition = new Vector2(left, high - size.y - Mathf.Floor((high - says) / 2f));
            return high;
        }

        private void TurnFinished()
        {
            _showsFinished = !_showsFinished;
            _hud.Works.Draw();
            if (_showsFinished) _list.Show(FinishedKey);
        }

        private static List<TacSimKitTableRow> RowsOf(PortSectionView view, List<TacSimWorksOrder> open, List<TacSimWorksOrder> finished)
        {
            string most = TacSimBayDesk.Number(view.Frame, "max_open_contracts") is { } all ? $"your {all}" : "yours";
            var rows = new List<TacSimKitTableRow>();
            bool isDark = TacSimBayDesk.Is(view.Data, "record_unreadable", true);
            if (isDark) rows.Add(new TacSimKitTableRow { Key = "OrdersDark", Says = "A record cannot be read, so there can be more." });
            if (open.Count == 0 && (isDark || finished != null)) rows.Add(new TacSimKitTableRow { Key = "OrdersNone", Says = "You have no open order." });
            foreach (var group in open.GroupBy(order => order.IsMine ? null : WhoseOf(order)).OrderBy(group => group.Key == null ? 0 : 1))
            {
                int count = group.Count();
                bool isOrganization = group.First().Row["beneficiary"].Str("kind") == "organization";
                rows.Add(new TacSimKitTableRow
                {
                    Key = $"OrdersOf_{group.Key}", Group = group.Key ?? "Yours",
                    Aside = group.Key == null ? $"{count} open" : $"{(isOrganization ? "an organization you act for" : "orders of somebody else")} · {count} open, not counted in {most}",
                });
                foreach (var order in group) rows.AddRange(RowsOf(order));
            }
            if (finished == null) return rows;
            rows.Add(new TacSimKitTableRow { Key = FinishedKey, Group = "Finished", Aside = "newest first" });
            rows.AddRange(finished.Take(TacSimWorksOrders.FinishedShown).Select(order => RowOf(order)));
            if (finished.Count > TacSimWorksOrders.FinishedShown) rows.Add(new TacSimKitTableRow { Key = "FinishedMore", Says = $"{finished.Count - TacSimWorksOrders.FinishedShown} more not shown." });
            return rows;
        }

        private static string WhoseOf(TacSimWorksOrder order) => TacSimBayDesk.Said(order.Row["beneficiary"], "name", "Somebody else");

        /// <summary>The row of an order, and under it one for each good that it lacks.</summary>
        internal static IEnumerable<TacSimKitTableRow> RowsOf(TacSimWorksOrder order) => new[] { RowOf(order) }.Concat(order.Lacks.Select(lack => new TacSimKitTableRow
        {
            Key = $"{GoodName}{order.Id}_{lack.Good}", Set = 1, FromTop = true, Under = lack.Refused, IsRefused = lack.Refused != null, Acts = lack.Buy == null ? null : new[] { lack.Buy },
            Cells = new[]
            {
                null, new TacSimKitCell { Words = lack.Label }, new TacSimKitCell { Words = lack.Delivered, Second = lack.Brings },
                lack.Offer == null ? null : new TacSimKitCell { Words = lack.Offer, Second = lack.Held },
            },
        }));

        private static TacSimKitTableRow RowOf(TacSimWorksOrder order) => new TacSimKitTableRow
        {
            Key = RowName + order.Id, IsOfQuest = order.IsOfQuest, FromTop = true, Under = order.Refused, IsRefused = order.Refused != null, Acts = order.Acts.ToArray(),
            Cells = new[]
            {
                new TacSimKitCell { Words = order.Name, IsStrong = true, Second = $"{order.Details}\n{order.Fee}{(order.IsOfQuest ? " · for the quest" : null)}" },
                new TacSimKitCell { Tag = (order.State.Word, order.State.Tone), TagIsFirst = true },
                new TacSimKitCell { Words = order.Phase, Second = order.Notes.Count == 0 ? null : string.Join("\n", order.Notes) },
            },
        };

        // ---- All that is ready ------------------------------------------------------------------------------------------

        /// <summary>From two ready orders up. Each goes out by itself, and the next one when the works shows that the last is over.</summary>
        private TacSimAct ActOfAll(List<TacSimWorksOrder> open)
        {
            if (_isCollecting) return new TacSimAct { Id = TacSimWorksOrders.AllId, Label = "Collecting...", OutWords = "Collecting...", IsOut = true };
            var ready = _orders.Ready(open);
            if (ready.Count < 2) return null;
            var act = new TacSimAct { Id = TacSimWorksOrders.AllId, Label = $"Collect all {ready.Count}", OutWords = "Collecting..." };
            if (_hud.Trade?.IsRunOut != true) act.Local = () => Collect(ready);
            return act;
        }

        private void Collect(List<TacSimWorksOrder> ready)
        {
            if (_hud.WhyNothingGoes != null || _hud.Trade?.IsRunOut == true) return;
            _ended = null;
            _isCollecting = true;
            var idOf = ready.ToDictionary(TacSimWorksOrders.CommandOf, order => TacSimWorksOrders.IdOf(order.Id, "collect"));
            _hud.BatchQueue.Enqueue(idOf.Keys.ToList(), line =>
            {
                // What the works said late about this order is over with the next press on it, and this is one.
                State.Pressed(idOf[line], line);
                _hud.SendCommand(line);
            }, stopped =>
            {
                _isCollecting = false;
                if (_hud.Terminal.IsOpen) _ended = stopped;
                State.Went();
                _hud.Works.Draw();
            });
            _hud.Works.Draw();
        }
    }
}
