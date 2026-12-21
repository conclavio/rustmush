using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WS (PR 232): Published Governed Hardware Industry Recipes + Prospective Lobby Class Caps.
    /// </summary>
    public sealed class TacSimWaveWSHardwareRecipesAndLobbyCapsTests
    {
        private static TacSimTradeAndShipState BuildWaveWSTradeFixture(string venue = "ceres")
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
        public void HardwarePublishedRecipesRulesAdvisor_ExposesRecipesPackInertAndExactValidator()
        {
            var plan = TacSimEconomyParsers.BuildHardwarePublishedRecipesRulesAdvisor(BuildWaveWSTradeFixture());

            Assert.AreEqual("hardware_published_recipes_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.PublishedRecipesCount);
            Assert.AreEqual(4, plan.PackEntriesCount);
            Assert.IsTrue(plan.InertUntilOwnerPublishesExactBytes);
            Assert.IsTrue(plan.ExactRecipeValidatorPerOwner);
            Assert.IsTrue(plan.NoActorAccountOrStockSynthesizedOnRegister);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void MatchLobbyClassCapsRulesAdvisor_ExposesTeamsVolatileCapsOwnershipAndDisclosure()
        {
            var plan = TacSimEconomyParsers.BuildMatchLobbyClassCapsRulesAdvisor(BuildWaveWSTradeFixture());

            Assert.AreEqual("match_lobby_class_caps_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.OocTeamsCount);
            Assert.IsTrue(plan.SelectionVolatileRunningCapsDurable);
            Assert.IsTrue(plan.SlotOwnershipDeterminesPilotVsDefault);
            Assert.IsTrue(plan.DoctrineOnlySubstitutesNonDoctrineWhenBothSidesPresent);
            Assert.IsTrue(plan.DisclosureScopedToOwnerLeadOrStaff);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWSButtonsAndResetsState()
        {
            var root = new GameObject("WaveWSRoot");
            try
            {
                var trade = BuildWaveWSTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHardwarePublishedRecipesRules);
                Assert.AreEqual("hardware_published_recipes_rules_ready", panels.LatestHardwarePublishedRecipesRules.Status);
                Assert.IsNotNull(panels.LatestMatchLobbyClassCapsRules);
                Assert.AreEqual("match_lobby_class_caps_rules_ready", panels.LatestMatchLobbyClassCapsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hrd_rcp_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hrd_rcp_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hrd_rcp_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_cap_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_cap_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_cap_core", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+core",
                        "+works",
                        "+bay ship",
                        "+sortie/plans",
                        "+minds",
                        "+core"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHardwarePublishedRecipesRules);
                Assert.IsNull(panels.LatestMatchLobbyClassCapsRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("hrd_rcp_core", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mtc_cap_plans", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
