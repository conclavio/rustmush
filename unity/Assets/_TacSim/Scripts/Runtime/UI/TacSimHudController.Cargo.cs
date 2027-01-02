using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The cargo window, and its ways to the other windows.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimCargoWindow Cargo { get; private set; }

        private void BuildCargo() => Cargo = new TacSimCargoWindow(this, _hudRoot.transform, _uiFont);

        /// <summary>The size of the canvas of the HUD.</summary>
        internal Vector2 ScreenSize => ((RectTransform)_hudRoot.transform).rect.size;

        /// <summary>The debts under Money, from `Pay the rent` and from the credits in the head. Nothing is paid by this.</summary>
        internal void OpenRent() => OpenMoney(TacSimMoneySection.Debts);

        /// <summary>The job board, or the jobs that the player has taken. Both stand in one tab, whose list has both.</summary>
        internal void OpenJobsFromCargo(bool inHand) => OpenTerminal(TradeTerminalTab.Jobs);

        /// <summary>The Exchange as it opens by itself.</summary>
        internal void OpenExchangeFromCargo() => OpenTerminal(TradeTerminalTab.Exchange);

        /// <summary>The one place where the hold is sold.</summary>
        internal void OpenHoldFromCargo() => OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.InHold);

        /// <summary>What is for sale in the shop that has fuel, or in the whole port when no row names one.</summary>
        internal void OpenSuppliesFromCargo()
        {
            var fuel = _boundTradeState?.RowsToFind().FirstOrDefault(row => !row.IsWantedBid && row.Shop != null && TacSimTradeAndShipState.CanonicalCargoGoodSlug(row.GoodCode) == "propellant");
            OpenTerminal(TradeTerminalTab.Exchange, fuel?.Shop, TacSimTradeView.ForSale);
        }
    }
}
