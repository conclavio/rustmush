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

        private static JsonNode Crew()
        {
            var hire = RecordedPortServer.Sample("port_jobs_crew.json")["crew"].Clone();
            hire["rows"][0]["daily_wage_minor"] = JsonNode.FromLong(20_000);
            return hire;
        }

        private static JsonNode Passengers()
        {
            var booked = RecordedPortServer.Sample("port_fleet.json")["passengers"].Clone();
            var row = booked["rows"][0];
            row["phase"] = JsonNode.FromString("booked");
            row["can_board"] = JsonNode.FromBool(true);
            row["fare_minor"] = JsonNode.FromLong(30_000);
            return booked;
        }

        [Test]
        public void BuildCrewPayrollBurnAdvisor_ComputesBurnCoverageGalleyRunwayAndTopUp()
        {
            var trade = BuildTradeFixture();

            var plan = TacSimEconomyParsers.BuildCrewPayrollBurnAdvisor(TacSimJobsDesk.FactsOfRoster(Crew(), Passengers()), trade);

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
            Assert.AreEqual("+passage/board #801", plan.InviteNextPassenger.Command);
            Assert.IsNull(TacSimEconomyParsers.BuildCrewPayrollBurnAdvisor(TacSimJobsDesk.FactsOfRoster(null, Passengers()), trade), "a crew that was not read is not no crew");
            var unread = JsonNode.Parse(@"{""rows"":[],""total"":null,""record_unreadable"":true}");
            Assert.IsNull(TacSimJobsDesk.FactsOfRoster(unread, Passengers()), "a hire whose record cannot be read is left out of the list");
            Assert.IsNull(TacSimJobsDesk.FactsOfRoster(Crew(), unread), "and so is a booking");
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
                panels.SetProfitAdvisorOpen(true);
                Assert.IsNull(panels.LatestCrewPayrollBurn);
                BookFeed.Give(panels, TradeTerminalTab.Industry, ("crew", Crew()), ("passengers", Passengers()));
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCrewPayrollBurn);
                Assert.AreEqual(3, panels.LatestCrewPayrollBurn.TotalSoulsAboard);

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
