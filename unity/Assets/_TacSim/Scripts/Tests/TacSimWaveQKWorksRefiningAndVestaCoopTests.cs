using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QK: Works Refining & Ground Munitions Batch Economics + Co-op First Captain Fleet Roster & Vesta Carriers Competition Advisor.
    /// </summary>
    public sealed class TacSimWaveQKWorksRefiningAndVestaCoopTests
    {
        private static TacSimTradeAndShipState BuildWaveQKTradeFixture()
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
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }
            }"));
            return trade;
        }

        [Test]
        public void WorksRefiningAndAmmoMatrix_ComputesRefiningCompressionAnd90PctAmmoSavings()
        {
            var works = TacSimEconomyParsers.BuildWorksRefiningAndAmmoMatrix(BuildWaveQKTradeFixture());
            Assert.AreEqual(9, works.Rows.Count);
            Assert.AreEqual(5, works.RefiningCount);
            Assert.AreEqual(4, works.GroundAmmoCount);
            Assert.AreEqual(60000L, works.SharedAmmoBomMinor);
            Assert.AreEqual(600000L, works.SharedAmmoVendorValueMinor);
            Assert.AreEqual(90, works.SharedAmmoSavingsPct);
            Assert.AreEqual(122, works.SharedAmmoWorkUnits);
            Assert.AreEqual("volatiles", works.BestRefiningWuRecipeId);
            Assert.AreEqual(45000L, works.BestRefiningWuMinor);

            var fittings = works.Rows.Find(r => r.RecipeId == "fittings");
            Assert.IsNotNull(fittings);
            Assert.AreEqual(8800, fittings.VolumeDeltaLiters);

            var he105 = works.Rows.Find(r => r.RecipeId == "he_105");
            Assert.IsNotNull(he105);
            Assert.AreEqual(40, he105.OutputQty);
            Assert.AreEqual(90, he105.SavingsPctVsVendor);

            Assert.AreEqual("+works/quote metals", works.QuoteMetalsCommand);
            Assert.AreEqual("+works/quote structural_alloys", works.QuoteAlloysCommand);
            Assert.AreEqual("+works/quote he_105", works.QuoteHe105Command);
        }

        [Test]
        public void CoopFleetAndVestaCompetition_Tracks8DrayRosterAnd4CompetedGoods()
        {
            var comp = TacSimEconomyParsers.BuildCoopFleetAndVestaCompetitionAdvisor(BuildWaveQKTradeFixture());
            Assert.AreEqual(8, comp.CoopPoolCount);
            Assert.IsTrue(comp.CoopHullNames.Contains("Slack Water"));
            Assert.IsTrue(comp.CoopHullNames.Contains("Tally Ho"));
            Assert.AreEqual(2500000L, comp.CoopStakeMinor);
            Assert.AreEqual(9000000L, comp.CoopBuyoutMinor);
            Assert.AreEqual(6500000L, comp.CoopNetBuyoutDeltaMinor);
            Assert.AreEqual(36000000L, comp.CoopLayBreakEvenProfitMinor);
            Assert.AreEqual(1750L, comp.CoopIceOreRefMinor);
            Assert.AreEqual(3500L, comp.CoopMetalOreRefMinor);
            Assert.AreEqual(3, comp.VestaHullCount);
            Assert.AreEqual(40, comp.VestaLotTonnes);
            Assert.AreEqual(100, comp.VestaMinMarginPermille);
            Assert.AreEqual(4, comp.VestaCompetedGoods.Count);
            Assert.IsTrue(comp.NpcFreeGoods.Contains("metals"));
            Assert.IsTrue(comp.NpcFreeGoods.Contains("industrial_parts"));

            Assert.AreEqual("+coop", comp.CheckCoopCommand);
            Assert.AreEqual("+market", comp.CheckMarketCommand);
            Assert.AreEqual("+chart", comp.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQKButtonsAndResetsState()
        {
            var root = new GameObject("WaveQKRoot");
            try
            {
                var trade = BuildWaveQKTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestWorksRefiningAndAmmo);
                Assert.AreEqual("works_refining_ready", panels.LatestWorksRefiningAndAmmo.Status);
                Assert.IsNotNull(panels.LatestCoopFleetAndVesta);
                Assert.AreEqual("coop_and_vesta_ready", panels.LatestCoopFleetAndVesta.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_refining_metals", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_refining_alloys", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_refining_he105", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("vesta_coop_desk", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("vesta_coop_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("vesta_coop_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+works/quote metals",
                        "+works/quote structural_alloys",
                        "+works/quote he_105",
                        "+coop",
                        "+market",
                        "+chart"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestWorksRefiningAndAmmo);
                Assert.IsNull(panels.LatestCoopFleetAndVesta);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
