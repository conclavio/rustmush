using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QZ: 6-DOF Space RCS & Ordnance Magazine Budget Atlas + Works 28-Recipe Complete Manufacturing Catalog.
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
        public void Works28RecipeCatalog_AuditsAllSixManufacturingTiers()
        {
            var works = TacSimEconomyParsers.BuildWorks28RecipeCatalog(BuildWaveQZTradeFixture("dray"));
            Assert.AreEqual("works_catalog_ready", works.Status);
            Assert.AreEqual(28, works.TotalRecipeCount);
            Assert.AreEqual(6, works.CategoryCount);
            Assert.AreEqual(6, works.Categories.Count);
            Assert.AreEqual(5, works.RefiningCount);
            Assert.AreEqual(7, works.MunitionsCount);
            Assert.AreEqual(5, works.MountsCount);
            Assert.AreEqual(4, works.SensorsCount);
            Assert.AreEqual(4, works.PlantsCount);
            Assert.AreEqual(3, works.CoresCount);
            Assert.AreEqual(2, works.FastestWorkUnits);
            Assert.AreEqual("plant_hauler", works.LongestRecipeId);
            Assert.AreEqual(480, works.LongestWorkUnits);
            Assert.AreEqual("+works/quote structural_alloys", works.QuoteAlloysCommand);
            Assert.AreEqual("+works/quote torpedo", works.QuoteTorpedoCommand);
            Assert.AreEqual("+works/quote plant_hauler", works.QuoteHaulerPlantCommand);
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
                Assert.IsNotNull(panels.LatestWorks28Recipes);
                Assert.AreEqual("works_catalog_ready", panels.LatestWorks28Recipes.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_rcs_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_rcs_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_rcs_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_cat_alloys", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_cat_torpedo", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_cat_plant", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+bay ship",
                        "+market",
                        "+works/quote structural_alloys",
                        "+works/quote torpedo",
                        "+works/quote plant_hauler"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpaceRcsAndMagazines);
                Assert.IsNull(panels.LatestWorks28Recipes);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
