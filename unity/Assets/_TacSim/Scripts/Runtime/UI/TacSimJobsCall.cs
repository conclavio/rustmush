using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What the quest wants of the job board itself. One kind of step does: a survey that is done and paid, whichever it is. So no survey is marked for it, and the band leads
    /// to all of them. For every other step the band says what it says over the sailing plan (<see cref="TacSimTradeCall.OnSailing"/>).
    /// </summary>
    internal static class TacSimJobsCall
    {
        /// <summary>The kind of the step, and the kind of the job.</summary>
        internal const string Step = "survey_commission", Survey = "survey";
        internal const string ShowId = "call:surveys", HandId = "call:in-hand";

        /// <returns>Null when the tracked quest has no such step open.</returns>
        internal static TacSimTradeCall Of(TacSimHudController hud, TacSimJobsState jobs, TacSimJobsSection section)
        {
            var quest = hud.QuestJournal?.GetTrackedActiveQuest();
            if (quest == null || TacSimQuestJournal.RecordsNext(quest)) return null;
            var step = quest.Checkpoints.Find(one => !one.Checked && !one.LiveReady);
            if (step?.Objective?.Kind != Step) return null;
            return new TacSimTradeCall { Case = TacSimTradeCallCase.GoesOn, Title = quest.Title, Words = step.Title, Act = ActOf(hud, jobs, section) };
        }

        /// <summary>To the surveys on the board, or to the one that the player has in hand: with that one no other can be taken. None where it stands already.</summary>
        private static TacSimAct ActOf(TacSimHudController hud, TacSimJobsState jobs, TacSimJobsSection section)
        {
            if (TacSimFeedWords.Rows(jobs.Work.Data).Exists(row => row.Str("kind") == Survey))
                return section == TacSimJobsSection.InHand ? null : new TacSimAct { Id = HandId, Label = "Show the survey in hand", Kind = TacSimKitKind.Way, Local = () => hud.OpenJobs(TacSimJobsSection.InHand) };
            return section == TacSimJobsSection.Board && jobs.Kind == Survey ? null
                : new TacSimAct { Id = ShowId, Label = "Show the surveys", Kind = TacSimKitKind.Way, Local = () => hud.OpenJobs(TacSimJobsSection.Board, Survey) };
        }
    }
}
