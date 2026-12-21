using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZE (PR 296): Exact Core-Integration Physical Input Custody + Scalable Idempotency Bloom Filter Rules.
    /// </summary>
    public sealed class TacSimWaveZECoreInputCustodyAndIdempotencyBloomTests
    {
        private static TacSimTradeAndShipState BuildWaveZETradeFixture(string venue = "ceres")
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
        public void BuildInventoryCoreInputCustodyRulesAdvisor_ExposesPinnedActionsOpBoundsAndHoldLayers()
        {
            var plan = TacSimEconomyParsers.BuildInventoryCoreInputCustodyRulesAdvisor(null);
            Assert.AreEqual("inventory_core_input_custody_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.PinnedIndustryActionsCount);
            Assert.AreEqual(8192, plan.MaxOperations);
            Assert.AreEqual(12288, plan.MaxOperationBytes);
            Assert.AreEqual(16384, plan.MaxEnvelopeBytes);
            Assert.AreEqual(4, plan.ErrorVariantsCount);
            Assert.AreEqual(3, plan.StackedLotHoldLayersCount);
            Assert.IsTrue(plan.InventoryProvesQuantityIdentityHistoryNotCertOrPayment);
            Assert.IsTrue(plan.OrdinaryQuantityDelegatesNeverAcquireCoreInputs);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void BuildEconomyIdempotencyBloomRulesAdvisor_ExposesDoublingSlicesAndDeterministicDoubleHashing()
        {
            var plan = TacSimEconomyParsers.BuildEconomyIdempotencyBloomRulesAdvisor(null);
            Assert.AreEqual("economy_idempotency_bloom_rules_ready", plan.Status);
            Assert.AreEqual(20, plan.BitsPerKey);
            Assert.AreEqual(14, plan.HashesPerLookup);
            Assert.AreEqual(65536, plan.FirstSliceCapacity);
            Assert.AreEqual(1, plan.BloomFormat);
            Assert.IsTrue(plan.NegativeGuaranteesKeyNeverPosted);
            Assert.IsTrue(plan.SlicesDoubleWithoutRebuildOrDeletion);
            Assert.IsTrue(plan.DeterministicCrossMachineDoubleHashing);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WaveZECards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZEPanelsTest");
            try
            {
                var trade = BuildWaveZETradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestInventoryCoreInputCustodyRules);
                Assert.AreEqual("inventory_core_input_custody_rules_ready", panels.LatestInventoryCoreInputCustodyRules.Status);
                Assert.IsNotNull(panels.LatestEconomyIdempotencyBloomRules);
                Assert.AreEqual("economy_idempotency_bloom_rules_ready", panels.LatestEconomyIdempotencyBloomRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_cin_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_cin_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_cin_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_blm_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_blm_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_blm_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+core",
                        "+works",
                        "+ship",
                        "+credit",
                        "+market",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestInventoryCoreInputCustodyRules);
                Assert.IsNull(panels.LatestEconomyIdempotencyBloomRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("inv_cin_core", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_blm_credit", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
