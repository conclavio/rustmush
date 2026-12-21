using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XZ (PR 265 — X-Series Finale): Recurring Obligations &amp; Grace Caps + Single 30s Coarse Economy Sweep Tick.
    /// </summary>
    public sealed class TacSimWaveXZRecurringObligationsAndEconomySweepTests
    {
        private static TacSimTradeAndShipState BuildWaveXZTradeFixture(string venue = "ceres")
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
        public void EconomyRecurringObligationsRulesAdvisor_ExposesGraceCaps28DayFloorAndArrearsRules()
        {
            var plan = TacSimEconomyParsers.BuildEconomyRecurringObligationsRulesAdvisor(BuildWaveXZTradeFixture());

            Assert.AreEqual("economy_recurring_obligations_rules_ready", plan.Status);
            Assert.AreEqual(32, plan.MaxObligationHistory);
            Assert.AreEqual(1, plan.DefaultGracePeriods);
            Assert.AreEqual(254, plan.MaxGracePeriods);
            Assert.AreEqual(28, plan.PlayerOwedMinGrace);
            Assert.AreEqual(64, plan.MaxSuspensionKeyBytes);
            Assert.IsTrue(plan.BacklogsBeyondCatchUpForgivenNeverCharged);
            Assert.IsTrue(plan.PlayerOwedUnpaidAccruesOneTermArrears);
            Assert.IsTrue(plan.DeterministicPeriodKeyPreventsRestartDoubleCharge);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomySweepTickRulesAdvisor_Exposes30sCoarseSweepBudgetsAndFreezeNoOp()
        {
            var plan = TacSimEconomyParsers.BuildEconomySweepTickRulesAdvisor(BuildWaveXZTradeFixture());

            Assert.AreEqual("economy_sweep_tick_budgets_rules_ready", plan.Status);
            Assert.AreEqual(30, plan.SweepPeriodSecs);
            Assert.AreEqual(64, plan.MaxCadencesPerSweep);
            Assert.AreEqual(64, plan.MaxGcPerSweep);
            Assert.AreEqual(32, plan.MaxRenotifyPerSweep);
            Assert.AreEqual(3, plan.MaxHoldExpiryRefusals);
            Assert.AreEqual(16, plan.MaxConsecutiveDefers);
            Assert.IsTrue(plan.Level3FreezeTurnsSweepIntoNoOpWithoutAdvancingStamps);
            Assert.IsTrue(plan.SingleCoarseTickReplacesPerRecordTimersWithInfallibleMatch);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXZButtonsAndResetsState()
        {
            var root = new GameObject("WaveXZRoot");
            try
            {
                var trade = BuildWaveXZTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyRecurringObligationsRules);
                Assert.AreEqual("economy_recurring_obligations_rules_ready", panels.LatestEconomyRecurringObligationsRules.Status);
                Assert.IsNotNull(panels.LatestEconomySweepTickRules);
                Assert.AreEqual("economy_sweep_tick_budgets_rules_ready", panels.LatestEconomySweepTickRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_obl_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_obl_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_obl_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_swp_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_swp_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_swp_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+market",
                        "+coop",
                        "+credit",
                        "+market",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyRecurringObligationsRules);
                Assert.IsNull(panels.LatestEconomySweepTickRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ecn_obl_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ecn_swp_credit", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
