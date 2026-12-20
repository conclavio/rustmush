using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VT (PR 207): Authored Arena Ground Bounds + Compiled Workshop Tariff Schedule.
    /// </summary>
    public sealed class TacSimWaveVTArenaGroundAndWorkshopTariffScheduleTests
    {
        private static TacSimTradeAndShipState BuildWaveVTTradeFixture(string venue = "ceres")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""corvette"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void AuthoredArenaGroundBoundsAdvisor_ReportsTilesSideSpotsWaypointsUnitsAndHoldFloor()
        {
            var arn = TacSimEconomyParsers.BuildAuthoredArenaGroundBoundsRulesAdvisor(BuildWaveVTTradeFixture());
            Assert.AreEqual("authored_arena_ground_bounds_rules_ready", arn.Status);
            Assert.AreEqual(16, arn.MaxArenaTiles);
            Assert.AreEqual(256, arn.DefaultWindowSideCells);
            Assert.AreEqual(512, arn.MaxArenaSideCells);
            Assert.AreEqual(1000000, arn.MaxOriginMeters);
            Assert.AreEqual(22, arn.MaxKeySpots);
            Assert.AreEqual(40, arn.MaxSpotNameBytes);
            Assert.AreEqual(256, arn.MaxWaypointNodes);
            Assert.AreEqual(1024, arn.MaxWaypointEdges);
            Assert.AreEqual(24, arn.MaxArenaUnits);
            Assert.AreEqual(32, arn.MaxHoldRadiusCells);
            Assert.AreEqual(10000, arn.MinHoldMs);
            Assert.AreEqual(3600000, arn.MaxHoldMs);
            Assert.AreEqual(3, arn.Rules.Count);
            Assert.AreEqual("+sortie/plans", arn.CheckSortiePlansCommand);
            Assert.AreEqual("+chart/ground", arn.CheckGroundChartCommand);
            Assert.AreEqual("+minds", arn.CheckMindsCommand);
        }

        [Test]
        public void WorkshopTariffScheduleAdvisor_ReportsLaborBasisMultiplierOnlyAndBayCeiling()
        {
            var wrk = TacSimEconomyParsers.BuildWorkshopTariffScheduleRulesAdvisor(BuildWaveVTTradeFixture());
            Assert.AreEqual("workshop_tariff_schedule_rules_ready", wrk.Status);
            Assert.AreEqual(1, wrk.MinDocumentVersion);
            Assert.AreEqual(10000, wrk.BayLaborBasisMinorPerIcHour);
            Assert.IsTrue(wrk.OperatorsCarryMultiplierOnlyNeverRawFee);
            Assert.IsTrue(wrk.MaxMultiplierStaysUnderBayFeeCeiling);
            Assert.IsTrue(wrk.DigestPinnedReadOnlyNeverAppliedAsWorldState);
            Assert.AreEqual(3, wrk.Rules.Count);
            Assert.AreEqual("+bay ship", wrk.CheckBayShipCommand);
            Assert.AreEqual("+bay/quote ship", wrk.CheckBayQuoteShipCommand);
            Assert.AreEqual("+works", wrk.CheckWorksCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVTButtonsAndResetsState()
        {
            var root = new GameObject("WaveVTRoot");
            try
            {
                var trade = BuildWaveVTTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestAuthoredArenaGroundBoundsRules);
                Assert.AreEqual("authored_arena_ground_bounds_rules_ready", panels.LatestAuthoredArenaGroundBoundsRules.Status);
                Assert.IsNotNull(panels.LatestWorkshopTariffScheduleRules);
                Assert.AreEqual("workshop_tariff_schedule_rules_ready", panels.LatestWorkshopTariffScheduleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_arn_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_arn_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_arn_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_wrk_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_wrk_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_wrk_works", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+chart/ground",
                        "+minds",
                        "+bay ship",
                        "+bay/quote ship",
                        "+works",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestAuthoredArenaGroundBoundsRules);
                Assert.IsNull(panels.LatestWorkshopTariffScheduleRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
