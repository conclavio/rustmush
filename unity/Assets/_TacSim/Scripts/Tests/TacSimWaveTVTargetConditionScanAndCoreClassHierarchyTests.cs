using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TV (PR 157): Target Condition Scan Bands & 13-Byte Zero-Leak Reading + Core Class Live Hardware Hierarchy.
    /// </summary>
    public sealed class TacSimWaveTVTargetConditionScanAndCoreClassHierarchyTests
    {
        private static TacSimTradeAndShipState BuildWaveTVTradeFixture(string venue = "ceres")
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
        public void TargetConditionScanAdvisor_ReportsSixteenSectionsFourBandsFourTiersThirteenBytesAndClassifiedGate()
        {
            var scn = TacSimEconomyParsers.BuildTargetConditionScanRulesAdvisor(BuildWaveTVTradeFixture());
            Assert.AreEqual("target_condition_scan_rules_ready", scn.Status);
            Assert.AreEqual(16, scn.MaxScannedSections);
            Assert.AreEqual(4, scn.ConditionBandsCount);
            Assert.AreEqual(4, scn.ConditionTiersCount);
            Assert.AreEqual(13, scn.ReadingBytesSize);
            Assert.IsTrue(scn.RequiresClassifiedContactAndGoesStale);
            Assert.AreEqual(3, scn.Rules.Count);
            Assert.AreEqual("+sortie/plans", scn.CheckSortiePlansCommand);
            Assert.AreEqual("+tv", scn.CheckTvCommand);
            Assert.AreEqual("+minds", scn.CheckMindsCommand);
        }

        [Test]
        public void CoreClassHierarchyAdvisor_ReportsFourClassesSixSlotsLiveReadMinClassAndZeroOrderAuthority()
        {
            var cor = TacSimEconomyParsers.BuildCoreClassHierarchyRulesAdvisor(BuildWaveTVTradeFixture());
            Assert.AreEqual("core_class_hierarchy_rules_ready", cor.Status);
            Assert.AreEqual(4, cor.CoreClassesCount);
            Assert.AreEqual(6, cor.MaxConditionSlots);
            Assert.IsTrue(cor.ReadLiveOffUnitNeverCopiedAtCheckout);
            Assert.IsTrue(cor.EffectiveMindClassIsMinOfRatedAndCore);
            Assert.IsTrue(cor.NoCoreOfAnyClassIssuesDetachmentOrders);
            Assert.AreEqual(3, cor.Rules.Count);
            Assert.AreEqual("+core", cor.CheckCoreCommand);
            Assert.AreEqual("+minds", cor.CheckMindsCommand);
            Assert.AreEqual("+bay ship", cor.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTVButtonsAndResetsState()
        {
            var root = new GameObject("WaveTVRoot");
            try
            {
                var trade = BuildWaveTVTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTargetConditionScanRules);
                Assert.AreEqual("target_condition_scan_rules_ready", panels.LatestTargetConditionScanRules.Status);
                Assert.IsNotNull(panels.LatestCoreClassHierarchyRules);
                Assert.AreEqual("core_class_hierarchy_rules_ready", panels.LatestCoreClassHierarchyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cnd_scn_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cnd_scn_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cnd_scn_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cor_cls_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cor_cls_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cor_cls_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+tv",
                        "+minds",
                        "+core",
                        "+minds",
                        "+bay ship",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTargetConditionScanRules);
                Assert.IsNull(panels.LatestCoreClassHierarchyRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
