using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>What a press does on a desk of lines.</summary>
    internal sealed class TacSimBayAct
    {
        /// <summary>The words of the button at rest.</summary>
        public string Label;
        /// <summary>What it does and what it costs, for the second press. Plain text.</summary>
        public string Names;
        public string Command;
        /// <summary>Spending and ending acts ask again (Q-53-7). What moves something and takes nothing does not.</summary>
        public bool Twice;
        public PortGateButton Gate;
    }

    internal sealed class TacSimBayLine
    {
        /// <summary>Plain text.</summary>
        public string Text;
        /// <summary>Something is wrong here, or missing.</summary>
        public bool Warn;
        public TacSimBayAct Act;
    }

    internal sealed class TacSimBayGroup
    {
        public string Title;
        public List<TacSimBayLine> Lines = new List<TacSimBayLine>();
    }

    /// <summary>
    /// What the desks of the trade window share: how a field is read, and how a line, an act and a price are said. The server decides what is true, what an
    /// act costs and whether the player may. A field that is not there reads as "unknown", never as zero or "no". Every text here is plain: escape it
    /// for a rich text label. The bay itself is in <see cref="TacSimBayTable"/>.
    /// </summary>
    internal static class TacSimBayDesk
    {
        public const string Feed = "port.industry";
        public const string Section = "bay";
        private const string Unknown = TacSimFeedWords.Unknown;
        /// <summary>Why an act is off whose price was not sent.</summary>
        internal const string NotSaidHowMuch = "The server did not say how much it is.";

        /// <summary>The parameters that ask for the whole row of one hull. The list has it only for its first.</summary>
        public static JsonNode OfHull(string hullId)
        {
            var asks = JsonNode.NewObject();
            asks["hull_id"] = JsonNode.FromString(hullId);
            return asks;
        }

        // ---- Words --------------------------------------------------------------------------------------

        public static string Said(JsonNode row, string key, string none = "")
        {
            if (!row.ContainsKey(key)) return Unknown;
            var value = row[key];
            if (value.IsNull) return none;
            if (value.Kind != JsonKind.String && !value.IsNumber) return Unknown;
            string text = value.AsString(Unknown);
            return text.Length == 0 ? none : text;
        }

        internal static bool Is(JsonNode row, string key, bool wanted) => row[key].Kind == JsonKind.Bool && row.Bool(key) == wanted;
        internal static bool IsNullIn(JsonNode row, string key) => row.ContainsKey(key) && row[key].IsNull;
        internal static long? Number(JsonNode row, string key) => row[key].IsNumber ? row.Long(key) : (long?)null;
        internal static List<JsonNode> ListOf(JsonNode list) => list.IsArray ? list.AsArray() : list["rows"].AsArray();

        internal static TacSimBayLine Line(string text, bool warn = false, TacSimBayAct act = null) =>
            new TacSimBayLine { Text = text, Warn = warn, Act = act != null && act.Gate.Offered ? act : null };

        internal static TacSimBayAct Act(string label, string names, string command, PortGateButton gate, bool twice = true) =>
            new TacSimBayAct { Label = label, Names = names, Command = command, Gate = gate, Twice = twice };

        /// <summary>`1 IC day`, `12 IC days`: a number of whole units of the IC clock.</summary>
        internal static string IcTime(long? count, string unit) => count == null ? $"unknown IC {unit}s" : $"{count} IC {unit}{(count == 1 ? string.Empty : "s")}";

        /// <summary>An amount in words. Away from port nobody is paid, and there the server sends null.</summary>
        internal static string Price(JsonNode row, string key, bool away = false) =>
            IsNullIn(row, key + "_minor") && away ? "no fee" : row[key + "_minor"].IsNumber ? Said(row, key + "_text") : Unknown;

        /// <summary>An open gate for an act without a price shuts: the player would pay what they did not see.</summary>
        internal static PortGateButton Priced(PortGateButton gate, string cost) =>
            !gate.Interactable || cost != Unknown ? gate : gate.Off(NotSaidHowMuch);

        /// <summary>What an act does, with its figures. An act that is off has none: its reason stands in their place.</summary>
        internal static string Deed(string does, string figures, PortGateButton gate) => gate.Interactable ? does + figures : does;

        // ---- Several jobs in one order ------------------------------------------------------------------

        private static string KindOf(JsonNode job) => job["job"].Str("kind");

        /// <summary>What a job costs: its labor, and beside it the part or the rounds from the workshop's stores.</summary>
        private static string JobPrice(JsonNode job, bool away)
        {
            // Her crew cannot do it, and no workshop has said what it asks.
            if (away && job.Str("needs_facility") == "workshop") return "only in a workshop";
            string labor = Price(job, "cost", away);
            if (Number(job, "part_minor") == 0 || (away && IsNullIn(job, "part_minor"))) return labor;
            string part = Price(job, "part", false);
            return labor == Unknown || part == Unknown ? Unknown : $"{labor} and {part} for {(KindOf(job) == "replace" ? "the part" : "the rounds")}";
        }

        /// <summary>What several jobs cost in one order, or why that is unknown.</summary>
        public static (string Price, long? Minor, string Why) PriceTogether(IReadOnlyList<JsonNode> jobs, bool away)
        {
            // Only the rounds of a ship's magazines are for sale here. A rig's come from the hold, and have no price.
            var loaded = jobs.Where(job => KindOf(job) == "magazine").Select(job => job["job"].Str("good")).Where(good => good != null).ToList();
            if (loaded.Distinct().Count() < loaded.Count)
                return (Unknown, null, "What these cost together is unknown, because two of them load the same rounds. Order one of them alone, or all the work.");
            if (jobs.Count(job => KindOf(job) == "replace") > 1)
                return (Unknown, null, "The workshop fits one part from its stores an order. Order the others after it.");
            if (away && jobs.All(job => JobPrice(job, away) == "no fee")) return ("no fee", 0, null);
            long sum = 0;
            foreach (var job in jobs)
            {
                if (!job["cost_minor"].IsNumber || !job["part_minor"].IsNumber) return (Unknown, null, NotSaidHowMuch);
                sum += job.Long("cost_minor") + job.Long("part_minor");
            }
            return (TacSimEconomyParsers.FormatMinorCreditsCompact(sum), sum, null);
        }
    }
}
