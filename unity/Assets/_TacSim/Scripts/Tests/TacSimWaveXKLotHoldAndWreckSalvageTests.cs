using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XK (PR 250): Indivisible Part Lot Holds + Stranded Wreck Lot Salvage Recovery.
    /// </summary>
    public sealed class TacSimWaveXKLotHoldAndWreckSalvageTests
    {
        private static TacSimTradeAndShipState BuildWaveXKTradeFixture(string venue = "ceres")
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
        public void InventoryLotHoldRulesAdvisor_ExposesIndivisibleIdentity96ByteHolderAndSingleLock()
        {
            var plan = TacSimEconomyParsers.BuildInventoryLotHoldRulesAdvisor(BuildWaveXKTradeFixture());

            Assert.AreEqual("inventory_indivisible_lot_hold_rules_ready", plan.Status);
            Assert.AreEqual(96, plan.MaxHolderBytes);
            Assert.AreEqual(1, plan.HoldFormatVersion);
            Assert.AreEqual(1, plan.MaxHoldersPerLot);
            Assert.IsTrue(plan.IndivisiblePartsRefuseSplitMergeDissolve);
            Assert.IsTrue(plan.OnlyHolderMayReleaseRelocateOrConsume);
            Assert.IsTrue(plan.OrdinaryLotVerbsRefuseHeldLots);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void InventorySalvageRecoveryRulesAdvisor_Exposes32Wrecks16Endpoints64SitesAndRelocateOnly()
        {
            var plan = TacSimEconomyParsers.BuildInventorySalvageRecoveryRulesAdvisor(BuildWaveXKTradeFixture());

            Assert.AreEqual("inventory_wreck_salvage_recovery_rules_ready", plan.Status);
            Assert.AreEqual(32, plan.MaxSalvageWrecks);
            Assert.AreEqual(16, plan.MaxSalvageEndpointsPerWreck);
            Assert.AreEqual(64, plan.MaxSalvageSitesPerOffer);
            Assert.IsTrue(plan.SeparateFromFiveInventoryVerbs);
            Assert.IsTrue(plan.RelocatesExistingLotNeverMints);
            Assert.IsTrue(plan.MovesCustodyOnlyNotTitleAndUniformRefusal);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+salvage", plan.CheckSalvageCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXKButtonsAndResetsState()
        {
            var root = new GameObject("WaveXKRoot");
            try
            {
                var trade = BuildWaveXKTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestInventoryLotHoldRules);
                Assert.AreEqual("inventory_indivisible_lot_hold_rules_ready", panels.LatestInventoryLotHoldRules.Status);
                Assert.IsNotNull(panels.LatestInventorySalvageRecoveryRules);
                Assert.AreEqual("inventory_wreck_salvage_recovery_rules_ready", panels.LatestInventorySalvageRecoveryRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_hld_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_hld_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_hld_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_slv_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_slv_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_slv_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+market",
                        "+ship",
                        "+salvage",
                        "+ship",
                        "+chart"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestInventoryLotHoldRules);
                Assert.IsNull(panels.LatestInventorySalvageRecoveryRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("inv_hld_bay", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("inv_slv_salvage", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
