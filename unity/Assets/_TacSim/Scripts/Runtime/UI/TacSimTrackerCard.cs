using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.UI
{
    /// <summary>What the player has to do now, as the tracker sees it.</summary>
    internal enum TacSimTrackerState
    {
        /// <summary>Somebody in this room offers a quest.</summary>
        Offer,
        InHand,
        /// <summary>All of it is done, and it has to be handed in.</summary>
        TurnIn,
        /// <summary>The rig that dug for the quest has to come back into its bay before anything else.</summary>
        RecoverRig,
        /// <summary>Between two steps of the tour: who offers the next one, and where.</summary>
        NextStep,
        /// <summary>The tour is over.</summary>
        Finished
    }

    internal enum TacSimTourTick { Open, Now, Done }

    /// <summary>A step of the quest as one row of the card.</summary>
    internal sealed class TacSimTrackerStep
    {
        /// <summary>From 1. The map of the deck has the same number.</summary>
        public int Number;
        public string Title, Count;
        public TacSimStepState State;

        /// <summary>What stands under the title. The state is a word too, so that nobody has to go by the color.</summary>
        internal string Under => string.Join(" · ", new[] { Count, State == TacSimStepState.Ready ? "Ready" : null }.Where(words => !string.IsNullOrEmpty(words)));
    }

    /// <summary>The row at the foot of the card about another quest than the one that the card is about.</summary>
    internal sealed class TacSimTrackerNote
    {
        public TacSimMark Mark;
        public string Head, Line;
        /// <summary>It is done and only has to be handed in.</summary>
        public bool IsReady;
        public TacSimAct Open;
    }

    /// <summary>
    /// All that the tracker says at one moment, without a part of the scene. All words are plain. It is made anew whenever something can
    /// have changed, and the panel draws it only when <see cref="Signature"/> is another one.
    /// </summary>
    internal sealed class TacSimTrackerCard
    {
        public TacSimTrackerState State;
        /// <summary>What Unpin puts away, such as `q:` and the key of the quest.</summary>
        public string Subject = string.Empty;

        /// <summary>The first row: "Guided tour" and "4 of 8", with a tick for each step of the tour. Without the tour there are no ticks.</summary>
        public string Head = string.Empty, Figure = string.Empty;
        public IReadOnlyList<TacSimTourTick> Ticks = Array.Empty<TacSimTourTick>();

        public string Kicker = string.Empty, Title = string.Empty;
        /// <summary>A sentence under the title, where the card has no steps.</summary>
        public string Words = string.Empty;
        public IReadOnlyList<TacSimTrackerStep> Steps = Array.Empty<TacSimTrackerStep>();

        /// <summary>What to do now, and whether the word "Next" stands before it.</summary>
        public string Next = string.Empty;
        public bool SaysNext;
        /// <summary>Where that is, where no walk leads there by a press: the name, and behind it "you are here" or another port.</summary>
        public string Place = string.Empty, PlaceNote = string.Empty;
        /// <summary>The room that a press walks to, how far it is, and the command of the walk.</summary>
        public string Room = string.Empty, Far = string.Empty, Walk = string.Empty;

        /// <summary>What the ship or the rig lacks, or does.</summary>
        public string Ship = string.Empty;
        public bool IsShipShort;

        /// <summary>The one act for this moment, and beside it the one that puts the card away.</summary>
        public TacSimAct Main, Aside;
        public TacSimTrackerNote Note;

        internal bool IsFinished => State == TacSimTrackerState.Finished;
        internal string PlaceWords => Place.Length > 0 && PlaceNote.Length > 0 ? $"{Place}{Joint}{PlaceNote}" : Place;
        /// <summary>Between the name of a room and what is said of it.</summary>
        internal string Joint => PlaceNote.Length > 0 && IsElsewhere ? ", " : " · ";
        public bool IsElsewhere;
        internal string RoomWords => Room.Length > 0 && Far.Length > 0 ? $"{Room} · {Far}" : Room;

        /// <summary>All that it says, a line each, but for its buttons.</summary>
        internal string Plain => string.Join("\n", new[] { $"{Head} {Figure}".Trim(), Kicker, Title, Words }
            .Concat(Steps.SelectMany(step => new[] { $"{(step.State == TacSimStepState.Recorded ? "✓" : step.Number.ToString())} {step.Title}", step.Under }))
            .Concat(new[] { SaysNext && Next.Length > 0 ? $"Next {Next}" : Next, PlaceWords, RoomWords, Ship, Note?.Head, Note?.Line })
            .Where(words => !string.IsNullOrEmpty(words)));

        /// <summary>The same for all that can be seen or pressed. Two cards with one signature look and act alike.</summary>
        internal string Signature => string.Join("\n", State, Subject, string.Concat(Ticks.Select(tick => (int)tick)), Plain,
            string.Join(",", Steps.Select(step => step.State)), Walk, IsShipShort, Of(Main), Of(Aside), Note?.Mark, Of(Note?.Open));

        private static string Of(TacSimAct act) => act == null ? string.Empty : $"{act.Id}|{act.Label}|{act.Kind}|{act.Command}|{act.Local != null}|{act.Reason}";
    }
}
