using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;

namespace TacSim.World
{
    /// <summary>
    /// What the drive does on a passage (doc 54 unit DP.2), from `phases` of `ship.voyage`: the whole passage in order, all legs
    /// together. The twin is the web's `trade.ts`, and `fixtures/passage.json` has the same words for all three clients.
    /// </summary>
    public sealed class TacSimFlight
    {
        public enum Part { Burn, Coast, Brake }

        private readonly List<(Part Kind, long Until)> _parts;

        private TacSimFlight(List<(Part, long)> parts) => _parts = parts;

        /// <summary>Null when the feed has none, as for a ship that flies no plan of her own.</summary>
        internal static TacSimFlight Read(JsonNode phases)
        {
            var parts = new List<(Part, long)>();
            foreach (var row in phases.AsArray() ?? new List<JsonNode>())
            {
                string kind = row.Str("kind");
                if (!row["until_ic_secs"].IsNumber || (kind != "burn" && kind != "coast" && kind != "brake")) continue;
                parts.Add((kind == "burn" ? Part.Burn : kind == "coast" ? Part.Coast : Part.Brake, row.Long("until_ic_secs")));
            }
            return parts.Count > 0 ? new TacSimFlight(parts) : null;
        }

        /// <summary>The second of the passage, and the first part that is not over.</summary>
        private (double At, int Index) Find(float progress01)
        {
            // The progress is a float, so the end of a part is found only to about a second.
            double at = progress01 * (double)_parts.Last().Until;
            int index = _parts.FindIndex(part => at < part.Until);
            return (at, index < 0 ? _parts.Count - 1 : index);
        }

        private long StartOf(int index) => index > 0 ? _parts[index - 1].Until : 0L;

        /// <summary>What she does now and what comes next: `Burn, drive off in 1h 09m`.</summary>
        public string Words(float progress01)
        {
            var (at, index) = Find(progress01);
            var (kind, until) = _parts[index];
            if (kind == Part.Brake) return "Brake";
            long minutes = Math.Max(1L, (long)Math.Floor((until - at) / TacSimIcRate.Now / 60.0));
            string left = minutes < 60 ? $"{minutes}m" : $"{minutes / 60}h {minutes % 60:00}m";
            return kind == Part.Coast ? $"Coast, brakes in {left}"
                : $"Burn, {(index + 1 < _parts.Count && _parts[index + 1].Kind == Part.Coast ? "drive off" : "turns")} in {left}";
        }

        /// <summary>The parts of the whole passage in order, each from and until which share of it. Two legs have up to six.</summary>
        public IReadOnlyList<(Part Kind, float From, float Until)> Parts =>
            _parts.Select((part, index) => (part.Kind, (float)(StartOf(index) / (double)_parts.Last().Until), (float)(part.Until / (double)_parts.Last().Until))).ToList();

        /// <summary>What the drive does now and what comes next, for the panels of this client alone: `Coast, brakes in 2 h 46 min`.</summary>
        /// <param name="isTimed">False while the clock of the game stands. Then nobody knows when the next part begins: `Coast`.</param>
        public string NowWords(float progress01, bool isTimed = true)
        {
            var (at, index) = Find(progress01);
            var (kind, until) = _parts[index];
            if (kind == Part.Brake || !isTimed) return kind.ToString();
            long minutes = Math.Max(1L, (long)Math.Floor((until - at) / TacSimIcRate.Now / 60.0));
            string left = minutes < 60L ? $"{minutes} min" : $"{minutes / 60L} h {minutes % 60L:00} min";
            return kind == Part.Coast ? $"Coast, brakes in {left}"
                : $"Burn, {(index + 1 < _parts.Count && _parts[index + 1].Kind == Part.Coast ? "drive off" : "turns")} in {left}";
        }

        /// <summary>How much of the passage is over when she begins to brake for the last time.</summary>
        public float LastBrake01 => StartOf(_parts.Count - 1) / (float)_parts.Last().Until;

        /// <summary>
        /// The part that she is in, and how far she is in the turn that ends it, or that began it: 0 with the bow ahead, 1 when she
        /// flies stern first. She turns in the last tenth of a coast, or in 6% of a leg about its middle when the leg has none.
        /// </summary>
        public (Part Kind, float Turned01, bool IsLast) Now(float progress01)
        {
            var (at, index) = Find(progress01);
            var (kind, until) = _parts[index];
            bool last = index == _parts.Count - 1;
            if (kind == Part.Coast)
                return (kind, Clamp((at - StartOf(index)) / (until - StartOf(index)) * 10.0 - 9.0), last);
            int burn = kind == Part.Burn ? index : index - 1;
            if (burn >= 0 && burn + 1 < _parts.Count && _parts[burn].Kind == Part.Burn && _parts[burn + 1].Kind == Part.Brake)
                return (kind, Clamp((at - _parts[burn].Until) / ((_parts[burn + 1].Until - StartOf(burn)) * 0.06) + 0.5), last);
            return (kind, kind == Part.Brake ? 1f : 0f, last);
        }

        private static float Clamp(double share) => (float)Math.Max(0.0, Math.Min(1.0, share));
    }
}
