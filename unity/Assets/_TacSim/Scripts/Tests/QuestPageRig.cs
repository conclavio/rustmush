using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>Presses the acts of the page of a quest as a player does, who needs a moment before each press.</summary>
    internal static class QuestPageRig
    {
        internal static void Later(float seconds = TacSimKitDesk.HoldSeconds + 0.1f) => Time.unscaledTime += seconds;

        /// <summary>The first act of the foot.</summary>
        internal static bool PressPrimary(this TacSimQuestJournal journal)
        {
            Later();
            return journal.TriggerPrimaryDialogAction();
        }

        /// <summary>Decline, or abandon. The first press only waits.</summary>
        internal static bool PressEnd(this TacSimQuestJournal journal)
        {
            Later();
            return journal.AbandonDialogQuest();
        }
    }
}
