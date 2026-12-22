using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QF: Power Plant Works Production & Refit Economics Advisor + Armor/Walker Cab Endurance & Compute Core Spec Matrix.
    /// </summary>
    public sealed class TacSimWaveQFPowerPlantsAndCabCoreMatrixTests
    {
        private static TacSimTradeAndShipState BuildWaveQFTradeFixture(long creditsMinor = 200000L)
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
                    {{ ""id"": 3, ""side"": ""ask"", ""good"": ""carbon_ore"", ""available_qty"": 200, ""unit_price_minor"": 4500, ""price_text"": ""45.00cr"", ""funded"": true }}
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
        public void PowerPlantWorksAdvisor_RanksLightPlantBatchAndFlagsLowHaulerMargin()
        {
            var plants = TacSimEconomyParsers.BuildPowerPlantWorksAdvisor(BuildWaveQFTradeFixture(200000L));
            Assert.AreEqual(4, plants.Rows.Count);
            Assert.AreEqual(2, plants.NonBuildablePlantCount);
            Assert.AreEqual("plant_light", plants.BestProfitPerWuRecipeId);
            Assert.AreEqual("works_plant_ready", plants.Status);

            var light = plants.Rows.Find(r => r.RecipeId == "plant_light");
            Assert.IsNotNull(light);
            Assert.AreEqual(44500L, light.BomCostMinor);
            Assert.AreEqual(4, light.SellableQty); // the port buys 4 of the 5
            Assert.AreEqual(1200000L, light.BatchBuybackMinor);
            Assert.AreEqual(1155500L, light.BatchNetProfitMinor);
            Assert.AreEqual(19258L, light.ProfitPerWuMinor);

            var hauler = plants.Rows.Find(r => r.RecipeId == "plant_hauler");
            Assert.IsNotNull(hauler);
            Assert.AreEqual(1329000L, hauler.BomCostMinor);
            Assert.AreEqual(471000L, hauler.BatchNetProfitMinor);
            Assert.AreEqual(981L, hauler.ProfitPerWuMinor);

            Assert.AreEqual("+works/quote plant_light", plants.QuoteTopPlantCommand);
            Assert.AreEqual("+works/quote plant_vehicle", plants.QuoteVehiclePlantCommand);
            Assert.AreEqual("+bay ship", plants.CheckBayCommand);
        }

        [Test]
        public void CabAndCoreSpecMatrixAdvisor_EncodesCabLockerAndThreeCoreTiers()
        {
            var matrix = TacSimEconomyParsers.BuildCabAndCoreSpecMatrixAdvisor(BuildWaveQFTradeFixture());
            Assert.AreEqual(7, matrix.ArmorCabHullCount);
            Assert.AreEqual(2, matrix.WalkerCabHullCount);
            Assert.AreEqual(120, matrix.CabLockerMassKg);
            Assert.AreEqual(300, matrix.CabLockerVolumeL);
            Assert.AreEqual(30, matrix.CabProvisionsEnduranceDays);
            Assert.AreEqual(220, matrix.CabPayloadCeilingKg);
            Assert.AreEqual(3, matrix.CoreTiers.Count);
            Assert.AreEqual(1500, matrix.CoreTiers[0].OpsPerThink);
            Assert.AreEqual(3000, matrix.CoreTiers[1].OpsPerThink);
            Assert.AreEqual(250, matrix.CoreTiers[2].ThinkIntervalMs);
            Assert.AreEqual(128, matrix.CoreTiers[2].MemoryKeys);
            Assert.IsFalse(matrix.HardwareRaisesLicenseClass);
            Assert.IsFalse(matrix.CoresIssueOrders);
            Assert.AreEqual("+core", matrix.CheckCoreCommand);
            Assert.AreEqual("+minds", matrix.CheckMindsCommand);
            Assert.AreEqual("+bay ship", matrix.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQFButtonsAndResetsState()
        {
            var root = new GameObject("WaveQFRoot");
            try
            {
                var trade = BuildWaveQFTradeFixture(200000L);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPowerPlantWorks);
                Assert.AreEqual("works_plant_ready", panels.LatestPowerPlantWorks.Status);
                Assert.IsNotNull(panels.LatestCabAndCoreMatrix);
                Assert.AreEqual("core_matrix_ready", panels.LatestCabAndCoreMatrix.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("power_plant_top", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("power_plant_vehicle", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("power_plant_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cab_core_shop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cab_core_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cab_core_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+works/quote plant_light",
                        "+works/quote plant_vehicle",
                        "+bay ship",
                        "+core",
                        "+minds",
                        "+bay ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPowerPlantWorks);
                Assert.IsNull(panels.LatestCabAndCoreMatrix);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
