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

        private static JsonNode Conduct() => TacSimEncounterStudioTests.Shipped("proving", "conduct.json");
        private static JsonNode Relay() => TacSimEncounterStudioTests.Shipped("relays", "service-v1.json");

        // B-199: the server takes these fields with one value each.
        [Test]
        public void ConductHeal_PutsBackOnlyTheFieldsThatTheServerFixes()
        {
            var cases = new[]
            {
                (at: "format", bad: "2"),
                (at: "name", bad: "\"safe_conduct.other\""),
                (at: "maximum_ms", bad: "180000"),
                (at: "seeds", bad: "[2350, 2351, 2352, 2353, 2354, 2355]"),
                (at: "roles", bad: "[\"Escort\"]"),
                (at: "cases", bad: "[\"convoy\"]"),
                (at: "escort_cases", bad: "[]"),
                (at: "transit_cases", bad: "[\"convoy\"]"),
                (at: "cargo.quantity", bad: "0"),
            };
            foreach (var one in cases)
            {
                var broken = TacSimEncounterStudioTests.Put(Conduct(), one.at, one.bad);
                var ready = TacSimRelayConductModel.AnalyzeSuiteReadiness(broken, "proving_conduct");
                Assert.AreEqual(1, ready.TotalErrors, one.at);
                Assert.AreEqual(one.at == "cargo.quantity" ? "INVALID_CARGO_QTY" : "PINNED_CONDUCT_FIELD", ready.Findings[0].Code);
                Assert.AreEqual(1, ready.AutoFixableCount, one.at);
                TacSimContentWizardGoldenTests.AssertSame(Conduct(), TacSimRelayConductModel.HealSuite(broken, "proving_conduct").Doc, one.at);
            }
            var heavy = TacSimEncounterStudioTests.Put(Conduct(), "escort", "\"tacsim.unit.heavy_mk1\"");
            Assert.AreSame(heavy, TacSimRelayConductModel.HealSuite(heavy, "proving_conduct").Doc);
        }

        [Test]
        public void RelayHeal_LeavesTheAuthorsGovernmentsAndSchedule()
        {
            var kept = new[]
            {
                (at: "billing.governments", value: "[{\"port\": \"ghost_port\", \"institution\": \"a\", \"government\": \"A\"}, {\"port\": \"ghost_port\", \"institution\": \"a\", \"government\": \"A\"}]"),
                (at: "policy.deferred_min_s", value: "30"),
                (at: "billing.governments", value: "[]"),
                (at: "scandal_title", value: "\" \""),
            };
            foreach (var one in kept)
            {
                var doc = TacSimEncounterStudioTests.Put(Relay(), one.at, one.value);
                var ready = TacSimRelayConductModel.AnalyzeSuiteReadiness(doc, "relay_service");
                Assert.IsNotEmpty(ready.Findings, one.at);
                Assert.AreEqual(0, ready.AutoFixableCount, one.at);
                Assert.AreSame(doc, TacSimRelayConductModel.HealSuite(doc, "relay_service").Doc, one.at);
            }
        }

        [Test]
        public void RelayAuditor_FlagsAndRepairsNonPositiveTariffs()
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
        }

        [Test]
        public void ComponentStudioView_ShowsAnAdviceScoreAndHealsOnlyAFault()
        {
            JsonNode committed = null;
            var host = new GameObject("HostRelayConductSuiteHeal");
            var view = new TacSimComponentStudioView(host.transform, null, (d, _) => committed = d);
            view.SetVisible(true);
            int Buttons() => host.GetComponentsInChildren<UnityEngine.UI.Button>(false).Length;
            var cases = new[]
            {
                (doc: Relay(), broken: TacSimEncounterStudioTests.Put(Relay(), "retail.priority_minor", "100"), field: "priority_minor"),
                (doc: Conduct(), broken: TacSimEncounterStudioTests.Put(Conduct(), "maximum_ms", "180000"), field: "maximum_ms"),
            };
            int relayButtons = 0;
            foreach (var one in cases)
            {
                view.Refresh(one.doc, string.Empty, ContentStudioCatalog.Empty());
                int clean = Buttons();
                Assert.That(TacSimEncounterStudioTests.Shown(host), Does.Contain("Advice score 100%").And.Not.Contain("Heal would change"));
                // The relay has three schedules, and the conduct one convoy.
                if (one.field == "priority_minor") relayButtons = clean;
                else Assert.AreEqual(relayButtons - 2, clean);

                view.Refresh(one.broken, string.Empty, ContentStudioCatalog.Empty());
                Assert.AreEqual(clean + 1, Buttons());
                string shown = TacSimEncounterStudioTests.Shown(host);
                Assert.That(shown.Substring(shown.IndexOf("Heal would change: ")), Does.Contain(one.field));
                view.TriggerAction(1);
                Assert.IsFalse(TacSimRelayConductModel.HealSuite(committed, view.LastRelayConductReadiness.SuiteKind).Changed);
            }
            Object.DestroyImmediate(host);
        }

        [Test]
        public void ComponentStudioView_RelayConductSuiteReadiness_ScoresBothModes()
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
                var view = new TacSimComponentStudioView(host.transform, null, (_, __) => { });

                // 1) Relay Service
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
                Assert.IsFalse(view.LastRelayConductReadiness.Findings.Exists(f => f.Code == "RELAY_QUEUE_CONGESTED"));
                StringAssert.DoesNotContain("Congested", view.TelemetryText);

                // 2) Proving Conduct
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
                view.Refresh(brokenConduct, string.Empty, catalog);
                Assert.IsNotNull(view.LastRelayConductReadiness);
                Assert.AreEqual("proving_conduct", view.LastRelayConductReadiness.SuiteKind);
                Assert.IsFalse(view.LastRelayConductReadiness.ReadyForRelease);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
