using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YU (PR 286): Pending Mind Charter Transfer Rules + Source-Free Paid License Resale Rules.
    /// </summary>
    public sealed class TacSimWaveYUCharterTransferPendingAndPaidResaleTests
    {
        private static TacSimTradeAndShipState BuildWaveYUTradeFixture(string venue = "ceres")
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
        public void BuildEconomyCharterTransferPendingRulesAdvisor_ExposesCharterPendingCaps()
        {
            var plan = TacSimEconomyParsers.BuildEconomyCharterTransferPendingRulesAdvisor(null);
            Assert.AreEqual("economy_charter_transfer_pending_rules_ready", plan.Status);
            Assert.AreEqual("roll.charter_pending.v1", plan.Namespace);
            Assert.AreEqual(4, plan.CharterActionsCount);
            Assert.AreEqual(4096, plan.MaxSubjectBytes);
            Assert.AreEqual(86400, plan.MaxOfferSeconds);
            Assert.AreEqual(259200, plan.MaxSettlementIcSeconds);
            Assert.AreEqual(65537, plan.MaxOwnershipGeneration);
            Assert.AreEqual(8192, plan.MaxContractBytes);
            Assert.AreEqual(8192, plan.MaxCorrelationBytes);
            Assert.AreEqual(32768, plan.MaxHistoryBytes);
            Assert.IsTrue(plan.RequiresPairedRollCustodyAndCoreCapacity);
            Assert.IsTrue(plan.BuyerFundingUsesExistingEconomyJournal);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void BuildEconomyManagedPaidResaleRulesAdvisor_ExposesPaidResaleCapsAndOfferFloor()
        {
            var plan = TacSimEconomyParsers.BuildEconomyManagedPaidResaleRulesAdvisor(null);
            Assert.AreEqual("economy_managed_paid_resale_rules_ready", plan.Status);
            Assert.AreEqual("market.paid_resale.v1", plan.Namespace);
            Assert.AreEqual(5, plan.ResaleActionsCount);
            Assert.AreEqual(100800, plan.MaxOfferSeconds);
            Assert.AreEqual(259200, plan.SettlementIcSeconds);
            Assert.AreEqual(65537, plan.MaxHolderGeneration);
            Assert.AreEqual(8192, plan.MaxSubjectBytes);
            Assert.AreEqual(16384, plan.MaxCorrelationBytes);
            Assert.AreEqual(16384, plan.MaxContractBytes);
            Assert.AreEqual(32768, plan.MaxHistoryBytes);
            Assert.IsTrue(plan.SourceFreeResaleRespectsRegistryTermRevocation);
            Assert.IsTrue(plan.OfferFloorSharedWithKernelPlayerWaitAudit);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WaveYUCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveYUPanelsTest");
            try
            {
                var trade = BuildWaveYUTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyCharterTransferPendingRules);
                Assert.AreEqual("economy_charter_transfer_pending_rules_ready", panels.LatestEconomyCharterTransferPendingRules.Status);
                Assert.IsNotNull(panels.LatestEconomyManagedPaidResaleRules);
                Assert.AreEqual("economy_managed_paid_resale_rules_ready", panels.LatestEconomyManagedPaidResaleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mch_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mch_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mch_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mpr_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mpr_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_mpr_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+credit",
                        "+market",
                        "+minds",
                        "+market",
                        "+credit"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyCharterTransferPendingRules);
                Assert.IsNull(panels.LatestEconomyManagedPaidResaleRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_mch_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_mpr_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
