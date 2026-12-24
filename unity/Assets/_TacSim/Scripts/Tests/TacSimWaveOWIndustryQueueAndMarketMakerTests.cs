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
    /// Wave OW: Local Market-Making Spread Advisor.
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
        public void Parsers_ComputeMarketMakerSpreads()
        {
            var trade = BuildTradeFixture();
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
        public void EconomyPanels_DispatchesMarketMakerActions()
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
                panels.SetProfitAdvisorOpen(true);

                Assert.AreEqual(2, panels.LatestMarketMakerSpreads.Count);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mm_depth", "instrument_boards"));
                BookFeed.AssertShows(hud, emitted, "instrument_boards");

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mm_history", "instrument_boards"));
                BookFeed.AssertShows(hud, emitted, "instrument_boards");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
