using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WR (PR 231): Atomic Lobby Selection Pin Retention + Authenticated Original Access Lens.
    /// </summary>
    public sealed class TacSimWaveWRSelectionPinsAndOriginalAccessTests
    {
        private static TacSimTradeAndShipState BuildWaveWRTradeFixture(string venue = "ceres")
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
        public void MatchSelectionPinRetentionRulesAdvisor_ExposesStatesScopesAtomicPublishAndDedup()
        {
            var plan = TacSimEconomyParsers.BuildMatchSelectionPinRetentionRulesAdvisor(BuildWaveWRTradeFixture());

            Assert.AreEqual("match_selection_pin_retention_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.ActiveChoiceStatesCount);
            Assert.AreEqual(2, plan.ReferenceRecordPrefixesCount);
            Assert.IsTrue(plan.FollowUsesOwnerRetainedHeadNoExtraRoot);
            Assert.IsTrue(plan.SynchronousAtomicPublishAfterValidation);
            Assert.IsTrue(plan.DedupesSharedRevisionsAcrossHullsIncludingRom);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void MatchOriginalAccessLensRulesAdvisor_ExposesHandlesZeroCacheSealedPinAndCheckout()
        {
            var plan = TacSimEconomyParsers.BuildMatchOriginalAccessLensRulesAdvisor(BuildWaveWRTradeFixture());

            Assert.AreEqual("match_original_access_lens_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.OwnerReadSeamsCount);
            Assert.IsTrue(plan.ZeroWorldCacheOfCommercialAuthority);
            Assert.IsTrue(plan.PersonalPaidAdmitsSealedPinOnly);
            Assert.IsTrue(plan.DetachedLegacyContextCannotAuthorizeFiled);
            Assert.IsTrue(plan.CheckoutBuildsFreshAccessFromCurrentRoster);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWRButtonsAndResetsState()
        {
            var root = new GameObject("WaveWRRoot");
            try
            {
                var trade = BuildWaveWRTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMatchSelectionPinRetentionRules);
                Assert.AreEqual("match_selection_pin_retention_rules_ready", panels.LatestMatchSelectionPinRetentionRules.Status);
                Assert.IsNotNull(panels.LatestMatchOriginalAccessLensRules);
                Assert.AreEqual("match_original_access_lens_rules_ready", panels.LatestMatchOriginalAccessLensRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_sel_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_sel_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_sel_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_org_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_org_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mtc_org_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+ship",
                        "+minds",
                        "+core",
                        "+market"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMatchSelectionPinRetentionRules);
                Assert.IsNull(panels.LatestMatchOriginalAccessLensRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mtc_sel_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mtc_org_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
