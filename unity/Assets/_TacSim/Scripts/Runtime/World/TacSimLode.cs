using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using UnityEngine;

namespace TacSim.World
{
    // The mining test at Ahuna Flank: a sounding gives an echo and no grade, a rig takes one core at a time, and the drill says
    // something of the next one. All of it comes with `site.map` and `tv.status`, and every other site has none of it.

    /// <summary>What a sounding heard of a pocket: the `hint` of a reading.</summary>
    public sealed class TacSimEcho
    {
        public readonly string Group;
        public readonly bool IsOdd;
        public readonly bool IsStrong;
        /// <summary>Somebody has drilled there. The server still lists the pocket when nothing is left in it.</summary>
        public readonly bool IsDrilled;
        /// <summary>`shallow`, `middle` or `deep`, or empty when nobody heard it.</summary>
        internal readonly string Depth;
        /// <summary>How much has been drilled out of it, in tonnes, or null when the server does not say.</summary>
        internal readonly int? DrilledT;

        private TacSimEcho(JsonNode hint)
        {
            Group = hint.Str("group", string.Empty);
            string strength = hint.Str("strength", string.Empty);
            IsOdd = strength == "odd";
            IsStrong = strength == "strong";
            IsDrilled = hint.Int("drilled_t", 0) > 0;
            Depth = hint.Str("depth", string.Empty);
            DrilledT = hint["drilled_t"].IsNumber ? hint.Int("drilled_t") : (int?)null;
        }

        /// <summary>Null of a reading that says a grade.</summary>
        public static TacSimEcho Read(JsonNode reading) => reading["hint"].IsObject ? new TacSimEcho(reading["hint"]) : null;

        /// <summary>To drive to first. A hole that is drilled comes after every echo that is not.</summary>
        public int Rank => IsDrilled ? 0 : IsOdd ? 3 : IsStrong ? 2 : 1;

        /// <summary>The strength first: `strong metallic, deep · drilled to 5 t`, `faint heavy`, `odd, no match`. A middle depth is not worth a word.</summary>
        internal string Words
        {
            get
            {
                string heard = IsOdd ? "odd, no match" : $"{(IsStrong ? "strong" : "faint")}{(Group.Length > 0 ? $" {Group}" : string.Empty)}";
                string deep = !IsOdd && (Depth == "shallow" || Depth == "deep") ? $", {Depth}" : string.Empty;
                return $"{heard}{deep}{(DrilledT > 0 ? $" · drilled to {DrilledT} t" : string.Empty)}";
            }
        }

        public string Word => IsOdd ? "Odd" : IsStrong ? "Strong" : "Faint";

        /// <summary>By the kind of ground. One that matches no ore has a color of its own.</summary>
        public Color Color => IsOdd ? new Color(0.94f, 0.48f, 0.96f) : Group switch
        {
            "metallic" => new Color(0.98f, 0.66f, 0.34f),
            "heavy" => new Color(1f, 0.42f, 0.36f),
            "briny" => new Color(0.42f, 0.86f, 1f),
            "dark" => new Color(0.66f, 0.62f, 0.78f),
            _ => new Color(0.32f, 0.85f, 1f),
        };
    }

    /// <summary>One good in the hopper of a rig. Its name comes with it, because this build need not know the good.</summary>
    public readonly struct TacSimHopperRow
    {
        public readonly string Good;
        public readonly int Quantity;
        /// <summary>As `3 cases cobalt bloom`.</summary>
        public readonly string Words;
        /// <summary>In credits, all of it.</summary>
        public readonly long Worth;
        /// <summary>The best mineral of its kind of ground, as the server marks it.</summary>
        public readonly bool IsPrize;
        /// <summary>A find, which is no ore.</summary>
        internal readonly bool IsFind;

        private TacSimHopperRow(JsonNode row)
        {
            Good = row.Str("good", string.Empty);
            Quantity = row.Int("qty", 0);
            Worth = row.Long("worth_cr", 0);
            IsPrize = row.Bool("prize");
            IsFind = row.Bool("is_find");
            string unit = row.Str("unit", string.Empty);
            string counted = unit is "" or "each" ? string.Empty : unit == "t" || Quantity == 1 ? $" {unit}" : unit == "box" ? " boxes" : $" {unit}s";
            Words = $"{Quantity}{counted} {row.Str("label", Good)}";
        }

        /// <summary>The most valuable first, as the server sends them. Null when it does not say what is in the hopper.</summary>
        internal static IReadOnlyList<TacSimHopperRow> Read(JsonNode contents) =>
            contents.IsArray ? contents.AsArray().Select(row => new TacSimHopperRow(row)).ToList() : null;

        private const int Most = 4;

        /// <summary>For one line of text: the best four, and how many kinds more there are.</summary>
        public static string Line(IReadOnlyList<TacSimHopperRow> rows)
        {
            string best = string.Join(" · ", rows.Take(Most).Select(row => row.Worth > 0 ? $"{row.Words} {row.Worth}cr" : row.Words));
            return rows.Count > Most ? $"{best} · and {rows.Count - Most} more" : best;
        }
    }

