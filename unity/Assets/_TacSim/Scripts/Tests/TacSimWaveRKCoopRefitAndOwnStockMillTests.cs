using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RK: Co-op Dray <-> Dray-P Refit Gate & Magazine Carryover + Port Mill Batch Cadence & Own-Stock Propellant Floor.
    /// </summary>
    public sealed class TacSimWaveRKCoopRefitAndOwnStockMillTests
    {
        private static TacSimTradeAndShipState BuildWaveRKTradeFixture(string venue = "ceres")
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
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void CoopDrayRefitGateAdvisor_ReportsEightGatesAndMagazineCarryover()
        {
            var refit = TacSimEconomyParsers.BuildCoopDrayRefitGateAdvisor(BuildWaveRKTradeFixture());
            Assert.AreEqual("coop_refit_gates_ready", refit.Status);
            Assert.AreEqual(100, refit.StandardHoldTonnes);
            Assert.AreEqual(86, refit.ProspectorHoldTonnes);
            Assert.AreEqual(2, refit.ProspectorBayRigs);
            Assert.AreEqual(8, refit.RefitPrerequisiteCount);
            Assert.IsTrue(refit.PreservesIdentityAndVault);
            Assert.IsTrue(refit.CarriesExistingMagazines);
            Assert.IsTrue(refit.RefusesDamagedHull);
            Assert.IsTrue(refit.RefusesCoredHull);
            Assert.IsFalse(refit.ProvisionsBlockRefit);
            Assert.AreEqual(3, refit.Gates.Count);
            Assert.AreEqual("+coop", refit.CheckCoopCommand);
            Assert.AreEqual("+ship", refit.CheckShipCommand);
            Assert.AreEqual("+bay ship", refit.CheckBayCommand);
        }

        [Test]
        public void OwnStockMillCadenceAdvisor_ReportsFiveToTwoOreAndFiveToFourPropellantFloor()
        {
            var mill = TacSimEconomyParsers.BuildOwnStockMillCadenceAdvisor(BuildWaveRKTradeFixture());
            Assert.AreEqual("own_stock_mill_ready", mill.Status);
            Assert.AreEqual(20, mill.OreMillBatchTonnes);
            Assert.AreEqual(40, mill.OreMillDailyCapTonnes);
            Assert.AreEqual(5, mill.OreMillInputRatio);
            Assert.AreEqual(2, mill.OreMillOutputRatio);
            Assert.AreEqual(5, mill.OwnStockPropellantInputRatio);
            Assert.AreEqual(4, mill.OwnStockPropellantOutputRatio);
            Assert.AreEqual(5000, mill.OwnStockPropellantFloorTonnes);
            Assert.AreEqual(4000, mill.ExchangeMetalSeedTonnes);
            Assert.AreEqual(9600, mill.OccatorWaterSeedTonnes);
            Assert.AreEqual(2, mill.MaxBatchesPerMillPerIcDay);
            Assert.IsTrue(mill.UnsettledDrawDefersRestock);
            Assert.IsFalse(mill.MilledOutputHasLineageRoot);
            Assert.AreEqual(3, mill.Rules.Count);
            Assert.AreEqual("+market", mill.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", mill.CheckVendorsCommand);
            Assert.AreEqual("+market/depth tacsim:propellant", mill.CheckDepthPropellantCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRKButtonsAndResetsState()
        {
            var root = new GameObject("WaveRKRoot");
            try
            {
                var trade = BuildWaveRKTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCoopDrayRefit);
                Assert.AreEqual("coop_refit_gates_ready", panels.LatestCoopDrayRefit.Status);
                Assert.IsNotNull(panels.LatestOwnStockMill);
                Assert.AreEqual("own_stock_mill_ready", panels.LatestOwnStockMill.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_refit_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_refit_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_refit_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("own_stock_mill_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("own_stock_mill_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("own_stock_mill_prop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+coop",
                        "+ship",
                        "+bay ship",
                        "+market",
                        "+market/vendors",
                        "+market/depth tacsim:propellant"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCoopDrayRefit);
                Assert.IsNull(panels.LatestOwnStockMill);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
