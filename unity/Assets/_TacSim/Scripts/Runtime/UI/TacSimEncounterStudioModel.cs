using System;
using System.Collections.Generic;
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
        public int RampChebyshevDist;
        public bool RampValid;
        public int UnitCount;
        public int DirectorPresenceFlights;
        public long DirectorOreKg;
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
        public bool DigestValid;
        public double SpeedMs;
        public readonly long[] PosM = new long[3];
        public readonly long[] VelMmps = new long[3];
    }

    public sealed class StudioPicketCastReport
    {
        public readonly List<StudioPicketActorSummary> Actors = new List<StudioPicketActorSummary>();
        public bool DroneDigestValid;
        public double InitialRangeKm;
        public double ClosingSpeedMs;
        public double TimeToClosestApproachS;
        public double ClosestApproachKm;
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

    /// <summary>
    /// Pure C# parity analyzer for Frontier Raiders (`field/raiders.json`), Proving Ground
    /// Scenarios (`proving/scenarios.json`), and Space Picket Cast (`space/picket_cast.json`)
    /// (mirrors `web/src/lib/content/encounter-studio.ts`).
    /// </summary>
    public static class TacSimEncounterStudioModel
    {
        public const int RampReachCells = 4;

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
                int cx = cCell != null && cCell.Count >= 2 ? cCell[0].AsInt(0) : 0;
                int cy = cCell != null && cCell.Count >= 2 ? cCell[1].AsInt(0) : 0;
                int rx = rCell != null && rCell.Count >= 2 ? rCell[0].AsInt(0) : 0;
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
                    RampChebyshevDist = dist,
                    RampValid = rampOk,
                    UnitCount = unitCount,
                    DirectorPresenceFlights = dir.IsObject ? dir.Int("presence_flights", 3) : 3,
                    DirectorOreKg = dir.IsObject ? dir.Long("ore_kg", 1000) : 1000,
                };
                if (!rampOk) party.Warnings.Add($"Ramp distance {dist} outside 1..={RampReachCells} cells.");
                if (unitCount == 0 || unitCount > 22) party.Warnings.Add($"Unit count {unitCount} outside 1..=22.");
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
                    distM = (int)Math.Round(Math.Sqrt((bx - rx) * (bx - rx) + (by - ry) * (by - ry)) * 10.0);
                }
                int delta = Math.Abs(rCount - bCount);
                string name = sc.Str("name", $"scenario_{i}");
                if (delta > 0) rep.Warnings.Add($"Scenario \"{name}\" has asymmetric spawn counts ({rCount} vs {bCount}).");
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

        public static StudioPicketCastReport AnalyzePicketCast(JsonNode doc)
        {
            var rep = new StudioPicketCastReport();
            if (doc == null || !doc.IsObject) return rep;

            string[] keys = { "corvette", "raider", "interdictor" };
            StudioPicketActorSummary corvette = null;
            StudioPicketActorSummary raider = null;

            for (int i = 0; i < keys.Length; i++)
            {
                string k = keys[i];
                var a = doc[k];
                if (!a.IsObject) continue;
                string sha = a.Str("doctrine_sha256", string.Empty);
                bool okHex = IsLowerHex64(sha);
                if (!okHex) rep.Warnings.Add($"{k}: doctrine_sha256 is invalid.");

                var actor = new StudioPicketActorSummary
                {
                    Key = k,
                    Commander = a.Str("commander", string.Empty),
                    HullName = a.Str("hull_name", string.Empty),
                    Doctrine = a.Str("doctrine", string.Empty),
                    DigestValid = okHex,
                };
                ReadTriple(a["pos_m"], actor.PosM);
                ReadTriple(a["vel_mmps"], actor.VelMmps);
                double vx = actor.VelMmps[0] / 1000.0;
                double vy = actor.VelMmps[1] / 1000.0;
                double vz = actor.VelMmps[2] / 1000.0;
                actor.SpeedMs = Math.Round(Math.Sqrt(vx * vx + vy * vy + vz * vz), 1);
                rep.Actors.Add(actor);
                if (k == "corvette") corvette = actor;
                if (k == "raider") raider = actor;
            }

            string dSha = doc["drone"].IsObject ? doc["drone"].Str("doctrine_sha256", string.Empty) : string.Empty;
            rep.DroneDigestValid = IsLowerHex64(dSha);
            if (!rep.DroneDigestValid) rep.Warnings.Add("drone: doctrine_sha256 is invalid.");

            if (corvette != null && raider != null)
            {
                double dx = raider.PosM[0] - corvette.PosM[0];
                double dy = raider.PosM[1] - corvette.PosM[1];
                double dz = raider.PosM[2] - corvette.PosM[2];
                double vx = (raider.VelMmps[0] - corvette.VelMmps[0]) / 1000.0;
                double vy = (raider.VelMmps[1] - corvette.VelMmps[1]) / 1000.0;
                double vz = (raider.VelMmps[2] - corvette.VelMmps[2]) / 1000.0;
                double initDist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                double vSq = vx * vx + vy * vy + vz * vz;
                double dot = dx * vx + dy * vy + dz * vz;
                double tca = vSq > 1e-6 ? Math.Max(0.0, -dot / vSq) : 0.0;
                double cx = dx + vx * tca;
                double cy = dy + vy * tca;
                double cz = dz + vz * tca;
                rep.InitialRangeKm = Math.Round(initDist / 1000.0, 1);
                rep.ClosingSpeedMs = initDist > 1e-6 ? Math.Round(-(dot / initDist), 1) : 0.0;
                rep.TimeToClosestApproachS = Math.Round(tca, 0);
                rep.ClosestApproachKm = Math.Round(Math.Sqrt(cx * cx + cy * cy + cz * cz) / 1000.0, 2);
            }
            return rep;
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
            var list = doc["raiders"].AsArray();
            if (list == null) return rep;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (!r.IsObject) continue;
                string pid = r.Str("id", $"raider_{i}");
                string label = r.Str("label", pid);
                string site = r.Str("site", string.Empty);
                if (knownPorts.Count > 0 && !string.IsNullOrEmpty(site) && !knownPorts.Contains(site))
                    AddFinding(rep, true, "UNKNOWN_RAIDER_SITE", pid, $"Raider \"{label}\" targets unknown port \"{site}\".");

                var carrier = r["carrier"];
                string cUnit = carrier.IsObject ? carrier.Str("unit", string.Empty) : string.Empty;
                if (knownUnits.Count > 0 && !string.IsNullOrEmpty(cUnit) && !knownUnits.Contains(cUnit))
                    AddFinding(rep, true, "UNKNOWN_CARRIER_UNIT", pid, $"Raider \"{label}\" carrier uses unknown unit \"{cUnit}\".");

                var cCell = carrier.IsObject ? carrier["cell"].AsArray() : null;
                var rCell = carrier.IsObject ? carrier["ramp"].AsArray() : null;
                int cx = cCell != null && cCell.Count >= 2 ? cCell[0].AsInt(0) : 0;
                int cy = cCell != null && cCell.Count >= 2 ? cCell[1].AsInt(0) : 0;
                int rx = rCell != null && rCell.Count >= 2 ? rCell[0].AsInt(0) : 0;
                int ry = rCell != null && rCell.Count >= 2 ? rCell[1].AsInt(0) : 0;
                int dist = Math.Max(Math.Abs(rx - cx), Math.Abs(ry - cy));
                if (dist < 1 || dist > RampReachCells)
                    AddFinding(rep, true, "RAMP_OUT_OF_REACH", pid, $"Raider \"{label}\" ramp distance ({dist}) outside 1..={RampReachCells}.");

                int resolve = r.Int("resolve_permille", 500);
                if (resolve < 0 || resolve > 1000)
                    AddFinding(rep, true, "INVALID_RESOLVE", pid, $"Raider \"{label}\" resolve_permille ({resolve}) outside 0..=1000.");

                var units = r["units"].AsArray();
                int uCount = units != null ? units.Count : 0;
                if (uCount == 0 || uCount > 22)
                    AddFinding(rep, true, "INVALID_UNIT_COUNT", pid, $"Raider \"{label}\" fields {uCount} hulls (must be 1..=22).");
                if (units != null && knownUnits.Count > 0)
                {
                    for (int u = 0; u < units.Count; u++)
                    {
                        string uid = units[u].IsObject ? units[u].Str("unit", string.Empty) : string.Empty;
                        if (!string.IsNullOrEmpty(uid) && !knownUnits.Contains(uid))
                            AddFinding(rep, true, "UNKNOWN_RAIDER_UNIT", pid, $"Raider hull uses unknown unit \"{uid}\".");
                    }
                }

                var dir = r["director"];
                if (dir.IsObject)
                {
                    int threat = dir.Int("threat", Math.Max(1, uCount));
                    if (threat <= 0 || threat > Math.Max(1, uCount))
                        AddFinding(rep, false, "THREAT_EXCEEDS_HULLS", pid, $"Director threat ({threat}) outside 1..={Math.Max(1, uCount)}.");
                    int cd = dir.Int("cooldown_ic_s", 43200);
                    if (cd <= 0)
                        AddFinding(rep, false, "INVALID_COOLDOWN", pid, $"Director cooldown_ic_s ({cd}) must be positive.");
                }
            }
            FinalizeAudit(rep);
            return rep;
        }

        public static JsonNode RepairRaiders(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var list = next["raiders"].AsArray();
            if (list == null) return next;
            int fixes = 0;
            for (int i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (!r.IsObject) continue;
                if (!r["carrier"].IsObject) r["carrier"] = JsonNode.NewObject();
                var carrier = r["carrier"];
                var cCell = carrier["cell"].AsArray();
                var rCell = carrier["ramp"].AsArray();
                int cx = cCell != null && cCell.Count >= 2 ? cCell[0].AsInt(20) : 20;
                int cy = cCell != null && cCell.Count >= 2 ? cCell[1].AsInt(0) : 0;
                int rx = rCell != null && rCell.Count >= 2 ? rCell[0].AsInt(cx + 3) : cx + 3;
                int ry = rCell != null && rCell.Count >= 2 ? rCell[1].AsInt(cy) : cy;
                int dist = Math.Max(Math.Abs(rx - cx), Math.Abs(ry - cy));
                if (dist < 1 || dist > RampReachCells)
                {
                    var nr = JsonNode.NewArray(); nr.Add(JsonNode.FromLong(cx + 3)); nr.Add(JsonNode.FromLong(cy));
                    carrier["ramp"] = nr; fixes++;
                }
                int res = r.Int("resolve_permille", 500);
                if (res < 0 || res > 1000)
                {
                    r["resolve_permille"] = JsonNode.FromLong(Math.Max(0, Math.Min(1000, res)));
                    fixes++;
                }
                var units = r["units"].AsArray();
                int hullCount = Math.Max(1, units != null ? units.Count : 0);
                if (!r["director"].IsObject) r["director"] = JsonNode.NewObject();
                var dir = r["director"];
                int threat = dir.Int("threat", hullCount);
                if (threat <= 0 || threat > hullCount) { dir["threat"] = JsonNode.FromLong(hullCount); fixes++; }
                if (dir.Int("cooldown_ic_s", 43200) <= 0) { dir["cooldown_ic_s"] = JsonNode.FromLong(43200); fixes++; }
                if (units != null)
                {
                    for (int u = 0; u < units.Count; u++)
                    {
                        if (!units[u].IsObject) continue;
                        long hdg = units[u].Long("heading_mdeg", 0L);
                        if (hdg < 0 || hdg >= 360000L)
                        {
                            units[u]["heading_mdeg"] = JsonNode.FromLong(((hdg % 360000L) + 360000L) % 360000L);
                            fixes++;
                        }
                    }
                }
            }
            fixedCount = fixes;
            return next;
        }

        public static StudioEncounterAuditReport AuditProvingScenarios(JsonNode doc, ContentStudioCatalog catalog = null)
        {
            var rep = new StudioEncounterAuditReport();
            if (doc == null || !doc.IsObject) return rep;
            var knownUnits = new HashSet<string>(StringComparer.Ordinal);
            if (catalog != null)
                for (int i = 0; i < catalog.Units.Count; i++) knownUnits.Add(catalog.Units[i].UnitId);
            if (knownUnits.Count > 0 && doc["chassis"].IsObject)
            {
                foreach (var kv in doc["chassis"].AsObject())
                {
                    string uid = kv.Value.AsString(string.Empty);
                    if (!knownUnits.Contains(uid))
                        AddFinding(rep, true, "UNKNOWN_CHASSIS_UNIT", "chassis." + kv.Key, $"Chassis tier {kv.Key} references unknown unit \"{uid}\".");
                }
            }
            var arr = doc["scenarios"].AsArray();
            if (arr != null)
            {
                for (int i = 0; i < arr.Count; i++)
                {
                    var sc = arr[i];
                    if (!sc.IsObject) continue;
                    string name = sc.Str("name", $"scenario_{i}");
                    var red = sc["red"].AsArray();
                    var blue = sc["blue"].AsArray();
                    int rCount = red != null ? red.Count : 0;
                    int bCount = blue != null ? blue.Count : 0;
                    if (rCount != bCount)
                        AddFinding(rep, false, "ASYMMETRIC_SPAWN_COUNT", name, $"Scenario \"{name}\" asymmetric spawn count ({rCount} vs {bCount}).");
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

        public static JsonNode RepairProvingScenarios(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            var arr = next["scenarios"].AsArray();
            if (arr == null) return next;
            int fixes = 0;
            for (int i = 0; i < arr.Count; i++)
            {
                var sc = arr[i];
                if (!sc.IsObject) continue;
                var red = CleanCells(sc["red"].AsArray(), ref fixes);
                var blue = CleanCells(sc["blue"].AsArray(), ref fixes);
                if (red.Count != blue.Count)
                {
                    if (red.Count > 0)
                    {
                        blue.Clear();
                        for (int r = 0; r < red.Count; r++)
                            blue.Add((Math.Max(0, Math.Min(255, 256 - red[r].x)), red[r].y));
                        fixes++;
                    }
                    else if (blue.Count > 0)
                    {
                        for (int b = 0; b < blue.Count; b++)
                            red.Add((Math.Max(0, Math.Min(255, 256 - blue[b].x)), blue[b].y));
                        fixes++;
                    }
                }
                sc["red"] = ToCellArray(red);
                sc["blue"] = ToCellArray(blue);
            }
            fixedCount = fixes;
            return next;
        }

        private static List<(int x, int y)> CleanCells(List<JsonNode> arr, ref int fixes)
        {
            var outList = new List<(int x, int y)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (arr == null) return outList;
            for (int i = 0; i < arr.Count; i++)
            {
                var p = arr[i].AsArray();
                if (p == null || p.Count < 2) continue;
                int rx = p[0].AsInt(0), ry = p[1].AsInt(0);
                int cx = Math.Max(0, Math.Min(255, rx));
                int cy = Math.Max(0, Math.Min(255, ry));
                if (cx != rx || cy != ry) fixes++;
                if (!seen.Add($"{cx},{cy}")) { fixes++; continue; }
                outList.Add((cx, cy));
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

        public static StudioEncounterAuditReport AuditPicketCast(JsonNode doc, ContentStudioCatalog catalog = null)
        {
            var rep = new StudioEncounterAuditReport();
            if (doc == null || !doc.IsObject) return rep;
            var picket = AnalyzePicketCast(doc);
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
                if (!IsLowerHex64(a.Str("doctrine_sha256", string.Empty)))
                    AddFinding(rep, true, "INVALID_DOCTRINE_SHA256", keys[i], $"Actor \"{keys[i]}\" doctrine_sha256 is invalid.");
            }
            if (!picket.DroneDigestValid)
                AddFinding(rep, true, "INVALID_DOCTRINE_SHA256", "drone", "Drone doctrine_sha256 is invalid.");
            if (picket.Actors.Count >= 2)
            {
                if (picket.ClosingSpeedMs <= 0.0)
                    AddFinding(rep, false, "DIVERGING_INTERCEPT_VECTOR", "raider", $"Raider and corvette are diverging ({picket.ClosingSpeedMs:0.#} m/s).");
                else if (picket.ClosestApproachKm > 50.0)
                    AddFinding(rep, false, "WIDE_MISS_CPA", "raider", $"Closest approach ({picket.ClosestApproachKm:0.##} km) exceeds 50 km envelope.");
            }
            FinalizeAudit(rep);
            return rep;
        }

        public static JsonNode AlignPicketInterceptVector(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject || !doc["corvette"].IsObject || !doc["raider"].IsObject) return doc;
            var next = doc.Clone();
            long[] cPos = new long[3], rPos = new long[3], rVel = new long[3];
            ReadTriple(next["corvette"]["pos_m"], cPos);
            ReadTriple(next["raider"]["pos_m"], rPos);
            ReadTriple(next["raider"]["vel_mmps"], rVel);
            double dx = cPos[0] - rPos[0], dy = cPos[1] - rPos[1], dz = cPos[2] - rPos[2];
            double dist = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (dist < 1.0) return next;
            double curSpd = Math.Sqrt((double)rVel[0] * rVel[0] + (double)rVel[1] * rVel[1] + (double)rVel[2] * rVel[2]);
            double targetSpd = curSpd >= 5000.0 ? curSpd : 20000.0;
            long nvx = (long)Math.Round((dx / dist) * targetSpd);
            long nvy = (long)Math.Round((dy / dist) * targetSpd);
            long nvz = (long)Math.Round((dz / dist) * targetSpd);
            if (nvx == rVel[0] && nvy == rVel[1] && nvz == rVel[2]) return next;
            var vArr = JsonNode.NewArray();
            vArr.Add(JsonNode.FromLong(nvx)); vArr.Add(JsonNode.FromLong(nvy)); vArr.Add(JsonNode.FromLong(nvz));
            next["raider"]["vel_mmps"] = vArr;
            fixedCount = 1;
            return next;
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
    }
}
