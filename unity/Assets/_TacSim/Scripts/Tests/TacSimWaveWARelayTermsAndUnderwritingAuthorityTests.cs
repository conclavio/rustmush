using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WA (PR 214 — W-Series Launch): Relay World Terms Front + Underwriting Publication Authority.
    /// </summary>
    public sealed class TacSimWaveWARelayTermsAndUnderwritingAuthorityTests
    {
        private static TacSimTradeAndShipState BuildWaveWATradeFixture(string venue = "ceres")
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
        public void RelayWorldTermsFrontRulesAdvisor_ExposesStarNodesClockSegmentsAndDebtRule()
        {
            var plan = TacSimEconomyParsers.BuildRelayWorldTermsFrontRulesAdvisor(BuildWaveWATradeFixture());

            Assert.AreEqual("relay_world_terms_front_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.StoryVersion);
            Assert.AreEqual(2, plan.MinFullStarVersion);
            Assert.AreEqual(5, plan.PublicNodesCount);
            Assert.AreEqual(4, plan.PublicPairsCount);
            Assert.AreEqual(4, plan.ClockSegments);
            Assert.AreEqual(2, plan.ThrottledSegments);
            Assert.AreEqual(4, plan.SuspendedSegments);
            Assert.AreEqual(2, plan.MaxCaseFacts);
            Assert.AreEqual(48, plan.MaxSourceBytes);
            Assert.AreEqual(160, plan.MaxReasonBytes);
            Assert.IsTrue(plan.HistoryOnlyNeverSecondBillingEngine);
            Assert.IsTrue(plan.CancellationPreservesExistingServiceDebt);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+relaypair", plan.CheckRelayPairCommand);
            Assert.AreEqual("+relayfleet", plan.CheckRelayFleetCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void UnderwritingPublicationAuthorityRulesAdvisor_ExposesCapabilitySourcesAndLiveFence()
        {
            var plan = TacSimEconomyParsers.BuildUnderwritingPublicationAuthorityRulesAdvisor(BuildWaveWATradeFixture());

            Assert.AreEqual("underwriting_publication_authority_rules_ready", plan.Status);
            Assert.AreEqual("economy.coverage.publish", plan.CapabilityId);
            Assert.AreEqual(64, plan.MaxPublicationSources);
            Assert.AreEqual(4, plan.AllowedSourceTagsCount);
            Assert.AreEqual(4, plan.RequiredReadyOwnersCount);
            Assert.IsTrue(plan.LivePrepareFenceReverifiesRevisions);
            Assert.IsTrue(plan.SerializedWitnessNeverGrantsAuthority);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWAButtonsAndResetsState()
        {
            var root = new GameObject("WaveWARoot");
            try
            {
                var trade = BuildWaveWATradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRelayWorldTermsFrontRules);
                Assert.AreEqual("relay_world_terms_front_rules_ready", panels.LatestRelayWorldTermsFrontRules.Status);
                Assert.IsNotNull(panels.LatestUnderwritingPublicationAuthorityRules);
                Assert.AreEqual("underwriting_publication_authority_rules_ready", panels.LatestUnderwritingPublicationAuthorityRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_wld_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_wld_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_wld_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("und_aut_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("und_aut_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("und_aut_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relaypair",
                        "+relayfleet",
                        "+credit",
                        "+credit",
                        "+ship",
                        "+market",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRelayWorldTermsFrontRules);
                Assert.IsNull(panels.LatestUnderwritingPublicationAuthorityRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
