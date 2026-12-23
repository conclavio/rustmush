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
    /// Wave OW: Active Works/Yard Order Queue Aggregator & Local Market-Making Spread Advisor.
    /// </summary>
    public sealed class TacSimWaveOWIndustryQueueAndMarketMakerTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 300000,
                ""balance_text"": ""3,000.00cr"",
                ""listings"": [
                    { ""id"": 1201, ""side"": ""ask"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 10, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1202, ""side"": ""ask"", ""good"": ""industrial_parts"", ""good_label"": ""Industrial Parts"", ""available_qty"": 10, ""unit_price_minor"": 45000, ""price_text"": ""450.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1203, ""side"": ""ask"", ""good"": ""instrument_boards"", ""good_label"": ""Instrument Boards"", ""available_qty"": 5, ""unit_price_minor"": 110000, ""price_text"": ""1,100.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1204, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""Refined Metals"", ""available_qty"": 50, ""unit_price_minor"": 26000, ""price_text"": ""260.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1210, ""side"": ""bid"", ""good"": ""instrument_boards"", ""good_label"": ""Instrument Boards"", ""available_qty"": 5, ""unit_price_minor"": 80000, ""price_text"": ""800.00cr"", ""vendor_name"": ""Ceres Optics"", ""funded"": true },
                    { ""id"": 1211, ""side"": ""bid"", ""good"": ""metals"", ""good_label"": ""Refined Metals"", ""available_qty"": 50, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Ceres Foundry"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 2000,
                        ""cargo_limit_kg"": 100000,
                        ""items"": [
                            { ""good"": ""structural_alloys"", ""label"": ""Structural Alloys"", ""qty"": 2, ""movable_qty"": 2, ""unit"": ""t"", ""mass_kg"": 2000 },
                            { ""good"": ""industrial_parts"", ""label"": ""Industrial Parts"", ""qty"": 1, ""movable_qty"": 1, ""unit"": ""t"", ""mass_kg"": 1000 }
                        ]
                    }
                }
            }"));
            return trade;
        }

        [Test]
        public void Parsers_AggregateIndustryQueueShortfallsAndComputeMarketMakerSpreads()
        {
            var orders = new List<ParsedIndustryOrderCard>
            {
                new ParsedIndustryOrderCard
                {
                    OrderId = "12",
                    IsYard = false,
                    Recipe = "mount_laser",
                    Quantity = 1,
                    Phase = IndustryOrderPhase.NeedsBill,
                    BuyCommand = "+works/buy 12",
                    CollectCommand = "+works/collect 12",
                    CancelCommand = "+works/cancel 12",
                    Shortfalls = new List<IndustryOrderShortfall>
                    {
                        new IndustryOrderShortfall { GoodSlug = "structural_alloys", RequiredQty = 2 },
                        new IndustryOrderShortfall { GoodSlug = "industrial_parts", RequiredQty = 2 },
                        new IndustryOrderShortfall { GoodSlug = "instrument_boards", RequiredQty = 1 }
                    }
                },
                new ParsedIndustryOrderCard
                {
                    OrderId = "14",
                    IsYard = true,
                    Recipe = "tv_escort",
                    Quantity = 1,
                    Phase = IndustryOrderPhase.NeedsBill,
                    BuyCommand = "+yard/buy 14",
                    CollectCommand = "+yard/collect 14",
                    CancelCommand = "+yard/cancel 14",
                    Shortfalls = new List<IndustryOrderShortfall>
                    {
                        new IndustryOrderShortfall { GoodSlug = "structural_alloys", RequiredQty = 3 },
                        new IndustryOrderShortfall { GoodSlug = "industrial_parts", RequiredQty = 1 }
                    }
                },
                new ParsedIndustryOrderCard
                {
                    OrderId = "9",
                    IsYard = false,
                    Recipe = "metals",
                    Quantity = 2,
                    Phase = IndustryOrderPhase.Ready,
                    BuyCommand = "+works/buy 9",
                    CollectCommand = "+works/collect 9",
                    CancelCommand = "+works/cancel 9"
                }
            };

            var trade = BuildTradeFixture();
            var queue = TacSimEconomyParsers.BuildIndustryQueueTracker(orders, trade);
            Assert.AreEqual(3, queue.ActiveOrderCount);
            Assert.AreEqual(1, queue.ReadyCount);
            Assert.AreEqual(2, queue.NeedsBillCount);
            Assert.AreEqual(2, queue.DeliverableOrderCount);
            Assert.AreEqual("+works/collect 9", queue.PriorityActionCommand);
            Assert.IsFalse(queue.PriorityRequiresConfirm);
            var ord12 = queue.Orders.Find(o => o.OrderId == "12");
            Assert.IsNotNull(ord12);
            Assert.AreEqual("+works/deliver 12=all", ord12.DeliverCommand);
            Assert.AreEqual(320000L, queue.TotalEstimatedShortfallCostMinor);
            Assert.IsFalse(queue.Affordable);
            Assert.AreEqual(20000L, queue.CreditShortfallMinor);
            var alloySf = queue.ConsolidatedShortfalls.Find(s => s.GoodId == "structural_alloys");
            Assert.IsNotNull(alloySf);
            Assert.AreEqual(5, alloySf.TotalNeededQty);
            Assert.AreEqual(3, alloySf.NetShortfallQty);
            Assert.AreEqual("+market/quote 1201=3", alloySf.MarketQuoteCommand);

            var spreads = TacSimEconomyParsers.BuildMarketMakerSpreadAdvisor(trade, 6);
            Assert.AreEqual(2, spreads.Count);
            Assert.AreEqual("instrument_boards", spreads[0].GoodId);
            Assert.AreEqual(80100L, spreads[0].SuggestedBidMinor);
            Assert.AreEqual(109900L, spreads[0].SuggestedAskMinor);
            Assert.AreEqual("801", spreads[0].SuggestedBidCrText);
            Assert.AreEqual("1099", spreads[0].SuggestedAskCrText);
            Assert.AreEqual("wide", spreads[0].Tier);
            Assert.AreEqual("+market/depth tacsim:instrument_boards", spreads[0].DepthCommand);
            Assert.AreEqual("+market/history tacsim:instrument_boards", spreads[0].HistoryCommand);
        }

        [Test]
        public void EconomyPanels_DispatchesQueueCollectShortfallQuoteAndMarketMakerActions()
        {
            var root = new GameObject("WaveOWRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "The works here: 2 of 4 slots open.",
                    "Order 12: mount_laser x1, short 5 structural_alloys, 1 instrument_boards.",
                    "Order 9: metals x2, ready to collect."
                });
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestIndustryQueueTracker);
                Assert.AreEqual(2, panels.LatestIndustryQueueTracker.ActiveOrderCount);
                Assert.AreEqual(2, panels.LatestMarketMakerSpreads.Count);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("queue_refresh_works", string.Empty));
                Assert.AreEqual("+works", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("queue_refresh_yard", string.Empty));
                Assert.AreEqual("+yard", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("queue_priority_action", string.Empty));
                Assert.AreEqual("+works/collect 9", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("queue_shortfall_quote", "structural_alloys"));
                Assert.AreEqual("+market/quote 1201=3", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mm_depth", "instrument_boards"));
                Assert.AreEqual("+market/depth tacsim:instrument_boards", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mm_history", "instrument_boards"));
                Assert.AreEqual("+market/history tacsim:instrument_boards", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
