using System;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The trade terminal for the views in it: how it opens, what each view is, and the one way out of a trade. Each view, and the band of the
    /// quest over them, has a file of its own and comes in with one method there.
    /// </summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimTerminal Terminal { get; private set; }
        internal TacSimExchange Exchange { get; private set; }
        internal TacSimTradeAndShipState Trade => _boundTradeState;

        private void BuildExchange()
        {
            _exchangeTabBody = new GameObject("ExchangeTabBody", typeof(RectTransform));
            var body = (RectTransform)_exchangeTabBody.transform;
            Terminal.Seat(body);
            Exchange = new TacSimExchange(this, body, _uiFont);
            Exchange.OnLotPicked += LotPicked;
            PutSale();
            PutHold();
            PutSpreads();
            PutCall();
        }

        /// <summary>
        /// Opens the window on a tab. Every way in comes through here. The words in its head are its own, whoever opens it.
        /// </summary>
        /// <param name="shopId">The shop whose rows the Exchange lists, or null for the whole port.</param>
        /// <param name="view">What the Exchange shows, or null for what fits how things stand now.</param>
        /// <param name="lot">The amount that a row begins with, or 0 for what the quest needs and else the last one.</param>
        /// <param name="page">The page of the sailing plan, or null: a window that opens begins with the runs from here, and an open one keeps its page.</param>
        internal void OpenTerminal(TradeTerminalTab tab, string shopId = null, TacSimTradeView? view = null, int lot = 0, TacSimSailingPage? page = null)
        {
            if (Terminal == null) return;
            CloseDetailModal();
            if (page != null || !IsTradePanelOpen) Sailing.Turn(page ?? TacSimSailingPage.Runs);
            LayOutTerminal();
            Terminal.SetOpen(true);
            Exchange.Open(shopId, view);
            _presetPressedFor = null;
            if (lot > 0) SelectCustomTradeQuantity(lot);
            else if (tab == TradeTerminalTab.Exchange && _boundTradeState != null && TryResolveShopNeed(out var need, out _) && need.WantsBuy && need.TargetQuantity > 0)
                SelectCustomTradeQuantity(QuestQuantityHere(need));
            SwitchTradeTerminalTab(tab);
        }

        /// <summary>Whether the open quest has nothing more to buy, and sells here what is aboard.</summary>
        internal bool QuestOnlySellsHere =>
            _boundTradeState != null && TryResolveShopNeed(out var need, out _) && need.WantsSell && !need.IsBoughtFirst(_boundTradeState) && LeftToBuy(need) == 0 &&
            !need.CountsElsewhere(_boundTradeState) && !need.IsSoldElsewhere(_boundTradeState) && !TryResolveExchangeHaulDestination(need, out _) && need.Aboard(_boundTradeState) > 0;

        /// <summary>Whether the open shop is the one that buys that, also on a page that was not read yet.</summary>
        internal bool QuestSellsInOpenShop =>
            _boundTradeState?.OpenShop is { } shop && TryResolveShopNeed(out var need, out _) && _boundTradeState.RowsToFind().Any(row => row.IsWantedBid && row.Shop == shop.Id && need.MatchesListing(row, _boundTradeState));

        /// <summary>
        /// Sends a trade, or several that go out in turn, a line each. The desks of the views send with it. Nothing goes while one of them is on
        /// its way or a run is. It is called in the frame of the press, for the way out of the client holds no longer.
        /// </summary>
        internal void SendTrade(string lines)
        {
            if (_boundTradeState == null || string.IsNullOrEmpty(lines) || IsTradeOut(lines)) return;
            Exchange.Refusals.Went(TacSimKitDesk.PressingAnywhere, lines);
            string[] each = lines.Split('\n');
            if (each.Length == 1) OnCommandSubmitted?.Invoke(lines);
            else BatchQueue.Enqueue(each, line => OnCommandSubmitted?.Invoke(line), _ => OnRefreshTradeRequested?.Invoke());
            OnRefreshTradeRequested?.Invoke();
            NoteTradeSent(lines);
            RefreshTradeTerminal();
        }

        /// <summary>The word for a button while the state of the ship lets her neither sail nor sell, or null.</summary>
        internal string ShipStop => _boundSpaceStage == null ? null : _boundSpaceStage.IsHullWrecked ? "Hull wrecked" : _boundSpaceStage.IsDockingActive ? "Docking" : null;

        /// <summary>Why nobody can step ashore from the ship now, in a word for a button, or null.</summary>
        internal string NoWayAshore => !IsAshoreBlocked(out string label) ? null : label.Length > 1 ? label.Substring(0, 1).ToUpperInvariant() + label.Substring(1).ToLowerInvariant() : label;

        /// <summary>The player steps out of the ship, and the Exchange stays open.</summary>
        internal void StepAshoreToTrade()
        {
            if (!IsAshoreBlocked(out _)) OnCommandSubmitted?.Invoke("+ship/leave");
        }

        /// <summary>Whether the name of a port opens the sailing desk: a port that she cannot clear for would open it on another one.</summary>
        internal bool CanSailTo(string port) => ShipStop == null && _boundTradeState.Passages.CanClearFor(port);

        private void LayOutTerminal() => Terminal.LayOut(((RectTransform)_hudRoot.transform).rect.size);

        /// <summary>In each frame, after the keys were heard.</summary>
        private void FollowTerminal()
        {
            if (!IsTradePanelOpen) return;
            LayOutTerminal();
            Terminal.CanAsk = WhyNothingGoes == null;
            _tradeHelp.Follow();
            if (ActiveTradeTab == TradeTerminalTab.Exchange) Exchange.Follow();
            else if (ActiveTradeTab == TradeTerminalTab.Sailing) Sailing.Follow();
            else if (ActiveTradeTab == TradeTerminalTab.Industry) Works.Follow();
            else if (ActiveTradeTab == TradeTerminalTab.Money) Money.Follow();
            else if (ActiveTradeTab == TradeTerminalTab.Prices) Prices.Follow();
            else if (ActiveTradeTab == TradeTerminalTab.Jobs && !IsJobsOld) Jobs.Follow();
        }
    }
}
