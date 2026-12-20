using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SN (PR 123): Absent-Player Mind Postures & Guard Leash + Ground Arena Motor Path Budgets & Avoid Memory.
    /// </summary>
    public sealed class TacSimWaveSNAbsentMindAndArenaMotorTests
    {
        private static TacSimTradeAndShipState BuildWaveSNTradeFixture(string venue = "ceres")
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
        public void AbsentMindPostureAdvisor_ReportsGuardLeashAndDefensiveOnlyRules()
        {
            var absent = TacSimEconomyParsers.BuildAbsentMindPostureRulesAdvisor(BuildWaveSNTradeFixture());
            Assert.AreEqual("absent_mind_rules_ready", absent.Status);
            Assert.AreEqual(10, absent.GuardLeashCells);
            Assert.AreEqual(3, absent.PostureModesCount);
            Assert.IsTrue(absent.NeverOpensFireFirst);
            Assert.IsTrue(absent.NeverMinesOrTradesWhileAbsent);
            Assert.IsTrue(absent.SeatFireHoldDoesNotBindMind);
            Assert.AreEqual(3, absent.Rules.Count);
            Assert.AreEqual("+minds", absent.CheckMindsCommand);
            Assert.AreEqual("+core", absent.CheckCoreCommand);
            Assert.AreEqual("+bay ship", absent.CheckBayCommand);
        }

        [Test]
        public void ArenaMotorPathAdvisor_ReportsBudgetsLookaheadAndAvoidMemory()
        {
            var motor = TacSimEconomyParsers.BuildArenaMotorPathRulesAdvisor(BuildWaveSNTradeFixture());
            Assert.AreEqual("arena_motor_rules_ready", motor.Status);
            Assert.AreEqual(48128, motor.PathCellsPerWindow);
            Assert.AreEqual(21504, motor.PathCellsPerUnitWindow);
            Assert.AreEqual(24064, motor.PathCellsPerTeamWindow);
            Assert.AreEqual(1, motor.ArriveCells);
            Assert.AreEqual(3, motor.StandOffMarginCells);
            Assert.AreEqual(8, motor.SteerLookaheadCells);
            Assert.AreEqual(8, motor.AvoidMemoryMaxCells);
            Assert.AreEqual(30000, motor.AvoidMemoryTtlMs);
            Assert.IsTrue(motor.ReadsZeroContactsOrOtherPoses);
            Assert.AreEqual(3, motor.Rules.Count);
            Assert.AreEqual("+bay ship", motor.CheckBayCommand);
            Assert.AreEqual("+minds", motor.CheckMindsCommand);
            Assert.AreEqual("+tv", motor.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSNButtonsAndResetsState()
        {
            var root = new GameObject("WaveSNRoot");
            try
            {
                var trade = BuildWaveSNTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestAbsentMindPostureRules);
                Assert.AreEqual("absent_mind_rules_ready", panels.LatestAbsentMindPostureRules.Status);
                Assert.IsNotNull(panels.LatestArenaMotorPathRules);
                Assert.AreEqual("arena_motor_rules_ready", panels.LatestArenaMotorPathRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("absent_mind_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("absent_mind_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("absent_mind_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_motor_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_motor_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_motor_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+bay ship",
                        "+bay ship",
                        "+minds",
                        "+tv"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestAbsentMindPostureRules);
                Assert.IsNull(panels.LatestArenaMotorPathRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
