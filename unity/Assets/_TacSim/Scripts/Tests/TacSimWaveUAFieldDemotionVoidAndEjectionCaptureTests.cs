using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UA (PR 162): Field Demotion & IC Void Snapshot + Cockpit Ejection & Deterministic Capture Draw.
    /// </summary>
    public sealed class TacSimWaveUAFieldDemotionVoidAndEjectionCaptureTests
    {
        private static TacSimTradeAndShipState BuildWaveUATradeFixture(string venue = "ceres")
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
        public void FieldDemotionVoidAdvisor_ReportsConditionPlanRemainsVsWreckVoidSnapshotAndOfflineMail()
        {
            var cls = TacSimEconomyParsers.BuildFieldDemotionVoidRulesAdvisor(BuildWaveUATradeFixture());
            Assert.AreEqual("field_demotion_void_rules_ready", cls.Status);
            Assert.IsTrue(cls.UsesIcConditionPlanNeverOocDiff);
            Assert.IsTrue(cls.IrrecoverableRigDropsRemainsCarrierStaysWreck);
            Assert.IsTrue(cls.VoidEndReturnsLastWorldSnapshotZeroStandingWrite);
            Assert.IsTrue(cls.FriendlyFireStandingVoidableByShooterLeader);
            Assert.IsTrue(cls.AbsentOwnersNotifiedAndMailedOnLoss);
            Assert.AreEqual(3, cls.Rules.Count);
            Assert.AreEqual("+tv", cls.CheckTvCommand);
            Assert.AreEqual("+salvage", cls.CheckSalvageCommand);
            Assert.AreEqual("+sortie/plans", cls.CheckSortiePlansCommand);
        }

        [Test]
        public void FieldEjectionCaptureAdvisor_ReportsSeatedDoomedGateFnv1aCaptureDrawAndCockpitHold()
        {
            var ejc = TacSimEconomyParsers.BuildFieldEjectionCaptureRulesAdvisor(BuildWaveUATradeFixture());
            Assert.AreEqual("field_ejection_capture_rules_ready", ejc.Status);
            Assert.IsTrue(ejc.SeatedInsideCockpitRequiredRemoteRefused);
            Assert.IsTrue(ejc.DoomedRequiresUnableToReturnOrDamagedControl);
            Assert.IsTrue(ejc.DeterministicFnv1aCaptureDrawOverCarrierHolder);
            Assert.IsTrue(ejc.ReleasesSeatImmediatelyAndHoldsBodyInCockpitUntilPickup);
            Assert.IsTrue(ejc.RestartDropsRamPendingRequestCleanly);
            Assert.AreEqual(3, ejc.Rules.Count);
            Assert.AreEqual("+sortie/plans", ejc.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", ejc.CheckSortieCrewCommand);
            Assert.AreEqual("+ship", ejc.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUAButtonsAndResetsState()
        {
            var root = new GameObject("WaveUARoot");
            try
            {
                var trade = BuildWaveUATradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFieldDemotionVoidRules);
                Assert.AreEqual("field_demotion_void_rules_ready", panels.LatestFieldDemotionVoidRules.Status);
                Assert.IsNotNull(panels.LatestFieldEjectionCaptureRules);
                Assert.AreEqual("field_ejection_capture_rules_ready", panels.LatestFieldEjectionCaptureRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_cls_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_cls_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_cls_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_ejc_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_ejc_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_ejc_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+salvage",
                        "+sortie/plans",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+ship",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFieldDemotionVoidRules);
                Assert.IsNull(panels.LatestFieldEjectionCaptureRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
