using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The hold as a view of the Exchange: what it needs of the rest of the client, and the one way out for the sale of all of it.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimHoldView HoldView { get; private set; }

        private void PutHold()
        {
            HoldView = new TacSimHoldView(this, Exchange.Into, _uiFont);
            Exchange.Put(HoldView, TacSimTradeView.InHold);
        }

        /// <summary>Opens the cargo window over the terminal, which stays open behind it.</summary>
        internal void OpenCargoWindow() => InventoryModal?.SetOpen(true);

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

    /// <summary>
    /// Reads the hold again every few seconds while the server says of a sale that a view shows that it has to wait: no hint tells that it can go.
    /// </summary>
    internal sealed class TacSimWaitingSale
    {
        internal const float AskEverySeconds = 5f;
        private float _askAt;

        /// <summary>In each frame in which the player sees the view.</summary>
        internal void Follow(TacSimHudController hud, bool waits)
        {
            // The sale of the whole hold asks for itself.
            if (!waits || hud.WhyNothingGoes != null || hud.BatchQueue.HoldRun != null)
            {
                Forget();
                return;
            }
            if (Time.unscaledTime < _askAt) return;
            if (_askAt > 0f) hud.ReadHoldAgain();
            _askAt = Time.unscaledTime + AskEverySeconds;
        }

        internal void Forget() => _askAt = 0f;
    }
}
