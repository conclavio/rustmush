using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TS (PR 154): Absent-Player ROE & 10-Cell Guard Leash + Coupled Field Tow & Ramp Exit.
    /// </summary>
    public sealed class TacSimWaveTSAbsentPlayerRoeAndCoupledFieldTowTests
    {
        private static TacSimTradeAndShipState BuildWaveTSTradeFixture(string venue = "ceres")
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
        public void AbsentPlayerRoeAdvisor_ReportsTenCellGuardLeashFourDenialsSeatSeparationAndZeroLeak()
        {
            var abs = TacSimEconomyParsers.BuildAbsentPlayerRoeRulesAdvisor(BuildWaveTSTradeFixture());
            Assert.AreEqual("absent_player_roe_rules_ready", abs.Status);
            Assert.AreEqual(10, abs.GuardLeashCellsChebyshev);
            Assert.AreEqual(4, abs.DeniedKindsCount);
            Assert.IsTrue(abs.SeatFireHoldNeverBindsAbsentMind);
            Assert.IsTrue(abs.UnarmedGuardFliesHoldNotReturn);
            Assert.IsTrue(abs.ZeroAttackerLeak);
            Assert.AreEqual(3, abs.Rules.Count);
            Assert.AreEqual("+sortie/plans", abs.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", abs.CheckMindsCommand);
            Assert.AreEqual("+tv", abs.CheckTvCommand);
        }

        [Test]
        public void CoupledFieldTowAdvisor_ReportsEightCellUnstackThreeEndCausesVacatedTrailAndCasualtyFirstExit()
        {
            var tow = TacSimEconomyParsers.BuildCoupledFieldTowRulesAdvisor(BuildWaveTSTradeFixture());
            Assert.AreEqual("coupled_field_tow_rules_ready", tow.Status);
            Assert.AreEqual(8, tow.TowSpreadCellsChebyshev);
            Assert.AreEqual(3, tow.CoupleEndCausesCount);
            Assert.IsTrue(tow.CasualtyZeroSpeedAndNoFireWhileCoupled);
            Assert.IsTrue(tow.TrailsVacatedTugCellOnTugHeading);
            Assert.IsTrue(tow.CoupledRampWithdrawClearsCasualtyBeforeTug);
            Assert.AreEqual(3, tow.Rules.Count);
            Assert.AreEqual("+tv", tow.CheckTvCommand);
            Assert.AreEqual("+salvage", tow.CheckSalvageCommand);
            Assert.AreEqual("+bay ship", tow.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTSButtonsAndResetsState()
        {
            var root = new GameObject("WaveTSRoot");
            try
            {
                var trade = BuildWaveTSTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestAbsentPlayerRoeRules);
                Assert.AreEqual("absent_player_roe_rules_ready", panels.LatestAbsentPlayerRoeRules.Status);
                Assert.IsNotNull(panels.LatestCoupledFieldTowRules);
                Assert.AreEqual("coupled_field_tow_rules_ready", panels.LatestCoupledFieldTowRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("abs_roe_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("abs_roe_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("abs_roe_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cpl_tow_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cpl_tow_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cpl_tow_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+minds",
                        "+tv",
                        "+tv",
                        "+salvage",
                        "+bay ship",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestAbsentPlayerRoeRules);
                Assert.IsNull(panels.LatestCoupledFieldTowRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
