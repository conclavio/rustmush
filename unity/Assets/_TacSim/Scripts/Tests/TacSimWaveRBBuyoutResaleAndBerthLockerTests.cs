using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RB: First Captain Buyout & Player Hull Resale Gates + Port Berth Fees, Locker Storage & Import Duty Schedule.
    /// </summary>
    public sealed class TacSimWaveRBBuyoutResaleAndBerthLockerTests
    {
        private static TacSimTradeAndShipState BuildWaveRBTradeFixture(string venue = "isidis")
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
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void BuyoutAndHullResaleGateAdvisor_ExposesSixBuyoutAndSixResaleGates()
        {
            var gates = TacSimEconomyParsers.BuildBuyoutAndHullResaleGateAdvisor(BuildWaveRBTradeFixture("ceres"));
            Assert.AreEqual("buyout_resale_gates_ready", gates.Status);
            Assert.AreEqual(3600, gates.BuyoutWindowSecs);
            Assert.AreEqual(30, gates.SweepSettleSecs);
            Assert.AreEqual(6, gates.MaxReletAttempts);
            Assert.AreEqual(720, gates.MaxReletBackoffFires);
            Assert.AreEqual(6, gates.BuyoutBlockerCount);
            Assert.AreEqual(6, gates.ResaleBlockerCount);
            Assert.IsTrue(gates.RehomesHoldOnResale);
            Assert.IsTrue(gates.CoredHullRequiresPrivateOffer);
            Assert.IsTrue(gates.BlocksOccupiedResale);
            Assert.AreEqual(5, gates.Gates.Count);
            Assert.AreEqual("+coop", gates.CheckCoopCommand);
            Assert.AreEqual("+ship", gates.CheckShipCommand);
            Assert.AreEqual("+market", gates.CheckMarketCommand);
        }

        [Test]
        public void BerthLockerAndImportDutyAdvisor_ReportsBerthLienLockerLimitsAndDutyAtSale()
        {
            var fees = TacSimEconomyParsers.BuildBerthLockerAndImportDutyAdvisor(BuildWaveRBTradeFixture("isidis"));
            Assert.AreEqual("port_fee_schedule_ready", fees.Status);
            Assert.AreEqual("isidis", fees.CurrentHubId);
            Assert.AreEqual(5, fees.BerthCrPerIcDay);
            Assert.AreEqual(10, fees.MinListingFeeCr);
            Assert.AreEqual(20000, fees.LockerMaxKg);
            Assert.AreEqual(40000, fees.LockerMaxLitres);
            Assert.AreEqual(1, fees.LockerCrPerStartedTonneDay);
            Assert.AreEqual(0, fees.FreeportIsidisImportDutyPermille);
            Assert.AreEqual(50, fees.RepublicIsidisImportDutyPermille);
            Assert.AreEqual(6, fees.RepublicImportGoodsCount);
            Assert.IsFalse(fees.BerthBlocksUndock);
            Assert.IsTrue(fees.BerthCollectedAsSaleLien);
            Assert.IsTrue(fees.HouseHomePortFreeBerth);
            Assert.IsFalse(fees.StoredCargoPaysImportDuty);
            Assert.AreEqual(4, fees.Rules.Count);
            Assert.AreEqual("+market", fees.CheckMarketCommand);
            Assert.AreEqual("+ship", fees.CheckShipCommand);
            Assert.AreEqual("+market/vendors", fees.CheckVendorsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRBButtonsAndResetsState()
        {
            var root = new GameObject("WaveRBRoot");
            try
            {
                var trade = BuildWaveRBTradeFixture("isidis");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestBuyoutResaleGates);
                Assert.AreEqual("buyout_resale_gates_ready", panels.LatestBuyoutResaleGates.Status);
                Assert.IsNotNull(panels.LatestBerthLockerDuty);
                Assert.AreEqual("port_fee_schedule_ready", panels.LatestBerthLockerDuty.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("buyout_gate_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("buyout_gate_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("buyout_gate_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("locker_duty_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("locker_duty_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("locker_duty_vendors", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+coop",
                        "+ship",
                        "+market",
                        "+market",
                        "+ship",
                        "+market/vendors"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestBuyoutResaleGates);
                Assert.IsNull(panels.LatestBerthLockerDuty);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
