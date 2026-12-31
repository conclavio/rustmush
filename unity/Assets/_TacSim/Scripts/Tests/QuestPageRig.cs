using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>Presses the acts of the page of a quest as a player does, who needs a moment before each press.</summary>
    internal static class QuestPageRig
    {
        /// <summary>An eighth more than the desk waits: a tenth is no exact number, and other tests of this run look at whole minutes of the same clock.</summary>
        internal static void Later(float seconds = TacSimKitDesk.HoldSeconds + 0.125f) => Time.unscaledTime += seconds;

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
