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
                AddFinding(rep.Findings, Math.Min(stdDelayS, defMinS) < 0, "INVERTED_DEFERRED_DELAY", $"standard_delay_s ({stdDelayS}s) must be non-negative and below deferred_min_s ({defMinS}s).");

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

        /// <summary>Repair the policy and tariff fields that the server refuses. What it takes stays as it is.</summary>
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
            if (policy.Int("deferred_min_s", 7200) < 0) { policy["deferred_min_s"] = JsonNode.FromLong(stdDelay + 3600); fixes++; }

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

            fixedCount = fixes;
            return fixes > 0 ? next : doc;
        }

        /// <summary>
        /// The fields that the server takes with these values only (`minds/registry/conduct/manifest.rs`).
        /// </summary>
        private const string PinnedConductFields = @"{
            ""format"": 1,
            ""name"": ""safe_conduct.ground.v1"",
            ""maximum_ms"": 120000,
            ""seeds"": [2350, 2351, 2352, 2353, 2354],
            ""roles"": [""Escort"", ""Transit""],
            ""cases"": [""convoy"", ""escort_threat"", ""missing_charge"", ""foreign_charge"", ""hold_fire"", ""threat_stop_resume"", ""blocked_route"", ""withdraw""],
            ""escort_cases"": [""convoy"", ""escort_threat"", ""missing_charge"", ""foreign_charge"", ""hold_fire"", ""withdraw""],
            ""transit_cases"": [""convoy"", ""missing_charge"", ""hold_fire"", ""threat_stop_resume"", ""blocked_route"", ""withdraw""]
        }";

        /// <summary>The server's limit on the lots of a conduct cargo (`minds/registry/conduct/cargo.rs`).</summary>
        private const int MaxConductCargoQty = 1000;

        private static List<KeyValuePair<string, JsonNode>> ChangedPinnedFields(JsonNode doc)
        {
            var changed = new List<KeyValuePair<string, JsonNode>>();
            foreach (var field in JsonNode.Parse(PinnedConductFields).AsObject())
                if (!string.Equals(doc[field.Key].ToJson(), field.Value.ToJson(), StringComparison.Ordinal)) changed.Add(field);
            return changed;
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
            if (cargo.IsObject && (rawQty <= 0 || rawQty > MaxConductCargoQty))
                AddFinding(rep.Findings, true, "INVALID_CARGO_QTY", $"Cargo quantity ({rawQty}) must lie within 1..={MaxConductCargoQty}.");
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

            foreach (var field in ChangedPinnedFields(doc))
                AddFinding(rep.Findings, true, "PINNED_CONDUCT_FIELD", $"The server takes {field.Key} only as {field.Value.ToJson()}.");

            CountScore(rep.Findings, out rep.ErrorCount, out rep.WarningCount, out rep.ConductScore, 18, 8);
            return rep;
        }

        /// <summary>
        /// Repair the conduct fields that the server refuses. The units, the core, the ground, and which
        /// commodity rides under which limits are the author's.
        /// </summary>
        public static JsonNode RepairProvingConduct(JsonNode doc, out int fixedCount)
        {
            fixedCount = 0;
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            foreach (var field in ChangedPinnedFields(doc))
            {
                next[field.Key] = field.Value;
                fixedCount++;
            }
            var cargo = next["cargo"];
            if (cargo.IsObject)
            {
                int qty = cargo.Int("quantity", 0);
                if (qty <= 0 || qty > MaxConductCargoQty)
                {
                    cargo["quantity"] = JsonNode.FromLong(qty <= 0 ? 1 : MaxConductCargoQty);
                    fixedCount++;
                }
                int grade = cargo.Int("grade", 0);
                if (cargo["grade"].IsNumber && (grade < 0 || grade > 100))
                {
                    cargo["grade"] = JsonNode.FromLong(Math.Max(0, Math.Min(100, grade)));
                    fixedCount++;
                }
            }
            return fixedCount > 0 ? next : doc;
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

        /// <summary>Put back the shipped convoy: its units, core and cargo, and every field that the server fixes.</summary>
        public static JsonNode ApplyStandardConvoy(JsonNode doc)
        {
            if (doc == null || !doc.IsObject) return doc;
            var next = doc.Clone();
            foreach (var field in ChangedPinnedFields(doc)) next[field.Key] = field.Value;
            next["escort"] = JsonNode.FromString("tacsim.unit.line_tank");
            next["carrier"] = JsonNode.FromString("tacsim.unit.conduct_carrier");
            next["core"] = JsonNode.FromString("tacsim.core.line");
            next["cargo"] = JsonNode.Parse(@"{
                ""compartment"": ""cargo"", ""accepts"": [""stow.bulk""],
                ""limits"": { ""si.mass_kg"": 2000, ""si.volume_l"": 4000 },
                ""commodity"": ""metals"", ""quantity"": 1, ""grade"": 50
            }");
            return next;
        }

        // =========================================================================
        // Relay Service & Proving Conduct advice score, and the healer (PR 215, Engine #97)
        // =========================================================================

        public sealed class StudioRelayConductReadinessFinding
        {
            public bool IsError;
            public string Code = string.Empty;
            public string Message = string.Empty;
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
            public int TotalActions;
            public StudioRelayConductSuiteReadinessReport BeforeReadiness;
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
                    });
                }

                if (relayRep.GovernmentCount == 0)
                {
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = true,
                        Code = "MISSING_GOV_CONCESSIONS",
                        Message = "Relay billing declares zero port government concessions.",
                    });
                }

                string title = doc != null && doc.IsObject ? doc.Str("scandal_title", string.Empty).Trim() : string.Empty;
                string summary = doc != null && doc.IsObject ? doc.Str("scandal_summary", string.Empty).Trim() : string.Empty;
                if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(summary))
                {
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = true,
                        Code = "MISSING_SCANDAL_COPY",
                        Message = "Relay board scandal_title or scandal_summary copy is blank.",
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

                for (int i = 0; i < conductAudit.Findings.Count; i++)
                {
                    var f = conductAudit.Findings[i];
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = f.IsError,
                        Code = f.Code,
                        Message = f.Message,
                    });
                }

                string core = doc != null && doc.IsObject ? doc.Str("core", string.Empty).Trim() : string.Empty;
                string ground = doc != null && doc.IsObject ? doc.Str("ground", string.Empty).Trim() : string.Empty;
                if (string.IsNullOrEmpty(core) || string.IsNullOrEmpty(ground))
                {
                    rep.Findings.Add(new StudioRelayConductReadinessFinding
                    {
                        IsError = true,
                        Code = "MISSING_CONDUCT_METADATA",
                        Message = "Proving conduct requires non-empty core and ground identifiers.",
                    });
                }
            }

            int errs = 0;
            int warns = 0;
            for (int i = 0; i < rep.Findings.Count; i++)
            {
                if (rep.Findings[i].IsError) errs++;
                else warns++;
            }
            rep.TotalErrors = errs;
            rep.TotalWarnings = warns;
            if (mode == "relay_service") RepairRelayServiceSla(doc, out rep.AutoFixableCount);
            else RepairProvingConduct(doc, out rep.AutoFixableCount);
            rep.ReadinessScore = Math.Max(0, 100 - errs * 15 - warns * 6);
            rep.Grade = GradeFromReadinessScore(rep.ReadinessScore);
            rep.ReadyForRelease = errs == 0 && rep.ReadinessScore >= 80;

            rep.NextPriorityAction = rep.Findings.Count == 0
                ? "No fault found. The server's Check decides."
                : rep.AutoFixableCount > 0
                    ? $"The heal can repair {rep.AutoFixableCount} field(s) that the server refuses."
                    : $"Review {rep.Findings.Count} finding(s).";

            return rep;
        }

        /// <summary>Heal either file: only what the server refuses. A file that it takes comes back as it is.</summary>
        public static StudioRelayConductSuiteHealResult HealSuite(
            JsonNode doc,
            string suiteKind,
            ContentStudioCatalog catalog = null)
        {
            var before = AnalyzeSuiteReadiness(doc, suiteKind, catalog);
            var healed = before.SuiteKind == "relay_service"
                ? RepairRelayServiceSla(doc, out int fixedCount)
                : RepairProvingConduct(doc, out fixedCount);
            return new StudioRelayConductSuiteHealResult
            {
                SuiteKind = before.SuiteKind,
                Doc = healed,
                Changed = fixedCount > 0,
                TotalActions = fixedCount,
                BeforeReadiness = before,
                AfterReadiness = AnalyzeSuiteReadiness(healed, suiteKind, catalog),
            };
        }
    }
}
