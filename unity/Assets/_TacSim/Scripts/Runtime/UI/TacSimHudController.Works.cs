using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The tab Works &amp; yard: its desk, and every way in.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimWorksTab Works { get; private set; }

        private void BuildWorksTab()
        {
            var body = (RectTransform)new GameObject(TacSimWorksTab.BodyName, typeof(RectTransform)).transform;
            Terminal.Seat(body);
            body.gameObject.SetActive(false);
            Works = new TacSimWorksTab(this, body, _uiFont);
            // Each part puts its pages in, from a file of its own.
            PutWorksCatalog();
            PutWorksOrders();
            PutBay();
            PutOperations();
        }

        /// <summary>The six sections with recipes.</summary>
        partial void PutWorksCatalog();
        /// <summary>The orders, the Co-op yard, the band of the quest and the strip.</summary>
        partial void PutWorksOrders();
        /// <summary>The ship bay and the core shop.</summary>
        partial void PutBay();
        /// <summary>The operations, and the posture with the captives.</summary>
        partial void PutOperations();

        /// <summary>Opens the tab, from everywhere.</summary>
        /// <param name="section">Null: that of the recipe or of the quest that waits for the works, and else the one that was open last.</param>
        /// <param name="recipe">Opens its quote too. It sends nothing.</param>
        internal void OpenWorks(TacSimWorksSection? section = null, string recipe = null)
        {
            if (Terminal == null) return;
            if (Works.Stands) Works.Turn(section, recipe);
            if (IsTradePanelOpen)
            {
                // It can lie behind the window that the press was in.
                Terminal.SetOpen(true);
                SwitchTradeTerminalTab(TradeTerminalTab.Industry);
            }
            else OpenTerminal(TradeTerminalTab.Industry);
            if (Works.Stands) return;
            EconomyPanels?.ShowWorks();
            if (section == TacSimWorksSection.CoopYard) EconomyPanels?.ShowYard();
        }
    }
}
