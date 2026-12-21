using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WZ (PR 239 — W-Series Finale): Metered Rule Sample Sidecar + Canonical Read-Only Card Schema.
    /// </summary>
    public sealed class TacSimWaveWZRuleSampleAndCardSchemaTests
    {
        private static TacSimTradeAndShipState BuildWaveWZTradeFixture(string venue = "ceres")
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
        public void MindRuleSampleSidecarRulesAdvisor_ExposesOncePerThinkOwnerClockAndOffGridBinding()
        {
            var plan = TacSimEconomyParsers.BuildMindRuleSampleSidecarRulesAdvisor(BuildWaveWZTradeFixture());

            Assert.AreEqual("mind_rule_sample_sidecar_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.MaxSamplesPerThink);
            Assert.IsTrue(plan.EmitsZeroStationIntents);
            Assert.IsTrue(plan.ChecksProfileOwnerAndMonotonicInterval);
            Assert.IsTrue(plan.ChargesContactScaledSampleFee);
            Assert.IsTrue(plan.BindsOffGridPictureTimestamp);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void MindCanonicalCardSchemaRulesAdvisor_Exposes24Getters64ByteCapAndClosedSchema()
        {
            var plan = TacSimEconomyParsers.BuildMindCanonicalCardSchemaRulesAdvisor(BuildWaveWZTradeFixture());

            Assert.AreEqual("mind_canonical_card_schema_rules_ready", plan.Status);
            Assert.AreEqual(24, plan.StockGetterCount);
            Assert.AreEqual(64, plan.MaxFieldNameBytes);
            Assert.AreEqual(4, plan.ValueVariantsCount);
            Assert.IsTrue(plan.SharedImmutableTypeNoPerSourceEngine);
            Assert.IsTrue(plan.StockGettersRequireStockShapedCard);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWZButtonsAndResetsState()
        {
            var root = new GameObject("WaveWZRoot");
            try
            {
                var trade = BuildWaveWZTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindRuleSampleSidecarRules);
                Assert.AreEqual("mind_rule_sample_sidecar_rules_ready", panels.LatestMindRuleSampleSidecarRules.Status);
                Assert.IsNotNull(panels.LatestMindCanonicalCardSchemaRules);
                Assert.AreEqual("mind_canonical_card_schema_rules_ready", panels.LatestMindCanonicalCardSchemaRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_smp_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_smp_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_smp_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_crd_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_crd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_crd_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+core",
                        "+minds",
                        "+sortie/plans",
                        "+tv"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindRuleSampleSidecarRules);
                Assert.IsNull(panels.LatestMindCanonicalCardSchemaRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_smp_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_crd_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
