using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace TacSim.UI
{
    /// <summary>
    /// The commands of a field (`+field`) and of the rigs of a bay (`+tv`). What the window shows of both is in
    /// `TacSimSquadFeeds.cs`.
    /// </summary>
    public static class TacSimFieldAndRigsCommands
    {
        private static readonly HashSet<string> ValidBearings = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "n", "ne", "e", "se", "s", "sw", "w", "nw"
        };

        private static readonly HashSet<string> ValidBands = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "close", "near", "far", "distant"
        };

        /// <summary>It says that it is a bearing, so inside a field it marks nobody: there a lone N, E, S or W is a party.</summary>
        public static string BuildFieldMarkContactCommand(string bearing, string band = null)
        {
            string b = NormalizeBearing(bearing);
            if (b == null) return null;
            string bd = NormalizeBand(band);
            return bd != null ? $"+field/mark bearing {b} {bd}=hostile" : $"+field/mark bearing {b}=hostile";
        }

        public static string BuildFieldFireContactCommand(string bearing, string band = null)
        {
            string b = NormalizeBearing(bearing);
            if (b == null) return null;
            string bd = NormalizeBand(band);
            return bd != null ? $"+field/fire {b} {bd}" : $"+field/fire {b}";
        }

        /// <summary>It names the field, by its site and its number there, so it marks nobody anywhere else.</summary>
        /// <param name="ordinal">0 when it is not known.</param>
        public static string BuildFieldMarkPartyCommand(string site, long ordinal, string partyLetter, string mark)
        {
            if (site == null || !Regex.IsMatch(site, @"^[a-z0-9_.]+\z") || ordinal < 1) return null;
            if (string.IsNullOrWhiteSpace(partyLetter) || string.IsNullOrWhiteSpace(mark)) return null;
            string p = partyLetter.Trim().ToUpperInvariant();
            if (p.Length != 1 || p[0] < 'A' || p[0] > 'Z') return null;
            string m = mark.Trim().ToLowerInvariant();
            if (m != "hostile" && m != "friendly" && m != "clear") return null;
            return $"+field/mark {site}#{ordinal}/{p}={m}";
        }

        public static string BuildFieldVoidCommand() => "+field/void";

        /// <summary>Signs the lease of a design. The prospecting rig has no word of its own.</summary>
        public static string BuildTvLeaseCommand(string design)
        {
            if (design == null) return "+tv/lease go";
            return Regex.IsMatch(design, @"^[a-z0-9_-]{1,32}\z") ? $"+tv/lease {design} go" : null;
        }

        public static string BuildTvReturnCommand(int slot) => slot < 1 || slot > 8 ? null : $"+tv/{slot} lease return go";

        public static string BuildTvBoardCommand(int slot, bool board)
        {
            if (slot < 1 || slot > 8) return null;
            return board ? $"+tv/{slot} board" : $"+tv/{slot} leave";
        }

        public static string BuildTvPostureCommand(int slot, string posture)
        {
            if (slot < 1 || slot > 8 || string.IsNullOrWhiteSpace(posture)) return null;
            string p = posture.Trim().ToLowerInvariant();
            if (p != "return" && p != "guard" && p != "hold") return null;
            return $"+tv/{slot} posture {p}";
        }

        /// <summary>Signs for the rights that Occator lends with a rig.</summary>
        public static string BuildTvSignLoansCommand(int slot) => slot < 1 || slot > 8 ? null : $"+tv/{slot}/permissions go";

        public static string BuildTvPlanClearCommand(int slot)
        {
            if (slot < 1 || slot > 8) return null;
            return $"+tv/{slot} plan clear";
        }

        public static string BuildTvBayCommand(bool enterBay) => enterBay ? "+tv/bay in" : "+tv/bay out";
        public static string BuildTvQuietCommand(bool quietOn) => quietOn ? "+tv/quiet on" : "+tv/quiet off";

        private static string NormalizeBearing(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string t = raw.Trim().ToLowerInvariant();
            return ValidBearings.Contains(t) ? t : null;
        }

        private static string NormalizeBand(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string t = raw.Trim().ToLowerInvariant();
            return ValidBands.Contains(t) ? t : null;
        }
    }
}
