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
    /// Wave OX: Voyage Pre-Flight Fuel/Provisions Readiness Checklist & Debt Solvency Paydown Planner.
    /// </summary>
    public sealed class TacSimWaveOXVoyagePreflightAndDebtSolvencyTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture(long tankKg = 10000L, int storesDays = 20)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 250000,
                ""balance_text"": ""2,500.00cr"",
                ""listings"": [
                    {{ ""id"": 1301, ""side"": ""ask"", ""good"": ""propellant"", ""good_label"": ""Reaction Mass"", ""available_qty"": 100, ""unit_price_minor"": 4000, ""price_text"": ""40.00cr"", ""vendor_name"": ""Ceres Depot"", ""funded"": true }},
                    {{ ""id"": 1302, ""side"": ""ask"", ""good"": ""provisions"", ""good_label"": ""Crew Provisions"", ""available_qty"": 200, ""unit_price_minor"": 1000, ""price_text"": ""10.00cr"", ""vendor_name"": ""Ceres Depot"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {{
                        ""cargo_kg"": 0,
                        ""cargo_limit_kg"": 100000,
                        ""tank_kg"": {tankKg},
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": {storesDays},
                        ""stores_limit_days"": 120,
                        ""items"": []
                    }}
                }},
                ""locker"": {{
                    ""open"": true,
                    ""venue"": ""ceres"",
                    ""arrears_minor"": 10000,
                    ""arrears_text"": ""100.00cr"",
                    ""items"": []
                }}
            }}"));
            return trade;
        }

        private static readonly string[] DamagedBayLines =
        {
            "Phoenix (#77) stands in a workshop.",
            "Condition: damaged.",
            "hull  damaged  300/400",
            "      cannon_105  intact  10/40 rounds",
            "armor hull  400.00cr  2h00"
        };

        private static readonly string[] DebtEchoLines =
        {
            "#19 1,000.00cr to Ceres Port (due) — +debts/pay 19",
            "#42 3,000.00cr to Co-op Trust (delinquent) — +debts/pay 42"
        };

        [Test]
        public void Parsers_ComputeVoyagePreflightReadinessAndDelinquentFirstDebtSolvency()
        {
            var trade = BuildTradeFixture(10000L, 20);
            var bay = TacSimEconomyParsers.ParseBayLines(DamagedBayLines);

            var preflight = TacSimEconomyParsers.BuildVoyagePreflightChecklist(trade, "stickney", bay, 2, true, "#77");
            Assert.AreEqual("needs_supplies", preflight.Status);
            Assert.AreEqual(14, preflight.MissingPropellantTonnes);
            Assert.AreEqual(28, preflight.MissingProvisionsDays);
            Assert.AreEqual(84000L, preflight.TotalTopUpCostMinor);
            Assert.IsTrue(preflight.Affordable);
            Assert.AreEqual("+market/quote 1301=14", preflight.PropellantQuoteCommand);
            Assert.AreEqual("+market/quote 1302=28", preflight.ProvisionsQuoteCommand);
            Assert.IsTrue(preflight.HullDamaged);
            Assert.IsTrue(preflight.OrdnanceShort);
            Assert.AreEqual("+bay #77", preflight.InspectBayCommand);
            Assert.AreEqual("+bay/order #77=rearm", preflight.RearmBayCommand);
            Assert.AreEqual("+ship/plan stickney", preflight.PlotRouteCommand);

            var fueledTrade = BuildTradeFixture(40000L, 60);
            var fueled = TacSimEconomyParsers.BuildVoyagePreflightChecklist(fueledTrade, "stickney", bay, 2, true, "#77");
            Assert.AreEqual("needs_repair", fueled.Status);

            var debts = TacSimEconomyParsers.ParseDebtLines(DebtEchoLines, out _);
            var mockCircuits = new List<RoundTripCircuitRow>
            {
                new RoundTripCircuitRow { Id = "ceres_stickney", RoundTripIcDays = 24, NetTakeHomeMinor = 80000L }
            };
            var solvency = TacSimEconomyParsers.BuildDebtSolvencyPlan(debts, trade, mockCircuits);
            Assert.AreEqual("delinquent_urgent", solvency.Status);
            Assert.AreEqual(1, solvency.DelinquentCount);
            Assert.AreEqual(410000L, solvency.TotalObligationsMinor);
            Assert.AreEqual(160000L, solvency.ShortfallToDebtFreeMinor);
            Assert.IsNotNull(solvency.PriorityDebt);
            Assert.AreEqual("42", solvency.PriorityDebt.Id);
            Assert.AreEqual("+debts/pay 42", solvency.PriorityDebt.PayCommand);
            Assert.AreEqual(2, solvency.TripsToDebtFree);
            Assert.AreEqual(48, solvency.EstIcDaysToDebtFree);
        }

        [Test]
        public void EconomyPanels_DispatchesPreflightTopUpsBayChecksAndConfirmedPriorityDebtPay()
        {
            var root = new GameObject("WaveOXRoot");
            try
            {
                var trade = BuildTradeFixture(10000L, 20);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.History, DebtEchoLines);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, DamagedBayLines);
                panels.SetProfitAdvisorOpen(true);
                panels.SetCircuitCrewCountForTests(2);
                panels.SetPreflightTargetForTests("stickney", true);

                Assert.IsNotNull(panels.LatestVoyagePreflight);
                Assert.IsNotNull(panels.LatestDebtSolvency);
                Assert.AreEqual("42", panels.LatestDebtSolvency.PriorityDebt.Id);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("preflight_fuel", string.Empty));
                Assert.AreEqual("+market/quote 1301=14", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("preflight_stores", string.Empty));
                Assert.AreEqual("+market/quote 1302=28", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("preflight_bay", string.Empty));
                Assert.AreEqual("+bay #77", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("preflight_rearm", string.Empty));
                Assert.AreEqual("+bay/order #77=rearm", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("preflight_plot", string.Empty));
                Assert.AreEqual("+ship/plan stickney", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("solvency_refresh", string.Empty));
                Assert.AreEqual("+debts", emitted[emitted.Count - 1]);

                int beforePay = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("solvency_pay_priority", string.Empty));
                Assert.AreEqual(beforePay, emitted.Count);
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("solvency_pay_priority", string.Empty));
                Assert.AreEqual("+debts/pay 42", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