    /// <summary>What the drill says after a core: go deeper here, or leave.</summary>
    public sealed class TacSimCoreAsk
    {
        public readonly string Text;
        /// <summary>The order that takes the next core, or empty when the rig has no room for it.</summary>
        public readonly string Yes;
        /// <summary>
        /// The button that takes the next core names its risk. With no clear sign that core can be a last one of 1 t, which nothing
        /// crushes, so the number is the most it can be. The sentence of the server beside it speaks of full cores.
        /// </summary>
        public readonly string Label;
        /// <summary>The hole, as `N241`, and the word of the server for the heat of the drill, as `hot`.</summary>
        internal readonly string Addr, Heat;
        /// <summary>
        /// The parts of <see cref="Text"/>: what the drill says of the next core, what the first question of all says too, and why there is no order in
        /// <see cref="Yes"/>. The last two are null when there is none. An older server has the text alone, which is the question then.
        /// </summary>
        internal readonly string Question, Advice, Full;
        /// <summary>How much has been drilled out of the hole, in tonnes, or null.</summary>
        internal readonly int? DepthT;
        internal readonly int CrushPct;
        /// <summary>There is no clear sign, so <see cref="CrushPct"/> is the most that it can be.</summary>
        internal readonly bool IsUpTo;

        private TacSimCoreAsk(JsonNode ask)
        {
            Text = ask.Str("text", string.Empty);
            Yes = ask.Str("yes", string.Empty);
            int risk = ask.Int("crush_pct", 0);
            CrushPct = risk;
            IsUpTo = ask.Str("sign") == "none";
            Label = risk == 0 ? "GO DEEPER" : $"GO DEEPER · {(IsUpTo ? "UP TO " : string.Empty)}{risk}%";
            Addr = ask.Str("addr", string.Empty);
            Heat = ask.Str("heat", string.Empty);
            string Part(string key) => ask.Str(key, string.Empty) is { Length: > 0 } words ? words : null;
            Question = Part("question") ?? Text;
            Advice = Part("advice");
            Full = Part("full");
            DepthT = ask["depth_t"].IsNumber ? ask.Int("depth_t") : (int?)null;
        }

        internal static TacSimCoreAsk Read(JsonNode ask) => ask.IsObject ? new TacSimCoreAsk(ask) : null;
    }

    /// <summary>What the last core told, in the words of the server. It stands until the next act of the rig.</summary>
    internal sealed class TacSimCoreTold
    {
        /// <summary>The hole, and the line with what came up.</summary>
        internal readonly string Addr, Line;
        /// <summary>What made an odd echo, or null.</summary>
        internal readonly string Echo;

        private TacSimCoreTold(string addr, string line, string echo) => (Addr, Line, Echo) = (addr, line, echo);

        internal static TacSimCoreTold Of(string addr, string line) => new TacSimCoreTold(addr, line, null);

        internal static TacSimCoreTold Read(JsonNode core) => core.IsObject
            ? new TacSimCoreTold(core.Str("addr", string.Empty), core.Str("line", string.Empty), core.Str("echo", string.Empty) is { Length: > 0 } echo ? echo : null) : null;
    }

    /// <summary>Something that is no ore came up with the last core. It stands until the next act of the rig.</summary>
    public sealed class TacSimCoreFind
    {
        /// <summary>The rig and its act, so that one find is told once.</summary>
        public readonly string Id;
        public readonly string Title;
        public readonly IReadOnlyList<string> Lines;

        private TacSimCoreFind(JsonNode find)
        {
            Id = find.Str("id", string.Empty);
            Title = find.Str("title", string.Empty);
            Lines = (find["lines"].AsArray() ?? new List<JsonNode>()).Select(line => line.AsString(string.Empty)).ToList();
        }

        internal static TacSimCoreFind Read(JsonNode find) => find.IsObject ? new TacSimCoreFind(find) : null;
    }
}
