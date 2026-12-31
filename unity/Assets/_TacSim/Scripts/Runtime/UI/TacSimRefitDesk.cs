using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// The Co-op's yard (doc 53 unit CL.35b): what it would do with the ship that the player commands, and why not, as `refit` in
    /// `hulls` of `port.fleet` says it. The twin is `refitDesk.ts` on the web. Both make the same rows with the same words, and
    /// `web/src/lib/fixtures/refit_desk_words.json` holds them to that. The rules are those of <see cref="TacSimBayDesk"/>. In the
    /// terminal `+coop/refit` is typed.
    /// </summary>
    internal static class TacSimRefitDesk
    {
        private const string Title = "The Co-op's yard";
        /// <summary>The yard takes no money and no time, so the feed has no figure of either.</summary>
        private const string Free = ". The yard takes no money and no time for it";

        /// <summary>The desk of the ship that the player commands.</summary>
        public static TacSimBayGroup Of(JsonNode hulls, JsonNode frame)
        {
            var row = TacSimMindBerth.Commanded(hulls, frame, out string none);
            if (row == null) return new TacSimBayGroup { Title = Title, Lines = { TacSimBayDesk.Line(none) } };
            string kind = TacSimBayDesk.Said(row, "class");
            var group = new TacSimBayGroup { Title = $"{Title} and the {TacSimBayDesk.Title(row)}" };
            group.Lines.Add(TacSimBayDesk.Line(kind == TacSimFeedWords.Unknown ? "Her class is unknown." : $"She is a {kind}."));
            group.Lines.AddRange(Choices(row));
            return group;
        }

        private static List<TacSimBayLine> Choices(JsonNode row)
        {
            List<TacSimBayLine> One(string text) => new List<TacSimBayLine> { TacSimBayDesk.Line(text) };
            if (TacSimBayDesk.IsNullIn(row, "refit")) return One("What the yard would do with her is not told to you.");
            var rows = TacSimBayDesk.ListOf(row["refit"]);
            if (rows == null) return One("What the yard would do with her is unknown.");
            if (rows.Count == 0) return One("No yard refits a Dray on this world.");
            return rows.ConvertAll(choice =>
            {
                string to = TacSimBayDesk.Said(choice, "to");
                // What she becomes, in the words with which the yard answers.
                var (name, what) = to switch
                {
                    "prospector" => ("Dray-P", ": a vehicle bay aft of the hold, which is smaller then"),
                    "standard" => ("standard Dray", ": her bay is sealed, and the hold has its full size again"),
                    _ => (to, string.Empty),
                };
                var gate = PortGateButton.From(choice, "can_refit");
                string names = $"Refit the {TacSimBayDesk.Said(row, "hull_name")} as a {name}{(gate.Interactable ? Free : string.Empty)}";
                return TacSimBayDesk.Line($"A {name}{what}.", act: TacSimBayDesk.Act("Refit", names, $"+coop/refit {to}", gate));
            });
        }
    }
}
