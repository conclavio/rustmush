using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UT (PR 181): Storefront Haul Ask Squaring + Passenger Finite Purse & Bilateral Escrow.
    /// </summary>
    public sealed class TacSimWaveUTHaulAskSquaringAndPassengerBilateralEscrowTests
    {
        private static TacSimTradeAndShipState BuildWaveUTTradeFixture(string venue = "ceres")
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
        public void HaulStorefrontAskSquaringAdvisor_ReportsOneActPerFireOneUnitFloorAndDrawWaitAntiDrift()
        {
            var car = TacSimEconomyParsers.BuildHaulStorefrontAskSquaringRulesAdvisor(BuildWaveUTTradeFixture());
            Assert.AreEqual("haul_storefront_ask_squaring_rules_ready", car.Status);
            Assert.AreEqual(3, car.AdjustmentVariantsCount);
            Assert.AreEqual(1, car.MinimumStandingListingFloorUnits);
            Assert.AreEqual(1, car.ActsPerStockArmFire);
            Assert.IsTrue(car.ReadsDurableLegsOnlyRestartIdempotent);
            Assert.IsTrue(car.InFlightDrawWaitSuppressesFalseDriftPages);
            Assert.AreEqual(3, car.Rules.Count);
            Assert.AreEqual("+market", car.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", car.CheckVendorsCommand);
            Assert.AreEqual("+ship", car.CheckShipCommand);
        }

        [Test]
        public void PassengerBilateralEscrowAdvisor_ReportsOneLifetimeSeedCanonicalTermsAndTwoBranchEscrow()
        {
            var psg = TacSimEconomyParsers.BuildPassengerBilateralEscrowRulesAdvisor(BuildWaveUTTradeFixture());
            Assert.AreEqual("passenger_bilateral_escrow_rules_ready", psg.Status);
            Assert.AreEqual(4096, psg.MaxCanonicalTermsBytes);
            Assert.AreEqual("tacsim.passenger_terms.v1", psg.TermsDigestDomain);
            Assert.AreEqual(1, psg.LifetimeTreasurySeedsPerPassengerKey);
            Assert.AreEqual(2, psg.EscrowOutcomeBranchesCount);
            Assert.IsTrue(psg.NoModelActionMovesMoneyDirect);
            Assert.AreEqual(3, psg.Rules.Count);
            Assert.AreEqual("+passage", psg.CheckPassageCommand);
            Assert.AreEqual("+ship", psg.CheckShipCommand);
            Assert.AreEqual("+credit", psg.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUTButtonsAndResetsState()
        {
            var root = new GameObject("WaveUTRoot");
            try
            {
                var trade = BuildWaveUTTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHaulStorefrontAskSquaringRules);
                Assert.AreEqual("haul_storefront_ask_squaring_rules_ready", panels.LatestHaulStorefrontAskSquaringRules.Status);
                Assert.IsNotNull(panels.LatestPassengerBilateralEscrowRules);
                Assert.AreEqual("passenger_bilateral_escrow_rules_ready", panels.LatestPassengerBilateralEscrowRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hul_car_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hul_car_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hul_car_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("psg_eco_passage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("psg_eco_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("psg_eco_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+ship",
                        "+passage",
                        "+ship",
                        "+credit",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHaulStorefrontAskSquaringRules);
                Assert.IsNull(panels.LatestPassengerBilateralEscrowRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
