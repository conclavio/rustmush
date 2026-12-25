using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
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
                return stopped ? "not reached" : TacSimVoyageStrip.ArrivesIn(TacSimTravelFeeds.SecondsTo(leg["due_ic"], frame["now_ic"], TacSimVoidOffer.IcRate, passed));
            }
            for (int i = 0; i < (legs?.Count ?? 0); i++)
                lines.Add(TacSimBayDesk.Line($"Leg {i + 1} to {TacSimBayDesk.Said(legs[i], "to_name")}: {Ends(legs[i])}"));
            return lines;
        }

        /// <summary>In how many seconds after the answer to ask again, or null when no leg has its end ahead.</summary>
        public static double? NextIn(JsonNode hulls, JsonNode frame) => Rows(hulls)
            .SelectMany(row => Rows(row["voyage"]["legs"]))
            .Select(leg => TacSimTravelFeeds.SecondsTo(leg["due_ic"], frame["now_ic"], TacSimVoidOffer.IcRate, 0))
            .Select(left => left.HasValue ? Math.Floor(left.Value) : (double?)null).Where(left => left > 0).Min() + MovedOnSeconds;

        /// <summary>The same as cards, for the rows of the Sailing tab.</summary>
        public static List<TacSimActCard> Cards(JsonNode hulls, JsonNode frame, double passed) => Of(hulls, frame, passed).ConvertAll(group =>
            new TacSimActCard(string.Join("\n", group.Lines
                .Select(line => line.Warn ? $"<color=#FFCC66>{Esc(line.Text)}</color>" : Esc(line.Text)).Prepend($"<b>{Esc(group.Title)}</b>"))));

        private static string Esc(string text) => MushProtocol.EscapeUnityRichText(text);
    }
}
