using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WY (PR 238): Stickney Standard Doctrine Teaching Library + Disposable Mind Metadata Sandbox.
    /// </summary>
    public sealed class TacSimWaveWYDoctrineLibraryAndMetadataSandboxTests
    {
        private static TacSimTradeAndShipState BuildWaveWYTradeFixture(string venue = "ceres")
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
        public void MindDoctrineTeachingLibraryRulesAdvisor_ExposesSixPagesSelectorBoundInertRewriteAndPurity()
        {
            var plan = TacSimEconomyParsers.BuildMindDoctrineTeachingLibraryRulesAdvisor(BuildWaveWYTradeFixture());

            Assert.AreEqual("mind_doctrine_teaching_library_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.PublicPresetPagesCount);
            Assert.AreEqual(32, plan.MaxSelectorBytes);
            Assert.AreEqual(4096, plan.MaxPageBytes);
            Assert.IsTrue(plan.ZeroWorldActorOrAuthorityInput);
            Assert.IsTrue(plan.PureTeachingReadNeverMutatesChoice);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void MindMetadataSandboxRulesAdvisor_ExposesOpsByteNodeBoundsStatementClearAndEnvelopeAuthority()
        {
            var plan = TacSimEconomyParsers.BuildMindMetadataSandboxRulesAdvisor(BuildWaveWYTradeFixture());

            Assert.AreEqual("mind_metadata_sandbox_rules_ready", plan.Status);
            Assert.AreEqual(2000, plan.MaxMetadataOps);
            Assert.AreEqual(65536, plan.MaxMetadataBytes);
            Assert.AreEqual(4096, plan.MaxMetadataNodes);
            Assert.AreEqual(256, plan.MaxMetadataErrBytes);
            Assert.AreEqual(32768, plan.MaxSourceBytes);
            Assert.IsTrue(plan.StripsStatementsAndOtherFunctions);
            Assert.IsTrue(plan.ExternalEnvelopeStaysAuthoritative);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWYButtonsAndResetsState()
        {
            var root = new GameObject("WaveWYRoot");
            try
            {
                var trade = BuildWaveWYTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindDoctrineTeachingLibraryRules);
                Assert.AreEqual("mind_doctrine_teaching_library_rules_ready", panels.LatestMindDoctrineTeachingLibraryRules.Status);
                Assert.IsNotNull(panels.LatestMindMetadataSandboxRules);
                Assert.AreEqual("mind_metadata_sandbox_rules_ready", panels.LatestMindMetadataSandboxRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_doc_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_doc_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_doc_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_mtd_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_mtd_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_mtd_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+tv",
                        "+minds",
                        "+core",
                        "+sortie/plans",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindDoctrineTeachingLibraryRules);
                Assert.IsNull(panels.LatestMindMetadataSandboxRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_doc_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_mtd_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
