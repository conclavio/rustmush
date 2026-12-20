using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RU (PR 104): Detachment Launch Preflight & Carrier Clearance + Contracted Crew Sortie Seating Rules.
    /// </summary>
    public sealed class TacSimWaveRUDetachmentPreflightAndSortieSeatingTests
    {
        private static TacSimTradeAndShipState BuildWaveRUTradeFixture(string venue = "ceres")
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
        public void DetachmentPreflightAdvisor_ReportsFreshChecksAndClearanceGate()
        {
            var pre = TacSimEconomyParsers.BuildDetachmentPreflightRulesAdvisor(BuildWaveRUTradeFixture());
            Assert.AreEqual("detachment_preflight_ready", pre.Status);
            Assert.AreEqual(4, pre.RequiredPreLaunchChecksCount);
            Assert.IsTrue(pre.ObservationsOnlyNoCachedPermit);
            Assert.IsTrue(pre.RequiresOrganizerAboardCarrier);
            Assert.IsTrue(pre.DepartureClearanceBlocksSurfaceLaunch);
            Assert.IsTrue(pre.RequiresLiveUnitAndPersonReservations);
            Assert.AreEqual(3, pre.Rules.Count);
            Assert.AreEqual("+sortie/plans", pre.CheckPlansCommand);
            Assert.AreEqual("+sortie/crew", pre.CheckCrewCommand);
            Assert.AreEqual("+ship", pre.CheckShipCommand);
        }

        [Test]
        public void SortieSeatingRulesAdvisor_ReportsFireConsoleGateAndSingleBilletGuard()
        {
            var seat = TacSimEconomyParsers.BuildSortieSeatingAndConsoleRulesAdvisor(BuildWaveRUTradeFixture());
            Assert.AreEqual("sortie_seating_rules_ready", seat.Status);
            Assert.IsTrue(seat.CombatDutyRequiredForFireConsole);
            Assert.IsTrue(seat.RefusesCrossUnitOrphanedBillets);
            Assert.IsTrue(seat.PlayersTakeOwnStations);
            Assert.IsTrue(seat.RequiresExactlyOneHelmConsoleInBay);
            Assert.IsTrue(seat.OpenFlightBlocksLeavingOrReseating);
            Assert.AreEqual(3, seat.Rules.Count);
            Assert.AreEqual("+sortie/crew", seat.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", seat.CheckPlansCommand);
            Assert.AreEqual("+tv", seat.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRUButtonsAndResetsState()
        {
            var root = new GameObject("WaveRURoot");
            try
            {
                var trade = BuildWaveRUTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestDetachmentPreflightRules);
                Assert.AreEqual("detachment_preflight_ready", panels.LatestDetachmentPreflightRules.Status);
                Assert.IsNotNull(panels.LatestSortieSeatingAndConsoleRules);
                Assert.AreEqual("sortie_seating_rules_ready", panels.LatestSortieSeatingAndConsoleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sortie_preflight_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sortie_preflight_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sortie_preflight_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sortie_seat_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sortie_seat_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sortie_seat_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+sortie/crew",
                        "+ship",
                        "+sortie/crew",
                        "+sortie/plans",
                        "+tv"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestDetachmentPreflightRules);
                Assert.IsNull(panels.LatestSortieSeatingAndConsoleRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
