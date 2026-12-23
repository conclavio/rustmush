using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QO: Space Combat Mount & Point-Defense Screen Planner.
    /// </summary>
    public sealed class TacSimWaveQOSpaceScreenAndRigEnergyBudgetTests
    {
        private static TacSimTradeAndShipState BuildWaveQOTradeFixture(string hullClass = "dray")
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
        public void SpaceCombatMountAndScreenPlanner_FlagsHaulerLeakAndWarshipSeal()
        {
            var dray = TacSimEconomyParsers.BuildSpaceCombatMountAndScreenPlanner(BuildWaveQOTradeFixture("dray"));
            Assert.AreEqual("hauler_screen_leaks", dray.Status);
            Assert.AreEqual(6, dray.Fits.Count);
            Assert.AreEqual(2, dray.TorpedoSalvoSize);
            Assert.AreEqual(180, dray.TorpedoWarheadDamage);
            Assert.AreEqual(45, dray.LaserDefenseRangeKm);
            Assert.AreEqual(4000, dray.RotaryEnvelopeMeters);
            Assert.AreEqual(20, dray.SpinalStandardMuzzleKms);
            Assert.AreEqual(12, dray.SpinalRaiderMuzzleKms);

            var drayFit = dray.Fits.Find(f => f.FitId == "dray");
            Assert.IsNotNull(drayFit);
            Assert.IsFalse(drayFit.StopsLoneTorpedoSalvoDefault);

            var halcyonFit = dray.Fits.Find(f => f.FitId == "halcyon");
            Assert.IsNotNull(halcyonFit);
            Assert.AreEqual(4, halcyonFit.RotaryCount);
            Assert.IsTrue(halcyonFit.StopsLoneTorpedoSalvoDefault);

            Assert.AreEqual("+ship", dray.CheckShipCommand);
            Assert.AreEqual("+works/quote pd_box", dray.QuotePdBoxCommand);
            Assert.AreEqual("+works/quote torpedo", dray.QuoteTorpedoCommand);

            var corv = TacSimEconomyParsers.BuildSpaceCombatMountAndScreenPlanner(BuildWaveQOTradeFixture("corvette"));
            Assert.AreEqual("warship_screen_sealed", corv.Status);
        }

        [Test]
        public void EconomyPanels_WiresWaveQOButtonsAndResetsState()
        {
            var root = new GameObject("WaveQORoot");
            try
            {
                var trade = BuildWaveQOTradeFixture("dray");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSpaceCombatScreen);
                Assert.AreEqual("hauler_screen_leaks", panels.LatestSpaceCombatScreen.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_screen_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_screen_pd", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_screen_torp", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+works/quote pd_box",
                        "+works/quote torpedo"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpaceCombatScreen);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
