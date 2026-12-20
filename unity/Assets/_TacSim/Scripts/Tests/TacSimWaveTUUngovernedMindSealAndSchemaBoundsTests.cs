using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TU (PR 156): Ungoverned Mind Seal & 4 Black-Box Admissions + Mind Parameter Schema Bounds.
    /// </summary>
    public sealed class TacSimWaveTUUngovernedMindSealAndSchemaBoundsTests
    {
        private static TacSimTradeAndShipState BuildWaveTUTradeFixture(string venue = "ceres")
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
        public void UngovernedMindSealAdvisor_ReportsFourAdmissionsFloorLiftPodGovernanceAndRomFallback()
        {
            var msl = TacSimEconomyParsers.BuildUngovernedMindSealRulesAdvisor(BuildWaveTUTradeFixture());
            Assert.AreEqual("ungoverned_mind_seal_rules_ready", msl.Status);
            Assert.AreEqual(4, msl.AdmissionKindsCount);
            Assert.IsTrue(msl.OnlyUngovernedCoreLiftsCompactFloor);
            Assert.IsTrue(msl.PodCoresAndNoCoreRomAlwaysGoverned);
            Assert.IsTrue(msl.AdmissionsAreBlackBoxEvidenceOnly);
            Assert.IsTrue(msl.RomFallbackSkipsDraftAndLicenseAdmissions);
            Assert.AreEqual(3, msl.Rules.Count);
            Assert.AreEqual("+minds", msl.CheckMindsCommand);
            Assert.AreEqual("+core", msl.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", msl.CheckSortiePlansCommand);
        }

        [Test]
        public void MindParameterSchemaAdvisor_ReportsSixtyFourKibEnvelopeSixWidgetsAndThreeHundredSecondCap()
        {
            var sch = TacSimEconomyParsers.BuildMindParameterSchemaRulesAdvisor(BuildWaveTUTradeFixture());
            Assert.AreEqual("mind_parameter_schema_rules_ready", sch.Status);
            Assert.AreEqual(65536, sch.MaxSchemaBytes);
            Assert.AreEqual(16, sch.MaxSections);
            Assert.AreEqual(64, sch.MaxFields);
            Assert.AreEqual(32, sch.MaxChoices);
            Assert.AreEqual(300000, sch.MaxHitWithinMs);
            Assert.AreEqual(6, sch.WidgetKindsCount);
            Assert.AreEqual(3, sch.Rules.Count);
            Assert.AreEqual("+minds", sch.CheckMindsCommand);
            Assert.AreEqual("+core", sch.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", sch.CheckSortiePlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTUButtonsAndResetsState()
        {
            var root = new GameObject("WaveTURoot");
            try
            {
                var trade = BuildWaveTUTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestUngovernedMindSealRules);
                Assert.AreEqual("ungoverned_mind_seal_rules_ready", panels.LatestUngovernedMindSealRules.Status);
                Assert.IsNotNull(panels.LatestMindParameterSchemaRules);
                Assert.AreEqual("mind_parameter_schema_rules_ready", panels.LatestMindParameterSchemaRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ung_msl_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ung_msl_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ung_msl_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_sch_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_sch_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_sch_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+sortie/plans",
                        "+minds",
                        "+core",
                        "+sortie/plans",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestUngovernedMindSealRules);
                Assert.IsNull(panels.LatestMindParameterSchemaRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
