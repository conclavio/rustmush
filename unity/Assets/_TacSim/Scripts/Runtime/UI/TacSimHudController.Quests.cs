namespace TacSim.UI
{
    /// <summary>What the quests change around their windows: the badge of the Journal in the panel bar.</summary>
    public sealed partial class TacSimHudController
    {
        private void BindTracker() => QuestJournal.PlayerId = () => _boundWs?.ActiveCharacter is { } who && !string.IsNullOrEmpty(who.Id) ? $"{who.Id} {who.Name}" : null;

        /// <summary>
        /// The word Journal in the panel bar: "?" when somebody here takes a quest that is done, "!" when a rig has to come back first, when
        /// something is offered here or the next step of the tour waits, and else how many quests are in hand.
        /// </summary>
        private void RefreshJournalBadge()
        {
            if (QuestJournal == null) return;
            int inHand = QuestJournal.ActiveQuestCount;
            bool acts = QuestJournal.TryGetTopRoomQuestAction(out _, out _, out _, out _, out _, out bool turnsIn);
            string says = acts && turnsIn ? "?"
                : QuestJournal.HasActiveStep6RigRecovery(out _) || acts || QuestJournal.TryGetNextGuidedOffer(out _) ? "!"
                : inHand > 0 ? inHand.ToString() : string.Empty;
            PanelBar.ShowQuests(says, asks: says.Length > 0);
        }
    }
}
