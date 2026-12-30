using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The facts of a quest that its page, the Journal, the tracker and a talk share.</summary>
    public sealed partial class TacSimQuestJournal
    {
        /// <summary>The side panels of the HUD, for the windows of the journal.</summary>
        internal TacSimSidePanels Panels { get; private set; } = new TacSimSidePanels();
        private Func<string> _whyNot;

        /// <summary>A side panel whose acts send their command as the buttons of the journal do.</summary>
        internal TacSimSidePanel MakePanel(Transform hud, string name, Action onClosed = null)
        {
            TacSimSidePanel panel = null;
            var desk = new TacSimKitDesk(command => OnCommandRequested?.Invoke(command), () => _whyNot?.Invoke(), () => panel != null && panel.IsOpen);
            panel = new TacSimSidePanel(hud, name, _font, Panels, desk, onClosed);
            return panel;
        }

        // ---- The steps ----------------------------------------------------------------------------------------

        /// <summary>The steps of a quest in hand, in their order.</summary>
        internal List<TacSimQuestStep> StepsOf(MushActiveQuest quest)
        {
            var steps = Steps(quest?.Checkpoints);
            var next = steps.Find(step => step.State == TacSimStepState.Open);
            if (next != null) next.State = OpenStepIsBlockedBy(quest).Length > 0 || QuestNeedsRigRecovery(quest) ? TacSimStepState.Blocked : TacSimStepState.Next;
            return steps;
        }

        /// <summary>The steps of an offer. None of them is the next one, since the player has not taken it.</summary>
        internal List<TacSimQuestStep> StepsOf(MushAvailableQuest offer) => Steps(offer?.Checkpoints);

        private static List<TacSimQuestStep> Steps(List<MushQuestCheckpoint> all) => (all ?? new List<MushQuestCheckpoint>()).Select((step, at) => new TacSimQuestStep
        {
            Number = at + 1, Id = step.Id, Title = step.Title, Instructions = step.Instructions, Count = TacSimQuestProgress.Count(step),
            State = step.Checked ? TacSimStepState.Recorded : step.LiveReady ? TacSimStepState.Ready : TacSimStepState.Open,
            Place = TacSimStepPlace.Of(step), Of = step,
        }).ToList();

        /// <summary>How far a room is, by its entry. The game sets it; without one nobody knows.</summary>
        internal Func<string, TacSimWay> WayTo = _ => TacSimWay.Unknown;

        // ---- The ship -----------------------------------------------------------------------------------------

        /// <summary>
        /// What the ship lacks for this quest: first of its goods, then of the flight. Null when the quest asks nothing of the ship.
        /// </summary>
        internal TacSimQuestReadiness? ReadinessOf(MushActiveQuest quest)
        {
            var hold = TryGetHold(quest, out _, out var goods) ? goods : (TacSimQuestReadiness?)null;
            if (hold is { IsReady: false }) return hold;
            var flight = TryGetFlight(quest, out _, out var trip) ? trip : (TacSimQuestReadiness?)null;
            return flight is { IsReady: false } ? flight : hold ?? flight;
        }

        // ---- What lanes of their own fill -----------------------------------------------------------------------

        /// <summary>Whether the card at the right of the HUD shows this quest.</summary>
        internal bool IsOnHud(string key) => !string.IsNullOrEmpty(key) && key == TrackedQuestKey && HasPinnedObjective && !_manualPinActive;

        /// <summary>Opens the page of a quest from the Journal, which that page leads back to.</summary>
        internal bool OpenQuestFromJournal(string key) => OpenQuestDialogByKey(key);
    }
}
