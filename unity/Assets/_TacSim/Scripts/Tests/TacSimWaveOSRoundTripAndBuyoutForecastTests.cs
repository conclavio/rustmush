using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OS: Volume-Aware Round-Trip Trade Circuit Planner (Net of Fuel, Provisions & Co-op Share)
    /// & Co-op Charter Buyout Progress Forecaster.
    /// </summary>
    public sealed class TacSimWaveOSRoundTripAndBuyoutForecastTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture(long creditsMinor = 2000000L)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": {creditsMinor},
                ""balance_text"": ""{creditsMinor / 100.0:0.00}cr"",
                ""listings"": [
                    {{ ""id"": 701, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Refined Metals"", ""available_qty"": 120, ""unit_price_minor"": 15000, ""price_text"": ""150.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true }},
                    {{ ""id"": 702, ""side"": ""ask"", ""good"": ""propellant"", ""good_label"": ""Reaction Mass"", ""available_qty"": 100, ""unit_price_minor"": 4000, ""price_text"": ""40.00cr"", ""vendor_name"": ""Ceres Depot"", ""funded"": true }},
                    {{ ""id"": 703, ""side"": ""ask"", ""good"": ""provisions"", ""good_label"": ""Crew Provisions"", ""available_qty"": 200, ""unit_price_minor"": 1000, ""price_text"": ""10.00cr"", ""vendor_name"": ""Ceres Depot"", ""funded"": true }},
                    {{ ""id"": 704, ""side"": ""bid"", ""good"": ""industrial_parts"", ""good_label"": ""Yard Fittings"", ""available_qty"": 100, ""unit_price_minor"": 48000, ""price_text"": ""480.00cr"", ""vendor_name"": ""Ceres Yard"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {{
                        ""cargo_kg"": 0,
                        ""cargo_limit_kg"": 100000,
                        ""volume_l"": 0,
                        ""volume_limit_l"": 120000,
                        ""items"": []
                    }}
                }},
                ""market_bulletins"": {{
                    ""published_ic_day"": 40,
                    ""by_good"": {{
                        ""metals"": [
                            {{ ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 23000, ""best_bid_qty"": 120, ""is_current_port"": false }}
                        ],
                        ""industrial_parts"": [
                            {{ ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_ask_minor"": 38000, ""best_ask_qty"": 100, ""is_current_port"": false }}
                        ]
                    }}
                }}
            }}"));

            CharterFeed.Give(trade, @"{""buyout_minor"":5000000,""buyout_gap_minor"":3000000}", 2000000L);
            return trade.Charted();
        }

        [Test]
        public void Parsers_ComputeVolumeClampedNetCircuitsAndCoopBuyoutForecast()
        {
            var trade = BuildTradeFixture(2000000L);
            var coop = trade.Charter.Statement;
            Assert.IsTrue(coop.HasStatement);
            Assert.AreEqual(250, coop.SharePermille);
            Assert.AreEqual(5000000L, coop.BuyoutMinor);

            var circuits = TacSimEconomyParsers.BuildRoundTripCircuitPlan(trade, coop, 5);
            Assert.AreEqual(1, circuits.Count);
            var c = circuits[0];
            Assert.AreEqual("stickney", c.DestPortId);
            Assert.AreEqual("ceres_stickney", c.CorridorId);
            Assert.AreEqual("high", c.RiskTier);
            Assert.AreEqual(100, c.Outbound.RecommendedQty);
            Assert.AreEqual("mass", c.Outbound.LimitReason);
            Assert.AreEqual(800000L, c.Outbound.LegGrossProfitMinor);
            Assert.AreEqual("+market/quote 701=100", c.Outbound.MarketQuoteCommand);

            Assert.IsNotNull(c.Backhaul);
            Assert.AreEqual(52, c.Backhaul.RecommendedQty);
            Assert.AreEqual("volume", c.Backhaul.LimitReason);
            Assert.AreEqual(520000L, c.Backhaul.LegGrossProfitMinor);

            Assert.AreEqual(1320000L, c.GrossLoopProfitMinor);
            Assert.AreEqual(330000L, c.CoopShareDeductionMinor);
            Assert.AreEqual("+ship/plan stickney", c.PlotRouteCommand);
            Assert.AreEqual("@corridor/rules ceres_stickney", c.InspectCorridorCommand);

            var forecast = TacSimEconomyParsers.BuildCoopBuyoutForecast(coop, trade);
            Assert.IsTrue(forecast.HasCharter);
            Assert.AreEqual(40, forecast.ProgressPct);
            Assert.AreEqual(3000000L, forecast.RemainingShortfallMinor);
            Assert.IsFalse(forecast.ReadyForBuyout);

            // Money alone does not make it ready: she must stand where the buyout is signed, and the server knows that.
            Assert.IsFalse(TacSimEconomyParsers.BuildCoopBuyoutForecast(coop, BuildTradeFixture(5200000L)).ReadyForBuyout);
            var ready = CharterFeed.Statement(@"{""buyout_minor"":5000000,""buyout_gap_minor"":0,""can_buy_out"":true}", 5200000L);
            Assert.IsTrue(TacSimEconomyParsers.BuildCoopBuyoutForecast(ready, trade).ReadyForBuyout);
        }

        [Test]
        public void EconomyPanels_DispatchesCircuitQuoteRulesPlotAndConfirmedCoopBuyout()
        {
            var root = new GameObject("WaveOSRoot");
            try
            {
                var trade = BuildTradeFixture(5200000L);
                CharterFeed.Give(trade, @"{""buyout_minor"":5000000,""buyout_gap_minor"":0,""can_buy_out"":true}", 5200000L);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);
                Assert.AreEqual(1, panels.LatestRoundTripCircuits.Count);
                Assert.IsNotNull(panels.LatestCoopBuyoutForecast);
                Assert.IsTrue(panels.LatestCoopBuyoutForecast.ReadyForBuyout);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("circuit_quote_out", "ceres_stickney"));
                Assert.AreEqual("+market/quote 701=100", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("circuit_rules", "ceres_stickney"));
                Assert.AreEqual("@corridor/rules ceres_stickney", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("circuit_plot", "ceres_stickney"));
                Assert.AreEqual("+ship/plan stickney", emitted[emitted.Count - 1]);

                int beforeBuyout = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("buyout_sign", string.Empty));
                Assert.AreEqual(beforeBuyout, emitted.Count);
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("buyout_sign", string.Empty));
                Assert.AreEqual("+coop/buyout", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AnAdvisedActThatIsGoneWhileItWaits_LeavesItsButtonAlone()
        {
            var root = new GameObject("WaveOSRoot");
            ScreenStage.GoneIsNull(true);
            try
            {
                var trade = BuildTradeFixture(5200000L);
                CharterFeed.Give(trade, @"{""buyout_minor"":5000000,""buyout_gap_minor"":0,""can_buy_out"":true}", 5200000L);
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                hud.BindTradeState(trade);
                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("buyout_sign", string.Empty));

                // The server says no now, so the cards are made anew without the button.
                CharterFeed.Give(trade, @"{""buyout_minor"":5000000,""buyout_gap_minor"":0,""can_buy_out"":false}", 5200000L);
                panels.SetProfitAdvisorOpen(true);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("buyout_sign", string.Empty));
                Assert.DoesNotThrow(TacSimSecondPress.DropWaiting);
            }
            finally
            {
                ScreenStage.GoneIsNull(false);
                Object.DestroyImmediate(root);
            }
        }
    }
}
