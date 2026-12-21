using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XW (PR 262): Seat Activation K6 Gate + Rules-Neutral Control Handoff Leases.
    /// </summary>
    public sealed class TacSimWaveXWSeatActivationAndControlHandoffTests
    {
        private static TacSimTradeAndShipState BuildWaveXWTradeFixture(string venue = "ceres")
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
        public void SimSeatActivationGateRulesAdvisor_Exposes3LegGateNoHumanEvictionAndLeaseMirror()
        {
            var plan = TacSimEconomyParsers.BuildSimSeatActivationGateRulesAdvisor(BuildWaveXWTradeFixture());

            Assert.AreEqual("sim_seat_activation_k6_gate_rules_ready", plan.Status);
            Assert.AreEqual(1024, plan.MaxLeaseViewRecordsPerRefresh);
            Assert.AreEqual(3, plan.SeatRequestTransitionsCount);
            Assert.AreEqual(3, plan.K6GateLegsCount);
            Assert.IsTrue(plan.LiveHumanOperatorNeverEvictedByFallback);
            Assert.IsTrue(plan.MirrorIsReadOnlyNeverAuthorityWithResumableCursor);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void SimControlHandoffRulesAdvisor_Exposes4Actions4KiBJobAndPhysicalNpcPresence()
        {
            var plan = TacSimEconomyParsers.BuildSimControlHandoffRulesAdvisor(BuildWaveXWTradeFixture());

            Assert.AreEqual("sim_control_handoff_lease_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.HandoffLifecycleActionsCount);
            Assert.AreEqual(4096, plan.MaxHandoffJobBytes);
            Assert.AreEqual(1, plan.ReusableSchedulesPerSubjectChannel);
            Assert.IsTrue(plan.NpcRequiresPhysicalPresenceAtDeclaredConsoleNoProxy);
            Assert.IsTrue(plan.MultiChannelConsoleLeasesEachBilletChannel);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXWButtonsAndResetsState()
        {
            var root = new GameObject("WaveXWRoot");
            try
            {
                var trade = BuildWaveXWTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSimSeatActivationGateRules);
                Assert.AreEqual("sim_seat_activation_k6_gate_rules_ready", panels.LatestSimSeatActivationGateRules.Status);
                Assert.IsNotNull(panels.LatestSimControlHandoffRules);
                Assert.AreEqual("sim_control_handoff_lease_rules_ready", panels.LatestSimControlHandoffRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_sat_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_sat_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_sat_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_hnd_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_hnd_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sim_hnd_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/crew",
                        "+ship",
                        "+tv",
                        "+ship",
                        "+sortie/crew",
                        "+sortie/plans"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSimSeatActivationGateRules);
                Assert.IsNull(panels.LatestSimControlHandoffRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_sat_crew", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("sim_hnd_ship", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
