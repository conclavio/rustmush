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
    /// Wave PM: 16-Part Refit Module Craft-vs-Buy Advisor & Multi-Port Fuel Bunkering Economics.
    /// </summary>
    public sealed class TacSimWavePMModuleCraftAndFuelBunkeringTests
    {
        private static TacSimTradeAndShipState BuildWavePMTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""stickney"",
                ""port_name"": ""Stickney"",
                ""credits_minor"": 1000000,
                ""balance_text"": ""10,000.00cr"",
                ""listings"": [
                    { ""id"": 1, ""side"": ""ask"", ""good"": ""propellant"", ""available_qty"": 100, ""unit_price_minor"": 6000, ""price_text"": ""60.00cr"", ""funded"": true },
                    { ""id"": 2, ""side"": ""ask"", ""good"": ""provisions"", ""available_qty"": 200, ""unit_price_minor"": 1200, ""price_text"": ""12.00cr"", ""funded"": true },
                    { ""id"": 3, ""side"": ""ask"", ""good"": ""industrial_parts"", ""available_qty"": 20, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true },
                    { ""id"": 4, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 20, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }
                ],
                ""market_bulletins"": {
                    ""published_ic_day"": 14,
                    ""cadence"": ""daily"",
                    ""by_good"": {
                        ""propellant"": [
                            { ""port_id"": ""ceres"", ""port_name"": ""Ceres"", ""best_ask_minor"": 4000, ""best_ask_qty"": 500, ""best_bid_minor"": 3600, ""best_bid_qty"": 200, ""is_current_port"": false },
                            { ""port_id"": ""stickney"", ""port_name"": ""Stickney"", ""best_ask_minor"": 6000, ""best_ask_qty"": 100, ""best_bid_minor"": 5000, ""best_bid_qty"": 100, ""is_current_port"": true }
                        ]
                    }
                },
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""stickney"",
                    ""stowage"": {
                        ""cargo_kg"": 10000,
                        ""cargo_limit_kg"": 60000,
                        ""cargo_l"": 13000,
                        ""cargo_limit_l"": 80000,
                        ""tank_kg"": 20000,
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": 60,
                        ""stores_limit_days"": 120,
                        ""items"": [
                            { ""good"": ""industrial_parts"", ""label"": ""Parts"", ""qty"": 5, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""unit_volume_l"": 2300 },
                            { ""good"": ""structural_alloys"", ""label"": ""Alloys"", ""qty"": 5, ""unit"": ""t"", ""unit_mass_kg"": 1000, ""unit_volume_l"": 300 }
                        ]
                    }
                }
            }"));
            trade.PickTrip("ceres");
            return trade.Charted();
        }

        [Test]
        public void BuildModuleCraftVsBuyAdvisor_RanksSixteenPartRecipesAtDockmasterBuybackFloor()
        {
            var trade = BuildWavePMTradeFixture();
            var mods = TacSimEconomyParsers.BuildModuleCraftVsBuyAdvisor(trade);

            Assert.AreEqual(16, mods.Rows.Count);
            Assert.AreEqual("inputs_ready", mods.Status);
            Assert.IsNotNull(mods.TopCraftableNow);
            Assert.AreEqual("mount_mg", mods.TopCraftableNow.RecipeId);
            Assert.AreEqual(5, mods.TopCraftableNow.StowedCraftableBatches);
            Assert.AreEqual("+works/quote mount_mg 1", mods.TopCraftableNow.QuoteCommand);
        }

        [Test]
        public void BuildFuelBunkeringAdvisor_FlagsHighLocalMarkupAndRecommendsTransitMinimum()
        {
            var trade = BuildWavePMTradeFixture();
            PassageFeed.Need("ceres", 51, 1);
            PassageFeed.NeedOnceFilled("ceres", 55);
            var fuel = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(trade);

            Assert.AreEqual(60, fuel.FuelMissingT);
            Assert.AreEqual(60, fuel.StoresMissingDays);
            Assert.AreEqual(50, fuel.LocalFuelMarkupPct);
            Assert.AreEqual(120000L, fuel.FuelFillSavingsMinor);
            Assert.AreEqual("buy_minimum_only", fuel.Verdict);
            Assert.AreEqual("+market/buy propellant 35", fuel.BuyFuelCommand);
            StringAssert.Contains("For Ceres Freeport she is 35t short: buy that here.", fuel.AdvisoryNote);
            Assert.AreEqual("+market/buy provisions 60", fuel.BuyStoresCommand);
            Assert.AreEqual("+ship/plan ceres", fuel.PlanCheapestFuelPortCommand);
        }

        /// <summary>The card said "20t transit minimum" with 6 t in the tank, when the voyage home took 64.</summary>
        [Test]
        public void TheFuelCardNamesNoLeastAmountWithoutTheVoyage()
        {
            var trade = BuildWavePMTradeFixture();
            PassageFeed.Refuse("ceres", "The sky is dark.");
            var unread = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(trade);
            Assert.AreEqual(("buy_minimum_only", "Markup +50%", string.Empty), (unread.Verdict, unread.VerdictLabel, unread.BuyFuelCommand));
            StringAssert.Contains("the sailing plan says how much", unread.AdvisoryNote);

            PassageFeed.Reset();
            PassageFeed.Need("ceres", 15, 1);
            var enough = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(BuildWavePMTradeFixture());
            Assert.AreEqual(("buy_minimum_only", string.Empty), (enough.Verdict, enough.BuyFuelCommand));
            StringAssert.Contains("For Ceres Freeport she has enough.", enough.AdvisoryNote);

            var noTrip = BuildWavePMTradeFixture();
            noTrip.PickTrip(null);
            StringAssert.Contains("the sailing plan says how much", TacSimEconomyParsers.BuildFuelBunkeringAdvisor(noTrip).AdvisoryNote, "nobody picked a port");
        }

        [Test]
        public void EconomyPanels_WavePMModuleCraftAndFuelBunkeringButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePMRoot");
            try
            {
                var trade = BuildWavePMTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.EconomyPanels.OpenedInPlaceOf += emitted.Add;
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                PassageFeed.Need("ceres", 38, 1);
                PassageFeed.NeedOnceFilled("ceres", 40);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestModuleCraftVsBuy);
                Assert.AreEqual("inputs_ready", panels.LatestModuleCraftVsBuy.Status);
                Assert.IsNotNull(panels.LatestFuelBunkering);
                Assert.AreEqual("buy_minimum_only", panels.LatestFuelBunkering.Verdict);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mod_craft_quote", string.Empty));
                Assert.AreEqual("+works/quote mount_mg 1", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fuel_bunker_fuel", string.Empty));
                Assert.AreEqual("+market/buy propellant 20", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fuel_bunker_stores", string.Empty));
                Assert.AreEqual("+market/buy provisions 60", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fuel_bunker_plan", string.Empty));
                Assert.AreEqual("+ship/plan ceres", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
