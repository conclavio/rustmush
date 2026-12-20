// Pure C# parity Relay Service Tariff / Congestion SLA Analyzer and
// Safe-Conduct Convoy Escort & Transit Matrix Analyzer
// (parity with web relay-conduct-studio.ts, Content Studio PR 32).
using System;
using System.Collections.Generic;
using System.Globalization;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioRelayServiceReport
    {
        public int BytesPerUnit;
        public int BurstUnits;
        public double WindowDutyCyclePct;
        public double RetailStandardCr;
        public double RetailPriorityCr;
        public double BillingStandardCr;
        public double BillingPriorityCr;
        public double BillingSovereignCr;
        public int SampleUnits;
        public bool SampleFitsBurst;
        public int GovernmentCount;
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioProvingConductReport
    {
        public string Name = string.Empty;
        public string EscortUnit = string.Empty;
        public string CarrierUnit = string.Empty;
        public int TotalCases;
        public int EscortCount;
        public int TransitCount;
        public int SeedCount;
        public int MaximumS;
        public readonly List<string> Warnings = new List<string>();
    }

    public sealed class StudioRelayConductFinding
    {
        public bool IsError;
        public string Code = string.Empty;
        public string Message = string.Empty;
    }

    public sealed class StudioRelayServiceAuditReport
    {
        public int BurstBytesCap;
        public int WindowEndS;
        public int GovernmentsVerified;
        public int ErrorCount;
        public int WarningCount;
        public int SlaScore = 100;
        public readonly List<StudioRelayConductFinding> Findings = new List<StudioRelayConductFinding>();
    }

    public sealed class StudioProvingConductAuditReport
    {
        public double CargoLotMassKg;
        public double CargoLotVolL;
        public double CargoLimitMassKg;
        public double CargoLimitVolL;
        public string CargoStowage = string.Empty;
        public int ErrorCount;
        public int WarningCount;
        public int ConductScore = 100;
        public readonly List<StudioRelayConductFinding> Findings = new List<StudioRelayConductFinding>();
    }

    public static class TacSimRelayConductModel
    {
        public static StudioRelayServiceReport AnalyzeRelayService(JsonNode doc, int sampleBytes = 1024)
        {
            var rep = new StudioRelayServiceReport();
            if (doc == null || !doc.IsObject) return rep;

            var policy = doc["policy"];
            var retail = doc["retail"];
            var billing = doc["billing"];
            var tariff = billing.IsObject ? billing["tariff"] : null;

            rep.BytesPerUnit = policy.IsObject ? Math.Max(0, policy.Int("bytes_per_unit", 128)) : 128;
            rep.BurstUnits = policy.IsObject ? Math.Max(0, policy.Int("burst_units", 8)) : 8;
            int periodS = policy.IsObject ? Math.Max(1, policy.Int("window_period_s", 86400)) : 86400;
            int durS = policy.IsObject ? Math.Max(0, policy.Int("window_duration_s", 3600)) : 3600;
            rep.WindowDutyCyclePct = Math.Round((durS / (double)periodS) * 100.0, 2, MidpointRounding.AwayFromZero);

            double rStd = retail.IsObject ? Math.Max(0.0, retail.Double("standard_minor", 100.0)) : 100.0;
            double rPri = retail.IsObject ? Math.Max(0.0, retail.Double("priority_minor", 500.0)) : 500.0;
            double bStd = tariff != null && tariff.IsObject ? Math.Max(0.0, tariff.Double("standard_minor", 2500.0)) : 2500.0;
            double bPri = tariff != null && tariff.IsObject ? Math.Max(0.0, tariff.Double("priority_minor", 10000.0)) : 10000.0;
            double bSov = tariff != null && tariff.IsObject ? Math.Max(0.0, tariff.Double("sovereign_minor", 50000.0)) : 50000.0;

            rep.RetailStandardCr = Math.Round(rStd / 100.0, 2, MidpointRounding.AwayFromZero);
            rep.RetailPriorityCr = Math.Round(rPri / 100.0, 2, MidpointRounding.AwayFromZero);
            rep.BillingStandardCr = Math.Round(bStd / 100.0, 2, MidpointRounding.AwayFromZero);
            rep.BillingPriorityCr = Math.Round(bPri / 100.0, 2, MidpointRounding.AwayFromZero);
            rep.BillingSovereignCr = Math.Round(bSov / 100.0, 2, MidpointRounding.AwayFromZero);

            rep.SampleUnits = rep.BytesPerUnit > 0 ? Math.Max(1, (int)Math.Ceiling(Math.Max(1, sampleBytes) / (double)rep.BytesPerUnit)) : 0;
            rep.SampleFitsBurst = rep.SampleUnits <= rep.BurstUnits;

            var govs = billing.IsObject ? billing["governments"].AsArray() : null;
            rep.GovernmentCount = govs != null ? govs.Count : 0;

            int shortMsgBytes = policy.IsObject ? Math.Max(0, policy.Int("short_message_bytes", 1024)) : 1024;
            if (rep.BytesPerUnit != 128) rep.Warnings.Add("bytes_per_unit must be 128 (fixed runtime constant).");
            if (shortMsgBytes != 1024) rep.Warnings.Add("short_message_bytes must be 1024 (fixed runtime constant).");
            if (rep.BurstUnits < 8 || rep.BurstUnits > 1_000_000) rep.Warnings.Add("burst_units must be within 8..=1,000,000.");
            if (durS > periodS) rep.Warnings.Add("window_duration_s exceeds window_period_s.");
            if (rPri <= rStd) rep.Warnings.Add("Retail priority tariff must strictly exceed standard tariff.");
            if (bPri <= bStd || bSov <= bPri) rep.Warnings.Add("Billing tariff ladder must satisfy standard < priority < sovereign.");
            return rep;
        }

        public static StudioProvingConductReport AnalyzeProvingConduct(JsonNode doc)
        {
            var rep = new StudioProvingConductReport();
            if (doc == null || !doc.IsObject) return rep;

            rep.Name = doc.Str("name", "safe_conduct");
            rep.EscortUnit = doc.Str("escort", string.Empty);
            rep.CarrierUnit = doc.Str("carrier", string.Empty);
            rep.MaximumS = (int)Math.Round(doc.Int("maximum_ms", 0) / 1000.0, MidpointRounding.AwayFromZero);

            var seeds = doc["seeds"].AsArray();
            rep.SeedCount = seeds != null ? seeds.Count : 0;
            if (rep.SeedCount == 0) rep.Warnings.Add("At least one deterministic seed is required.");

            var caseSet = new HashSet<string>(StringComparer.Ordinal);
            var cases = doc["cases"].AsArray();
            if (cases != null)
            {
                for (int i = 0; i < cases.Count; i++)
                {
                    string c = cases[i].AsString(string.Empty);
                    if (!string.IsNullOrEmpty(c)) caseSet.Add(c);
                }
            }
            rep.TotalCases = caseSet.Count;

            var escortSet = new HashSet<string>(StringComparer.Ordinal);
            var eArr = doc["escort_cases"].AsArray();
            if (eArr != null)
            {
                for (int i = 0; i < eArr.Count; i++)
                {
                    string c = eArr[i].AsString(string.Empty);
                    if (!string.IsNullOrEmpty(c))
                    {
                        escortSet.Add(c);
                        if (!caseSet.Contains(c)) rep.Warnings.Add($"escort_cases references unknown case '{c}'.");
                    }
                }
            }

            var transitSet = new HashSet<string>(StringComparer.Ordinal);
            var tArr = doc["transit_cases"].AsArray();
            if (tArr != null)
            {
                for (int i = 0; i < tArr.Count; i++)
                {
                    string c = tArr[i].AsString(string.Empty);
                    if (!string.IsNullOrEmpty(c))
                    {
                        transitSet.Add(c);
                        if (!caseSet.Contains(c)) rep.Warnings.Add($"transit_cases references unknown case '{c}'.");
                    }
                }
            }

            foreach (string c in caseSet)
            {
                if (escortSet.Contains(c)) rep.EscortCount++;
                if (transitSet.Contains(c)) rep.TransitCount++;
                if (!escortSet.Contains(c) && !transitSet.Contains(c))
                    rep.Warnings.Add($"Case '{c}' is assigned to neither Escort nor Transit.");
            }
            return rep;
        }

        public static StudioRelayServiceAuditReport AuditRelayServiceSla(JsonNode doc, ContentStudioCatalog catalog = null)
        {
            var rep = new StudioRelayServiceAuditReport();
            if (doc == null || !doc.IsObject) return rep;

            var policy = doc["policy"];
            var retail = doc["retail"];
            var billing = doc["billing"];
            var tariff = billing.IsObject ? billing["tariff"] : null;

            int bytesPerUnit = policy.IsObject ? policy.StrictInt("bytes_per_unit", 0) : 0;
            int shortMsgBytes = policy.IsObject ? policy.StrictInt("short_message_bytes", 0) : 0;
            int burstUnits = policy.IsObject ? policy.StrictInt("burst_units", 0) : 0;
            int stdDelayS = policy.IsObject ? policy.StrictInt("standard_delay_s", 60) : 60;
            int defMinS = policy.IsObject ? policy.StrictInt("deferred_min_s", 7200) : 7200;
            int periodS = policy.IsObject ? policy.StrictInt("window_period_s", 86400) : 86400;
            int startS = policy.IsObject ? policy.StrictInt("window_start_s", 0) : 0;
            int durS = policy.IsObject ? policy.StrictInt("window_duration_s", 3600) : 3600;

            if (bytesPerUnit != 128 || shortMsgBytes != 1024 || burstUnits < 8 || burstUnits > 1_000_000)
                AddFinding(rep.Findings, true, "INVALID_UNIT_OR_BURST", $"Relay policy requires bytes_per_unit=128 (got {bytesPerUnit}), short_message_bytes=1024 (got {shortMsgBytes}), and burst_units in 8..=1,000,000 (got {burstUnits}).");

            rep.BurstBytesCap = Math.Max(0, bytesPerUnit) * Math.Max(0, burstUnits);
            if (rep.BurstBytesCap > 0 && shortMsgBytes > rep.BurstBytesCap)
                AddFinding(rep.Findings, false, "SHORT_MSG_EXCEEDS_BURST", $"short_message_bytes ({shortMsgBytes} B) exceeds burst capacity ({rep.BurstBytesCap} B).");

            rep.WindowEndS = startS + durS;
            if (periodS <= 0 || durS <= 0 || startS < 0 || rep.WindowEndS > periodS)
                AddFinding(rep.Findings, true, "WINDOW_OVERFLOW", $"Transmission window [{startS}s .. {rep.WindowEndS}s] does not fit within period {periodS}s.");

            if (stdDelayS < 0 || defMinS <= stdDelayS)
                AddFinding(rep.Findings, false, "INVERTED_DEFERRED_DELAY", $"standard_delay_s ({stdDelayS}s) must be non-negative and below deferred_min_s ({defMinS}s).");

            long rStd = retail.IsObject ? retail.StrictLong("standard_minor", 0) : 0;
            long rPri = retail.IsObject ? retail.StrictLong("priority_minor", 0) : 0;
            if (rStd <= 0 || rPri <= 0)
                AddFinding(rep.Findings, true, "NON_POSITIVE_TARIFF", $"Retail tariffs (standard={rStd}, priority={rPri}) must both be positive.");
            if (rPri <= rStd)
                AddFinding(rep.Findings, true, "INVERTED_RETAIL_TARIFF", $"Retail priority ({rPri}) must strictly exceed standard ({rStd}).");

            long bStd = tariff != null && tariff.IsObject ? tariff.StrictLong("standard_minor", 0) : 0;
            long bPri = tariff != null && tariff.IsObject ? tariff.StrictLong("priority_minor", 0) : 0;
            long bSov = tariff != null && tariff.IsObject ? tariff.StrictLong("sovereign_minor", 0) : 0;
            if (bStd <= 0 || bPri <= 0 || bSov <= 0)
                AddFinding(rep.Findings, true, "NON_POSITIVE_TARIFF", $"Billing tariff tiers ({bStd}/{bPri}/{bSov}) must all be positive.");
            if (bPri <= bStd || bSov <= bPri)
                AddFinding(rep.Findings, true, "INVERTED_BILLING_LADDER", $"Billing tariff ladder ({bStd}/{bPri}/{bSov}) must satisfy standard < priority < sovereign.");

            var knownPorts = new HashSet<string>(StringComparer.Ordinal);
            if (catalog != null && catalog.Ports != null)
            {
                for (int i = 0; i < catalog.Ports.Count; i++) knownPorts.Add(catalog.Ports[i].Id);
            }
            var seenPorts = new HashSet<string>(StringComparer.Ordinal);
            var govs = billing.IsObject ? billing["governments"].AsArray() : null;
            if (govs != null)
            {
                for (int i = 0; i < govs.Count; i++)
                {
                    if (!govs[i].IsObject) continue;
                    string portId = govs[i].Str("port", string.Empty).Trim();
                    if (string.IsNullOrEmpty(portId)) continue;
                    if (!seenPorts.Add(portId))
                        AddFinding(rep.Findings, false, "DUPLICATE_GOV_PORT", $"Government concession port \"{portId}\" appears multiple times.");
                    if (knownPorts.Count > 0)
                    {
                        if (!knownPorts.Contains(portId))
                            AddFinding(rep.Findings, true, "UNKNOWN_GOV_PORT", $"Government concession port \"{portId}\" is not declared in corridor ports.");
                        else
                            rep.GovernmentsVerified++;
                    }
                }
            }

            CountScore(rep.Findings, out rep.ErrorCount, out rep.WarningCount, out rep.SlaScore, 20, 8);
            return rep;
        }

        public static JsonNode RepairRelayServiceSla(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            int fixes = 0;

            if (!next["policy"].IsObject) next["policy"] = JsonNode.NewObject();
            var policy = next["policy"];
            int bytesPerUnit = policy.Int("bytes_per_unit", 0);
            if (bytesPerUnit != 128) { bytesPerUnit = 128; policy["bytes_per_unit"] = JsonNode.FromLong(128); fixes++; }
            int burstUnits = policy.Int("burst_units", 0);
            if (burstUnits < 8 || burstUnits > 1_000_000) { burstUnits = burstUnits < 8 ? 8 : 1_000_000; policy["burst_units"] = JsonNode.FromLong(burstUnits); fixes++; }
            if (policy.Int("short_message_bytes", 0) != 1024) { policy["short_message_bytes"] = JsonNode.FromLong(1024); fixes++; }
            int periodS = policy.Int("window_period_s", 86400);
            if (periodS <= 0) { periodS = 86400; policy["window_period_s"] = JsonNode.FromLong(86400); fixes++; }
            int startS = policy.Int("window_start_s", 0);
            int durS = policy.Int("window_duration_s", 3600);
            if (startS < 0 || startS >= periodS) { startS = 0; policy["window_start_s"] = JsonNode.FromLong(0); fixes++; }
            if (durS <= 0 || startS + durS > periodS)
            {
                durS = Math.Max(1, Math.Min(3600, periodS - startS));
                policy["window_duration_s"] = JsonNode.FromLong(durS);
                fixes++;
            }
            int stdDelay = policy.Int("standard_delay_s", 60);
            if (stdDelay < 0) { stdDelay = 60; policy["standard_delay_s"] = JsonNode.FromLong(60); fixes++; }
            if (policy.Int("deferred_min_s", 7200) <= stdDelay) { policy["deferred_min_s"] = JsonNode.FromLong(stdDelay + 3600); fixes++; }

            if (!next["retail"].IsObject) next["retail"] = JsonNode.NewObject();
            var retail = next["retail"];
            long rStd = retail.Long("standard_minor", 0);
            if (rStd <= 0) { rStd = 100; retail["standard_minor"] = JsonNode.FromLong(rStd); fixes++; }
            long rPri = retail.Long("priority_minor", rStd * 5);
            if (rPri <= 0 || rPri <= rStd) { retail["priority_minor"] = JsonNode.FromLong(Math.Max(rStd + 1, rStd * 5)); fixes++; }

            if (!next["billing"].IsObject) next["billing"] = JsonNode.NewObject();
            var billing = next["billing"];
            if (!billing["tariff"].IsObject) billing["tariff"] = JsonNode.NewObject();
            var tariff = billing["tariff"];
            long bStd = tariff.Long("standard_minor", 0);
            if (bStd <= 0) { bStd = 2500; tariff["standard_minor"] = JsonNode.FromLong(bStd); fixes++; }
            long bPri = tariff.Long("priority_minor", bStd * 4);
            long bSov = tariff.Long("sovereign_minor", bPri * 5);
            if (bPri <= 0 || bPri <= bStd) { bPri = Math.Max(bStd + 1, bStd * 4); tariff["priority_minor"] = JsonNode.FromLong(bPri); fixes++; }
            if (bSov <= 0 || bSov <= bPri) { bSov = Math.Max(bPri + 1, bPri * 5); tariff["sovereign_minor"] = JsonNode.FromLong(bSov); fixes++; }

            var govs = billing["governments"].AsArray();
            if (govs != null)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var deduped = JsonNode.NewArray();
                for (int i = 0; i < govs.Count; i++)
                {
                    string pid = govs[i].IsObject ? govs[i].Str("port", string.Empty).Trim() : string.Empty;
                    if (!string.IsNullOrEmpty(pid) && !seen.Add(pid)) { fixes++; continue; }
                    deduped.Add(govs[i].Clone());
                }
                billing["governments"] = deduped;
            }

            fixedCount = fixes;
            return fixes > 0 ? next : doc;
        }

        public static StudioProvingConductAuditReport AuditProvingConduct(JsonNode doc, ContentStudioCatalog catalog = null)
        {
            var rep = new StudioProvingConductAuditReport();
            if (doc == null || !doc.IsObject) return rep;

            string escort = doc.Str("escort", string.Empty).Trim();
            string carrier = doc.Str("carrier", string.Empty).Trim();
            var knownUnits = new HashSet<string>(StringComparer.Ordinal);
            if (catalog != null && catalog.Units != null)
            {
                for (int i = 0; i < catalog.Units.Count; i++) knownUnits.Add(catalog.Units[i].UnitId);
            }
            if (knownUnits.Count > 0)
            {
                if (!knownUnits.Contains(escort))
                    AddFinding(rep.Findings, true, "UNKNOWN_ESCORT_UNIT", $"Escort unit \"{escort}\" is not in live unit catalog.");
                if (!knownUnits.Contains(carrier))
                    AddFinding(rep.Findings, true, "UNKNOWN_CARRIER_UNIT", $"Carrier unit \"{carrier}\" is not in live unit catalog.");
            }

            var cargo = doc["cargo"];
            var limits = cargo.IsObject ? cargo["limits"] : null;
            string commodity = cargo.IsObject ? cargo.Str("commodity", string.Empty).Trim() : string.Empty;
            int rawQty = cargo.IsObject ? cargo.Int("quantity", 0) : 0;
            int qty = Math.Max(0, rawQty);
            if (cargo.IsObject && rawQty <= 0)
                AddFinding(rep.Findings, true, "INVALID_CARGO_QTY", $"Cargo quantity ({rawQty}) must be a positive integer.");
            if (cargo.IsObject && (cargo["grade"].Kind == JsonKind.Int || cargo["grade"].Kind == JsonKind.Float))
            {
                int grade = cargo.Int("grade", 0);
                if (grade < 0 || grade > 100)
                    AddFinding(rep.Findings, true, "INVALID_CARGO_GRADE", $"Cargo grade ({grade}) must lie within 0..=100.");
            }
            rep.CargoLimitMassKg = limits != null && limits.IsObject ? Math.Max(0.0, limits.Double("si.mass_kg", 0.0)) : 0.0;
            rep.CargoLimitVolL = limits != null && limits.IsObject ? Math.Max(0.0, limits.Double("si.volume_l", 0.0)) : 0.0;
            var accepts = new List<string>();
            if (cargo.IsObject) ContentStudioCatalog.ReadStringList(cargo["accepts"], accepts);

            if (catalog != null && catalog.Goods != null && catalog.Goods.Count > 0 && !string.IsNullOrEmpty(commodity))
            {
                StudioGoodEntry matched = null;
                for (int i = 0; i < catalog.Goods.Count; i++)
                {
                    if (string.Equals(catalog.Goods[i].Id, commodity, StringComparison.Ordinal)) { matched = catalog.Goods[i]; break; }
                }
                if (matched == null)
                {
                    AddFinding(rep.Findings, true, "UNKNOWN_CARGO_COMMODITY", $"Cargo commodity \"{commodity}\" is not declared in market/goods.json.");
                }
                else
                {
                    rep.CargoStowage = matched.Stowage ?? string.Empty;
                    matched.Measures.TryGetValue("si.mass_kg", out double unitMass);
                    matched.Measures.TryGetValue("si.volume_l", out double unitVol);
                    rep.CargoLotMassKg = qty * unitMass;
                    rep.CargoLotVolL = qty * unitVol;
                    if (!string.IsNullOrEmpty(rep.CargoStowage) && accepts.Count > 0 && !accepts.Contains(rep.CargoStowage))
                        AddFinding(rep.Findings, true, "INCOMPATIBLE_CARGO_STOWAGE", $"Commodity \"{commodity}\" requires stowage \"{rep.CargoStowage}\".");
                    if (rep.CargoLimitMassKg > 0 && rep.CargoLotMassKg > rep.CargoLimitMassKg)
                        AddFinding(rep.Findings, true, "CARGO_EXCEEDS_MASS_LIMIT", string.Format(CultureInfo.InvariantCulture, "Cargo lot mass ({0:0.#} kg) exceeds limit ({1:0.#} kg).", rep.CargoLotMassKg, rep.CargoLimitMassKg));
                    if (rep.CargoLimitVolL > 0 && rep.CargoLotVolL > rep.CargoLimitVolL)
                        AddFinding(rep.Findings, true, "CARGO_EXCEEDS_VOLUME_LIMIT", string.Format(CultureInfo.InvariantCulture, "Cargo lot volume ({0:0.#} L) exceeds limit ({1:0.#} L).", rep.CargoLotVolL, rep.CargoLimitVolL));
                }
            }

            int maxMs = doc.Int("maximum_ms", 0);
            if (maxMs < 10000)
                AddFinding(rep.Findings, true, "INVALID_MAXIMUM_MS", $"maximum_ms ({maxMs} ms) must be at least 10,000 ms.");

            var seeds = doc["seeds"].AsArray();
            var seedSet = new HashSet<long>();
            int seedCount = seeds != null ? seeds.Count : 0;
            bool dupOrInvalidSeed = false;
            if (seeds != null)
            {
                for (int i = 0; i < seeds.Count; i++)
                {
                    long sv = seeds[i].AsLong(-1);
                    if (sv < 0 || !seedSet.Add(sv)) dupOrInvalidSeed = true;
                }
            }
            if (seedCount == 0 || dupOrInvalidSeed)
                AddFinding(rep.Findings, false, "EMPTY_OR_DUP_SEEDS", seedCount == 0 ? "At least one seed is required." : "Duplicate or negative seeds found.");

            var caseList = new List<string>();
            ContentStudioCatalog.ReadStringList(doc["cases"], caseList);
            var caseSet = new HashSet<string>(caseList, StringComparer.Ordinal);
            var escortList = new List<string>();
            ContentStudioCatalog.ReadStringList(doc["escort_cases"], escortList);
            var transitList = new List<string>();
            ContentStudioCatalog.ReadStringList(doc["transit_cases"], transitList);

            for (int i = 0; i < escortList.Count; i++)
                if (!caseSet.Contains(escortList[i]))
                    AddFinding(rep.Findings, true, "ORPHAN_ROLE_CASE", $"escort_cases references unknown case \"{escortList[i]}\".");
            for (int i = 0; i < transitList.Count; i++)
                if (!caseSet.Contains(transitList[i]))
                    AddFinding(rep.Findings, true, "ORPHAN_ROLE_CASE", $"transit_cases references unknown case \"{transitList[i]}\".");

            var eSet = new HashSet<string>(escortList, StringComparer.Ordinal);
            var tSet = new HashSet<string>(transitList, StringComparer.Ordinal);
            for (int i = 0; i < caseList.Count; i++)
            {
                if (!eSet.Contains(caseList[i]) && !tSet.Contains(caseList[i]))
                    AddFinding(rep.Findings, false, "UNCOVERED_CASE", $"Case \"{caseList[i]}\" is assigned to neither Escort nor Transit.");
            }

            CountScore(rep.Findings, out rep.ErrorCount, out rep.WarningCount, out rep.ConductScore, 18, 8);
            return rep;
        }

        public static JsonNode RepairProvingConduct(JsonNode doc, ContentStudioCatalog catalog, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            int fixes = 0;

            if (next.Int("maximum_ms", 0) < 10000) { next["maximum_ms"] = JsonNode.FromLong(60000); fixes++; }

            var rawSeeds = next["seeds"].AsArray();
            var uniqueSeeds = new List<long>();
            var seedSeen = new HashSet<long>();
            int rawSeedCount = rawSeeds != null ? rawSeeds.Count : 0;
            if (rawSeeds != null)
            {
                for (int i = 0; i < rawSeeds.Count; i++)
                {
                    long sv = rawSeeds[i].AsLong(-1);
                    if (sv >= 0 && seedSeen.Add(sv)) uniqueSeeds.Add(sv);
                }
            }
            if (uniqueSeeds.Count == 0)
            {
                var sArr = JsonNode.NewArray(); sArr.Add(JsonNode.FromLong(2350));
                next["seeds"] = sArr; fixes++;
            }
            else if (uniqueSeeds.Count != rawSeedCount)
            {
                var sArr = JsonNode.NewArray();
                for (int i = 0; i < uniqueSeeds.Count; i++) sArr.Add(JsonNode.FromLong(uniqueSeeds[i]));
                next["seeds"] = sArr; fixes++;
            }

            var cases = new List<string>();
            ContentStudioCatalog.ReadStringList(next["cases"], cases);
            var caseSet = new HashSet<string>(cases, StringComparer.Ordinal);
            var rawEscort = new List<string>(); ContentStudioCatalog.ReadStringList(next["escort_cases"], rawEscort);
            var rawTransit = new List<string>(); ContentStudioCatalog.ReadStringList(next["transit_cases"], rawTransit);
            var cleanEscort = new List<string>(); var eSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawEscort.Count; i++)
                if (caseSet.Contains(rawEscort[i]) && eSet.Add(rawEscort[i])) cleanEscort.Add(rawEscort[i]);
            var cleanTransit = new List<string>(); var tSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawTransit.Count; i++)
                if (caseSet.Contains(rawTransit[i]) && tSet.Add(rawTransit[i])) cleanTransit.Add(rawTransit[i]);
            fixes += Math.Abs(rawEscort.Count - cleanEscort.Count) + Math.Abs(rawTransit.Count - cleanTransit.Count);

            for (int i = 0; i < cases.Count; i++)
            {
                if (!eSet.Contains(cases[i]) && !tSet.Contains(cases[i]))
                {
                    cleanTransit.Add(cases[i]);
                    tSet.Add(cases[i]);
                    fixes++;
                }
            }
            var eNode = JsonNode.NewArray();
            for (int i = 0; i < cleanEscort.Count; i++) eNode.Add(JsonNode.FromString(cleanEscort[i]));
            next["escort_cases"] = eNode;
            var tNode = JsonNode.NewArray();
            for (int i = 0; i < cleanTransit.Count; i++) tNode.Add(JsonNode.FromString(cleanTransit[i]));
            next["transit_cases"] = tNode;

            var cargo = next["cargo"];
            if (cargo.IsObject)
            {
                if (cargo.Int("quantity", 0) <= 0)
                {
                    cargo["quantity"] = JsonNode.FromLong(1);
                    fixes++;
                }
                if (cargo["grade"].Kind == JsonKind.Int || cargo["grade"].Kind == JsonKind.Float)
                {
                    int rawGrade = cargo.Int("grade", 0);
                    int clamped = Math.Max(0, Math.Min(100, rawGrade));
                    if (clamped != rawGrade)
                    {
                        cargo["grade"] = JsonNode.FromLong(clamped);
                        fixes++;
                    }
                }
            }
            if (cargo.IsObject && catalog != null && catalog.Goods != null)
            {
                string commodity = cargo.Str("commodity", string.Empty).Trim();
                StudioGoodEntry matched = null;
                for (int i = 0; i < catalog.Goods.Count; i++)
                    if (string.Equals(catalog.Goods[i].Id, commodity, StringComparison.Ordinal)) { matched = catalog.Goods[i]; break; }
                if (matched != null)
                {
                    var accepts = new List<string>();
                    ContentStudioCatalog.ReadStringList(cargo["accepts"], accepts);
                    if (!string.IsNullOrEmpty(matched.Stowage) && !accepts.Contains(matched.Stowage))
                    {
                        accepts.Add(matched.Stowage);
                        var accNode = JsonNode.NewArray();
                        for (int i = 0; i < accepts.Count; i++) accNode.Add(JsonNode.FromString(accepts[i]));
                        cargo["accepts"] = accNode;
                        fixes++;
                    }
                    int qty = Math.Max(0, cargo.Int("quantity", 0));
                    matched.Measures.TryGetValue("si.mass_kg", out double unitMass);
                    matched.Measures.TryGetValue("si.volume_l", out double unitVol);
                    double reqMass = qty * unitMass;
                    double reqVol = qty * unitVol;
                    if (!cargo["limits"].IsObject) cargo["limits"] = JsonNode.NewObject();
                    var limits = cargo["limits"];
                    if (reqMass > 0 && limits.Double("si.mass_kg", 0.0) < reqMass)
                    {
                        limits["si.mass_kg"] = JsonNode.FromLong((long)Math.Ceiling(reqMass));
                        fixes++;
                    }
                    if (reqVol > 0 && limits.Double("si.volume_l", 0.0) < reqVol)
                    {
                        limits["si.volume_l"] = JsonNode.FromLong((long)Math.Ceiling(reqVol));
                        fixes++;
                    }
                }
            }

            fixedCount = fixes;
            return fixes > 0 ? next : doc;
        }

        private static void AddFinding(List<StudioRelayConductFinding> list, bool isError, string code, string message)
        {
            list.Add(new StudioRelayConductFinding { IsError = isError, Code = code, Message = message });
        }

        private static void CountScore(List<StudioRelayConductFinding> list, out int errCount, out int warnCount, out int score, int errPenalty, int warnPenalty)
        {
            int errs = 0;
            for (int i = 0; i < list.Count; i++) if (list[i].IsError) errs++;
            errCount = errs;
            warnCount = list.Count - errs;
            score = Math.Max(0, 100 - errCount * errPenalty - warnCount * warnPenalty);
        }

        public static JsonNode AddRelayGovernment(JsonNode doc, string port, string government, string institution)
        {
            string cleanPort = port != null ? port.Trim() : string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(cleanPort)) return doc;
            var probeGovs = doc["billing"].IsObject ? doc["billing"]["governments"].AsArray() : null;
            if (probeGovs != null)
            {
                for (int i = 0; i < probeGovs.Count; i++)
                {
                    if (probeGovs[i].IsObject && string.Equals(probeGovs[i].Str("port", string.Empty).Trim(), cleanPort, StringComparison.Ordinal))
                        return doc;
                }
            }
            var next = doc.Clone();
            if (!next["billing"].IsObject) next["billing"] = JsonNode.NewObject();
            if (!next["billing"]["governments"].IsArray) next["billing"]["governments"] = JsonNode.NewArray();
            var gov = JsonNode.NewObject();
            gov["port"] = JsonNode.FromString(cleanPort);
            gov["government"] = JsonNode.FromString(!string.IsNullOrWhiteSpace(government) ? government.Trim() : "Port Authority");
            gov["institution"] = JsonNode.FromString(!string.IsNullOrWhiteSpace(institution) ? institution.Trim() : "relay_concession");
            next["billing"]["governments"].Add(gov);
            return next;
        }

        public static JsonNode RemoveRelayGovernment(JsonNode doc, int index)
        {
            if (doc == null || !doc.IsObject || index < 0) return doc;
            var probeGovs = doc["billing"].IsObject ? doc["billing"]["governments"].AsArray() : null;
            if (probeGovs == null || index >= probeGovs.Count) return doc;
            var next = doc.Clone();
            var oldGovs = next["billing"]["governments"].AsArray();
            var updated = JsonNode.NewArray();
            for (int i = 0; i < oldGovs.Count; i++)
            {
                if (i == index) continue;
                updated.Add(oldGovs[i]);
            }
            next["billing"]["governments"] = updated;
            return next;
        }

        public static JsonNode AddProvingConductCase(JsonNode doc, string caseName)
        {
            string clean = caseName != null ? caseName.Trim() : string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(clean)) return doc;
            var existing = new List<string>();
            ContentStudioCatalog.ReadStringList(doc["cases"], existing);
            if (existing.Contains(clean)) return doc;

            var next = doc.Clone();
            if (!next["cases"].IsArray) next["cases"] = JsonNode.NewArray();
            next["cases"].Add(JsonNode.FromString(clean));
            var transit = new List<string>();
            ContentStudioCatalog.ReadStringList(next["transit_cases"], transit);
            if (!transit.Contains(clean))
            {
                if (!next["transit_cases"].IsArray) next["transit_cases"] = JsonNode.NewArray();
                next["transit_cases"].Add(JsonNode.FromString(clean));
            }
            return next;
        }

        public static JsonNode RemoveProvingConductCase(JsonNode doc, string caseName)
        {
            string clean = caseName != null ? caseName.Trim() : string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(clean)) return doc;
            var existing = new List<string>();
            ContentStudioCatalog.ReadStringList(doc["cases"], existing);
            if (existing.Count <= 1 || !existing.Contains(clean)) return doc;

            var next = doc.Clone();
            next["cases"] = FilterOutString(next["cases"], clean);
            next["escort_cases"] = FilterOutString(next["escort_cases"], clean);
            next["transit_cases"] = FilterOutString(next["transit_cases"], clean);
            return next;
        }

        public static JsonNode ToggleConductRoleCase(JsonNode doc, string roleKey, string caseName)
        {
            string clean = caseName != null ? caseName.Trim() : string.Empty;
            if (doc == null || !doc.IsObject || string.IsNullOrEmpty(clean)) return doc;
            if (roleKey != "escort_cases" && roleKey != "transit_cases") return doc;
            var next = doc.Clone();
            var list = new List<string>();
            ContentStudioCatalog.ReadStringList(next[roleKey], list);
            if (list.Contains(clean))
                next[roleKey] = FilterOutString(next[roleKey], clean);
            else
            {
                if (!next[roleKey].IsArray) next[roleKey] = JsonNode.NewArray();
                next[roleKey].Add(JsonNode.FromString(clean));
            }
            return next;
        }

        private static JsonNode FilterOutString(JsonNode arrNode, string valueToRemove)
        {
            var outArr = JsonNode.NewArray();
            var arr = arrNode.AsArray();
            if (arr == null) return outArr;
            for (int i = 0; i < arr.Count; i++)
            {
                string s = arr[i].AsString(string.Empty).Trim();
                if (!string.Equals(s, valueToRemove, StringComparison.Ordinal))
                    outArr.Add(arr[i].Clone());
            }
            return outArr;
        }

        public sealed class StudioRelayDailyThroughputReport
        {
            public int DailyMessages;
            public int AvgMessageBytes;
            public int PrioritySharePct;
            public int UnitsPerMessage;
            public int TotalDailyUnits;
            public int BurstWindowsPerDay;
            public int WindowCapacityUnits;
            public double UtilizationPct;
            public int BacklogUnits;
            public bool Congested;
            public double DailyRetailRevenueCr;
        }

        public static JsonNode ApplyRelayServicePreset(JsonNode doc, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(presetId)) return doc;
            int burst, stdDelay, defMin, winPeriod, winStart, winDur, aging;
            long rStd, rPri, bStd, bPri, bSov;
            switch (presetId.Trim())
            {
                case "exchange_standard":
                    burst = 8; stdDelay = 60; defMin = 7200; winPeriod = 86400; winStart = 0; winDur = 3600; aging = 300;
                    rStd = 100; rPri = 500; bStd = 2500; bPri = 10000; bSov = 50000;
                    break;
                case "priority_express":
                    burst = 24; stdDelay = 20; defMin = 3600; winPeriod = 86400; winStart = 0; winDur = 14400; aging = 180;
                    rStd = 150; rPri = 800; bStd = 4000; bPri = 18000; bSov = 75000;
                    break;
                case "high_traffic_clearing":
                    burst = 64; stdDelay = 15; defMin = 1800; winPeriod = 86400; winStart = 0; winDur = 28800; aging = 120;
                    rStd = 200; rPri = 1200; bStd = 6000; bPri = 25000; bSov = 100000;
                    break;
                default:
                    return doc;
            }

            var next = doc.Clone();
            if (!next["policy"].IsObject) next["policy"] = JsonNode.NewObject();
            var policy = next["policy"];
            policy["bytes_per_unit"] = JsonNode.FromLong(128);
            policy["short_message_bytes"] = JsonNode.FromLong(1024);
            policy["burst_units"] = JsonNode.FromLong(burst);
            policy["standard_delay_s"] = JsonNode.FromLong(stdDelay);
            policy["deferred_min_s"] = JsonNode.FromLong(defMin);
            policy["window_period_s"] = JsonNode.FromLong(winPeriod);
            policy["window_start_s"] = JsonNode.FromLong(winStart);
            policy["window_duration_s"] = JsonNode.FromLong(winDur);
            policy["aging_s"] = JsonNode.FromLong(aging);

            if (!next["retail"].IsObject) next["retail"] = JsonNode.NewObject();
            var retail = next["retail"];
            retail["standard_minor"] = JsonNode.FromLong(rStd);
            retail["priority_minor"] = JsonNode.FromLong(rPri);

            if (!next["billing"].IsObject) next["billing"] = JsonNode.NewObject();
            var billing = next["billing"];
            if (!billing["tariff"].IsObject) billing["tariff"] = JsonNode.NewObject();
            var tariff = billing["tariff"];
            tariff["standard_minor"] = JsonNode.FromLong(bStd);
            tariff["priority_minor"] = JsonNode.FromLong(bPri);
            tariff["sovereign_minor"] = JsonNode.FromLong(bSov);

            return next;
        }

        public static StudioRelayDailyThroughputReport EstimateRelayDailyThroughput(
            JsonNode doc,
            int dailyMessages = 100,
            int avgMessageBytes = 1024,
            int prioritySharePct = 25)
        {
            int msgs = Math.Max(1, Math.Min(100000, dailyMessages));
            int avgBytes = Math.Max(1, Math.Min(65536, avgMessageBytes));
            int priPct = Math.Max(0, Math.Min(100, prioritySharePct));

            var policy = doc != null && doc.IsObject ? doc["policy"] : null;
            var retail = doc != null && doc.IsObject ? doc["retail"] : null;

            int bytesPerUnit = policy != null && policy.IsObject ? Math.Max(1, policy.Int("bytes_per_unit", 128)) : 128;
            int burstUnits = policy != null && policy.IsObject ? Math.Max(1, policy.Int("burst_units", 8)) : 8;
            int stdDelayS = policy != null && policy.IsObject ? Math.Max(1, policy.Int("standard_delay_s", 60)) : 60;
            int winDurS = policy != null && policy.IsObject ? Math.Max(0, policy.Int("window_duration_s", 3600)) : 3600;
            long rStdMinor = retail != null && retail.IsObject ? Math.Max(0L, retail.Long("standard_minor", 100L)) : 100L;
            long rPriMinor = retail != null && retail.IsObject ? Math.Max(0L, retail.Long("priority_minor", 500L)) : 500L;

            int unitsPerMsg = Math.Max(1, (avgBytes + bytesPerUnit - 1) / bytesPerUnit);
            int totalUnits = msgs * unitsPerMsg;
            int burstWindows = winDurS / stdDelayS;
            int capUnits = burstWindows * burstUnits;
            int backlog = Math.Max(0, totalUnits - capUnits);
            double utilPct = capUnits > 0
                ? Math.Round((totalUnits / (double)capUnits) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 100.0;
            int priMsgs = (int)Math.Round((msgs * priPct) / 100.0, MidpointRounding.AwayFromZero);
            int stdMsgs = Math.Max(0, msgs - priMsgs);
            long revMinor = (long)stdMsgs * unitsPerMsg * rStdMinor + (long)priMsgs * unitsPerMsg * rPriMinor;
            double revCr = revMinor / 100.0;

            return new StudioRelayDailyThroughputReport
            {
                DailyMessages = msgs,
                AvgMessageBytes = avgBytes,
                PrioritySharePct = priPct,
                UnitsPerMessage = unitsPerMsg,
                TotalDailyUnits = totalUnits,
                BurstWindowsPerDay = burstWindows,
                WindowCapacityUnits = capUnits,
                UtilizationPct = utilPct,
                BacklogUnits = backlog,
                Congested = backlog > 0,
                DailyRetailRevenueCr = revCr,
            };
        }

        public static JsonNode ApplyProvingConductPreset(JsonNode doc, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(presetId)) return doc;
            string[] allCases = { "convoy", "escort_threat", "missing_charge", "foreign_charge", "hold_fire", "threat_stop_resume", "blocked_route", "withdraw" };
            string escort, carrier, core, commodity;
            int qty, grade;
            long limMass, limVol, maxMs;
            long[] seeds;
            string[] escortCases, transitCases;

            switch (presetId.Trim())
            {
                case "standard_convoy":
                    escort = "tacsim.unit.line_tank"; carrier = "tacsim.unit.conduct_carrier"; core = "tacsim.core.line";
                    commodity = "metals"; qty = 1; grade = 50; limMass = 2000; limVol = 4000; maxMs = 120000;
                    seeds = new[] { 2350L, 2351L, 2352L, 2353L, 2354L };
                    escortCases = new[] { "convoy", "escort_threat", "missing_charge", "foreign_charge", "hold_fire", "withdraw" };
                    transitCases = new[] { "convoy", "missing_charge", "hold_fire", "threat_stop_resume", "blocked_route", "withdraw" };
                    break;
                case "heavy_escort":
                    escort = "tacsim.unit.heavy_mk1"; carrier = "tacsim.unit.conduct_carrier"; core = "tacsim.core.command";
                    commodity = "structural_alloys"; qty = 2; grade = 75; limMass = 3000; limVol = 4000; maxMs = 180000;
                    seeds = new[] { 2350L, 2351L, 2352L, 2353L, 2354L };
                    escortCases = new[] { "convoy", "escort_threat", "missing_charge", "foreign_charge", "hold_fire", "blocked_route", "withdraw" };
                    transitCases = new[] { "convoy", "missing_charge", "hold_fire", "threat_stop_resume", "blocked_route", "withdraw" };
                    break;
                case "contested_corridor":
                    escort = "tacsim.unit.line_tank"; carrier = "tacsim.unit.conduct_carrier"; core = "tacsim.core.line";
                    commodity = "industrial_parts"; qty = 1; grade = 60; limMass = 2000; limVol = 4000; maxMs = 240000;
                    seeds = new[] { 2350L, 2351L, 2352L, 2353L, 2354L, 2355L, 2356L };
                    escortCases = allCases;
                    transitCases = allCases;
                    break;
                default:
                    return doc;
            }

            JsonNode MakeStringArr(string[] items)
            {
                var arr = JsonNode.NewArray();
                for (int i = 0; i < items.Length; i++) arr.Add(JsonNode.FromString(items[i]));
                return arr;
            }

            var next = doc.Clone();
            next["escort"] = JsonNode.FromString(escort);
            next["carrier"] = JsonNode.FromString(carrier);
            next["core"] = JsonNode.FromString(core);
            next["maximum_ms"] = JsonNode.FromLong(maxMs);
            var sArr = JsonNode.NewArray();
            for (int i = 0; i < seeds.Length; i++) sArr.Add(JsonNode.FromLong(seeds[i]));
            next["seeds"] = sArr;
            next["cases"] = MakeStringArr(allCases);
            next["escort_cases"] = MakeStringArr(escortCases);
            next["transit_cases"] = MakeStringArr(transitCases);

            var cargo = JsonNode.NewObject();
            cargo["compartment"] = JsonNode.FromString("cargo");
            cargo["accepts"] = MakeStringArr(new[] { "stow.bulk" });
            var limits = JsonNode.NewObject();
            limits["si.mass_kg"] = JsonNode.FromLong(limMass);
            limits["si.volume_l"] = JsonNode.FromLong(limVol);
            cargo["limits"] = limits;
            cargo["commodity"] = JsonNode.FromString(commodity);
            cargo["quantity"] = JsonNode.FromLong(qty);
            cargo["grade"] = JsonNode.FromLong(grade);
            next["cargo"] = cargo;
            return next;
        }

        // =========================================================================
        // Unified Relay Service & Proving Conduct Readiness Scorecard &
        // 1-Click 2-Format Suite Healer (PR 215, Engine #97)
        // =========================================================================

        public sealed class StudioRelayConductReadinessFinding
        {
            public bool IsError;
            public string Code = string.Empty;
            public string Message = string.Empty;
            public bool AutoFixable;
        }

        public sealed class StudioRelayConductSuiteReadinessReport
        {
            public string SuiteKind = "relay_service";
            public StudioRelayServiceAuditReport RelayAudit;
            public StudioRelayDailyThroughputReport RelayThroughput;
            public StudioProvingConductAuditReport ConductAudit;
            public int ItemCount;
            public double BaselineUtilizationPct;
            public bool BaselineCongested;
            public int EscortCaseCount;
            public int TransitCaseCount;
            public int TotalErrors;
            public int TotalWarnings;
            public int AutoFixableCount;
            public int ReadinessScore = 100;
            public string Grade = "A";
            public bool ReadyForRelease = true;
            public readonly List<StudioRelayConductReadinessFinding> Findings = new List<StudioRelayConductReadinessFinding>();
            public string NextPriorityAction = string.Empty;
        }

        public sealed class StudioRelayConductSuiteHealResult
        {
            public string SuiteKind = "relay_service";
            public JsonNode Doc;
            public bool Changed;
            public int RepairedPolicyAndSchemaCount;
            public int ReboundCatalogRefsCount;
            public int CapacityAndRoleFixesCount;
            public int MetadataAndConcessionFixesCount;
            public int TotalActions;
            public int BeforeScore;
            public int AfterScore;
            public string BeforeGrade = "A";
            public string AfterGrade = "A";
            public StudioRelayConductSuiteReadinessReport AfterReadiness;
        }

        private const int DefaultRelayBaselineMsgs = 50;
        private const int DefaultRelayBaselineBytes = 1024;
        private const int DefaultRelayBaselinePriPct = 25;

        private static string GradeFromReadinessScore(int score)
        {
            if (score >= 90) return "A";
            if (score >= 80) return "B";
            if (score >= 70) return "C";
            if (score >= 60) return "D";
            return "F";
        }

        public static StudioRelayConductSuiteReadinessReport AnalyzeSuiteReadiness(
            JsonNode doc,
            string suiteKind,
            ContentStudioCatalog catalog = null)
        {
            string mode = suiteKind == "proving_conduct" ? "proving_conduct" : "relay_service";
            var rep = new StudioRelayConductSuiteReadinessReport { SuiteKind = mode };

            if (mode == "relay_service")
            {
                var relayRep = AnalyzeRelayService(doc, DefaultRelayBaselineBytes);
                var relayAudit = AuditRelayServiceSla(doc, catalog);
                var relayThroughput = EstimateRelayDailyThroughput(
                    doc, DefaultRelayBaselineMsgs, DefaultRelayBaselineBytes, DefaultRelayBaselinePriPct);

                rep.RelayAudit = relayAudit;
                rep.RelayThroughput = relayThroughput;
                rep.ItemCount = relayRep.GovernmentCount;
                rep.BaselineUtilizationPct = relayThroughput.UtilizationPct;
                rep.BaselineCongested = relayThroughput.Congested;

                for (int i = 0; i < relayAudit.Findings.Count; i++)
                {
                    var f = relayAudit.Findings[i];
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = f.IsError,
                        Code = f.Code,
                        Message = f.Message,
                        AutoFixable = true,
                    });
                }

                if (relayRep.GovernmentCount == 0)
                {
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = false,
                        Code = "MISSING_GOV_CONCESSIONS",
                        Message = "Relay billing declares zero port government concessions.",
                        AutoFixable = true,
                    });
                }

                string title = doc != null && doc.IsObject ? doc.Str("scandal_title", string.Empty).Trim() : string.Empty;
                string summary = doc != null && doc.IsObject ? doc.Str("scandal_summary", string.Empty).Trim() : string.Empty;
                if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(summary))
                {
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = false,
                        Code = "MISSING_SCANDAL_COPY",
                        Message = "Relay board scandal_title or scandal_summary copy is blank.",
                        AutoFixable = true,
                    });
                }

                if (relayThroughput.Congested)
                {
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = false,
                        Code = "RELAY_QUEUE_CONGESTED",
                        Message = string.Format(
                            CultureInfo.InvariantCulture,
                            "Baseline corridor load ({0} u/d) exceeds daily window capacity ({1} u/d, {2:0.#}% util).",
                            relayThroughput.TotalDailyUnits,
                            relayThroughput.WindowCapacityUnits,
                            relayThroughput.UtilizationPct),
                        AutoFixable = true,
                    });
                }
            }
            else
            {
                var conductRep = AnalyzeProvingConduct(doc);
                var conductAudit = AuditProvingConduct(doc, catalog);
                rep.ConductAudit = conductAudit;
                rep.ItemCount = conductRep.TotalCases;
                rep.EscortCaseCount = conductRep.EscortCount;
                rep.TransitCaseCount = conductRep.TransitCount;

                bool hasUnits = catalog != null && catalog.Units != null && catalog.Units.Count > 0;
                bool hasGoods = catalog != null && catalog.Goods != null && catalog.Goods.Count > 0;

                for (int i = 0; i < conductAudit.Findings.Count; i++)
                {
                    var f = conductAudit.Findings[i];
                    bool fixable = true;
                    if (f.Code == "UNKNOWN_ESCORT_UNIT" || f.Code == "UNKNOWN_CARRIER_UNIT")
                        fixable = hasUnits;
                    else if (f.Code == "UNKNOWN_CARGO_COMMODITY")
                        fixable = hasGoods;
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = f.IsError,
                        Code = f.Code,
                        Message = f.Message,
                        AutoFixable = fixable,
                    });
                }

                if (conductRep.TotalCases == 0)
                {
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = true,
                        Code = "EMPTY_CONDUCT_CASES",
                        Message = "Proving conduct declares zero test cases; seed canonical convoy matrix.",
                        AutoFixable = true,
                    });
                }
                else if (conductRep.EscortCount == 0 || conductRep.TransitCount == 0)
                {
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = false,
                        Code = "MISSING_ROLE_ASSIGNMENT",
                        Message = $"Both Escort ({conductRep.EscortCount}) and Transit ({conductRep.TransitCount}) roles must cover at least one proving case.",
                        AutoFixable = true,
                    });
                }

                string name = doc != null && doc.IsObject ? doc.Str("name", string.Empty).Trim() : string.Empty;
                string core = doc != null && doc.IsObject ? doc.Str("core", string.Empty).Trim() : string.Empty;
                string ground = doc != null && doc.IsObject ? doc.Str("ground", string.Empty).Trim() : string.Empty;
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(core) || string.IsNullOrEmpty(ground))
                {
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = false,
                        Code = "MISSING_CONDUCT_METADATA",
                        Message = "Proving conduct requires non-empty name, core, and ground identifiers.",
                        AutoFixable = true,
                    });
                }
            }

            int errs = 0;
            int warns = 0;
            int fixables = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].IsError) errs++;
                else warns++;
                if (rep.Findings[i].AutoFixable) fixables++;
            }
            rep.TotalErrors = errs;
            rep.TotalWarnings = warns;
            rep.AutoFixableCount = fixables;
            rep.ReadinessScore = Math.Max(0, 100 - errs * 15 - warns * 6);
            rep.Grade = GradeFromReadinessScore(rep.ReadinessScore);
            rep.ReadyForRelease = errs == 0 && rep.ReadinessScore >= 80;

            if (mode == "relay_service")
            {
                rep.NextPriorityAction = (errs == 0 && warns == 0)
                    ? "Relay service SLA, tariffs, concessions, and daily capacity are release-ready."
                    : $"Run Heal Relay Service to auto-repair {fixables} SLA, tariff, concession, and capacity issue(s).";
            }
            else
            {
                rep.NextPriorityAction = (errs == 0 && warns == 0)
                    ? "Safe-conduct convoy matrix, cargo stowage, seeds, and units are release-ready."
                    : fixables > 0
                        ? $"Run Heal Proving Conduct to auto-repair {fixables} unit, cargo, seed, metadata, and role-matrix issue(s)."
                        : $"Review remaining {rep.Findings.Count} proving conduct audit finding(s) before release.";
            }

            return rep;
        }

        public static StudioRelayConductSuiteHealResult HealSuite(
            JsonNode doc,
            string suiteKind,
            ContentStudioCatalog catalog = null)
        {
            string mode = suiteKind == "proving_conduct" ? "proving_conduct" : "relay_service";
            var before = AnalyzeSuiteReadiness(doc, mode, catalog);
            var res = new StudioRelayConductSuiteHealResult
            {
                SuiteKind = mode,
                Doc = doc,
                BeforeScore = before.ReadinessScore,
                AfterScore = before.ReadinessScore,
                BeforeGrade = before.Grade,
                AfterGrade = before.Grade,
                AfterReadiness = before,
            };
            if (doc == null || !doc.IsObject) return res;

            var workDoc = doc.Clone();

            if (mode == "relay_service")
            {
                // Stage 1: Canonical SLA, window, tariff & duplicate-port repair
                workDoc = RepairRelayServiceSla(workDoc, out int slaFixes).Clone();
                res.RepairedPolicyAndSchemaCount = slaFixes;

                if (!workDoc["billing"].IsObject) workDoc["billing"] = JsonNode.NewObject();
                var billing = workDoc["billing"];

                // Stage 2: Prune unknown government concession ports against catalog
                var ports = catalog != null ? catalog.Ports : null;
                if (ports != null && ports.Count > 0 && billing["governments"].IsArray)
                {
                    var knownPorts = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < ports.Count; i++) knownPorts.Add(ports[i].Id);
                    var rawGovs = billing["governments"].AsArray();
                    var kept = JsonNode.NewArray();
                    for (int i = 0; i < rawGovs.Count; i++)
                    {
                        string portId = rawGovs[i].IsObject ? rawGovs[i].Str("port", string.Empty).Trim() : string.Empty;
                        if (!string.IsNullOrEmpty(portId) && !knownPorts.Contains(portId))
                        {
                            res.ReboundCatalogRefsCount++;
                            continue;
                        }
                        kept.Add(rawGovs[i].Clone());
                    }
                    if (res.ReboundCatalogRefsCount > 0)
                        billing["governments"] = kept;
                }

                // Stage 3: Backfill missing scandal copy and empty concessions
                if (string.IsNullOrWhiteSpace(workDoc.Str("scandal_title", string.Empty)))
                {
                    workDoc["scandal_title"] = JsonNode.FromString("The Exchange congestion board");
                    res.MetadataAndConcessionFixesCount++;
                }
                if (string.IsNullOrWhiteSpace(workDoc.Str("scandal_summary", string.Empty)))
                {
                    workDoc["scandal_summary"] = JsonNode.FromString("Published service receipts show that the Malapert Exchange delayed Standard traffic while capacity was available.");
                    res.MetadataAndConcessionFixesCount++;
                }
                var curGovs = billing["governments"].AsArray();
                int validGovCount = 0;
                if (curGovs != null)
                {
                    for (int i = 0; i < curGovs.Count; i++)
                        if (curGovs[i].IsObject) validGovCount++;
                }
                if (validGovCount == 0)
                {
                    string fbPort = ports != null && ports.Count > 0 ? ports[0].Id : "ceres_port";
                    var govArr = JsonNode.NewArray();
                    var g = JsonNode.NewObject();
                    g["port"] = JsonNode.FromString(fbPort);
                    g["institution"] = JsonNode.FromString("freeport_registry");
                    g["government"] = JsonNode.FromString("Port Authority");
                    govArr.Add(g);
                    billing["governments"] = govArr;
                    res.MetadataAndConcessionFixesCount++;
                }

                // Stage 4: Relieve baseline corridor congestion (50 msgs/day @ 1024 B)
                var tp = EstimateRelayDailyThroughput(
                    workDoc, DefaultRelayBaselineMsgs, DefaultRelayBaselineBytes, DefaultRelayBaselinePriPct);
                if (tp.Congested)
                {
                    if (!workDoc["policy"].IsObject) workDoc["policy"] = JsonNode.NewObject();
                    var policy = workDoc["policy"];
                    int periodS = Math.Max(1, policy.Int("window_period_s", 86400));
                    int startS = Math.Max(0, policy.Int("window_start_s", 0));
                    int durS = Math.Max(1, policy.Int("window_duration_s", 3600));
                    int stdDelayS = Math.Max(1, policy.Int("standard_delay_s", 60));
                    int burstUnits = Math.Max(8, policy.Int("burst_units", 8));

                    int maxAvailDur = Math.Max(1, periodS - startS);
                    int targetDur = Math.Min(maxAvailDur, Math.Max(durS, 3600));
                    if (targetDur > durS)
                    {
                        durS = targetDur;
                        policy["window_duration_s"] = JsonNode.FromLong(durS);
                        res.CapacityAndRoleFixesCount++;
                    }
                    if (stdDelayS > durS)
                    {
                        stdDelayS = Math.Max(1, Math.Min(60, durS));
                        policy["standard_delay_s"] = JsonNode.FromLong(stdDelayS);
                        if (policy.Int("deferred_min_s", 7200) <= stdDelayS)
                            policy["deferred_min_s"] = JsonNode.FromLong(stdDelayS + 3600);
                        res.CapacityAndRoleFixesCount++;
                    }
                    int burstWindows = Math.Max(1, durS / stdDelayS);
                    int neededBurst = Math.Max(8, Math.Min(1_000_000, (tp.TotalDailyUnits + burstWindows - 1) / burstWindows));
                    if (burstUnits < neededBurst)
                    {
                        policy["burst_units"] = JsonNode.FromLong(neededBurst);
                        res.CapacityAndRoleFixesCount++;
                    }
                }
            }
            else
            {
                // Stage 1: Metadata defaults
                if (string.IsNullOrWhiteSpace(workDoc.Str("name", string.Empty)))
                {
                    workDoc["name"] = JsonNode.FromString("safe_conduct.ground.v1");
                    res.MetadataAndConcessionFixesCount++;
                }
                if (string.IsNullOrWhiteSpace(workDoc.Str("core", string.Empty)))
                {
                    workDoc["core"] = JsonNode.FromString("tacsim.core.line");
                    res.MetadataAndConcessionFixesCount++;
                }
                if (string.IsNullOrWhiteSpace(workDoc.Str("ground", string.Empty)))
                {
                    workDoc["ground"] = JsonNode.FromString("tacsim.arena.proving_ground");
                    res.MetadataAndConcessionFixesCount++;
                }

                // Stage 2: Rebind unknown escort/carrier units and cargo commodity against catalog
                var units = catalog != null ? catalog.Units : null;
                if (units != null && units.Count > 0)
                {
                    var knownUnits = new HashSet<string>(StringComparer.Ordinal);
                    for (int i = 0; i < units.Count; i++) knownUnits.Add(units[i].UnitId);
                    string escort = workDoc.Str("escort", string.Empty).Trim();
                    string carrier = workDoc.Str("carrier", string.Empty).Trim();
                    if (!knownUnits.Contains(escort))
                    {
                        string picked = knownUnits.Contains("tacsim.unit.line_tank") ? "tacsim.unit.line_tank" : string.Empty;
                        if (string.IsNullOrEmpty(picked))
                        {
                            for (int i = 0; i < units.Count; i++)
                                if (!units[i].IsShip) { picked = units[i].UnitId; break; }
                        }
                        if (string.IsNullOrEmpty(picked)) picked = units[0].UnitId;
                        workDoc["escort"] = JsonNode.FromString(picked);
                        escort = picked;
                        res.ReboundCatalogRefsCount++;
                    }
                    if (!knownUnits.Contains(carrier))
                    {
                        string picked = knownUnits.Contains("tacsim.unit.conduct_carrier") ? "tacsim.unit.conduct_carrier" : string.Empty;
                        if (string.IsNullOrEmpty(picked))
                        {
                            for (int i = 0; i < units.Count; i++)
                                if (units[i].UnitId != escort) { picked = units[i].UnitId; break; }
                        }
                        if (string.IsNullOrEmpty(picked)) picked = units[0].UnitId;
                        workDoc["carrier"] = JsonNode.FromString(picked);
                        res.ReboundCatalogRefsCount++;
                    }
                }

                var goods = catalog != null ? catalog.Goods : null;
                var cargo = workDoc["cargo"];
                if (cargo.IsObject && goods != null && goods.Count > 0)
                {
                    string comm = cargo.Str("commodity", string.Empty).Trim();
                    if (!string.IsNullOrEmpty(comm))
                    {
                        bool found = false;
                        string metalsId = string.Empty;
                        for (int i = 0; i < goods.Count; i++)
                        {
                            if (goods[i].Id == comm) found = true;
                            if (goods[i].Id == "metals") metalsId = "metals";
                        }
                        if (!found)
                        {
                            string picked = !string.IsNullOrEmpty(metalsId) ? metalsId : goods[0].Id;
                            cargo["commodity"] = JsonNode.FromString(picked);
                            res.ReboundCatalogRefsCount++;
                        }
                    }
                }

                // Stage 3: Seed canonical 8 cases if cases array is empty
                var existingCases = new List<string>();
                ContentStudioCatalog.ReadStringList(workDoc["cases"], existingCases);
                if (existingCases.Count == 0)
                {
                    string[] allCases = { "convoy", "escort_threat", "missing_charge", "foreign_charge", "hold_fire", "threat_stop_resume", "blocked_route", "withdraw" };
                    string[] eCases = { "convoy", "escort_threat", "missing_charge", "foreign_charge", "hold_fire", "withdraw" };
                    string[] tCases = { "convoy", "missing_charge", "hold_fire", "threat_stop_resume", "blocked_route", "withdraw" };
                    JsonNode MakeArr(string[] items)
                    {
                        var arr = JsonNode.NewArray();
                        for (int i = 0; i < items.Length; i++) arr.Add(JsonNode.FromString(items[i]));
                        return arr;
                    }
                    workDoc["cases"] = MakeArr(allCases);
                    workDoc["escort_cases"] = MakeArr(eCases);
                    workDoc["transit_cases"] = MakeArr(tCases);
                    res.CapacityAndRoleFixesCount++;
                }

                // Stage 4: Canonical timeout, seeds, cargo stowage/limits & role matrix repair + empty-role guard
                workDoc = RepairProvingConduct(workDoc, catalog, out int conductFixes).Clone();
                res.RepairedPolicyAndSchemaCount = conductFixes;

                var postCases = new List<string>();
                ContentStudioCatalog.ReadStringList(workDoc["cases"], postCases);
                if (postCases.Count > 0)
                {
                    var postEscort = new List<string>();
                    ContentStudioCatalog.ReadStringList(workDoc["escort_cases"], postEscort);
                    var postTransit = new List<string>();
                    ContentStudioCatalog.ReadStringList(workDoc["transit_cases"], postTransit);
                    if (postEscort.Count == 0)
                    {
                        var arr = JsonNode.NewArray(); arr.Add(JsonNode.FromString(postCases[0]));
                        workDoc["escort_cases"] = arr;
                        res.CapacityAndRoleFixesCount++;
                    }
                    if (postTransit.Count == 0)
                    {
                        var arr = JsonNode.NewArray(); arr.Add(JsonNode.FromString(postCases[0]));
                        workDoc["transit_cases"] = arr;
                        res.CapacityAndRoleFixesCount++;
                    }
                }
            }

            res.TotalActions = res.RepairedPolicyAndSchemaCount +
                               res.ReboundCatalogRefsCount +
                               res.CapacityAndRoleFixesCount +
                               res.MetadataAndConcessionFixesCount;
            res.Changed = res.TotalActions > 0;
            res.Doc = res.Changed ? workDoc : doc;
            res.AfterReadiness = AnalyzeSuiteReadiness(res.Doc, mode, catalog);
            res.AfterScore = res.AfterReadiness.ReadinessScore;
            res.AfterGrade = res.AfterReadiness.Grade;
            return res;
        }
    }
}
