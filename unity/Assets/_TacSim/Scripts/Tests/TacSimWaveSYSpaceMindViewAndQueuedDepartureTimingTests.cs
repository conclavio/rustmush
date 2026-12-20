using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SY (PR 134): Space Mind 3D View &amp; ContactBook + Queued Departure UTC Timing Rules.
    /// </summary>
    public sealed class TacSimWaveSYSpaceMindViewAndQueuedDepartureTimingTests
    {
        private static TacSimTradeAndShipState BuildWaveSYTradeFixture(string venue = "ceres")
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
        public void SpaceMindViewAdvisor_ReportsHelmTurnPrivateContactBookAndStopStates()
        {
            var view = TacSimEconomyParsers.BuildSpaceMindViewRulesAdvisor(BuildWaveSYTradeFixture());
            Assert.AreEqual("space_mind_view_rules_ready", view.Status);
            Assert.AreEqual(360000, view.HelmTurnMdeg);
            Assert.AreEqual(5, view.StopStatesCount);
            Assert.AreEqual(4, view.EmconPosturesCount);
            Assert.IsTrue(view.ContactIdsPrivatePerObserver);
            Assert.IsTrue(view.OpenRadioHeardWithoutContacts);
            Assert.AreEqual(3, view.Rules.Count);
            Assert.AreEqual("+ship", view.CheckShipCommand);
            Assert.AreEqual("+minds", view.CheckMindsCommand);
            Assert.AreEqual("+chart", view.CheckChartCommand);
        }

        [Test]
        public void QueuedDepartureTimingAdvisor_ReportsSevenDayCapUtcStorageAndReachDaily()
        {
            var when = TacSimEconomyParsers.BuildQueuedDepartureTimingRulesAdvisor(BuildWaveSYTradeFixture());
            Assert.AreEqual("queued_departure_timing_rules_ready", when.Status);
            Assert.AreEqual(7, when.MaxAheadDays);
            Assert.AreEqual(24, when.MaxWindowHours);
            Assert.AreEqual(5, when.AcceptedAtFormatsCount);
            Assert.IsTrue(when.StoresRealUtcOnlyNoIcRelabel);
            Assert.IsTrue(when.DailyResolvesAtReachNeverMissed);
            Assert.AreEqual(3, when.Rules.Count);
            Assert.AreEqual("+ship", when.CheckShipCommand);
            Assert.AreEqual("+chart", when.CheckChartCommand);
            Assert.AreEqual("+market", when.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSYButtonsAndResetsState()
        {
            var root = new GameObject("WaveSYRoot");
            try
            {
                var trade = BuildWaveSYTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSpaceMindViewRules);
                Assert.AreEqual("space_mind_view_rules_ready", panels.LatestSpaceMindViewRules.Status);
                Assert.IsNotNull(panels.LatestQueuedDepartureTimingRules);
                Assert.AreEqual("queued_departure_timing_rules_ready", panels.LatestQueuedDepartureTimingRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_view_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_view_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_view_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dep_when_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dep_when_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dep_when_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+minds",
                        "+chart",
                        "+ship",
                        "+chart",
                        "+market"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpaceMindViewRules);
                Assert.IsNull(panels.LatestQueuedDepartureTimingRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
