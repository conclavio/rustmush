using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZF (PR 297): Economy Config Caps &amp; Declared Cadences + Post-Commit Event Observer Seam Rules.
    /// </summary>
    public sealed class TacSimWaveZFEconomyConfigLimitsAndEventObserverTests
    {
        private static TacSimTradeAndShipState BuildWaveZFTradeFixture(string venue = "ceres")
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
                    ""name"": ""MV Horizon"",
                    ""status"": ""docked"",
                    ""location"": ""{venue}"",
                    ""cargo_used_kg"": 0,
                    ""cargo_cap_kg"": 10000
                }}
            }}"));
            return trade;
        }

        [Test]
        public void BuildEconomyConfigLimitsRulesAdvisor_ExposesLiveMintCapAndDeclaredCadenceBounds()
        {
            var plan = TacSimEconomyParsers.BuildEconomyConfigLimitsRulesAdvisor(null);
            Assert.AreEqual("economy_config_limits_rules_ready", plan.Status);
            Assert.AreEqual(50000, plan.DefaultMintObligationCapMajor);
            Assert.AreEqual(32, plan.MaxDeclaredCadences);
            Assert.AreEqual(32, plan.MaxCadenceNameBytes);
            Assert.AreEqual(3, plan.DefaultCatchUp);
            Assert.AreEqual(8, plan.MaxCatchUpCap);
            Assert.AreEqual(2, plan.DeclaredClockSourcesCount);
            Assert.IsTrue(plan.MintCapReadLiveAtEverySettlement);
            Assert.IsTrue(plan.WholeTableValidatedRefusesStartOnInvalidOr33rd);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void BuildEconomyEventObserverRulesAdvisor_ExposesPostCommitDepthCapAndDropGuard()
        {
            var plan = TacSimEconomyParsers.BuildEconomyEventObserverRulesAdvisor(null);
            Assert.AreEqual("economy_event_observer_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.MaxObserverDepth);
            Assert.IsTrue(plan.EventsCarryIdsAndKindsOnlyNoAmountsOrCause);
            Assert.IsTrue(plan.EmittedPostCommitAfterDurableAckGate);
            Assert.IsTrue(plan.ObserverTableFrozenAtWiring);
            Assert.IsTrue(plan.DropGuardRestoresDepthCounterEvenOnPanic);
            Assert.IsTrue(plan.DepthCapDropOpensDedupedLevel2Page);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WaveZFCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZFPanelsTest");
            try
            {
                var trade = BuildWaveZFTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyConfigLimitsRules);
                Assert.AreEqual("economy_config_limits_rules_ready", panels.LatestEconomyConfigLimitsRules.Status);
                Assert.IsNotNull(panels.LatestEconomyEventObserverRules);
                Assert.AreEqual("economy_event_observer_rules_ready", panels.LatestEconomyEventObserverRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_cfg_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_cfg_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_cfg_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_obs_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_obs_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_obs_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+coop",
                        "+market",
                        "+credit",
                        "+market",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyConfigLimitsRules);
                Assert.IsNull(panels.LatestEconomyEventObserverRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_cfg_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_obs_credit", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
