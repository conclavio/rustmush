using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XS (PR 258): Field-Unit Condition &amp; Hull Epochs + Workshop Stripping &amp; Contraband Hot Parts.
    /// </summary>
    public sealed class TacSimWaveXSFieldConditionAndWorkshopContrabandTests
    {
        private static TacSimTradeAndShipState BuildWaveXSTradeFixture(string venue = "ceres")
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
        public void TacticsFieldConditionRulesAdvisor_Exposes6StatesLocalizedSurvivalAndAntiRollback()
        {
            var plan = TacSimEconomyParsers.BuildTacticsFieldConditionRulesAdvisor(BuildWaveXSTradeFixture());

            Assert.AreEqual("tactics_field_unit_condition_rules_ready", plan.Status);
            Assert.AreEqual(1024, plan.MaxFieldCustodyUnits);
            Assert.AreEqual(5, plan.ComponentConditionsCount);
            Assert.AreEqual(5, plan.SectionConditionsCount);
            Assert.AreEqual(6, plan.OperationalStatesCount);
            Assert.IsTrue(plan.SurvivingSectionsKeepComponentsAcrossMissionKill);
            Assert.IsTrue(plan.RecoverableDefeatsKeepHullEpochOpenUntilBaseRecovery);
            Assert.IsTrue(plan.RefusesOocRollbackAndRevisionRegressionOnIcUnits);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+salvage", plan.CheckSalvageCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void TacticsWorkshopContrabandRulesAdvisor_Exposes2048CapsBayPendingBlockAndHotParts()
        {
            var plan = TacSimEconomyParsers.BuildTacticsWorkshopContrabandRulesAdvisor(BuildWaveXSTradeFixture());

            Assert.AreEqual("tactics_workshop_strip_contraband_rules_ready", plan.Status);
            Assert.AreEqual(2048, plan.MaxStrippedComponents);
            Assert.AreEqual(2048, plan.MaxWorkshopOrders);
            Assert.AreEqual(2, plan.ContrabandReasonsCount);
            Assert.AreEqual(3, plan.StripAuthorizationModesCount);
            Assert.IsTrue(plan.BayStripRefusedWhileSalvageTitlePending);
            Assert.IsTrue(plan.ContrabandHotPartsRefusedByLawfulWorkshopsUntilCleared);
            Assert.IsTrue(plan.UnlawfulFieldHotStripLogsBlackBoxSilently);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+salvage", plan.CheckSalvageCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXSButtonsAndResetsState()
        {
            var root = new GameObject("WaveXSRoot");
            try
            {
                var trade = BuildWaveXSTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTacticsFieldConditionRules);
                Assert.AreEqual("tactics_field_unit_condition_rules_ready", panels.LatestTacticsFieldConditionRules.Status);
                Assert.IsNotNull(panels.LatestTacticsWorkshopContrabandRules);
                Assert.AreEqual("tactics_workshop_strip_contraband_rules_ready", panels.LatestTacticsWorkshopContrabandRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_cnd_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_cnd_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_cnd_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_wks_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_wks_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_wks_salvage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+salvage",
                        "+bay ship",
                        "+bay ship",
                        "+works",
                        "+salvage"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTacticsFieldConditionRules);
                Assert.IsNull(panels.LatestTacticsWorkshopContrabandRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_cnd_tv", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_wks_bay", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
