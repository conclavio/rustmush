using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YG (PR 272): Managed Title Birth Index &amp; Core Provenance Notes + Pure Posting Engine Bounds &amp; 13 Frozen Capabilities.
    /// </summary>
    public sealed class TacSimWaveYGManagedTitleBirthAndPostingEngineBoundsTests
    {
        private static TacSimTradeAndShipState BuildWaveYGTradeFixture(string venue = "ceres")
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
        public void EconomyManagedTitleBirthRulesAdvisor_ExposesCharterCorePolicyAndUnprunedNotes()
        {
            var plan = TacSimEconomyParsers.BuildEconomyManagedTitleBirthRulesAdvisor(BuildWaveYGTradeFixture());

            Assert.AreEqual("economy_managed_title_birth_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.TitleBirthKindsCount);
            Assert.AreEqual(7, plan.BlockedGenericAssetOpsCount);
            Assert.IsTrue(plan.UnavailableIndexFailsClosedOnUnfreeze);
            Assert.IsTrue(plan.CatalogOwnerLifecycleEditsCannotRemovePolicy);
            Assert.IsTrue(plan.UngovernedCoreNoteReplayVerifiedNeverPruned);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPostingEngineBoundsRulesAdvisor_Exposes256KiBEntry64HoldsAnd13Capabilities()
        {
            var plan = TacSimEconomyParsers.BuildEconomyPostingEngineBoundsRulesAdvisor(BuildWaveYGTradeFixture());

            Assert.AreEqual("economy_posting_engine_bounds_rules_ready", plan.Status);
            Assert.AreEqual(256, plan.MaxLinesPerTx);
            Assert.AreEqual(512, plan.MaxMemoBytes);
            Assert.AreEqual(4096, plan.MaxDescriptionBytes);
            Assert.AreEqual(262144, plan.MaxEntryBytes);
            Assert.AreEqual(32, plan.MaxAssetOpsPerPlan);
            Assert.AreEqual(32, plan.MaxCustodyOpsPerPlan);
            Assert.AreEqual(16, plan.MaxEncumbrancesPerAsset);
            Assert.AreEqual(8, plan.MaxApproversPerRequest);
            Assert.AreEqual(86400, plan.ApprovalTtlSecs);
            Assert.AreEqual(4, plan.MaxPendingPerRequester);
            Assert.AreEqual(16, plan.MaxPendingPerAccount);
            Assert.AreEqual(32, plan.MaxHoldOpsPerPlan);
            Assert.AreEqual(64, plan.MaxActiveHoldsPerAccount);
            Assert.AreEqual(128, plan.MaxPostsPerSweep);
            Assert.AreEqual(13, plan.FrozenCapabilitiesCount);
            Assert.IsTrue(plan.LiveAuthEvalDefaultsFalseWithFailClosedCustody);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYGButtonsAndResetsState()
        {
            var root = new GameObject("WaveYGRoot");
            try
            {
                var trade = BuildWaveYGTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyManagedTitleBirthRules);
                Assert.AreEqual("economy_managed_title_birth_rules_ready", panels.LatestEconomyManagedTitleBirthRules.Status);
                Assert.IsNotNull(panels.LatestEconomyPostingEngineBoundsRules);
                Assert.AreEqual("economy_posting_engine_bounds_rules_ready", panels.LatestEconomyPostingEngineBoundsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_mtb_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_mtb_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_mtb_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_eng_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_eng_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_eng_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+core",
                        "+bay ship",
                        "+credit",
                        "+credit",
                        "+market",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyManagedTitleBirthRules);
                Assert.IsNull(panels.LatestEconomyPostingEngineBoundsRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ecn_mtb_core", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ecn_eng_credit", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
