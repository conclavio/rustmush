using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SG (PR 116): Hull Design Bill Derivation & 30‰ Waste + Departure Burn Atomic Matter-First Bundle.
    /// </summary>
    public sealed class TacSimWaveSGHullBillAndDepartureBurnTests
    {
        private static TacSimTradeAndShipState BuildWaveSGTradeFixture(string venue = "ceres")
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
        public void HullDesignBillAdvisor_ReportsWorkUnitsWasteAndStockCorePartModule()
        {
            var bill = TacSimEconomyParsers.BuildHullDesignBillRulesAdvisor(BuildWaveSGTradeFixture());
            Assert.AreEqual("hull_design_bill_ready", bill.Status);
            Assert.AreEqual(24, bill.WorkUnitsPerYardDay);
            Assert.AreEqual(30, bill.DeclaredWastePermille);
            Assert.AreEqual(20, bill.TonnesPerYardDay);
            Assert.AreEqual(2, bill.MinYardDays);
            Assert.IsTrue(bill.StockCoreBilledAsPartModule);
            Assert.IsTrue(bill.DerivedFromCatalogNeverDrifts);
            Assert.AreEqual(3, bill.Rules.Count);
            Assert.AreEqual("+yard", bill.CheckYardCommand);
            Assert.AreEqual("+works", bill.CheckWorksCommand);
            Assert.AreEqual("+market", bill.CheckMarketCommand);
        }

        [Test]
        public void DepartureBurnBundleAdvisor_ReportsServerRecomputeAndAtomicMatterFirst()
        {
            var burn = TacSimEconomyParsers.BuildDepartureBurnBundleRulesAdvisor(BuildWaveSGTradeFixture());
            Assert.AreEqual("departure_burn_bundle_ready", burn.Status);
            Assert.AreEqual(1000, burn.PropellantKgPerUnit);
            Assert.IsTrue(burn.RecomputesPayloadAndBurnServerSide);
            Assert.IsTrue(burn.ClientCannotInjectPassageSeconds);
            Assert.IsTrue(burn.MatterDebitedBeforeTicketInsert);
            Assert.AreEqual(3, burn.Rules.Count);
            Assert.AreEqual("+ship", burn.CheckShipCommand);
            Assert.AreEqual("+ship/plan ceres", burn.CheckShipPlanCommand);
            Assert.AreEqual("+chart", burn.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSGButtonsAndResetsState()
        {
            var root = new GameObject("WaveSGRoot");
            try
            {
                var trade = BuildWaveSGTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHullDesignBillRules);
                Assert.AreEqual("hull_design_bill_ready", panels.LatestHullDesignBillRules.Status);
                Assert.IsNotNull(panels.LatestDepartureBurnBundleRules);
                Assert.AreEqual("departure_burn_bundle_ready", panels.LatestDepartureBurnBundleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("design_bill_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("design_bill_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("design_bill_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("burn_bundle_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("burn_bundle_plan", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("burn_bundle_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+yard",
                        "+works",
                        "+market",
                        "+ship",
                        "+ship/plan ceres",
                        "+chart"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHullDesignBillRules);
                Assert.IsNull(panels.LatestDepartureBurnBundleRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
