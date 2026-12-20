using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UH (PR 169): Arena Runtime Separate Card/ROM Floors + Underwriting Policy Chain & CloseProof.
    /// </summary>
    public sealed class TacSimWaveUHArenaRuntimeFloorsAndUnderwritingPolicyChainTests
    {
        private static TacSimTradeAndShipState BuildWaveUHTradeFixture(string venue = "ceres")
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
        public void ArenaRuntimeFloorsAdvisor_ReportsSeparateCardRomFloorsSixSlotsWreckGateAndHalfOpenRenewal()
        {
            var rnt = TacSimEconomyParsers.BuildArenaRuntimeFloorsRulesAdvisor(BuildWaveUHTradeFixture());
            Assert.AreEqual("arena_runtime_floors_rules_ready", rnt.Status);
            Assert.AreEqual(6, rnt.MaxManualRuleSlots);
            Assert.IsTrue(rnt.UngovernedCardsFloorLiftsToZeroWhileRomHoldsFloor);
            Assert.IsTrue(rnt.WreckedHullsNeverPermittedNonMindManualOnly);
            Assert.IsTrue(rnt.RenewalBoundaryStrictlyHalfOpenNoStaleTruth);
            Assert.IsTrue(rnt.SamplePeriodMustMatchLiveCoreCadence);
            Assert.AreEqual(3, rnt.Rules.Count);
            Assert.AreEqual("+minds", rnt.CheckMindsCommand);
            Assert.AreEqual("+core", rnt.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", rnt.CheckPlansCommand);
        }

        [Test]
        public void UnderwritingPolicyChainAdvisor_ReportsByteBoundsMonotoneHullChainAndAuditedCloseProof()
        {
            var pol = TacSimEconomyParsers.BuildUnderwritingPolicyChainRulesAdvisor(BuildWaveUHTradeFixture());
            Assert.AreEqual("underwriting_policy_chain_rules_ready", pol.Status);
            Assert.AreEqual(81920, pol.PolicyMaxBytes);
            Assert.AreEqual(16384, pol.TerminalMaxBytes);
            Assert.AreEqual(8192, pol.ReceiptMaxBytes);
            Assert.AreEqual(4096, pol.ExposureAndHullMaxBytes);
            Assert.IsTrue(pol.MonotonePerHullSequenceRetainedAfterRelease);
            Assert.IsTrue(pol.CloseProofRecheckedAndImmutableWindowEvaluated);
            Assert.AreEqual(3, pol.Rules.Count);
            Assert.AreEqual("+ship", pol.CheckShipCommand);
            Assert.AreEqual("+credit", pol.CheckCreditCommand);
            Assert.AreEqual("+market", pol.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUHButtonsAndResetsState()
        {
            var root = new GameObject("WaveUHRoot");
            try
            {
                var trade = BuildWaveUHTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestArenaRuntimeFloorsRules);
                Assert.AreEqual("arena_runtime_floors_rules_ready", panels.LatestArenaRuntimeFloorsRules.Status);
                Assert.IsNotNull(panels.LatestUnderwritingPolicyChainRules);
                Assert.AreEqual("underwriting_policy_chain_rules_ready", panels.LatestUnderwritingPolicyChainRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rnt_flr_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rnt_flr_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rnt_flr_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_pol_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_pol_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_pol_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+sortie/plans",
                        "+ship",
                        "+credit",
                        "+market",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestArenaRuntimeFloorsRules);
                Assert.IsNull(panels.LatestUnderwritingPolicyChainRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
