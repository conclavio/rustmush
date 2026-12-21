using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WV (PR 235): Pure Surface Mining Yield &amp; Pace + Public Desk Affiliations.
    /// </summary>
    public sealed class TacSimWaveWVSurfaceMineYieldsAndPublicDesksTests
    {
        private static TacSimTradeAndShipState BuildWaveWVTradeFixture(string venue = "ceres")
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
        public void SurfaceMineYieldPaceRulesAdvisor_ExposesBlindRoomCapBoundsAndPrecedence()
        {
            var plan = TacSimEconomyParsers.BuildSurfaceMineYieldPaceRulesAdvisor(BuildWaveWVTradeFixture());

            Assert.AreEqual("surface_mine_yield_pace_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.Mk1BlindRoomTonnes);
            Assert.AreEqual(24, plan.MaxPocketTonnes);
            Assert.AreEqual(4, plan.BoundStopCausesCount);
            Assert.AreEqual(8, plan.RunEndPrecedenceLevelsCount);
            Assert.IsTrue(plan.TerrainSetsPacePocketSetsTonnes);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+chart/ground", plan.CheckGroundChartCommand);
            Assert.AreEqual("+survey", plan.CheckSurveyCommand);
        }

        [Test]
        public void PortPublicDeskAffiliationsRulesAdvisor_ExposesDesksLatchMarkerAndNonMembership()
        {
            var plan = TacSimEconomyParsers.BuildPortPublicDeskAffiliationsRulesAdvisor(BuildWaveWVTradeFixture());

            Assert.AreEqual("port_public_desk_affiliations_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.AuthoredCeresDesksCount);
            Assert.IsTrue(plan.BoundByContentLatchNotName);
            Assert.IsTrue(plan.OneTimeMarkerSurvivesStaffEdits);
            Assert.IsTrue(plan.IndependentOfIntelAndMembership);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+survey", plan.CheckSurveyCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWVButtonsAndResetsState()
        {
            var root = new GameObject("WaveWVRoot");
            try
            {
                var trade = BuildWaveWVTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSurfaceMineYieldPaceRules);
                Assert.AreEqual("surface_mine_yield_pace_rules_ready", panels.LatestSurfaceMineYieldPaceRules.Status);
                Assert.IsNotNull(panels.LatestPortPublicDeskAffiliationsRules);
                Assert.AreEqual("port_public_desk_affiliations_rules_ready", panels.LatestPortPublicDeskAffiliationsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("srf_min_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("srf_min_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("srf_min_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_rel_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_rel_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_rel_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+chart/ground",
                        "+survey",
                        "+coop",
                        "+survey",
                        "+market"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSurfaceMineYieldPaceRules);
                Assert.IsNull(panels.LatestPortPublicDeskAffiliationsRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("srf_min_tv", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("prt_rel_coop", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
