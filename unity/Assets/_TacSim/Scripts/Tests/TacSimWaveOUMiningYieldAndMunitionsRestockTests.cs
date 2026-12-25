using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave OU: Mining Haul & Deposit Yield Valuation Advisor + Bay Ordnance & Munitions Restock Planner.
    /// </summary>
    public sealed class TacSimWaveOUMiningYieldAndMunitionsRestockTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 2000000,
                ""balance_text"": ""20,000.00cr"",
                ""listings"": [
                    { ""id"": 1001, ""side"": ""ask"", ""good"": ""ammo_he_105"", ""good_label"": ""105 mm HE rounds"", ""available_qty"": 100, ""unit_price_minor"": 15000, ""price_text"": ""150.00cr"", ""vendor_name"": ""Ceres Armory"", ""funded"": true },
                    { ""id"": 1002, ""side"": ""ask"", ""good"": ""ammo_ball_762"", ""good_label"": ""7.62 mm ball, boxed"", ""available_qty"": 50, ""unit_price_minor"": 2500, ""price_text"": ""25.00cr"", ""vendor_name"": ""Ceres Armory"", ""funded"": true },
                    { ""id"": 1003, ""side"": ""ask"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 50, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1004, ""side"": ""ask"", ""good"": ""carbon_ore"", ""good_label"": ""Carbon Ore"", ""available_qty"": 50, ""unit_price_minor"": 5000, ""price_text"": ""50.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1005, ""side"": ""ask"", ""good"": ""volatiles"", ""good_label"": ""Water Ice"", ""available_qty"": 50, ""unit_price_minor"": 10000, ""price_text"": ""100.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 1010, ""side"": ""bid"", ""good"": ""metal_ore"", ""good_label"": ""Metal Ore"", ""available_qty"": 200, ""unit_price_minor"": 7000, ""price_text"": ""70.00cr"", ""vendor_name"": ""Ceres Foundry"", ""funded"": true },
                    { ""id"": 1011, ""side"": ""bid"", ""good"": ""metals"", ""good_label"": ""Refined Metals"", ""available_qty"": 200, ""unit_price_minor"": 22000, ""price_text"": ""220.00cr"", ""vendor_name"": ""Ceres Foundry"", ""funded"": true },
                    { ""id"": 1012, ""side"": ""bid"", ""good"": ""strategic_ore"", ""good_label"": ""Strategic Ore"", ""available_qty"": 100, ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#88"",
                    ""hull_name"": ""Vanguard"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 20000,
                        ""cargo_limit_kg"": 100000,
                        ""volume_l"": 10000,
                        ""volume_limit_l"": 120000,
                        ""items"": [
                            { ""good"": ""metal_ore"", ""label"": ""Metal Ore"", ""qty"": 20, ""unit"": ""t"", ""mass_kg"": 20000 },
                            { ""good"": ""ammo_he_105"", ""label"": ""105 mm HE rounds"", ""qty"": 10, ""unit"": ""round"", ""mass_kg"": 210 },
                            { ""good"": ""ammo_ball_762"", ""label"": ""7.62 mm ball, boxed"", ""qty"": 5, ""unit"": ""box"", ""mass_kg"": 15 }
                        ]
                    }
                }
            }"));

            return trade;
        }

        private static JsonNode[] Claims => new[] { ClaimsFeed.Own("kerwan", "Kerwan Floor", "A", 20, 20), ClaimsFeed.Own("kerwan", "Kerwan Floor", "B", 5, 20) };

        private static JsonNode ShortBay => TacSimBayRows.Row(string.Empty,
            TacSimBayRows.Job("rearm:cannon_105", 6, @"""job"":{""kind"":""rearm"",""good"":""ammo_he_105"",""rounds"":25,""units"":25}"),
            TacSimBayRows.Job("rearm:coax_mg", 100, @"""job"":{""kind"":""rearm"",""good"":""ammo_ball_762"",""rounds"":750,""units"":8}"));

        [Test]
        public void Parsers_ComputeMiningYieldRankingsClaimUrgencyAndMunitionsRestockPlans()
        {
            Assert.AreEqual(4, TacSimEconomyParsers.ShippedMiningOres.Length);
            // CL.13b: every good that loads a magazine is in the rearm plans.
            CollectionAssert.AreEquivalent(
                TacSimReference.At("goods").AsObject().Where(good => !good.Value["rounds_per_unit"].IsNull).Select(good => good.Key),
                TacSimEconomyParsers.ShippedMunitions.Select(munition => munition.GoodId));
            for (int i = 0; i < TacSimEconomyParsers.ShippedMunitions.Length; i++)
            {
                var m = TacSimEconomyParsers.ShippedMunitions[i];
                bool found = false;
                for (int w = 0; w < TacSimEconomyParsers.WorksCatalog.Length; w++)
                {
                    if (TacSimEconomyParsers.WorksCatalog[w].Id == m.WorksRecipeId) { found = true; break; }
                }
                Assert.IsTrue(found, $"Munition {m.GoodId} WorksRecipeId {m.WorksRecipeId} must exist in WorksCatalog");
            }

            var trade = BuildTradeFixture().Charted();
            var claims = ClaimsFeed.Facts(Claims);
            var bay = TacSimBayDesk.FactsOf(ShortBay);

            var mining = TacSimEconomyParsers.BuildMiningYieldAdvisor(trade, claims);
            Assert.AreEqual(4, mining.Ores.Count);
            Assert.AreEqual("strategic_ore", mining.BestOreGood);
            Assert.AreEqual(6000000L, mining.BestFullHoldRevenueMinor);
            var metalOre = mining.Ores.Find(x => x.OreGood == "metal_ore");
            Assert.IsNotNull(metalOre);
            Assert.AreEqual(880000L, metalOre.FullHoldRefinedValueMinor);
            Assert.AreEqual(20, metalOre.StowedTonnes);
            Assert.AreEqual("+works/quote metals 2", metalOre.WorksQuoteCommand);
            Assert.AreEqual(2, mining.ClaimsUrgency.TotalClaims);
            Assert.AreEqual(1, mining.ClaimsUrgency.RenewalReadyCount);
            Assert.AreEqual(15, mining.ClaimsUrgency.WorkFloorRemainingTonnes);
            Assert.AreEqual(("A", "+ship/plan kerwan"), (mining.ClaimsUrgency.TopClaim.Block, mining.ClaimsUrgency.TopClaimPlotCommand));

            var mun = TacSimEconomyParsers.BuildMunitionsRestockPlan(trade, bay);

            var he105 = mun.Rows.Find(x => x.GoodId == "ammo_he_105");
            Assert.IsNotNull(he105);
            Assert.AreEqual(25, he105.MissingRoundsInBay);
            Assert.AreEqual(25, he105.UnitsNeededForBay);
            Assert.AreEqual(10, he105.StowedUnits);
            Assert.AreEqual(15, he105.ShortfallUnits);
            Assert.AreEqual("ask_fee", he105.Verdict);
            Assert.AreEqual("+market/quote 1001=15", he105.MarketQuoteCommand);
            Assert.AreEqual("+works/quote he_105", he105.WorksQuoteCommand);

            var ball762 = mun.Rows.Find(x => x.GoodId == "ammo_ball_762");
            Assert.IsNotNull(ball762);
            Assert.AreEqual(750, ball762.MissingRoundsInBay);
            Assert.AreEqual(8, ball762.UnitsNeededForBay);
            Assert.AreEqual(3, ball762.ShortfallUnits);
            Assert.AreEqual("+market/quote 1002=3", ball762.MarketQuoteCommand);
        }

        [Test]
        public void EconomyPanels_DispatchesMiningClaimAndMunitionsRestockActions()
        {
            var root = new GameObject("WaveOURoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.EconomyPanels.OpenedInPlaceOf += emitted.Add;
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);
                BookFeed.Give(panels, TradeTerminalTab.Industry, ("bay", BookFeed.List(ShortBay)), ("claims", ClaimsFeed.With(Claims)));
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMiningYieldAdvisor);
                Assert.IsNotNull(panels.LatestMunitionsRestock);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mining_claims_refresh", string.Empty));
                Assert.AreEqual("+claim", emitted[emitted.Count - 1]);
                Assert.IsTrue(hud.GroundChart.IsOpen && hud.GroundChart.IsClaimsPaneOpen, "the claims have their desk in the ground chart");

                const string renew = "+claim/renew kerwan_port A go";
                int before = emitted.Count;
                panels.BayActForTests(renew).onClick.Invoke();
                Assert.AreEqual(before, emitted.Count);
                StringAssert.Contains("Confirm: Renew block A at Kerwan Floor for one more term, for 2000.00cr", panels.BayDeskTextForTests);
                panels.BayActForTests(renew).onClick.Invoke();
                Assert.AreEqual(renew, emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mining_ore_smelt", "metal_ore"));
                Assert.AreEqual("+works/quote metals 2", emitted[emitted.Count - 1]);

                int sent = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("munitions_bay", string.Empty));
                Assert.AreEqual(sent, emitted.Count, "it shows the bay desk");

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("munitions_buy", "ammo_he_105"));
                Assert.AreEqual("+market/quote 1001=15", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("munitions_craft", "ammo_he_105"));
                Assert.AreEqual("+works/quote he_105", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
