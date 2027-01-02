using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    internal enum TacSimJournalKind
    {
        /// <summary>A quest in hand.</summary>
        Quest,
        /// <summary>The next step of the guided tour, which a person elsewhere has.</summary>
        NextStep,
        Plan,
        Charter,
        Offer,
        /// <summary>A quest that is done, or a ship that is bought out.</summary>
        Done,
        /// <summary>All of the guided tour is done.</summary>
        TourDone
    }

    /// <summary>How the kicker of a row is meant. Its words say the same.</summary>
    internal enum TacSimJournalTone { Quest, Plain, Ready, Trouble }

    /// <summary>A row of the Journal. All its words are plain text, and none of them is cut.</summary>
    internal sealed class TacSimJournalRow
    {
        public TacSimJournalKind Kind;
        /// <summary>What it is about, such as the key of the quest. A row keeps its place in the scene while this stays.</summary>
        public string Key;
        /// <summary>The words over the rows of one place, or null for a list without groups.</summary>
        public string Group;
        public string Kicker, Title, Line;
        /// <summary>The end of the line, less bright: where it is.</summary>
        public string Where;
        /// <summary>A line of its own under that: what the player got for it.</summary>
        public string Reward;
        public TacSimJournalTone Tone;
        public TacSimMark Mark;
        public bool IsDone, IsOnHud;
        /// <summary>The bar: a part for each step, and which of them are done. Null without one.</summary>
        public IReadOnlyList<bool> Parts;
        /// <summary>The bar is time that is left, and no work that is done.</summary>
        public bool IsTime;
        /// <summary>Beside the bar, such as "1 of 4 recorded".</summary>
        public string Figure;
        /// <summary>A press on the row, or null for one that is only read.</summary>
        public TacSimAct Open;
        /// <summary>A small button at its right end in place of that, or null.</summary>
        public TacSimAct Act;
    }

    /// <summary>Where something is to be done, from where the player stands.</summary>
    internal readonly struct TacSimJournalPlace
    {
        internal enum Kind { Here, Elsewhere, Away }

        internal readonly Kind Is;
        /// <summary>The port that it is in, or empty: this one for <see cref="Kind.Elsewhere"/>, and another one for <see cref="Kind.Away"/>.</summary>
        internal readonly string Port;
        /// <summary>`Exchange Hall, here`, `Co-op Chandlery, 1 room away`, `anywhere`, or empty.</summary>
        internal readonly string Words;

        internal TacSimJournalPlace(Kind kind, string port, string words)
        {
            Is = kind;
            Port = port ?? string.Empty;
            Words = words ?? string.Empty;
        }

        /// <param name="room">The name of the room, or empty.</param>
        /// <param name="ownPort">The port of the room, for one that is in this port and to which nobody knows the way on foot.</param>
        internal static TacSimJournalPlace Of(string room, TacSimWay way, string ownPort)
        {
            room ??= string.Empty;
            string And(string more) => room.Length > 0 ? $"{room}, {more}" : more;
            if (way.IsHere) return new TacSimJournalPlace(Kind.Here, ownPort, And("here"));
            if (way.OtherPort.Length > 0) return new TacSimJournalPlace(Kind.Away, way.OtherPort, And(way.OtherPort));
            return new TacSimJournalPlace(Kind.Elsewhere, ownPort, way.Rooms is int rooms ? And($"{TacSimQuestJournal.RoomsAway(rooms)} away") : room);
        }
    }

    /// <summary>A quest in hand, as much as its row needs.</summary>
    internal sealed class TacSimJournalQuest
    {
        public string Key, Title, Category, NextStep, TurnInName;
        public bool IsReady, IsOnHud;
        /// <summary>The rig has to come back first: what the hold still lacks, in plain words. Else null.</summary>
        public string RigFirst;
        public IReadOnlyList<TacSimStepState> Steps = Array.Empty<TacSimStepState>();
        public TacSimJournalPlace Place;
    }

    /// <summary>What the rows of the Journal say, and in which order they stand. It knows no window and sends nothing.</summary>
    internal static class TacSimJournalRows
    {
        internal const string PlanAndCharter = "Plan and charter", PlanKey = "plan", CharterKey = "charter", TourKey = "tour";
        private const long Minute = 60, Hour = 60 * Minute, Day = 24 * Hour;
        /// <summary>More days than this are no bar any more.</summary>
        private const long MostDays = 14;

        // ---- In progress --------------------------------------------------------------------------------------

        /// <summary>The quests in hand and the next step of the tour: what is here first, then this port, then other ones.</summary>
        /// <param name="room">Where the player stands, or empty.</param>
        /// <param name="port">The port here, or empty.</param>
        /// <param name="next">The next step of the tour with its place, or null.</param>
        internal static List<TacSimJournalRow> InProgress(IEnumerable<TacSimJournalQuest> quests, (GuidedTourRoadmapStep Step, TacSimJournalPlace Place)? next, string room, string port)
        {
            var rows = quests.Select(quest => (quest.Place, Rank: quest.IsOnHud ? 0 : quest.IsReady && quest.RigFirst == null ? 1 : TacSimQuestJournal.IsOfTour(quest.Category, quest.Key) ? 2 : 3, Row: Of(quest))).ToList();
            if (next is { } step) rows.Add((step.Place, 2, Of(step.Step, step.Place)));
            foreach (var (place, _, row) in rows) row.Group = GroupOf(place, room, port);
            // A port stays together, also when there are several.
            return rows.OrderBy(one => (int)one.Place.Is).ThenBy(one => one.Row.Group, StringComparer.Ordinal).ThenBy(one => one.Rank).Select(one => one.Row).ToList();
        }

        private static TacSimJournalRow Of(TacSimJournalQuest quest)
        {
            bool rigFirst = quest.RigFirst != null, ready = quest.IsReady && !rigFirst;
            var parts = quest.Steps.Select(IsMet).ToList();
            int met = parts.Count(part => part);
            // What is met counts only when it is recorded, so the word says which of the two it is.
            string word = quest.Steps.Any(step => step == TacSimStepState.Ready || step == TacSimStepState.Checking) ? "ready" : "recorded";
            return new TacSimJournalRow
            {
                Kind = TacSimJournalKind.Quest, Key = quest.Key, Title = Named(quest.Title), IsOnHud = quest.IsOnHud,
                Kicker = rigFirst ? "Recover rig first" : ready ? "Ready to hand in" : KindOf(quest.Key, quest.Category),
                Tone = rigFirst ? TacSimJournalTone.Trouble : ready ? TacSimJournalTone.Ready : TacSimJournalTone.Quest,
                Mark = ready ? TacSimMark.TurnIn : TacSimMark.None,
                Line = rigFirst ? quest.RigFirst : ready && !string.IsNullOrEmpty(quest.TurnInName) ? $"Turn in to {quest.TurnInName}" : string.IsNullOrEmpty(quest.NextStep) ? string.Empty : $"Next: {quest.NextStep}",
                Where = quest.Place.Words,
                Parts = parts.Count > 0 ? parts : null,
                Figure = parts.Count > 0 ? $"{met} of {parts.Count} {word}" : null,
            };
        }

        /// <summary>`Guided tour · step 3 of 8`, `Guided tour` for a step that this client does not know, or `Optional`.</summary>
        private static string KindOf(string key, string category) =>
            TacSimQuestJournal.GuidedStepNumber(key) is var step && step > 0 ? $"Guided tour · step {step} of {TacSimQuestJournal.TourSteps}"
            : TacSimQuestJournal.IsOfTour(category, key) ? "Guided tour" : "Optional";

        private static string Named(string title) => string.IsNullOrEmpty(title) ? "A quest" : title;

        private static bool IsMet(TacSimStepState step) => step == TacSimStepState.Recorded || step == TacSimStepState.Ready || step == TacSimStepState.Checking;

        private static TacSimJournalRow Of(GuidedTourRoadmapStep step, TacSimJournalPlace place) => new TacSimJournalRow
        {
            Kind = TacSimJournalKind.NextStep, Key = step.Key, Title = TacSimQuestJournal.TourTitleOf(step.Step), Kicker = $"Guided tour · next step {step.Step} of {TacSimQuestJournal.TourSteps}",
            Line = $"Speak to {step.GiverLabel}", Where = place.Words,
        };

        private static string GroupOf(TacSimJournalPlace place, string room, string port)
        {
            switch (place.Is)
            {
                case TacSimJournalPlace.Kind.Here: return string.IsNullOrEmpty(room) ? "Here" : $"Here {In(room)}";
                case TacSimJournalPlace.Kind.Elsewhere:
                    string at = place.Port.Length > 0 ? place.Port : port;
                    return string.IsNullOrEmpty(at) ? "Elsewhere" : $"Elsewhere on {at}";
                default: return string.IsNullOrEmpty(port) ? "At another port" : $"Away from {port}";
            }
        }

        /// <summary>`in the Exchange Hall`. A name that has its article, or that begins with the name of a ship, takes none.</summary>
        internal static string In(string room) =>
            room.StartsWith("The ", StringComparison.Ordinal) || room.Contains("—") || room.Contains("'s ") ? $"in {room}" : $"in the {room}";

        // ---- The plan and the charter -------------------------------------------------------------------------

        /// <summary>The filed plan of the ship that the player commands, or null when there is none or nothing is left of it.</summary>
        internal static TacSimJournalRow Of(TacSimSailingPlan plan)
        {
            if (plan == null || string.IsNullOrEmpty(plan.State) || plan.Unfinished == 0) return null;
            var row = new TacSimJournalRow
            {
                Kind = TacSimJournalKind.Plan, Key = PlanKey, Group = PlanAndCharter, Tone = TacSimJournalTone.Plain, Kicker = $"Sailing plan · {plan.State}",
                Title = plan.DepartsFor.Length > 0 ? $"To {plan.DepartsFor}" : plan.Steps.Count > 0 ? TacSimFeedWords.Capital(plan.Steps[0].Summary) : "Filed orders",
                Line = plan.NextDue, Where = plan.HeldBecause,
            };
            if (plan.Total is int total && plan.Unfinished is int left && total >= left && total > 0)
            {
                row.Parts = Enumerable.Range(0, total).Select(at => at < total - left).ToList();
                row.Figure = $"{total - left} of {total} {(total == 1 ? "order" : "orders")}";
            }
            return row;
        }

        /// <summary>The charter while it runs, or null. One that is bought out stands under <see cref="Completed"/>.</summary>
        /// <param name="nowUtc">The time of the server, or null while nobody has said it.</param>
        internal static TacSimJournalRow Of(TacSimCharterView charter, double? nowUtc)
        {
            if (charter == null || !charter.Has || charter.IsBought) return null;
            var row = Charter(charter);
            row.Group = PlanAndCharter;
            string buyout = charter.GapMinor is long gap ? gap > 0 ? $"buyout {TacSimKitWords.Credits(gap)} short" : "you have enough for the buyout" : string.Empty;
            row.Where = buyout;
            if (charter.Words.Length > 0) row.Line = charter.Words;
            else if (charter.LapsesUtc is long lapses)
            {
                long? left = nowUtc is double now ? (long)Math.Floor(lapses - now) : (long?)null;
                row.Line = left <= 0 ? $"The time for a first departure ended {TacSimOwnTime.DayAndHour(lapses)}: the Co-op can take the ship back now" : $"Depart by {TacSimOwnTime.DayAndHour(lapses)}";
                long days = ((charter.IdleSecs ?? 0) + Day - 1) / Day;
                if (left != null && days > 0 && days <= MostDays)
                {
                    long full = left > 0 ? Math.Max(1, left.Value / Day) : 0;
                    row.Parts = Enumerable.Range(0, (int)days).Select(at => at < full).ToList();
                    row.IsTime = true;
                    row.Figure = left > 0 ? Left(left.Value) : null;
                }
            }
            else if (charter.IdleSecs is long idle) row.Line = $"Ends after {TacSimCharterView.IdleWords(idle)} without a departure";
            // Then the buyout is all that there is to say.
            else (row.Line, row.Where) = (TacSimFeedWords.Capital(buyout), string.Empty);
            return row;
        }

        private static TacSimJournalRow Charter(TacSimCharterView charter) => new TacSimJournalRow
        {
            Kind = charter.IsBought ? TacSimJournalKind.Done : TacSimJournalKind.Charter, Key = CharterKey, Tone = TacSimJournalTone.Plain,
            Kicker = charter.Mark.Length > 0 ? $"Co-op charter · {charter.Mark}" : "Co-op charter",
            Title = charter.Hull.Length > 0 ? $"{charter.Hull} charter" : "Your charter",
        };

        /// <summary>`6 d 14 h left`, in whole units rounded down, so that nobody counts on more than there is.</summary>
        internal static string Left(long secs) => $"{Span(secs)} left";

        /// <summary>The same without its last word.</summary>
        internal static string Span(long secs)
        {
            if (secs >= Day) return $"{secs / Day} d {secs % Day / Hour} h";
            if (secs >= Hour) return $"{secs / Hour} h {secs % Hour / Minute:00} min";
            return secs >= Minute ? $"{secs / Minute} min" : "under 1 min";
        }

        // ---- The other tabs -----------------------------------------------------------------------------------

        /// <summary>What people in this room offer, the tour first.</summary>
        internal static List<TacSimJournalRow> Here(MushQuestsPanel panel) => panel.Available
            .OrderBy(offer => TacSimQuestJournal.IsOfTour(offer.Category, offer.Key) ? 0 : 1)
            .Select(offer => new TacSimJournalRow
            {
                Kind = TacSimJournalKind.Offer, Key = offer.Key, Title = Named(offer.Title), Mark = TacSimMark.Offer,
                Kicker = $"Quest offered · {(TacSimQuestJournal.GuidedStepNumber(offer.Key) is var step && step > 0 ? $"step {step} of {TacSimQuestJournal.TourSteps}" : TacSimQuestJournal.IsOfTour(offer.Category, offer.Key) ? "guided tour" : "optional")}",
                Line = string.IsNullOrEmpty(offer.GiverName) ? string.Empty : $"From {offer.GiverName}",
            }).ToList();

        /// <summary>What is done, the newest first, as the server sends it. A ship that is bought out stands among them by its day.</summary>
        internal static List<TacSimJournalRow> Completed(MushQuestsPanel panel, TacSimCharterView charter)
        {
            var rows = panel.Completed.Select(quest => new TacSimJournalRow
            {
                Kind = TacSimJournalKind.Done, Key = quest.Key, Title = Named(quest.Title), IsDone = true, Tone = TacSimJournalTone.Plain, Kicker = KindOf(quest.Key, quest.Category),
                Line = quest.Completion, Reward = string.IsNullOrEmpty(quest.RewardSummary) ? null : $"Reward: {quest.RewardSummary}",
            }).ToList();
            if (charter is { Has: true, IsBought: true })
            {
                var bought = Charter(charter);
                bought.IsDone = true;
                bought.Line = charter.Words;
                int at = charter.EndedUtc is long ended ? panel.Completed.FindIndex(quest => quest.CompletedAtUtc < ended) : -1;
                rows.Insert(at < 0 ? rows.Count : at, bought);
            }
            return rows;
        }

        /// <summary>The whole tour, over its steps.</summary>
        internal static TacSimJournalRow TourDone(int steps) => new TacSimJournalRow
        {
            Kind = TacSimJournalKind.TourDone, Key = TourKey, IsDone = true, Tone = TacSimJournalTone.Ready,
            Kicker = $"Guided tour · {steps} of {steps}", Title = "Corridor Captain", Line = "Guided Tour Complete",
        };
    }
}
