using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioRaiderPartySummary
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Leader = string.Empty;
        public string Organization = string.Empty;
        public string Site = string.Empty;
        public int ResolvePermille = 500;
        public string CarrierUnit = "tacsim.unit.dray";
        public string CarrierName = "Raider Barge";
        public int CarrierCellX;
        public int CarrierCellY;
        public int RampCellX;
        public int RampCellY;
        public int CarrierHeadingMdeg;
        public int RampChebyshevDist;
        public bool RampValid;
        public int UnitCount;
        public readonly List<string> UnitIds = new List<string>();
        public int DirectorPresenceFlights;
        public long DirectorOreKg;
        public int DirectorCooldownIcS;
        public int DirectorThreat;
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioRaidersReport
    {
        public int Schema;
        public readonly List<StudioRaiderPartySummary> Parties = new List<StudioRaiderPartySummary>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioProvingScenarioSummary
    {
        public string Name = string.Empty;
        public string Mode = "skirmish";
        public int RedCount;
        public int BlueCount;
        public int EngagementDistanceM;
        public int SymmetryDelta;
    }

    public sealed class StudioProvingScenariosReport
    {
        public string Ground = string.Empty;
        public readonly List<StudioProvingScenarioSummary> Scenarios = new List<StudioProvingScenarioSummary>();
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioPicketActorSummary
    {
        public string Key = string.Empty;
        public string Commander = string.Empty;
        public string HullName = string.Empty;
        public string Doctrine = string.Empty;
        public string DigestState = "malformed";
        public double SpeedMs;
        public readonly long[] PosM = new long[3];
        public readonly long[] VelMmps = new long[3];
    }

    public sealed class StudioPicketCastReport
    {
        public readonly List<StudioPicketActorSummary> Actors = new List<StudioPicketActorSummary>();
        public string DroneDigestState = "malformed";
        public bool HasIntercept;
        public double InitialRangeKm;
        public double ClosingSpeedMs;
        public double TimeToClosestApproachS;
        public double ClosestApproachKm;
        public bool HasInterdictorIntercept;
        public double InterdictorInitialRangeKm;
        public double InterdictorClosingSpeedMs;
        public double InterdictorTimeToClosestApproachS;
        public double InterdictorClosestApproachKm;
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioEncounterAuditFinding
    {
        public bool IsError;
        public string Code = string.Empty;
        public string Subject = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioEncounterAuditReport
    {
        public int ErrorCount;
        public int WarningCount;
        public int EncounterScore = 100;
        public readonly List<StudioEncounterAuditFinding> Findings = new List<StudioEncounterAuditFinding>();
    }

    public sealed class StudioRaiderBudgetReport
    {
        public int HullCount;
        public int HeavyHullCount;
        public int EstimatedTotalArmor;
        public int EstimatedTotalInternals;
        public int MoraleFactorPct;
        public int ThreatBudgetScore;
        public string DifficultyTier = "low";
        public int RecommendedDirectorThreat = 1;
    }

    public sealed class StudioRaiderCampaignWavePoint
    {
        public int PartyIndex;
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Site = string.Empty;
        public int HullCount;
        public int ThreatBudgetScore;
        public string DifficultyTier = "low";
        public int PresenceFlights;
        public long OreKg;
        public int CooldownIcS;
        public int DirectorThreat;
        public double StepRatio = 1.0;
    }

    public sealed class StudioRaiderCampaignFinding
    {
        public bool IsError;
        public string Code = string.Empty;
        public string PartyId = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioRaiderCampaignCurveReport
    {
        public int WaveCount;
        public int MinBudgetScore;
        public int MaxBudgetScore;
        public double MaxStepRatio;
        public int InvertedGateCount;
        public int SpikeCount;
        public int CooldownWarningCount;
        public int DuplicateGateCount;
        public int CampaignCurveScore = 100;
        public string CurveGrade = "A";
        public readonly List<StudioRaiderCampaignWavePoint> OrderedWaves = new List<StudioRaiderCampaignWavePoint>();
        public readonly List<StudioRaiderCampaignFinding> Findings = new List<StudioRaiderCampaignFinding>();
    }

    /// <summary>
    /// Pure C# parity analyzer for Frontier Raiders (`field/raiders.json`), Proving Ground
    /// Scenarios (`proving/scenarios.json`), and Space Picket Cast (`space/picket_cast.json`)
    /// (mirrors `web/src/lib/content/encounter-studio.ts`).
    /// </summary>
    public static class TacSimEncounterStudioModel
    {
        public const int RampReachCells = 4;
        public const int ProvingDeploymentCells = 6;

        /// <summary>The runtime takes exactly these three (`minds/bulk/scenarios.rs`).</summary>
        public static readonly string[] ProvingScenarioNames = { "duel", "muster", "hold" };

        public static StudioRaidersReport AnalyzeRaiders(JsonNode doc)
        {
            var rep = new StudioRaidersReport();
            if (doc == null || !doc.IsObject) return rep;
            rep.Schema = doc.Int("schema", 0);
            if (rep.Schema != 5) rep.Warnings.Add($"Expected schema 5, found {rep.Schema}.");

            var list = doc["raiders"].AsArray();
            if (list == null) return rep;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (!r.IsObject) continue;
                var carrier = r["carrier"];
                var cCell = carrier.IsObject ? carrier["cell"].AsArray() : null;
                var rCell = carrier.IsObject ? carrier["ramp"].AsArray() : null;
                int cx = cCell != null && cCell.Count >= 2 ? cCell[0].AsInt(20) : 20;
                int cy = cCell != null && cCell.Count >= 2 ? cCell[1].AsInt(0) : 0;
                int rx = rCell != null && rCell.Count >= 2 ? rCell[0].AsInt(22) : 22;
                int ry = rCell != null && rCell.Count >= 2 ? rCell[1].AsInt(0) : 0;
                int dist = Math.Max(Math.Abs(rx - cx), Math.Abs(ry - cy));
                bool rampOk = dist >= 1 && dist <= RampReachCells;

                var units = r["units"].AsArray();
                int unitCount = units != null ? units.Count : 0;
                var dir = r["director"];
                var party = new StudioRaiderPartySummary
                {
                    Id = r.Str("id", $"raider_{i}"),
                    Label = r.Str("label", string.Empty),
                    Leader = r.Str("leader", string.Empty),
                    Organization = r.Str("organization", string.Empty),
                    Site = r.Str("site", string.Empty),
                    ResolvePermille = r.Int("resolve_permille", 500),
                    CarrierUnit = carrier.IsObject ? carrier.Str("unit", "tacsim.unit.dray") : "tacsim.unit.dray",
                    CarrierName = carrier.IsObject ? carrier.Str("name", "Raider Barge") : "Raider Barge",
                    CarrierCellX = cx,
                    CarrierCellY = cy,
                    RampCellX = rx,
                    RampCellY = ry,
                    CarrierHeadingMdeg = carrier.IsObject ? carrier.Int("heading_mdeg", 0) : 0,
                    RampChebyshevDist = dist,
                    RampValid = rampOk,
                    UnitCount = unitCount,
                    DirectorPresenceFlights = dir.IsObject ? dir.Int("presence_flights", 3) : 3,
                    DirectorOreKg = dir.IsObject ? dir.Long("ore_kg", 1000) : 1000,
                    DirectorCooldownIcS = dir.IsObject ? dir.Int("cooldown_ic_s", 43200) : 43200,
                    DirectorThreat = dir.IsObject ? dir.Int("threat", 2) : 2,
                };
                if (units != null)
                {
                    for (int u = 0; u < units.Count; u++)
                    {
                        if (units[u].IsObject) party.UnitIds.Add(units[u].Str("unit", "tacsim.unit.line_tank"));
                    }
                }
                if (!rampOk) party.Warnings.Add($"Ramp distance {dist} outside 1..={RampReachCells} cells.");
                if (unitCount == 0 || unitCount > 22) party.Warnings.Add($"Unit count {unitCount} outside 1..=22.");
                if (party.ResolvePermille < 0 || party.ResolvePermille > 1000)
                    party.Warnings.Add($"Resolve permille ({party.ResolvePermille}) must lie within 0..=1000.");
                rep.Parties.Add(party);
            }
            return rep;
        }

        public static StudioProvingScenariosReport AnalyzeProvingScenarios(JsonNode doc)
        {
            var rep = new StudioProvingScenariosReport();
            if (doc == null || !doc.IsObject) return rep;
            rep.Ground = doc.Str("ground", string.Empty);

            var arr = doc["scenarios"].AsArray();
            if (arr == null) return rep;
            for (int i = 0; i < arr.Count; i++)
            {
                var sc = arr[i];
                if (!sc.IsObject) continue;
                var red = sc["red"].AsArray();
                var blue = sc["blue"].AsArray();
                int rCount = red != null ? red.Count : 0;
                int bCount = blue != null ? blue.Count : 0;
                int distM = 0;
                if (rCount > 0 && bCount > 0)
                {
                    double rx = 0, ry = 0, bx = 0, by = 0;
                    for (int r = 0; r < rCount; r++)
                    {
                        var p = red[r].AsArray();
                        if (p != null && p.Count >= 2) { rx += p[0].AsDouble(0); ry += p[1].AsDouble(0); }
                    }
                    for (int b = 0; b < bCount; b++)
                    {
                        var p = blue[b].AsArray();
                        if (p != null && p.Count >= 2) { bx += p[0].AsDouble(0); by += p[1].AsDouble(0); }
                    }
                    rx /= rCount; ry /= rCount; bx /= bCount; by /= bCount;
                    distM = (int)Math.Round(Math.Sqrt((bx - rx) * (bx - rx) + (by - ry) * (by - ry)) * 10.0, MidpointRounding.AwayFromZero);
                }
                int delta = Math.Abs(rCount - bCount);
                string name = sc.Str("name", $"scenario_{i}");
                if (delta > 0) rep.Warnings.Add($"Scenario \"{name}\" has asymmetric spawn counts ({rCount} vs {bCount}).");
                if ((rCount > 0 && rCount != 6) || (bCount > 0 && bCount != 6))
                    rep.Warnings.Add($"Scenario \"{name}\" non-empty deployments must have exactly 6 cells per side ({rCount} vs {bCount}).");
                rep.Scenarios.Add(new StudioProvingScenarioSummary
                {
                    Name = name,
                    Mode = sc.Str("mode", "skirmish"),
                    RedCount = rCount,
                    BlueCount = bCount,
                    EngagementDistanceM = distM,
                    SymmetryDelta = delta,
                });
            }
            return rep;
        }

        public static StudioPicketCastReport AnalyzePicketCast(JsonNode doc, IReadOnlyDictionary<string, string> doctrineSources = null)
        {
            var rep = new StudioPicketCastReport();
            if (doc == null || !doc.IsObject) return rep;

            string[] keys = { "corvette", "raider", "interdictor" };
            StudioPicketActorSummary corvette = null;
            StudioPicketActorSummary raider = null;
            StudioPicketActorSummary interdictor = null;

            for (int i = 0; i < keys.Length; i++)
            {
                string k = keys[i];
                var a = doc[k];
                if (!a.IsObject) continue;
                string sha = a.Str("doctrine_sha256", string.Empty);
                string digestState = PicketDigestState(a.Str("doctrine", string.Empty), sha, doctrineSources);
                if (digestState == "malformed") rep.Warnings.Add($"{k}: doctrine_sha256 is invalid.");

                var actor = new StudioPicketActorSummary
                {
                    Key = k,
                    Commander = a.Str("commander", string.Empty),
                    HullName = a.Str("hull_name", string.Empty),
                    Doctrine = a.Str("doctrine", string.Empty),
                    DigestState = digestState,
                };
                ReadTriple(a["pos_m"], actor.PosM);
                ReadTriple(a["vel_mmps"], actor.VelMmps);
                double vx = actor.VelMmps[0] / 1000.0;
                double vy = actor.VelMmps[1] / 1000.0;
                double vz = actor.VelMmps[2] / 1000.0;
                actor.SpeedMs = Math.Round(Math.Sqrt(vx * vx + vy * vy + vz * vz), 1, MidpointRounding.AwayFromZero);
                rep.Actors.Add(actor);
                if (k == "corvette") corvette = actor;
                if (k == "raider") raider = actor;
                if (k == "interdictor") interdictor = actor;
            }

            if (doc["drone"].IsObject)
                rep.DroneDigestState = PicketDigestState(doc["drone"].Str("doctrine", string.Empty), doc["drone"].Str("doctrine_sha256", string.Empty), doctrineSources);
            if (rep.DroneDigestState == "malformed") rep.Warnings.Add("drone: doctrine_sha256 is invalid.");

            if (corvette != null && raider != null)
            {
                rep.HasIntercept = true;
                ComputePairIntercept(corvette, raider, out rep.InitialRangeKm, out rep.ClosingSpeedMs, out rep.TimeToClosestApproachS, out rep.ClosestApproachKm);
            }
            if (corvette != null && interdictor != null)
            {
                rep.HasInterdictorIntercept = true;
                ComputePairIntercept(corvette, interdictor, out rep.InterdictorInitialRangeKm, out rep.InterdictorClosingSpeedMs, out rep.InterdictorTimeToClosestApproachS, out rep.InterdictorClosestApproachKm);
            }
            return rep;
        }

        private static void ComputePairIntercept(
            StudioPicketActorSummary a,
            StudioPicketActorSummary b,
            out double initialRangeKm,
            out double closingSpeedMs,
            out double tcaS,
            out double cpaKm)
        {
            double dx = b.PosM[0] - a.PosM[0];
            double dy = b.PosM[1] - a.PosM[1];
            double dz = b.PosM[2] - a.PosM[2];
            double vx = (b.VelMmps[0] - a.VelMmps[0]) / 1000.0;
            double vy = (b.VelMmps[1] - a.VelMmps[1]) / 1000.0;
            double vz = (b.VelMmps[2] - a.VelMmps[2]) / 1000.0;
            double initDist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            double vSq = vx * vx + vy * vy + vz * vz;
            double dot = dx * vx + dy * vy + dz * vz;
            double tca = vSq > 1e-6 ? Math.Max(0.0, -dot / vSq) : 0.0;
            double cx = dx + vx * tca;
            double cy = dy + vy * tca;
            double cz = dz + vz * tca;
            initialRangeKm = Math.Round(initDist / 1000.0, 1, MidpointRounding.AwayFromZero);
            closingSpeedMs = initDist > 1e-6 ? Math.Round(-(dot / initDist), 1, MidpointRounding.AwayFromZero) : 0.0;
            tcaS = Math.Round(tca, 0, MidpointRounding.AwayFromZero);
            cpaKm = Math.Round(Math.Sqrt(cx * cx + cy * cy + cz * cz) / 1000.0, 2, MidpointRounding.AwayFromZero);
        }

        private static void ReadTriple(JsonNode node, long[] dest)
        {
            var arr = node.AsArray();
            if (arr == null) return;
            for (int i = 0; i < 3 && i < arr.Count; i++) dest[i] = arr[i].AsLong(0);
        }

        private static bool IsLowerHex64(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length != 64) return false;
            for (int i = 0; i < 64; i++)
            {
                char c = s[i];
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
                if (!ok) return false;
            }
            return true;
        }

        public static StudioEncounterAuditReport AuditRaiders(JsonNode doc, ContentStudioCatalog catalog = null)
        {
            var rep = new StudioEncounterAuditReport();
            if (doc == null || !doc.IsObject) return rep;
            var knownPorts = new HashSet<string>(StringComparer.Ordinal);
            var knownUnits = new HashSet<string>(StringComparer.Ordinal);
            if (catalog != null)
            {
                for (int i = 0; i < catalog.Ports.Count; i++) knownPorts.Add(catalog.Ports[i].Id);
                for (int i = 0; i < catalog.Units.Count; i++) knownUnits.Add(catalog.Units[i].UnitId);
            }
            if (doc.Int("schema", 0) != 5)
                AddFinding(rep, true, "INVALID_RAIDER_SCHEMA", "schema", $"Raiders table schema must be 5 (found {doc.Int("schema", 0)}).");
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var seenOrganizations = new HashSet<string>(StringComparer.Ordinal);
            var list = doc["raiders"].AsArray();
            if (list == null) { FinalizeAudit(rep); return rep; }
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (!r.IsObject) continue;
                string pid = r.Str("id", $"raider_{i}");
                string label = r.Str("label", pid);
                string organization = r.Str("organization", string.Empty);
                if (string.IsNullOrWhiteSpace(r.Str("leader", string.Empty)) || string.IsNullOrWhiteSpace(r.Str("label", string.Empty)) || string.IsNullOrWhiteSpace(organization))
                    AddFinding(rep, true, "MISSING_RAIDER_NAME", pid, $"Raider \"{pid}\" must name its leader, itself and its organization.");
                if (Encoding.UTF8.GetByteCount(organization) > MaxOrganizationBytes)
                    AddFinding(rep, true, "LONG_RAIDER_ORGANIZATION", pid, $"Raider \"{pid}\" organization is longer than {MaxOrganizationBytes} bytes.");
                if (!string.IsNullOrWhiteSpace(organization) && !seenOrganizations.Add(organization))
                    AddFinding(rep, true, "DUPLICATE_RAIDER_ORGANIZATION", pid, $"Raider \"{pid}\" has the organization of another raider, \"{organization}\".");
                if (!seenIds.Add(pid))
                    AddFinding(rep, true, "DUPLICATE_RAIDER_ID", pid, $"Duplicate raider party id \"{pid}\".");
                string site = r.Str("site", string.Empty);
                if (knownPorts.Count > 0 && !string.IsNullOrEmpty(site) && !knownPorts.Contains(site))
                    AddFinding(rep, true, "UNKNOWN_RAIDER_SITE", pid, $"Raider \"{label}\" targets unknown port \"{site}\".");

                var carrier = r["carrier"];
                string cUnit = carrier.IsObject ? carrier.Str("unit", string.Empty) : string.Empty;
                if (knownUnits.Count > 0 && !string.IsNullOrEmpty(cUnit) && !knownUnits.Contains(cUnit))
                    AddFinding(rep, true, "UNKNOWN_CARRIER_UNIT", pid, $"Raider \"{label}\" carrier uses unknown unit \"{cUnit}\".");

                var cCell = carrier.IsObject ? carrier["cell"].AsArray() : null;
                var rCell = carrier.IsObject ? carrier["ramp"].AsArray() : null;
                int cx = cCell != null && cCell.Count >= 2 ? cCell[0].AsInt(20) : 20;
                int cy = cCell != null && cCell.Count >= 2 ? cCell[1].AsInt(0) : 0;
                int rx = rCell != null && rCell.Count >= 2 ? rCell[0].AsInt(22) : 22;
                int ry = rCell != null && rCell.Count >= 2 ? rCell[1].AsInt(0) : 0;
                int dist = Math.Max(Math.Abs(rx - cx), Math.Abs(ry - cy));
                if (dist < 1 || dist > RampReachCells)
                    AddFinding(rep, true, "RAMP_OUT_OF_REACH", pid, $"Raider \"{label}\" ramp distance ({dist}) outside 1..={RampReachCells}.");

                bool headingsOk = !carrier.IsObject || HeadingOnTurn(carrier.Long("heading_mdeg", 0L));
                var hulls = r["units"].AsArray();
                for (int h = 0; hulls != null && h < hulls.Count; h++)
                    headingsOk &= !hulls[h].IsObject || HeadingOnTurn(hulls[h].Long("heading_mdeg", 0L));
                if (!headingsOk)
                    AddFinding(rep, true, "INVALID_HEADING", pid, $"Raider \"{pid}\" has a heading outside 0..=359999 millidegrees.");

                int resolve = r.Int("resolve_permille", 500);
                if (resolve < 0 || resolve > 1000)
                    AddFinding(rep, true, "INVALID_RESOLVE", pid, $"Raider \"{label}\" resolve_permille ({resolve}) outside 0..=1000.");

                var units = r["units"].AsArray();
                int uCount = units != null ? units.Count : 0;
                if (uCount == 0 || uCount > 22)
                    AddFinding(rep, true, "INVALID_UNIT_COUNT", pid, $"Raider \"{label}\" fields {uCount} hulls (must be 1..=22).");
                if (units != null)
                {
                    for (int u = 0; u < units.Count; u++)
                    {
                        if (!units[u].IsObject) continue;
                        string uid = units[u].Str("unit", string.Empty);
                        if (knownUnits.Count > 0 && !string.IsNullOrEmpty(uid) && !knownUnits.Contains(uid))
                            AddFinding(rep, true, "UNKNOWN_RAIDER_UNIT", pid, $"Raider hull uses unknown unit \"{uid}\".");
                        if (!units[u]["resolve_permille"].IsNull)
                        {
                            int uRes = units[u].Int("resolve_permille", 500);
                            if (uRes < 0 || uRes > 1000)
                                AddFinding(rep, true, "INVALID_RESOLVE", pid, $"Raider hull resolve_permille ({uRes}) outside 0..=1000.");
                        }
                    }
                }

                var dir = r["director"];
                if (dir.IsObject)
                {
                    int threat = dir.Int("threat", 2);
                    if (threat < 1)
                        AddFinding(rep, true, "INVALID_THREAT", pid, $"Raider \"{pid}\" director must send at least one hull (threat {threat}).");
                    else if (threat > Math.Max(1, uCount))
                        AddFinding(rep, false, "THREAT_EXCEEDS_HULLS", pid, $"Raider \"{pid}\" director threat ({threat}) is more than its {uCount} hull(s).");
                    int cd = dir.Int("cooldown_ic_s", 43200);
                    if (cd < 0)
                        AddFinding(rep, true, "INVALID_COOLDOWN", pid, $"Raider \"{pid}\" director cooldown_ic_s ({cd}) must not be negative.");
                    int pf = dir.Int("presence_flights", 3);
                    long oreKg = dir.Long("ore_kg", 1000);
                    if (pf < 0 || oreKg < 0)
                        AddFinding(rep, true, "INVALID_DIRECTOR_THRESHOLD", pid, $"Raider \"{pid}\" director thresholds (presence_flights={pf}, ore_kg={oreKg}) must not be negative.");
                }
            }
            FinalizeAudit(rep);
            return rep;
        }

        private static bool HeadingOnTurn(long mdeg) => mdeg >= 0L && mdeg < 360000L;

        private static int RepairHeading(JsonNode hull)
        {
            long mdeg = hull.Long("heading_mdeg", 0L);
            if (HeadingOnTurn(mdeg)) return 0;
            hull["heading_mdeg"] = JsonNode.FromLong(((mdeg % 360000L) + 360000L) % 360000L);
            return 1;
        }

        private static int RepairResolve(JsonNode crew)
        {
            if (crew["resolve_permille"].IsNull) return 0;
            int resolve = crew.Int("resolve_permille", 500);
            if (resolve >= 0 && resolve <= 1000) return 0;
            crew["resolve_permille"] = JsonNode.FromLong(Math.Max(0, Math.Min(1000, resolve)));
            return 1;
        }

        private static int RepairLeast(JsonNode director, string key, long least)
        {
            if (director[key].IsNull || director.Long(key, least) >= least) return 0;
            director[key] = JsonNode.FromLong(least);
            return 1;
        }

        /// <summary>
        /// Repair the raider fields that the server refuses and that have one plain answer. What it takes,
        /// and what only the author can decide (names, hulls, units, sites), stays as it is.
        /// </summary>
        public static JsonNode RepairRaiders(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var list = next["raiders"].AsArray();
            if (list == null) return doc;
            int fixes = 0;
            if (next.Int("schema", 0) != 5) { next["schema"] = JsonNode.FromLong(5); fixes++; }
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var seenOrganizations = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (!r.IsObject) continue;
                string rawId = r.Str("id", string.Empty);
                string baseId = string.IsNullOrWhiteSpace(rawId) ? $"raider_{i}" : rawId.Trim();
                string uniqueId = baseId;
                int suffix = 2;
                while (!seenIds.Add(uniqueId)) uniqueId = $"{baseId}_{suffix++}";
                if (!string.Equals(uniqueId, rawId, StringComparison.Ordinal)) { r["id"] = JsonNode.FromString(uniqueId); fixes++; }

                string organization = r.Str("organization", string.Empty);
                if (!string.IsNullOrWhiteSpace(organization) && !seenOrganizations.Add(organization))
                {
                    organization = UniqueOrganization(list, organization);
                    r["organization"] = JsonNode.FromString(organization);
                    seenOrganizations.Add(organization);
                    fixes++;
                }

                var carrier = r["carrier"];
                if (carrier.IsObject)
                {
                    var cCell = carrier["cell"].AsArray();
                    var rCell = carrier["ramp"].AsArray();
                    int cx = cCell != null && cCell.Count >= 2 ? cCell[0].AsInt(20) : 20;
                    int cy = cCell != null && cCell.Count >= 2 ? cCell[1].AsInt(0) : 0;
                    int rx = rCell != null && rCell.Count >= 2 ? rCell[0].AsInt(22) : 22;
                    int ry = rCell != null && rCell.Count >= 2 ? rCell[1].AsInt(0) : 0;
                    int dist = Math.Max(Math.Abs(rx - cx), Math.Abs(ry - cy));
                    if (dist < 1 || dist > RampReachCells)
                    {
                        var ramp = JsonNode.NewArray();
                        ramp.Add(JsonNode.FromLong(cx + 3));
                        ramp.Add(JsonNode.FromLong(cy));
                        carrier["ramp"] = ramp;
                        fixes++;
                    }
                    fixes += RepairHeading(carrier);
                }
                fixes += RepairResolve(r);
                var units = r["units"].AsArray();
                for (int u = 0; units != null && u < units.Count; u++)
                {
                    if (!units[u].IsObject) continue;
                    fixes += RepairHeading(units[u]) + RepairResolve(units[u]);
                }
                var director = r["director"];
                if (director.IsObject)
                {
                    fixes += RepairLeast(director, "threat", 1L) + RepairLeast(director, "cooldown_ic_s", 0L)
                        + RepairLeast(director, "presence_flights", 0L) + RepairLeast(director, "ore_kg", 0L);
                }
            }
            fixedCount = fixes;
            return fixes > 0 ? next : doc;
        }

        public static JsonNode MutateRaiderUnits(JsonNode doc, int partyIndex, bool addUnit, string unitId = "tacsim.unit.line_tank", string unitName = "Raider Hull", int removeIndex = -1)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var raiders = next["raiders"].AsArray();
            if (raiders == null || partyIndex < 0 || partyIndex >= raiders.Count || !raiders[partyIndex].IsObject) return doc;
            var party = raiders[partyIndex];
            var units = party["units"].AsArray();
            if (units == null)
            {
                var created = JsonNode.NewArray();
                party["units"] = created;
                units = created.AsArray();
            }
            if (addUnit)
            {
                var u = JsonNode.NewObject();
                u["unit"] = JsonNode.FromString(string.IsNullOrEmpty(unitId) ? "tacsim.unit.line_tank" : unitId);
                u["name"] = JsonNode.FromString(string.IsNullOrEmpty(unitName) ? "Raider Hull" : unitName);
                u["heading_mdeg"] = JsonNode.FromLong(party["carrier"].IsObject ? party["carrier"].Long("heading_mdeg", 0L) : 0L);
                units.Add(u);
            }
            else if (removeIndex >= 0 && removeIndex < units.Count && units.Count > 1)
            {
                units.RemoveAt(removeIndex);
            }
            return next;
        }

        public static StudioEncounterAuditReport AuditProvingScenarios(JsonNode doc, ContentStudioCatalog catalog = null)
        {
            var rep = new StudioEncounterAuditReport();
            if (doc == null || !doc.IsObject) return rep;
            if (doc.Int("format", 0) != 1)
                AddFinding(rep, true, "INVALID_SCENARIOS_FORMAT", "format", $"Proving scenarios format must be 1 (found {doc.Int("format", 0)}).");
            if (string.IsNullOrWhiteSpace(doc.Str("ground", string.Empty)))
                AddFinding(rep, true, "MISSING_GROUND_ARENA", "ground", "Proving scenarios requires a non-empty ground arena id.");

            var knownUnits = new HashSet<string>(StringComparer.Ordinal);
            if (catalog != null)
                for (int i = 0; i < catalog.Units.Count; i++) knownUnits.Add(catalog.Units[i].UnitId);
            if (doc["chassis"].IsObject)
            {
                string[] tiers = { "I", "II", "III" };
                for (int t = 0; t < tiers.Length; t++)
                {
                    string uid = doc["chassis"].Str(tiers[t], string.Empty).Trim();
                    if (string.IsNullOrEmpty(uid))
                        AddFinding(rep, true, "MISSING_CHASSIS_TIER", "chassis." + tiers[t], $"Proving chassis tier {tiers[t]} must name a unit id.");
                }
                if (knownUnits.Count > 0)
                {
                    foreach (var kv in doc["chassis"].AsObject())
                    {
                        string uid = kv.Value.AsString(string.Empty).Trim();
                        if (!string.IsNullOrEmpty(uid) && !knownUnits.Contains(uid))
                            AddFinding(rep, true, "UNKNOWN_CHASSIS_UNIT", "chassis." + kv.Key, $"Chassis tier {kv.Key} references unknown unit \"{uid}\".");
                    }
                }
            }
            var arr = doc["scenarios"].AsArray();
            var names = new List<string>();
            for (int i = 0; arr != null && i < arr.Count; i++) names.Add(arr[i].IsObject ? arr[i].Str("name", string.Empty) : string.Empty);
            if (names.Count != ProvingScenarioNames.Length || !Array.TrueForAll(ProvingScenarioNames, names.Contains))
            {
                AddFinding(rep, true, "INVALID_SCENARIO_SET", "scenarios",
                    $"The server takes exactly three scenarios, named {string.Join(", ", ProvingScenarioNames)} (found {(names.Count > 0 ? string.Join(", ", names) : "none")}).");
            }
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    var sc = arr[i];
                    if (!sc.IsObject) continue;
                    string rawName = names[i].Trim();
                    string name = string.IsNullOrEmpty(rawName) ? $"scenario_{i}" : rawName;
                    string mode = sc.Str("mode", string.Empty).Trim();
                    if (mode != "skirmish" && mode != "hold")
                        AddFinding(rep, true, "INVALID_SCENARIO_MODE", name, $"Scenario \"{name}\" mode \"{mode}\" must be \"skirmish\" or \"hold\".");

                    var red = sc["red"].AsArray();
                    var blue = sc["blue"].AsArray();
                    int rCount = red != null ? red.Count : 0;
                    int bCount = blue != null ? blue.Count : 0;
                    if (rCount != bCount)
                        AddFinding(rep, false, "ASYMMETRIC_SPAWN_COUNT", name, $"Scenario \"{name}\" asymmetric spawn count ({rCount} vs {bCount}).");
                    if ((rCount > 0 && rCount != 6) || (bCount > 0 && bCount != 6))
                        AddFinding(rep, true, "INVALID_DEPLOYMENT_SIZE", name, $"Scenario \"{name}\" non-empty deployments must have exactly 6 cells per side (found Red {rCount}, Blue {bCount}).");
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    CheckCells(rep, name, red, seen);
                    CheckCells(rep, name, blue, seen);
                }
            }
            FinalizeAudit(rep);
            return rep;
        }

        private static void CheckCells(StudioEncounterAuditReport rep, string name, List<JsonNode> arr, HashSet<string> seen)
        {
            if (arr == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                var p = arr[i].AsArray();
                if (p == null || p.Count < 2) continue;
                int x = p[0].AsInt(0), y = p[1].AsInt(0);
                if (x < 0 || x > 255 || y < 0 || y > 255)
                    AddFinding(rep, true, "OUT_OF_BOUNDS_SPAWN", name, $"Spawn cell [{x},{y}] outside 0..=255.");
                if (!seen.Add($"{x},{y}"))
                    AddFinding(rep, true, "DUPLICATE_SPAWN_CELL", name, $"Duplicate spawn cell [{x},{y}].");
            }
        }

        private static (int x, int y) PickFreeCell(int prefX, int prefY, HashSet<string> occupied)
        {
            int x0 = Math.Max(0, Math.Min(255, prefX));
            int y0 = Math.Max(0, Math.Min(255, prefY));
            if (occupied.Add($"{x0},{y0}")) return (x0, y0);
            for (int d = 1; d <= 255; d++)
            {
                int right = x0 + d;
                if (right <= 255 && occupied.Add($"{right},{y0}")) return (right, y0);
                int left = x0 - d;
                if (left >= 0 && occupied.Add($"{left},{y0}")) return (left, y0);
            }
            return (x0, y0);
        }

        /// <summary>
        /// Repair the scenario fields that the server refuses: format, ground, chassis tiers, spaces round a
        /// mode, and a side that has cells but not six. It never adds, renames or removes a scenario, and never
        /// moves a cell. A mode that is not a known word stays as the author wrote it.
        /// </summary>
        public static JsonNode RepairProvingScenarios(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            int fixes = 0;
            if (next.Int("format", 0) != 1)
            {
                next["format"] = JsonNode.FromLong(1);
                fixes++;
            }
            if (string.IsNullOrWhiteSpace(next.Str("ground", string.Empty)))
            {
                next["ground"] = JsonNode.FromString("tacsim.arena.proving_ground");
                fixes++;
            }
            if (!next["chassis"].IsObject) next["chassis"] = JsonNode.NewObject();
            string[] tiers = { "I", "II", "III" };
            string[] defaults = { "tacsim.unit.line_tank", "tacsim.unit.line_tank", "tacsim.unit.heavy_mk1" };
            for (int t = 0; t < tiers.Length; t++)
            {
                if (!string.IsNullOrWhiteSpace(next["chassis"].Str(tiers[t], string.Empty))) continue;
                next["chassis"][tiers[t]] = JsonNode.FromString(defaults[t]);
                fixes++;
            }

            var arr = next["scenarios"].AsArray();
            for (int i = 0; arr != null && i < arr.Count; i++)
            {
                var sc = arr[i];
                if (!sc.IsObject) continue;
                string mode = sc.Str("mode", string.Empty);
                string word = mode.Trim();
                if (word != mode && (word == "skirmish" || word == "hold"))
                {
                    sc["mode"] = JsonNode.FromString(word);
                    fixes++;
                }
                var occupied = new HashSet<string>(StringComparer.Ordinal);
                string[] sides = { "red", "blue" };
                foreach (string side in sides)
                    foreach (var c in CellsOf(sc[side])) occupied.Add($"{c.x},{c.y}");
                foreach (string side in sides)
                {
                    var cells = CellsOf(sc[side]);
                    if (cells.Count == 0 || cells.Count == ProvingDeploymentCells) continue;
                    var last = cells[cells.Count - 1];
                    for (int step = 1; cells.Count < ProvingDeploymentCells; step++)
                        cells.Add(PickFreeCell(last.x, last.y + step, occupied));
                    if (cells.Count > ProvingDeploymentCells)
                        cells.RemoveRange(ProvingDeploymentCells, cells.Count - ProvingDeploymentCells);
                    sc[side] = ToCellArray(cells);
                    fixes++;
                }
            }
            fixedCount = fixes;
            return fixes > 0 ? next : doc;
        }

        private static List<(int x, int y)> CellsOf(JsonNode side)
        {
            var outList = new List<(int x, int y)>();
            var arr = side.AsArray();
            if (arr == null) return outList;
            for (int i = 0; i < arr.Count; i++)
            {
                var p = arr[i].AsArray();
                outList.Add(p == null || p.Count < 2 ? (0, 0) : (p[0].AsInt(0), p[1].AsInt(0)));
            }
            return outList;
        }

        private static JsonNode ToCellArray(List<(int x, int y)> cells)
        {
            var arr = JsonNode.NewArray();
            for (int i = 0; i < cells.Count; i++)
            {
                var pt = JsonNode.NewArray();
                pt.Add(JsonNode.FromLong(cells[i].x));
                pt.Add(JsonNode.FromLong(cells[i].y));
                arr.Add(pt);
            }
            return arr;
        }

        public static StudioEncounterAuditReport AuditPicketCast(
            JsonNode doc,
            ContentStudioCatalog catalog = null,
            IReadOnlyDictionary<string, string> doctrineSources = null)
        {
            var rep = new StudioEncounterAuditReport();
            if (doc == null || !doc.IsObject) return rep;
            var picket = AnalyzePicketCast(doc, doctrineSources);
            var knownUnits = new HashSet<string>(StringComparer.Ordinal);
            if (catalog != null)
                for (int i = 0; i < catalog.Units.Count; i++) knownUnits.Add(catalog.Units[i].UnitId);

            string[] keys = { "corvette", "raider", "interdictor" };
            for (int i = 0; i < keys.Length; i++)
            {
                var a = doc[keys[i]];
                if (!a.IsObject) continue;
                string uid = a.Str("unit", string.Empty);
                if (knownUnits.Count > 0 && !string.IsNullOrEmpty(uid) && !knownUnits.Contains(uid))
                    AddFinding(rep, true, "UNKNOWN_PICKET_UNIT", keys[i], $"Actor \"{keys[i]}\" references unknown unit \"{uid}\".");
                string docName = a.Str("doctrine", string.Empty);
                string state = PicketDigestState(docName, a.Str("doctrine_sha256", string.Empty), doctrineSources);
                if (state == "malformed")
                    AddFinding(rep, true, "INVALID_DOCTRINE_SHA256", keys[i], $"Picket actor \"{keys[i]}\" doctrine_sha256 must be 64 lowercase hex characters.");
                else if (state == "stale")
                    AddFinding(rep, true, "STALE_DOCTRINE_SHA256", keys[i], $"Picket actor \"{keys[i]}\" pins a digest that is not that of \"{docName}\".");
            }
            if (picket.DroneDigestState == "malformed")
                AddFinding(rep, true, "INVALID_DOCTRINE_SHA256", "drone", "Drone doctrine_sha256 must be 64 lowercase hex characters.");
            else if (picket.DroneDigestState == "stale")
                AddFinding(rep, true, "STALE_DOCTRINE_SHA256", "drone", $"Drone pins a digest that is not that of \"{doc["drone"].Str("doctrine", string.Empty)}\".");
            if (picket.HasIntercept)
            {
                if (picket.ClosingSpeedMs <= 0.0)
                    AddFinding(rep, false, "DIVERGING_INTERCEPT_VECTOR", "raider", $"Raider and corvette are diverging ({picket.ClosingSpeedMs:0.#} m/s).");
                else if (picket.ClosestApproachKm > 50.0)
                    AddFinding(rep, false, "WIDE_MISS_CPA", "raider", $"Closest approach ({picket.ClosestApproachKm:0.##} km) exceeds 50 km envelope.");
            }
            if (picket.HasInterdictorIntercept)
            {
                if (picket.InterdictorClosingSpeedMs <= 0.0)
                    AddFinding(rep, false, "DIVERGING_INTERCEPT_VECTOR", "interdictor", $"Interdictor and corvette are diverging ({picket.InterdictorClosingSpeedMs:0.#} m/s).");
                else if (picket.InterdictorClosestApproachKm > 50.0)
                    AddFinding(rep, false, "WIDE_MISS_CPA", "interdictor", $"Interdictor closest approach ({picket.InterdictorClosestApproachKm:0.##} km) exceeds 50 km envelope.");
            }
            FinalizeAudit(rep);
            return rep;
        }

        /// <summary>
        /// Bring the doctrine pins up to date: the digest of the text where
        /// <paramref name="doctrineSources"/> has it, else lower case for a digest in capitals. Positions
        /// and velocities are the author's.
        /// </summary>
        public static JsonNode RepairPicketDigests(
            JsonNode doc,
            out int fixedCount,
            IReadOnlyDictionary<string, string> doctrineSources = null)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            string[] keys = { "corvette", "raider", "interdictor", "drone" };
            for (int i = 0; i < keys.Length; i++)
            {
                var node = next[keys[i]];
                if (!node.IsObject) continue;
                string pinned = node.Str("doctrine_sha256", string.Empty);
                string trimmed = pinned.Trim();
                string right = pinned;
                if (doctrineSources != null && doctrineSources.TryGetValue(node.Str("doctrine", string.Empty), out string src))
                    right = TacSimMindEnvelopeModel.ComputeSha256HexUtf8(TacSimMindEnvelopeModel.ScriptFileText(src));
                else if (IsLowerHex64(trimmed.ToLowerInvariant()))
                    right = trimmed.ToLowerInvariant();
                if (string.Equals(right, pinned, StringComparison.Ordinal)) continue;
                node["doctrine_sha256"] = JsonNode.FromString(right);
                fixedCount++;
            }
            return fixedCount > 0 ? next : doc;
        }

        /// <summary>
        /// What a pin says about the doctrine's text: the server compares the two at Check. "unchecked"
        /// when the text is not here to hash.
        /// </summary>
        public static string PicketDigestState(string doctrine, string sha256, IReadOnlyDictionary<string, string> doctrineSources = null)
        {
            if (!IsLowerHex64(sha256)) return "malformed";
            if (doctrineSources == null || !doctrineSources.TryGetValue(doctrine ?? string.Empty, out string src)) return "unchecked";
            return string.Equals(TacSimMindEnvelopeModel.ComputeSha256HexUtf8(TacSimMindEnvelopeModel.ScriptFileText(src)), sha256, StringComparison.Ordinal) ? "match" : "stale";
        }

        /// <summary>The doctrine texts among a workspace's documents, by doctrine name.</summary>
        public static Dictionary<string, string> DoctrineSourcesOf(IEnumerable<JsonNode> docs)
        {
            var sources = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var doc in docs)
            {
                if (doc == null || !doc.IsObject || doc.Str("kind", string.Empty) != "mind_script") continue;
                string path = doc.Str("repo_path", string.Empty);
                string source = doc.Str("source", null);
                const string dir = "minds/", ext = ".rhai";
                if (source != null && path.Length > dir.Length + ext.Length
                    && path.StartsWith(dir, StringComparison.Ordinal) && path.EndsWith(ext, StringComparison.Ordinal))
                    sources[path.Substring(dir.Length, path.Length - dir.Length - ext.Length)] = source;
            }
            return sources;
        }

        private static void AddFinding(StudioEncounterAuditReport rep, bool isError, string code, string subject, string msg)
        {
            rep.Findings.Add(new StudioEncounterAuditFinding { IsError = isError, Code = code, Subject = subject, Message = msg });
        }

        private static void FinalizeAudit(StudioEncounterAuditReport rep)
        {
            int errs = 0;
            for (int i = 0; i < rep.Findings.Count; i++) if (rep.Findings[i].IsError) errs++;
            rep.ErrorCount = errs;
            rep.WarningCount = rep.Findings.Count - errs;
            rep.EncounterScore = Math.Max(0, 100 - rep.ErrorCount * 18 - rep.WarningCount * 8);
        }

        private static string NextUniqueEncounterKey(IEnumerable<string> existing, string baseKey)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (existing != null)
            {
                foreach (string k in existing)
                    if (!string.IsNullOrEmpty(k)) seen.Add(k);
            }
            string clean = string.IsNullOrWhiteSpace(baseKey) ? "item" : baseKey.Trim();
            string first = clean + "_copy";
            if (!seen.Contains(first)) return first;
            int n = 2;
            while (seen.Contains(first + "_" + n)) n++;
            return first + "_" + n;
        }

        /// <summary>The server's limit on an organization's name, in UTF-8 bytes (`field/raiders.rs`).</summary>
        private const int MaxOrganizationBytes = 40;

        /// <summary>The server takes an organization once in the table: the name as asked, or with a number.</summary>
        private static string UniqueOrganization(List<JsonNode> raiders, string desired)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < raiders.Count; i++)
                if (raiders[i].IsObject) seen.Add(raiders[i].Str("organization", string.Empty));
            if (!seen.Contains(desired)) return desired;
            string stem = desired;
            for (int n = 2; ; n++)
            {
                while (Encoding.UTF8.GetByteCount($"{stem} {n}") > MaxOrganizationBytes)
                    stem = stem.Substring(0, stem.Length - (stem.Length > 1 && char.IsLowSurrogate(stem[stem.Length - 1]) ? 2 : 1));
                string name = $"{stem.TrimEnd()} {n}";
                if (!seen.Contains(name)) return name;
            }
        }

        public static JsonNode DuplicateRaiderParty(JsonNode doc, int partyIndex, out int newIndex, out string newId)
        {
            newIndex = -1;
            newId = string.Empty;
            if (doc == null || !doc.IsObject) return doc;
            var rawList = doc["raiders"].AsArray();
            if (rawList == null || partyIndex < 0 || partyIndex >= rawList.Count) return doc;
            var existingIds = new List<string>(rawList.Count);
            for (int i = 0; i < rawList.Count; i++)
                existingIds.Add(rawList[i].IsObject ? rawList[i].Str("id", $"raider_{i}") : $"raider_{i}");
            string baseId = rawList[partyIndex].IsObject ? rawList[partyIndex].Str("id", $"raider_{partyIndex}") : $"raider_{partyIndex}";
            newId = NextUniqueEncounterKey(existingIds, baseId);
            var clone = doc.Clone();
            var oldList = clone["raiders"].AsArray();
            var copy = oldList[partyIndex].Clone();
            copy["id"] = JsonNode.FromString(newId);
            string lbl = copy.Str("label", string.Empty);
            if (!string.IsNullOrWhiteSpace(lbl))
                copy["label"] = JsonNode.FromString(lbl.Trim() + " (Copy)");
            string organization = copy.Str("organization", null);
            if (organization != null)
                copy["organization"] = JsonNode.FromString(UniqueOrganization(oldList, organization));
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldList.Count; i++)
            {
                updated.Add(oldList[i]);
                if (i == partyIndex) updated.Add(copy);
            }
            clone["raiders"] = updated;
            newIndex = partyIndex + 1;
            return clone;
        }

        public static JsonNode RemoveRaiderParty(JsonNode doc, int partyIndex, out bool removed, out int nextIndex)
        {
            removed = false;
            nextIndex = 0;
            if (doc == null || !doc.IsObject) return doc;
            var rawList = doc["raiders"].AsArray();
            if (rawList == null || rawList.Count <= 1 || partyIndex < 0 || partyIndex >= rawList.Count)
            {
                nextIndex = rawList != null ? Math.Max(0, Math.Min(partyIndex, rawList.Count - 1)) : 0;
                return doc;
            }
            var clone = doc.Clone();
            var oldList = clone["raiders"].AsArray();
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldList.Count; i++)
            {
                if (i == partyIndex) continue;
                updated.Add(oldList[i]);
            }
            clone["raiders"] = updated;
            removed = true;
            nextIndex = Math.Min(partyIndex, updated.Count - 1);
            return clone;
        }

        public static JsonNode UpdateRaiderPartyCells(
            JsonNode doc,
            int partyIndex,
            int? carrierX = null,
            int? carrierY = null,
            int? rampX = null,
            int? rampY = null,
            string site = null)
        {
            if (doc == null || !doc.IsObject) return doc;
            var rawList = doc["raiders"].AsArray();
            if (rawList == null || partyIndex < 0 || partyIndex >= rawList.Count || !rawList[partyIndex].IsObject) return doc;
            var clone = doc.Clone();
            var party = clone["raiders"][partyIndex];
            if (site != null) party["site"] = JsonNode.FromString(site);
            if (carrierX.HasValue || carrierY.HasValue || rampX.HasValue || rampY.HasValue)
            {
                if (!party["carrier"].IsObject) party["carrier"] = JsonNode.NewObject();
                var carrier = party["carrier"];
                if (carrierX.HasValue || carrierY.HasValue)
                {
                    var curC = carrier["cell"].AsArray();
                    int cx = carrierX ?? (curC != null && curC.Count >= 2 ? curC[0].AsInt(20) : 20);
                    int cy = carrierY ?? (curC != null && curC.Count >= 2 ? curC[1].AsInt(0) : 0);
                    var nc = JsonNode.NewArray(); nc.Add(JsonNode.FromLong(cx)); nc.Add(JsonNode.FromLong(cy));
                    carrier["cell"] = nc;
                }
                if (rampX.HasValue || rampY.HasValue)
                {
                    var curR = carrier["ramp"].AsArray();
                    int rx = rampX ?? (curR != null && curR.Count >= 2 ? curR[0].AsInt(22) : 22);
                    int ry = rampY ?? (curR != null && curR.Count >= 2 ? curR[1].AsInt(0) : 0);
                    var nr = JsonNode.NewArray(); nr.Add(JsonNode.FromLong(rx)); nr.Add(JsonNode.FromLong(ry));
                    carrier["ramp"] = nr;
                }
            }
            return clone;
        }

        public static JsonNode MutateScenarioSpawn(JsonNode doc, int scenarioIndex, string side, bool add, int x = 104, int y = 97, int removeIndex = -1)
        {
            if (doc == null || !doc.IsObject) return doc;
            string normSide = string.Equals(side, "blue", StringComparison.OrdinalIgnoreCase) ? "blue" : "red";
            var rawList = doc["scenarios"].AsArray();
            if (rawList == null || scenarioIndex < 0 || scenarioIndex >= rawList.Count || !rawList[scenarioIndex].IsObject) return doc;
            var rawCells = rawList[scenarioIndex][normSide].AsArray();
            if (!add && (rawCells == null || rawCells.Count <= 1 || removeIndex < 0 || removeIndex >= rawCells.Count))
                return doc;

            var clone = doc.Clone();
            var sc = clone["scenarios"][scenarioIndex];
            var oldCells = sc[normSide].AsArray();
            var updated = JsonNode.NewArray();
            if (oldCells != null)
            {
                for (int i = 0; i < oldCells.Count; i++)
                {
                    if (!add && i == removeIndex) continue;
                    updated.Add(oldCells[i]);
                }
            }
            if (add)
            {
                var pt = JsonNode.NewArray();
                pt.Add(JsonNode.FromLong(Math.Max(0, Math.Min(255, x))));
                pt.Add(JsonNode.FromLong(Math.Max(0, Math.Min(255, y))));
                updated.Add(pt);
            }
            sc[normSide] = updated;
            return clone;
        }

        public static JsonNode UpdateScenarioSpawnCell(JsonNode doc, int scenarioIndex, string side, int cellIndex, int x, int y)
        {
            if (doc == null || !doc.IsObject) return doc;
            string normSide = string.Equals(side, "blue", StringComparison.OrdinalIgnoreCase) ? "blue" : "red";
            var rawList = doc["scenarios"].AsArray();
            if (rawList == null || scenarioIndex < 0 || scenarioIndex >= rawList.Count || !rawList[scenarioIndex].IsObject) return doc;
            var rawCells = rawList[scenarioIndex][normSide].AsArray();
            if (rawCells == null || cellIndex < 0 || cellIndex >= rawCells.Count) return doc;

            var clone = doc.Clone();
            var oldCells = clone["scenarios"][scenarioIndex][normSide].AsArray();
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldCells.Count; i++)
            {
                if (i == cellIndex)
                {
                    var pt = JsonNode.NewArray();
                    pt.Add(JsonNode.FromLong(Math.Max(0, Math.Min(255, x))));
                    pt.Add(JsonNode.FromLong(Math.Max(0, Math.Min(255, y))));
                    updated.Add(pt);
                }
                else
                {
                    updated.Add(oldCells[i]);
                }
            }
            clone["scenarios"][scenarioIndex][normSide] = updated;
            return clone;
        }

        /// <summary>
        /// Set a proving scenario's mode. The server fixes the set and its names
        /// (<see cref="ProvingScenarioNames"/>), so nothing here adds, renames or removes one.
        /// </summary>
        public static JsonNode UpdateProvingScenarioMode(JsonNode doc, int scenarioIndex, string mode)
        {
            if (doc == null || !doc.IsObject || (mode != "skirmish" && mode != "hold")) return doc;
            var rawList = doc["scenarios"].AsArray();
            if (rawList == null || scenarioIndex < 0 || scenarioIndex >= rawList.Count || !rawList[scenarioIndex].IsObject) return doc;
            var clone = doc.Clone();
            clone["scenarios"][scenarioIndex]["mode"] = JsonNode.FromString(mode);
            return clone;
        }

        private static string NextUniquePresetKey(IEnumerable<string> existing, string desired)
        {
            var seen = new HashSet<string>(existing, StringComparer.Ordinal);
            if (!seen.Contains(desired)) return desired;
            int n = 2;
            while (seen.Contains($"{desired}_{n}")) n++;
            return $"{desired}_{n}";
        }

        public static StudioRaiderBudgetReport EvaluateRaiderPartyBudget(
            StudioRaiderPartySummary party,
            ContentStudioCatalog catalog = null)
        {
            var rep = new StudioRaiderBudgetReport();
            if (party == null) return rep;

            var unitById = new Dictionary<string, StudioUnitCatalogEntry>(StringComparer.Ordinal);
            if (catalog != null && catalog.Units != null)
            {
                for (int i = 0; i < catalog.Units.Count; i++)
                    unitById[catalog.Units[i].UnitId] = catalog.Units[i];
            }

            int heavy = 0;
            int armor = 0;
            int internals = 0;
            for (int i = 0; i < party.UnitIds.Count; i++)
            {
                string uid = party.UnitIds[i] ?? string.Empty;
                bool idHeavy = uid.IndexOf("heavy", StringComparison.OrdinalIgnoreCase) >= 0;
                if (unitById.TryGetValue(uid, out var cat) && cat.TotalArmor > 0)
                {
                    armor += cat.TotalArmor;
                    internals += Math.Max(0, cat.TotalInternals);
                    if (idHeavy || cat.TotalArmor >= 1200) heavy++;
                }
                else
                {
                    if (idHeavy) heavy++;
                    armor += idHeavy ? 1600 : 800;
                    internals += idHeavy ? 320 : 180;
                }
            }

            int clampedResolve = Math.Max(0, Math.Min(1000, party.ResolvePermille));
            int moralePct = (int)Math.Round(clampedResolve / 10.0, MidpointRounding.AwayFromZero);
            double baseCombat = armor * 0.45 + internals * 1.2;
            double moraleMult = 0.5 + clampedResolve / 2000.0;
            int score = (int)Math.Round(baseCombat * moraleMult, MidpointRounding.AwayFromZero);
            string tier = score < 1200 ? "low" : score < 2500 ? "moderate" : score < 4500 ? "high" : "extreme";

            rep.HullCount = party.UnitIds.Count;
            rep.HeavyHullCount = heavy;
            rep.EstimatedTotalArmor = armor;
            rep.EstimatedTotalInternals = internals;
            rep.MoraleFactorPct = moralePct;
            rep.ThreatBudgetScore = score;
            rep.DifficultyTier = tier;
            rep.RecommendedDirectorThreat = Math.Max(1, Math.Min(22, rep.HullCount));
            return rep;
        }

        public static JsonNode AddRaiderWaveFromPreset(
            JsonNode doc,
            string presetId,
            ContentStudioCatalog catalog,
            out int partyIndex,
            out string partyId)
        {
            partyIndex = -1;
            partyId = string.Empty;
            if (doc == null || !doc.IsObject) return doc;
            var clone = doc.Clone();
            if (!clone["raiders"].IsArray) clone["raiders"] = JsonNode.NewArray();
            if (clone.Int("schema", 0) != 5) clone["schema"] = JsonNode.FromLong(5);

            var list = clone["raiders"].AsArray();
            var existingIds = new List<string>(list.Count);
            for (int i = 0; i < list.Count; i++)
                existingIds.Add(list[i].IsObject ? list[i].Str("id", $"raider_{i}") : $"raider_{i}");

            string site = (catalog != null && catalog.Ports.Count > 0 && !string.IsNullOrWhiteSpace(catalog.Ports[0].Id))
                ? catalog.Ports[0].Id.Trim()
                : "ahuna_port";

            string norm = string.IsNullOrWhiteSpace(presetId) ? "scout_probe" : presetId.Trim().ToLowerInvariant();
            string label;
            string leader;
            string org;
            int resolve;
            string carrierName;
            int cx, cy, rx, ry, heading;
            int presenceFlights, cooldownIcS;
            long oreKg;
            (string unit, string name)[] hulls;

            if (norm == "armored_picket")
            {
                label = "Armored Picket"; leader = "Sora Lind"; org = "Iron Picket Guild";
                resolve = 650; carrierName = "Picket Barge";
                cx = 34; cy = 8; rx = 37; ry = 8; heading = 270000;
                presenceFlights = 3; oreKg = 1200; cooldownIcS = 43200;
                hulls = new[]
                {
                    ("tacsim.unit.line_tank", "Picket One"),
                    ("tacsim.unit.line_tank", "Picket Two"),
                    ("tacsim.unit.line_tank", "Picket Three"),
                    ("tacsim.unit.heavy_mk1", "Picket Hammer"),
                };
            }
            else if (norm == "convoy_ambush")
            {
                label = "Convoy Ambush"; leader = "Maren Voss"; org = "Kirkwood Corsairs";
                resolve = 700; carrierName = "Corsair Lander";
                cx = -28; cy = 12; rx = -25; ry = 12; heading = 90000;
                presenceFlights = 4; oreKg = 1800; cooldownIcS = 36000;
                hulls = new[]
                {
                    ("tacsim.unit.line_tank", "Ambush One"),
                    ("tacsim.unit.line_tank", "Ambush Two"),
                    ("tacsim.unit.line_tank", "Ambush Three"),
                    ("tacsim.unit.line_tank", "Ambush Four"),
                    ("tacsim.unit.heavy_mk1", "Ambush Anvil"),
                };
            }
            else if (norm == "heavy_siege_line")
            {
                label = "Heavy Siege Line"; leader = "Vex Korin"; org = "Red Bastion Reavers";
                resolve = 900; carrierName = "Bastion Heavy Barge";
                cx = 42; cy = -14; rx = 39; ry = -14; heading = 270000;
                presenceFlights = 5; oreKg = 2500; cooldownIcS = 57600;
                hulls = new[]
                {
                    ("tacsim.unit.heavy_mk1", "Bastion One"),
                    ("tacsim.unit.heavy_mk1", "Bastion Two"),
                    ("tacsim.unit.heavy_mk1", "Bastion Three"),
                    ("tacsim.unit.line_tank", "Escort One"),
                    ("tacsim.unit.line_tank", "Escort Two"),
                    ("tacsim.unit.line_tank", "Escort Three"),
                };
            }
            else
            {
                norm = "scout_probe";
                label = "Scout Probe"; leader = "Dario Kest"; org = "Belt Outriders";
                resolve = 450; carrierName = "Outrider Skiff";
                cx = 26; cy = -4; rx = 29; ry = -4; heading = 90000;
                presenceFlights = 2; oreKg = 600; cooldownIcS = 28800;
                hulls = new[]
                {
                    ("tacsim.unit.line_tank", "Outrider One"),
                    ("tacsim.unit.line_tank", "Outrider Two"),
                };
            }

            partyId = NextUniquePresetKey(existingIds, $"tacsim.raider.{norm}");
            var partyNode = JsonNode.NewObject();
            partyNode["id"] = JsonNode.FromString(partyId);
            partyNode["label"] = JsonNode.FromString(label);
            partyNode["leader"] = JsonNode.FromString(leader);
            partyNode["organization"] = JsonNode.FromString(UniqueOrganization(list, org));
            partyNode["resolve_permille"] = JsonNode.FromLong(resolve);
            partyNode["site"] = JsonNode.FromString(site);

            var carrier = JsonNode.NewObject();
            carrier["unit"] = JsonNode.FromString("tacsim.unit.dray");
            carrier["name"] = JsonNode.FromString(carrierName);
            var cellArr = JsonNode.NewArray(); cellArr.Add(JsonNode.FromLong(cx)); cellArr.Add(JsonNode.FromLong(cy));
            carrier["cell"] = cellArr;
            carrier["heading_mdeg"] = JsonNode.FromLong(heading);
            var rampArr = JsonNode.NewArray(); rampArr.Add(JsonNode.FromLong(rx)); rampArr.Add(JsonNode.FromLong(ry));
            carrier["ramp"] = rampArr;
            partyNode["carrier"] = carrier;

            var unitsArr = JsonNode.NewArray();
            for (int i = 0; i < hulls.Length; i++)
            {
                var u = JsonNode.NewObject();
                u["unit"] = JsonNode.FromString(hulls[i].unit);
                u["name"] = JsonNode.FromString(hulls[i].name);
                u["heading_mdeg"] = JsonNode.FromLong(heading);
                unitsArr.Add(u);
            }
            partyNode["units"] = unitsArr;

            var dirNode = JsonNode.NewObject();
            dirNode["presence_flights"] = JsonNode.FromLong(presenceFlights);
            dirNode["ore_kg"] = JsonNode.FromLong(oreKg);
            dirNode["cooldown_ic_s"] = JsonNode.FromLong(cooldownIcS);
            dirNode["threat"] = JsonNode.FromLong(hulls.Length);
            partyNode["director"] = dirNode;

            list.Add(partyNode);
            partyIndex = list.Count - 1;
            return clone;
        }

        public sealed class StudioPicketEngagementSimReport
        {
            public string TargetKey = "raider";
            public double InitialRangeKm;
            public double ClosingSpeedMs;
            public double ClosestApproachKm;
            public int TimeToClosestApproachS;
            public bool EntersTorpedoRange;
            public double TimeToTorpedoS = -1.0;
            public bool EntersLaserRange;
            public double TimeToLaserS = -1.0;
            public bool EntersPdRange;
            public double TimeToPdS = -1.0;
            public string Verdict = "no_intercept";
        }

        public static JsonNode ApplyPicketEngagementPreset(JsonNode doc, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(presetId)) return doc;
            long[] cPos, cVel, rPos, rVel, iPos, iVel;
            switch (presetId.Trim())
            {
                case "close_patrol":
                    cPos = new[] { -6000L, 400L, 0L }; cVel = new[] { 13800L, 0L, 0L };
                    rPos = new[] { 120000L, 0L, 0L }; rVel = new[] { -20000L, 0L, 0L };
                    iPos = new[] { 18000L, 0L, 0L }; iVel = new[] { -20000L, 0L, 0L };
                    break;
                case "long_intercept":
                    cPos = new[] { -40000L, 12000L, 0L }; cVel = new[] { 18000L, 0L, 0L };
                    rPos = new[] { 260000L, 0L, 0L }; rVel = new[] { -22000L, 0L, 0L };
                    iPos = new[] { 120000L, 6000L, 0L }; iVel = new[] { -16000L, 0L, 0L };
                    break;
                case "escort_screen":
                    cPos = new[] { -20000L, -10000L, 0L }; cVel = new[] { 15000L, 3000L, 0L };
                    rPos = new[] { 180000L, 14000L, 0L }; rVel = new[] { -25000L, 3000L, 0L };
                    iPos = new[] { 60000L, -10000L, 0L }; iVel = new[] { -15000L, 3000L, 0L };
                    break;
                default:
                    return doc;
            }

            JsonNode MakeVec3(long[] v)
            {
                var arr = JsonNode.NewArray();
                arr.Add(JsonNode.FromLong(v[0]));
                arr.Add(JsonNode.FromLong(v[1]));
                arr.Add(JsonNode.FromLong(v[2]));
                return arr;
            }

            var clone = doc.Clone();
            if (clone["corvette"].IsObject)
            {
                clone["corvette"]["pos_m"] = MakeVec3(cPos);
                clone["corvette"]["vel_mmps"] = MakeVec3(cVel);
            }
            if (clone["raider"].IsObject)
            {
                clone["raider"]["pos_m"] = MakeVec3(rPos);
                clone["raider"]["vel_mmps"] = MakeVec3(rVel);
            }
            if (clone["interdictor"].IsObject)
            {
                clone["interdictor"]["pos_m"] = MakeVec3(iPos);
                clone["interdictor"]["vel_mmps"] = MakeVec3(iVel);
            }
            return clone;
        }

        public static StudioPicketEngagementSimReport SimulatePicketEngagement(JsonNode doc, string targetKey = "raider")
        {
            string normTarget = string.Equals(targetKey, "interdictor", StringComparison.Ordinal) ? "interdictor" : "raider";
            var rep = new StudioPicketEngagementSimReport { TargetKey = normTarget };
            if (doc == null || !doc.IsObject || !doc["corvette"].IsObject || !doc[normTarget].IsObject)
                return rep;

            double[] ReadVec3(JsonNode node)
            {
                var arr = node.AsArray();
                return new[]
                {
                    arr != null && arr.Count > 0 ? arr[0].AsDouble(0.0) : 0.0,
                    arr != null && arr.Count > 1 ? arr[1].AsDouble(0.0) : 0.0,
                    arr != null && arr.Count > 2 ? arr[2].AsDouble(0.0) : 0.0,
                };
            }

            var cPos = ReadVec3(doc["corvette"]["pos_m"]);
            var cVel = ReadVec3(doc["corvette"]["vel_mmps"]);
            var tPos = ReadVec3(doc[normTarget]["pos_m"]);
            var tVel = ReadVec3(doc[normTarget]["vel_mmps"]);

            double dx = tPos[0] - cPos[0];
            double dy = tPos[1] - cPos[1];
            double dz = tPos[2] - cPos[2];
            double vx = (tVel[0] - cVel[0]) / 1000.0;
            double vy = (tVel[1] - cVel[1]) / 1000.0;
            double vz = (tVel[2] - cVel[2]) / 1000.0;

            double a = vx * vx + vy * vy + vz * vz;
            double b = dx * vx + dy * vy + dz * vz;
            double c = dx * dx + dy * dy + dz * dz;
            double initDist = Math.Sqrt(c);

            rep.InitialRangeKm = Math.Round(initDist / 1000.0, 1, MidpointRounding.AwayFromZero);
            rep.ClosingSpeedMs = initDist > 1e-6
                ? Math.Round((-b / initDist), 1, MidpointRounding.AwayFromZero)
                : 0.0;
            double tCpa = (a > 1e-9 && b < 0.0) ? -b / a : 0.0;
            double cpaM = Math.Sqrt(Math.Max(0.0, c + 2.0 * b * tCpa + a * tCpa * tCpa));
            rep.ClosestApproachKm = Math.Round(cpaM / 1000.0, 2, MidpointRounding.AwayFromZero);
            rep.TimeToClosestApproachS = (int)Math.Round(tCpa, MidpointRounding.AwayFromZero);

            double SolveEntryS(double rangeM)
            {
                double r2 = rangeM * rangeM;
                if (c <= r2) return 0.0;
                if (a <= 1e-9 || b >= 0.0) return -1.0;
                double disc = b * b - a * (c - r2);
                if (disc < 0.0) return -1.0;
                double t = (-b - Math.Sqrt(disc)) / a;
                if (t < 0.0) return -1.0;
                return Math.Round(t, 1, MidpointRounding.AwayFromZero);
            }

            rep.TimeToTorpedoS = SolveEntryS(250000.0);
            rep.TimeToLaserS = SolveEntryS(150000.0);
            rep.TimeToPdS = SolveEntryS(4000.0);
            rep.EntersTorpedoRange = rep.TimeToTorpedoS >= 0.0;
            rep.EntersLaserRange = rep.TimeToLaserS >= 0.0;
            rep.EntersPdRange = rep.TimeToPdS >= 0.0;

            rep.Verdict = rep.EntersPdRange
                ? "point_blank_merge"
                : rep.EntersLaserRange
                    ? "laser_brawl"
                    : rep.EntersTorpedoRange
                        ? "torpedo_duel"
                        : "no_intercept";
            return rep;
        }

        private const int HeavyWaveMinCooldownS = 28800;

        private static string SiteKey(string site) => (site ?? string.Empty).Trim().ToLowerInvariant();

        /// <summary>
        /// Analyze Frontier Raider progression in director unlock order, one site at a time, mirroring
        /// `analyzeRaiderCampaignCurve`. All of it is advice on design: the server takes any order.
        /// </summary>
        public static StudioRaiderCampaignCurveReport AnalyzeRaiderCampaignCurve(
            JsonNode doc,
            ContentStudioCatalog catalog = null)
        {
            var rep = new StudioRaiderCampaignCurveReport();
            var raiders = AnalyzeRaiders(doc);
            if (raiders.Parties.Count == 0)
            {
                rep.CampaignCurveScore = 100;
                rep.CurveGrade = "A";
                return rep;
            }

            for (int i = 0; i < raiders.Parties.Count; i++)
            {
                var p = raiders.Parties[i];
                var b = EvaluateRaiderPartyBudget(p, catalog);
                rep.OrderedWaves.Add(new StudioRaiderCampaignWavePoint
                {
                    PartyIndex = i,
                    Id = p.Id,
                    Label = string.IsNullOrEmpty(p.Label) ? p.Id : p.Label,
                    Site = p.Site,
                    HullCount = b.HullCount,
                    ThreatBudgetScore = b.ThreatBudgetScore,
                    DifficultyTier = b.DifficultyTier,
                    PresenceFlights = p.DirectorPresenceFlights,
                    OreKg = p.DirectorOreKg,
                    CooldownIcS = p.DirectorCooldownIcS,
                    DirectorThreat = p.DirectorThreat,
                    StepRatio = 1.0,
                });
            }

            rep.OrderedWaves.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(SiteKey(a.Site), SiteKey(b.Site));
                if (c != 0) return c;
                c = a.PresenceFlights.CompareTo(b.PresenceFlights);
                if (c != 0) return c;
                c = a.OreKg.CompareTo(b.OreKg);
                if (c != 0) return c;
                c = a.DirectorThreat.CompareTo(b.DirectorThreat);
                if (c != 0) return c;
                return a.PartyIndex.CompareTo(b.PartyIndex);
            });

            rep.WaveCount = rep.OrderedWaves.Count;
            rep.MinBudgetScore = rep.OrderedWaves[0].ThreatBudgetScore;
            rep.MaxBudgetScore = rep.OrderedWaves[0].ThreatBudgetScore;
            rep.MaxStepRatio = 1.0;

            var seenSiteGates = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < rep.OrderedWaves.Count; i++)
            {
                var w = rep.OrderedWaves[i];
                if (w.ThreatBudgetScore < rep.MinBudgetScore) rep.MinBudgetScore = w.ThreatBudgetScore;
                if (w.ThreatBudgetScore > rep.MaxBudgetScore) rep.MaxBudgetScore = w.ThreatBudgetScore;

                string gateKey = $"{SiteKey(w.Site)}|{w.PresenceFlights}|{w.OreKg}";
                if (seenSiteGates.TryGetValue(gateKey, out string existingWaveId))
                {
                    rep.DuplicateGateCount++;
                    rep.Findings.Add(new StudioRaiderCampaignFinding
                    {
                        IsError = false,
                        Code = "DUPLICATE_DIRECTOR_GATE",
                        PartyId = w.Id,
                        Message = $"Wave \"{w.Id}\" shares director gate ({w.PresenceFlights} flights, {w.OreKg} kg) on \"{(string.IsNullOrEmpty(w.Site) ? "any" : w.Site)}\" with \"{existingWaveId}\".",
                    });
                }
                else
                {
                    seenSiteGates[gateKey] = w.Id;
                }

                if ((w.ThreatBudgetScore >= 2000 || w.HullCount >= 4) && w.CooldownIcS < HeavyWaveMinCooldownS)
                {
                    rep.CooldownWarningCount++;
                    rep.Findings.Add(new StudioRaiderCampaignFinding
                    {
                        IsError = false,
                        Code = "COOLDOWN_STARVATION",
                        PartyId = w.Id,
                        Message = $"Heavy wave \"{w.Id}\" cooldown ({w.CooldownIcS}s) is below {HeavyWaveMinCooldownS}s minimum respite.",
                    });
                }

                var prev = i > 0 ? rep.OrderedWaves[i - 1] : null;
                if (prev != null && SiteKey(prev.Site) == SiteKey(w.Site))
                {
                    double ratio = prev.ThreatBudgetScore > 0
                        ? Math.Round((double)w.ThreatBudgetScore / prev.ThreatBudgetScore, 2, MidpointRounding.AwayFromZero)
                        : 1.0;
                    w.StepRatio = ratio;
                    if (ratio > rep.MaxStepRatio) rep.MaxStepRatio = ratio;

                    if (w.ThreatBudgetScore < prev.ThreatBudgetScore)
                    {
                        rep.InvertedGateCount++;
                        rep.Findings.Add(new StudioRaiderCampaignFinding
                        {
                            // The server takes any order of threat. This is a matter of pacing.
                            IsError = false,
                            Code = "INVERTED_THREAT_GATE",
                            PartyId = w.Id,
                            Message = $"Wave \"{w.Id}\" (budget {w.ThreatBudgetScore}) unlocks after stronger wave \"{prev.Id}\" (budget {prev.ThreatBudgetScore}).",
                        });
                    }
                    else if (prev.ThreatBudgetScore > 0 && (long)w.ThreatBudgetScore * 10L > (long)prev.ThreatBudgetScore * 22L)
                    {
                        rep.SpikeCount++;
                        rep.Findings.Add(new StudioRaiderCampaignFinding
                        {
                            IsError = false,
                            Code = "DIFFICULTY_SPIKE",
                            PartyId = w.Id,
                            Message = $"Wave \"{w.Id}\" spikes {ratio:0.##}x above \"{prev.Id}\" (> 2.2x step threshold).",
                        });
                    }
                }
            }

            int lesserCount = rep.SpikeCount + rep.CooldownWarningCount + rep.DuplicateGateCount;
            rep.CampaignCurveScore = Math.Max(0, 100 - rep.InvertedGateCount * 22 - lesserCount * 10);
            rep.CurveGrade = rep.CampaignCurveScore >= 90
                ? "A"
                : rep.CampaignCurveScore >= 75
                    ? "B"
                    : rep.CampaignCurveScore >= 55
                        ? "C"
                        : "D";
            return rep;
        }

        // =========================================================================
        // Encounter Suite Advice Score, and the healer
        // (PR 209 / Engine #91)
        // =========================================================================

        private static readonly string[] CanonicalProvingModes = { "skirmish", "hold" };

        private static string ComputeEncounterSuiteGrade(int score)
        {
            if (score >= 90) return "A";
            if (score >= 75) return "B";
            if (score >= 60) return "C";
            if (score >= 40) return "D";
            return "F";
        }

        public sealed class StudioEncounterSuiteReadinessReport
        {
            public string SuiteKind = "unknown";
            public int ItemCount;
            public int AuditErrorCount;
            public int AuditWarningCount;
            public int CampaignCurveScore = 100;
            public string PicketEngagementVerdict = string.Empty;
            public readonly List<string> CoveredModes = new List<string>();
            public readonly List<string> MissingModes = new List<string>();
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public readonly List<StudioEncounterAuditFinding> Findings = new List<StudioEncounterAuditFinding>();
        }

        public sealed class StudioEncounterSuiteHealResult
        {
            public JsonNode Doc;
            public bool Changed;
            public int TotalActions;
            public StudioEncounterSuiteReadinessReport BeforeReadiness;
            public StudioEncounterSuiteReadinessReport AfterReadiness;
        }

        public static StudioEncounterSuiteReadinessReport AnalyzeEncounterSuiteReadiness(
            JsonNode doc,
            string suiteKind,
            ContentStudioCatalog catalog = null,
            IReadOnlyDictionary<string, string> doctrineSources = null)
        {
            string kind = string.IsNullOrEmpty(suiteKind) ? "unknown" : suiteKind;
            var res = new StudioEncounterSuiteReadinessReport { SuiteKind = kind };
            int penalty = 0;

            if (kind == "raiders_table")
            {
                var rep = AnalyzeRaiders(doc);
                var audit = AuditRaiders(doc, catalog);
                var curve = AnalyzeRaiderCampaignCurve(doc, catalog);
                res.ItemCount = rep.Parties.Count;
                res.AuditErrorCount = audit.ErrorCount;
                res.AuditWarningCount = audit.WarningCount;
                res.CampaignCurveScore = curve.CampaignCurveScore;

                for (int i = 0; i < audit.Findings.Count; i++)
                {
                    var f = audit.Findings[i];
                    res.Findings.Add(f);
                    penalty += f.IsError ? 16 : 7;
                }
                if (rep.Parties.Count == 0)
                {
                    res.Findings.Add(new StudioEncounterAuditFinding
                    {
                        IsError = true,
                        Code = "EMPTY_RAIDER_TABLE",
                        Subject = "raiders",
                        Message = "Raiders table has no frontier raider parties authored.",
                    });
                    penalty += 40;
                }
                for (int i = 0; i < curve.Findings.Count; i++)
                {
                    var cf = curve.Findings[i];
                    res.Findings.Add(new StudioEncounterAuditFinding
                    {
                        IsError = cf.IsError,
                        Code = cf.Code,
                        Subject = cf.PartyId,
                        Message = cf.Message,
                    });
                    penalty += cf.IsError ? 18 : 8;
                }
            }
            else if (kind == "proving_scenarios")
            {
                var rep = AnalyzeProvingScenarios(doc);
                var audit = AuditProvingScenarios(doc, catalog);
                res.ItemCount = rep.Scenarios.Count;
                res.AuditErrorCount = audit.ErrorCount;
                res.AuditWarningCount = audit.WarningCount;

                for (int i = 0; i < audit.Findings.Count; i++)
                {
                    var f = audit.Findings[i];
                    res.Findings.Add(f);
                    penalty += f.IsError ? 16 : 7;
                }
                if (doc == null || !doc.IsObject || !doc["chassis"].IsObject)
                {
                    res.Findings.Add(new StudioEncounterAuditFinding
                    {
                        IsError = true,
                        Code = "MISSING_CHASSIS_TABLE",
                        Subject = "chassis",
                        Message = "Proving scenarios pack is missing the I/II/III chassis table.",
                    });
                    penalty += 20;
                }
                var modeSeen = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < rep.Scenarios.Count; i++)
                {
                    string m = rep.Scenarios[i].Mode;
                    if (m == "skirmish" || m == "hold") modeSeen.Add(m);
                }
                for (int i = 0; i < CanonicalProvingModes.Length; i++)
                {
                    string m = CanonicalProvingModes[i];
                    if (modeSeen.Contains(m))
                    {
                        res.CoveredModes.Add(m);
                    }
                    else if (rep.Scenarios.Count > 0)
                    {
                        res.MissingModes.Add(m);
                        res.Findings.Add(new StudioEncounterAuditFinding
                        {
                            IsError = false,
                            Code = m == "skirmish" ? "MISSING_SKIRMISH_SCENARIO" : "MISSING_HOLD_SCENARIO",
                            Subject = "scenarios",
                            Message = $"Proving scenarios pack has no \"{m}\" mode scenario authored.",
                        });
                        penalty += 8;
                    }
                }
            }
            else if (kind == "picket_cast")
            {
                var rep = AnalyzePicketCast(doc);
                var audit = AuditPicketCast(doc, catalog, doctrineSources);
                var sim = SimulatePicketEngagement(doc, "raider");
                res.ItemCount = rep.Actors.Count;
                res.AuditErrorCount = audit.ErrorCount;
                res.AuditWarningCount = audit.WarningCount;
                res.PicketEngagementVerdict = sim.Verdict;

                if (doc == null || !doc.IsObject || !doc["corvette"].IsObject)
                {
                    res.Findings.Add(new StudioEncounterAuditFinding
                    {
                        IsError = true,
                        Code = "MISSING_PICKET_CORVETTE",
                        Subject = "corvette",
                        Message = "Picket cast is missing the required corvette defender actor.",
                    });
                    penalty += 25;
                }
                if (doc == null || !doc.IsObject || !doc["raider"].IsObject)
                {
                    res.Findings.Add(new StudioEncounterAuditFinding
                    {
                        IsError = true,
                        Code = "MISSING_PICKET_RAIDER",
                        Subject = "raider",
                        Message = "Picket cast is missing the required raider attacker actor.",
                    });
                    penalty += 25;
                }
                if (doc == null || !doc.IsObject || !doc["drone"].IsObject)
                {
                    res.Findings.Add(new StudioEncounterAuditFinding
                    {
                        IsError = false,
                        Code = "MISSING_PICKET_DRONE",
                        Subject = "drone",
                        Message = "Picket cast is missing the drone doctrine anchor.",
                    });
                    penalty += 10;
                }
                for (int i = 0; i < audit.Findings.Count; i++)
                {
                    var f = audit.Findings[i];
                    res.Findings.Add(f);
                    penalty += f.IsError ? 16 : 8;
                }
            }

            int errs = 0;
            int warns = 0;
            for (int i = 0; i < res.Findings.Count; i++)
            {
                if (res.Findings[i].IsError) errs++;
                else warns++;
            }

            res.TotalErrors = errs;
            res.TotalWarnings = warns;
            RepairEncounterSuite(doc, kind, doctrineSources, out res.AutoFixableCount);
            res.ReadinessScore = Math.Max(0, Math.Min(100, 100 - penalty));
            res.Grade = ComputeEncounterSuiteGrade(res.ReadinessScore);
            res.ReadyForRelease = errs == 0 && res.ReadinessScore >= 85;
            return res;
        }

        private static JsonNode RepairEncounterSuite(
            JsonNode doc, string kind, IReadOnlyDictionary<string, string> doctrineSources, out int fixedCount)
        {
            if (kind == "raiders_table") return RepairRaiders(doc, out fixedCount);
            if (kind == "proving_scenarios") return RepairProvingScenarios(doc, out fixedCount);
            if (kind == "picket_cast") return RepairPicketDigests(doc, out fixedCount, doctrineSources);
            fixedCount = 0;
            return doc;
        }

        /// <summary>
        /// Heal an encounter file: only what the server refuses, and doctrine pins that are out of date
        /// (53a B-196 to B-198). A file that the server takes comes back as it is.
        /// </summary>
        public static StudioEncounterSuiteHealResult HealEncounterSuite(
            JsonNode doc,
            string suiteKind,
            ContentStudioCatalog catalog = null,
            IReadOnlyDictionary<string, string> doctrineSources = null)
        {
            var healed = RepairEncounterSuite(doc, suiteKind, doctrineSources, out int fixedCount);
            return new StudioEncounterSuiteHealResult
            {
                Doc = healed,
                Changed = fixedCount > 0,
                TotalActions = fixedCount,
                BeforeReadiness = AnalyzeEncounterSuiteReadiness(doc, suiteKind, catalog, doctrineSources),
                AfterReadiness = AnalyzeEncounterSuiteReadiness(healed, suiteKind, catalog, doctrineSources),
            };
        }

        // =========================================================================
        // Multi-Pack Frontier Encounter Portfolio & Escalation Diversity Matrix
        // (PR 265 / Engine #147)
        // =========================================================================

        public sealed class StudioEncounterCatalogPackInput
        {
            public string PackId = string.Empty;
            public JsonNode Doc;
            public string SuiteKind = string.Empty;
        }

        public sealed class StudioEncounterCatalogFinding
        {
            public string Severity = "error";
            public string Code = string.Empty;
            public string TargetId = string.Empty;
            public string Message = string.Empty;
        }

        public sealed class StudioEncounterCatalogPackEntry
        {
            public string PackId = string.Empty;
            public string SuiteKind = string.Empty;
            public int ItemCount;
            public int DistinctHullCount;
            public int ReadinessScore;
            public string Grade = "F";
            public bool ReadyForRelease;
            public int ErrorCount;
            public int WarningCount;
            public int AutoFixableCount;
        }

        public sealed class StudioEncounterCatalogMatrixReport
        {
            public int TotalPacks;
            public int ReadyPackCount;
            public int BlockedPackCount;
            public int TotalRaiderParties;
            public int TotalProvingScenarios;
            public int TotalPicketActors;
            public int RaidersPackCount;
            public int ProvingScenariosPackCount;
            public int PicketCastPackCount;
            public readonly List<string> CoveredKinds = new List<string>();
            public readonly List<string> MissingKinds = new List<string>();
            public readonly List<string> DistinctSites = new List<string>();
            public readonly List<string> DistinctUnitHulls = new List<string>();
            public readonly List<string> DistinctDifficultyTiers = new List<string>();
            public readonly List<string> DistinctProvingModes = new List<string>();
            public readonly List<string> DistinctDoctrines = new List<string>();
            public int AverageReadinessScore;
            public int ErrorCount;
            public int WarningCount;
            public int PortfolioScore;
            public string Grade = "F";
            public readonly List<StudioEncounterCatalogPackEntry> Packs = new List<StudioEncounterCatalogPackEntry>();
            public readonly List<StudioEncounterCatalogFinding> Findings = new List<StudioEncounterCatalogFinding>();
            public string Summary = string.Empty;
            public string MarkdownReport = string.Empty;
        }

        private static readonly string[] AllEncounterPillars =
        {
            "raiders_table",
            "proving_scenarios",
            "picket_cast",
        };

        private static readonly string[] DifficultyTierOrder =
        {
            "low",
            "moderate",
            "high",
            "extreme",
        };

        private static int RoundIntAwayEncounter(double v)
        {
            return v >= 0.0 ? (int)Math.Floor(v + 0.5) : -(int)Math.Floor(-v + 0.5);
        }

        public static string DetectEncounterSuiteKind(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return "unknown";
            if (doc["raiders"].IsArray) return "raiders_table";
            if (doc["scenarios"].IsArray) return "proving_scenarios";
            if (!doc["entries"].IsObject && (doc["corvette"].IsObject || doc["raider"].IsObject))
                return "picket_cast";
            return "unknown";
        }

        private static string PillarDisplayLabel(string kind)
        {
            if (kind == "raiders_table") return "Frontier Raiders";
            if (kind == "proving_scenarios") return "Proving Scenarios";
            return "Space Picket Cast";
        }

        public static StudioEncounterCatalogMatrixReport AuditEncounterCatalogMatrix(
            IReadOnlyList<StudioEncounterCatalogPackInput> inputs,
            ContentStudioCatalog catalog = null,
            IReadOnlyDictionary<string, string> doctrineSources = null)
        {
            var rep = new StudioEncounterCatalogMatrixReport();
            var allSites = new HashSet<string>(StringComparer.Ordinal);
            var allHulls = new HashSet<string>(StringComparer.Ordinal);
            var seenDifficultyTiers = new HashSet<string>(StringComparer.Ordinal);
            var allProvingModes = new HashSet<string>(StringComparer.Ordinal);
            var allDoctrines = new HashSet<string>(StringComparer.Ordinal);

            var raiderIdOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var scenarioNameOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);

            if (inputs != null)
            {
                for (int i = 0; i < inputs.Count; i++)
                {
                    var input = inputs[i];
                    if (input == null || input.Doc == null) continue;
                    string rawKind = (input.SuiteKind == "raiders_table" ||
                                      input.SuiteKind == "proving_scenarios" ||
                                      input.SuiteKind == "picket_cast")
                        ? input.SuiteKind
                        : DetectEncounterSuiteKind(input.Doc);
                    if (rawKind == "unknown") continue;

                    string trimmedPackId = (input.PackId ?? string.Empty).Trim();
                    string packId = !string.IsNullOrEmpty(trimmedPackId) ? trimmedPackId : $"{rawKind}_{i + 1}";
                    var readiness = AnalyzeEncounterSuiteReadiness(input.Doc, rawKind, catalog, doctrineSources);
                    var packHulls = new HashSet<string>(StringComparer.Ordinal);

                    int itemCount = readiness.ItemCount;
                    if (rawKind == "raiders_table")
                    {
                        var rRep = AnalyzeRaiders(input.Doc);
                        itemCount = rRep.Parties.Count;
                        rep.TotalRaiderParties += rRep.Parties.Count;
                        for (int pi = 0; pi < rRep.Parties.Count; pi++)
                        {
                            var p = rRep.Parties[pi];
                            string pid = (p.Id ?? string.Empty).Trim();
                            if (!string.IsNullOrEmpty(pid))
                            {
                                if (!raiderIdOwners.TryGetValue(pid, out var owners))
                                {
                                    owners = new List<string>();
                                    raiderIdOwners[pid] = owners;
                                }
                                owners.Add(packId);
                            }
                            string site = (p.Site ?? string.Empty).Trim().ToLowerInvariant();
                            if (!string.IsNullOrEmpty(site)) allSites.Add(site);
                            string carrierU = (p.CarrierUnit ?? string.Empty).Trim();
                            if (!string.IsNullOrEmpty(carrierU))
                            {
                                packHulls.Add(carrierU);
                                allHulls.Add(carrierU);
                            }
                            for (int ui = 0; ui < p.UnitIds.Count; ui++)
                            {
                                string uid = (p.UnitIds[ui] ?? string.Empty).Trim();
                                if (!string.IsNullOrEmpty(uid))
                                {
                                    packHulls.Add(uid);
                                    allHulls.Add(uid);
                                }
                            }
                            var budget = EvaluateRaiderPartyBudget(p, catalog);
                            if (!string.IsNullOrEmpty(budget.DifficultyTier))
                                seenDifficultyTiers.Add(budget.DifficultyTier);
                        }
                        rep.RaidersPackCount += 1;
                    }
                    else if (rawKind == "proving_scenarios")
                    {
                        var sRep = AnalyzeProvingScenarios(input.Doc);
                        itemCount = sRep.Scenarios.Count;
                        rep.TotalProvingScenarios += sRep.Scenarios.Count;
                        for (int si = 0; si < sRep.Scenarios.Count; si++)
                        {
                            var s = sRep.Scenarios[si];
                            string sName = (s.Name ?? string.Empty).Trim();
                            if (!string.IsNullOrEmpty(sName))
                            {
                                if (!scenarioNameOwners.TryGetValue(sName, out var owners))
                                {
                                    owners = new List<string>();
                                    scenarioNameOwners[sName] = owners;
                                }
                                owners.Add(packId);
                            }
                            string mode = (s.Mode ?? string.Empty).Trim();
                            if (!string.IsNullOrEmpty(mode)) allProvingModes.Add(mode);
                        }
                        if (input.Doc.IsObject && input.Doc["chassis"].IsObject)
                        {
                            var ch = input.Doc["chassis"];
                            string[] tiers = { "I", "II", "III" };
                            for (int ti = 0; ti < tiers.Length; ti++)
                            {
                                string uid = ch.Str(tiers[ti], string.Empty).Trim();
                                if (!string.IsNullOrEmpty(uid))
                                {
                                    packHulls.Add(uid);
                                    allHulls.Add(uid);
                                }
                            }
                        }
                        rep.ProvingScenariosPackCount += 1;
                    }
                    else if (rawKind == "picket_cast")
                    {
                        var pRep = AnalyzePicketCast(input.Doc);
                        itemCount = pRep.Actors.Count;
                        rep.TotalPicketActors += pRep.Actors.Count;
                        if (input.Doc.IsObject)
                        {
                            string[] keys = { "corvette", "raider", "interdictor" };
                            for (int ki = 0; ki < keys.Length; ki++)
                            {
                                var actor = input.Doc[keys[ki]];
                                if (actor == null || !actor.IsObject) continue;
                                string uid = actor.Str("unit", string.Empty).Trim();
                                if (!string.IsNullOrEmpty(uid))
                                {
                                    packHulls.Add(uid);
                                    allHulls.Add(uid);
                                }
                                string docName = actor.Str("doctrine", string.Empty).Trim();
                                if (!string.IsNullOrEmpty(docName)) allDoctrines.Add(docName);
                            }
                            if (input.Doc["drone"].IsObject)
                            {
                                string droneDoc = input.Doc["drone"].Str("doctrine", string.Empty).Trim();
                                if (!string.IsNullOrEmpty(droneDoc)) allDoctrines.Add(droneDoc);
                            }
                        }
                        rep.PicketCastPackCount += 1;
                    }

                    rep.Packs.Add(new StudioEncounterCatalogPackEntry
                    {
                        PackId = packId,
                        SuiteKind = rawKind,
                        ItemCount = itemCount,
                        DistinctHullCount = packHulls.Count,
                        ReadinessScore = readiness.ReadinessScore,
                        Grade = readiness.Grade,
                        ReadyForRelease = readiness.ReadyForRelease,
                        ErrorCount = readiness.TotalErrors,
                        WarningCount = readiness.TotalWarnings,
                        AutoFixableCount = readiness.AutoFixableCount,
                    });
                }
            }

            // Sort weakest-first deterministically
            rep.Packs.Sort((a, b) =>
            {
                int c = a.ReadinessScore.CompareTo(b.ReadinessScore);
                if (c != 0) return c;
                c = b.ErrorCount.CompareTo(a.ErrorCount);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.SuiteKind, b.SuiteKind);
                if (c != 0) return c;
                return string.CompareOrdinal(a.PackId, b.PackId);
            });

            int PillarCount(string k) => k == "raiders_table"
                ? rep.RaidersPackCount
                : k == "proving_scenarios"
                    ? rep.ProvingScenariosPackCount
                    : rep.PicketCastPackCount;

            for (int i = 0; i < AllEncounterPillars.Length; i++)
            {
                string p = AllEncounterPillars[i];
                if (PillarCount(p) > 0) rep.CoveredKinds.Add(p);
                else rep.MissingKinds.Add(p);
            }

            rep.DistinctSites.AddRange(allSites);
            rep.DistinctSites.Sort(StringComparer.Ordinal);
            rep.DistinctUnitHulls.AddRange(allHulls);
            rep.DistinctUnitHulls.Sort(StringComparer.Ordinal);
            for (int i = 0; i < DifficultyTierOrder.Length; i++)
            {
                if (seenDifficultyTiers.Contains(DifficultyTierOrder[i]))
                    rep.DistinctDifficultyTiers.Add(DifficultyTierOrder[i]);
            }
            rep.DistinctProvingModes.AddRange(allProvingModes);
            rep.DistinctProvingModes.Sort(StringComparer.Ordinal);
            rep.DistinctDoctrines.AddRange(allDoctrines);
            rep.DistinctDoctrines.Sort(StringComparer.Ordinal);

            if (rep.Packs.Count == 0)
            {
                rep.Findings.Add(new StudioEncounterCatalogFinding
                {
                    Severity = "error",
                    Code = "EMPTY_ENCOUNTER_PORTFOLIO",
                    TargetId = "portfolio",
                    Message = "No valid encounter packs (raiders, proving scenarios, or picket casts) were supplied to audit.",
                });
            }
            else
            {
                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var p = rep.Packs[i];
                    if (!p.ReadyForRelease)
                    {
                        rep.Findings.Add(new StudioEncounterCatalogFinding
                        {
                            Severity = "error",
                            Code = "ENCOUNTER_PACK_NOT_READY",
                            TargetId = p.PackId,
                            Message = $"Encounter pack '{p.PackId}' ({p.SuiteKind}) needs work (advice score {p.ReadinessScore}%, {p.ErrorCount}e/{p.WarningCount}w).",
                        });
                    }
                }

                var sortedRaiderIds = new List<string>(raiderIdOwners.Keys);
                sortedRaiderIds.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedRaiderIds.Count; i++)
                {
                    string rid = sortedRaiderIds[i];
                    var owners = raiderIdOwners[rid];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioEncounterCatalogFinding
                        {
                            Severity = "error",
                            Code = "DUPLICATE_RAIDER_PARTY_ID",
                            TargetId = rid,
                            Message = $"Duplicate raider party '{rid}' declared across packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                var sortedScenNames = new List<string>(scenarioNameOwners.Keys);
                sortedScenNames.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedScenNames.Count; i++)
                {
                    string sn = sortedScenNames[i];
                    var owners = scenarioNameOwners[sn];
                    if (owners.Count > 1)
                    {
                        var sortedOwners = new List<string>(owners);
                        sortedOwners.Sort(StringComparer.Ordinal);
                        rep.Findings.Add(new StudioEncounterCatalogFinding
                        {
                            Severity = "warning",
                            Code = "DUPLICATE_SCENARIO_NAME",
                            TargetId = sn,
                            Message = $"Duplicate proving scenario '{sn}' declared across packs: {string.Join(", ", sortedOwners)}.",
                        });
                    }
                }

                for (int i = 0; i < rep.MissingKinds.Count; i++)
                {
                    string mk = rep.MissingKinds[i];
                    rep.Findings.Add(new StudioEncounterCatalogFinding
                    {
                        Severity = "warning",
                        Code = "MISSING_ENCOUNTER_PILLAR",
                        TargetId = mk,
                        Message = $"Encounter portfolio has zero '{mk}' pack(s); author all 3 encounter pillars (raiders, proving scenarios, picket cast).",
                    });
                }

                if (rep.TotalRaiderParties >= 2 && rep.DistinctDifficultyTiers.Count < 2)
                {
                    string tierTxt = rep.DistinctDifficultyTiers.Count > 0
                        ? string.Join(", ", rep.DistinctDifficultyTiers)
                        : "none";
                    rep.Findings.Add(new StudioEncounterCatalogFinding
                    {
                        Severity = "warning",
                        Code = "NARROW_RAIDER_DIFFICULTY_BAND",
                        TargetId = "portfolio",
                        Message = $"Raider parties cluster into only {rep.DistinctDifficultyTiers.Count} difficulty tier ({tierTxt}); spread encounters across low, moderate, and high/extreme threats.",
                    });
                }

                if (rep.DistinctUnitHulls.Count < 3)
                {
                    rep.Findings.Add(new StudioEncounterCatalogFinding
                    {
                        Severity = "warning",
                        Code = "NARROW_OPFOR_HULL_ROSTER",
                        TargetId = "portfolio",
                        Message = $"Encounter portfolio fields only {rep.DistinctUnitHulls.Count} distinct unit hull(s); mix ground armor, scouts, carriers, and space hulls.",
                    });
                }
            }

            int readyCount = 0;
            int sumReadiness = 0;
            for (int i = 0; i < rep.Packs.Count; i++)
            {
                if (rep.Packs[i].ReadyForRelease) readyCount += 1;
                sumReadiness += rep.Packs[i].ReadinessScore;
            }

            rep.TotalPacks = rep.Packs.Count;
            rep.ReadyPackCount = readyCount;
            rep.BlockedPackCount = rep.TotalPacks - readyCount;
            rep.AverageReadinessScore = rep.TotalPacks == 0 ? 0 : RoundIntAwayEncounter(sumReadiness / (double)rep.TotalPacks);

            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].Severity == "error") rep.ErrorCount += 1;
                else rep.WarningCount += 1;
            }

            rep.PortfolioScore = rep.TotalPacks == 0
                ? 0
                : Math.Max(0, Math.Min(100, 100 - rep.ErrorCount * 18 - rep.WarningCount * 6));
            rep.Grade = ComputeEncounterSuiteGrade(rep.PortfolioScore);

            rep.Summary = $"Encounter portfolio advice score {rep.PortfolioScore}% · {rep.TotalPacks} pack(s) · {rep.ReadyPackCount}/{rep.TotalPacks} with no fault found · {rep.CoveredKinds.Count}/3 pillars · {rep.TotalRaiderParties} raider(s) · {rep.TotalProvingScenarios} scenario(s) · {rep.TotalPicketActors} picket(s) · {rep.DistinctUnitHulls.Count} hull(s) · {rep.ErrorCount}e/{rep.WarningCount}w";

            var sb = new StringBuilder();
            sb.Append("## Frontier Encounter Portfolio & Escalation Diversity Matrix\n\n");
            sb.Append($"- **Advice score:** {rep.PortfolioScore}% — {rep.ErrorCount} error(s), {rep.WarningCount} warning(s)\n");
            sb.Append($"- **Portfolio:** {rep.TotalPacks} pack(s) ({rep.ReadyPackCount}/{rep.TotalPacks} with no fault found) · average advice score {rep.AverageReadinessScore}%\n");
            sb.Append($"- **Pillar Coverage:** {rep.CoveredKinds.Count}/3 ({(rep.CoveredKinds.Count > 0 ? string.Join(", ", rep.CoveredKinds) : "none")})\n");
            sb.Append($"- **Force Footprint:** {rep.TotalRaiderParties} raider party(ies) · {rep.TotalProvingScenarios} proving scenario(s) · {rep.TotalPicketActors} picket actor(s) · {rep.DistinctUnitHulls.Count} distinct hull(s)\n");
            sb.Append($"- **Escalation & Modes:** difficulty tiers [{(rep.DistinctDifficultyTiers.Count > 0 ? string.Join(", ", rep.DistinctDifficultyTiers) : "none")}] · proving modes [{(rep.DistinctProvingModes.Count > 0 ? string.Join(", ", rep.DistinctProvingModes) : "none")}] · sites [{(rep.DistinctSites.Count > 0 ? string.Join(", ", rep.DistinctSites) : "none")}]\n\n");
            sb.Append("### Pillar Coverage\n\n");
            sb.Append("| Pillar | Key | Packs | Status |\n");
            sb.Append("| :--- | :---: | :---: | :---: |");
            for (int i = 0; i < AllEncounterPillars.Length; i++)
            {
                string pillar = AllEncounterPillars[i];
                int cnt = PillarCount(pillar);
                sb.Append($"\n| {PillarDisplayLabel(pillar)} | `{pillar}` | {cnt} | {(cnt > 0 ? "Covered" : "Missing")} |");
            }

            if (rep.Packs.Count > 0)
            {
                sb.Append("\n\n### Encounter Packs (Weakest First)\n\n");
                sb.Append("| Pack | Pillar | Items | Hulls | Errors | Warnings | Advice score |\n");
                sb.Append("| :--- | :---: | :---: | :---: | :---: | :---: | :---: |");
                for (int i = 0; i < rep.Packs.Count; i++)
                {
                    var p = rep.Packs[i];
                    sb.Append($"\n| `{p.PackId}` | {p.SuiteKind} | {p.ItemCount} | {p.DistinctHullCount} | {p.ErrorCount} | {p.WarningCount} | {p.ReadinessScore}% |");
                }
            }

            if (rep.Findings.Count > 0)
            {
                sb.Append("\n\n### Findings\n");
                for (int i = 0; i < rep.Findings.Count; i++)
                {
                    var f = rep.Findings[i];
                    sb.Append($"\n- **[{f.Severity.ToUpperInvariant()} / {f.Code}]** {f.Message}");
                }
            }

            rep.MarkdownReport = sb.ToString();
            return rep;
        }
    }
}
