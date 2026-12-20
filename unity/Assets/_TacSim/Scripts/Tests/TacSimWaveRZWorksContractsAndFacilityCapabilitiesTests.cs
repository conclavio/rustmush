using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RZ (PR 109): Works & Yard Order Contracts + Port Facility Ownership & Heavy Yard Capabilities.
    /// </summary>
    public sealed class TacSimWaveRZWorksContractsAndFacilityCapabilitiesTests
    {
        private static TacSimTradeAndShipState BuildWaveRZTradeFixture(string venue = "ceres")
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
        public void WorksOrderContractsAdvisor_ReportsOpenCapsCancelCutoffAndStorageGrace()
        {
            var works = TacSimEconomyParsers.BuildWorksOrderContractRulesAdvisor(BuildWaveRZTradeFixture());
            Assert.AreEqual("works_contract_ready", works.Status);
            Assert.AreEqual(16, works.MaxOpenContractsPerActor);
            Assert.AreEqual(10, works.MaxBillLines);
            Assert.AreEqual(32, works.MaxMoveLots);
            Assert.AreEqual(28, works.StorageGraceIcDays);
            Assert.AreEqual(50, works.CancelCutoffPct);
            Assert.AreEqual(1, works.BookingFeeSlotDays);
            Assert.IsTrue(works.SupportsBatchDeliverAll);
            Assert.AreEqual(3, works.Rules.Count);
            Assert.AreEqual("+works", works.CheckWorksCommand);
            Assert.AreEqual("+yard", works.CheckYardCommand);
            Assert.AreEqual("+market", works.CheckMarketCommand);
        }

        [Test]
        public void PortFacilityCapabilitiesAdvisor_ReportsLightVsHeavySlipwaysAndOwnerHeldPersistence()
        {
            var fac = TacSimEconomyParsers.BuildPortFacilityCapabilitiesAdvisor(BuildWaveRZTradeFixture());
            Assert.AreEqual("yard_plant_ready", fac.Status);
            Assert.AreEqual(3, fac.FacilityBlockTypesCount);
            Assert.AreEqual(1, fac.RefineryBookableSlots);
            Assert.IsTrue(fac.CeresBuildsLightHullsOnly);
            Assert.IsTrue(fac.StickneyHoldsHeavyYardCapability);
            Assert.IsTrue(fac.OwnerHeldSalePreservesBuyerTerms);
            Assert.AreEqual(3, fac.Rules.Count);
            Assert.AreEqual("+yard", fac.CheckYardCommand);
            Assert.AreEqual("+works", fac.CheckWorksCommand);
            Assert.AreEqual("+ship", fac.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRZButtonsAndResetsState()
        {
            var root = new GameObject("WaveRZRoot");
            try
            {
                var trade = BuildWaveRZTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestWorksOrderContractRules);
                Assert.AreEqual("works_contract_ready", panels.LatestWorksOrderContractRules.Status);
                Assert.IsNotNull(panels.LatestPortFacilityCapabilities);
                Assert.AreEqual("yard_plant_ready", panels.LatestPortFacilityCapabilities.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_order_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_order_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_order_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("yard_facility_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("yard_facility_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("yard_facility_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+works",
                        "+yard",
                        "+market",
                        "+yard",
                        "+works",
                        "+ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestWorksOrderContractRules);
                Assert.IsNull(panels.LatestPortFacilityCapabilities);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
