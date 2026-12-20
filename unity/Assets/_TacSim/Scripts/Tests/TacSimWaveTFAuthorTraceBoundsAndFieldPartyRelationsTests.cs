using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TF (PR 141): Bounded Mind Author Trace Diagnostics + Multi-Party Field Alphabet &amp; Relations Book.
    /// </summary>
    public sealed class TacSimWaveTFAuthorTraceBoundsAndFieldPartyRelationsTests
    {
        private static TacSimTradeAndShipState BuildWaveTFTradeFixture(string venue = "ceres")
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
        public void AuthorTraceBoundsAdvisor_ReportsRetentionCapsAndZeroSimulationImpact()
        {
            var tr = TacSimEconomyParsers.BuildAuthorTraceBoundsRulesAdvisor(BuildWaveTFTradeFixture());
            Assert.AreEqual("author_trace_bounds_rules_ready", tr.Status);
            Assert.AreEqual(64, tr.RetainedThinksPerHull);
            Assert.AreEqual(8, tr.MaxAuthorLinesPerThink);
            Assert.AreEqual(120, tr.MaxLineChars);
            Assert.AreEqual(32, tr.MaxKernelCallsPerThink);
            Assert.AreEqual(6, tr.MaxRuleRows);
            Assert.AreEqual(4, tr.MaxRuleTerms);
            Assert.AreEqual(16, tr.MaxIntents);
            Assert.AreEqual(1000, tr.PublishIntervalMs);
            Assert.IsTrue(tr.NeverAltersSimOrEntersStateHash);
            Assert.AreEqual(3, tr.Rules.Count);
            Assert.AreEqual("+minds", tr.CheckMindsCommand);
            Assert.AreEqual("+core", tr.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", tr.CheckSortiePlansCommand);
        }

        [Test]
        public void FieldPartyRelationsAdvisor_ReportsTwentyThreeLettersAndFourTierPrecedence()
        {
            var rel = TacSimEconomyParsers.BuildFieldPartyRelationsRulesAdvisor(BuildWaveTFTradeFixture());
            Assert.AreEqual("field_party_relations_rules_ready", rel.Status);
            Assert.AreEqual(23, rel.MaxPartiesPerField);
            Assert.AreEqual(23, rel.MaxUnitsPerParty);
            Assert.AreEqual(5, rel.RelationKindsCount);
            Assert.AreEqual(4, rel.BeliefPrecedenceTiersCount);
            Assert.IsTrue(rel.KernelNeverRefusesShotByRelation);
            Assert.AreEqual(3, rel.Rules.Count);
            Assert.AreEqual("+sortie/plans", rel.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", rel.CheckSortieCrewCommand);
            Assert.AreEqual("+minds", rel.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTFButtonsAndResetsState()
        {
            var root = new GameObject("WaveTFRoot");
            try
            {
                var trade = BuildWaveTFTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestAuthorTraceBoundsRules);
                Assert.AreEqual("author_trace_bounds_rules_ready", panels.LatestAuthorTraceBoundsRules.Status);
                Assert.IsNotNull(panels.LatestFieldPartyRelationsRules);
                Assert.AreEqual("field_party_relations_rules_ready", panels.LatestFieldPartyRelationsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("auth_tr_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("auth_tr_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("auth_tr_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pty_rel_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pty_rel_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pty_rel_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+sortie/plans",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+minds"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestAuthorTraceBoundsRules);
                Assert.IsNull(panels.LatestFieldPartyRelationsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
