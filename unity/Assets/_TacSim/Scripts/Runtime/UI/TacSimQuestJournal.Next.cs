using System;
using System.Linq;
using TacSim.Net;
using TacSim.World;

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
        /// here first come before the room that the server names. Of a run whose goods are still to be bought that is the Exchange of the port
        /// where it begins, also when the player is in another one. What is left to record and to hand in to the person who is here is done here.
        /// </summary>
        internal string NextPlaceOf(MushActiveQuest quest)
        {
            if (quest == null || IsSaleSettling(quest)) return string.Empty;
            if (_shownRoomEntry.Length > 0 && !QuestNeedsRigRecovery(quest) && (quest.CanFinishNow || quest.TurnInHere && IsReadyToTurnIn(quest))) return _shownRoomEntry;
            if (!quest.ReadyToFinish && !quest.CanFinishNow)
            {
                if (LacksOre(quest)) return string.Empty;
                if (TryGetStowageObjectiveRoom(quest, out string first)) return first;
                if (!RecordsNext(quest) && NextStepOf(quest) is { } step && TacSimQuestProgress.IsBuying(step) && step.Progress.Left > 0 && ExchangeOf(step.Objective.Origin).Entry is { } exchange) return exchange;
            }
            string way = WayOf(quest);
            return way.Length > 0 ? way : quest.Checkpoints.FirstOrDefault(step => !step.Checked && !string.IsNullOrEmpty(step.RoomEntry))?.RoomEntry ?? string.Empty;
        }

        /// <summary>The next step sells ore of a landing site, and the ship has none: no room is the next place.</summary>
        private bool LacksOre(MushActiveQuest quest) => quest != null && !RecordsNext(quest) && NextStepOf(quest) is { } step && HasNoneToSell(step) && !IsMadeAtTheWorks(step);

        private static bool IsMadeAtTheWorks(MushQuestCheckpoint step) => TacSimReference.RecipesOf("works").Exists(recipe => recipe.Output == step.Objective.Commodity);

        /// <summary>The Exchange of each port. No feed names it for a run: the server names the room where the goods are sold in the end.</summary>
        private static readonly (string Port, string Entry, string Name)[] Exchanges =
        {
            ("ceres", "room.c07_exchange", "Exchange Hall"), ("stickney", "room.p08_exchange", "Materials Exchange"), ("luna", "room.l07_exchange", "Cabeus Exchange"),
            ("deimos", "room.d08_exchange", "Bond Exchange"), ("titan", "room.t07_exchange", "Company Sales Floor"),
        };

        internal static (string Port, string Entry, string Name) ExchangeOf(string port) => Array.Find(Exchanges, one => one.Port == port);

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
