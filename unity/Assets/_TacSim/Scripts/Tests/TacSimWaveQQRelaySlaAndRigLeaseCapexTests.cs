using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QQ: Malapert Exchange Relay Service Tariff & SLA Analyzer + Occator Rig Lease Pool & Port Facility Capex Atlas.
    /// </summary>
    public sealed class TacSimWaveQQRelaySlaAndRigLeaseCapexTests
    {
        private static TacSimTradeAndShipState BuildWaveQQTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray_p"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }
            }"));
            return trade;
        }

        [Test]
        public void RelayServiceTariffAndSlaAdvisor_ModelsRetailAndDailyInstitutionalTariffs()
        {
            var sla = TacSimEconomyParsers.BuildRelayServiceTariffAndSlaAdvisor(BuildWaveQQTradeFixture());
            Assert.AreEqual(128, sla.BytesPerUnit);
            Assert.AreEqual(1024, sla.ShortMessageBytes);
            Assert.AreEqual(8, sla.BurstUnits);
            Assert.AreEqual(60, sla.StandardDelaySeconds);
            Assert.AreEqual(7200, sla.DeferredMinSeconds);
            Assert.AreEqual(100L, sla.RetailStandardMinor);
            Assert.AreEqual(500L, sla.RetailPriorityMinor);
            Assert.AreEqual(2500L, sla.DailyTariffStandardMinor);
            Assert.AreEqual(10000L, sla.DailyTariffPriorityMinor);
            Assert.AreEqual(50000L, sla.DailyTariffSovereignMinor);
            Assert.AreEqual(4, sla.Governments.Count);

            Assert.AreEqual("+relaypair", sla.CheckRelayPairCommand);
            Assert.AreEqual("+relayfleet", sla.CheckRelayFleetCommand);
            Assert.AreEqual("+chart", sla.CheckChartCommand);
        }

        [Test]
        public void RigLeasePoolAndFacilityCapexAdvisor_Computes14RigPoolAndWorkshopSavings()
        {
            var capex = TacSimEconomyParsers.BuildRigLeasePoolAndFacilityCapexAdvisor(BuildWaveQQTradeFixture());
            Assert.AreEqual(14, capex.TotalRigPoolCount);
            Assert.AreEqual(4, capex.RigLeases.Count);
            Assert.AreEqual(2870000L, capex.EscortPlusWreckerUpfrontMinor);
            Assert.AreEqual(2400000L, capex.EscortPlusWreckerDepositMinor);
            Assert.AreEqual(1200, capex.CeresWorkshopMultiplierPermille);
            Assert.AreEqual(1000, capex.StickneyWorkshopMultiplierPermille);
            Assert.AreEqual(17, capex.StickneyWorkshopDiscountPct);
            Assert.AreEqual(0, capex.RefineryMarginPermille);
            Assert.AreEqual(7, capex.Facilities.Count);

            Assert.AreEqual("+tv", capex.CheckTvCommand);
            Assert.AreEqual("+bay/quote ship", capex.QuoteBayCommand);
            Assert.AreEqual("+coop", capex.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQQButtonsAndResetsState()
        {
            var root = new GameObject("WaveQQRoot");
            try
            {
                var trade = BuildWaveQQTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRelayServiceSla);
                Assert.AreEqual("relay_sla_ready", panels.LatestRelayServiceSla.Status);
                Assert.IsNotNull(panels.LatestRigLeaseCapex);
                Assert.AreEqual("lease_and_capex_ready", panels.LatestRigLeaseCapex.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_sla_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_sla_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_sla_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_lease_capex_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_lease_capex_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_lease_capex_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relaypair",
                        "+relayfleet",
                        "+chart",
                        "+tv",
                        "+bay/quote ship",
                        "+coop"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRelayServiceSla);
                Assert.IsNull(panels.LatestRigLeaseCapex);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
