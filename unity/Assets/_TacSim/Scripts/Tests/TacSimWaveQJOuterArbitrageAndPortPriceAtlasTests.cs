using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QJ: Outer-System Grand Arbitrage & Concord Relief Planner + Five-Port Bunkering, Provisions & Emergency Scarcity Atlas.
    /// </summary>
    public sealed class TacSimWaveQJOuterArbitrageAndPortPriceAtlasTests
    {
        private static TacSimTradeAndShipState BuildWaveQJTradeFixture(string venue = "luna")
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
            return trade.Charted();
        }

        [Test]
        public void OuterSystemArbitragePlanner_ComputesDensityMixLoadsAndConcordReliefAtLuna()
        {
            var atLuna = TacSimEconomyParsers.BuildOuterSystemArbitragePlanner(BuildWaveQJTradeFixture("luna"));
            Assert.IsTrue(atLuna.AtLunaReliefOffice);
            Assert.AreEqual("luna_relief_and_outbound", atLuna.Status);
            Assert.AreEqual("Long Vigil", atLuna.ConcordReliefHullName);
            Assert.AreEqual("halcyon", atLuna.ConcordReliefUnit);
            Assert.AreEqual(100L, atLuna.ConcordReliefStakeMinor);
            Assert.AreEqual(0, atLuna.ConcordReliefSharePermille);
            Assert.AreEqual(5, atLuna.Legs.Count);

            var lunaDeimos = atLuna.Legs.Find(l => l.Id == "luna_deimos_mixed");
            Assert.IsNotNull(lunaDeimos);
            Assert.AreEqual(1160000L, lunaDeimos.GrossMarginMinor);
            Assert.AreEqual(220000L, lunaDeimos.MixBonusMinor);
            Assert.AreEqual(138095L, lunaDeimos.MarginPerIcDayMinor);

            var lunaTitan = atLuna.Legs.Find(l => l.Id == "luna_titan_mixed");
            Assert.IsNotNull(lunaTitan);
            Assert.AreEqual(4560000L, lunaTitan.GrossMarginMinor);
            Assert.AreEqual(960000L, lunaTitan.MixBonusMinor);

            var titanDeimos = atLuna.Legs.Find(l => l.Id == "titan_deimos_mixed");
            Assert.IsNotNull(titanDeimos);
            Assert.AreEqual(1450000L, titanDeimos.GrossMarginMinor);

            Assert.AreEqual("+market", atLuna.CheckMarketCommand);
            Assert.AreEqual("+ship/plan deimos", atLuna.PlanTopRunCommand);
            Assert.AreEqual("+market/depth tacsim:instrument_boards", atLuna.CheckDepthBoardsCommand);
        }

        [Test]
        public void FivePortPriceAtlas_FlagsTitanDoubleProvisionsAndCheapestFuel()
        {
            var atTitan = TacSimEconomyParsers.BuildFivePortPriceAtlas(BuildWaveQJTradeFixture("titan"));
            Assert.AreEqual("titan_provisions_premium", atTitan.Status);
            Assert.AreEqual(6, atTitan.Ports.Count);
            Assert.AreEqual("titan", atTitan.CheapestPropellantPortId);
            Assert.AreEqual(3000L, atTitan.CheapestPropellantAskMinor);
            Assert.AreEqual("titan", atTitan.CostliestProvisionsPortId);
            Assert.AreEqual(2000L, atTitan.CostliestProvisionsAskMinor);
            Assert.AreEqual(120000L, atTitan.Locker120dFillSavingsVsTitanMinor);
            Assert.AreEqual(120000L, atTitan.Tank40tBunkerSavingsAtTitanMinor);
            Assert.AreEqual(150000L, atTitan.UniformImpoundReleaseFeeMinor);

            var isidis = atTitan.Ports.Find(p => p.PortId == "isidis");
            Assert.IsNotNull(isidis);
            Assert.IsNull(isidis.PropellantAskMinor);
            Assert.IsNull(isidis.ProvisionsAskMinor);

            Assert.AreEqual("+market/vendors", atTitan.CheckMarketVendorsCommand);
            Assert.AreEqual("+market/depth tacsim:propellant", atTitan.CheckPropellantDepthCommand);
            Assert.AreEqual("+market/depth tacsim:provisions", atTitan.CheckProvisionsDepthCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQJButtonsAndResetsState()
        {
            var root = new GameObject("WaveQJRoot");
            try
            {
                var trade = BuildWaveQJTradeFixture("luna");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestOuterSystemArbitrage);
                Assert.AreEqual("luna_relief_and_outbound", panels.LatestOuterSystemArbitrage.Status);
                Assert.IsNotNull(panels.LatestFivePortPriceAtlas);
                Assert.AreEqual("inner_standard_port", panels.LatestFivePortPriceAtlas.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("outer_arb_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("outer_arb_plan", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("outer_arb_boards", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_atlas_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_atlas_fuel", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_atlas_stores", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+ship/plan deimos",
                        "+market/depth tacsim:instrument_boards",
                        "+market/vendors",
                        "+market/depth tacsim:propellant",
                        "+market/depth tacsim:provisions"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestOuterSystemArbitrage);
                Assert.IsNull(panels.LatestFivePortPriceAtlas);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
