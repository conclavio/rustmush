using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TQ (PR 152): Per-Site Mined Fact Ring &amp; Barren Privacy + 22-Binding Port Readiness Report.
    /// </summary>
    public sealed class TacSimWaveTQMinedRingPrivacyAndPortReadinessTests
    {
        private static TacSimTradeAndShipState BuildWaveTQTradeFixture(string venue = "ceres")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""corvette"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void SiteMinedRingAdvisor_ReportsSixtyFourEntriesMinOneTonneDeduplicationAndPostProjection()
        {
            var rng = TacSimEconomyParsers.BuildSiteMinedRingRulesAdvisor(BuildWaveTQTradeFixture());
            Assert.AreEqual("site_mined_ring_rules_ready", rng.Status);
            Assert.AreEqual(64, rng.MaxMinedRingEntries);
            Assert.AreEqual(1, rng.MinTonnesPerFact);
            Assert.IsTrue(rng.OutOfOrderInsertDeduplicatesByTvOrdinalCycle);
            Assert.IsTrue(rng.WrittenOnlyAfterProjectionWriteLands);
            Assert.AreEqual(3, rng.Rules.Count);
            Assert.AreEqual("+chart/ground", rng.CheckGroundChartCommand);
            Assert.AreEqual("+tv", rng.CheckTvCommand);
            Assert.AreEqual("+salvage", rng.CheckSalvageCommand);
        }

        [Test]
        public void PortReadinessBindingsAdvisor_ReportsTwentyTwoBindingsFourStatesTwentyFourRateAndSiteNonGating()
        {
            var rdy = TacSimEconomyParsers.BuildPortReadinessBindingsRulesAdvisor(BuildWaveTQTradeFixture());
            Assert.AreEqual("port_readiness_bindings_rules_ready", rdy.Status);
            Assert.AreEqual(22, rdy.BindingKindsCount);
            Assert.AreEqual(4, rdy.LineStatesCount);
            Assert.AreEqual(24, rdy.WorldPlayRateIcPerReal);
            Assert.IsTrue(rdy.MiningSitesNeverGateCoopEnroll);
            Assert.IsTrue(rdy.ExactPackVersionLookupOnly);
            Assert.AreEqual(3, rdy.Rules.Count);
            Assert.AreEqual("+coop", rdy.CheckCoopCommand);
            Assert.AreEqual("+chart", rdy.CheckChartCommand);
            Assert.AreEqual("+ship", rdy.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTQButtonsAndResetsState()
        {
            var root = new GameObject("WaveTQRoot");
            try
            {
                var trade = BuildWaveTQTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSiteMinedRingRules);
                Assert.AreEqual("site_mined_ring_rules_ready", panels.LatestSiteMinedRingRules.Status);
                Assert.IsNotNull(panels.LatestPortReadinessBindingsRules);
                Assert.AreEqual("port_readiness_bindings_rules_ready", panels.LatestPortReadinessBindingsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_rng_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_rng_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_rng_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_rdy_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_rdy_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_rdy_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+tv",
                        "+salvage",
                        "+coop",
                        "+chart",
                        "+ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSiteMinedRingRules);
                Assert.IsNull(panels.LatestPortReadinessBindingsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
