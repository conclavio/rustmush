using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimResourceToolAuditTests
    {
        [Test]
        public void ResourceTableAudit_FlagsDuplicatesAndOrphans_AndNormalizesCodes()
        {
            var doc = JsonNode.Parse(@"{
                ""version"": 1,
                ""resources"": [
                    { ""id"": ""tacsim.metals"", ""family"": ""metals"", ""code"": ""met"", ""label"": ""Metals"", ""scale"": 0 },
                    { ""id"": ""tacsim.volatiles"", ""family"": ""volatiles"", ""code"": ""MET"", ""label"": ""Volatiles"", ""scale"": 0 }
                ]
            }");
            var goods = new List<StudioGoodEntry> { new StudioGoodEntry { Id = "metals", Family = "metals", ReferenceMajor = 200 } };

            var rep = TacSimResourceToolAuditModel.AuditResourceTable(doc, goods);
            Assert.That(rep.ResourceCount, Is.EqualTo(2));
            Assert.That(rep.CoveredFamilyCount, Is.EqualTo(1));
            Assert.That(rep.OrphanFamilyCount, Is.EqualTo(1));
            Assert.That(rep.Findings.Exists(f => f.Code == "DUPLICATE_RESOURCE_CODE"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "INVALID_RESOURCE_CODE"), Is.True);

            var fixedDoc = TacSimResourceToolAuditModel.NormalizeResourceCodes(doc, out int fixedCount);
            Assert.That(fixedCount, Is.EqualTo(2));
            var after = TacSimResourceToolAuditModel.AuditResourceTable(fixedDoc, goods);
            Assert.That(after.ErrorCount, Is.EqualTo(0));
        }

        [Test]
        public void ToolSortieAnalysis_ComputesBatteryAndScannerMetrics_AndRepairsBounds()
        {
            var bat = JsonNode.Parse(@"{
                ""version"": 1, ""id"": ""tacsim.tool.battery_mk1"", ""label"": ""Mk1 rig battery"",
                ""role"": { ""battery"": { ""capacity_cu"": 100000, ""bay_recharge_cu_per_ic_hour"": 50000, ""drive_cu_per_nominal_cell"": 15, ""reserve_permille"": 400 } }
            }");
            var batRep = TacSimResourceToolAuditModel.AnalyzeToolSortie(bat);
            Assert.That(batRep.UsableCapacityCu, Is.EqualTo(60000L));
            Assert.That(batRep.Findings.Exists(f => f.Code == "RESERVE_TOO_HIGH"), Is.True);
            var batFixed = TacSimResourceToolAuditModel.NormalizeToolSortieParams(bat, out int bFix);
            Assert.That(bFix, Is.EqualTo(1));
            Assert.That(TacSimResourceToolAuditModel.AnalyzeToolSortie(batFixed).UsableCapacityCu, Is.EqualTo(75000L));

            var scan = JsonNode.Parse(@"{
                ""version"": 1, ""id"": ""tacsim.tool.scanner_mk1"", ""label"": ""Mk1 survey mast"",
                ""role"": { ""scanner"": { ""scan_s"": 600, ""scan_radius_cells"": 48, ""mast_cm"": 250, ""scan_cu"": 1000, ""sound_s"": 1200, ""sound_radius_cells"": 16, ""quiet_radius_cells"": 24, ""sound_cu"": 2000 } }
            }");
            var scanRep = TacSimResourceToolAuditModel.AnalyzeToolSortie(scan);
            Assert.That(scanRep.ScanSideM, Is.EqualTo(970));
            Assert.That(scanRep.Findings.Exists(f => f.Code == "QUIET_EXCEEDS_SOUND_RADIUS"), Is.True);
            var scanFixed = TacSimResourceToolAuditModel.NormalizeToolSortieParams(scan, out int sFix);
            Assert.That(sFix, Is.EqualTo(1));
            Assert.That(TacSimResourceToolAuditModel.AnalyzeToolSortie(scanFixed).ErrorCount, Is.EqualTo(0));
            Assert.That(scanRep.SoundAreaKm2, Is.GreaterThan(0.0));

            // >=10 colliding codes remain <=4 chars; negative drill yields, slow recharge, and negative scanner radii repair cleanly
            var dupResArr = JsonNode.NewArray();
            for (int i = 0; i < 12; i++)
            {
                var row = JsonNode.NewObject();
                row["id"] = JsonNode.FromString("res_" + i);
                row["family"] = JsonNode.FromString("metals");
                row["code"] = JsonNode.FromString("MET");
                row["label"] = JsonNode.FromString("Metal " + i);
                row["scale"] = JsonNode.FromLong(1);
                dupResArr.Add(row);
            }
            var dupResDoc = JsonNode.NewObject();
            dupResDoc["version"] = JsonNode.FromLong(1);
            dupResDoc["resources"] = dupResArr;
            var normRes = TacSimResourceToolAuditModel.NormalizeResourceCodes(dupResDoc, out _);
            var normAudit = TacSimResourceToolAuditModel.AuditResourceTable(normRes, new List<StudioGoodEntry> { new StudioGoodEntry { Id = "metals", Family = "metals", ReferenceMajor = 200 } });
            Assert.That(normAudit.Findings.Count, Is.EqualTo(0));
            Assert.That(normAudit.Rows[0].AvgRefPriceCr, Is.EqualTo(200));
            Assert.That(normAudit.Rows[0].Scale, Is.EqualTo(1));

            var negDrill = JsonNode.Parse(@"{""version"":1,""id"":""d"",""label"":""D"",""role"":{""drill"":{""cycle_s"":1800,""energy_cu"":2000,""yield_t"":{""lean"":-2,""fair"":0,""rich"":3}}}}");
            var fixedDrill = TacSimResourceToolAuditModel.NormalizeToolSortieParams(negDrill, out int dFix);
            Assert.That(dFix, Is.EqualTo(1));
            Assert.That(fixedDrill["role"]["drill"]["yield_t"].Int("lean", 0), Is.EqualTo(1));

            var slowBat = JsonNode.Parse(@"{""version"":1,""id"":""b"",""label"":""B"",""role"":{""battery"":{""capacity_cu"":100000,""bay_recharge_cu_per_ic_hour"":5000,""reserve_permille"":50}}}");
            var fixedBat = TacSimResourceToolAuditModel.NormalizeToolSortieParams(slowBat, out int sbFix);
            Assert.That(sbFix, Is.EqualTo(1));
            Assert.That(TacSimResourceToolAuditModel.AnalyzeToolSortie(fixedBat).Findings.Count, Is.EqualTo(0));

            var negScan = JsonNode.Parse(@"{""version"":1,""id"":""s"",""label"":""S"",""role"":{""scanner"":{""scan_radius_cells"":-4,""sound_radius_cells"":-2,""quiet_radius_cells"":-1}}}");
            var fixedNegScan = TacSimResourceToolAuditModel.NormalizeToolSortieParams(negScan, out int nsFix);
            Assert.That(nsFix, Is.EqualTo(3));
            Assert.That(TacSimResourceToolAuditModel.AnalyzeToolSortie(fixedNegScan).ScanSideM, Is.EqualTo(90));
        }

        [Test]
        public void ComponentView_MiningToolBenchmarkAndOptimalPreset_WorksEndToEnd()
        {
            var host = new GameObject("MiningBenchViewHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => committed = doc);
                var drillDoc = JsonNode.Parse(@"{ ""version"": 1, ""id"": ""tacsim.tool.slow_drill"", ""label"": ""Worn Drill"", ""role"": { ""drill"": { ""cycle_s"": 3600, ""rock_factor"": 2, ""energy_cu"": 4000, ""yield_t"": { ""lean"": 1, ""fair"": 1, ""rich"": 2 } } } }");

                view.Refresh(drillDoc, "tacsim.tool.slow_drill", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastMiningToolBenchmark);
                Assert.AreEqual(38, view.LastMiningToolBenchmark.BenchmarkScore);
                Assert.AreEqual("D", view.LastMiningToolBenchmark.EfficiencyGrade);
                Assert.AreEqual(4, view.LastMiningToolBenchmark.CurrentRank);

                Assert.AreEqual("drill_fast_auger", view.TriggerApplyOptimalMiningPreset());
                Assert.IsNotNull(committed);
                view.Refresh(committed, "tacsim.tool.slow_drill", ContentStudioCatalog.Empty());
                Assert.AreEqual(100, view.LastMiningToolBenchmark.BenchmarkScore);
                Assert.AreEqual("A", view.LastMiningToolBenchmark.EfficiencyGrade);
                Assert.AreEqual(1, view.LastMiningToolBenchmark.CurrentRank);
                Assert.AreEqual(string.Empty, view.TriggerApplyOptimalMiningPreset());
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void ComponentView_ResourceTableAndMiningToolReadinessHealers_WorkEndToEnd()
        {
            var host = new GameObject("ResourceToolReadinessViewHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => committed = doc);
                var catalog = ContentStudioCatalog.Empty();
                catalog.Goods.Add(new StudioGoodEntry { Id = "metals", Family = "metals", ReferenceMajor = 200 });
                catalog.Goods.Add(new StudioGoodEntry { Id = "water_ice", Family = "volatiles", ReferenceMajor = 120 });

                var resDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""resources"": [
                        { ""id"": ""tacsim.metals"", ""family"": ""metals"", ""code"": ""met"", ""label"": ""Metals"", ""scale"": -1 }
                    ]
                }");
                view.Refresh(resDoc, string.Empty, catalog);
                Assert.IsNotNull(view.LastResourceTableReadiness);
                Assert.AreEqual("C", view.LastResourceTableReadiness.Grade);
                StringAssert.Contains("Resource Readiness: Grade C", view.TelemetryText);

                var resHeal = view.TriggerHealResourceTable();
                Assert.IsNotNull(resHeal);
                Assert.IsTrue(resHeal.Changed);
                Assert.AreEqual(1, resHeal.SynthesizedFamilyRows);
                Assert.AreEqual(100, resHeal.ScoreAfter);
                Assert.IsNotNull(committed);
                view.Refresh(committed, string.Empty, catalog);
                Assert.IsTrue(view.LastResourceTableReadiness.ReadyForRelease);

                committed = null;
                var toolDoc = JsonNode.Parse(@"{
                    ""version"": 1,
                    ""id"": ""tacsim.tool.bad_scan"",
                    ""label"": ""Broken Scanner"",
                    ""role"": {
                        ""scanner"": {
                            ""scan_s"": 0, ""sound_s"": 0, ""mast_cm"": 0,
                            ""scan_cu"": 0, ""sound_cu"": 0,
                            ""scan_radius_cells"": 10, ""sound_radius_cells"": 20, ""quiet_radius_cells"": 30
                        }
                    }
                }");
                view.Refresh(toolDoc, "tacsim.tool.bad_scan", catalog);
                Assert.IsNotNull(view.LastMiningToolReadiness);
                Assert.AreEqual("F", view.LastMiningToolReadiness.Grade);
                StringAssert.Contains("Compliance: Grade F", view.TelemetryText);

                var toolHeal = view.TriggerHealMiningTool();
                Assert.IsNotNull(toolHeal);
                Assert.IsTrue(toolHeal.Changed);
                Assert.AreEqual(100, toolHeal.ScoreAfter);
                Assert.IsNotNull(committed);
                view.Refresh(committed, "tacsim.tool.bad_scan", catalog);
                Assert.IsTrue(view.LastMiningToolReadiness.ReadyForRelease);
                Assert.IsFalse(view.TriggerHealMiningTool().Changed);
                Assert.IsNotNull(view.LastCatalogFieldOpsSuite);
                Assert.AreEqual(1, view.LastCatalogFieldOpsSuite.TotalFieldOpsPacks);
                Assert.AreEqual(1, view.LastCatalogFieldOpsSuite.ToolPackCount);
                Assert.AreEqual("scanner", view.LastCatalogFieldOpsSuite.CoveredToolRoles[0]);

                var emptySuite = TacSimResourceToolAuditModel.AuditCatalogFieldOpsSuite(
                    new System.Collections.Generic.List<TacSimResourceToolAuditModel.StudioFieldOpsSuitePackInput>(), null, null);
                Assert.AreEqual(0, emptySuite.TotalFieldOpsPacks);
                Assert.AreEqual(0, emptySuite.SuiteScore);
                Assert.AreEqual("F", emptySuite.Grade);
                Assert.AreEqual(1, emptySuite.Findings.Count);
                Assert.AreEqual("EMPTY_FIELD_OPS_SUITE", emptySuite.Findings[0].Code);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
