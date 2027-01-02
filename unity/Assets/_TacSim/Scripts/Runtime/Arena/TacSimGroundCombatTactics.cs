using System;
using System.Collections.Generic;
using TacSim.World;

namespace TacSim.Arena
{
    /// <summary>What a contact is to the player, the armor of each facing, and the lines of an order and of the window of the simulator.</summary>
    public static class TacSimGroundCombatTactics
    {
        public static string FormatSquadOrderCommand(string allOrderPrefill, string objective, string arg = null)
        {
            string prefix = !string.IsNullOrWhiteSpace(allOrderPrefill)
                ? (allOrderPrefill.EndsWith(" ", StringComparison.Ordinal) ? allOrderPrefill : allOrderPrefill + " ")
                : "ORDER ALL ";
            string obj = (objective ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(obj)) return string.Empty;
            string suffix = !string.IsNullOrWhiteSpace(arg) ? " " + arg.Trim() : string.Empty;
            return $"{prefix}{obj}{suffix}";
        }

        public static string BuildSimAiClassCommand(string tier)
        {
            string norm = (tier ?? string.Empty).Trim().ToUpperInvariant();
            if (norm == "0" || norm == "I" || norm == "II" || norm == "III")
                return $"sim ai class {norm}";
            return "sim ai class I";
        }

        public static readonly string[] SimDoctrineProfiles =
        {
            "Line", "Hunter", "Sniper", "Skirmisher", "Sentry", "Rearguard"
        };

        public static string BuildSimMindProfileCommand(string profile, bool forAiFill)
        {
            string prefix = forAiFill ? "sim ai mind" : "sim mind";
            string raw = (profile ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(raw) || string.Equals(raw, "none", StringComparison.OrdinalIgnoreCase))
                return $"{prefix} none";
            for (int i = 0; i < SimDoctrineProfiles.Length; i++)
            {
                if (string.Equals(SimDoctrineProfiles[i], raw, StringComparison.OrdinalIgnoreCase))
                    return $"{prefix} Standard profile {SimDoctrineProfiles[i]}";
            }
            return $"{prefix} Standard profile Line";
        }

        public static bool IsFriendlyContact(ArenaContactState c)
        {
            if (c == null) return false;
            if (c.Friendly) return true;
            string rel = (c.Relation ?? string.Empty).Trim().ToLowerInvariant();
            return rel == "friend" || rel == "friendly" || rel == "own" || rel == "ally";
        }

        public static bool IsNeutralContact(ArenaContactState c)
        {
            if (c == null) return false;
            string rel = (c.Relation ?? string.Empty).Trim().ToLowerInvariant();
            return rel == "neutral" || rel == "civilian" || rel == "noncombatant" || rel == "non_combatant" || rel == "unaligned";
        }

        /// <summary>
        /// The armor left on each facing, as a percentage of the plate of every section that faces that way.
        /// `allCur` and `allMax` are the armor left and the whole armor over all facings.
        /// </summary>
        public static Dictionary<string, int> ArmorPctByFacet(IReadOnlyList<ArenaSectionState> sections, out int allCur, out int allMax)
        {
            var curByFacet = new Dictionary<string, int>(6, StringComparer.OrdinalIgnoreCase);
            var maxByFacet = new Dictionary<string, int>(6, StringComparer.OrdinalIgnoreCase);
            allCur = 0;
            allMax = 0;
            for (int i = 0; i < sections.Count; i++)
            {
                var sec = sections[i];
                if (sec?.Facets == null) continue;
                for (int f = 0; f < sec.Facets.Count; f++)
                {
                    var fac = sec.Facets[f];
                    if (fac == null || fac.ArmorMax <= 0) continue;
                    string key = (fac.Id ?? "front").Trim().ToLowerInvariant();
                    curByFacet.TryGetValue(key, out int pc);
                    maxByFacet.TryGetValue(key, out int pm);
                    int clamped = Math.Max(0, fac.Armor);
                    curByFacet[key] = pc + clamped;
                    maxByFacet[key] = pm + fac.ArmorMax;
                    allCur += clamped;
                    allMax += fac.ArmorMax;
                }
            }
            var pctByFacet = new Dictionary<string, int>(6, StringComparer.OrdinalIgnoreCase);
            foreach (var kv in maxByFacet)
                pctByFacet[kv.Key] = Math.Max(0, Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt((curByFacet[kv.Key] * 100.0) / kv.Value)));
            return pctByFacet;
        }
    }
}
