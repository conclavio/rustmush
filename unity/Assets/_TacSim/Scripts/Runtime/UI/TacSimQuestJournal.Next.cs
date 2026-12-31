using System.Linq;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What the player does next for a quest, and where. It is decided here alone: the page of the quest, the tracker, the map of the deck,
    /// the trail and the quick bar go by it.
    /// </summary>
    public sealed partial class TacSimQuestJournal
    {
        /// <summary>Such a step is only met while the player is there, so the server records what comes before it first, and nothing over it.</summary>
        private static bool IsInPerson(MushQuestCheckpoint step) => step.Objective?.Kind is "contact" or "observation" or "passenger";

        /// <summary>
        /// Whether the next thing to do is to have a step recorded, by the rule of the server (`objective_to_do`): all steps are met, or the
        /// first that is not recorded is met and one that is met in person comes before the record or after it. In every other case the next open
        /// step comes first, although one is met: a single check later records all of them.
        /// </summary>
        internal static bool RecordsNext(MushActiveQuest quest)
        {
            var first = quest.Checkpoints.Find(step => !step.Checked);
            if (first == null || !first.LiveReady) return false;
            var next = NextStepOf(quest);
            return next == null || IsInPerson(first) || IsInPerson(next);
        }

        /// <summary>The next thing is a check, and it can be made where the player stands now.</summary>
        internal static bool VerifiesNow(MushActiveQuest quest) => quest.CanCheckNow && (quest.Checkpoints.Count == 0 || RecordsNext(quest));

        /// <summary>
        /// The room where a quest in hand goes on, by its entry, or empty when no room has it. Goods that have to be bought, sold or cleared
        /// here first come before the room that the server names. What is left to record and to hand in to the person who is here is done here.
        /// </summary>
        internal string NextPlaceOf(MushActiveQuest quest)
        {
            if (quest == null || IsSaleSettling(quest)) return string.Empty;
            if (_shownRoomEntry.Length > 0 && !QuestNeedsRigRecovery(quest) && (quest.CanFinishNow || quest.TurnInHere && IsReadyToTurnIn(quest))) return _shownRoomEntry;
            if (!quest.ReadyToFinish && !quest.CanFinishNow && TryGetStowageObjectiveRoom(quest, out string first)) return first;
            string way = WayOf(quest);
            return way.Length > 0 ? way : quest.Checkpoints.FirstOrDefault(step => !step.Checked && !string.IsNullOrEmpty(step.RoomEntry))?.RoomEntry ?? string.Empty;
        }

        /// <summary>The same for what the tracker is about: the tracked quest, or the next step of the tour. What its flight lacks is bought first.</summary>
        private string NextPlaceOfTracked()
        {
            var quest = GetTrackedActiveQuest();
            if (quest != null) return NextPlaceOf(quest);
            if (!TryGetNextGuidedOffer(out var next) || string.IsNullOrEmpty(next.GiverRoomEntry)) return string.Empty;
            return TryGetOriginPortRestockNeed(null, out var restock) && !string.IsNullOrEmpty(restock.RoomEntry) ? restock.RoomEntry : next.GiverRoomEntry;
        }
    }
}
