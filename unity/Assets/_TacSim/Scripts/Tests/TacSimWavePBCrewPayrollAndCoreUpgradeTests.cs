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
    /// Wave PB: Crew Payroll & Passage Burn Economics.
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

        [Test]
        public void BuildCrewPayrollBurnAdvisor_ComputesBurnCoverageGalleyRunwayAndTopUp()
        {
            var trade = BuildTradeFixture();
            TacSimEconomyParsers.ParseActiveCrewAndPassages(RosterEchoLines, out var crew, out var pax);

            var plan = TacSimEconomyParsers.BuildCrewPayrollBurnAdvisor(crew, pax, trade);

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
            Assert.AreEqual("active", plan.Status);
        }

        [Test]
        public void EconomyPanels_WavePBAdvisorEmitsPayrollActions()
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
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCrewPayrollBurn);
                Assert.AreEqual(3, panels.LatestCrewPayrollBurn.TotalSoulsAboard);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("payroll_refresh_crew", string.Empty));
                Assert.AreEqual("+sortie/contract", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("payroll_topup_stores", string.Empty));
                Assert.AreEqual("+market/quote 1701=24", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
