using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UR (PR 179): Hired Crew Ship Boarding + Detachment 6-Slot Personnel Readiness.
    /// </summary>
    public sealed class TacSimWaveURHiredCrewBoardingAndPersonnelReadinessTests
    {
        private static TacSimTradeAndShipState BuildWaveURTradeFixture(string venue = "ceres")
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
        public void HiredCrewBoardingAdvisor_ReportsContractFirstPendingExitBlockAndPreClearanceLocality()
        {
            var brd = TacSimEconomyParsers.BuildHiredCrewBoardingRulesAdvisor(BuildWaveURTradeFixture());
            Assert.AreEqual("hired_crew_boarding_rules_ready", brd.Status);
            Assert.IsTrue(brd.VerifiesOwnLiveContractBeforeWhereaboutsCheck);
            Assert.IsTrue(brd.EndedOrPendingExitContractCannotReboard);
            Assert.IsTrue(brd.RequiresDockedShipAndBeforeDepartureClearance);
            Assert.IsTrue(brd.RequiresNpcAtSameDeparturePortStation);
            Assert.IsTrue(brd.UsesPassengerPhysicalBoardingPath);
            Assert.AreEqual(3, brd.Rules.Count);
            Assert.AreEqual("+sortie/crew", brd.CheckCrewCommand);
            Assert.AreEqual("+ship", brd.CheckShipCommand);
            Assert.AreEqual("+sortie/plans", brd.CheckPlansCommand);
        }

        [Test]
        public void DetachmentPersonnelReadinessAdvisor_ReportsSixSlotsFiveIssuesCommanderScopeAndAntiProbe()
        {
            var prs = TacSimEconomyParsers.BuildDetachmentPersonnelReadinessRulesAdvisor(BuildWaveURTradeFixture());
            Assert.AreEqual("detachment_personnel_readiness_rules_ready", prs.Status);
            Assert.AreEqual(6, prs.DraftSlotCapacity);
            Assert.AreEqual(5, prs.PersonnelIssueVariantsCount);
            Assert.IsTrue(prs.CommanderMustOccupyNpcSlotWithCommanderScope);
            Assert.IsTrue(prs.ContractCheckedBeforeWhereaboutsProbe);
            Assert.IsTrue(prs.ObservationsGrantNoControlRecomputedAtLaunch);
            Assert.AreEqual(3, prs.Rules.Count);
            Assert.AreEqual("+sortie/crew", prs.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", prs.CheckPlansCommand);
            Assert.AreEqual("+ship", prs.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveURButtonsAndResetsState()
        {
            var root = new GameObject("WaveURRoot");
            try
            {
                var trade = BuildWaveURTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHiredCrewBoardingRules);
                Assert.AreEqual("hired_crew_boarding_rules_ready", panels.LatestHiredCrewBoardingRules.Status);
                Assert.IsNotNull(panels.LatestDetachmentPersonnelReadinessRules);
                Assert.AreEqual("detachment_personnel_readiness_rules_ready", panels.LatestDetachmentPersonnelReadinessRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_brd_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_brd_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_brd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_prs_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_prs_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_prs_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/crew",
                        "+ship",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+sortie/plans",
                        "+ship",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHiredCrewBoardingRules);
                Assert.IsNull(panels.LatestDetachmentPersonnelReadinessRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
