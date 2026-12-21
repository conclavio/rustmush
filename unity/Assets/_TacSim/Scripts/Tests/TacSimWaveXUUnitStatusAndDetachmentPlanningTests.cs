using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XU (PR 260): Read-Time UnitStatus Projection + Detachment Planning Book.
    /// </summary>
    public sealed class TacSimWaveXUUnitStatusAndDetachmentPlanningTests
    {
        private static TacSimTradeAndShipState BuildWaveXUTradeFixture(string venue = "ceres")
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
        public void TacticsUnitStatusRulesAdvisor_Exposes4SourcesExistenceHidingAndDeployedExclusion()
        {
            var plan = TacSimEconomyParsers.BuildTacticsUnitStatusRulesAdvisor(BuildWaveXUTradeFixture());

            Assert.AreEqual("tactics_unit_status_projection_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.ComposedSourceDomainsCount);
            Assert.IsTrue(plan.NeverSerializedOrPersisted);
            Assert.IsTrue(plan.ByteIdenticalUnknownForUnstationedAndMissingUnit);
            Assert.IsTrue(plan.DeployedZerosWorldFieldsAndPointsToCockpitOnly);
            Assert.IsTrue(plan.ContactCountReadsViewerOwnLedgerOnly);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+chart/ground", plan.CheckChartCommand);
        }

        [Test]
        public void TacticsDetachmentPlanningRulesAdvisor_Exposes8PresetsDrafts6SlotsAnd512Cells()
        {
            var plan = TacSimEconomyParsers.BuildTacticsDetachmentPlanningRulesAdvisor(BuildWaveXUTradeFixture());

            Assert.AreEqual("tactics_detachment_planning_book_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.PlanningSchemaVersion);
            Assert.AreEqual(8, plan.MaxPresetsPerBook);
            Assert.AreEqual(8, plan.MaxDraftsPerBook);
            Assert.AreEqual(6, plan.MaxPlanSlots);
            Assert.AreEqual(8, plan.MaxMindProfilesPerChoice);
            Assert.AreEqual(16384, plan.MaxPlanBytes);
            Assert.AreEqual(131072, plan.MaxPlanningBookBytes);
            Assert.AreEqual(512, plan.MaxWorkPointCells);
            Assert.IsTrue(plan.PlansNeverReserveUnitsGrantPermissionOrAcquireStations);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXUButtonsAndResetsState()
        {
            var root = new GameObject("WaveXURoot");
            try
            {
                var trade = BuildWaveXUTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTacticsUnitStatusRules);
                Assert.AreEqual("tactics_unit_status_projection_rules_ready", panels.LatestTacticsUnitStatusRules.Status);
                Assert.IsNotNull(panels.LatestTacticsDetachmentPlanningRules);
                Assert.AreEqual("tactics_detachment_planning_book_rules_ready", panels.LatestTacticsDetachmentPlanningRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_sts_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_sts_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_sts_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_pln_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_pln_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_pln_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+ship",
                        "+chart/ground",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+tv"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTacticsUnitStatusRules);
                Assert.IsNull(panels.LatestTacticsDetachmentPlanningRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_sts_tv", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_pln_plans", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
