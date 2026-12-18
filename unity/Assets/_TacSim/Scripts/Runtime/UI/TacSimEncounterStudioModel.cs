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
    }
}
