using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UV (PR 183): Campaign Ephemeris Constant Sky + Keplerian J2000 Element Propagation.
    /// </summary>
    public sealed class TacSimWaveUVConstantSkyEphemerisAndKeplerPropagationTests
    {
        private static TacSimTradeAndShipState BuildWaveUVTradeFixture(string venue = "ceres")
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
        public void EphemerisConstantSkyAdvisor_ReportsAuKmBoundsDefaultRateZeroAndRederivedDistances()
        {
            var eph = TacSimEconomyParsers.BuildEphemerisConstantSkyRulesAdvisor(BuildWaveUVTradeFixture());
            Assert.AreEqual("ephemeris_constant_sky_rules_ready", eph.Status);
            Assert.AreEqual(149597871, eph.AuKm);
            Assert.AreEqual(100000000000L, eph.MaxOrbitUau);
            Assert.AreEqual(1000000000000L, eph.MaxPeriodMdays);
            Assert.IsTrue(eph.DefaultRateIsZeroConstantSky);
            Assert.IsTrue(eph.DistancesRederivedNeverStored);
            Assert.AreEqual(3, eph.Rules.Count);
            Assert.AreEqual("+chart", eph.CheckChartCommand);
            Assert.AreEqual("+ship", eph.CheckShipCommand);
            Assert.AreEqual("+passage", eph.CheckPassageCommand);
        }

        [Test]
        public void KeplerElementPropagationAdvisor_ReportsEightFieldsFiveTwelveRowsSixteenNewtonStepsAndCivilYear()
        {
            var kep = TacSimEconomyParsers.BuildKeplerElementPropagationRulesAdvisor(BuildWaveUVTradeFixture());
            Assert.AreEqual("kepler_element_propagation_rules_ready", kep.Status);
            Assert.AreEqual(8, kep.RowFieldsCount);
            Assert.AreEqual(512, kep.MaxElementRows);
            Assert.AreEqual(1000000000000L, kep.MaxSemiMajorAxisNau);
            Assert.AreEqual(990000000, kep.MaxEccentricityNano);
            Assert.AreEqual(16, kep.NewtonSteps);
            Assert.AreEqual(365, kep.CivilYearDays);
            Assert.AreEqual(3, kep.Rules.Count);
            Assert.AreEqual("+chart", kep.CheckChartCommand);
            Assert.AreEqual("+ship", kep.CheckShipCommand);
            Assert.AreEqual("+survey", kep.CheckSurveyCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUVButtonsAndResetsState()
        {
            var root = new GameObject("WaveUVRoot");
            try
            {
                var trade = BuildWaveUVTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEphemerisConstantSkyRules);
                Assert.AreEqual("ephemeris_constant_sky_rules_ready", panels.LatestEphemerisConstantSkyRules.Status);
                Assert.IsNotNull(panels.LatestKeplerElementPropagationRules);
                Assert.AreEqual("kepler_element_propagation_rules_ready", panels.LatestKeplerElementPropagationRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eph_sky_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eph_sky_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eph_sky_passage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("kep_prp_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("kep_prp_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("kep_prp_survey", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart",
                        "+ship",
                        "+passage",
                        "+chart",
                        "+ship",
                        "+survey",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEphemerisConstantSkyRules);
                Assert.IsNull(panels.LatestKeplerElementPropagationRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
