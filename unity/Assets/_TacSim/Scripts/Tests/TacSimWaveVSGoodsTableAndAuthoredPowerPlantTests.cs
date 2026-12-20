using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VS (PR 206): Goods Table Measures &amp; Munitions Rearm Bounds + Authored Power Plant Part Identity.
    /// </summary>
    public sealed class TacSimWaveVSGoodsTableAndAuthoredPowerPlantTests
    {
        private static TacSimTradeAndShipState BuildWaveVSTradeFixture(string venue = "ceres")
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
        public void GoodsTableMeasuresAdvisor_ReportsRowCapsDualMeasuresMunitionsRearmAndBeamRecharge()
        {
            var gds = TacSimEconomyParsers.BuildGoodsTableMeasuresRulesAdvisor(BuildWaveVSTradeFixture());
            Assert.AreEqual("goods_table_measures_rules_ready", gds.Status);
            Assert.AreEqual(256, gds.MaxGoodsCatalogRows);
            Assert.AreEqual(8, gds.MaxRegisteredMeasures);
            Assert.AreEqual(16, gds.MaxUnitWordBytes);
            Assert.AreEqual(1000000000, gds.MaxReferenceMajor);
            Assert.AreEqual(10000, gds.MaxMunitionsRoundsPerUnit);
            Assert.IsTrue(gds.DualMassAndPackedVolumeNeverCollapsed);
            Assert.IsTrue(gds.BeamChargeRechargedByWorkshopPowerNotGood);
            Assert.AreEqual(3, gds.Rules.Count);
            Assert.AreEqual("+market", gds.CheckMarketCommand);
            Assert.AreEqual("+ship", gds.CheckShipCommand);
            Assert.AreEqual("+works", gds.CheckWorksCommand);
        }

        [Test]
        public void AuthoredPowerPlantAdvisor_ReportsMassBoundsHaulerMassStatesAndInterchangeability()
        {
            var pln = TacSimEconomyParsers.BuildAuthoredPowerPlantRulesAdvisor(BuildWaveVSTradeFixture());
            Assert.AreEqual("authored_power_plant_rules_ready", pln.Status);
            Assert.AreEqual(1, pln.MinPlantMassKg);
            Assert.AreEqual(1000000, pln.MaxPlantMassKg);
            Assert.AreEqual(30000, pln.HaulerReferencePlantKg);
            Assert.AreEqual(3, pln.StandardPowerStatesCount);
            Assert.IsTrue(pln.StrippedPartInterchangeableAcrossHulls);
            Assert.IsTrue(pln.RefusesMissingPlantOrStateDivergenceAtBuild);
            Assert.AreEqual(3, pln.Rules.Count);
            Assert.AreEqual("+bay ship", pln.CheckBayShipCommand);
            Assert.AreEqual("+works", pln.CheckWorksCommand);
            Assert.AreEqual("+ship", pln.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVSButtonsAndResetsState()
        {
            var root = new GameObject("WaveVSRoot");
            try
            {
                var trade = BuildWaveVSTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestGoodsTableMeasuresRules);
                Assert.AreEqual("goods_table_measures_rules_ready", panels.LatestGoodsTableMeasuresRules.Status);
                Assert.IsNotNull(panels.LatestAuthoredPowerPlantRules);
                Assert.AreEqual("authored_power_plant_rules_ready", panels.LatestAuthoredPowerPlantRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_gds_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_gds_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_gds_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_pln_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_pln_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_pln_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+ship",
                        "+works",
                        "+bay ship",
                        "+works",
                        "+ship",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestGoodsTableMeasuresRules);
                Assert.IsNull(panels.LatestAuthoredPowerPlantRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
