using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PX: Ground Combat Vehicle Munitions Refit Cost Estimator + Co-op Charter Dormancy & Release Forfeit Guard.
    /// </summary>
    public sealed class TacSimWavePXGroundMunitionsAndCoopDormancyTests
    {
        private static TacSimTradeAndShipState BuildWavePXTradeFixture(
            string venue = "ceres",
            long propKg = 50000L,
            int storesDays = 30,
            bool withCargo = false)
        {
            string itemsJson = withCargo
                ? @"[ { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 10, ""unit"": ""t"" } ]"
                : "[]";
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 20, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""ask"", ""good"": ""carbon_ore"", ""available_qty"": 20, ""unit_price_minor"": 5000, ""price_text"": ""50.00cr"", ""funded"": true }},
                    {{ ""id"": 3, ""side"": ""ask"", ""good"": ""volatiles"", ""available_qty"": 20, ""unit_price_minor"": 10000, ""price_text"": ""100.00cr"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}"",
                    ""stowage"": {{
                        ""cargo_kg"": {(withCargo ? 10000 : 0)},
                        ""cargo_limit_kg"": 100000,
                        ""cargo_l"": {(withCargo ? 4000 : 0)},
                        ""cargo_limit_l"": 120000,
                        ""tank_kg"": {propKg},
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": {storesDays},
                        ""stores_limit_days"": 120,
                        ""items"": {itemsJson}
                    }}
                }}
            }}"));
            return trade;
        }

        [Test]
        public void GroundMunitionsRefitAdvisor_ComputesMarketVsWorksBatchSavingsAcrossAllFourChassis()
        {
            var plan = TacSimEconomyParsers.BuildGroundMunitionsRefitAdvisor(BuildWavePXTradeFixture("stickney"));
            Assert.AreEqual(55000L, plan.WorksBatchBomMinor); // 40k + 5k + 10k
            Assert.AreEqual(4, plan.AmmoRows.Count);
            Assert.AreEqual(4, plan.ChassisRows.Count);
            Assert.AreEqual(338000L, plan.ScoutFullLoadMarketMinor); // 240*12 + 20*25 = 3,380cr
            Assert.AreEqual(650000L, plan.LineTankFullLoadMarketMinor); // 40*150 + 20*25 = 6,500cr
            Assert.AreEqual(1550000L, plan.HeavyTankFullLoadMarketMinor); // 6,000 + 500 + 9,000 = 15,500cr
            Assert.IsNotNull(plan.BestCraftAmmo);
            Assert.AreEqual(545000L, plan.BestCraftAmmo.BatchSavingsMinor); // 600k - 55k
            Assert.AreEqual("works_craft_saves", plan.Status);
            Assert.AreEqual($"+works/quote {plan.BestCraftAmmo.WorksRecipeId}", plan.QuoteWorksCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void CoopDormancyAndReleaseGuard_AuditsReturnGatesAndFuelForfeitRisk()
        {
            var activeCoop = TacSimEconomyParsers.ParseCoopStatementLines(new[]
            {
                "Statement: the Salt Moth (FPC-D-01-01), First Captain program.",
                "Charter: in force.",
                "Terms: stake 25,000.00cr; 250‰ of trading margin; buyout 90,000.00cr."
            });

            var highForfeit = TacSimEconomyParsers.BuildCoopDormancyAndReleaseGuard(
                BuildWavePXTradeFixture("ceres", 50000L, 30, withCargo: false),
                activeCoop,
                null);
            Assert.AreEqual(7, highForfeit.DormancyRealDays);
            Assert.AreEqual(168, highForfeit.DormancyIcDays);
            Assert.AreEqual(0, highForfeit.BlockerCount);
            Assert.AreEqual(230000L, highForfeit.ForfeitValueMinor); // 50*4,000 + 30*1,000
            Assert.AreEqual("high_forfeit_exposure", highForfeit.Status);
            Assert.AreEqual("+coop", highForfeit.CheckCoopCommand);
            Assert.AreEqual("+ship/orders", highForfeit.CheckOrdersCommand);
            Assert.AreEqual(string.Empty, highForfeit.PlanCeresCommand);

            var blockedAway = TacSimEconomyParsers.BuildCoopDormancyAndReleaseGuard(
                BuildWavePXTradeFixture("stickney", 10000L, 5, withCargo: true),
                activeCoop,
                null);
            Assert.AreEqual("release_blocked", blockedAway.Status);
            Assert.AreEqual(2, blockedAway.BlockerCount);
            Assert.AreEqual("+ship/plan ceres", blockedAway.PlanCeresCommand);

            var graduatedCoop = TacSimEconomyParsers.ParseCoopStatementLines(new[]
            {
                "Statement: the Salt Moth (FPC-D-01-01), First Captain program.",
                "Charter: bought out — the hull is yours."
            });
            var owned = TacSimEconomyParsers.BuildCoopDormancyAndReleaseGuard(
                BuildWavePXTradeFixture("stickney"),
                graduatedCoop,
                null);
            Assert.AreEqual("graduated_or_owned", owned.Status);
        }

        [Test]
        public void EconomyPanels_WiresWavePXButtonsAndResetsState()
        {
            var root = new GameObject("WavePXRoot");
            try
            {
                var trade = BuildWavePXTradeFixture("stickney", 10000L, 5, withCargo: true);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestGroundMunitionsRefit);
                Assert.AreEqual("works_craft_saves", panels.LatestGroundMunitionsRefit.Status);
                Assert.IsNotNull(panels.LatestCoopDormancyGuard);
                Assert.AreEqual("release_blocked", panels.LatestCoopDormancyGuard.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ground_ammo_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ground_ammo_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ground_ammo_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_dorm_desk", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_dorm_orders", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_dorm_plan", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        panels.LatestGroundMunitionsRefit.QuoteWorksCommand,
                        "+market",
                        "+bay ship",
                        "+coop",
                        "+ship/orders",
                        "+ship/plan ceres"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestGroundMunitionsRefit);
                Assert.IsNull(panels.LatestCoopDormancyGuard);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
