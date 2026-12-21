using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YI (PR 274): Ground Tactical Driver &amp; 5-Locomotion Square Grid + Detachment Roster &amp; Command Succession.
    /// </summary>
    public sealed class TacSimWaveYIGroundDriverAndDetachmentRosterTests
    {
        private static TacSimTradeAndShipState BuildWaveYITradeFixture(string venue = "ceres")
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
        public void TacticsGroundDriverRulesAdvisor_Exposes10mSquareGrid5LocomotionsAnd50mApex()
        {
            var plan = TacSimEconomyParsers.BuildTacticsGroundDriverRulesAdvisor(BuildWaveYITradeFixture());

            Assert.AreEqual("tactics_ground_driver_grid_rules_ready", plan.Status);
            Assert.AreEqual(1000, plan.DefaultGroundCellCm);
            Assert.AreEqual(5, plan.GroundLocomotionsCount);
            Assert.AreEqual(5000, plan.IndirectApexCm);
            Assert.AreEqual(1, plan.GroundDefinitionVersion);
            Assert.IsTrue(plan.SquareGridWindowAnchoredAtHostRoomNeverHex);
            Assert.IsTrue(plan.PlacesPlayersNpcsAndThingsOnSharedWindowDomain);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+chart/ground", plan.CheckChartGroundCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void TacticsDetachmentRosterRulesAdvisor_Exposes6StableSlots3sHysteresisAndRedactedProjection()
        {
            var plan = TacSimEconomyParsers.BuildTacticsDetachmentRosterRulesAdvisor(BuildWaveYITradeFixture());

            Assert.AreEqual("tactics_detachment_roster_succession_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.DefaultSlotCount);
            Assert.AreEqual(3000, plan.DefaultReturnHysteresisMs);
            Assert.AreEqual(3, plan.ControllerKindsCount);
            Assert.AreEqual(3, plan.ConnectionStatesCount);
            Assert.IsTrue(plan.OneBasedSlotsRetainHolesNeverRenumberedOnSuccession);
            Assert.IsTrue(plan.AutomatedMindNeverHumanPrincipalAndProjectionOmitsHealth);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYIButtonsAndResetsState()
        {
            var root = new GameObject("WaveYIRoot");
            try
            {
                var trade = BuildWaveYITradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTacticsGroundDriverRules);
                Assert.AreEqual("tactics_ground_driver_grid_rules_ready", panels.LatestTacticsGroundDriverRules.Status);
                Assert.IsNotNull(panels.LatestTacticsDetachmentRosterRules);
                Assert.AreEqual("tactics_detachment_roster_succession_rules_ready", panels.LatestTacticsDetachmentRosterRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_gnd_ground", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_gnd_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_gnd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_rst_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_rst_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_rst_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+tv",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+sortie/plans",
                        "+tv"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTacticsGroundDriverRules);
                Assert.IsNull(panels.LatestTacticsDetachmentRosterRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_gnd_ground", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_rst_crew", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
