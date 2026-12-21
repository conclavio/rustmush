using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YN (PR 279): Deterministic Domain Pulse &amp; Standing Orders + Facility Capacity Book, Holding Modes &amp; Customer Policy.
    /// </summary>
    public sealed class TacSimWaveYNDomainPulseAndFacilityCapacityBookTests
    {
        private static TacSimTradeAndShipState BuildWaveYNTradeFixture(string venue = "ceres")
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
        public void SimDomainPulseStandingOrdersRulesAdvisor_Exposes64Units4ChannelsAndFrozenClockRegistry()
        {
            var plan = TacSimEconomyParsers.BuildSimDomainPulseStandingOrdersRulesAdvisor(BuildWaveYNTradeFixture());

            Assert.AreEqual("sim_domain_pulse_standing_orders_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.PulseTickSecs);
            Assert.AreEqual(32, plan.MaxDomainsPerPulseFire);
            Assert.AreEqual(64, plan.MaxUnitsPerDomain);
            Assert.AreEqual(64, plan.MaxRetainedTickCommits);
            Assert.AreEqual(64, plan.MaxBoundaryFactsPerTick);
            Assert.AreEqual(262144, plan.MaxTickCommitBytes);
            Assert.AreEqual(4096, plan.MaxStandingOrderBytes);
            Assert.AreEqual(64, plan.MaxReapPerFire);
            Assert.AreEqual(256, plan.MaxReapScanRecords);
            Assert.AreEqual(4, plan.PersistentOrderChannelsCount);
            Assert.IsTrue(plan.ClockProviderRegistryFrozenAtComposition);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void IndustryFacilityCapacityBookRulesAdvisor_Exposes8LiveSlots32CapabilitiesAnd3HoldingModes()
        {
            var plan = TacSimEconomyParsers.BuildIndustryFacilityCapacityBookRulesAdvisor(BuildWaveYNTradeFixture());

            Assert.AreEqual("industry_facility_capacity_book_rules_ready", plan.Status);
            Assert.AreEqual(8, plan.MaxFacilitySlots);
            Assert.AreEqual(32, plan.MaxFacilityCapabilities);
            Assert.AreEqual(3, plan.HoldingModesCount);
            Assert.AreEqual(2, plan.CustomerAccessModesCount);
            Assert.IsTrue(plan.AvailabilityDerivedLiveFromReservationBookNoActiveSlotsCounter);
            Assert.IsTrue(plan.CapacityGuardValidatorOwnerScopedRefusesForeignProviders);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+works", plan.CheckWorksCommand);
            Assert.AreEqual("+yard", plan.CheckYardCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYNButtonsAndResetsState()
        {
            var root = new GameObject("WaveYNRoot");
            try
            {
                var trade = BuildWaveYNTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSimDomainPulseStandingOrdersRules);
                Assert.AreEqual("sim_domain_pulse_standing_orders_rules_ready", panels.LatestSimDomainPulseStandingOrdersRules.Status);
                Assert.IsNotNull(panels.LatestIndustryFacilityCapacityBookRules);
                Assert.AreEqual("industry_facility_capacity_book_rules_ready", panels.LatestIndustryFacilityCapacityBookRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_pls_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_pls_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_pls_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_fac_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_fac_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ind_fac_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+ship",
                        "+chart",
                        "+works",
                        "+yard",
                        "+bay ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSimDomainPulseStandingOrdersRules);
                Assert.IsNull(panels.LatestIndustryFacilityCapacityBookRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_pls_tv", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ind_fac_works", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
