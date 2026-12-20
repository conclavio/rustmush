using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave US (PR 180): Detachment Physical Station Proof + Sortie NPC Field Work Receipts.
    /// </summary>
    public sealed class TacSimWaveUSPlanningStationProofAndSortieFieldWorkReceiptsTests
    {
        private static TacSimTradeAndShipState BuildWaveUSTradeFixture(string venue = "ceres")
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
        public void PlanningPhysicalStationProofAdvisor_ReportsPresencePermissionStatesAntiProxyAndControlLeaseWitness()
        {
            var prj = TacSimEconomyParsers.BuildPlanningPhysicalStationProofRulesAdvisor(BuildWaveUSTradeFixture());
            Assert.AreEqual("planning_physical_station_proof_rules_ready", prj.Status);
            Assert.AreEqual(3, prj.PresenceStatesCount);
            Assert.AreEqual(3, prj.PermissionStatesCount);
            Assert.IsTrue(prj.RemoteFocusAndProxyNeverProvePhysicalHelm);
            Assert.IsTrue(prj.UsesObjectIdsOnlyNeverLeaksInaccessibleNames);
            Assert.IsTrue(prj.EphemeralPreimageRequiresFinalControlLeaseWitness);
            Assert.AreEqual(3, prj.Rules.Count);
            Assert.AreEqual("+sortie/plans", prj.CheckPlansCommand);
            Assert.AreEqual("+tv", prj.CheckTvCommand);
            Assert.AreEqual("+ship", prj.CheckShipCommand);
        }

        [Test]
        public void SortieFieldWorkReceiptsAdvisor_ReportsTwentyDigitSeqTwoStepKindsExactMatchAndSourceReceipts()
        {
            var wrk = TacSimEconomyParsers.BuildSortieFieldWorkReceiptsRulesAdvisor(BuildWaveUSTradeFixture());
            Assert.AreEqual("sortie_field_work_receipts_rules_ready", wrk.Status);
            Assert.AreEqual(20, wrk.MaxSequenceDigits);
            Assert.AreEqual(2, wrk.FieldStepKindsCount);
            Assert.IsTrue(wrk.AdvanceDriveMustMatchExactTargetCoords);
            Assert.IsTrue(wrk.MineActMustMatchDeclaredOreFamilyWhenSet);
            Assert.IsTrue(wrk.AcknowledgmentNeverCountsAsExecutionReceipt);
            Assert.AreEqual(3, wrk.Rules.Count);
            Assert.AreEqual("+sortie/plans", wrk.CheckPlansCommand);
            Assert.AreEqual("+sortie/crew", wrk.CheckCrewCommand);
            Assert.AreEqual("+tv", wrk.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUSButtonsAndResetsState()
        {
            var root = new GameObject("WaveUSRoot");
            try
            {
                var trade = BuildWaveUSTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPlanningPhysicalStationProofRules);
                Assert.AreEqual("planning_physical_station_proof_rules_ready", panels.LatestPlanningPhysicalStationProofRules.Status);
                Assert.IsNotNull(panels.LatestSortieFieldWorkReceiptsRules);
                Assert.AreEqual("sortie_field_work_receipts_rules_ready", panels.LatestSortieFieldWorkReceiptsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pln_prj_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pln_prj_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pln_prj_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("srt_wrk_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("srt_wrk_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("srt_wrk_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+tv",
                        "+ship",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+tv",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPlanningPhysicalStationProofRules);
                Assert.IsNull(panels.LatestSortieFieldWorkReceiptsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
