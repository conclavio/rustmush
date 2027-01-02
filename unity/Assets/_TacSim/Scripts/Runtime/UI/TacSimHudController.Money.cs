namespace TacSim.UI
{
    /// <summary>The tab Money: its desk, and every way in.</summary>
    public sealed partial class TacSimHudController
    {
        internal const string MoneyBodyName = "MoneyTabBody", MoneyBandName = "MoneyCall";
        internal TacSimDeskTab Money { get; private set; }

        private void BuildMoneyTab()
        {
            Money = new TacSimDeskTab(this, TradeTerminalTab.Money, MoneyBodyName, _uiFont, TacSimMoneySections.Ids(TacSimMoneySection.Overview)) { Sides = () => TacSimMoneySections.SidesOf<TacSimMoneySection>(TacSimMoneySections.NameOf, _ => null) };
            Money.Host.PutBand(new TacSimQuestBand(this, Money, _uiFont, MoneyBandName));
            PutMoney();
        }

        /// <summary>The pages of the tab, from a file of their own, and the counts of its sidebar (<see cref="TacSimDeskTab.Sides"/>). Until each section has one the older desk stays.</summary>
        partial void PutMoney();
        /// <summary>Opens one thing in a section, such as a contract by its number. It draws nothing.</summary>
        partial void PickOfMoney(TacSimMoneySection section, string id);

        /// <summary>Opens the tab, from everywhere.</summary>
        /// <param name="section">Null leaves the one that was open last.</param>
        /// <param name="id">What is opened in the section, or null.</param>
        internal void OpenMoney(TacSimMoneySection? section = TacSimMoneySection.Overview, string id = null)
        {
            if (Terminal == null) return;
            if (!Money.Stands)
            {
                // The older tab has the debts among its cards, and the rest behind a button.
                OpenTerminal(TradeTerminalTab.History);
                return;
            }
            Money.Turn(section?.ToString());
            if (section is { } to && id != null) PickOfMoney(to, id);
            ShowDeskTab(TradeTerminalTab.Money);
        }

        /// <summary>Opens the window on this tab, or brings the window to the front: it can lie behind the one that the press was in.</summary>
        private void ShowDeskTab(TradeTerminalTab tab)
        {
            if (!IsTradePanelOpen)
            {
                OpenTerminal(tab);
                return;
            }
            Terminal.SetOpen(true);
            SwitchTradeTerminalTab(tab);
        }
    }
}
