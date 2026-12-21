using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WO (PR 228): Arena Mind Seam Lifecycle + Standard Doctrine Stock Card Sliders.
    /// </summary>
    public sealed class TacSimWaveWOArenaMindSeamAndStockCardTests
    {
        private static TacSimTradeAndShipState BuildWaveWOTradeFixture(string venue = "ceres")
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
        public void ArenaMindSeamLifecycleRulesAdvisor_ExposesCadenceBuffersStrikesAndSnapshotSeam()
        {
            var plan = TacSimEconomyParsers.BuildArenaMindSeamLifecycleRulesAdvisor(BuildWaveWOTradeFixture());

            Assert.AreEqual("arena_mind_seam_lifecycle_rules_ready", plan.Status);
            Assert.AreEqual(1000, plan.StockThinkIntervalMs);
            Assert.AreEqual(16, plan.MindNoticeBufferCapacity);
            Assert.AreEqual(16, plan.MaxIntentsPerThink);
            Assert.AreEqual(3, plan.StrikesToDropToDoctrine);
            Assert.IsTrue(plan.CollectedAtTickSettledNextSubstep);
            Assert.IsTrue(plan.PendingAnswerPersistedInSnapshot);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void ArenaStockCardSliderRulesAdvisor_ExposesPresetsReadBackMinOddsAndCarriedSliders()
        {
            var plan = TacSimEconomyParsers.BuildArenaStockCardSliderRulesAdvisor(BuildWaveWOTradeFixture());

            Assert.AreEqual("arena_stock_card_slider_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.NamedPresetsCount);
            Assert.AreEqual(5, plan.ReadBackSectionsCount);
            Assert.AreEqual(350, plan.LineDefaultMinOddsPermille);
            Assert.AreEqual(11, plan.CarriedM2SlidersCount);
            Assert.IsTrue(plan.RefusedNeverClamped);
            Assert.IsTrue(plan.LinePresetAnchorsReflexConfig);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWOButtonsAndResetsState()
        {
            var root = new GameObject("WaveWORoot");
            try
            {
                var trade = BuildWaveWOTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestArenaMindSeamLifecycleRules);
                Assert.AreEqual("arena_mind_seam_lifecycle_rules_ready", panels.LatestArenaMindSeamLifecycleRules.Status);
                Assert.IsNotNull(panels.LatestArenaStockCardSliderRules);
                Assert.AreEqual("arena_stock_card_slider_rules_ready", panels.LatestArenaStockCardSliderRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_mnd_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_mnd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_mnd_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_crd_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_crd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_crd_tv", string.Empty));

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
                Assert.IsNull(panels.LatestArenaMindSeamLifecycleRules);
                Assert.IsNull(panels.LatestArenaStockCardSliderRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("arn_mnd_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("arn_crd_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
