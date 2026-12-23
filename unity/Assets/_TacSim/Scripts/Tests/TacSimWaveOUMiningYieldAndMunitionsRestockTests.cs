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

            trade.MiningClaimLines.Add("Your claims (2 of 4):");
            trade.MiningClaimLines.Add("kerwan block A: term to day 90; worked 20 of 20 t.");
            trade.MiningClaimLines.Add("kerwan block B: term to day 95; worked 5 of 20 t.");
            return trade;
        }

        private static readonly string[] IndustryEchoLines =
        {
            "deposit#0123456789abcdef - metal_ore at #42",
            "deposit#0123456789abcdef: grade band rich | reserve band deep",
            "Vanguard (#88) stands in a workshop.",
            "Condition: operational.",
            "hull  intact  400/400",
            "      cannon_105  intact  15/40 rounds",
            "      coax_mg  intact  1250/2000 rounds",
            "rearm cannon_105 (25 rounds, 25 ammo_he_105)  6.25cr  0h30"
        };

        [Test]
        public void Parsers_ComputeMiningYieldRankingsClaimUrgencyAndMunitionsRestockPlans()
        {
            Assert.AreEqual(4, TacSimEconomyParsers.ShippedMiningOres.Length);
            Assert.AreEqual(7, TacSimEconomyParsers.ShippedMunitions.Length);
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

            var trade = BuildTradeFixture();
            var extDesk = TacSimEconomyParsers.ParseExtractionDeskLines(IndustryEchoLines);
            var claims = TacSimClaimsParsers.ParseClaimsAndRegistryLines(trade.MiningClaimLines);
            var bay = TacSimEconomyParsers.ParseBayLines(IndustryEchoLines);

            var mining = TacSimEconomyParsers.BuildMiningYieldAdvisor(trade, extDesk, claims);
            Assert.AreEqual(4, mining.Ores.Count);
            Assert.AreEqual("strategic_ore", mining.BestOreGood);
            Assert.AreEqual(6000000L, mining.BestFullHoldRevenueMinor);
            var metalOre = mining.Ores.Find(x => x.OreGood == "metal_ore");
            Assert.IsNotNull(metalOre);
            Assert.AreEqual(880000L, metalOre.FullHoldRefinedValueMinor);
            Assert.AreEqual(20, metalOre.StowedTonnes);
            Assert.AreEqual(1, metalOre.MatchingDepositCount);
            Assert.AreEqual("rich", metalOre.TopDepositGradeBand);
            Assert.AreEqual("@survey deposit#0123456789abcdef", metalOre.SurveyCommand);
            Assert.AreEqual("@extract/cycle deposit#0123456789abcdef", metalOre.CycleCommand);
            Assert.AreEqual("+works/quote metals 2", metalOre.WorksQuoteCommand);
            Assert.AreEqual(2, mining.ClaimsUrgency.TotalClaims);
            Assert.AreEqual(1, mining.ClaimsUrgency.RenewalReadyCount);
            Assert.AreEqual(15, mining.ClaimsUrgency.WorkFloorRemainingTonnes);
            Assert.AreEqual("+claim/list", mining.RefreshClaimsCommand);

            var mun = TacSimEconomyParsers.BuildMunitionsRestockPlan(trade, bay, "#88");
            Assert.IsTrue(mun.HasAnyBayAmmoShortage);
            Assert.AreEqual("+bay/order #88=rearm", mun.BayRearmCommand);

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
        public void EconomyPanels_DispatchesMiningDepositClaimAndMunitionsRestockActions()
        {
            var root = new GameObject("WaveOURoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, IndustryEchoLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMiningYieldAdvisor);
                Assert.IsNotNull(panels.LatestMunitionsRestock);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mining_claims_refresh", string.Empty));
                Assert.AreEqual("+claim/list", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mining_claim_renew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mining_claim_renew", string.Empty));
                Assert.IsTrue(emitted[emitted.Count - 1].Contains("kerwan"));

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mining_ore_survey", "metal_ore"));
                Assert.AreEqual("@survey deposit#0123456789abcdef", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mining_ore_cycle", "metal_ore"));
                Assert.AreEqual("@extract/cycle deposit#0123456789abcdef", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mining_ore_smelt", "metal_ore"));
                Assert.AreEqual("+works/quote metals 2", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("munitions_rearm", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("munitions_rearm", string.Empty));
                Assert.AreEqual("+bay/order #88=rearm", emitted[emitted.Count - 1]);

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
