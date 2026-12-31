using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>The hold as a view of the Exchange: what it needs of the rest of the client, and the one way out for the sale of all of it.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimHoldView HoldView { get; private set; }

        partial void PutHold()
        {
            HoldView = new TacSimHoldView(this, Exchange.Into, _uiFont);
            Exchange.Put(HoldView, TacSimTradeView.InHold);
        }

        /// <summary>What the quests of the player want of the goods aboard. Here is where the player trades, and with the ship at another port that is not where she lies.</summary>
        internal Dictionary<string, (TacSimHoldNote Note, string Port)> CargoOfTheQuests() => QuestJournal == null || _boundTradeState == null
            ? new Dictionary<string, (TacSimHoldNote Note, string Port)>()
            : QuestJournal.CargoOfTheQuests(_boundTradeState.IsShipElsewhere ? _boundTradeState.ActiveVenue : _boundTradeState.PlanningPort);

        /// <summary>The word for a button that sells, while the state of the ship lets nothing out of her hold, or null.</summary>
        internal string WhyNoSaleNow => _boundSpaceStage == null ? null : _boundSpaceStage.IsHullWrecked ? "Hull wrecked" : _boundSpaceStage.IsDockingActive ? "Docking" : null;

        /// <summary>Why nobody steps ashore from the ship now, as a sentence, or null.</summary>
        internal string WhyNoWayAshore => IsAshoreBlocked(out string label) && label.Length > 0 ? $"{label.Substring(0, 1)}{label.Substring(1).ToLowerInvariant()}." : null;

        /// <summary>The player steps out of the ship, and the Exchange stays open.</summary>
        internal void StepAshoreToTrade()
        {
            if (!IsAshoreBlocked(out _)) OnCommandSubmitted?.Invoke("+ship/leave");
        }

        internal bool CanSailTo(string port) => !IsSailingPlanBlocked(out _) && _boundTradeState.Passages.CanClearFor(port);

        /// <summary>The player goes on about a trip to a buyer: its port on the sailing desk.</summary>
        internal void SailToSell(string port) => PlotCorridorPortFromExchange(port);

        /// <summary>Opens the cargo window over the terminal, which stays open behind it.</summary>
        internal void OpenCargoWindow() => InventoryModal?.SetOpen(true);

        internal void ReadTradeAgain() => OnRefreshTradeRequested?.Invoke();

        /// <summary>Asks for the ship alone, with what is in her hold.</summary>
        internal void ReadHoldAgain() => BatchQueue.Feeds?.Refresh("port.trade", "ship");

        /// <summary>
        /// Sells several lots of the hold in turn. Each goes when the hold shows that the one before it is sold (<see cref="TacSimBatchCommandQueue"/>).
        /// It is called in the frame of the second press, and sends nothing while one of them or a run is on its way.
        /// </summary>
        /// <param name="lines">A sale on each line.</param>
        /// <param name="sales">Which good each of them sells.</param>
        /// <param name="over">Hears how it went, or null when there is nothing to say.</param>
        internal void SellWholeHold(string lines, IReadOnlyDictionary<string, TacSimBatchCommandQueue.HoldSale> sales, Action<string> over)
        {
            if (_boundTradeState == null || IsTradeOut(lines)) return;
            Exchange.Refusals.Went(TacSimKitDesk.PressingAnywhere, lines);
            BatchQueue.Enqueue(lines.Split('\n'), line => OnCommandSubmitted?.Invoke(line), stopped =>
            {
                over(stopped);
                OnRefreshTradeRequested?.Invoke();
            }, sales);
            NoteTradeSent(lines);
            RefreshTradeTerminal();
        }

        // ---- The old names, for the tests ----

        public bool IsExchangeSellAllVisible => HoldView.SellAll.Says.Length > 0;
        public bool IsExchangeSellAllInteractable => IsExchangeSellAllVisible && HoldView.SellAll.Button.interactable;
        public bool IsExchangeSellAllArmed => HoldView.SellAll.State == TacSimKitState.Armed;
        public string ExchangeSellAllButtonLabelSnapshot => HoldView.SellAll.Says;
        /// <summary>Presses the button of the foot. True when it waits now, or the sale has begun.</summary>
        public bool TriggerExchangeSellAllForTests()
        {
            if (!IsExchangeSellAllInteractable) return false;
            var before = HoldView.SellAll.State;
            HoldView.SellAll.Button.onClick.Invoke();
            return HoldView.SellAll.State != before;
        }

        /// <summary>The goods of the rows with how much of each is aboard.</summary>
        public string VendorHoldSummarySnapshot => HoldView.Rows.Count == 0 ? "EMPTY" : string.Join(", ", HoldView.Rows.Select(row => $"{row.Good}={row.Aboard}"));
        public int VisibleVendorHoldRowCount => HoldView.List.Table.Shown.Count;
    }
}
