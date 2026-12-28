using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using UnityEngine;

namespace TacSim.World
{
    /// <summary>
    /// The mining test at Ahuna Flank: a sounding gives an echo and no grade, a rig takes one core at a time, and the drill says
    /// something of the next one. All of it comes with `site.map` and `tv.status`, and every other site has none of it.
    /// </summary>
    public static class TacSimLode
    {
        /// <summary>What is no ore. Nobody sells one of these by the way, with a whole hold.</summary>
        private static readonly HashSet<string> Finds = new HashSet<string> { "lost_survey_rover", "survey_rover", "sealed_crate", "flight_recorder", "star_window" };
        /// <summary>The best mineral of each kind of ground.</summary>
        private static readonly HashSet<string> Treasures = new HashSet<string> { "sky_silver", "iridium_shot", "ice_opal", "black_diamond" };

        public static bool IsFind(string good) => Finds.Contains(Name(good));
        public static bool IsTreasure(string good) => Treasures.Contains(Name(good));

        /// <summary>The ids of the ores end in `_ore`, and those of the finds may.</summary>
        private static string Name(string good) =>
            good == null ? string.Empty : good.EndsWith("_ore", StringComparison.Ordinal) ? good.Substring(0, good.Length - 4) : good;
    }

    /// <summary>What a sounding heard of a pocket: the `hint` of a reading.</summary>
    public sealed class TacSimEcho
    {
        public readonly string Group;
        public readonly bool IsOdd;
        public readonly bool IsStrong;
        /// <summary>Somebody has drilled there. The server still lists the pocket when nothing is left in it.</summary>
        public readonly bool IsDrilled;

        private TacSimEcho(JsonNode hint)
        {
            Group = hint.Str("group", string.Empty);
            string strength = hint.Str("strength", string.Empty);
            IsOdd = strength == "odd";
            IsStrong = strength == "strong";
            IsDrilled = hint.Int("drilled_t", 0) > 0;
        }

        /// <summary>Null of a reading that says a grade.</summary>
        public static TacSimEcho Read(JsonNode reading) => reading["hint"].IsObject ? new TacSimEcho(reading["hint"]) : null;

        /// <summary>To drive to first. A hole that is drilled comes after every echo that is not.</summary>
        public int Rank => IsDrilled ? 0 : IsOdd ? 3 : IsStrong ? 2 : 1;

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

        private TacSimHopperRow(JsonNode row)
        {
            Good = row.Str("good", string.Empty);
            Quantity = row.Int("qty", 0);
            Worth = row.Long("worth_cr", 0);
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
        /// <summary>In 100 cores as hot as the next one, how many come up crushed.</summary>
        public readonly int CrushPct;

        private TacSimCoreAsk(JsonNode ask)
        {
            Text = ask.Str("text", string.Empty);
            Yes = ask.Str("yes", string.Empty);
            CrushPct = ask.Int("crush_pct", 0);
        }

        internal static TacSimCoreAsk Read(JsonNode ask) => ask.IsObject ? new TacSimCoreAsk(ask) : null;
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
