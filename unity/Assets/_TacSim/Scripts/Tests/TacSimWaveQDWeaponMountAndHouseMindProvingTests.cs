using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QD: Ground Weapon Mount Craft-vs-Buyback & Beam Anti-Drone Refit Advisor + House Mind & Proving Ground Certification Planner.
    /// </summary>
    public sealed class TacSimWaveQDWeaponMountAndHouseMindProvingTests
    {
        private static TacSimTradeAndShipState BuildWaveQDTradeFixture(long creditsMinor = 500000L)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": {creditsMinor},
                ""balance_text"": ""{creditsMinor / 100}.00cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 200, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""ask"", ""good"": ""industrial_parts"", ""available_qty"": 200, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }},
                    {{ ""id"": 3, ""side"": ""ask"", ""good"": ""instrument_boards"", ""available_qty"": 100, ""unit_price_minor"": 90000, ""price_text"": ""900.00cr"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void GroundWeaponMountCraftAdvisor_RanksTopWuYieldAndEncodesBeamArmorRule()
        {
            var mounts = TacSimEconomyParsers.BuildGroundWeaponMountCraftAdvisor(BuildWaveQDTradeFixture(500000L));
            Assert.AreEqual(5, mounts.Rows.Count);
            Assert.AreEqual("mount_mg", mounts.BestProfitPerWuRecipeId);
            Assert.AreEqual("mount_laser", mounts.HighestBatchNetRecipeId);
            Assert.AreEqual("works_profit_ready", mounts.Status);
            Assert.AreEqual(20, mounts.BeamArmorMultiplierPct);
            Assert.AreEqual(100, mounts.BeamInternalMultiplierPct);
            Assert.AreEqual(20, mounts.LaserHeatPerShot);
            Assert.AreEqual(60, mounts.LaserHeatCeiling);

            var mg = mounts.Rows.Find(r => r.RecipeId == "mount_mg");
            Assert.IsNotNull(mg);
            Assert.AreEqual(40000L, mg.BomCostMinor);
            Assert.AreEqual(4, mg.SellableQty); // the port buys 4 of the 10
            Assert.AreEqual(600000L, mg.BatchBuybackMinor);
            Assert.AreEqual(560000L, mg.BatchNetProfitMinor);
            Assert.AreEqual(23333L, mg.ProfitPerWuMinor);

            var laser = mounts.Rows.Find(r => r.RecipeId == "mount_laser");
            Assert.IsNotNull(laser);
            Assert.AreEqual(250000L, laser.BomCostMinor);
            Assert.AreEqual(2160000L, laser.BatchBuybackMinor);
            Assert.AreEqual(1910000L, laser.BatchNetProfitMinor);

            Assert.AreEqual("+works/quote mount_mg", mounts.QuoteTopMarginCommand);
            Assert.AreEqual("+works/quote mount_laser", mounts.QuoteLaserMountCommand);
            Assert.AreEqual("+bay ship", mounts.CheckBayCommand);
        }

        [Test]
        public void HouseMindProvingPlanner_CatalogsAllThreeHousePackagesAndConductTrials()
        {
            var proving = TacSimEconomyParsers.BuildHouseMindProvingPlanner(BuildWaveQDTradeFixture());
            Assert.AreEqual(3, proving.HousePackages.Count);
            Assert.AreEqual("Coprates Drill", proving.HousePackages[0].Name);
            Assert.AreEqual("sealed", proving.HousePackages[1].Form);
            CollectionAssert.AreEqual(new[] { "Escort", "Transit" }, proving.HousePackages[2].Profiles);
            Assert.AreEqual("heavy_mk1", proving.ClassIIIChassis);
            CollectionAssert.AreEqual(new[] { "duel", "muster", "hold" }, proving.ProvingScenarios);
            Assert.AreEqual(8, proving.ConductTotalCases);
            Assert.AreEqual(5, proving.ConductSeedCount);
            Assert.AreEqual("+minds", proving.CheckMindsCommand);
            Assert.AreEqual("+core", proving.CheckCoreCommand);
            Assert.AreEqual("+ship", proving.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQDButtonsAndResetsState()
        {
            var root = new GameObject("WaveQDRoot");
            try
            {
                var trade = BuildWaveQDTradeFixture(500000L);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestGroundWeaponMountCraft);
                Assert.AreEqual("works_profit_ready", panels.LatestGroundWeaponMountCraft.Status);
                Assert.IsNotNull(panels.LatestHouseMindProving);
                Assert.AreEqual("proving_catalog_ready", panels.LatestHouseMindProving.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("weapon_mount_top", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("weapon_mount_laser", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("weapon_mount_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mind_proving_catalog", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mind_proving_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mind_proving_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+works/quote mount_mg",
                        "+works/quote mount_laser",
                        "+bay ship",
                        "+minds",
                        "+core",
                        "+ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestGroundWeaponMountCraft);
                Assert.IsNull(panels.LatestHouseMindProving);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
