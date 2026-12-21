using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XQ (PR 256): Field Engineering Tenders &amp; Workshop Boundary + Universal Tow Recovery.
    /// </summary>
    public sealed class TacSimWaveXQFieldEngineeringAndTowRecoveryTests
    {
        private static TacSimTradeAndShipState BuildWaveXQTradeFixture(string venue = "ceres")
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
        public void TacticsFieldEngineeringRulesAdvisor_ExposesTenderReachSparesAndWorkshopBoundary()
        {
            var plan = TacSimEconomyParsers.BuildTacticsFieldEngineeringRulesAdvisor(BuildWaveXQTradeFixture());

            Assert.AreEqual("tactics_field_engineering_tender_rules_ready", plan.Status);
            Assert.AreEqual(1000, plan.DefaultMaxTenderServiceDistanceCm);
            Assert.AreEqual(25, plan.DefaultSparePartsKgPerStructuralPoint);
            Assert.AreEqual(10, plan.DefaultUnjamSparePartsKg);
            Assert.AreEqual(256, plan.MaxFieldTenders);
            Assert.AreEqual(2048, plan.MaxFieldEngineeringLogs);
            Assert.IsTrue(plan.RefusesDestroyedSectionsDestroyedComponentsAndIrrecoverableWrecks);
            Assert.IsTrue(plan.TenderMustBeOperationalOrUnarmedOutsideCombat);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
        }

        [Test]
        public void TacticsTowRecoveryRulesAdvisor_Exposes2xRatio10mReachAnd1024Ops()
        {
            var plan = TacSimEconomyParsers.BuildTacticsTowRecoveryRulesAdvisor(BuildWaveXQTradeFixture());

            Assert.AreEqual("tactics_tow_recovery_coupling_rules_ready", plan.Status);
            Assert.AreEqual(2000, plan.MaxTowMassRatioPermille);
            Assert.AreEqual(1000, plan.DefaultMaxAttachDistanceCm);
            Assert.AreEqual(1024, plan.MaxRecoveryOperations);
            Assert.IsTrue(plan.RequiresNonZeroDryMassAndPositiveDimensions);
            Assert.IsTrue(plan.TotalLadenMassIncludesDryPlusRetainedCargo);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+salvage", plan.CheckSalvageCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXQButtonsAndResetsState()
        {
            var root = new GameObject("WaveXQRoot");
            try
            {
                var trade = BuildWaveXQTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTacticsFieldEngineeringRules);
                Assert.AreEqual("tactics_field_engineering_tender_rules_ready", panels.LatestTacticsFieldEngineeringRules.Status);
                Assert.IsNotNull(panels.LatestTacticsTowRecoveryRules);
                Assert.AreEqual("tactics_tow_recovery_coupling_rules_ready", panels.LatestTacticsTowRecoveryRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_eng_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_eng_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_eng_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_tow_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_tow_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_tow_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+bay ship",
                        "+works",
                        "+salvage",
                        "+tv",
                        "+ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTacticsFieldEngineeringRules);
                Assert.IsNull(panels.LatestTacticsTowRecoveryRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_eng_tv", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_tow_salvage", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
