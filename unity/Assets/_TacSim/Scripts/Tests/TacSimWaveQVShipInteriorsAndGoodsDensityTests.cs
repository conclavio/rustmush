using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QV: Ship Interior Compartments & Stowage Layout Atlas + Master Goods Density & Cube-Out Reference Table.
    /// </summary>
    public sealed class TacSimWaveQVShipInteriorsAndGoodsDensityTests
    {
        private static TacSimTradeAndShipState BuildWaveQVTradeFixture(string hullClass = "dray_p")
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
        public void ShipInteriorAndStowageAtlas_MapsAllSixSpacecraftAndDrayPHoldTradeoff()
        {
            var drayP = TacSimEconomyParsers.BuildShipInteriorAndStowageAtlas(BuildWaveQVTradeFixture("dray_p"));
            Assert.AreEqual("bay_equipped_hull", drayP.Status);
            Assert.AreEqual(6, drayP.SpacecraftCount);
            Assert.AreEqual(6, drayP.Hulls.Count);
            Assert.IsNotNull(drayP.ActiveEntry);
            Assert.AreEqual("dray_p", drayP.ActiveEntry.HullId);
            Assert.AreEqual(86, drayP.ActiveEntry.CargoMassT);
            Assert.AreEqual(103.2f, drayP.ActiveEntry.CargoVolumeM3, 0.01f);
            Assert.AreEqual(14, drayP.DrayToDrayPCargoTradeoffT);
            Assert.AreEqual(16.8f, drayP.DrayToDrayPCargoTradeoffM3, 0.01f);
            Assert.AreEqual(1200, drayP.HalcyonCrewDays);
            Assert.AreEqual(8, drayP.HalcyonBerths);
            Assert.AreEqual("+ship", drayP.CheckShipCommand);
            Assert.AreEqual("+bay ship", drayP.CheckBayCommand);
            Assert.AreEqual("+passage", drayP.CheckPassageCommand);

            var dray = TacSimEconomyParsers.BuildShipInteriorAndStowageAtlas(BuildWaveQVTradeFixture("dray"));
            Assert.AreEqual("bulk_only_hull", dray.Status);
            Assert.AreEqual(100, dray.ActiveEntry.CargoMassT);
        }

        [Test]
        public void MasterGoodsDensityTable_FlagsCubeOutGoodsAndSpecialStowageTraps()
        {
            var goods = TacSimEconomyParsers.BuildMasterGoodsDensityAndStowageTable(BuildWaveQVTradeFixture("dray"));
            Assert.AreEqual("goods_density_table_ready", goods.Status);
            Assert.AreEqual(45, goods.TotalCatalogGoods);
            Assert.AreEqual(5, goods.StowageClassCount);
            Assert.AreEqual("instrument_boards", goods.BulkiestTradeGoodId);
            Assert.AreEqual(2550, goods.BulkiestTradeVolumeLPerT);
            Assert.AreEqual(47, goods.BoardsDrayCubeOutT);
            Assert.AreEqual(52, goods.FittingsDrayCubeOutT);
            Assert.AreEqual(85, goods.VolatilesDrayCubeOutT);
            Assert.AreEqual(11, goods.CarbonOreHopperCubeOutT);
            Assert.AreEqual("structural_alloys", goods.DensestTradeGoodId);
            Assert.AreEqual(300, goods.DensestTradeVolumeLPerT);
            Assert.AreEqual(30000, goods.HaulerPlantMassKg);
            Assert.AreEqual("stow.kit", goods.RelayBlankStowageClass);
            Assert.AreEqual("+market", goods.CheckMarketCommand);
            Assert.AreEqual("+market/depth tacsim:instrument_boards", goods.CheckBoardsDepthCommand);
            Assert.AreEqual("+market/depth tacsim:structural_alloys", goods.CheckAlloysDepthCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQVButtonsAndResetsState()
        {
            var root = new GameObject("WaveQVRoot");
            try
            {
                var trade = BuildWaveQVTradeFixture("dray_p");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestShipInteriorAndStowage);
                Assert.AreEqual("bay_equipped_hull", panels.LatestShipInteriorAndStowage.Status);
                Assert.IsNotNull(panels.LatestMasterGoodsDensity);
                Assert.AreEqual("goods_density_table_ready", panels.LatestMasterGoodsDensity.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ship_interior_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ship_interior_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ship_interior_passage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("goods_density_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("goods_density_boards", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("goods_density_alloys", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+bay ship",
                        "+passage",
                        "+market",
                        "+market/depth tacsim:instrument_boards",
                        "+market/depth tacsim:structural_alloys"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestShipInteriorAndStowage);
                Assert.IsNull(panels.LatestMasterGoodsDensity);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
