using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VF (PR 193): House Mind Procurement Tick + Squad Deliberation Tool Boundary.
    /// </summary>
    public sealed class TacSimWaveVFProcurementTickAndSquadDeliberationTests
    {
        private static TacSimTradeAndShipState BuildWaveVFTradeFixture(string venue = "ceres")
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
        public void HouseProcurementTickAdvisor_ReportsPerFireBudgetsQuoteWaitsAndHullAssetCap()
        {
            var prc = TacSimEconomyParsers.BuildHouseProcurementTickRulesAdvisor(BuildWaveVFTradeFixture());
            Assert.AreEqual("house_procurement_tick_rules_ready", prc.Status);
            Assert.AreEqual(4, prc.MaxListingPagesPerFire);
            Assert.AreEqual(8, prc.MaxTallyReadsPerFire);
            Assert.AreEqual(16, prc.MaxHoldingsReads);
            Assert.AreEqual(256, prc.MaxLedgerRows);
            Assert.AreEqual(6, prc.MaxQuoteWaits);
            Assert.AreEqual(4096, prc.MaxHullAssets);
            Assert.AreEqual(3, prc.Rules.Count);
            Assert.AreEqual("+minds", prc.CheckMindsCommand);
            Assert.AreEqual("+market", prc.CheckMarketCommand);
            Assert.AreEqual("+coop", prc.CheckCoopCommand);
        }

        [Test]
        public void SquadDeliberationBoundaryAdvisor_ReportsForcedToolSixObjectivesTtlBoundsAndReflexFallback()
        {
            var dlb = TacSimEconomyParsers.BuildSquadDeliberationBoundaryRulesAdvisor(BuildWaveVFTradeFixture());
            Assert.AreEqual("squad_deliberation_boundary_rules_ready", dlb.Status);
            Assert.AreEqual("issue_order", dlb.ForcedToolName);
            Assert.AreEqual(512, dlb.MaxTokensPlaceholder);
            Assert.AreEqual(6, dlb.OrderObjectivesCount);
            Assert.AreEqual(1000, dlb.MinOrderTtlMs);
            Assert.AreEqual(600000, dlb.MaxOrderTtlMs);
            Assert.IsTrue(dlb.FallsBackToReflexDoctrineNeverIdle);
            Assert.AreEqual(3, dlb.Rules.Count);
            Assert.AreEqual("+sortie/plans", dlb.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", dlb.CheckSortieCrewCommand);
            Assert.AreEqual("+minds", dlb.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVFButtonsAndResetsState()
        {
            var root = new GameObject("WaveVFRoot");
            try
            {
                var trade = BuildWaveVFTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHouseProcurementTickRules);
                Assert.AreEqual("house_procurement_tick_rules_ready", panels.LatestHouseProcurementTickRules.Status);
                Assert.IsNotNull(panels.LatestSquadDeliberationBoundaryRules);
                Assert.AreEqual("squad_deliberation_boundary_rules_ready", panels.LatestSquadDeliberationBoundaryRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prc_tck_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prc_tck_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prc_tck_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_req_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_req_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_req_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+market",
                        "+coop",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+minds",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHouseProcurementTickRules);
                Assert.IsNull(panels.LatestSquadDeliberationBoundaryRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
