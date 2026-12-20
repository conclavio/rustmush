using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TZ (PR 161): Hull Black-Box Ledger & Open Reserve + Field Atomic Admission & Absent Handoff.
    /// </summary>
    public sealed class TacSimWaveTZHullBlackBoxLedgerAndFieldAdmissionAbsentTests
    {
        private static TacSimTradeAndShipState BuildWaveTZTradeFixture(string venue = "ceres")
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
        public void HullBlackBoxLedgerAdvisor_ReportsLineCapOpenReserveTwoHostsAtomicBundleAndAuditOnlyAdmission()
        {
            var blk = TacSimEconomyParsers.BuildHullBlackBoxLedgerRulesAdvisor(BuildWaveTZTradeFixture());
            Assert.AreEqual("hull_black_box_ledger_rules_ready", blk.Status);
            Assert.AreEqual(4096, blk.ProvisionalMaxLinesPerHull);
            Assert.IsTrue(blk.OpenNeedsTwoFreeLinesCloseNeedsOne);
            Assert.AreEqual(2, blk.EpochHostsCount);
            Assert.IsTrue(blk.AppendsRideAuthoritativeActBundle);
            Assert.IsTrue(blk.PoolAdmissionRecordedNeverRefused);
            Assert.AreEqual(3, blk.Rules.Count);
            Assert.AreEqual("+tv", blk.CheckTvCommand);
            Assert.AreEqual("+ship", blk.CheckShipCommand);
            Assert.AreEqual("+minds", blk.CheckMindsCommand);
        }

        [Test]
        public void FieldAdmissionAbsentAdvisor_ReportsOneSecondTickFiveMinuteGraceZeroPartialAdmitAndTombstone()
        {
            var adm = TacSimEconomyParsers.BuildFieldAdmissionAbsentRulesAdvisor(BuildWaveTZTradeFixture());
            Assert.AreEqual("field_admission_absent_rules_ready", adm.Status);
            Assert.AreEqual(1, adm.CoarseFieldTickSeconds);
            Assert.AreEqual(5, adm.LinkLossGraceMinutes);
            Assert.IsTrue(adm.ZeroPartialAdmissionOnRefusal);
            Assert.IsTrue(adm.DurableClosingTombstonePreventsCrashReadmit);
            Assert.IsTrue(adm.AbsentCheckoutsSeatFirstThenHandoverBeforePulse);
            Assert.AreEqual(3, adm.Rules.Count);
            Assert.AreEqual("+sortie/plans", adm.CheckSortiePlansCommand);
            Assert.AreEqual("+tv", adm.CheckTvCommand);
            Assert.AreEqual("+chart/ground", adm.CheckGroundChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTZButtonsAndResetsState()
        {
            var root = new GameObject("WaveTZRoot");
            try
            {
                var trade = BuildWaveTZTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHullBlackBoxLedgerRules);
                Assert.AreEqual("hull_black_box_ledger_rules_ready", panels.LatestHullBlackBoxLedgerRules.Status);
                Assert.IsNotNull(panels.LatestFieldAdmissionAbsentRules);
                Assert.AreEqual("field_admission_absent_rules_ready", panels.LatestFieldAdmissionAbsentRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("blk_box_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("blk_box_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("blk_box_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_adm_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_adm_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_adm_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+ship",
                        "+minds",
                        "+sortie/plans",
                        "+tv",
                        "+chart/ground",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHullBlackBoxLedgerRules);
                Assert.IsNull(panels.LatestFieldAdmissionAbsentRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
