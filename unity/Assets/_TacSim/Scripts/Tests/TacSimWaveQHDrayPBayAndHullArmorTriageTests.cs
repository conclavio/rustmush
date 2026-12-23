using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QH: Dray-P Vehicle Bay Fit & Surface Sortie Pairing Planner.
    /// </summary>
    public sealed class TacSimWaveQHDrayPBayAndHullArmorTriageTests
    {
        private static TacSimTradeAndShipState BuildWaveQHTradeFixture(string hullClass = "dray_p")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""{hullClass}"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void DrayPBayPairingPlanner_Validates20t70m3LimitsAndFlagsOverweight2xWrecker()
        {
            var drayP = TacSimEconomyParsers.BuildDrayPBayPairingPlanner(BuildWaveQHTradeFixture("dray_p"));
            Assert.IsTrue(drayP.IsDrayP);
            Assert.AreEqual("bay_equipped", drayP.Status);
            Assert.AreEqual(86, drayP.DrayPHoldTonnes);
            Assert.AreEqual(20, drayP.BayMassLimitTonnes);
            Assert.AreEqual(70, drayP.BayVolumeLimitM3);
            Assert.AreEqual(2320, drayP.DrayPRailHeadroomKg);
            Assert.AreEqual(7, drayP.Pairings.Count);
            Assert.AreEqual(6, drayP.ValidPairingCount);

            var escortWrecker = drayP.Pairings.Find(p => p.Id == "escort_wrecker");
            Assert.IsNotNull(escortWrecker);
            Assert.IsTrue(escortWrecker.FitsBay);
            Assert.AreEqual(0, escortWrecker.MassMarginTonnes);
            Assert.AreEqual(2, escortWrecker.VolumeMarginM3);
            Assert.AreEqual(36, escortWrecker.MaxTowTonnes);

            var twoWreckers = drayP.Pairings.Find(p => p.Id == "2x_wrecker");
            Assert.IsNotNull(twoWreckers);
            Assert.IsFalse(twoWreckers.FitsBay);
            Assert.AreEqual(-4, twoWreckers.MassMarginTonnes);
            Assert.AreEqual(-2, twoWreckers.VolumeMarginM3);

            Assert.AreEqual("+tv", drayP.CheckTvCommand);
            Assert.AreEqual("+ship", drayP.CheckShipCommand);
            Assert.AreEqual("+coop", drayP.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQHButtonsAndResetsState()
        {
            var root = new GameObject("WaveQHRoot");
            try
            {
                var trade = BuildWaveQHTradeFixture("dray_p");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestDrayPBayPairings);
                Assert.AreEqual("bay_equipped", panels.LatestDrayPBayPairings.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_pair_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_pair_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_pair_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+ship",
                        "+coop"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestDrayPBayPairings);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
