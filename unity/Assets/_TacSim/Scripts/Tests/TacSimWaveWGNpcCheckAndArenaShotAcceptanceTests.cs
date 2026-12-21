using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WG (PR 220 Milestone): NPC Grounding check Ability + Arena Shot Acceptance.
    /// </summary>
    public sealed class TacSimWaveWGNpcCheckAndArenaShotAcceptanceTests
    {
        private static TacSimTradeAndShipState BuildWaveWGTradeFixture(string venue = "ceres")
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
        public void NpcGroundingCheckRulesAdvisor_ExposesAbilityBoundsTagThresholdAndOwnSheetRoll()
        {
            var plan = TacSimEconomyParsers.BuildNpcGroundingCheckRulesAdvisor(BuildWaveWGTradeFixture());

            Assert.AreEqual("npc_grounding_check_rules_ready", plan.Status);
            Assert.AreEqual("check", plan.AbilityName);
            Assert.AreEqual(7, plan.DefaultDifficulty);
            Assert.AreEqual(30, plan.MaxDifficulty);
            Assert.AreEqual(10, plan.ModifierBound);
            Assert.AreEqual(3, plan.CapabilityTagMinDots);
            Assert.AreEqual(3, plan.RatingsCount);
            Assert.IsTrue(plan.EngineRollsAfterModelTurnOnOwnSheetOnly);
            Assert.IsTrue(plan.ConceptNeverBecomesMachineTag);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+quest", plan.CheckQuestCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void ArenaShotAcceptanceRulesAdvisor_ExposesRefusalOrderOriginsAndPinnedLaunchEye()
        {
            var plan = TacSimEconomyParsers.BuildArenaShotAcceptanceRulesAdvisor(BuildWaveWGTradeFixture());

            Assert.AreEqual("arena_shot_acceptance_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.RefusalOrderStepsCount);
            Assert.AreEqual(4, plan.FiredByOriginsCount);
            Assert.AreEqual("cannon", plan.DefaultWeaponId);
            Assert.AreEqual(0, plan.BeamFlightMs);
            Assert.IsTrue(plan.PowerCheckedLastInRefusalOrder);
            Assert.IsTrue(plan.BlockedOrFullCoverShotsAcceptedNoFreeProbe);
            Assert.IsTrue(plan.LaunchEyePinnedForInFlightResolution);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWGButtonsAndResetsState()
        {
            var root = new GameObject("WaveWGRoot");
            try
            {
                var trade = BuildWaveWGTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestNpcGroundingCheckRules);
                Assert.AreEqual("npc_grounding_check_rules_ready", panels.LatestNpcGroundingCheckRules.Status);
                Assert.IsNotNull(panels.LatestArenaShotAcceptanceRules);
                Assert.AreEqual("arena_shot_acceptance_rules_ready", panels.LatestArenaShotAcceptanceRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_agt_quest", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_agt_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sht_agt_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_wpn_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_wpn_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_wpn_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+quest",
                        "+sortie/crew",
                        "+ship",
                        "+sortie/plans",
                        "+bay ship",
                        "+ship",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestNpcGroundingCheckRules);
                Assert.IsNull(panels.LatestArenaShotAcceptanceRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
