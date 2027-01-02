namespace TacSim.UI
{
    /// <summary>The pages of the tab Money, what they read, and the counts of its sidebar.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimMoneyState MoneyState { get; private set; }
        internal TacSimMoneyOverview MoneyOverview { get; private set; }
        internal TacSimMoneyAccounts MoneyAccounts { get; private set; }
        internal TacSimSignaturesView MoneySignatures { get; private set; }
        internal TacSimContractsView MoneyContracts { get; private set; }
        internal TacSimSignaturesView MoneyDebts { get; private set; }
        internal TacSimThingsView MoneyThings { get; private set; }
        internal TacSimVaultsView MoneyVaults { get; private set; }

        partial void PutMoney()
        {
            MoneyState = new TacSimMoneyState(this, Money);
            Money.Sides = () => TacSimMoneySections.SidesOf<TacSimMoneySection>(TacSimMoneySections.NameOf, MoneyState.Count);
            void Put(TacSimMoneySection section, TacSimMoneyPage page) => Money.Put(section.ToString(), page);
            Put(TacSimMoneySection.Overview, MoneyOverview = new TacSimMoneyOverview(this, Money, MoneyState, _uiFont));
            Put(TacSimMoneySection.Accounts, MoneyAccounts = new TacSimMoneyAccounts(this, Money, MoneyState, _uiFont));
            Put(TacSimMoneySection.Signatures, MoneySignatures = new TacSimSignaturesView(this, Money, MoneyState, _uiFont, ofDebts: false));
            Put(TacSimMoneySection.Contracts, MoneyContracts = new TacSimContractsView(this, Money, MoneyState, _uiFont));
            Put(TacSimMoneySection.Debts, MoneyDebts = new TacSimSignaturesView(this, Money, MoneyState, _uiFont, ofDebts: true));
            Put(TacSimMoneySection.Things, MoneyThings = new TacSimThingsView(this, Money, MoneyState, _uiFont));
            Put(TacSimMoneySection.Vaults, MoneyVaults = new TacSimVaultsView(this, Money, MoneyState, _uiFont));
        }

        /// <param name="id">A contract by its number, or the half of the form beside the accounts.</param>
        partial void PickOfMoney(TacSimMoneySection section, string id)
        {
            if (section == TacSimMoneySection.Contracts) MoneyContracts.Turn(id);
            else if (section == TacSimMoneySection.Accounts && (id == TacSimMoneyState.PayId || id == TacSimMoneyState.AsideId)) MoneyAccounts.Form.Turn(id);
        }
    }
}
