using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZG (PR 298): Economy Journal Fold &amp; Title-Lineage Shadow + Directional Boot Replay &amp; Durable Freeze Floors.
    /// </summary>
    public sealed class TacSimWaveZGEconomyJournalFoldAndBootReplayTests
    {
        private static TacSimTradeAndShipState BuildWaveZGTradeFixture(string venue = "ceres")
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
                    ""name"": ""MV Horizon"",
                    ""status"": ""docked"",
                    ""location"": ""{venue}"",
                    ""cargo_used_kg"": 0,
                    ""cargo_cap_kg"": 10000
                }}
            }}"));
            return trade;
        }

        [Test]
        public void BuildEconomyJournalFoldRulesAdvisor_ExposesSharedBootLiveFoldAndBoxedAudits()
        {
            var plan = TacSimEconomyParsers.BuildEconomyJournalFoldRulesAdvisor(null);
            Assert.AreEqual("economy_journal_fold_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.TitleChangingEffectKindsCount);
            Assert.AreEqual(2, plan.BoxedBootAuditFamiliesCount);
            Assert.IsTrue(plan.BootAndLiveStoreShareOneFoldFunction);
            Assert.IsTrue(plan.WriteTimeShadowDriftCheckedBeforeCheckpoint);
            Assert.IsTrue(plan.OldCheckpointsOmitSparseProofsRequiringFullReplayForCommerce);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildEconomyBootReplayRulesAdvisor_ExposesDirectionalReplayPassesAndDurableFreeze()
        {
            var plan = TacSimEconomyParsers.BuildEconomyBootReplayRulesAdvisor(null);
            Assert.AreEqual("economy_boot_replay_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.BootExtraReconciliationPassesCount);
            Assert.IsTrue(plan.LaggingProjectionSilentlyReDerivedToJournalHead);
            Assert.IsTrue(plan.DriftAheadOrConservationBreakLatchesDurableFreeze);
            Assert.IsTrue(plan.MissingAssetDocRebuildsFrozenUnjournaledDocNotLoaded);
            Assert.IsTrue(plan.CustodyNoneWarnsNeverFreezesSomeFalseFreezes);
            Assert.IsTrue(plan.MetaPersistedEveryBootForDurableFreezeAndAllocatorFloors);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WaveZGCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZGPanelsTest");
            try
            {
                var trade = BuildWaveZGTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyJournalFoldRules);
                Assert.AreEqual("economy_journal_fold_rules_ready", panels.LatestEconomyJournalFoldRules.Status);
                Assert.IsNotNull(panels.LatestEconomyBootReplayRules);
                Assert.AreEqual("economy_boot_replay_rules_ready", panels.LatestEconomyBootReplayRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_fld_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_fld_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_fld_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_bot_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_bot_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_bot_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+market",
                        "+coop",
                        "+credit",
                        "+coop",
                        "+market"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyJournalFoldRules);
                Assert.IsNull(panels.LatestEconomyBootReplayRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_fld_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_bot_credit", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
