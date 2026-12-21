using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UF (PR 167): House Mind Attestation Tick + IC Corridor Return & Anti-Passage-Skip.
    /// </summary>
    public sealed class TacSimWaveUFHouseMindAttestationAndIcCorridorReturnTests
    {
        private static TacSimTradeAndShipState BuildWaveUFTradeFixture(string venue = "ceres")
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
        public void HouseMindAttestationAdvisor_ReportsFiveSecondTickFourReadsThreeTriesAndStatelessCuratorSafety()
        {
            var att = TacSimEconomyParsers.BuildHouseMindAttestationRulesAdvisor(BuildWaveUFTradeFixture());
            Assert.AreEqual("house_mind_attestation_rules_ready", att.Status);
            Assert.AreEqual(5, att.AttestationTickSeconds);
            Assert.AreEqual(4, att.MaxReadsPerFire);
            Assert.AreEqual(3, att.MaxAttestTriesPerGeneration);
            Assert.IsTrue(att.UnattestableAndRevokedNeverSubmitted);
            Assert.IsTrue(att.ZeroDurableMemoryCuratorRaceSafe);
            Assert.AreEqual(3, att.Rules.Count);
            Assert.AreEqual("+minds", att.CheckMindsCommand);
            Assert.AreEqual("+core", att.CheckCoreCommand);
            Assert.AreEqual("+market", att.CheckMarketCommand);
        }

        [Test]
        public void IcCorridorReturnAdvisor_ReportsSixPortsOneFootRouteUnforgeableStampAndOocGates()
        {
            var ret = TacSimEconomyParsers.BuildIcCorridorReturnRulesAdvisor(BuildWaveUFTradeFixture());
            Assert.AreEqual("ic_corridor_return_rules_ready", ret.Status);
            Assert.AreEqual(6, ret.CorridorPortsCount);
            Assert.AreEqual(1, ret.FootRoutePortsCount);
            Assert.IsTrue(ret.UnregisteredMarkersPreventSetForgery);
            Assert.IsTrue(ret.BlocksGlobalLimboExitsAndPassageSkip);
            Assert.IsTrue(ret.OocRefusedInPodRunningFieldShipOrCustody);
            Assert.AreEqual(3, ret.Rules.Count);
            Assert.AreEqual("+chart", ret.CheckChartCommand);
            Assert.AreEqual("+ship", ret.CheckShipCommand);
            Assert.AreEqual("+passage", ret.CheckPassageCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUFButtonsAndResetsState()
        {
            var root = new GameObject("WaveUFRoot");
            try
            {
                var trade = BuildWaveUFTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHouseMindAttestationRules);
                Assert.AreEqual("house_mind_attestation_rules_ready", panels.LatestHouseMindAttestationRules.Status);
                Assert.IsNotNull(panels.LatestIcCorridorReturnRules);
                Assert.AreEqual("ic_corridor_return_rules_ready", panels.LatestIcCorridorReturnRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hse_att_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hse_att_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hse_att_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ic_ret_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ic_ret_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ic_ret_passage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+market",
                        "+chart",
                        "+ship",
                        "+passage",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHouseMindAttestationRules);
                Assert.IsNull(panels.LatestIcCorridorReturnRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
