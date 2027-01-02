namespace TacSim.UI
{
    /// <summary>The tab Prices &amp; listings, which takes the place of the 24-week history: its desk, and every way in.</summary>
    public sealed partial class TacSimHudController
    {
        internal const string PricesBodyName = "PricesTabBody", PricesBandName = "PricesCall";
        internal TacSimDeskTab Prices { get; private set; }

        private void BuildPricesTab()
        {
            Prices = new TacSimDeskTab(this, TradeTerminalTab.History, PricesBodyName, _uiFont, TacSimMoneySections.Ids(TacSimPricesSection.Prices)) { Sides = () => TacSimMoneySections.SidesOf<TacSimPricesSection>(TacSimMoneySections.NameOf, _ => null) };
            Prices.Host.PutBand(new TacSimQuestBand(this, Prices, _uiFont, PricesBandName));
            PutPrices();
        }

        /// <summary>The pages of the tab, from a file of their own, the counts of its sidebar and the way out for several lines. Until each section has one its tab shows the older body under the older name.</summary>
        partial void PutPrices();
        /// <summary>Opens a good on the prices, or a lot in the form for an ask. It draws and sends nothing.</summary>
        partial void PickOfPrices(TacSimPricesSection section, string good, string lot);

        /// <summary>The older body stands in the tab.</summary>
        private bool IsHistoryOld => Prices == null || !Prices.Stands;

        /// <summary>Opens the tab, from everywhere.</summary>
        /// <param name="section">Null leaves the one that was open last.</param>
        internal void OpenPrices(TacSimPricesSection? section = null, string good = null, string lot = null)
        {
            if (Terminal == null) return;
            if (IsHistoryOld)
            {
                OpenTerminal(TradeTerminalTab.History);
                return;
            }
            Prices.Turn(section?.ToString());
            if (section is { } to && (good != null || lot != null)) PickOfPrices(to, good, lot);
            ShowDeskTab(TradeTerminalTab.History);
        }
    }
}
