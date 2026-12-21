using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XP (PR 255): Bay Refit Part Custody Lifecycle + Haul Carriage Leg Transfers.
    /// </summary>
    public sealed class TacSimWaveXPBayPartCustodyAndHaulCarriageTests
    {
        private static TacSimTradeAndShipState BuildWaveXPTradeFixture(string venue = "ceres")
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
        public void InventoryBayPartCustodyRulesAdvisor_Exposes3BoundActions8192OpsAndDisplacedReturn()
        {
            var plan = TacSimEconomyParsers.BuildInventoryBayPartCustodyRulesAdvisor(BuildWaveXPTradeFixture());

            Assert.AreEqual("inventory_bay_part_custody_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.BoundIndustryActionsCount);
            Assert.AreEqual(8192, plan.MaxBayPartOperations);
            Assert.AreEqual(3, plan.CustodyStatesCount);
            Assert.AreEqual(1, plan.CustodyFormatVersion);
            Assert.IsTrue(plan.InstallReturnsRemovedPartToSameStoresAsNewLot);
            Assert.IsTrue(plan.HeldPartCannotBeMovedSplitOrSoldByOrdinaryVerbs);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", plan.CheckQuoteCommand);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
        }

        [Test]
        public void InventoryHaulCarriageRulesAdvisor_ExposesAtomicLegDeadlineReturnAndReplayGuard()
        {
            var plan = TacSimEconomyParsers.BuildInventoryHaulCarriageRulesAdvisor(BuildWaveXPTradeFixture());

            Assert.AreEqual("inventory_haul_carriage_leg_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.WritesPerPoolPerLeg);
            Assert.IsTrue(plan.RejectsSameSourceAndDestinationEndpoint);
            Assert.IsTrue(plan.LapsedHoldExpiresAndDebitsInSingleWrite);
            Assert.IsTrue(plan.DestinationHoldOutlivesJobWorkPlusTtl);
            Assert.IsTrue(plan.CallerDerivedTransferMarkerPreventsReplay);
            Assert.IsTrue(plan.MintsNothingAndCarriesLineageIntact);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXPButtonsAndResetsState()
        {
            var root = new GameObject("WaveXPRoot");
            try
            {
                var trade = BuildWaveXPTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestInventoryBayPartCustodyRules);
                Assert.AreEqual("inventory_bay_part_custody_rules_ready", panels.LatestInventoryBayPartCustodyRules.Status);
                Assert.IsNotNull(panels.LatestInventoryHaulCarriageRules);
                Assert.AreEqual("inventory_haul_carriage_leg_rules_ready", panels.LatestInventoryHaulCarriageRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_bay_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_bay_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_bay_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_car_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_car_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_car_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+bay/quote ship",
                        "+works",
                        "+ship",
                        "+market",
                        "+chart"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestInventoryBayPartCustodyRules);
                Assert.IsNull(panels.LatestInventoryHaulCarriageRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("inv_bay_bay", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("inv_car_ship", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
