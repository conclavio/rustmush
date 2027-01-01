using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The passage that a ship is on, or that it stopped on, from its row of `hulls` in `port.fleet`: typed, and with the words of the tab
    /// Sailing plan. Plain text.
    /// </summary>
    internal sealed class TacSimPassageNow
    {
        internal sealed class Leg
        {
            /// <summary>Null when the server did not say where it ends.</summary>
            public string Name;
            /// <summary>Null when nobody can say.</summary>
            public bool? IsDone;
            /// <summary>The real seconds until its end, or null when it is over, or when nobody can say.</summary>
            public double? SecondsLeft;
        }

        internal string HullId, HullName = string.Empty;
        internal readonly List<Leg> Legs = new List<Leg>();
        /// <summary>Why it stopped, in the words of the server, or null while it goes on.</summary>
        internal string StoppedText { get; private set; }
        /// <summary>Why a ship that is cleared to leave is held at its berth, in the words of the server, or null.</summary>
        internal string HeldText { get; private set; }
        /// <summary>What the whole trip takes, as it was cleared. Null when the server did not say.</summary>
        internal int? DepartedBurnT, DepartedCrewDays;
        internal bool IsStopped => StoppedText != null;

        /// <param name="hullsRow">The row of the ship.</param>
        /// <param name="passed">The real seconds since the answer came.</param>
        internal static TacSimPassageNow Of(JsonNode hullsRow, JsonNode frame, double passed)
        {
            var voyage = hullsRow["voyage"];
            long now = frame.Long("now_utc", 0);
            int? Whole(JsonNode row, string key) => row[key].IsNumber ? row.Int(key) : (int?)null;
            string Said(JsonNode text) => text.Kind == JsonKind.String ? TacSimOwnTime.Said(text.AsString(), now) : null;
            var it = new TacSimPassageNow
            {
                HullId = hullsRow.Str("hull_id"), HullName = hullsRow.Str("hull_name") ?? TacSimFeedWords.Unknown,
                StoppedText = Said(voyage["stopped_text"]), HeldText = Said(voyage["pending"]["held_text"]),
                DepartedBurnT = Whole(voyage["departed"], "burn_t"), DepartedCrewDays = Whole(voyage["departed"], "crew_days")
            };
            foreach (var leg in TacSimBayDesk.ListOf(voyage["legs"]) ?? new List<JsonNode>())
            {
                bool? done = leg["is_done"].Kind == JsonKind.Bool ? leg.Bool("is_done") : (bool?)null;
                it.Legs.Add(new Leg { Name = leg.Str("to_name"), IsDone = done, SecondsLeft = done == false && !it.IsStopped ? TacSimTravelFeeds.SecondsTo(leg["due_ic"], frame["now_ic"], TacSimIcRate.Now, passed) : null });
            }
            return it;
        }

        /// <summary>`Leg 1 to Kirkwood`.</summary>
        internal string LegName(int index) => $"Leg {index + 1} to {Legs[index].Name ?? "an unknown place"}";

        /// <summary>`passed`, `arrives in 4 h 00 min`, `due now`, or `not reached` after the ship stopped.</summary>
        internal string LegSays(int index)
        {
            var leg = Legs[index];
            if (leg.IsDone == true) return "passed";
            if (IsStopped) return "not reached";
            if (leg.IsDone == null || leg.SecondsLeft == null) return "arrival time unknown";
            if (leg.SecondsLeft < 1.0) return "due now";
            long minutes = Math.Max(1L, (long)Math.Floor(leg.SecondsLeft.Value / 60.0));
            return minutes < 60L ? $"arrives in {minutes} min" : minutes < 1_440L ? $"arrives in {minutes / 60L} h {minutes % 60L:00} min" : $"arrives in {minutes / 1_440L} d {minutes % 1_440L / 60L} h";
        }

        /// <summary>Why it stopped and what ends that, a line for each, or none while it goes on.</summary>
        internal IReadOnlyList<string> StoppedWords => !IsStopped ? Array.Empty<string>()
            : new[] { $"The passage stopped: {StoppedText}", "The ship goes no further until it is towed in or staff place it." };
    }

    /// <summary>
    /// The legs of a passage (doc 53 unit CL.53), from `hulls` of `port.fleet`: where each ends and when she gets there, for every
    /// ship on the player's list that is on her passage or has stopped on the way. A captain needs no seat on the bridge for it.
    /// The twins are the web's `voyageLegs.ts` and `voyage_legs.rs` of the terminal, and `fixtures/voyage_legs_words.json` holds
    /// the three to the same words. The strip of the ship that the player is aboard is <see cref="TacSimVoyageStrip"/>.
    /// </summary>
    internal static class TacSimVoyageLegs
    {
        /// <summary>
        /// No hint says that something on the way holds her, so she is asked for again this long after the end of a leg was due.
        /// </summary>
        private const double MovedOnSeconds = 60;

        private static List<JsonNode> Rows(JsonNode list) => TacSimBayDesk.ListOf(list) ?? new List<JsonNode>();

        /// <summary>
        /// A group for each ship with something to tell, <paramref name="passed"/> seconds after the answer. None for one that lies
        /// at a berth.
        /// </summary>
        public static List<TacSimBayGroup> Of(JsonNode hulls, JsonNode frame, double passed) => Rows(hulls)
            .Select(row => new TacSimBayGroup { Title = $"The passage of the {TacSimBayDesk.Title(row)}", Lines = Passage(row["voyage"], frame, passed) })
            .Where(group => group.Lines.Count > 0).ToList();

        private static List<TacSimBayLine> Passage(JsonNode voyage, JsonNode frame, double passed)
        {
            var why = voyage["stopped_text"];
            bool stopped = why.Kind == JsonKind.String;
            var lines = new List<TacSimBayLine>();
            if (stopped)
            {
                lines.Add(TacSimBayDesk.Line($"Her passage stopped: {why.AsString()}", true));
                lines.Add(TacSimBayDesk.Line("She goes no further until she is towed in or staff place her."));
            }
            var legs = TacSimBayDesk.ListOf(voyage["legs"]);
            if (legs == null) lines.Add(TacSimBayDesk.Line("The legs of her passage are unknown."));
            string Ends(JsonNode leg)
            {
                if (leg["is_done"].Kind != JsonKind.Bool) return "whether she has passed it is unknown";
                if (leg.Bool("is_done")) return "passed";
                return stopped ? "not reached" : TacSimVoyageStrip.ArrivesIn(TacSimTravelFeeds.SecondsTo(leg["due_ic"], frame["now_ic"], TacSimIcRate.Now, passed));
            }
            for (int i = 0; i < (legs?.Count ?? 0); i++)
                lines.Add(TacSimBayDesk.Line($"Leg {i + 1} to {TacSimBayDesk.Said(legs[i], "to_name")}: {Ends(legs[i])}"));
            return lines;
        }

        /// <summary>In how many seconds after the answer to ask again, or null when no leg has its end ahead.</summary>
        public static double? NextIn(JsonNode hulls, JsonNode frame) => Rows(hulls)
            .SelectMany(row => Rows(row["voyage"]["legs"]))
            .Select(leg => TacSimTravelFeeds.SecondsTo(leg["due_ic"], frame["now_ic"], TacSimIcRate.Now, 0))
            .Select(left => left.HasValue ? Math.Floor(left.Value) : (double?)null).Where(left => left > 0).Min() + MovedOnSeconds;

        /// <summary>The same as cards, for the rows of the Sailing tab.</summary>
        public static List<TacSimActCard> Cards(JsonNode hulls, JsonNode frame, double passed) => Of(hulls, frame, passed).ConvertAll(group =>
            new TacSimActCard(string.Join("\n", group.Lines
                .Select(line => line.Warn ? $"<color=#FFCC66>{Esc(line.Text)}</color>" : Esc(line.Text)).Prepend($"<b>{Esc(group.Title)}</b>"))));

        private static string Esc(string text) => MushProtocol.EscapeUnityRichText(text);
    }
}
