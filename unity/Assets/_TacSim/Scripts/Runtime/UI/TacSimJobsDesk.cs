using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using static TacSim.UI.TacSimBayDesk;

namespace TacSim.UI
{
    /// <summary>
    /// What is left here of the jobs as the web and the terminal show them (`jobsDesk.ts`, `jobs.rs`), held to the same words by
    /// `web/src/lib/fixtures/jobs_desk_words.json`. The tab Jobs &amp; crew has words of its own (<see cref="TacSimJobWords"/>). The offers, the booked
    /// passenger, the captives and the postures still speak as these do.
    /// </summary>
    internal static class TacSimJobsDesk
    {
        public const string FleetFeed = "port.fleet";
        private const long Day = 86_400;

        /// <summary>A time of the IC clock in whole days, or in hours when it is less than one.</summary>
        internal static string IcSpan(long? secs) =>
            secs < Day ? IcTime(Math.Max(0, secs.Value / 3_600), "hour") : IcTime(secs / Day, "day");

        /// <summary>How long it is from <paramref name="now"/> to a moment of the row, both on one clock.</summary>
        internal static long? Until(JsonNode row, string key, long? now) => Number(row, key) - now;

        /// <summary>What a list says beside its rows: that it is empty, was not read whole, or was cut.</summary>
        internal static List<TacSimBayLine> NotesOf(JsonNode list, string empty)
        {
            var notes = new List<TacSimBayLine>();
            var rows = ListOf(list);
            if (rows == null)
            {
                notes.Add(Line(TacSimFeedWords.UnknownList));
                return notes;
            }
            if (Is(list, "record_unreadable", true)) notes.Add(Line("A record cannot be read, so there can be more.", true));
            else if (rows.Count == 0) notes.Add(Line(empty));
            string cut = TacSimFeedWords.CutLine(list);
            if (cut != null) notes.Add(Line(cut));
            return notes;
        }

        /// <summary>What somebody earns, or null when the port has nobody to pay it to.</summary>
        internal static string WageOf(JsonNode row) =>
            IsNullIn(row, "payee") || IsNullIn(row, "daily_wage_minor") ? null : $"{Price(row, "daily_wage")} an IC day";

        /// <summary>The act that calls a passenger aboard.</summary>
        internal static TacSimBayAct Invite(JsonNode row) =>
            Act("Invite Aboard", $"Invite {Said(row, "npc_name")} aboard", $"+passage/board {Said(row, "npc_id")}", PortGateButton.From(row, "can_board"), false);
    }
}
