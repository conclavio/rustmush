using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XE (PR 244 — 1,550+ Unity CI Milestone): Mind Holdings Seam + Arena Definition Geometry Seam.
    /// </summary>
    public sealed class TacSimWaveXEMindHoldingsAndArenaDefinitionTests
    {
        private static TacSimTradeAndShipState BuildWaveXETradeFixture(string venue = "ceres")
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
        public void MindHoldingsSeamRulesAdvisor_ExposesCharacterScopeSixPresetsDraftPrefixAndCheckout()
        {
            var plan = TacSimEconomyParsers.BuildMindHoldingsSeamRulesAdvisor(BuildWaveXETradeFixture());

            Assert.AreEqual("match_mind_holdings_seam_rules_ready", plan.Status);
            Assert.AreEqual(6, plan.DefaultDoctrinePresetsCount);
            Assert.IsTrue(plan.KeyedByBoardingCharacterNeverAccount);
            Assert.IsTrue(plan.DraftPrefixDisambiguatesSavedMinds);
            Assert.IsTrue(plan.LobbyRecordsChoiceCheckoutResolvesAndSeals);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void ArenaDefinitionSeamRulesAdvisor_ExposesWindowGeometryEntryDepthAndStrictAtlasGuard()
        {
            var plan = TacSimEconomyParsers.BuildArenaDefinitionSeamRulesAdvisor(BuildWaveXETradeFixture());

            Assert.AreEqual("match_arena_definition_seam_rules_ready", plan.Status);
            Assert.AreEqual(256, plan.DefaultWindowCells);
            Assert.AreEqual(1000, plan.ArenaCellCentimeters);
            Assert.AreEqual(8, plan.EntryZoneDepthCells);
            Assert.IsTrue(plan.MissingPackAtlasRefusesNeverSubstitutesFlat);
            Assert.IsTrue(plan.StandInFallbackAnswersOnlyTwoStockIds);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+chart/ground", plan.CheckChartCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXEButtonsAndResetsState()
        {
            var root = new GameObject("WaveXERoot");
            try
            {
                var trade = BuildWaveXETradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindHoldingsSeamRules);
                Assert.AreEqual("match_mind_holdings_seam_rules_ready", panels.LatestMindHoldingsSeamRules.Status);
                Assert.IsNotNull(panels.LatestArenaDefinitionSeamRules);
                Assert.AreEqual("match_arena_definition_seam_rules_ready", panels.LatestArenaDefinitionSeamRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_hld_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_hld_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_hld_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_def_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_def_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mch_def_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+core",
                        "+chart/ground",
                        "+tv",
                        "+sortie/plans"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindHoldingsSeamRules);
                Assert.IsNull(panels.LatestArenaDefinitionSeamRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mch_hld_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mch_def_chart", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
