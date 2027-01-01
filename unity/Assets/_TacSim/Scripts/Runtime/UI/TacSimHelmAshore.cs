namespace TacSim.UI
{
    /// <summary>
    /// The quest goes on ashore, at the port where the ship lies: which one, and what for. Then the panel of the helm has a line for it, `Step ashore`
    /// in the bar has the diamond, and nothing else there is amber.
    /// </summary>
    internal sealed class TacSimHelmAshore
    {
        internal const string Restock = "Restock the ship", Clear = "Clear the hold", Buy = "Buy the cargo", Refit = "Refit the ship";

        internal string Title = string.Empty;
        /// <summary>What for, or nothing when nobody says.</summary>
        internal string What = string.Empty;

        /// <summary>Null when the quest goes on aboard, in flight or nowhere, and while nobody can step ashore.</summary>
        internal static TacSimHelmAshore Of(TacSimHudController hud)
        {
            var (journal, trade) = (hud.QuestJournal, hud.Trade);
            if (journal?.LatestPanel == null || trade == null || trade.ShipHullId.Length == 0 || !trade.IsAboard || trade.IsOnPad || !trade.AtBerth || trade.HasPassage || hud.ShipStop != null) return null;
            string port = hud.PortOfTheBoard;
            if (port.Length == 0) return null;
            var quest = journal.GetTrackedActiveQuest();
            if (journal.TryGetOriginPortRestockNeed(quest, out _, port)) return Made(Restock);
            // The way through the ship leads to the lock when the next room of the quest is in this port.
            if (!journal.TryGetActiveShipTargetCompartment(port, out string deck) || deck != "airlock") return null;
            return Made(journal.TryGetRefitHoldReadiness(trade, out var refit) ? refit.Ready ? Refit : Clear : journal.NeedsOriginPortProcurement(trade) ? Buy : journal.OnCard.Next);

            TacSimHelmAshore Made(string what) => new TacSimHelmAshore { Title = quest?.Title is { Length: > 0 } title ? title : journal.OnCard.Title, What = what };
        }
    }
}
