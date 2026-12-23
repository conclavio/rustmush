using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QZ: 6-DOF Space RCS & Ordnance Magazine Budget Atlas.
    /// </summary>
    public sealed class TacSimWaveQZSpaceRcsAndWorks28CatalogTests
    {
        private static TacSimTradeAndShipState BuildWaveQZTradeFixture(string hullClass = "halcyon")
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
                    ""hull_name"": ""Long Vigil"",
                    ""hull_class"": ""{hullClass}"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void SpaceRcsAndMagazines_ComparesSixSpaceFitsAndHalcyonOrdnance()
        {
            var halcyon = TacSimEconomyParsers.BuildSpaceRcsAndMagazineAtlas(BuildWaveQZTradeFixture("halcyon"));
            Assert.AreEqual("warship_ordnance_fit", halcyon.Status);
            Assert.AreEqual(6, halcyon.SpaceFitCount);
            Assert.AreEqual(6, halcyon.Fits.Count);
            Assert.AreEqual("corvette", halcyon.MostAgileFitId);
            Assert.AreEqual(32, halcyon.HalcyonSpinalMag);
            Assert.AreEqual(16, halcyon.HalcyonTorpedoMag);
            Assert.AreEqual(16000, halcyon.HalcyonPdRoundsTotal);
            Assert.AreEqual(2, halcyon.ActiveEntry.KgPerPulseBatch);
            Assert.AreEqual("+ship", halcyon.CheckShipCommand);
            Assert.AreEqual("+bay ship", halcyon.CheckBayCommand);
            Assert.AreEqual("+market", halcyon.CheckMarketCommand);

            var drayP = TacSimEconomyParsers.BuildSpaceRcsAndMagazineAtlas(BuildWaveQZTradeFixture("dray_p"));
            Assert.AreEqual("hauler_defense_fit", drayP.Status);
            Assert.AreEqual(32, drayP.ActiveEntry.TransMmpsPerFrame);
            Assert.AreEqual(2, drayP.DrayPTransAdvantageMmps);
        }

        [Test]
        public void EconomyPanels_WiresWaveQZButtonsAndResetsState()
        {
            var root = new GameObject("WaveQZRoot");
            try
            {
                var trade = BuildWaveQZTradeFixture("halcyon");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSpaceRcsAndMagazines);
                Assert.AreEqual("warship_ordnance_fit", panels.LatestSpaceRcsAndMagazines.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_rcs_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_rcs_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_rcs_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+bay ship",
                        "+market"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpaceRcsAndMagazines);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
