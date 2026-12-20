using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VH (PR 195 MILESTONE): Native Station-Rule Grammar + Jammed/Damaged Part Effects.
    /// </summary>
    public sealed class TacSimWaveVHStationRuleGrammarAndPartEffectsTests
    {
        private static TacSimTradeAndShipState BuildWaveVHTradeFixture(string venue = "ceres")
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
        public void NativeStationRuleGrammarAdvisor_ReportsBoundsSixSlotsFiveSelectorsAndCompactFloorRefusal()
        {
            var rul = TacSimEconomyParsers.BuildNativeStationRuleGrammarRulesAdvisor(BuildWaveVHTradeFixture());
            Assert.AreEqual("native_station_rule_grammar_rules_ready", rul.Status);
            Assert.AreEqual(4, rul.MaxRuleTerms);
            Assert.AreEqual(1024, rul.MaxRuleBytes);
            Assert.AreEqual(10000, rul.MaxRuleRangeMeters);
            Assert.AreEqual(6, rul.MaxRuleSlot);
            Assert.AreEqual(5, rul.LockSelectorsCount);
            Assert.IsTrue(rul.RefusesBelowCompactFloorNeverSilentlyClamps);
            Assert.AreEqual(3, rul.Rules.Count);
            Assert.AreEqual("+sortie/plans", rul.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", rul.CheckMindsCommand);
            Assert.AreEqual("+core", rul.CheckCoreCommand);
        }

        [Test]
        public void JammedDamagedPartEffectsAdvisor_ReportsSixSubsystemsNonCompoundingScalingAndRelayCapability()
        {
            var efx = TacSimEconomyParsers.BuildJammedDamagedPartEffectsRulesAdvisor(BuildWaveVHTradeFixture());
            Assert.AreEqual("jammed_damaged_part_effects_rules_ready", efx.Status);
            Assert.AreEqual(6, efx.DerivedSubsystemsCount);
            Assert.IsTrue(efx.JammedOfflineUntilUnjammed);
            Assert.IsTrue(efx.DamagedDegradesFromAuthoredNeverCompounds);
            Assert.IsTrue(efx.WreckRestoresNothing);
            Assert.AreEqual("tacsim.relay.mobile", efx.RelayCapabilityId);
            Assert.AreEqual(3, efx.Rules.Count);
            Assert.AreEqual("+bay ship", efx.CheckBayCommand);
            Assert.AreEqual("+sortie/plans", efx.CheckSortiePlansCommand);
            Assert.AreEqual("+tv", efx.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVHButtonsAndResetsState()
        {
            var root = new GameObject("WaveVHRoot");
            try
            {
                var trade = BuildWaveVHTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestNativeStationRuleGrammarRules);
                Assert.AreEqual("native_station_rule_grammar_rules_ready", panels.LatestNativeStationRuleGrammarRules.Status);
                Assert.IsNotNull(panels.LatestJammedDamagedPartEffectsRules);
                Assert.AreEqual("jammed_damaged_part_effects_rules_ready", panels.LatestJammedDamagedPartEffectsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_rul_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_rul_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arn_rul_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_efx_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_efx_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_efx_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+minds",
                        "+core",
                        "+bay ship",
                        "+sortie/plans",
                        "+tv",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestNativeStationRuleGrammarRules);
                Assert.IsNull(panels.LatestJammedDamagedPartEffectsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
