using System;
using System.Collections.Generic;
using TacSim.Net;

namespace TacSim.Space
{
    public struct SpaceBandDescriptor
    {
        public string BandKey;
        public string ShortCode;
        public string Callout;
        public bool IsExposed;
    }

    public struct SpaceThreatSummary
    {
        public int LiveTorpedoCount;
        public int HostileShipCount;
        public int ReadyOffenseMounts;
        public int DefenseLaserCount;
        public bool ShouldAlertTorpedoes;
    }

    /// <summary>
    /// Pure naval fire-control, salvo command formatting, per-laser mode toggling,
    /// 5-band strike aspect descriptions, and torpedo threat assessment mirroring
    /// `web/src/lib/tacsim/space-fire.ts`.
    /// </summary>
    public static class TacSimSpaceCombatTactics
    {
        public static readonly string[] StrikeBands = { "front", "left", "right", "rear", "top" };

        public static string BuildTorpedoSalvoCommand(string lockId, int salvoCount)
        {
            int count = Math.Max(1, Math.Min(8, salvoCount));
            if (!string.IsNullOrWhiteSpace(lockId) &&
                MushProtocol.TryValidateSafeCommandToken(lockId, out string safeLock, maxLen: 48))
            {
                return count == 1 ? $"+tac/torp {safeLock}" : $"+tac/torp {safeLock}={count}";
            }
            return count == 1 ? "+tac/torp" : $"+tac/torp ={count}";
        }

        public static string BuildMountPrimaryCommand(SpaceMountTelemetry mount, string lockId, int salvoCount)
        {
            if (mount == null) return string.Empty;
            string fam = (mount.Family ?? string.Empty).Trim().ToLowerInvariant();
            string safeLock = string.Empty;
            bool hasSafeLock = !string.IsNullOrWhiteSpace(lockId) &&
                               MushProtocol.TryValidateSafeCommandToken(lockId, out safeLock, maxLen: 48);
            string lockSuffix = hasSafeLock ? " " + safeLock : string.Empty;

            switch (fam)
            {
                case "tubes":
                    return BuildTorpedoSalvoCommand(lockId, salvoCount);
                case "spinal":
                    return "+tac/railgun" + lockSuffix;
                case "point_defence":
                    return "+tac/pdc auto";
                default:
                    if (string.Equals(mount.Mode, "defense", StringComparison.OrdinalIgnoreCase))
                        return BuildLaserModeToggleCommand(mount);
                    return "+tac/beam" + lockSuffix;
            }
        }

        public static string BuildLaserModeToggleCommand(SpaceMountTelemetry mount)
        {
            if (mount == null) return string.Empty;
            if (!string.Equals(mount.Family, "laser", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            if (!MushProtocol.TryValidateSafeCommandToken(mount.Id, out string safeId, maxLen: 48))
                return string.Empty;
            bool isDef = string.Equals(mount.Mode, "defense", StringComparison.OrdinalIgnoreCase);
            return $"+tac/pdc {safeId}={(isDef ? "offense" : "point")}";
        }

        public static string BuildHailCommand(string targetId, string message = null)
        {
            if (!MushProtocol.TryValidateSafeCommandToken(targetId, out string safeTarget, maxLen: 48))
                return string.Empty;
            string cleanMsg = (message ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
            return string.IsNullOrEmpty(cleanMsg)
                ? $"+tac/hail {safeTarget}"
                : $"+tac/hail {safeTarget}={cleanMsg}";
        }

        public static SpaceBandDescriptor DescribeStrikeBand(string facet)
        {
            string key = (facet ?? "front").Trim().ToLowerInvariant();
            switch (key)
            {
                case "rear":
                    return new SpaceBandDescriptor { BandKey = "rear", ShortCode = "AFT", Callout = "Drive / Aft Exposed", IsExposed = true };
                case "left":
                    return new SpaceBandDescriptor { BandKey = "left", ShortCode = "PRT", Callout = "Port Flank", IsExposed = false };
                case "right":
                    return new SpaceBandDescriptor { BandKey = "right", ShortCode = "STB", Callout = "Starboard Flank", IsExposed = false };
                case "top":
                    return new SpaceBandDescriptor { BandKey = "top", ShortCode = "TOP", Callout = "Dorsal Hull", IsExposed = false };
                default:
                    return new SpaceBandDescriptor { BandKey = "front", ShortCode = "BOW", Callout = "Bow Armor", IsExposed = false };
            }
        }

        public static string FormatFiveBandStripRich(string activeFacet)
        {
            string norm = (activeFacet ?? "front").Trim().ToLowerInvariant();
            string[] labels = { "F", "L", "R", "A", "T" };
            var parts = new string[StrikeBands.Length];
            for (int i = 0; i < StrikeBands.Length; i++)
            {
                bool active = string.Equals(StrikeBands[i], norm, StringComparison.Ordinal);
                if (active)
                {
                    string col = StrikeBands[i] == "rear" ? "#66FF99" : "#FFCC55";
                    parts[i] = $"<color={col}><b>[{labels[i]}]</b></color>";
                }
                else
                {
                    parts[i] = $"<color=#667B90>{labels[i]}</color>";
                }
            }
            return string.Join(" ", parts);
        }

        public static SpaceThreatSummary EvaluateThreatSummary(
            IReadOnlyList<OrbitalRadarBlip> blips,
            int liveTorpedoMarkers,
            IReadOnlyList<SpaceMountTelemetry> mounts)
        {
            int torpBlips = 0;
            int hostiles = 0;
            if (blips != null)
            {
                for (int i = 0; i < blips.Count; i++)
                {
                    if (blips[i].IsTorpedo) torpBlips++;
                    else if (blips[i].IsHostile) hostiles++;
                }
            }
            int torps = Math.Max(Math.Max(0, liveTorpedoMarkers), torpBlips);

            int readyOffense = 0;
            int defLasers = 0;
            if (mounts != null)
            {
                for (int i = 0; i < mounts.Count; i++)
                {
                    var m = mounts[i];
                    if (m == null) continue;
                    bool isDef = string.Equals(m.Mode, "defense", StringComparison.OrdinalIgnoreCase);
                    if (string.Equals(m.Family, "laser", StringComparison.OrdinalIgnoreCase) && isDef)
                        defLasers++;
                    else if (string.Equals(m.State, "ready", StringComparison.OrdinalIgnoreCase))
                        readyOffense++;
                }
            }

            return new SpaceThreatSummary
            {
                LiveTorpedoCount = torps,
                HostileShipCount = hostiles,
                ReadyOffenseMounts = readyOffense,
                DefenseLaserCount = defLasers,
                ShouldAlertTorpedoes = torps > 0
            };
        }
    }
}
