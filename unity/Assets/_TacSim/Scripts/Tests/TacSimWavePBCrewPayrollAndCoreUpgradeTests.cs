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
    /// Wave PB: Crew Payroll & Passage Burn Economics + Governed Core Shop Upgrade & End-User Planner.
    /// </summary>
    public sealed class TacSimWavePBCrewPayrollAndCoreUpgradeTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 1500000,
                ""balance_text"": ""15,000.00cr"",
                ""listings"": [
                    { ""id"": 1701, ""side"": ""ask"", ""good"": ""provisions"", ""good_label"": ""Provisions"", ""available_qty"": 100, ""unit_price_minor"": 1000, ""price_text"": ""10.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""stores_days"": 18,
                        ""stores_limit_days"": 120
                    }
                }
            }"));
            return trade;
        }

        private static readonly string[] RosterEchoLines =
        {
            "Crew contract — NPC #301; employer #10; gunner on Phoenix.",
            "Wage: 200.00cr per IC day.",
            "Leila Mensah: fare reserved; ready to board. Passage to stickney aboard Phoenix; agreed fare 300.00cr."
        };

        private static readonly string[] CoreEchoLines =
        {
            "The Ceres Fitting Shop stands at Ceres Freeport.",
            "In your hands: Core #401, a governed Class I core.",
            "A governed Class II core: 18,000.00cr, made in 48 IC hours.",
            "The fitting shop pays 5,000.00cr for core #401 and takes its title.",
            "The Registry does not list you as a Class III end user. +enduser/apply registers you: 2,500.00cr, once."
        };

        [Test]
        public void BuildCrewPayrollBurnAdvisor_ComputesBurnCoverageGalleyRunwayAndTopUp()
        {
            var trade = BuildTradeFixture();
            TacSimEconomyParsers.ParseActiveCrewAndPassages(RosterEchoLines, out var crew, out var pax);
            var mockCircuit = new RoundTripCircuitRow { NetMinorPerIcDay = 35000L };

            var plan = TacSimEconomyParsers.BuildCrewPayrollBurnAdvisor(crew, pax, trade, new[] { mockCircuit });

            Assert.AreEqual(1, plan.CrewCount);
            Assert.AreEqual(1, plan.ActivePassengerCount);
            Assert.AreEqual(1, plan.ReadyToBoardPassengerCount);
            Assert.AreEqual(3, plan.TotalSoulsAboard);
            Assert.AreEqual(20000L, plan.DailyCrewWageMinor);
            Assert.AreEqual(3000L, plan.DailyProvisionsCostMinor);
            Assert.AreEqual(23000L, plan.DailyOperatingBurnMinor);
            Assert.AreEqual(30000L, plan.PendingPassengerFareMinor);
            Assert.AreEqual(6, plan.ProvisionsRunwayDays);
            Assert.AreEqual(24, plan.MissingProvisionsDays);
            Assert.AreEqual("+market/quote 1701=24", plan.TopUpProvisionsCommand);
            Assert.IsFalse(string.IsNullOrEmpty(plan.BoardNextPassengerCommand));
            Assert.AreEqual("profitable", plan.Status);
            Assert.AreEqual(15000L, plan.DailyNetCashflowMinor);
        }

        [Test]
        public void BuildCoreUpgradePlanner_ComputesTradeInNetOutlayAndEndUserGating()
        {
            var trade = BuildTradeFixture();
            var coreDesk = TacSimEconomyParsers.ParseCoreLines(CoreEchoLines);
            var plan = TacSimEconomyParsers.BuildCoreUpgradePlanner(coreDesk, trade, "#77");

            Assert.AreEqual(1, plan.CoresInHandCount);
            Assert.AreEqual(500000L, plan.BuyBackQuoteMinor);
            Assert.AreEqual("+core/sell #401=go", plan.BuyBackConfirmCommand);
            Assert.AreEqual("+core/fit #401=#77", plan.PreviewFitCommand);
            Assert.IsFalse(plan.EndUserRegistered);
            Assert.AreEqual("+enduser/apply", plan.ApplyEndUserCommand);

            var tier2 = plan.Tiers.Find(t => t.CoreClass == "II");
            Assert.IsNotNull(tier2);
            Assert.AreEqual(1800000L, tier2.QuotedPriceMinor);
            Assert.AreEqual(1300000L, tier2.NetOutlayAfterBuyBackMinor);
            Assert.IsTrue(tier2.AffordableNow);
            Assert.AreEqual("+core/buy II go", tier2.BuyConfirmCommand);

            var tier3 = plan.Tiers.Find(t => t.CoreClass == "III");
            Assert.IsNotNull(tier3);
            Assert.IsTrue(tier3.BlockedByEndUser);
            Assert.AreEqual(string.Empty, tier3.BuyConfirmCommand);
        }

        [Test]
        public void EconomyPanels_WavePBAdvisorEmitsPayrollAndCoreUpgradeActionsWithConfirmGuards()
        {
            var root = new GameObject("WavePBRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Jobs, RosterEchoLines);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, CoreEchoLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCrewPayrollBurn);
                Assert.AreEqual(3, panels.LatestCrewPayrollBurn.TotalSoulsAboard);
                Assert.IsNotNull(panels.LatestCoreUpgradePlanner);
                Assert.AreEqual(500000L, panels.LatestCoreUpgradePlanner.BuyBackQuoteMinor);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("payroll_refresh_crew", string.Empty));
                Assert.AreEqual("+sortie/contract", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("payroll_topup_stores", string.Empty));
                Assert.AreEqual("+market/quote 1701=24", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("core_apply_enduser", string.Empty));
                Assert.AreEqual("+enduser/apply", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("core_preview_fit", string.Empty));
                Assert.AreEqual("+core/fit #401=#77", emitted[emitted.Count - 1]);

                // 2-click confirmation guard on buying Class II core:
                int beforeBuy = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("core_tier_order", "II"));
                Assert.AreEqual(beforeBuy, emitted.Count, "First click on ORDER II must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("core_tier_order", "II"));
                Assert.AreEqual("+core/buy II go", emitted[emitted.Count - 1]);

                // 2-click confirmation guard on trade-in buy-back:
                int beforeTradeIn = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("core_confirm_tradein", string.Empty));
                Assert.AreEqual(beforeTradeIn, emitted.Count, "First click on TRADE IN must arm confirm only.");
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("core_confirm_tradein", string.Empty));
                Assert.AreEqual("+core/sell #401=go", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
