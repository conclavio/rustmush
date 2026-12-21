using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VK (PR 198): Atomic Profile Runtime Switch + Closed 6-Objective Squad Order Semantics.
    /// </summary>
    public sealed class TacSimWaveVKProfileRuntimeSwitchAndSquadOrderSemanticsTests
    {
        private static TacSimTradeAndShipState BuildWaveVKTradeFixture(string venue = "ceres")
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
        public void ProfileRuntimeSwitchAdvisor_ReportsCooldownMaskMemoryPreservationAndSplitFloors()
        {
            var prf = TacSimEconomyParsers.BuildProfileRuntimeSwitchRulesAdvisor(BuildWaveVKTradeFixture());
            Assert.AreEqual("profile_runtime_switch_rules_ready", prf.Status);
            Assert.AreEqual(10000, prf.SwitchCooldownMs);
            Assert.AreEqual(6, prf.ManualOverrideSlotMaskBits);
            Assert.IsTrue(prf.BindsCatalogBeforeMutatingLiveState);
            Assert.IsTrue(prf.PreservesMemoryByteIdenticalAcrossSwitch);
            Assert.IsTrue(prf.SeparateCardsAndRomFloorsSupported);
            Assert.AreEqual(3, prf.Rules.Count);
            Assert.AreEqual("+minds", prf.CheckMindsCommand);
            Assert.AreEqual("+core", prf.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", prf.CheckSortiePlansCommand);
        }

        [Test]
        public void SquadOrderSemanticsAdvisor_ReportsSixObjectivesThreeBandsTtlHorizonAndDoubleValidation()
        {
            var ord = TacSimEconomyParsers.BuildSquadOrderSemanticsRulesAdvisor(BuildWaveVKTradeFixture());
            Assert.AreEqual("squad_order_semantics_rules_ready", ord.Status);
            Assert.AreEqual(6, ord.ClosedObjectivesCount);
            Assert.AreEqual(3, ord.ClosedRangeBandsCount);
            Assert.AreEqual(1000, ord.MinTtlMs);
            Assert.AreEqual(600000, ord.MaxTtlMs);
            Assert.AreEqual(600000, ord.MaxHorizonMs);
            Assert.AreEqual(360000, ord.ScreenArcExclusiveMdeg);
            Assert.IsTrue(ord.DoubleValidatedNoIoOrWallClock);
            Assert.AreEqual(3, ord.Rules.Count);
            Assert.AreEqual("+sortie/plans", ord.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", ord.CheckSortieCrewCommand);
            Assert.AreEqual("+minds", ord.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVKButtonsAndResetsState()
        {
            var root = new GameObject("WaveVKRoot");
            try
            {
                var trade = BuildWaveVKTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestProfileRuntimeSwitchRules);
                Assert.AreEqual("profile_runtime_switch_rules_ready", panels.LatestProfileRuntimeSwitchRules.Status);
                Assert.IsNotNull(panels.LatestSquadOrderSemanticsRules);
                Assert.AreEqual("squad_order_semantics_rules_ready", panels.LatestSquadOrderSemanticsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prf_rnt_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prf_rnt_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prf_rnt_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_ord_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_ord_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dlb_ord_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+sortie/plans",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+minds",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestProfileRuntimeSwitchRules);
                Assert.IsNull(panels.LatestSquadOrderSemanticsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
