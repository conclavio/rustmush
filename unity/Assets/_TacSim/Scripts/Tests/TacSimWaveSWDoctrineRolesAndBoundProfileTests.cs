using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SW (PR 132): Ground Doctrine Role Constants &amp; Exposure + Bound Profile Rules &amp; Think Lease.
    /// </summary>
    public sealed class TacSimWaveSWDoctrineRolesAndBoundProfileTests
    {
        private static TacSimTradeAndShipState BuildWaveSWTradeFixture(string venue = "ceres")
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
        public void DoctrineRoleAdvisor_ReportsSevenStatesScreenArcSupportLeashAndFacets()
        {
            var doc = TacSimEconomyParsers.BuildDoctrineRoleRulesAdvisor(BuildWaveSWTradeFixture());
            Assert.AreEqual("doctrine_role_rules_ready", doc.Status);
            Assert.AreEqual(7, doc.MachineStatesCount);
            Assert.AreEqual(3, doc.CorneredWithdrawStandTicks);
            Assert.AreEqual(60, doc.ScreenHalfArcDeg);
            Assert.AreEqual(15, doc.SupportLeashCells);
            Assert.AreEqual(5, doc.SupportStationCells);
            Assert.AreEqual(1000, doc.ExposureFrontPermille);
            Assert.AreEqual(600, doc.ExposureFlankPermille);
            Assert.AreEqual(200, doc.ExposureRearPermille);
            Assert.IsTrue(doc.NonStandardMindReportsUnknownState);
            Assert.AreEqual(3, doc.Rules.Count);
            Assert.AreEqual("+minds", doc.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", doc.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", doc.CheckSortieCrewCommand);
        }

        [Test]
        public void BoundProfileAdvisor_ReportsSixRowsFourPredicatesAndThinkLease()
        {
            var bound = TacSimEconomyParsers.BuildBoundProfileRulesAdvisor(BuildWaveSWTradeFixture());
            Assert.AreEqual("bound_profile_rules_ready", bound.Status);
            Assert.AreEqual(6, bound.MaxBoundRuleRows);
            Assert.AreEqual(4, bound.MaxAndPredicatesPerRule);
            Assert.AreEqual(65536, bound.BoundRulesDigestMaxBytes);
            Assert.IsTrue(bound.AllWeaponFireStationOnly);
            Assert.IsTrue(bound.AbsentStationInertNeverFailsAdmission);
            Assert.IsTrue(bound.ThinkPredicatesNeverStrippedNeedLiveLease);
            Assert.AreEqual(3, bound.Rules.Count);
            Assert.AreEqual("+minds", bound.CheckMindsCommand);
            Assert.AreEqual("+core", bound.CheckCoreCommand);
            Assert.AreEqual("+bay ship", bound.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSWButtonsAndResetsState()
        {
            var root = new GameObject("WaveSWRoot");
            try
            {
                var trade = BuildWaveSWTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestDoctrineRoleRules);
                Assert.AreEqual("doctrine_role_rules_ready", panels.LatestDoctrineRoleRules.Status);
                Assert.IsNotNull(panels.LatestBoundProfileRules);
                Assert.AreEqual("bound_profile_rules_ready", panels.LatestBoundProfileRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("doc_role_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("doc_role_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("doc_role_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prof_rule_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prof_rule_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prof_rule_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+minds",
                        "+core",
                        "+bay ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestDoctrineRoleRules);
                Assert.IsNull(panels.LatestBoundProfileRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
