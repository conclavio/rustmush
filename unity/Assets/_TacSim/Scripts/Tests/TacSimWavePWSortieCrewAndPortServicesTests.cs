using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PW: Surface Sortie Crew & Tender Support Roster + Port Release Fee, Locker Arrears & Workshop Tariff Advisor.
    /// </summary>
    public sealed class TacSimWavePWSortieCrewAndPortServicesTests
    {
        private static TacSimTradeAndShipState BuildWavePWTradeFixture(
            string venue = "ceres",
            long creditsMinor = 1000000L,
            bool lockerOpen = true,
            long lockerMassKg = 3500L,
            long lockerRateMinor = 400L,
            long lockerArrearsMinor = 0L)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": {creditsMinor},
                ""balance_text"": ""{creditsMinor / 100}.00cr"",
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }},
                ""locker"": {{
                    ""open"": {(lockerOpen ? "true" : "false")},
                    ""mass_kg"": {lockerMassKg},
                    ""rate_minor"": {lockerRateMinor},
                    ""arrears_minor"": {lockerArrearsMinor}
                }}
            }}"));
            return trade.Charted();
        }

        [Test]
        public void SortieCrewAndSupportAdvisor_ModelsCeresCrewRosterAndOccatorTenderLeases()
        {
            var plan = TacSimEconomyParsers.BuildSortieCrewAndSupportAdvisor(BuildWavePWTradeFixture("ceres", 1000000L));
            Assert.IsTrue(plan.IsAtCeres);
            Assert.AreEqual(3, plan.CrewRows.Count);
            Assert.AreEqual(2, plan.MiningCrewCount);
            Assert.AreEqual(1, plan.CombatCrewCount);
            Assert.AreEqual(4, plan.FleetRows.Count);
            Assert.AreEqual(2, plan.AffordableFleetCount); // Prospector 6,400cr + Tender 8,800cr
            Assert.IsTrue(plan.CanAffordTender);
            Assert.AreEqual(880000L, plan.TenderUpfrontMinor);
            Assert.AreEqual(15, plan.TenderServiceReachMeters);
            Assert.AreEqual("ceres_full_support_ready", plan.Status);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);

            var lowPlan = TacSimEconomyParsers.BuildSortieCrewAndSupportAdvisor(BuildWavePWTradeFixture("ceres", 300000L));
            Assert.AreEqual("ceres_crew_ready", lowPlan.Status);
            Assert.IsFalse(lowPlan.CanAffordTender);
        }

        [Test]
        public void PortServicesAndReleaseFeeAdvisor_CalculatesStickneyWorkshopSavingsAndArrears()
        {
            var bayReport = TacSimEconomyParsers.ParseBayLines(new[]
            {
                "Salt Moth (#12) stands in a workshop.",
                "mend reactor  1,200.00cr  6h00",
                "all  1,200.00cr  6h00"
            });

            var divert = TacSimEconomyParsers.BuildPortServicesAndReleaseFeeAdvisor(
                BuildWavePWTradeFixture("ceres", 500000L, true, 3500L, 400L, 0L),
                bayReport);
            Assert.AreEqual(150000L, divert.ReleaseFeeMinor);
            Assert.AreEqual(400L, divert.LockerDailyRentMinor);
            Assert.AreEqual(2800L, divert.LockerRent7dMinor);
            Assert.AreEqual(120000L, divert.LaborQuoteMinor);
            Assert.AreEqual(100000L, divert.StickneyLaborMinor);
            Assert.AreEqual(20000L, divert.StickneyLaborSavingsMinor);
            Assert.AreEqual("divert_stickney_saves", divert.Status);
            Assert.AreEqual("+bay ship", divert.CheckBayCommand);
            Assert.AreEqual("+locker", divert.CheckLockerCommand);
            Assert.AreEqual("+ship/plan stickney", divert.PlanWorkshopPortCommand);

            var arrearsPlan = TacSimEconomyParsers.BuildPortServicesAndReleaseFeeAdvisor(
                BuildWavePWTradeFixture("stickney", 500000L, true, 2000L, 200L, 1200L));
            Assert.AreEqual("arrears_or_reserve_short", arrearsPlan.Status);
            Assert.AreEqual(151200L, arrearsPlan.TotalCashReserveNeededMinor);
            Assert.AreEqual("+ship/plan ceres", arrearsPlan.PlanWorkshopPortCommand);

            var lunaPlan = TacSimEconomyParsers.BuildPortServicesAndReleaseFeeAdvisor(
                BuildWavePWTradeFixture("luna", 300000L, false, 0L, 0L, 0L));
            Assert.AreEqual("no_local_workshop", lunaPlan.Status);
            Assert.AreEqual(0, lunaPlan.LocalWorkshopBerths);
            Assert.IsEmpty(lunaPlan.PlanWorkshopPortCommand, "Luna clears no ship for a port with a workshop at a known rate.");
        }

        [Test]
        public void EconomyPanels_WiresWavePWButtonsAndResetsState()
        {
            var root = new GameObject("WavePWRoot");
            try
            {
                var trade = BuildWavePWTradeFixture("ceres", 1000000L, true, 3500L, 400L, 0L);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Salt Moth (#12) stands in a workshop.",
                    "mend reactor  1,200.00cr  6h00",
                    "all  1,200.00cr  6h00"
                });

                Assert.IsNotNull(panels.LatestSortieCrewSupport);
                Assert.AreEqual("ceres_full_support_ready", panels.LatestSortieCrewSupport.Status);
                Assert.IsNotNull(panels.LatestPortServicesRelease);
                Assert.AreEqual("divert_stickney_saves", panels.LatestPortServicesRelease.Status);
                Assert.AreEqual(20000L, panels.LatestPortServicesRelease.StickneyLaborSavingsMinor);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sortie_crew_terms", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sortie_crew_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sortie_crew_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_svc_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_svc_locker", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_svc_plan", string.Empty));

                CollectionAssert.AreEqual(
                    new[] { "+sortie/crew", "+sortie/plans", "+tv", "+bay ship", "+locker", "+ship/plan stickney" },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSortieCrewSupport);
                Assert.IsNull(panels.LatestPortServicesRelease);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
