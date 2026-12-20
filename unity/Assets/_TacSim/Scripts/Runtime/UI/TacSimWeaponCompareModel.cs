// Pure DOM-free Weapon Role Presets & Side-by-Side Hit-Probability Curve Comparison
// engine for Unity Content Studio (1:1 parity with web/src/lib/content/weapon-compare.ts).
using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class StudioWeaponRolePreset
    {
        public string Id = string.Empty;
        public string Label = string.Empty;
        public string Delivery = "direct";
        public long CycleMs = 10000L;
        public long BurstRounds = 1L;
        public long MuzzleSpeedCms = 140000L;
        public long HeatPerShot = 14L;
        public (int MaxRangeM, int DispersionMrad)[] Bands = Array.Empty<(int, int)>();
    }

    public sealed class StudioWeaponCurveSample
    {
        public int RangeM;
        public int LeftHitPct;
        public int RightHitPct;
        public bool LeftInRange;
        public bool RightInRange;
    }

    public sealed class StudioWeaponComparisonReport
    {
        public string LeftLabel = string.Empty;
        public string RightLabel = string.Empty;
        public double TargetWidthM = 3.5;
        public int MaxChartRangeM;
        public int LeftMaxRangeM;
        public int RightMaxRangeM;
        public double LeftRpm;
        public double RightRpm;
        public double LeftHeatPerMin;
        public double RightHeatPerMin;
        public int LeftHit500;
        public int RightHit500;
        public int LeftHit1000;
        public int RightHit1000;
        public int LeftHit1500;
        public int RightHit1500;
        public int LeftAvgHitPct;
        public int RightAvgHitPct;
        public readonly List<StudioWeaponCurveSample> Samples = new List<StudioWeaponCurveSample>();
    }

    public static class TacSimWeaponCompareModel
    {
        public static readonly StudioWeaponRolePreset[] RolePresets =
        {
            new StudioWeaponRolePreset
            {
                Id = "tank_cannon", Label = "Main Tank Cannon", Delivery = "direct",
                CycleMs = 10000, BurstRounds = 1, MuzzleSpeedCms = 140000, HeatPerShot = 14,
                Bands = new[] { (400, 2), (1400, 5), (2200, 9) },
            },
            new StudioWeaponRolePreset
            {
                Id = "autocannon", Label = "Rapid Autocannon", Delivery = "direct",
                CycleMs = 5000, BurstRounds = 4, MuzzleSpeedCms = 110000, HeatPerShot = 8,
                Bands = new[] { (500, 4), (1200, 8), (1800, 14) },
            },
            new StudioWeaponRolePreset
            {
                Id = "beam_laser", Label = "Tactical Pulse Laser", Delivery = "beam",
                CycleMs = 5000, BurstRounds = 1, MuzzleSpeedCms = 0, HeatPerShot = 22,
                Bands = new[] { (600, 1), (1500, 3), (2500, 6) },
            },
            new StudioWeaponRolePreset
            {
                Id = "sniper_rail", Label = "Long-Range Railgun", Delivery = "direct",
                CycleMs = 15000, BurstRounds = 1, MuzzleSpeedCms = 240000, HeatPerShot = 28,
                Bands = new[] { (1000, 1), (2200, 2), (3200, 4) },
            },
            new StudioWeaponRolePreset
            {
                Id = "coax_mg", Label = "Coaxial MG", Delivery = "direct",
                CycleMs = 5000, BurstRounds = 6, MuzzleSpeedCms = 85000, HeatPerShot = 3,
                Bands = new[] { (300, 6), (800, 12) },
            },
        };

        public static readonly StudioWeaponRolePreset[] ShippedBenchmarks =
        {
            new StudioWeaponRolePreset
            {
                Id = "tacsim.weapon.cannon_105", Label = "105 mm Cannon (Doc 49)", Delivery = "direct",
                CycleMs = 10000, BurstRounds = 1, MuzzleSpeedCms = 140000, HeatPerShot = 14,
                Bands = new[] { (1000, 2), (2000, 6) },
            },
            new StudioWeaponRolePreset
            {
                Id = "tacsim.weapon.autocannon_30", Label = "30 mm Autocannon (Doc 49)", Delivery = "direct",
                CycleMs = 5000, BurstRounds = 3, MuzzleSpeedCms = 110000, HeatPerShot = 6,
                Bands = new[] { (800, 5), (1500, 10) },
            },
            new StudioWeaponRolePreset
            {
                Id = "tacsim.weapon.laser_mk1", Label = "Pulse Laser Mk1 (Doc 49)", Delivery = "beam",
                CycleMs = 5000, BurstRounds = 1, MuzzleSpeedCms = 0, HeatPerShot = 20,
                Bands = new[] { (1200, 2), (2400, 4) },
            },
            new StudioWeaponRolePreset
            {
                Id = "tacsim.weapon.mg_coax", Label = "Coaxial MG (Doc 49)", Delivery = "direct",
                CycleMs = 5000, BurstRounds = 6, MuzzleSpeedCms = 85000, HeatPerShot = 2,
                Bands = new[] { (400, 8), (800, 16) },
            },
            new StudioWeaponRolePreset
            {
                Id = "tacsim.weapon.missile_lr", Label = "Long-Range Missile (Doc 49)", Delivery = "direct",
                CycleMs = 30000, BurstRounds = 1, MuzzleSpeedCms = 60000, HeatPerShot = 0,
                Bands = new[] { (600, 12), (3000, 2) },
            },
        };

        private static JsonNode BuildBandsNode((int MaxRangeM, int DispersionMrad)[] bands)
        {
            var arr = JsonNode.NewArray();
            for (int i = 0; i < bands.Length; i++)
            {
                var row = JsonNode.NewObject();
                row["max_range_cm"] = JsonNode.FromLong(bands[i].MaxRangeM * 100L);
                row["dispersion_mrad"] = JsonNode.FromLong(bands[i].DispersionMrad);
                arr.Add(row);
            }
            return arr;
        }

        private static JsonNode PresetToDef(StudioWeaponRolePreset preset)
        {
            var def = JsonNode.NewObject();
            def["label"] = JsonNode.FromString(preset.Label);
            def["delivery"] = JsonNode.FromString(preset.Delivery);
            def["cycle_ms"] = JsonNode.FromLong(preset.CycleMs);
            def["burst_rounds"] = JsonNode.FromLong(preset.BurstRounds);
            def["muzzle_speed_cms"] = JsonNode.FromLong(preset.MuzzleSpeedCms);
            def["heat_per_shot"] = JsonNode.FromLong(preset.HeatPerShot);
            def["bands"] = BuildBandsNode(preset.Bands);
            return def;
        }

        public static JsonNode ApplyWeaponRolePreset(JsonNode doc, string entryId, string presetId)
        {
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(entryId) || string.IsNullOrWhiteSpace(presetId))
                return doc;
            StudioWeaponRolePreset preset = null;
            for (int i = 0; i < RolePresets.Length; i++)
            {
                if (string.Equals(RolePresets[i].Id, presetId, StringComparison.Ordinal))
                {
                    preset = RolePresets[i];
                    break;
                }
            }
            if (preset == null) return doc;
            var entries = doc["entries"];
            if (!entries.IsObject || !entries.ContainsKey(entryId)) return doc;
            var entry = entries[entryId];
            if (!entry.IsObject || entry.Str("kind", string.Empty) != "weapon" || !entry["def"].IsObject)
                return doc;

            var nextDef = entry["def"].Clone();
            nextDef["delivery"] = JsonNode.FromString(preset.Delivery);
            nextDef["cycle_ms"] = JsonNode.FromLong(preset.CycleMs);
            nextDef["burst_rounds"] = JsonNode.FromLong(preset.BurstRounds);
            nextDef["muzzle_speed_cms"] = JsonNode.FromLong(preset.MuzzleSpeedCms);
            nextDef["heat_per_shot"] = JsonNode.FromLong(preset.HeatPerShot);
            nextDef["bands"] = BuildBandsNode(preset.Bands);
            return TacSimContentStudioModel.UpdateRulesPackEntryDef(doc, entryId, nextDef);
        }

        public static (bool inRange, int hitPct) EvaluateWeaponHitAtRange(JsonNode def, double rangeM, double targetWidthM = 3.5)
        {
            var b = TacSimContentStudioModel.ComputeWeaponBallistics(def);
            if (b.Bands.Count == 0 || rangeM > b.MaxRangeM)
                return (false, 0);
            double disp = b.Bands[b.Bands.Count - 1].DispersionMrad;
            for (int i = 0; i < b.Bands.Count; i++)
            {
                if (rangeM <= b.Bands[i].MaxRangeM)
                {
                    disp = b.Bands[i].DispersionMrad;
                    break;
                }
            }
            return (true, TacSimComponentStudioModel.ComputeEngineHitProbPct(rangeM, disp, targetWidthM));
        }

        public static StudioWeaponComparisonReport CompareWeaponDefs(
            JsonNode leftDef,
            string leftLabel,
            string compareTargetId,
            JsonNode packDoc = null,
            double targetWidthM = 3.5)
        {
            JsonNode rightDef = null;
            string rightLabel = compareTargetId ?? string.Empty;

            if (packDoc != null && packDoc.IsObject && packDoc["entries"].IsObject && !string.IsNullOrEmpty(compareTargetId) && packDoc["entries"].ContainsKey(compareTargetId))
            {
                var sibling = packDoc["entries"][compareTargetId];
                if (sibling.IsObject && sibling.Str("kind", string.Empty) == "weapon" && sibling["def"].IsObject)
                {
                    rightDef = sibling["def"];
                    rightLabel = rightDef.Str("label", compareTargetId);
                }
            }
            if (rightDef == null)
            {
                StudioWeaponRolePreset bench = ShippedBenchmarks[0];
                for (int i = 0; i < ShippedBenchmarks.Length; i++)
                {
                    if (string.Equals(ShippedBenchmarks[i].Id, compareTargetId, StringComparison.Ordinal))
                    {
                        bench = ShippedBenchmarks[i];
                        break;
                    }
                }
                rightDef = PresetToDef(bench);
                rightLabel = bench.Label;
            }

            var leftB = TacSimContentStudioModel.ComputeWeaponBallistics(leftDef);
            var rightB = TacSimContentStudioModel.ComputeWeaponBallistics(rightDef);
            double leftHeatMin = TacSimComponentStudioModel.ComputeWeaponHeatPerMinute(leftDef);
            double rightHeatMin = TacSimComponentStudioModel.ComputeWeaponHeatPerMinute(rightDef);
            int maxChartRangeM = Math.Max(500, Math.Max((int)Math.Round(leftB.MaxRangeM, MidpointRounding.AwayFromZero), (int)Math.Round(rightB.MaxRangeM, MidpointRounding.AwayFromZero)));

            var report = new StudioWeaponComparisonReport
            {
                LeftLabel = string.IsNullOrWhiteSpace(leftLabel) ? "Active Weapon" : leftLabel,
                RightLabel = rightLabel,
                TargetWidthM = targetWidthM,
                MaxChartRangeM = maxChartRangeM,
                LeftMaxRangeM = (int)Math.Round(leftB.MaxRangeM, MidpointRounding.AwayFromZero),
                RightMaxRangeM = (int)Math.Round(rightB.MaxRangeM, MidpointRounding.AwayFromZero),
                LeftRpm = leftB.RoundsPerMinute,
                RightRpm = rightB.RoundsPerMinute,
                LeftHeatPerMin = leftHeatMin,
                RightHeatPerMin = rightHeatMin,
                LeftHit500 = EvaluateWeaponHitAtRange(leftDef, 500.0, targetWidthM).hitPct,
                RightHit500 = EvaluateWeaponHitAtRange(rightDef, 500.0, targetWidthM).hitPct,
                LeftHit1000 = EvaluateWeaponHitAtRange(leftDef, 1000.0, targetWidthM).hitPct,
                RightHit1000 = EvaluateWeaponHitAtRange(rightDef, 1000.0, targetWidthM).hitPct,
                LeftHit1500 = EvaluateWeaponHitAtRange(leftDef, 1500.0, targetWidthM).hitPct,
                RightHit1500 = EvaluateWeaponHitAtRange(rightDef, 1500.0, targetWidthM).hitPct,
            };

            const int sampleCount = 8;
            int leftSum = 0, leftIn = 0, rightSum = 0, rightIn = 0;
            for (int i = 0; i < sampleCount; i++)
            {
                int rangeM = (int)Math.Round(100.0 + ((maxChartRangeM - 100.0) * i) / (sampleCount - 1), MidpointRounding.AwayFromZero);
                var l = EvaluateWeaponHitAtRange(leftDef, rangeM, targetWidthM);
                var r = EvaluateWeaponHitAtRange(rightDef, rangeM, targetWidthM);
                if (l.inRange) { leftSum += l.hitPct; leftIn++; }
                if (r.inRange) { rightSum += r.hitPct; rightIn++; }
                report.Samples.Add(new StudioWeaponCurveSample
                {
                    RangeM = rangeM,
                    LeftHitPct = l.hitPct,
                    RightHitPct = r.hitPct,
                    LeftInRange = l.inRange,
                    RightInRange = r.inRange,
                });
            }
            report.LeftAvgHitPct = leftIn > 0 ? (int)Math.Round(leftSum / (double)leftIn, MidpointRounding.AwayFromZero) : 0;
            report.RightAvgHitPct = rightIn > 0 ? (int)Math.Round(rightSum / (double)rightIn, MidpointRounding.AwayFromZero) : 0;
            return report;
        }

        public const int ThermalCeilingHeat = 60;
        public const int ThermalDissipationPerMin = 120;
        public static readonly int[] CanonicalRangesM = { 250, 500, 1000, 1500, 2000 };

        public sealed class StudioWeaponRangeThroughputSample
        {
            public int RangeM;
            public bool InRange;
            public int HitPct;
            public double EffectiveHitsPerMin;
        }

        public sealed class StudioWeaponBenchmarkPeerRow
        {
            public string Id = string.Empty;
            public string Label = string.Empty;
            public string Delivery = "direct";
            public int MaxRangeM;
            public int SustainedRoundsPerMin;
            public double ThermalDutyCyclePct;
            public double CompositeEffectiveHitsPerMin;
            public double SimilarityDistance;
        }

        public sealed class StudioWeaponThermalEnvelopeReport
        {
            public string Delivery = "direct";
            public int CycleMs;
            public int BurstRounds;
            public int HeatPerShot;
            public int HeatPerPull;
            public int MaxRangeM;
            public int TheoreticalPullsPerMin;
            public int TheoreticalRoundsPerMin;
            public int SustainedPullsPerMin;
            public int SustainedRoundsPerMin;
            public double ThermalDutyCyclePct;
            public int OverheatLockoutsPerMin;
            public double PeakHeat;
            public bool SinglePullLockout;
            public string ThermalStatus = "sustainable";
            public int OptimalRangeM;
            public double CompositeEffectiveHitsPerMin;
            public readonly List<StudioWeaponRangeThroughputSample> RangeSamples = new List<StudioWeaponRangeThroughputSample>();
            public readonly List<StudioWeaponBenchmarkPeerRow> Peers = new List<StudioWeaponBenchmarkPeerRow>();
            public string ClosestBenchmarkId = string.Empty;
            public string ClosestBenchmarkLabel = string.Empty;
            public double ThroughputRatioVsPeerPct = 100.0;
            public int BalanceScore = 100;
            public string BalanceGrade = "A";
            public bool NeedsThermalTuning;
        }

        public sealed class StudioWeaponThermalTuneResult
        {
            public bool Tuned;
            public string Mode = "preserve_cadence";
            public int PreviousHeatPerShot;
            public int NextHeatPerShot;
            public int PreviousCycleMs;
            public int NextCycleMs;
            public double DutyCycleBeforePct = 100.0;
            public double DutyCycleAfterPct = 100.0;
        }

        private static StudioWeaponThermalEnvelopeReport SimulateCoreThermalEnvelope(JsonNode def, double targetWidthM)
        {
            var rep = new StudioWeaponThermalEnvelopeReport();
            string rawDelivery = def != null && def.IsObject ? def.Str("delivery", "direct").Trim() : "direct";
            rep.Delivery = string.Equals(rawDelivery, "beam", StringComparison.Ordinal) ? "beam" : "direct";
            long rawCycle = def != null && def.IsObject ? def.Long("cycle_ms", 10000L) : 10000L;
            rep.CycleMs = rawCycle > 0L ? (int)rawCycle : 10000;
            long rawBurst = def != null && def.IsObject ? def.Long("burst_rounds", 1L) : 1L;
            rep.BurstRounds = rawBurst > 0L ? (int)rawBurst : 1;
            long rawHeat = def != null && def.IsObject ? def.Long("heat_per_shot", 0L) : 0L;
            rep.HeatPerShot = rawHeat >= 0L ? (int)rawHeat : 0;
            rep.HeatPerPull = rep.HeatPerShot * rep.BurstRounds;

            long simCycleMs = Math.Max(500L, rep.CycleMs);
            const long windowMs = 60000L;
            const long ceilingM = ThermalCeilingHeat * 1000L;
            long heatPerPullM = rep.HeatPerPull * 1000L;

            rep.TheoreticalPullsPerMin = (int)((windowMs - 1L) / simCycleMs) + 1;
            rep.TheoreticalRoundsPerMin = rep.TheoreticalPullsPerMin * rep.BurstRounds;
            rep.SinglePullLockout = heatPerPullM > ceilingM;

            int pulls = 0;
            int lockouts = 0;
            long peakHeatM = 0L;
            if (!rep.SinglePullLockout)
            {
                long tMs = 0L;
                long heatM = 0L;
                while (tMs < windowMs)
                {
                    if (heatM + heatPerPullM <= ceilingM)
                    {
                        pulls++;
                        heatM += heatPerPullM;
                        if (heatM > peakHeatM) peakHeatM = heatM;
                        tMs += simCycleMs;
                        heatM = Math.Max(0L, heatM - simCycleMs * 2L);
                    }
                    else
                    {
                        lockouts++;
                        long excessM = heatM + heatPerPullM - ceilingM;
                        long waitMs = (excessM + 1L) / 2L;
                        tMs += waitMs;
                        heatM = Math.Max(0L, heatM - waitMs * 2L);
                    }
                }
            }

            rep.SustainedPullsPerMin = pulls;
            rep.SustainedRoundsPerMin = pulls * rep.BurstRounds;
            rep.ThermalDutyCyclePct = rep.TheoreticalPullsPerMin > 0
                ? Math.Round((pulls / (double)rep.TheoreticalPullsPerMin) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 0.0;
            rep.OverheatLockoutsPerMin = lockouts;
            rep.PeakHeat = Math.Round(peakHeatM / 1000.0, 1, MidpointRounding.AwayFromZero);
            rep.ThermalStatus = rep.SinglePullLockout
                ? "lockout"
                : rep.ThermalDutyCyclePct < 100.0 ? "throttled" : "sustainable";

            var bal = TacSimContentStudioModel.ComputeWeaponBallistics(def);
            rep.MaxRangeM = (int)Math.Round(bal.MaxRangeM, MidpointRounding.AwayFromZero);

            double hitsSum = 0.0;
            int bestRange50 = 0;
            int bestEffRange = 0;
            double bestEffVal = 0.0;
            for (int i = 0; i < CanonicalRangesM.Length; i++)
            {
                int rangeM = CanonicalRangesM[i];
                var ev = EvaluateWeaponHitAtRange(def, rangeM, targetWidthM);
                double eff = Math.Round(rep.SustainedRoundsPerMin * (ev.hitPct / 100.0), 1, MidpointRounding.AwayFromZero);
                hitsSum += eff;
                if (ev.inRange && ev.hitPct >= 50) bestRange50 = rangeM;
                if (eff > bestEffVal || (eff == bestEffVal && eff > 0.0 && rangeM > bestEffRange))
                {
                    bestEffVal = eff;
                    bestEffRange = rangeM;
                }
                rep.RangeSamples.Add(new StudioWeaponRangeThroughputSample
                {
                    RangeM = rangeM,
                    InRange = ev.inRange,
                    HitPct = ev.hitPct,
                    EffectiveHitsPerMin = eff,
                });
            }
            rep.CompositeEffectiveHitsPerMin = Math.Round(hitsSum / CanonicalRangesM.Length, 1, MidpointRounding.AwayFromZero);
            rep.OptimalRangeM = bestRange50 > 0 ? bestRange50 : bestEffRange;
            return rep;
        }

        public static StudioWeaponThermalEnvelopeReport AnalyzeThermalEnvelope(JsonNode def, double targetWidthM = 3.5)
        {
            var rep = SimulateCoreThermalEnvelope(def, targetWidthM);
            for (int i = 0; i < ShippedBenchmarks.Length; i++)
            {
                var bench = ShippedBenchmarks[i];
                var bSim = SimulateCoreThermalEnvelope(PresetToDef(bench), targetWidthM);
                double deliveryPenalty = string.Equals(bSim.Delivery, rep.Delivery, StringComparison.Ordinal) ? 0.0 : 1.0;
                double rangeDiff = Math.Abs(rep.MaxRangeM - bSim.MaxRangeM) / 1000.0;
                double burstDiff = Math.Abs(rep.BurstRounds - bSim.BurstRounds) / 4.0;
                double cycleDiff = Math.Abs(rep.CycleMs - bSim.CycleMs) / 10000.0;
                double simDist = Math.Round(deliveryPenalty + rangeDiff + burstDiff + cycleDiff, 2, MidpointRounding.AwayFromZero);
                rep.Peers.Add(new StudioWeaponBenchmarkPeerRow
                {
                    Id = bench.Id,
                    Label = bench.Label,
                    Delivery = bSim.Delivery,
                    MaxRangeM = bSim.MaxRangeM,
                    SustainedRoundsPerMin = bSim.SustainedRoundsPerMin,
                    ThermalDutyCyclePct = bSim.ThermalDutyCyclePct,
                    CompositeEffectiveHitsPerMin = bSim.CompositeEffectiveHitsPerMin,
                    SimilarityDistance = simDist,
                });
            }
            rep.Peers.Sort((a, b) =>
            {
                int c = a.SimilarityDistance.CompareTo(b.SimilarityDistance);
                return c != 0 ? c : string.CompareOrdinal(a.Id, b.Id);
            });

            var closest = rep.Peers[0];
            rep.ClosestBenchmarkId = closest.Id;
            rep.ClosestBenchmarkLabel = closest.Label;
            rep.ThroughputRatioVsPeerPct = closest.CompositeEffectiveHitsPerMin > 0.0
                ? Math.Round((rep.CompositeEffectiveHitsPerMin / closest.CompositeEffectiveHitsPerMin) * 100.0, 1, MidpointRounding.AwayFromZero)
                : 100.0;

            int penalty = 0;
            if (rep.SinglePullLockout)
                penalty += 50;
            else if (rep.ThermalDutyCyclePct < 100.0)
                penalty += Math.Min(35, (int)Math.Round((100.0 - rep.ThermalDutyCyclePct) * 0.5, MidpointRounding.AwayFromZero));
            if (rep.CycleMs < 5000) penalty += 25;
            if (rep.MaxRangeM <= 0) penalty += 30;
            if (rep.ThroughputRatioVsPeerPct > 160.0 || rep.ThroughputRatioVsPeerPct < 50.0)
                penalty += Math.Min(20, (int)Math.Round(Math.Abs(rep.ThroughputRatioVsPeerPct - 100.0) * 0.2, MidpointRounding.AwayFromZero));

            rep.BalanceScore = Math.Max(0, Math.Min(100, 100 - penalty));
            rep.BalanceGrade = rep.BalanceScore >= 90 ? "A" : rep.BalanceScore >= 75 ? "B" : rep.BalanceScore >= 60 ? "C" : rep.BalanceScore >= 40 ? "D" : "F";
            rep.NeedsThermalTuning = rep.SinglePullLockout || rep.ThermalDutyCyclePct < 100.0 || rep.CycleMs < 5000;
            return rep;
        }

        public static JsonNode AutoTuneThermalEnvelope(
            JsonNode doc,
            string entryId,
            out StudioWeaponThermalTuneResult result,
            string mode = "preserve_cadence")
        {
            string normMode = string.Equals(mode, "preserve_heat_per_shot", StringComparison.Ordinal)
                ? "preserve_heat_per_shot"
                : "preserve_cadence";
            result = new StudioWeaponThermalTuneResult { Mode = normMode };
            if (doc == null || !doc.IsObject || string.IsNullOrWhiteSpace(entryId)) return doc;
            var entries = doc["entries"];
            if (!entries.IsObject || !entries.ContainsKey(entryId)) return doc;
            var existing = entries[entryId];
            if (!existing.IsObject || existing.Str("kind", string.Empty) != "weapon" || !existing["def"].IsObject)
                return doc;

            var prevDef = existing["def"];
            var before = AnalyzeThermalEnvelope(prevDef);
            int prevCycleMs = before.CycleMs;
            int prevHeat = before.HeatPerShot;
            int burst = Math.Max(1, before.BurstRounds);

            int nextCycleMs = prevCycleMs < 5000 ? 5000 : prevCycleMs;
            int nextHeat = prevHeat;

            if (nextHeat * burst > ThermalCeilingHeat || (long)nextHeat * burst * 500L > nextCycleMs)
            {
                if (normMode == "preserve_cadence")
                {
                    int maxPullHeat = Math.Min(ThermalCeilingHeat, nextCycleMs / 500);
                    int candidateHeat = maxPullHeat / burst;
                    if (candidateHeat >= 1)
                    {
                        nextHeat = candidateHeat;
                    }
                    else
                    {
                        nextHeat = 1;
                        nextCycleMs = Math.Max(5000, burst * 500);
                    }
                }
                else
                {
                    if (nextHeat * burst > ThermalCeilingHeat)
                        nextHeat = Math.Max(1, ThermalCeilingHeat / burst);
                    long minNeededMs = (long)nextHeat * burst * 500L;
                    long quantizedMs = ((minNeededMs + 499L) / 500L) * 500L;
                    nextCycleMs = (int)Math.Max(nextCycleMs, Math.Max(5000L, quantizedMs));
                }
            }

            result.PreviousHeatPerShot = prevHeat;
            result.NextHeatPerShot = nextHeat;
            result.PreviousCycleMs = prevCycleMs;
            result.NextCycleMs = nextCycleMs;
            result.DutyCycleBeforePct = before.ThermalDutyCyclePct;
            result.DutyCycleAfterPct = before.ThermalDutyCyclePct;

            bool rawCycleEqual = prevDef.ContainsKey("cycle_ms") && prevDef.Long("cycle_ms", -1L) == nextCycleMs;
            bool rawHeatEqual = prevDef.ContainsKey("heat_per_shot") && prevDef.Long("heat_per_shot", -1L) == nextHeat;
            if (rawCycleEqual && rawHeatEqual) return doc;

            var nextDef = prevDef.Clone();
            nextDef["cycle_ms"] = JsonNode.FromLong(nextCycleMs);
            nextDef["heat_per_shot"] = JsonNode.FromLong(nextHeat);
            var updatedDoc = TacSimContentStudioModel.UpdateRulesPackEntryDef(doc, entryId, nextDef);
            var after = AnalyzeThermalEnvelope(nextDef);
            result.Tuned = true;
            result.DutyCycleAfterPct = after.ThermalDutyCyclePct;
            return updatedDoc;
        }
    }
}
