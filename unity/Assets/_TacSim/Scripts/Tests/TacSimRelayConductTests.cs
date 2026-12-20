using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimRelayConductTests
    {
        [Test]
        public void AnalyzeRelayService_ComputesBillingAndCatchesInvertedLadder()
        {
            var doc = JsonNode.Parse(@"{
              ""policy"": { ""bytes_per_unit"": 128, ""burst_units"": 8, ""window_period_s"": 86400, ""window_duration_s"": 3600 },
              ""retail"": { ""standard_minor"": 100, ""priority_minor"": 500 },
              ""billing"": {
                ""tariff"": { ""standard_minor"": 2500, ""priority_minor"": 10000, ""sovereign_minor"": 50000 },
                ""governments"": [{ ""port"": ""ceres_port"", ""institution"": ""freeport_registry"", ""government"": ""Ceres Freeport"" }]
              }
            }");

            Assert.AreEqual(ComponentDocShape.RelayService, TacSimContentStudioModel.DetectComponentDocShape(doc));
            var rep = TacSimRelayConductModel.AnalyzeRelayService(doc, 1024);
            Assert.AreEqual(8, rep.SampleUnits);
            Assert.IsTrue(rep.SampleFitsBurst);
            Assert.AreEqual(1, rep.GovernmentCount);
            Assert.AreEqual(0, rep.Warnings.Count);

            doc["retail"]["priority_minor"] = JsonNode.FromLong(50);
            var bad = TacSimRelayConductModel.AnalyzeRelayService(doc, 2048);
            Assert.IsFalse(bad.SampleFitsBurst);
            Assert.Greater(bad.Warnings.Count, 0);
        }

        [Test]
        public void AnalyzeProvingConduct_ChecksRoleCoverageAndSeeds()
        {
            var doc = JsonNode.Parse(@"{
              ""format"": 1,
              ""name"": ""safe_conduct.ground.v1"",
              ""escort"": ""tacsim.unit.line_tank"",
              ""carrier"": ""tacsim.unit.conduct_carrier"",
              ""seeds"": [2350, 2351],
              ""maximum_ms"": 120000,
              ""cases"": [""convoy"", ""blocked_route""],
              ""escort_cases"": [""convoy""],
              ""transit_cases"": [""convoy"", ""blocked_route""]
            }");

            Assert.AreEqual(ComponentDocShape.ProvingConduct, TacSimContentStudioModel.DetectComponentDocShape(doc));
            var rep = TacSimRelayConductModel.AnalyzeProvingConduct(doc);
            Assert.AreEqual(2, rep.TotalCases);
            Assert.AreEqual(1, rep.EscortCount);
            Assert.AreEqual(2, rep.TransitCount);
            Assert.AreEqual(2, rep.SeedCount);
            Assert.AreEqual(0, rep.Warnings.Count);
        }

        [Test]
        public void AuditAndRepairRelayServiceAndConduct_WithCatalogCrossChecksAndViewIntegration()
        {
            var catalog = ContentStudioCatalog.Empty();
            catalog.Ports.Add(new StudioPortEntry { Id = "ceres_port" });
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank" });
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.conduct_carrier" });
            var metals = new StudioGoodEntry { Id = "metals", Stowage = "stow.bulk" };
            metals.Measures["si.mass_kg"] = 1000.0;
            metals.Measures["si.volume_l"] = 400.0;
            catalog.Goods.Add(metals);

            var brokenRelay = JsonNode.Parse(@"{
              ""policy"": { ""bytes_per_unit"": 128, ""short_message_bytes"": 2048, ""burst_units"": 8, ""standard_delay_s"": 300, ""deferred_min_s"": 120, ""window_period_s"": 86400, ""window_start_s"": 84000, ""window_duration_s"": 3600 },
              ""retail"": { ""standard_minor"": 500, ""priority_minor"": 100 },
              ""billing"": {
                ""tariff"": { ""standard_minor"": 10000, ""priority_minor"": 5000, ""sovereign_minor"": 2000 },
                ""governments"": [
                  { ""port"": ""ceres_port"", ""institution"": ""reg"", ""government"": ""Freeport"" },
                  { ""port"": ""ceres_port"", ""institution"": ""dup"", ""government"": ""Freeport"" }
                ]
              }
            }");

            JsonNode committed = null;
            var host = new GameObject("HostRelayConductAudit");
            var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d);
            view.Refresh(brokenRelay, string.Empty, catalog);
            Assert.IsNotNull(view.LastRelayServiceAudit);
            Assert.GreaterOrEqual(view.LastRelayServiceAudit.ErrorCount, 3);

            int relayFixes = view.TriggerRepairRelayServiceSla();
            Assert.GreaterOrEqual(relayFixes, 5);
            view.Refresh(committed, string.Empty, catalog);
            Assert.AreEqual(0, view.LastRelayServiceAudit.ErrorCount);
            Assert.AreEqual(0, view.LastRelayServiceAudit.WarningCount);
            Assert.AreEqual(100, view.LastRelayServiceAudit.SlaScore);

            var brokenConduct = JsonNode.Parse(@"{
              ""format"": 1,
              ""name"": ""safe_conduct.broken"",
              ""escort"": ""tacsim.unit.line_tank"",
              ""carrier"": ""tacsim.unit.conduct_carrier"",
              ""cargo"": { ""compartment"": ""cargo"", ""accepts"": [""stow.liquid""], ""limits"": { ""si.mass_kg"": 500, ""si.volume_l"": 100 }, ""commodity"": ""metals"", ""quantity"": 2, ""grade"": 50 },
              ""seeds"": [2350, 2350],
              ""maximum_ms"": 5000,
              ""cases"": [""convoy"", ""withdraw""],
              ""escort_cases"": [""convoy"", ""ghost_case""],
              ""transit_cases"": []
            }");
            committed = null;
            view.Refresh(brokenConduct, string.Empty, catalog);
            Assert.IsNotNull(view.LastProvingConductAudit);
            Assert.GreaterOrEqual(view.LastProvingConductAudit.ErrorCount, 4);

            int conductFixes = view.TriggerRepairProvingConduct();
            Assert.GreaterOrEqual(conductFixes, 6);
            view.Refresh(committed, string.Empty, catalog);
            Assert.AreEqual(0, view.LastProvingConductAudit.ErrorCount);
            Assert.AreEqual(0, view.LastProvingConductAudit.WarningCount);
            Assert.AreEqual(100, view.LastProvingConductAudit.ConductScore);

            Object.DestroyImmediate(host);
        }

        [Test]
        public void RelayAndConductAuditors_FlagAndRepairNonPositiveTariffsCargoQtyGradeAndNegativeSeeds()
        {
            var badRelay = JsonNode.Parse(@"{
              ""policy"": { ""bytes_per_unit"": 128, ""short_message_bytes"": 1024, ""burst_units"": 8, ""standard_delay_s"": -10, ""deferred_min_s"": 7200, ""window_period_s"": 86400, ""window_start_s"": 0, ""window_duration_s"": 3600 },
              ""retail"": { ""standard_minor"": -50, ""priority_minor"": -10 },
              ""billing"": { ""tariff"": { ""standard_minor"": 0, ""priority_minor"": 0, ""sovereign_minor"": 0 }, ""governments"": [] }
            }");
            var rAudit = TacSimRelayConductModel.AuditRelayServiceSla(badRelay);
            Assert.IsTrue(rAudit.Findings.Exists(f => f.Code == "NON_POSITIVE_TARIFF"));
            Assert.IsTrue(rAudit.Findings.Exists(f => f.Code == "INVERTED_DEFERRED_DELAY"));

            var rFixed = TacSimRelayConductModel.RepairRelayServiceSla(badRelay, out int rFixes);
            Assert.GreaterOrEqual(rFixes, 5);
            var rAfter = TacSimRelayConductModel.AuditRelayServiceSla(rFixed);
            Assert.AreEqual(0, rAfter.ErrorCount);
            Assert.AreEqual(0, rAfter.WarningCount);
            Assert.AreEqual(100, rAfter.SlaScore);

            var badConduct = JsonNode.Parse(@"{
              ""format"": 1,
              ""name"": ""safe_conduct.edge"",
              ""escort"": ""tacsim.unit.line_tank"",
              ""carrier"": ""tacsim.unit.conduct_carrier"",
              ""cargo"": { ""compartment"": ""cargo"", ""accepts"": [""stow.bulk""], ""limits"": { ""si.mass_kg"": 2000, ""si.volume_l"": 4000 }, ""commodity"": ""metals"", ""quantity"": 0, ""grade"": 150 },
              ""seeds"": [-5, 2350],
              ""maximum_ms"": 120000,
              ""cases"": [""convoy""],
              ""escort_cases"": [""convoy""],
              ""transit_cases"": [""convoy""]
            }");
            var cAudit = TacSimRelayConductModel.AuditProvingConduct(badConduct);
            Assert.IsTrue(cAudit.Findings.Exists(f => f.Code == "INVALID_CARGO_QTY"));
            Assert.IsTrue(cAudit.Findings.Exists(f => f.Code == "INVALID_CARGO_GRADE"));
            Assert.IsTrue(cAudit.Findings.Exists(f => f.Code == "EMPTY_OR_DUP_SEEDS"));

            var cFixed = TacSimRelayConductModel.RepairProvingConduct(badConduct, null, out int cFixes);
            Assert.GreaterOrEqual(cFixes, 3);
            var cAfter = TacSimRelayConductModel.AuditProvingConduct(cFixed);
            Assert.AreEqual(0, cAfter.ErrorCount);
            Assert.AreEqual(0, cAfter.WarningCount);
            Assert.AreEqual(100, cAfter.ConductScore);

            // Short window_period_s (< 60s) clamps duration to fit inside periodS and clean docs return same ref
            var shortPeriod = JsonNode.Parse(@"{
              ""policy"": { ""bytes_per_unit"": 128, ""short_message_bytes"": 1024, ""burst_units"": 8, ""standard_delay_s"": 10, ""deferred_min_s"": 120, ""window_period_s"": 30, ""window_start_s"": 0, ""window_duration_s"": 45 },
              ""retail"": { ""standard_minor"": 100, ""priority_minor"": 500 },
              ""billing"": { ""tariff"": { ""standard_minor"": 2500, ""priority_minor"": 10000, ""sovereign_minor"": 50000 }, ""governments"": [] }
            }");
            var spFixed = TacSimRelayConductModel.RepairRelayServiceSla(shortPeriod, out int spFixes);
            Assert.AreEqual(1, spFixes);
            var spAfter = TacSimRelayConductModel.AuditRelayServiceSla(spFixed);
            Assert.AreEqual(0, spAfter.ErrorCount);
            Assert.LessOrEqual(spAfter.WindowEndS, 30);
            Assert.AreSame(spFixed, TacSimRelayConductModel.RepairRelayServiceSla(spFixed, out int spNoop));
            Assert.AreEqual(0, spNoop);

            // Runtime strict policy bounds (B-138): fixed 128/1024, burst 8..=1_000_000, strictly increasing tariffs
            var equalTariffs = JsonNode.Parse(@"{
              ""policy"": { ""bytes_per_unit"": 64, ""short_message_bytes"": 512, ""burst_units"": 4, ""standard_delay_s"": 60, ""deferred_min_s"": 7200, ""window_period_s"": 86400, ""window_start_s"": 0, ""window_duration_s"": 3600 },
              ""retail"": { ""standard_minor"": 100, ""priority_minor"": 100 },
              ""billing"": { ""tariff"": { ""standard_minor"": 2500, ""priority_minor"": 2500, ""sovereign_minor"": 2500 }, ""governments"": [] }
            }");
            var eqAudit = TacSimRelayConductModel.AuditRelayServiceSla(equalTariffs);
            Assert.IsTrue(eqAudit.Findings.Exists(f => f.Code == "INVALID_UNIT_OR_BURST"));
            Assert.IsTrue(eqAudit.Findings.Exists(f => f.Code == "INVERTED_RETAIL_TARIFF"));
            Assert.IsTrue(eqAudit.Findings.Exists(f => f.Code == "INVERTED_BILLING_LADDER"));
            var eqFixed = TacSimRelayConductModel.RepairRelayServiceSla(equalTariffs, out int eqFixes);
            Assert.GreaterOrEqual(eqFixes, 6);
            Assert.AreEqual(0, TacSimRelayConductModel.AuditRelayServiceSla(eqFixed).ErrorCount);

            // Relay government concession add/remove & duplicate guard
            var withGov = TacSimRelayConductModel.AddRelayGovernment(spFixed, "titan_port", "Titan Authority", "relay_desk");
            Assert.AreEqual(1, withGov["billing"]["governments"].Count);
            Assert.AreSame(withGov, TacSimRelayConductModel.AddRelayGovernment(withGov, "titan_port", "Dup", "dup"));
            var withoutGov = TacSimRelayConductModel.RemoveRelayGovernment(withGov, 0);
            Assert.AreEqual(0, withoutGov["billing"]["governments"].Count);

            // Proving conduct case add/remove & single-case guard + role cleanup
            Assert.AreSame(cFixed, TacSimRelayConductModel.RemoveProvingConductCase(cFixed, "convoy"));
            var withCase = TacSimRelayConductModel.AddProvingConductCase(cFixed, "ambush_ridge");
            Assert.AreEqual(2, withCase["cases"].Count);
            Assert.AreEqual(2, withCase["transit_cases"].Count);
            Assert.AreSame(withCase, TacSimRelayConductModel.AddProvingConductCase(withCase, "ambush_ridge"));
            var withoutCase = TacSimRelayConductModel.RemoveProvingConductCase(withCase, "ambush_ridge");
            Assert.AreEqual(1, withoutCase["cases"].Count);
            Assert.AreEqual(1, withoutCase["transit_cases"].Count);
        }

        [Test]
        public void ComponentStudioView_RelayConductSuiteReadinessAndFullHealer_RepairsBothModesIdempotently()
        {
            var catalog = ContentStudioCatalog.Empty();
            catalog.Ports.Add(new StudioPortEntry { Id = "ceres_port" });
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank" });
            catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.conduct_carrier" });
            var metals = new StudioGoodEntry { Id = "metals", Stowage = "stow.bulk" };
            metals.Measures["si.mass_kg"] = 1000.0;
            metals.Measures["si.volume_l"] = 400.0;
            catalog.Goods.Add(metals);

            var host = new GameObject("HostRelayConductSuiteHeal");
            try
            {
                JsonNode committed = null;
                var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d);

                // 1) Relay Service full heal
                var brokenRelay = JsonNode.Parse(@"{
                  ""policy"": { ""bytes_per_unit"": 128, ""short_message_bytes"": 1024, ""burst_units"": 8, ""standard_delay_s"": 300, ""deferred_min_s"": 7200, ""window_period_s"": 86400, ""window_start_s"": 0, ""window_duration_s"": 600 },
                  ""scandal_title"": """",
                  ""scandal_summary"": """",
                  ""retail"": { ""standard_minor"": 100, ""priority_minor"": 500 },
                  ""billing"": { ""tariff"": { ""standard_minor"": 2500, ""priority_minor"": 10000, ""sovereign_minor"": 50000 }, ""governments"": [{ ""port"": ""ghost_port"", ""institution"": ""x"", ""government"": ""Y"" }] }
                }");
                view.Refresh(brokenRelay, string.Empty, catalog);
                Assert.IsNotNull(view.LastRelayConductReadiness);
                Assert.AreEqual("relay_service", view.LastRelayConductReadiness.SuiteKind);
                Assert.IsTrue(view.LastRelayConductReadiness.BaselineCongested);

                var rHeal = view.TriggerHealRelayConductSuite();
                Assert.IsNotNull(rHeal);
                Assert.IsTrue(rHeal.Changed);
                Assert.AreEqual(100, rHeal.AfterScore);
                Assert.AreEqual("A", rHeal.AfterGrade);
                Assert.IsNotNull(committed);

                view.Refresh(committed, string.Empty, catalog);
                Assert.IsTrue(view.LastRelayConductReadiness.ReadyForRelease);
                Assert.IsFalse(TacSimRelayConductModel.HealSuite(committed, "relay_service", catalog).Changed);

                // 2) Proving Conduct full heal
                var brokenConduct = JsonNode.Parse(@"{
                  ""format"": 1,
                  ""name"": """",
                  ""escort"": ""tacsim.unit.ghost"",
                  ""carrier"": ""tacsim.unit.ghost2"",
                  ""core"": """",
                  ""ground"": """",
                  ""cargo"": { ""compartment"": ""cargo"", ""accepts"": [""stow.liquid""], ""limits"": { ""si.mass_kg"": 100, ""si.volume_l"": 50 }, ""commodity"": ""bogus_ore"", ""quantity"": 0, ""grade"": 200 },
                  ""seeds"": [],
                  ""maximum_ms"": 1000,
                  ""cases"": [],
                  ""escort_cases"": [],
                  ""transit_cases"": []
                }");
                committed = null;
                view.Refresh(brokenConduct, string.Empty, catalog);
                Assert.IsNotNull(view.LastRelayConductReadiness);
                Assert.AreEqual("proving_conduct", view.LastRelayConductReadiness.SuiteKind);
                Assert.IsFalse(view.LastRelayConductReadiness.ReadyForRelease);

                var cHeal = view.TriggerHealRelayConductSuite();
                Assert.IsNotNull(cHeal);
                Assert.IsTrue(cHeal.Changed);
                Assert.AreEqual(100, cHeal.AfterScore);
                Assert.AreEqual("A", cHeal.AfterGrade);
                Assert.IsNotNull(committed);

                view.Refresh(committed, string.Empty, catalog);
                Assert.IsTrue(view.LastRelayConductReadiness.ReadyForRelease);
                Assert.IsFalse(TacSimRelayConductModel.HealSuite(committed, "proving_conduct", catalog).Changed);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
