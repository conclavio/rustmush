using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WW (PR 236): Core Die-Certificate Provenance + Lexical Mind Source Identity Normalization.
    /// </summary>
    public sealed class TacSimWaveWWCoreProvenanceAndSourceNormalizationTests
    {
        private static TacSimTradeAndShipState BuildWaveWWTradeFixture(string venue = "ceres")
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
        public void CoreDieCertificateProvenanceRulesAdvisor_ExposesOutcomesClassesCrossCheckAndPureRead()
        {
            var plan = TacSimEconomyParsers.BuildCoreDieCertificateProvenanceRulesAdvisor(BuildWaveWWTradeFixture());

            Assert.AreEqual("core_die_certificate_provenance_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.ProvenanceKindsCount);
            Assert.AreEqual(3, plan.DieClassesCount);
            Assert.IsTrue(plan.CrossChecksEconomyBirthAndIndustryProof);
            Assert.IsTrue(plan.MismatchOrMissingCertificateYieldsUnknown);
            Assert.IsTrue(plan.ReadOnlyGrantsAndConsumesNothing);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void MindSourceNormalizationRulesAdvisor_ExposesSizeCapModesCrlfAndLinearScan()
        {
            var plan = TacSimEconomyParsers.BuildMindSourceNormalizationRulesAdvisor(BuildWaveWWTradeFixture());

            Assert.AreEqual("mind_source_normalization_rules_ready", plan.Status);
            Assert.AreEqual(32768, plan.MaxSourceBytes);
            Assert.AreEqual(6, plan.ScannerModesCount);
            Assert.IsTrue(plan.NormalizesCrlfOnlyOutsideLiterals);
            Assert.IsTrue(plan.RetainsLoneCrPreservingLineCount);
            Assert.IsTrue(plan.LexicalBoundaryScannerNotSecondParser);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWWButtonsAndResetsState()
        {
            var root = new GameObject("WaveWWRoot");
            try
            {
                var trade = BuildWaveWWTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCoreDieCertificateProvenanceRules);
                Assert.AreEqual("core_die_certificate_provenance_rules_ready", panels.LatestCoreDieCertificateProvenanceRules.Status);
                Assert.IsNotNull(panels.LatestMindSourceNormalizationRules);
                Assert.AreEqual("mind_source_normalization_rules_ready", panels.LatestMindSourceNormalizationRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_prv_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_prv_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_prv_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_nrm_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_nrm_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_nrm_core", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+core",
                        "+minds",
                        "+market",
                        "+minds",
                        "+sortie/plans",
                        "+core"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCoreDieCertificateProvenanceRules);
                Assert.IsNull(panels.LatestMindSourceNormalizationRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_prv_core", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_nrm_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
