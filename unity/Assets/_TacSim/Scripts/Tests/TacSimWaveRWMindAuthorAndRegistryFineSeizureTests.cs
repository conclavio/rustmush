using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RW (PR 106): Mind Profile Rule Authoring Grammar & Retirement + Registry Mind Fines & In-Place Core Seizure.
    /// </summary>
    public sealed class TacSimWaveRWMindAuthorAndRegistryFineSeizureTests
    {
        private static TacSimTradeAndShipState BuildWaveRWTradeFixture(string venue = "ceres")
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
        public void MindAuthorRulesAdvisor_ReportsGrammarBoundsSymbolicCheckoutAndCleanRetirement()
        {
            var auth = TacSimEconomyParsers.BuildMindAuthorRulesAndRetirementAdvisor(BuildWaveRWTradeFixture());
            Assert.AreEqual("mind_author_rules_ready", auth.Status);
            Assert.AreEqual(1024, auth.MaxRuleAsciiBytes);
            Assert.AreEqual(4, auth.MaxRuleAndTerms);
            Assert.AreEqual(300, auth.MaxHitWithinSecs);
            Assert.AreEqual(24, auth.MaxHostilesThreshold);
            Assert.AreEqual(7, auth.OrderKindCount);
            Assert.IsTrue(auth.SymbolicAllUntilCheckout);
            Assert.IsTrue(auth.MarkedRetirementBlocksFallback);
            Assert.AreEqual(3, auth.Rules.Count);
            Assert.AreEqual("+minds", auth.CheckMindsCommand);
            Assert.AreEqual("+core", auth.CheckCoreCommand);
            Assert.AreEqual("+ship", auth.CheckShipCommand);
        }

        [Test]
        public void RegistryFineSeizureAdvisor_ReportsInspectedHolderLockInPlaceImpoundAndForfeit()
        {
            var fine = TacSimEconomyParsers.BuildRegistryFineAndSeizureRulesAdvisor(BuildWaveRWTradeFixture());
            Assert.AreEqual("registry_fine_seizure_ready", fine.Status);
            Assert.AreEqual(2048, fine.MaxFineRecordBytes);
            Assert.AreEqual(32, fine.FinesProcessedPerTick);
            Assert.IsTrue(fine.FineAttachesToInspectedHolder);
            Assert.IsTrue(fine.SeizureImpoundsCoreInPlace);
            Assert.IsTrue(fine.ForfeitTransfersTitleAfterHold);
            Assert.AreEqual(3, fine.Rules.Count);
            Assert.AreEqual("+core", fine.CheckCoreCommand);
            Assert.AreEqual("+minds", fine.CheckMindsCommand);
            Assert.AreEqual("+ship", fine.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRWButtonsAndResetsState()
        {
            var root = new GameObject("WaveRWRoot");
            try
            {
                var trade = BuildWaveRWTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindAuthorRulesAndRetirement);
                Assert.AreEqual("mind_author_rules_ready", panels.LatestMindAuthorRulesAndRetirement.Status);
                Assert.IsNotNull(panels.LatestRegistryFineAndSeizureRules);
                Assert.AreEqual("registry_fine_seizure_ready", panels.LatestRegistryFineAndSeizureRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mind_author_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mind_author_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mind_author_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("registry_fine_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("registry_fine_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("registry_fine_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+ship",
                        "+core",
                        "+minds",
                        "+ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindAuthorRulesAndRetirement);
                Assert.IsNull(panels.LatestRegistryFineAndSeizureRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
