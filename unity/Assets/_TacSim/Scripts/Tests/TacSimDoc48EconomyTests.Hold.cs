using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The hold beside the board.</summary>
    public sealed partial class TacSimDoc48EconomyTests
    {
        [Test]
        public void SplitPaneVendorShop_UpdatesLiveHoldPane()
        {
            var rootGo = new GameObject("SplitPaneVendorHoldTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSimHudController>();
                hud.BuildHud();

                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);

                MarketListingRow soldRow = null;
                int soldQty = 0;
                bool soldAll = false;
                hud.OnMarketSellRequested += (r, q, all) => { soldRow = r; soldQty = q; soldAll = all; };

                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""balance_minor"": 100000,
                    ""balance_text"": ""1000.00cr"",
                    ""listings"": [
                        { ""id"": 63, ""side"": ""ask"", ""good"": ""metals"", ""good_label"": ""metal concentrate"", ""available_qty"": 50, ""unit_price_minor"": 20000, ""price_text"": ""200.00cr"", ""vendor_name"": ""Freeport Exchange"", ""funded"": true },
                        { ""id"": 18, ""side"": ""bid"", ""good"": ""industrial_parts"", ""good_label"": ""yard fittings, crated"", ""available_qty"": 25, ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""vendor_name"": ""Belt Co-op"", ""funded"": true }
                    ],
                    ""market_bulletins"": {
                        ""published_ic_day"": 42,
                        ""published_ic_secs"": 3628800,
                        ""age_ic_hours"": 3,
                        ""cadence"": ""daily"",
                        ""by_good"": {
                            ""metals"": [
                                { ""venue"": ""stickney"", ""port_id"": ""stickney"", ""port_name"": ""Stickney Yards"", ""best_bid_minor"": 28000, ""best_bid_text"": ""280.00cr"", ""best_bid_qty"": 4000, ""best_ask_minor"": null, ""best_ask_qty"": 0, ""is_current_port"": false },
                                { ""venue"": ""ceres"", ""port_id"": ""ceres"", ""port_name"": ""Ceres Freeport"", ""best_bid_minor"": null, ""best_bid_qty"": 0, ""best_ask_minor"": 20000, ""best_ask_text"": ""200.00cr"", ""best_ask_qty"": 50, ""is_current_port"": true }
                            ]
                        }
                    },
                    ""ship"": {
                        ""hull_id"": ""#411"",
                        ""hull_name"": ""Salt Moth"",
                        ""docked"": true,
                        ""port"": ""ceres_port"",
                        ""stowage"": {
                            ""cargo_kg"": 2000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 4600, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 15000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 20, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""industrial_parts"", ""label"": ""yard fittings, crated"", ""category"": ""industrial_parts"", ""unit"": ""t"", ""stowage"": ""stow.bulk"", ""qty"": 2, ""movable_qty"": 2, ""unit_mass_kg"": 1000, ""unit_volume_l"": 2300, ""total_mass_kg"": 2000, ""total_volume_l"": 4600, ""avg_cost_minor"": 40000, ""avg_cost_text"": ""400.00cr"", ""total_cost_minor"": 80000, ""total_cost_text"": ""800.00cr"", ""cost_source"": ""purchased"" }
                            ],
                            ""supplies"": [
                                { ""good"": ""propellant"", ""label"": ""reaction mass"", ""category"": ""propellant"", ""unit"": ""t"", ""stowage"": ""stow.propellant"", ""qty"": 15, ""movable_qty"": 15, ""unit_mass_kg"": 1000, ""unit_volume_l"": 1000, ""total_mass_kg"": 15000, ""total_volume_l"": 15000, ""avg_cost_minor"": 4000, ""avg_cost_text"": ""40.00cr"", ""total_cost_minor"": 60000, ""total_cost_text"": ""600.00cr"", ""cost_source"": ""purchased"" }
                            ]
                        }
                    }
                }"));

                hud.OpenTradeAndSailingModal("FREEPORT EXCHANGE", openSailingTab: false);

                // Live right-pane Your Hold displays industrial_parts + propellant + provisions and offers inline SELL 1.
                Assert.AreEqual(3, hud.VisibleVendorHoldRowCount);
                StringAssert.Contains("industrial_parts=2", hud.VendorHoldSummarySnapshot);

                var holdContent = FindPath(rootGo.transform, "TacSimCanvas/GameplayHud/TradeAndSailingTerminal/ExchangeTabBody/ExchangeView/OldExchange/VendorHoldPane/VendorHoldViewport/VendorHoldContent");
                var partsHoldRow = holdContent.Find("VendorHold_industrial_parts");
                Assert.IsNotNull(partsHoldRow);
                var holdBtns = partsHoldRow.GetComponentsInChildren<Button>(true);
                Assert.GreaterOrEqual(holdBtns.Length, 2);
                holdBtns[0].onClick.Invoke();
                Assert.IsNotNull(soldRow);
                Assert.AreEqual(18UL, soldRow.ListingId);
                Assert.AreEqual(1, soldQty);
                Assert.IsFalse(soldAll);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
