using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UZ (PR 187 — completes U-series): Onboarding Chargen Gate + Underwriting Coverage Window.
    /// </summary>
    public sealed class TacSimWaveUZOnboardingGateAndCoverageWindowTests
    {
        private static TacSimTradeAndShipState BuildWaveUZTradeFixture(string venue = "ceres")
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
        public void OnboardingChargenGateAdvisor_ReportsNineteenVerbsSixQueriesPreComsysAndExitOverride()
        {
            var onb = TacSimEconomyParsers.BuildOnboardingChargenGateRulesAdvisor(BuildWaveUZTradeFixture());
            Assert.AreEqual("onboarding_chargen_gate_rules_ready", onb.Status);
            Assert.AreEqual(19, onb.AllowedVerbsCount);
            Assert.AreEqual(6, onb.AllowedQueriesCount);
            Assert.IsTrue(onb.RunsBeforeComsysAliasStage);
            Assert.IsTrue(onb.BlocksAnyLineResolvingToExit);
            Assert.IsTrue(onb.RespectsOpenInputContextDepth);
            Assert.AreEqual(3, onb.Rules.Count);
            Assert.AreEqual("+quest", onb.CheckQuestCommand);
            Assert.AreEqual("+ship", onb.CheckShipCommand);
            Assert.AreEqual("+coop", onb.CheckCoopCommand);
        }

        [Test]
        public void UnderwritingCoverageWindowAdvisor_ReportsNonzeroGenerationHalfOpenTermAndPostExpiryMaturity()
        {
            var wnd = TacSimEconomyParsers.BuildUnderwritingCoverageWindowRulesAdvisor(BuildWaveUZTradeFixture());
            Assert.AreEqual("underwriting_coverage_window_rules_ready", wnd.Status);
            Assert.IsTrue(wnd.RequiresNonzeroClockGeneration);
            Assert.IsTrue(wnd.StartInclusiveEndExclusive);
            Assert.IsTrue(wnd.RollbackCannotPullPreStartLoss);
            Assert.IsTrue(wnd.PostExpiryClaimDelayStillMatures);
            Assert.IsTrue(wnd.ExpiryNeverReleasesRetainedLiability);
            Assert.AreEqual(3, wnd.Rules.Count);
            Assert.AreEqual("+ship", wnd.CheckShipCommand);
            Assert.AreEqual("+credit", wnd.CheckCreditCommand);
            Assert.AreEqual("+market", wnd.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUZButtonsAndResetsState()
        {
            var root = new GameObject("WaveUZRoot");
            try
            {
                var trade = BuildWaveUZTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestOnboardingChargenGateRules);
                Assert.AreEqual("onboarding_chargen_gate_rules_ready", panels.LatestOnboardingChargenGateRules.Status);
                Assert.IsNotNull(panels.LatestUnderwritingCoverageWindowRules);
                Assert.AreEqual("underwriting_coverage_window_rules_ready", panels.LatestUnderwritingCoverageWindowRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("onb_gat_quest", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("onb_gat_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("onb_gat_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_wnd_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_wnd_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_wnd_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+quest",
                        "+ship",
                        "+coop",
                        "+ship",
                        "+credit",
                        "+market",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestOnboardingChargenGateRules);
                Assert.IsNull(panels.LatestUnderwritingCoverageWindowRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
