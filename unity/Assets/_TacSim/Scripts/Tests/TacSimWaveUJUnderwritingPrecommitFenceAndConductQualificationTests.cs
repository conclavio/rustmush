using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UJ (PR 171): Underwriting Precommit Custody Fence + Conduct Qualification Proof.
    /// </summary>
    public sealed class TacSimWaveUJUnderwritingPrecommitFenceAndConductQualificationTests
    {
        private static TacSimTradeAndShipState BuildWaveUJTradeFixture(string venue = "ceres")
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
        public void UnderwritingPrecommitFenceAdvisor_ReportsThreeIntentsStaleGateAndLiveCustodyRecheck()
        {
            var fnc = TacSimEconomyParsers.BuildUnderwritingPrecommitFenceRulesAdvisor(BuildWaveUJTradeFixture());
            Assert.AreEqual("underwriting_precommit_fence_rules_ready", fnc.Status);
            Assert.AreEqual(3, fnc.CheckedIntentVariantsCount);
            Assert.IsTrue(fnc.RefusalOnlyReturnsStaleOnDrift);
            Assert.IsTrue(fnc.RechecksDepartureOrCloseLiveAtPrecommit);
            Assert.IsTrue(fnc.VerifiesIssuerReferencesAndPayerAccountsFresh);
            Assert.IsTrue(fnc.RechecksCurrentConductTrialProofWhenPresent);
            Assert.AreEqual(3, fnc.Rules.Count);
            Assert.AreEqual("+ship", fnc.CheckShipCommand);
            Assert.AreEqual("+credit", fnc.CheckCreditCommand);
            Assert.AreEqual("+market", fnc.CheckMarketCommand);
        }

        [Test]
        public void UnderwritingConductQualificationAdvisor_ReportsSixteenSelectorsTwoRolesAndSingleProfileProof()
        {
            var qlf = TacSimEconomyParsers.BuildUnderwritingConductQualificationRulesAdvisor(BuildWaveUJTradeFixture());
            Assert.AreEqual("underwriting_conduct_qualification_rules_ready", qlf.Status);
            Assert.AreEqual(16, qlf.MaxProductSelectionsAndApprovalsPerProduct);
            Assert.AreEqual(2, qlf.SafeConductRolesCount);
            Assert.IsTrue(qlf.RequiresSingleSelectedGovernedScriptedProfile);
            Assert.IsTrue(qlf.DecodedApprovalAloneNeverPublishesWithoutRollProof);
            Assert.IsTrue(qlf.MultiProfileCatalogPresenceInsufficient);
            Assert.AreEqual(3, qlf.Rules.Count);
            Assert.AreEqual("+minds", qlf.CheckMindsCommand);
            Assert.AreEqual("+ship", qlf.CheckShipCommand);
            Assert.AreEqual("+market", qlf.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUJButtonsAndResetsState()
        {
            var root = new GameObject("WaveUJRoot");
            try
            {
                var trade = BuildWaveUJTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestUnderwritingPrecommitFenceRules);
                Assert.AreEqual("underwriting_precommit_fence_rules_ready", panels.LatestUnderwritingPrecommitFenceRules.Status);
                Assert.IsNotNull(panels.LatestUnderwritingConductQualificationRules);
                Assert.AreEqual("underwriting_conduct_qualification_rules_ready", panels.LatestUnderwritingConductQualificationRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_fnc_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_fnc_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_fnc_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_qlf_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_qlf_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_qlf_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+credit",
                        "+market",
                        "+minds",
                        "+ship",
                        "+market",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestUnderwritingPrecommitFenceRules);
                Assert.IsNull(panels.LatestUnderwritingConductQualificationRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
