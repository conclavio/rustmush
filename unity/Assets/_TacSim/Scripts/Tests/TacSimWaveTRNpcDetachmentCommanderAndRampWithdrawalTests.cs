using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TR (PR 153): Compiled Deterministic NPC Detachment Commander + Running-Field Ramp Withdrawal Gates.
    /// </summary>
    public sealed class TacSimWaveTRNpcDetachmentCommanderAndRampWithdrawalTests
    {
        private static TacSimTradeAndShipState BuildWaveTRTradeFixture(string venue = "ceres")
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
        public void NpcDetachmentCommanderAdvisor_ReportsSixCellWorkOneLossWithdrawThirtySecondDwellAndHistory()
        {
            var cmd = TacSimEconomyParsers.BuildNpcDetachmentCommanderRulesAdvisor(BuildWaveTRTradeFixture());
            Assert.AreEqual("npc_detachment_commander_rules_ready", cmd.Status);
            Assert.AreEqual(6, cmd.DefaultWorkPointCells);
            Assert.AreEqual(1, cmd.WithdrawAtHullLosses);
            Assert.AreEqual(30, cmd.PostureDwellWallSeconds);
            Assert.AreEqual(3, cmd.PostureKindsCount);
            Assert.IsTrue(cmd.OrderHistoryIsSoleMemorySurvivesRestart);
            Assert.AreEqual(3, cmd.Rules.Count);
            Assert.AreEqual("+sortie/plans", cmd.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", cmd.CheckSortieCrewCommand);
            Assert.AreEqual("+minds", cmd.CheckMindsCommand);
        }

        [Test]
        public void FieldRampWithdrawalAdvisor_ReportsSixRefusalsOneCellRampStandingBlockAndHomewardOpen()
        {
            var wth = TacSimEconomyParsers.BuildFieldRampWithdrawalRulesAdvisor(BuildWaveTRTradeFixture());
            Assert.AreEqual("field_ramp_withdrawal_rules_ready", wth.Status);
            Assert.AreEqual(6, wth.RefusalKindsCount);
            Assert.AreEqual(1, wth.MaxRampDistanceCellsChebyshev);
            Assert.IsTrue(wth.CarrierLiftOffSkipsRampAndDriveTests);
            Assert.IsTrue(wth.AbsentGuardOrHoldBlocksAutoWithdraw);
            Assert.IsTrue(wth.HomewardUnderWayHoldsQuietFieldOpen);
            Assert.AreEqual(3, wth.Rules.Count);
            Assert.AreEqual("+tv", wth.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", wth.CheckSortiePlansCommand);
            Assert.AreEqual("+bay ship", wth.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTRButtonsAndResetsState()
        {
            var root = new GameObject("WaveTRRoot");
            try
            {
                var trade = BuildWaveTRTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestNpcDetachmentCommanderRules);
                Assert.AreEqual("npc_detachment_commander_rules_ready", panels.LatestNpcDetachmentCommanderRules.Status);
                Assert.IsNotNull(panels.LatestFieldRampWithdrawalRules);
                Assert.AreEqual("field_ramp_withdrawal_rules_ready", panels.LatestFieldRampWithdrawalRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("npc_cmd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("npc_cmd_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("npc_cmd_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_wth_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_wth_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_wth_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+sortie/crew",
                        "+minds",
                        "+tv",
                        "+sortie/plans",
                        "+bay ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestNpcDetachmentCommanderRules);
                Assert.IsNull(panels.LatestFieldRampWithdrawalRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
