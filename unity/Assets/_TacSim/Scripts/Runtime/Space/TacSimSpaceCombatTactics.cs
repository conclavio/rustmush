using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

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

    public struct SpaceCombatEventItem
    {
        public string Kind;     // "beam" | "railgun" | "torpedo" | "pdc" | "impact" | "report" | "lock" | "picket" | "warning" | "helm"
        public string ToneHex;  // Unity rich text hex color
        public string Tag;      // Short badge text
        public string Summary;  // Concise engagement line
        public string TargetId; // The contact that the row can lock
        public bool IsKill;     // On an "impact": the shot put the target out of the fight
    }

    /// <summary>A row of `space.cockpit.combat`: what the crew was told of one shot (Q-53-16).</summary>
    public struct SpaceCombatRow
    {
        public long Seq;
        public string Kind;      // "launch" | "hit" | "intercept" | "disabled"
        public string Arm;       // "torpedo" | "laser" | "railgun", or empty
        public int Count;
        public string ShooterId; // Empty when the crew cannot know it
        public bool ByOwnShip;
        public string TargetId;
        public bool AtOwnShip;
        public string StoppedBy; // What of the player's own ship stopped the torpedo, or empty
        public string Text;

        public static List<SpaceCombatRow> Read(JsonNode frame)
        {
            var rows = new List<SpaceCombatRow>();
            JsonNode list = frame != null ? frame["combat"] : JsonNode.Null;
            for (int i = 0; list.IsArray && i < list.Count; i++)
            {
                JsonNode row = list[i], shooter = row["shooter"], target = row["target"];
                if (!row["seq"].IsNumber || string.IsNullOrEmpty(row.Str("text", string.Empty))) continue;
                rows.Add(new SpaceCombatRow
                {
                    Seq = row.Long("seq"),
                    Kind = row.Str("kind", string.Empty),
                    Arm = row.Str("arm", string.Empty),
                    Count = Math.Max(1, row.Int("count", 1)),
                    ShooterId = shooter.Str("id", string.Empty),
                    ByOwnShip = shooter.Bool("you"),
                    TargetId = target.Str("id", string.Empty),
                    AtOwnShip = target.Bool("you"),
                    StoppedBy = row.Str("stopped_by", string.Empty),
                    Text = row.Str("text", string.Empty)
                });
            }
            return rows;
        }

        /// <summary>
        /// The log's event of the row. "beam" (a laser shot that landed), "railgun", "torpedo", "impact" and "pdc"
        /// are what the player's own ship did, "warning" is what was done to it, and "report" is what the crew saw
        /// besides. The web's `combatRowEvent` holds the same rule.
        /// </summary>
        public SpaceCombatEventItem ToEvent()
        {
            var (kind, tag, tone) = Kind switch
            {
                "launch" when !ByOwnShip => ("report", AtOwnShip ? "INCOMING" : "LAUNCH", "#FFCC55"),
                "launch" when Arm == "railgun" => ("railgun", "RAIL", "#66DDFF"),
                "launch" => ("torpedo", "TORP", "#FF9944"),
                "intercept" when !string.IsNullOrEmpty(StoppedBy) => ("pdc", "PDC", "#55EEFF"),
                "intercept" => ("report", "STOPPED", "#88CCEE"),
                "hit" when AtOwnShip => ("warning", "HIT TAKEN", "#FF6677"),
                "hit" when !ByOwnShip => ("report", "HIT", "#88CCEE"),
                "hit" when Arm == "laser" => ("beam", "LASER HIT", "#FF6677"),
                "hit" => ("impact", "HIT", "#FFEE66"),
                "disabled" when AtOwnShip => ("warning", "DISABLED", "#FF6677"),
                "disabled" when ByOwnShip => ("impact", "DISABLED", "#66EEAA"),
                "disabled" => ("report", "DISABLED", "#88CCEE"),
                _ => ("report", "TAC", "#88CCEE")
            };
            return new SpaceCombatEventItem
            {
                Kind = kind,
                Tag = tag,
                ToneHex = tone,
                Summary = Text,
                TargetId = AtOwnShip ? ShooterId : TargetId,
                IsKill = kind == "impact" && Kind == "disabled"
            };
        }
    }

    /// <summary>The count of the player's own fight, from the combat rows and from nothing else.</summary>
    public struct SpaceCombatTally
    {
        public int Fired;    // Laser shots and railgun rounds
        public int Salvos;   // Torpedo salvos
        public int Hits;
        public int Stopped;  // Torpedoes that the ship stopped
        public int Disabled; // Ships that a shot of the player's own ship put out of the fight
        public int Taken;    // Hits on the player's own ship

        /// <summary>A laser shot lands at once, so its hit row is also the row of its launch.</summary>
        public void Add(SpaceCombatRow row)
        {
            if (row.Kind == "intercept" && !string.IsNullOrEmpty(row.StoppedBy)) Stopped += row.Count;
            else if (row.Kind == "hit" && row.AtOwnShip) Taken += row.Count;
            else if (row.Kind == "hit" && row.ByOwnShip)
            {
                Hits += row.Count;
                if (row.Arm == "laser") Fired += row.Count;
            }
            else if (row.Kind == "launch" && row.ByOwnShip)
            {
                if (row.Arm == "torpedo") Salvos++;
                else Fired += row.Count;
            }
            else if (row.Kind == "disabled" && row.ByOwnShip && !row.AtOwnShip) Disabled++;
        }

        /// <summary>`3 Fired · 1 Salvo · 2 Hits`, or empty.</summary>
        public override string ToString()
        {
            var parts = new List<string>(6);
            void Part(int n, string word) { if (n > 0) parts.Add($"{n} {word}"); }
            Part(Fired, "Fired");
            Part(Salvos, Salvos == 1 ? "Salvo" : "Salvos");
            Part(Hits, Hits == 1 ? "Hit" : "Hits");
            Part(Stopped, "Stopped");
            Part(Disabled, "Disabled");
            Part(Taken, "Taken");
            return string.Join(" · ", parts);
        }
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

        public static string BuildRollManeuverCommand(int rollDeg)
        {
            int clamped = Math.Max(-180, Math.Min(180, rollDeg));
            return $"+helm/roll {clamped}";
        }

        /// <summary>
        /// Review B-06: Server refuses `+helm/burn` inside an active space bubble; use `+helm/thrust` in bubble
        /// combat and `+helm/burn` in decoupled free flight. `way` is `ahead`, `astern`, `port`, `starboard`,
        /// `up` or `down`: the server turns the word with the ship (Q-53-15). A burn also takes `brake`,
        /// against her course.
        /// </summary>
        public static string BuildSpaceManeuverCommand(string way, bool inFreeFlight) =>
            inFreeFlight ? $"+helm/burn 5,{way} 10" : $"+helm/thrust 500,{way}";

        /// <summary>
        /// Half thrust against the ship's own velocity in the bubble, or thrust off when the ship is at rest.
        /// `ownVelocityUnityMps` is `SpaceFlightController.OwnVelocityUnityMps` (map x is its z, y its x, z its y).
        /// </summary>
        public static string BuildBubbleBrakeCommand(Vector3 ownVelocityUnityMps)
        {
            double mag = ownVelocityUnityMps.magnitude;
            if (mag < 1.0)
                return "+helm/thrust 0";
            int Against(float mps) => (int)Math.Round(-mps * 1000.0 / mag);
            return $"+helm/thrust 500,{Against(ownVelocityUnityMps.z)},{Against(ownVelocityUnityMps.x)},{Against(ownVelocityUnityMps.y)}";
        }

        /// <summary>
        /// Review B-196 / B-30: Mirrors `BridgeRole::channel_names` in `crates/tacsim/src/space/commands.rs`.
        /// The station `none` controls nothing. Before a frame says which one the player holds, all are open.
        /// </summary>
        public static bool BridgeSeatHasChannel(string seat, string channel)
        {
            string norm = (seat ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(norm) || norm == "command") return true;
            string ch = (channel ?? string.Empty).Trim().ToLowerInvariant();
            if (norm == "helm") return ch == "movement";
            if (norm == "tactical") return ch == "sensors" || ch == "fire";
            if (norm == "ew") return ch == "sensors";
            if (norm == "engineering") return ch == "damage_control";
            if (norm == "flight_ops") return ch == "flight_ops";
            return false;
        }

        public static string BuildSalvageTowCommand(string targetId, bool release = false)
        {
            if (release) return "+helm/tow release";
            if (!string.IsNullOrWhiteSpace(targetId))
            {
                string trimmed = targetId.Trim();
                bool hashPrefix = false;
                if (trimmed.StartsWith("#", StringComparison.Ordinal) && trimmed.Length > 1)
                {
                    hashPrefix = true;
                    trimmed = trimmed.Substring(1);
                }
                else if (trimmed.StartsWith("hull.", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 5)
                {
                    hashPrefix = true;
                    trimmed = trimmed.Substring(5);
                }
                else if (trimmed.StartsWith("ship.", StringComparison.OrdinalIgnoreCase) && trimmed.Length > 5)
                {
                    hashPrefix = true;
                    trimmed = trimmed.Substring(5);
                }
                if (MushProtocol.TryValidateSafeCommandToken(trimmed, out string safeTarget, maxLen: 48))
                    return hashPrefix ? $"+helm/tow #{safeTarget}" : $"+helm/tow {safeTarget}";
            }
            return "+helm/tow";
        }

        public static string BuildAttitudeSlewCommand(int yawDeg, int pitchDeg)
        {
            int yaw = ((yawDeg % 360) + 360) % 360;
            int pitch = Math.Max(-90, Math.Min(90, pitchDeg));
            return $"+helm/heading {yaw},{pitch}";
        }

        public static string FormatCombatReadinessBadge(IReadOnlyList<SpaceMountTelemetry> mounts)
        {
            if (mounts == null || mounts.Count == 0) return "UNARMED";
            int ready = 0;
            int defLasers = 0;
            int torps = 0;
            int slugs = 0;
            int minCycleMs = int.MaxValue;
            for (int i = 0; i < mounts.Count; i++)
            {
                var m = mounts[i];
                if (m == null) continue;
                bool isDef = string.Equals(m.Mode, "defense", StringComparison.OrdinalIgnoreCase);
                bool isPdc = string.Equals(m.Family, "point_defence", StringComparison.OrdinalIgnoreCase);
                if (string.Equals(m.Family, "laser", StringComparison.OrdinalIgnoreCase) && isDef)
                    defLasers++;
                else if (!isPdc && string.Equals(m.State, "ready", StringComparison.OrdinalIgnoreCase) && m.Rounds != 0)
                    ready++;
                else if (!isPdc && string.Equals(m.State, "cycling", StringComparison.OrdinalIgnoreCase) && m.Rounds != 0 && m.ReadyInMs > 0 && m.ReadyInMs < minCycleMs)
                    minCycleMs = m.ReadyInMs;
                if (string.Equals(m.Family, "tubes", StringComparison.OrdinalIgnoreCase) && m.Rounds > 0)
                    torps += m.Rounds;
                else if (string.Equals(m.Family, "spinal", StringComparison.OrdinalIgnoreCase) && m.Rounds > 0)
                    slugs += m.Rounds;
            }
            var parts = new List<string>(5) { $"{ready}/{mounts.Count} RDY" };
            if (ready == 0 && minCycleMs < int.MaxValue) parts.Add($"NEXT {minCycleMs / 1000f:0.0}s");
            if (defLasers > 0) parts.Add($"{defLasers} DEF");
            if (torps > 0) parts.Add($"{torps} TORP");
            if (slugs > 0) parts.Add($"{slugs} RAIL");
            return string.Join(" · ", parts);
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
                    if (blips[i].IsTorpedo)
                    {
                        if (!blips[i].IsFriendly) torpBlips++;
                    }
                    else if (blips[i].IsHostile && !blips[i].IsDerelict) hostiles++;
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
                    bool isPdc = string.Equals(m.Family, "point_defence", StringComparison.OrdinalIgnoreCase);
                    if (string.Equals(m.Family, "laser", StringComparison.OrdinalIgnoreCase) && isDef)
                        defLasers++;
                    else if (!isPdc && string.Equals(m.State, "ready", StringComparison.OrdinalIgnoreCase) && m.Rounds != 0)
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

        private static string ExtractBacktickToken(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            int first = text.IndexOf('`');
            if (first < 0) return string.Empty;
            int second = text.IndexOf('`', first + 1);
            if (second <= first + 1) return string.Empty;
            return text.Substring(first + 1, second - first - 1).Trim();
        }

        private static string Truncate(string text, int maxLen)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxLen) return text ?? string.Empty;
            return text.Substring(0, maxLen - 1).TrimEnd() + "…";
        }

        // What the server says of a customs picket or an interdiction. From the start of the line, because another
        // ship's hail may carry any words.
        private static readonly Regex RxPicketLine = new Regex(
            @"^\[SPACE\] (?:Interdiction contact |Drive offline; hull adrift|Backup mind: heaving to for the customs picket)|" +
            @"^(?:\d\d:\d\d UTC )?\[PICKET\] |" +
            @"^\[RADIO [^\]]*\] Republic Customs Corvette: ""Heave-to under |" +
            @"^Must heave-to under .* before submitting to customs inspection|^Republic Customs ");
        private static readonly Regex RxPicketWarn = new Regex("heave-to under|not cleared", RegexOptions.IgnoreCase);
        private static readonly Regex RxContactLine = new Regex(@"^\[SPACE\] (?:Interdiction|Drive offline)");
        private static readonly Regex RxLineTag = new Regex(@"^\[[^\]]*\] ");
        private static readonly Regex RxCorvetteId = new Regex(@"Corvette `([^`]+)`");

        /// <summary>
        /// Makes the log row of a customs or interdiction line. The banner does not read it: it follows
        /// `space.cockpit.picket` (B-116). The web's `parsePicketEvent` holds the same rule.
        /// </summary>
        public static bool TryParsePicketEvent(string plainLine, out SpaceCombatEventItem ev)
        {
            ev = default;
            string line = (plainLine ?? string.Empty).Trim();
            if (!RxPicketLine.IsMatch(line)) return false;
            ev = new SpaceCombatEventItem
            {
                Kind = "picket",
                ToneHex = RxPicketWarn.IsMatch(line) ? "#FFCC55" : "#88CCEE",
                Tag = RxContactLine.IsMatch(line) ? "CONTACT" : "PICKET",
                Summary = Truncate(RxLineTag.Replace(line, string.Empty).Replace("`", string.Empty), 56),
                TargetId = RxCorvetteId.Match(line).Groups[1].Value
            };
            return true;
        }

        /// <summary>The words of the customs banner for a ship that a picket holds.</summary>
        public static string FormatPicketBanner(string pending) => pending switch
        {
            "submit" => "PICKET: Inspection ordered: hold your heave-to",
            "run" => "PICKET: Run ordered: the corvette is logging it",
            _ => "PICKET: Heave to under 10 m/s and submit"
        };

        /// <summary>
        /// Makes the log's event of a line that answers an order: a refused shot, a lock, a point defense mode, a
        /// guidance mode. No line says what a shot did. The rows of the frame do (<see cref="SpaceCombatRow"/>).
        /// </summary>
        public static bool TryParseSpaceCombatEvent(string plainLine, out SpaceCombatEventItem ev)
        {
            ev = default;
            if (string.IsNullOrWhiteSpace(plainLine)) return false;
            string line = plainLine.Trim();
            string low = line.ToLowerInvariant();
            string target = ExtractBacktickToken(line);

            if (low.Contains("pdc auto-intercept"))
            {
                ev = new SpaceCombatEventItem
                {
                    Kind = "pdc",
                    ToneHex = "#55EEFF",
                    Tag = "PDC",
                    Summary = Truncate(line.Replace("`", string.Empty), 56),
                    TargetId = target
                };
                return true;
            }
            if (low.StartsWith("no torpedo left", StringComparison.Ordinal) || low.StartsWith("no round left", StringComparison.Ordinal) ||
                low.StartsWith("no laser fired", StringComparison.Ordinal))
            {
                ev = new SpaceCombatEventItem
                {
                    Kind = "warning",
                    ToneHex = "#FFCC55",
                    Tag = "HOLD",
                    Summary = Truncate(line.Replace("`", string.Empty), 56),
                    TargetId = target
                };
                return true;
            }
            if (low.Contains("target lock acquired") || low.Contains("target lock cleared"))
            {
                ev = new SpaceCombatEventItem
                {
                    Kind = "lock",
                    ToneHex = "#FFEE66",
                    Tag = "LOCK",
                    Summary = Truncate(line.Replace("`", string.Empty), 56),
                    TargetId = target
                };
                return true;
            }
            if (TryParsePicketEvent(line, out ev))
                return true;
            if (low.StartsWith("emcon posture set:", StringComparison.Ordinal) || low.StartsWith("helm guidance mode set:", StringComparison.Ordinal))
            {
                ev = new SpaceCombatEventItem
                {
                    Kind = "helm",
                    ToneHex = "#88CCEE",
                    Tag = "HELM",
                    Summary = Truncate(line.Replace("`", string.Empty), 56),
                    TargetId = string.Empty
                };
                return true;
            }
            return false;
        }

        public static string FormatDockingClosureAlert(long closureMmps, long rangeZMm)
        {
            if (closureMmps <= DockingClientSession.GateClosureMaxMmps)
                return string.Empty;
            if (rangeZMm <= 1200)
                return "COLLAR SCRAPE RISK — BRAKE [F]";
            return "OVER-SPEED CLOSURE — BRAKE [F]";
        }

        public static string FormatDockingGuidanceHint(
            bool lateralOk,
            bool attitudeOk,
            bool rollOk,
            bool closureOk,
            bool allGreen,
            long closureMmps,
            long rangeZMm,
            bool includeEtaPrefix = true)
        {
            string etaPrefix = (includeEtaPrefix && closureMmps > 20 && rangeZMm > 0)
                ? $"ETA {(rangeZMm / (double)closureMmps):0.0}s · "
                : string.Empty;
            if (closureMmps > DockingClientSession.GateClosureMaxMmps)
                return $"{etaPrefix}BRAKE CLOSURE [F]";
            if (!lateralOk)
                return $"{etaPrefix}CENTER LATERAL [W/A/S/D]";
            if (!attitudeOk)
                return $"{etaPrefix}ALIGN ATTITUDE [ARROWS]";
            if (!rollOk)
                return $"{etaPrefix}LEVEL ROLL [Q/E]";
            if (!closureOk && closureMmps < DockingClientSession.GateClosureMinMmps)
                return $"{etaPrefix}ADD CLOSURE [R]";
            if (allGreen)
                return $"{etaPrefix}READY FOR CAPTURE!";
            return $"{etaPrefix}HOLD ALIGNMENT";
        }

        public static string ResolveSpaceCombatHotkeyCommand(
            string actionKey,
            string lockedShipId,
            int salvoCount,
            bool shiftHeld,
            string currentPdcMode = null)
        {
            switch ((actionKey ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "beam":
                    return "+tac/beam";
                case "torp":
                    return BuildTorpedoSalvoCommand(lockedShipId, salvoCount);
                case "railgun":
                    return "+tac/railgun";
                case "scan":
                    return "+tac/scan";
                case "pdc":
                    if (shiftHeld) return "+tac/pdc auto";
                    if (!string.IsNullOrWhiteSpace(currentPdcMode))
                        return string.Equals(currentPdcMode.Trim(), "AUTO", StringComparison.OrdinalIgnoreCase)
                            ? "+tac/pdc manual"
                            : "+tac/pdc auto";
                    return "+tac/pdc manual";
                default:
                    return string.Empty;
            }
        }

        public static string BuildAutopilotCommand(string dest)
        {
            string raw = (dest ?? string.Empty).Trim().ToLowerInvariant();
            if (!MushProtocol.TryValidateSafeCommandToken(raw, out string safeDest))
                safeDest = "ceres";
            return $"+helm/autopilot {safeDest}";
        }

        public static string BuildMineContestCommand(string rockId)
        {
            if (!MushProtocol.TryValidateSafeCommandToken(rockId, out string safeRock))
                return "+mine/status";
            return $"+mine/contest {safeRock.ToUpperInvariant()}";
        }

        public static string PickBestSpaceTarget(IReadOnlyList<OrbitalRadarBlip> blips)
        {
            if (blips == null || blips.Count == 0) return string.Empty;
            string bestHostileId = string.Empty;
            double bestHostileKm = double.MaxValue;
            string bestShipId = string.Empty;
            double bestShipKm = double.MaxValue;
            string bestDerelictId = string.Empty;
            double bestDerelictKm = double.MaxValue;
            for (int i = 0; i < blips.Count; i++)
            {
                var b = blips[i];
                if (b.IsTorpedo || b.IsRock || string.IsNullOrEmpty(b.Id)) continue;
                if (b.IsDerelict)
                {
                    if (b.RangeKm < bestDerelictKm)
                    {
                        bestDerelictKm = b.RangeKm;
                        bestDerelictId = b.Id;
                    }
                    continue;
                }
                if (b.IsHostile && b.RangeKm < bestHostileKm)
                {
                    bestHostileKm = b.RangeKm;
                    bestHostileId = b.Id;
                }
                if (!b.IsFriendly && b.RangeKm < bestShipKm)
                {
                    bestShipKm = b.RangeKm;
                    bestShipId = b.Id;
                }
            }
            if (!string.IsNullOrEmpty(bestHostileId)) return bestHostileId;
            if (!string.IsNullOrEmpty(bestShipId)) return bestShipId;
            return bestDerelictId;
        }

        public static float ComputeMountMagazineFraction(SpaceMountTelemetry m)
        {
            if (m == null || m.Rounds < 0 || m.RoundsMax <= 0)
                return -1f;
            float frac = (float)m.Rounds / m.RoundsMax;
            if (frac < 0f) return 0f;
            if (frac > 1f) return 1f;
            return frac;
        }

        public static float ComputeMountCooldownFraction(SpaceMountTelemetry m, int referenceCycleMs = 0)
        {
            if (m == null || m.Rounds == 0 || !string.Equals(m.State, "cycling", StringComparison.OrdinalIgnoreCase) || m.ReadyInMs <= 0)
                return -1f;
            int defaultMs = (m.Family ?? "laser").ToLowerInvariant() switch
            {
                "tubes" => 8000,
                "spinal" => 10000,
                "point_defence" => 3000,
                _ => 4000
            };
            int denom = Math.Max(referenceCycleMs > 0 ? referenceCycleMs : defaultMs, m.ReadyInMs);
            float frac = (float)m.ReadyInMs / denom;
            if (frac < 0.02f) return 0.02f;
            if (frac > 1f) return 1f;
            return frac;
        }

        public static string FormatSpaceVitalsRich(
            int hullPct,
            int heatPermille,
            int deltaVMps,
            string pdcMode,
            double pdcRangeKm = 0.0)
        {
            int safeHull = Math.Max(0, Math.Min(100, hullPct));
            int safeHeatPct = Math.Max(0, Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt(Math.Max(0, Math.Min(1000, heatPermille)) / 10.0)));
            int safeDv = Math.Max(0, deltaVMps);
            string hullCol = safeHull < 30 ? "#FF5555" : (safeHull < 60 ? "#FFCC55" : "#66FFAA");
            string heatCol = safeHeatPct >= 85 ? "#FF5555" : (safeHeatPct >= 65 ? "#FFBB44" : "#66DDFF");
            string dvCol = safeDv < 100 ? "#FFCC55" : "#BAE6FD";
            string pdcClean = (pdcMode ?? string.Empty).Trim().ToUpperInvariant();
            string pdcRangeTag = pdcRangeKm > 0.05 ? $" ({pdcRangeKm:0.#} km)" : string.Empty;
            string pdcPart = !string.IsNullOrEmpty(pdcClean)
                ? $"  ·  PDC <color={(pdcClean == "AUTO" ? "#66FFAA" : "#FFCC55")}><b>{MushProtocol.EscapeUnityRichText(pdcClean)}</b></color>{pdcRangeTag}"
                : (pdcRangeKm > 0.05 ? $"  ·  PDC <color=#66DDFF><b>{pdcRangeKm:0.#} km</b></color>" : string.Empty);
            return $"HULL <color={hullCol}><b>{safeHull}%</b></color>  ·  HEAT <color={heatCol}><b>{safeHeatPct}%</b></color>  ·  dV <color={dvCol}><b>{safeDv} m/s</b></color>{pdcPart}";
        }

        public static string FormatTorpedoAlertHeadline(
            int torpedoCount,
            int minTtiSeconds,
            string pdcMode = null,
            int inPdcRangeCount = 0,
            double nearestKm = -1.0,
            int offenseLasersIdleCount = 0)
        {
            int count = Math.Max(0, torpedoCount);
            string pdcUp = (pdcMode ?? string.Empty).Trim().ToUpperInvariant();
            string rangePart = nearestKm >= 0.0 ? $" · {nearestKm:0.0} km" : string.Empty;
            string pdcInPart = inPdcRangeCount > 0 ? $" · IN PDC ({inPdcRangeCount})" : string.Empty;
            string pdcWarn = (pdcUp == "MAN" || pdcUp == "MANUAL")
                ? " · PDC MANUAL!"
                : string.Empty;
            string laserWarn = offenseLasersIdleCount > 0 ? $" · 0 DEF LASERS ({offenseLasersIdleCount} OFF)" : string.Empty;
            if (minTtiSeconds >= 0)
                return $"INCOMING TORPEDOES ({count}) · TTI {minTtiSeconds}s{rangePart}{pdcInPart}{pdcWarn}{laserWarn}";
            return $"INCOMING TORPEDOES ({count}){rangePart}{pdcInPart}{pdcWarn}{laserWarn}";
        }

        public static string FormatSpaceAttitudeBadge(float yawDeg, float pitchDeg, float rollDeg, float speedMps)
        {
            int yaw = (((int)Math.Round(yawDeg) % 360) + 360) % 360;
            int pitch = Math.Max(-90, Math.Min(90, (int)Math.Round(pitchDeg)));
            int roll = Math.Max(-180, Math.Min(180, (int)Math.Round(rollDeg)));
            int speed = Math.Max(0, (int)Math.Round(speedMps));
            string pitchSign = pitch >= 0 ? $"+{pitch}" : pitch.ToString();
            return $"HDG {yaw:000}° · PIT {pitchSign}° · ROL {roll}° · {speed} m/s";
        }

        public static int ComputeClosingSpeedMps(
            double dxKm,
            double dyKm,
            double dzKm,
            double dvxKms,
            double dvyKms,
            double dvzKms)
        {
            double distKm = Math.Sqrt(dxKm * dxKm + dyKm * dyKm + dzKm * dzKm);
            if (double.IsNaN(distKm) || double.IsInfinity(distKm) || distKm < 1e-6)
                return 0;
            double alongKms = (dvxKms * dxKm + dvyKms * dyKm + dvzKms * dzKm) / distKm;
            return (int)Math.Round(-alongKms * 1000.0);
        }

        public static string FormatClosingSpeedRich(int closingMps)
        {
            if (closingMps == 0) return string.Empty;
            return closingMps > 0
                ? $"<color=#FFBB44><b>CLOSING +{closingMps} m/s</b></color>"
                : $"<color=#77CCEE>OPENING {closingMps} m/s</color>";
        }

        public static int ComputeProgradeAngleDeg(
            float yawDeg,
            float pitchDeg,
            float progradeBearingDeg,
            float progradePitchDeg)
        {
            const double deg2rad = Math.PI / 180.0;
            double p1 = pitchDeg * deg2rad;
            double p2 = progradePitchDeg * deg2rad;
            double db = (yawDeg - progradeBearingDeg) * deg2rad;
            double cosTheta = Math.Sin(p1) * Math.Sin(p2) + Math.Cos(p1) * Math.Cos(p2) * Math.Cos(db);
            if (cosTheta < -1.0) cosTheta = -1.0;
            else if (cosTheta > 1.0) cosTheta = 1.0;
            return (int)Math.Round(Math.Acos(cosTheta) * (180.0 / Math.PI));
        }

        public static string FormatProgradeAlignmentRich(
            float yawDeg,
            float pitchDeg,
            float progradeBearingDeg,
            float progradePitchDeg,
            float speedMps)
        {
            if (speedMps <= 0.5f) return string.Empty;
            int angle = ComputeProgradeAngleDeg(yawDeg, pitchDeg, progradeBearingDeg, progradePitchDeg);
            if (angle <= 15)
                return "<color=#66FFAA><b>PROGRADE</b></color>";
            if (angle >= 165)
                return "<color=#FFCC55><b>RETROGRADE</b></color>";
            return $"<color=#99DDFF>OFF-AXIS {angle}°</color>";
        }

        public static string FormatContactBurnCompact(float accelMps2)
        {
            if (float.IsNaN(accelMps2) || float.IsInfinity(accelMps2) || accelMps2 < 0.5f)
                return string.Empty;
            float g = accelMps2 / 9.81f;
            return $"{g:0.0}G";
        }

        public static string FormatContactBurnRich(float accelMps2)
        {
            string compact = FormatContactBurnCompact(accelMps2);
            if (string.IsNullOrEmpty(compact)) return string.Empty;
            return $"<color=#FF9944><b>BURN {compact}</b></color>";
        }

        public static bool TryComputeBearingPitchDeg(
            double dxKm,
            double dyKm,
            double dzKm,
            out int bearingDeg,
            out int pitchDeg)
        {
            bearingDeg = 0;
            pitchDeg = 0;
            double horiz = Math.Sqrt(dxKm * dxKm + dyKm * dyKm);
            if (double.IsNaN(horiz) || double.IsInfinity(horiz) || double.IsNaN(dzKm) || double.IsInfinity(dzKm) ||
                (horiz < 1e-6 && Math.Abs(dzKm) < 1e-6))
            {
                return false;
            }
            double b = Math.Atan2(dyKm, dxKm) * (180.0 / Math.PI);
            bearingDeg = (((int)Math.Round(b) % 360) + 360) % 360;
            double p = Math.Atan2(dzKm, Math.Max(1e-6, horiz)) * (180.0 / Math.PI);
            pitchDeg = Math.Max(-90, Math.Min(90, (int)Math.Round(p)));
            return true;
        }

        public static string FormatSpinalAlignmentRich(
            float shipYawDeg,
            float shipPitchDeg,
            int targetBearingDeg,
            int targetPitchDeg)
        {
            int angle = ComputeProgradeAngleDeg(shipYawDeg, shipPitchDeg, targetBearingDeg, targetPitchDeg);
            if (angle <= 5)
                return "<color=#55FF99><b>SPINAL ALIGNED</b></color>";
            if (angle <= 20)
                return $"<color=#FFCC55><b>SLEW {angle}°</b></color>";
            return $"<color=#99CCEE>OFF-TGT {angle}°</color>";
        }

        public static string FormatClosureEtaCompact(double rangeMeters, int closingMps)
        {
            if (double.IsNaN(rangeMeters) || double.IsInfinity(rangeMeters) || rangeMeters <= 0.0 || closingMps < 10)
                return string.Empty;
            int secs = (int)Math.Round(rangeMeters / closingMps);
            if (secs <= 0 || secs > 999)
                return string.Empty;
            if (secs >= 60)
            {
                int m = secs / 60;
                int rem = secs % 60;
                return $"T-{m}m {rem:00}s";
            }
            return $"T-{secs}s";
        }

        public struct SpaceCombatAlertItem
        {
            public string Id;
            public bool IsDanger;
            public string Label;
            public string Detail;
            public bool OfferCutThrust;
        }

        public static List<SpaceCombatAlertItem> EvaluateSpaceCombatAlerts(
            bool hasHullVitals,
            int hullPct,
            int heatPermille,
            int deltaVMps,
            IReadOnlyList<SpaceMountTelemetry> mounts)
        {
            var alerts = new List<SpaceCombatAlertItem>(4);
            if (hasHullVitals)
            {
                if (hullPct <= 0)
                {
                    alerts.Add(new SpaceCombatAlertItem
                    {
                        Id = "hull_critical",
                        IsDanger = true,
                        Label = "HULL WRECKED",
                        Detail = "0% — SYSTEMS OFFLINE",
                        OfferCutThrust = false
                    });
                    return alerts;
                }
                if (hullPct < 30)
                {
                    alerts.Add(new SpaceCombatAlertItem
                    {
                        Id = "hull_critical",
                        IsDanger = true,
                        Label = "HULL CRITICAL",
                        Detail = $"{Math.Max(0, hullPct)}%"
                    });
                }
                if (heatPermille >= 850)
                {
                    int heatPct = Math.Max(0, Math.Min(100, TacSimTradeAndShipState.RoundHalfUpInt(heatPermille / 10.0)));
                    alerts.Add(new SpaceCombatAlertItem
                    {
                        Id = "heat_critical",
                        IsDanger = heatPermille >= 950,
                        Label = "THERMAL OVERLOAD",
                        Detail = $"{heatPct}%",
                        OfferCutThrust = true
                    });
                }
                if (deltaVMps <= 0)
                {
                    alerts.Add(new SpaceCombatAlertItem
                    {
                        Id = "low_dv",
                        IsDanger = true,
                        Label = "PROPELLANT EXHAUSTED",
                        Detail = "0 m/s",
                        OfferCutThrust = true
                    });
                }
                else if (deltaVMps < 35)
                {
                    alerts.Add(new SpaceCombatAlertItem
                    {
                        Id = "low_dv",
                        IsDanger = true,
                        Label = "BINGO DELTA-V",
                        Detail = $"{deltaVMps} m/s",
                        OfferCutThrust = true
                    });
                }
                else if (deltaVMps < 100)
                {
                    alerts.Add(new SpaceCombatAlertItem
                    {
                        Id = "low_dv",
                        IsDanger = false,
                        Label = "LOW DELTA-V",
                        Detail = $"{deltaVMps} m/s"
                    });
                }
            }

            if (mounts != null)
            {
                var down = new List<string>(2);
                var hot = new List<string>(2);
                var dry = new List<string>(2);
                var low = new List<string>(2);
                for (int i = 0; i < mounts.Count; i++)
                {
                    var m = mounts[i];
                    if (m == null) continue;
                    string st = (m.State ?? string.Empty).Trim().ToLowerInvariant();
                    if (st == "down")
                    {
                        if (down.Count < 2) down.Add((m.Id ?? "MNT").ToUpperInvariant());
                    }
                    else if (st == "empty" || m.Rounds == 0)
                    {
                        if (dry.Count < 2) dry.Add((m.Id ?? "MNT").ToUpperInvariant());
                    }
                    else if (st == "too_hot")
                    {
                        if (hot.Count < 2) hot.Add((m.Id ?? "MNT").ToUpperInvariant());
                    }
                    else if (m.RoundsMax > 0 && m.Rounds > 0 && m.Rounds * 4 <= m.RoundsMax)
                    {
                        if (low.Count < 2) low.Add($"{(m.Id ?? "MNT").ToUpperInvariant()} ({m.Rounds}/{m.RoundsMax})");
                    }
                }
                if (down.Count > 0)
                {
                    alerts.Add(new SpaceCombatAlertItem
                    {
                        Id = "mounts_down",
                        IsDanger = true,
                        Label = "MOUNT DOWN",
                        Detail = string.Join(", ", down)
                    });
                }
                if (hot.Count > 0)
                {
                    alerts.Add(new SpaceCombatAlertItem
                    {
                        Id = "mounts_hot",
                        IsDanger = false,
                        Label = "MOUNTS HOT",
                        Detail = string.Join(", ", hot),
                        OfferCutThrust = true
                    });
                }
                if (dry.Count > 0)
                {
                    alerts.Add(new SpaceCombatAlertItem
                    {
                        Id = "mounts_dry",
                        IsDanger = false,
                        Label = "ORDNANCE DRY",
                        Detail = string.Join(", ", dry)
                    });
                }
                else if (low.Count > 0)
                {
                    alerts.Add(new SpaceCombatAlertItem
                    {
                        Id = "mounts_low",
                        IsDanger = false,
                        Label = "LOW ORDNANCE",
                        Detail = string.Join(", ", low)
                    });
                }
            }

            return alerts;
        }

        public static string[] BuildSpaceDoctrinePresetCommands(string preset)
        {
            string norm = (preset ?? string.Empty).Trim().ToLowerInvariant();
            if (norm == "silent_running" || norm == "silent" || norm == "ghost")
            {
                return new[] { "+helm/emcon ghost", "+helm/thrust 0" };
            }
            return new[] { "+helm/emcon combat", "+tac/pdc auto", "+tac/scan" };
        }

        public struct SpaceAlphaStrikeSummary
        {
            public int ReadyOffensiveCount;
            public int TotalDamage;
            public int MinFlightMs;
            public string[] Commands;
            public string ButtonLabel;
        }

        public static SpaceAlphaStrikeSummary EvaluateSpaceAlphaStrike(
            IReadOnlyList<SpaceMountTelemetry> mounts,
            string lockId,
            int salvoCount = 1)
        {
            var cmds = new List<string>(4);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int readyCount = 0;
            int totalDmg = 0;
            int minFlight = -1;

            if (mounts != null)
            {
                for (int i = 0; i < mounts.Count; i++)
                {
                    var m = mounts[i];
                    if (m == null) continue;
                    string st = (m.State ?? string.Empty).Trim().ToLowerInvariant();
                    if (st != "ready") continue;
                    string fam = (m.Family ?? string.Empty).Trim().ToLowerInvariant();
                    if (fam == "point_defence") continue;
                    string mode = (m.Mode ?? string.Empty).Trim().ToLowerInvariant();
                    if (fam == "laser" && (mode == "defense" || mode == "defence")) continue;
                    if (m.Rounds == 0) continue;

                    readyCount++;
                    if (m.DamageAtLock > 0)
                        totalDmg += m.DamageAtLock;
                    if (m.FlightMsAtLock > 0 && (minFlight < 0 || m.FlightMsAtLock < minFlight))
                        minFlight = m.FlightMsAtLock;

                    string cmd = BuildMountPrimaryCommand(m, lockId, salvoCount);
                    if (!string.IsNullOrEmpty(cmd) && seen.Add(cmd))
                        cmds.Add(cmd);
                }
            }

            string label = readyCount <= 0
                ? "ALPHA"
                : (totalDmg > 0 ? $"ALPHA {totalDmg}" : $"ALPHA x{readyCount}");

            return new SpaceAlphaStrikeSummary
            {
                ReadyOffensiveCount = readyCount,
                TotalDamage = totalDmg,
                MinFlightMs = minFlight,
                Commands = cmds.ToArray(),
                ButtonLabel = label
            };
        }

        public static string BuildProgradeSlewCommand(
            float progradeBearingDeg,
            float progradePitchDeg,
            bool retrograde)
        {
            int bearing = (((int)Math.Round(progradeBearingDeg) % 360) + 360) % 360;
            int pitch = Math.Max(-90, Math.Min(90, (int)Math.Round(progradePitchDeg)));
            if (retrograde)
            {
                bearing = (bearing + 180) % 360;
                pitch = -pitch;
            }
            return BuildAttitudeSlewCommand(bearing, pitch);
        }

        public static string FormatNearestCanopyBodyBadge(IReadOnlyList<SpaceCanopyBodyInfo> bodies)
        {
            if (bodies == null || bodies.Count == 0) return string.Empty;
            int bestIdx = -1;
            bool foundNonSun = false;
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                bool isSun = string.Equals(b.Id, "sun", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(b.Label, "sol", StringComparison.OrdinalIgnoreCase);
                if (!isSun) foundNonSun = true;
            }
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                bool isSun = string.Equals(b.Id, "sun", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(b.Label, "sol", StringComparison.OrdinalIgnoreCase);
                if (foundNonSun && isSun) continue;
                if (bestIdx < 0 || (b.DistanceKm > 0 && (bodies[bestIdx].DistanceKm <= 0 || b.DistanceKm < bodies[bestIdx].DistanceKm)))
                    bestIdx = i;
            }
            if (bestIdx < 0) return string.Empty;
            var best = bodies[bestIdx];
            string pit = best.PitchDeg >= 0 ? $"+{best.PitchDeg}" : best.PitchDeg.ToString();
            string distPart = best.DistanceKm >= 1_000_000
                ? $" · {best.DistanceKm / 1_000_000.0:0.0}M km"
                : (best.DistanceKm >= 1_000 ? $" · {(int)Math.Round(best.DistanceKm / 1000.0)}k km"
                    : (best.DistanceKm > 0 ? $" · {best.DistanceKm} km" : string.Empty));
            return $"REF {MushProtocol.EscapeUnityRichText(best.Label)} {best.BearingDeg:000}° {pit}°{distPart}";
        }

        public struct SpaceEngagementSolutionResult
        {
            public bool Valid;
            public string Kind;
            public string RichBadge;
            public bool NeedsOffenseSwitch;
        }

        public static SpaceEngagementSolutionResult EvaluateSpaceEngagementSolution(
            IReadOnlyList<SpaceMountTelemetry> mounts,
            bool hasLock,
            string lockId = null,
            bool lockedIsNonThreat = false)
        {
            var res = new SpaceEngagementSolutionResult { Kind = string.Empty, RichBadge = string.Empty };
            if (!hasLock || mounts == null || mounts.Count == 0) return res;

            var alpha = EvaluateSpaceAlphaStrike(mounts, lockId, 1);
            if (alpha.ReadyOffensiveCount > 0)
            {
                if (lockedIsNonThreat) return res;
                string detail = alpha.TotalDamage > 0
                    ? $"{alpha.ReadyOffensiveCount} RDY · {alpha.TotalDamage} DMG"
                    : (alpha.MinFlightMs > 0 ? $"{alpha.ReadyOffensiveCount} RDY · {alpha.MinFlightMs / 1000f:0.0}s TOF" : $"{alpha.ReadyOffensiveCount} RDY");
                return new SpaceEngagementSolutionResult
                {
                    Valid = true,
                    Kind = "weapons_hot",
                    RichBadge = $"<color=#77FFAA><b>SOL: {detail}</b></color>"
                };
            }

            int minCycleMs = int.MaxValue;
            bool hasPastReach = false;
            bool hasTooHot = false;
            bool hasDefenseLaser = false;
            bool hasEmpty = false;
            bool hasDown = false;
            int offensiveCapable = 0;

            for (int i = 0; i < mounts.Count; i++)
            {
                var m = mounts[i];
                if (m == null) continue;
                string fam = (m.Family ?? string.Empty).Trim().ToLowerInvariant();
                if (fam == "point_defence") continue;
                offensiveCapable++;
                string st = (m.State ?? string.Empty).Trim().ToLowerInvariant();
                string mode = (m.Mode ?? string.Empty).Trim().ToLowerInvariant();
                if (st == "empty" || m.Rounds == 0)
                {
                    hasEmpty = true;
                    continue;
                }
                if (st == "down")
                {
                    hasDown = true;
                    continue;
                }
                if (fam == "laser" && (mode == "defense" || mode == "defence") && st == "ready")
                {
                    hasDefenseLaser = true;
                    continue;
                }
                if (st == "cycling" && m.ReadyInMs > 0 && m.ReadyInMs < minCycleMs)
                    minCycleMs = m.ReadyInMs;
                else if (st == "past_reach")
                    hasPastReach = true;
                else if (st == "too_hot")
                    hasTooHot = true;
            }

            if (offensiveCapable == 0)
                return lockedIsNonThreat ? res : new SpaceEngagementSolutionResult { Valid = true, Kind = "no_weapons", RichBadge = "<color=#99AABB>NO OFFENSIVE MOUNTS</color>" };
            if (hasDefenseLaser)
                return lockedIsNonThreat ? res : new SpaceEngagementSolutionResult { Valid = true, Kind = "defense_only", RichBadge = "<color=#FFCC55><b>LASERS ON DEFENSE</b></color>", NeedsOffenseSwitch = true };
            if (minCycleMs < int.MaxValue)
                return lockedIsNonThreat ? res : new SpaceEngagementSolutionResult { Valid = true, Kind = "cycling", RichBadge = $"<color=#77DDFF>CYCLING {minCycleMs / 1000f:0.0}s</color>" };
            if (hasTooHot)
                return lockedIsNonThreat ? res : new SpaceEngagementSolutionResult { Valid = true, Kind = "thermal_hold", RichBadge = "<color=#FF9955><b>THERMAL HOLD</b></color>" };
            if (hasPastReach)
                return lockedIsNonThreat ? res : new SpaceEngagementSolutionResult { Valid = true, Kind = "past_reach", RichBadge = "<color=#FFCC55><b>PAST REACH — CLOSE</b></color>" };
            if (hasEmpty)
                return new SpaceEngagementSolutionResult { Valid = true, Kind = "ordnance_dry", RichBadge = "<color=#FF7766><b>ORDNANCE DRY</b></color>" };
            if (hasDown)
                return new SpaceEngagementSolutionResult { Valid = true, Kind = "mounts_offline", RichBadge = "<color=#FF5544><b>MOUNTS OFFLINE</b></color>" };

            return lockedIsNonThreat ? res : new SpaceEngagementSolutionResult { Valid = true, Kind = "no_weapons", RichBadge = "<color=#99AABB>NO MOUNTS READY</color>" };
        }

        public struct SpaceForceTallyResult
        {
            public int Allies;
            public int Hostiles;
            public int Neutral;
            public int Derelicts;
            public int Rocks;
            public string RichSummary;
        }

        public static SpaceForceTallyResult SummarizeSpaceForces(IReadOnlyList<OrbitalRadarBlip> blips)
        {
            var res = new SpaceForceTallyResult { RichSummary = string.Empty };
            if (blips == null || blips.Count == 0) return res;

            for (int i = 0; i < blips.Count; i++)
            {
                var b = blips[i];
                if (b.IsTorpedo) continue;
                if (b.IsRock) res.Rocks++;
                else if (b.IsDerelict) res.Derelicts++;
                else if (b.IsHostile) res.Hostiles++;
                else if (b.IsFriendly) res.Allies++;
                else res.Neutral++;
            }

            var parts = new List<string>(5);
            if (res.Allies > 0) parts.Add($"<color=#77EEAA>{res.Allies} ALLY</color>");
            if (res.Hostiles > 0) parts.Add($"<color=#FF7766>{res.Hostiles} FOE</color>");
            if (res.Neutral > 0) parts.Add($"<color=#99CCEE>{res.Neutral} NEUT</color>");
            if (res.Derelicts > 0) parts.Add($"<color=#55EEBB>{res.Derelicts} HULK</color>");
            if (res.Rocks > 0) parts.Add($"<color=#FFCC55>{res.Rocks} ROCK</color>");
            res.RichSummary = parts.Count > 0 ? string.Join(" · ", parts) : string.Empty;
            return res;
        }

        public struct SpaceInterceptAdvisoryResult
        {
            public bool Valid;
            public string Kind;
            public string RichBadge;
        }

        /// <summary>
        /// `ResolveSpaceTacticalAdvisoryAction` names the guidance order that answers `overshoot` and `opening`.
        /// </summary>
        public static SpaceInterceptAdvisoryResult EvaluateSpaceInterceptAdvisory(
            bool hasLock,
            long rangeM,
            string facet,
            bool hasClosingSpeed,
            int closingMps,
            bool lockedIsNonThreat = false)
        {
            var res = new SpaceInterceptAdvisoryResult { Kind = string.Empty, RichBadge = string.Empty };
            if (!hasLock) return res;

            if (hasClosingSpeed && closingMps >= 150 && rangeM > 0 && rangeM <= 15000)
            {
                return new SpaceInterceptAdvisoryResult
                {
                    Valid = true,
                    Kind = "overshoot",
                    RichBadge = $"<color=#FF9955><b>OVERSHOOT (+{closingMps}m/s)</b></color>"
                };
            }
            if (hasClosingSpeed && closingMps <= -25)
            {
                return new SpaceInterceptAdvisoryResult
                {
                    Valid = true,
                    Kind = "opening",
                    RichBadge = $"<color=#FFCC55><b>OPENING ({closingMps}m/s)</b></color>"
                };
            }
            if (!lockedIsNonThreat)
            {
                string f = (facet ?? string.Empty).Trim().ToLowerInvariant();
                if (f == "rear" || f == "top")
                {
                    return new SpaceInterceptAdvisoryResult
                    {
                        Valid = true,
                        Kind = "weak_band",
                        RichBadge = $"<color=#66FFAA><b>WEAK BAND: {f.ToUpperInvariant()}</b></color>"
                    };
                }
            }
            return res;
        }

        public struct SpaceEmconAdvisoryResult
        {
            public bool Valid;
            public string Kind;
            public string RichBadge;
            public string ActionCommand;
        }

        public static SpaceEmconAdvisoryResult EvaluateSpaceEmconAdvisory(
            string emconPosture,
            int hostileCount,
            int incomingTorpedoCount,
            bool hasLock)
        {
            var res = new SpaceEmconAdvisoryResult { Kind = string.Empty, RichBadge = string.Empty, ActionCommand = string.Empty };
            string mode = (emconPosture ?? "standard").Trim().ToLowerInvariant();
            bool inCombat = hostileCount > 0 || incomingTorpedoCount > 0;
            if ((mode == "ghost" || mode == "passive") && inCombat)
            {
                return new SpaceEmconAdvisoryResult
                {
                    Valid = true,
                    Kind = "sensors_cold",
                    RichBadge = "<color=#FFCC55><b>EMCON COLD</b></color>",
                    ActionCommand = "+helm/emcon combat"
                };
            }
            if (mode == "combat" && !inCombat && !hasLock)
            {
                return new SpaceEmconAdvisoryResult
                {
                    Valid = true,
                    Kind = "hot_signature",
                    RichBadge = "<color=#99DDFF>HIGH SIG</color>",
                    ActionCommand = "+helm/emcon standard"
                };
            }
            return res;
        }

        public static string PickBestReadySpaceMountId(IReadOnlyList<SpaceMountTelemetry> mounts, bool hasLock)
        {
            if (!hasLock || mounts == null || mounts.Count == 0) return string.Empty;
            string bestId = string.Empty;
            int bestScore = -1;

            for (int i = 0; i < mounts.Count; i++)
            {
                var m = mounts[i];
                if (m == null || string.IsNullOrEmpty(m.Id)) continue;
                if (!string.Equals(m.State, "ready", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(m.Family, "point_defence", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(m.Mode, "defense", StringComparison.OrdinalIgnoreCase)) continue;
                if (m.Rounds == 0) continue;

                int dmg = m.DamageAtLock > 0 ? m.DamageAtLock : 0;
                int speedBonus = m.FlightMsAtLock <= 0
                    ? 500
                    : Math.Max(0, 400 - Math.Min(400, (int)Math.Round(m.FlightMsAtLock / 50.0)));
                int famRank = string.Equals(m.Family, "laser", StringComparison.OrdinalIgnoreCase)
                    ? 3
                    : (string.Equals(m.Family, "spinal", StringComparison.OrdinalIgnoreCase)
                        ? 2
                        : (string.Equals(m.Family, "tubes", StringComparison.OrdinalIgnoreCase) ? 1 : 0));
                int score = dmg * 10000 + speedBonus * 10 + famRank;
                if (string.IsNullOrEmpty(bestId) || score > bestScore)
                {
                    bestId = m.Id;
                    bestScore = score;
                }
            }
            return bestId;
        }

        public struct SpaceTacticalAdvisoryAction
        {
            public bool Valid;
            public string ButtonLabel;
            public string Command;
        }

        public const string InterceptCommand = "+helm/guidance intercept";
        public const string MatchCommand = "+helm/guidance match";

        public static SpaceTacticalAdvisoryAction ResolveSpaceTacticalAdvisoryAction(
            SpaceEmconAdvisoryResult emconAdv,
            SpaceEngagementSolutionResult solution,
            SpaceInterceptAdvisoryResult interceptAdv)
        {
            if (emconAdv.Valid && emconAdv.Kind == "sensors_cold" && !string.IsNullOrEmpty(emconAdv.ActionCommand))
                return new SpaceTacticalAdvisoryAction { Valid = true, ButtonLabel = "EMCON COMBAT", Command = emconAdv.ActionCommand };
            if (solution.Valid && solution.NeedsOffenseSwitch)
                return new SpaceTacticalAdvisoryAction { Valid = true, ButtonLabel = "LASER OFFENSE", Command = "+tac/pdc offense" };
            if (solution.Valid && solution.Kind == "thermal_hold")
                return new SpaceTacticalAdvisoryAction { Valid = true, ButtonLabel = "CUT THRUST", Command = "+helm/thrust 0" };
            if (interceptAdv.Valid && interceptAdv.Kind == "overshoot")
                return new SpaceTacticalAdvisoryAction { Valid = true, ButtonLabel = "MATCH VEL", Command = MatchCommand };
            if ((interceptAdv.Valid && interceptAdv.Kind == "opening") || (solution.Valid && solution.Kind == "past_reach"))
                return new SpaceTacticalAdvisoryAction { Valid = true, ButtonLabel = "INTERCEPT", Command = InterceptCommand };
            if (emconAdv.Valid && emconAdv.Kind == "hot_signature" && !string.IsNullOrEmpty(emconAdv.ActionCommand))
                return new SpaceTacticalAdvisoryAction { Valid = true, ButtonLabel = "EMCON STD", Command = emconAdv.ActionCommand };
            return new SpaceTacticalAdvisoryAction { ButtonLabel = string.Empty, Command = string.Empty };
        }

        public static string FormatSpaceCombatTallyRich(SpaceCombatTally tally)
        {
            string counts = tally.ToString().ToUpperInvariant();
            return counts.Length == 0 ? string.Empty : $"<color=#88CCEE><b>TALLY:</b></color> {counts}";
        }

        public static bool TryBuildLockSlewCommand(
            float shipYawDeg,
            float shipPitchDeg,
            int targetBearingDeg,
            int targetPitchDeg,
            out string command)
        {
            command = string.Empty;
            int angle = ComputeProgradeAngleDeg(shipYawDeg, shipPitchDeg, targetBearingDeg, targetPitchDeg);
            if (angle <= 5) return false;
            command = BuildAttitudeSlewCommand(targetBearingDeg, targetPitchDeg);
            return true;
        }

        public static string PickNextSpaceHostileId(
            IReadOnlyList<OrbitalRadarBlip> blips,
            string currentLockId,
            int step = 1)
        {
            if (blips == null || blips.Count == 0) return string.Empty;
            var hostiles = new List<OrbitalRadarBlip>(blips.Count);
            var ships = new List<OrbitalRadarBlip>(blips.Count);
            for (int i = 0; i < blips.Count; i++)
            {
                var b = blips[i];
                if (b.IsRock || b.IsTorpedo || string.IsNullOrEmpty(b.Id)) continue;
                ships.Add(b);
                if (b.IsHostile && !b.IsDerelict) hostiles.Add(b);
            }
            var pool = hostiles.Count > 0 ? hostiles : ships;
            if (pool.Count == 0) return string.Empty;
            pool.Sort((a, b) =>
            {
                int cmp = a.RangeKm.CompareTo(b.RangeKm);
                return cmp != 0 ? cmp : string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
            });
            string cur = (currentLockId ?? string.Empty).Trim();
            int curIdx = -1;
            if (!string.IsNullOrEmpty(cur))
            {
                for (int i = 0; i < pool.Count; i++)
                {
                    if (string.Equals(pool[i].Id, cur, StringComparison.OrdinalIgnoreCase))
                    {
                        curIdx = i;
                        break;
                    }
                }
            }
            int dir = step < 0 ? -1 : 1;
            int nextIdx = curIdx < 0
                ? (dir < 0 ? pool.Count - 1 : 0)
                : ((curIdx + dir) % pool.Count + pool.Count) % pool.Count;
            return pool[nextIdx].Id ?? string.Empty;
        }

        public static string FormatSpaceEngagementReport(
            string bubbleTitle,
            SpaceCombatTally tally,
            IReadOnlyList<SpaceCombatEventItem> recentEvents)
        {
            string stats = tally.ToString();
            string sector = !string.IsNullOrWhiteSpace(bubbleTitle) ? $" ({bubbleTitle.Trim()})" : string.Empty;
            string head = stats.Length > 0
                ? $"Naval Engagement{sector} · {stats}"
                : $"Naval Engagement{sector}";

            if (recentEvents == null || recentEvents.Count == 0)
                return head;

            var evParts = new List<string>(Math.Min(4, recentEvents.Count));
            int start = Math.Max(0, recentEvents.Count - 4);
            for (int i = recentEvents.Count - 1; i >= start; i--)
            {
                var ev = recentEvents[i];
                if (string.IsNullOrWhiteSpace(ev.Summary)) continue;
                string tag = string.IsNullOrWhiteSpace(ev.Tag) ? "TAC" : ev.Tag.Trim();
                evParts.Add($"[{tag}] {ev.Summary.Trim()}");
            }
            return evParts.Count > 0 ? $"{head} | {string.Join("; ", evParts)}" : head;
        }

        public static string FormatAltitudeDeltaCompact(double offsetZKm)
        {
            if (double.IsNaN(offsetZKm) || double.IsInfinity(offsetZKm) || Math.Abs(offsetZKm) < 1.0)
                return string.Empty;
            string arrow = offsetZKm > 0 ? "▲" : "▼";
            return $"{arrow}{Math.Abs(offsetZKm):0.0}k";
        }

        public static bool ComputeBallisticLeadOffsetKm(
            double dxKm,
            double dyKm,
            double dzKm,
            double rvxKms,
            double rvyKms,
            double rvzKms,
            int flightMs,
            out double leadXKm,
            out double leadYKm,
            out double leadZKm,
            out int leadBrgDeg,
            out int leadPitchDeg)
        {
            leadXKm = dxKm;
            leadYKm = dyKm;
            leadZKm = dzKm;
            leadBrgDeg = 0;
            leadPitchDeg = 0;
            if (flightMs <= 0) return false;
            double tSec = Math.Max(0.1, Math.Min(60.0, flightMs / 1000.0));
            double shiftX = rvxKms * tSec;
            double shiftY = rvyKms * tSec;
            double shiftZ = rvzKms * tSec;
            double shiftMag = Math.Sqrt(shiftX * shiftX + shiftY * shiftY + shiftZ * shiftZ);
            if (double.IsNaN(shiftMag) || double.IsInfinity(shiftMag) || shiftMag < 0.3)
                return false;
            leadXKm = dxKm + shiftX;
            leadYKm = dyKm + shiftY;
            leadZKm = dzKm + shiftZ;
            double horiz = Math.Sqrt(leadXKm * leadXKm + leadYKm * leadYKm);
            if (horiz < 1e-6 && Math.Abs(leadZKm) < 1e-6) return false;
            double brg = Math.Atan2(leadYKm, leadXKm) * (180.0 / Math.PI);
            leadBrgDeg = (((int)Math.Round(brg) % 360) + 360) % 360;
            leadPitchDeg = Math.Max(-90, Math.Min(90, (int)Math.Round(Math.Atan2(leadZKm, horiz) * (180.0 / Math.PI))));
            return true;
        }

        public static string FormatOwnBurnEnduranceRich(float accelMps2, int deltaVMps, float speedMps = 0f)
        {
            if (float.IsNaN(accelMps2) || float.IsInfinity(accelMps2) || accelMps2 < 0.5f)
                return string.Empty;
            float gLoad = accelMps2 / 9.80665f;
            bool hasStop = !float.IsNaN(speedMps) && !float.IsInfinity(speedMps) && speedMps >= 20f;
            int stopSec = hasStop ? Math.Max(1, (int)Math.Round(speedMps / accelMps2)) : 0;
            string stopPart = hasStop ? $" · STOP ~{stopSec}s" : string.Empty;
            if (deltaVMps > 0)
            {
                int burnSec = Math.Max(1, (int)Math.Round(deltaVMps / accelMps2));
                bool low = burnSec <= 15 || (hasStop && speedMps > deltaVMps);
                string col = low ? "#FF7744" : "#FFBB55";
                string bang = low ? "!" : string.Empty;
                return $"<color={col}><b>BURN {gLoad:0.0}G ({burnSec}s dV{bang}){stopPart}</b></color>";
            }
            return $"<color=#FFBB55><b>BURN {gLoad:0.0}G{stopPart}</b></color>";
        }

        public static string NextSpaceEmconPosture(string current)
        {
            string norm = (current ?? string.Empty).Trim().ToLowerInvariant();
            if (norm == "std") norm = "standard";
            if (norm == "ghost") return "passive";
            if (norm == "passive") return "standard";
            if (norm == "standard") return "combat";
            if (norm == "combat") return "ghost";
            return "combat";
        }

        public static readonly string[] BridgeSeatTokens =
        {
            "command", "helm", "tactical", "ew", "engineering", "flight_ops"
        };

        public static string NextSpaceBridgeSeat(string currentSeat)
        {
            string norm = (currentSeat ?? string.Empty).Trim().ToLowerInvariant();
            for (int i = 0; i < BridgeSeatTokens.Length; i++)
            {
                if (BridgeSeatTokens[i] == norm)
                    return BridgeSeatTokens[(i + 1) % BridgeSeatTokens.Length];
            }
            return BridgeSeatTokens[0];
        }

        public static string FormatBridgeSeatShortLabel(string seat)
        {
            switch ((seat ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "command": return "CMD";
                case "helm": return "HELM";
                case "tactical": return "TAC";
                case "ew": return "EW";
                case "engineering": return "ENG";
                case "flight_ops": return "FLT";
                default: return string.Empty;
            }
        }

        public struct SpaceTorpedoInventorySummary
        {
            public bool HasTubes;
            public int TubeCount;
            public int ReadyTubeCount;
            public bool HasMagazineCount;
            public int TotalRounds;
            public int TotalRoundsMax;
            public bool IsDry;
            public bool IsLow;
            public bool IsBlocked;
            public string StatusSuffix;
        }

        public static SpaceTorpedoInventorySummary SummarizeTorpedoInventory(IReadOnlyList<SpaceMountTelemetry> mounts)
        {
            var res = new SpaceTorpedoInventorySummary { StatusSuffix = string.Empty };
            if (mounts == null || mounts.Count == 0)
                return res;

            int emptyTubes = 0;
            int hotTubes = 0;
            int farTubes = 0;
            int minCycle = int.MaxValue;
            for (int i = 0; i < mounts.Count; i++)
            {
                var m = mounts[i];
                if (m == null || !string.Equals(m.Family, "tubes", StringComparison.OrdinalIgnoreCase))
                    continue;
                res.HasTubes = true;
                res.TubeCount++;
                string st = (m.State ?? string.Empty).Trim().ToLowerInvariant();
                if (st == "ready" && m.Rounds != 0)
                    res.ReadyTubeCount++;
                else if (st == "empty" || m.Rounds == 0)
                    emptyTubes++;
                else if (st == "too_hot")
                    hotTubes++;
                else if (st == "past_reach")
                    farTubes++;
                else if (st == "cycling" && m.ReadyInMs > 0 && m.ReadyInMs < minCycle)
                    minCycle = m.ReadyInMs;
                if (m.Rounds >= 0)
                {
                    res.HasMagazineCount = true;
                    res.TotalRounds += m.Rounds;
                }
                if (m.RoundsMax > 0)
                    res.TotalRoundsMax += m.RoundsMax;
            }

            if (!res.HasTubes)
                return res;

            res.IsDry = (res.HasMagazineCount && res.TotalRounds == 0)
                || (!res.HasMagazineCount && emptyTubes == res.TubeCount);
            res.IsLow = !res.IsDry
                && res.HasMagazineCount
                && res.TotalRoundsMax > 0
                && res.TotalRounds * 4 <= res.TotalRoundsMax;
            res.IsBlocked = res.IsDry || (res.ReadyTubeCount == 0 && minCycle == int.MaxValue);
            if (!res.IsDry && res.ReadyTubeCount == 0)
            {
                if (minCycle < int.MaxValue) res.StatusSuffix = $"{minCycle / 1000f:0.0}s";
                else if (hotTubes > 0) res.StatusSuffix = "HOT";
                else if (farTubes > 0) res.StatusSuffix = "FAR";
                else res.StatusSuffix = "DOWN";
            }
            return res;
        }

        public static string FormatSalvoToggleLabel(int salvoCount, SpaceTorpedoInventorySummary inv)
        {
            int cnt = Math.Max(1, salvoCount);
            if (!inv.HasTubes)
                return $"SALVO x{cnt}";
            if (inv.IsDry)
                return $"SALVO x{cnt} (DRY)";
            string suffix = !string.IsNullOrEmpty(inv.StatusSuffix) ? $" · {inv.StatusSuffix}" : string.Empty;
            if (inv.HasMagazineCount)
            {
                string mag = inv.TotalRoundsMax > 0 ? $"{inv.TotalRounds}/{inv.TotalRoundsMax}" : $"{inv.TotalRounds}";
                return $"SALVO x{cnt} ({mag}{suffix})";
            }
            if (!string.IsNullOrEmpty(inv.StatusSuffix))
                return $"SALVO x{cnt} ({inv.StatusSuffix})";
            return $"SALVO x{cnt}";
        }

        public struct SpaceLaserPostureSummary
        {
            public int TotalLasers;
            public int OffenseCount;
            public int DefenseCount;
            public bool AllOffense;
            public bool AllDefense;
            public string BadgeLabel;
        }

        public static SpaceLaserPostureSummary SummarizeLaserPosture(IReadOnlyList<SpaceMountTelemetry> mounts)
        {
            var res = new SpaceLaserPostureSummary { BadgeLabel = string.Empty };
            if (mounts == null || mounts.Count == 0)
                return res;

            for (int i = 0; i < mounts.Count; i++)
            {
                var m = mounts[i];
                if (m == null || !string.Equals(m.Family, "laser", StringComparison.OrdinalIgnoreCase))
                    continue;
                res.TotalLasers++;
                if (string.Equals(m.Mode, "defense", StringComparison.OrdinalIgnoreCase))
                    res.DefenseCount++;
                else
                    res.OffenseCount++;
            }

            if (res.TotalLasers <= 0)
                return res;

            res.AllOffense = res.OffenseCount == res.TotalLasers;
            res.AllDefense = res.DefenseCount == res.TotalLasers;
            res.BadgeLabel = res.OffenseCount > 0 && res.DefenseCount > 0
                ? $"{res.OffenseCount} OFF / {res.DefenseCount} DEF"
                : (res.AllDefense ? $"{res.DefenseCount} DEF" : $"{res.OffenseCount} OFF");
            return res;
        }

        public struct SpaceSpinalInventorySummary
        {
            public bool HasSpinal;
            public int MountCount;
            public int ReadyMountCount;
            public bool HasMagazineCount;
            public int TotalRounds;
            public int TotalRoundsMax;
            public bool IsDry;
            public bool IsLow;
            public bool IsBlocked;
            public string StatusSuffix;
            public string BadgeLabel;
        }

        public static SpaceSpinalInventorySummary SummarizeSpinalInventory(IReadOnlyList<SpaceMountTelemetry> mounts)
        {
            var res = new SpaceSpinalInventorySummary { StatusSuffix = string.Empty, BadgeLabel = string.Empty };
            if (mounts == null || mounts.Count == 0)
                return res;

            int emptyCount = 0;
            int hotCount = 0;
            int farCount = 0;
            int minCycle = int.MaxValue;
            for (int i = 0; i < mounts.Count; i++)
            {
                var m = mounts[i];
                if (m == null || !string.Equals(m.Family, "spinal", StringComparison.OrdinalIgnoreCase))
                    continue;
                res.HasSpinal = true;
                res.MountCount++;
                string st = (m.State ?? string.Empty).Trim().ToLowerInvariant();
                if (st == "ready" && m.Rounds != 0)
                    res.ReadyMountCount++;
                else if (st == "empty" || m.Rounds == 0)
                    emptyCount++;
                else if (st == "too_hot")
                    hotCount++;
                else if (st == "past_reach")
                    farCount++;
                else if (st == "cycling" && m.ReadyInMs > 0 && m.ReadyInMs < minCycle)
                    minCycle = m.ReadyInMs;
                if (m.Rounds >= 0)
                {
                    res.HasMagazineCount = true;
                    res.TotalRounds += m.Rounds;
                }
                if (m.RoundsMax > 0)
                    res.TotalRoundsMax += m.RoundsMax;
            }

            if (!res.HasSpinal)
                return res;

            res.IsDry = (res.HasMagazineCount && res.TotalRounds == 0)
                || (!res.HasMagazineCount && emptyCount == res.MountCount);
            res.IsLow = !res.IsDry
                && res.HasMagazineCount
                && res.TotalRoundsMax > 0
                && res.TotalRounds * 4 <= res.TotalRoundsMax;
            res.IsBlocked = res.IsDry || (res.ReadyMountCount == 0 && minCycle == int.MaxValue);
            if (!res.IsDry && res.ReadyMountCount == 0)
            {
                if (minCycle < int.MaxValue) res.StatusSuffix = $"{minCycle / 1000f:0.0}s";
                else if (hotCount > 0) res.StatusSuffix = "HOT";
                else if (farCount > 0) res.StatusSuffix = "FAR";
                else res.StatusSuffix = "DOWN";
            }
            if (res.IsDry)
            {
                res.BadgeLabel = "DRY";
            }
            else if (res.HasMagazineCount)
            {
                string mag = res.TotalRoundsMax > 0 ? $"{res.TotalRounds}/{res.TotalRoundsMax}" : $"{res.TotalRounds}";
                res.BadgeLabel = !string.IsNullOrEmpty(res.StatusSuffix) ? $"{mag} · {res.StatusSuffix}" : mag;
            }
            else
            {
                res.BadgeLabel = res.StatusSuffix;
            }
            return res;
        }

        public struct SpacePointDefenseInventorySummary
        {
            public bool HasPointDefense;
            public int MountCount;
            public bool HasMagazineCount;
            public int TotalRounds;
            public int TotalRoundsMax;
            public bool IsDry;
            public bool IsLow;
            public string BadgeLabel;
        }

        public static SpacePointDefenseInventorySummary SummarizePointDefenseInventory(IReadOnlyList<SpaceMountTelemetry> mounts)
        {
            var res = new SpacePointDefenseInventorySummary { BadgeLabel = string.Empty };
            if (mounts == null || mounts.Count == 0)
                return res;

            int emptyCount = 0;
            for (int i = 0; i < mounts.Count; i++)
            {
                var m = mounts[i];
                if (m == null || !string.Equals(m.Family, "point_defence", StringComparison.OrdinalIgnoreCase))
                    continue;
                res.HasPointDefense = true;
                res.MountCount++;
                if (string.Equals(m.State, "empty", StringComparison.OrdinalIgnoreCase))
                    emptyCount++;
                if (m.Rounds >= 0)
                {
                    res.HasMagazineCount = true;
                    res.TotalRounds += m.Rounds;
                }
                if (m.RoundsMax > 0)
                    res.TotalRoundsMax += m.RoundsMax;
            }

            if (!res.HasPointDefense)
                return res;

            res.IsDry = (res.HasMagazineCount && res.TotalRounds == 0)
                || (!res.HasMagazineCount && emptyCount == res.MountCount);
            res.IsLow = !res.IsDry
                && res.HasMagazineCount
                && ((res.TotalRoundsMax > 0 && res.TotalRounds * 4 <= res.TotalRoundsMax)
                    || (res.TotalRoundsMax <= 0 && res.TotalRounds <= 100));
            res.BadgeLabel = res.IsDry
                ? "DRY"
                : (res.HasMagazineCount
                    ? (res.TotalRoundsMax > 0 ? $"{res.TotalRounds}/{res.TotalRoundsMax}" : $"{res.TotalRounds}")
                    : string.Empty);
            return res;
        }

        public struct SpaceBeamReadinessSummary
        {
            public int TotalLasers;
            public int OffenseLasers;
            public int ReadyOffenseCount;
            public int HotOffenseCount;
            public int MinCycleMs;
            public bool IsBlocked;
            public string BadgeLabel;
        }

        public static SpaceBeamReadinessSummary SummarizeBeamReadiness(IReadOnlyList<SpaceMountTelemetry> mounts)
        {
            var res = new SpaceBeamReadinessSummary { BadgeLabel = string.Empty };
            if (mounts == null || mounts.Count == 0)
                return res;

            int farOffenseCount = 0;
            int minCycle = int.MaxValue;
            for (int i = 0; i < mounts.Count; i++)
            {
                var m = mounts[i];
                if (m == null || !string.Equals(m.Family, "laser", StringComparison.OrdinalIgnoreCase))
                    continue;
                res.TotalLasers++;
                if (string.Equals(m.Mode, "defense", StringComparison.OrdinalIgnoreCase))
                    continue;
                res.OffenseLasers++;
                string st = (m.State ?? string.Empty).Trim().ToLowerInvariant();
                if (st == "ready")
                    res.ReadyOffenseCount++;
                else if (st == "too_hot")
                    res.HotOffenseCount++;
                else if (st == "past_reach")
                    farOffenseCount++;
                else if (st == "cycling" && m.ReadyInMs > 0 && m.ReadyInMs < minCycle)
                    minCycle = m.ReadyInMs;
            }

            if (res.TotalLasers <= 0)
                return res;

            res.MinCycleMs = minCycle < int.MaxValue ? minCycle : 0;
            if (res.OffenseLasers == 0)
            {
                res.IsBlocked = true;
                res.BadgeLabel = "DEF ONLY";
            }
            else if (res.ReadyOffenseCount > 0)
            {
                res.BadgeLabel = $"{res.ReadyOffenseCount} RDY";
            }
            else if (res.MinCycleMs > 0)
            {
                res.BadgeLabel = $"{res.MinCycleMs / 1000f:0.0}s";
            }
            else if (res.HotOffenseCount > 0)
            {
                res.IsBlocked = true;
                res.BadgeLabel = "HOT";
            }
            else if (farOffenseCount > 0)
            {
                res.IsBlocked = true;
                res.BadgeLabel = "FAR";
            }
            else
            {
                res.IsBlocked = true;
                res.BadgeLabel = "DOWN";
            }
            return res;
        }

        public static string FormatSpaceMiningBadgeRich(string matchedRock, string approachingRock, string laserRock, int activeDrones)
        {
            string lRock = (laserRock ?? string.Empty).Trim();
            string mRock = (matchedRock ?? string.Empty).Trim();
            string aRock = (approachingRock ?? string.Empty).Trim();
            var parts = new List<string>(2);
            if (!string.IsNullOrEmpty(lRock))
                parts.Add($"LASER {MushProtocol.EscapeUnityRichText(lRock.ToUpperInvariant())}");
            else if (!string.IsNullOrEmpty(mRock))
                parts.Add($"MATCHED {MushProtocol.EscapeUnityRichText(mRock.ToUpperInvariant())}");
            else if (!string.IsNullOrEmpty(aRock))
                parts.Add($"APPROACH {MushProtocol.EscapeUnityRichText(aRock.ToUpperInvariant())}");
            if (activeDrones > 0)
                parts.Add($"{activeDrones} {(activeDrones == 1 ? "DRONE" : "DRONES")}");
            if (parts.Count == 0)
                return string.Empty;
            return $"<color=#55EEBB><b>{string.Join(" · ", parts)}</b></color>";
        }
    }

    public readonly struct SpaceCanopyBodyInfo
    {
        public readonly string Id;
        public readonly string Label;
        public readonly int BearingDeg;
        public readonly int PitchDeg;
        public readonly long DistanceKm;

        public SpaceCanopyBodyInfo(string id, string label, int bearingDeg, int pitchDeg, long distanceKm)
        {
            Id = id;
            Label = label;
            BearingDeg = bearingDeg;
            PitchDeg = pitchDeg;
            DistanceKm = distanceKm;
        }
    }
}
