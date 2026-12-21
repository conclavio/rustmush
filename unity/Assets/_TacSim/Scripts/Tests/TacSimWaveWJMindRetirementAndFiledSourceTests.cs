using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WJ (PR 223): Mind Workshop Retirement Gate + Connection-Bound Filed Source Reader.
    /// </summary>
    public sealed class TacSimWaveWJMindRetirementAndFiledSourceTests
    {
        private static TacSimTradeAndShipState BuildWaveWJTradeFixture(string venue = "ceres")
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
        public void MindWorkshopRetirementGateRulesAdvisor_ExposesMetadataOnlyNoFallbackAndQueueGates()
        {
            var plan = TacSimEconomyParsers.BuildMindWorkshopRetirementGateRulesAdvisor(BuildWaveWJTradeFixture());

            Assert.AreEqual("mind_workshop_retirement_gate_rules_ready", plan.Status);
            Assert.IsTrue(plan.MetadataOnlyNeverReadsPaidOrSourceAuthority);
            Assert.IsTrue(plan.MarkedRefusalNeverFallsBackToLifecycle);
            Assert.IsTrue(plan.RechecksConnectionBindingAndQueueCapacity);
            Assert.IsTrue(plan.ObservedAuthoritativeSubmissionOnly);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void MindFiledSourceReaderRulesAdvisor_ExposesThreeSeamsLineBoundsAndDirectConnDelivery()
        {
            var plan = TacSimEconomyParsers.BuildMindFiledSourceReaderRulesAdvisor(BuildWaveWJTradeFixture());

            Assert.AreEqual("mind_filed_source_reader_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.OwnerReadSeamsCount);
            Assert.AreEqual(200, plan.MaxLinesPerReadSlice);
            Assert.AreEqual(1, plan.FirstLineMin);
            Assert.IsTrue(plan.SynchronousConnectionBoundNeverQueuedAsJob);
            Assert.IsTrue(plan.BypassesSessionResumeFeed);
            Assert.IsTrue(plan.DependentFailureNeverFallsBackToPaidReader);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWJButtonsAndResetsState()
        {
            var root = new GameObject("WaveWJRoot");
            try
            {
                var trade = BuildWaveWJTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindWorkshopRetirementGateRules);
                Assert.AreEqual("mind_workshop_retirement_gate_rules_ready", panels.LatestMindWorkshopRetirementGateRules.Status);
                Assert.IsNotNull(panels.LatestMindFiledSourceReaderRules);
                Assert.AreEqual("mind_filed_source_reader_rules_ready", panels.LatestMindFiledSourceReaderRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ret_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ret_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ret_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_src_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_src_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_src_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+market",
                        "+credit",
                        "+minds",
                        "+market",
                        "+sortie/plans",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindWorkshopRetirementGateRules);
                Assert.IsNull(panels.LatestMindFiledSourceReaderRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
