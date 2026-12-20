using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UB (PR 163): Fixture Raider Lifecycle & Auto Lift + Detachment Chat Gate & Captive Gag.
    /// </summary>
    public sealed class TacSimWaveUBFixtureRaiderLifecycleAndDetachmentChatGateTests
    {
        private static TacSimTradeAndShipState BuildWaveUBTradeFixture(string venue = "ceres")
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
        public void FixtureRaiderLifecycleAdvisor_ReportsFourCellSpreadNoRespawnExplicitMarkAndAutoLift()
        {
            var rdr = TacSimEconomyParsers.BuildFixtureRaiderLifecycleRulesAdvisor(BuildWaveUBTradeFixture());
            Assert.AreEqual("fixture_raider_lifecycle_rules_ready", rdr.Status);
            Assert.AreEqual(4, rdr.LaunchSpreadCellsChebyshev);
            Assert.AreEqual(4, rdr.RampReachCellsChebyshev);
            Assert.IsTrue(rdr.NoRespawnWhileAnyHullStands);
            Assert.IsTrue(rdr.DoctrineNeverOpensFieldWithoutExplicitMark);
            Assert.IsTrue(rdr.CarrierAutoLiftsOnceAllLaunchedUnitsAboardOrDown);
            Assert.AreEqual(3, rdr.Rules.Count);
            Assert.AreEqual("+sortie/plans", rdr.CheckSortiePlansCommand);
            Assert.AreEqual("+chart/ground", rdr.CheckGroundChartCommand);
            Assert.AreEqual("+tv", rdr.CheckTvCommand);
        }

        [Test]
        public void DetachmentChatGateAdvisor_ReportsDtPrefixSlotHoldersOnlyCaptiveGagAndSeparateOrders()
        {
            var cht = TacSimEconomyParsers.BuildDetachmentChatGateRulesAdvisor(BuildWaveUBTradeFixture());
            Assert.AreEqual("detachment_chat_gate_rules_ready", cht.Status);
            Assert.AreEqual("dt:", cht.RosterChannelPrefix);
            Assert.IsTrue(cht.CaptiveGaggedOnDetachmentRadioWithoutLosingMembership);
            Assert.IsTrue(cht.SlotHoldersOnlyOrganizerWithoutSlotRefused);
            Assert.IsTrue(cht.FirstCallRequestsChannelSetupBeforeSending);
            Assert.IsTrue(cht.OrdersAndWilcoRemainSeparateCommands);
            Assert.AreEqual(3, cht.Rules.Count);
            Assert.AreEqual("+sortie/plans", cht.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", cht.CheckSortieCrewCommand);
            Assert.AreEqual("+tv", cht.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUBButtonsAndResetsState()
        {
            var root = new GameObject("WaveUBRoot");
            try
            {
                var trade = BuildWaveUBTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFixtureRaiderLifecycleRules);
                Assert.AreEqual("fixture_raider_lifecycle_rules_ready", panels.LatestFixtureRaiderLifecycleRules.Status);
                Assert.IsNotNull(panels.LatestDetachmentChatGateRules);
                Assert.AreEqual("detachment_chat_gate_rules_ready", panels.LatestDetachmentChatGateRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_rdr_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_rdr_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_rdr_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dt_cht_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dt_cht_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("dt_cht_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+chart/ground",
                        "+tv",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+tv",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFixtureRaiderLifecycleRules);
                Assert.IsNull(panels.LatestDetachmentChatGateRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
