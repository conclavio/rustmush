// Pure C# parity Relay Service Tariff / Congestion SLA Analyzer and
// Safe-Conduct Convoy Escort & Transit Matrix Analyzer
// (parity with web relay-conduct-studio.ts, Content Studio PR 32).
using System;
using System.Collections.Generic;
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
            rep.WindowDutyCyclePct = Math.Round((durS / (double)periodS) * 100.0, 2);

            double rStd = retail.IsObject ? Math.Max(0.0, retail.Double("standard_minor", 100.0)) : 100.0;
            double rPri = retail.IsObject ? Math.Max(0.0, retail.Double("priority_minor", 500.0)) : 500.0;
            double bStd = tariff != null && tariff.IsObject ? Math.Max(0.0, tariff.Double("standard_minor", 2500.0)) : 2500.0;
            double bPri = tariff != null && tariff.IsObject ? Math.Max(0.0, tariff.Double("priority_minor", 10000.0)) : 10000.0;
            double bSov = tariff != null && tariff.IsObject ? Math.Max(0.0, tariff.Double("sovereign_minor", 50000.0)) : 50000.0;

            rep.RetailStandardCr = Math.Round(rStd / 100.0, 2);
            rep.RetailPriorityCr = Math.Round(rPri / 100.0, 2);
            rep.BillingStandardCr = Math.Round(bStd / 100.0, 2);
            rep.BillingPriorityCr = Math.Round(bPri / 100.0, 2);
            rep.BillingSovereignCr = Math.Round(bSov / 100.0, 2);

            rep.SampleUnits = rep.BytesPerUnit > 0 ? Math.Max(1, (int)Math.Ceiling(Math.Max(1, sampleBytes) / (double)rep.BytesPerUnit)) : 0;
            rep.SampleFitsBurst = rep.SampleUnits <= rep.BurstUnits;

            var govs = billing.IsObject ? billing["governments"].AsArray() : null;
            rep.GovernmentCount = govs != null ? govs.Count : 0;

            if (rep.BytesPerUnit <= 0) rep.Warnings.Add("bytes_per_unit must be positive.");
            if (durS > periodS) rep.Warnings.Add("window_duration_s exceeds window_period_s.");
            if (rPri < rStd) rep.Warnings.Add("Retail priority tariff is below standard tariff.");
            if (bPri < bStd || bSov < bPri) rep.Warnings.Add("Billing tariff ladder must satisfy standard <= priority <= sovereign.");
            return rep;
        }

        public static StudioProvingConductReport AnalyzeProvingConduct(JsonNode doc)
        {
            var rep = new StudioProvingConductReport();
            if (doc == null || !doc.IsObject) return rep;

            rep.Name = doc.Str("name", "safe_conduct");
            rep.EscortUnit = doc.Str("escort", string.Empty);
            rep.CarrierUnit = doc.Str("carrier", string.Empty);
            rep.MaximumS = (int)Math.Round(doc.Int("maximum_ms", 0) / 1000.0);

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
    }
}
