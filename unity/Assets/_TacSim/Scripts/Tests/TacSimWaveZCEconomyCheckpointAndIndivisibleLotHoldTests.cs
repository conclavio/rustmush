using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZC (PR 294 — 1,700+ Unity Tests Milestone): Economy Journal Checkpoints &amp; Drift Freeze + Indivisible Parts &amp; Exact-Lot Holds.
    /// </summary>
    public sealed class TacSimWaveZCEconomyCheckpointAndIndivisibleLotHoldTests
    {
        private static TacSimTradeAndShipState BuildWaveZCTradeFixture(string venue = "ceres")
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
        public void BuildEconomyCheckpointDriftRulesAdvisor_ExposesFormat4AndDriftFreezeRules()
        {
            var plan = TacSimEconomyParsers.BuildEconomyCheckpointDriftRulesAdvisor(null);
            Assert.AreEqual("economy_checkpoint_drift_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.CheckpointFormat);
            Assert.AreEqual("rustmush.economy.checkpoint.v1", plan.CheckpointHashDomain);
            Assert.AreEqual(25000, plan.MaxPartRows);
            Assert.AreEqual(10000, plan.DefaultCheckpointEveryEntries);
            Assert.IsTrue(plan.CheckpointIsNeverAuthorityInvalidReplaysWholeJournal);
            Assert.IsTrue(plan.WrittenPartsFirstHeadLastWithOrphanGc);
            Assert.IsTrue(plan.WriteTimeShadowDriftFreezesEconomy);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildInventoryIndivisibleLotHoldRulesAdvisor_ExposesIndivisibleAndSingleHolderRules()
        {
            var plan = TacSimEconomyParsers.BuildInventoryIndivisibleLotHoldRulesAdvisor(null);
            Assert.AreEqual("inventory_indivisible_lot_hold_rules_ready", plan.Status);
            Assert.AreEqual(96, plan.MaxHolderBytes);
            Assert.AreEqual(3, plan.RefusedDivisibleOpsCount);
            Assert.AreEqual(3, plan.ExclusiveHolderOpsCount);
            Assert.AreEqual(1, plan.MaxHoldersPerLot);
            Assert.IsTrue(plan.OrdinaryLotVerbsRefuseHeldLotWithExactInput);
            Assert.IsTrue(plan.RelocateHeldPreservesExactLotIdForBuyer);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WaveZCCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZCPanelsTest");
            try
            {
                var trade = BuildWaveZCTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyCheckpointDriftRules);
                Assert.AreEqual("economy_checkpoint_drift_rules_ready", panels.LatestEconomyCheckpointDriftRules.Status);
                Assert.IsNotNull(panels.LatestInventoryIndivisibleLotHoldRules);
                Assert.AreEqual("inventory_indivisible_lot_hold_rules_ready", panels.LatestInventoryIndivisibleLotHoldRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_chk_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_chk_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_chk_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_lhd_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_lhd_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_lhd_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+market",
                        "+coop",
                        "+bay ship",
                        "+market",
                        "+ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyCheckpointDriftRules);
                Assert.IsNull(panels.LatestInventoryIndivisibleLotHoldRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_chk_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("inv_lhd_bay", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
