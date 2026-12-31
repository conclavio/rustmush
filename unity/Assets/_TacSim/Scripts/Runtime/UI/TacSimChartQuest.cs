using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What the open quest says on the solar chart: one line, in the card of its place, and which act that place asks for. The words are those of the trade terminal.</summary>
    internal sealed class TacSimChartQuest
    {
        internal const string GoesOnHere = "The quest goes on here.";

        /// <summary>The venue word and the name of its place, or null.</summary>
        internal string Port { get; private set; }
        internal string Name { get; private set; }
        /// <summary>It wants ore mined.</summary>
        internal bool IsMining { get; private set; }
        /// <summary>A rig stands on the ground beside the ship, and the ship lifts only with it.</summary>
        internal bool NeedsRig { get; private set; }
        /// <summary>The ship lies where the quest goes on, and the player can step ashore there.</summary>
        internal bool IsArrived { get; private set; }

        private TacSimHudController _hud;
        private TacSimQuestJournal _journal;

        internal static TacSimChartQuest Of(TacSimChartState state)
        {
            var (journal, stand) = (state.Journal, TacSimChartStand.Of(state));
            var place = state.QuestPort == null ? null : state.Frame?.FindPlace(state.QuestPort);
            var quest = new TacSimChartQuest
            {
                _hud = state.Hud, _journal = journal, Port = state.QuestPort, Name = place?.Name ?? (state.QuestPort == null ? null : TacSimTradeAndShipState.FormatArrivalPortDisplayName(state.QuestPort)),
                IsMining = journal != null && journal.TryGetActiveSurfaceMiningStatus(out var mine) && !mine.MineDone,
                NeedsRig = state.IsOnPad && TacSimRecoverRig.Slot != null || journal != null && journal.IsQuestRigRecoveryRequired(journal.GetTrackedActiveQuest()),
            };
            quest.IsArrived = place != null && place.IsHere && !quest.NeedsRig && stand.Stop == null && !stand.HasPassage && !stand.IsAtNoBerth && !state.IsOnPad;
            return quest;
        }

        /// <summary>What it wants, and what is in the way of it or nothing. Both are plain text.</summary>
        internal (string Words, string Trouble) Line
        {
            get
            {
                if (_hud != null && _hud.Exchange != null && TacSimTradeCall.Of(_hud, TacSimTradeView.ForSale) is { } call)
                    return (call.Title.Length > 0 ? $"{call.Title} · {call.Words}" : call.Words, call.Trouble);
                if (IsMining && _journal.TryGetActiveSurfaceMiningStatus(out var mining) && _journal.PrepLine(mining) is { Length: > 0 } prep) return (prep, string.Empty);
                return (GoesOnHere, string.Empty);
            }
        }
    }
}
