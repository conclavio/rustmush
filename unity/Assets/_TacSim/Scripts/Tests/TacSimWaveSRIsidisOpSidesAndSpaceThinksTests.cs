using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SR (PR 127): Isidis Operation Carrier Sides + Space Mind Think-Pool Fallback & Determinism.
    /// </summary>
    public sealed class TacSimWaveSRIsidisOpSidesAndSpaceThinksTests
    {
        private static TacSimTradeAndShipState BuildWaveSRTradeFixture(string venue = "ceres")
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
        public void IsidisOpSidesAdvisor_ReportsWindowPathsAndDualSideNeutrality()
        {
            var sides = TacSimEconomyParsers.BuildIsidisOpSidesRulesAdvisor(BuildWaveSRTradeFixture());
            Assert.AreEqual("op_sides_rules_ready", sides.Status);
            Assert.AreEqual(2, sides.SideAttributionPathsCount);
            Assert.IsTrue(sides.RequiresRunningPhaseAndCarrierTarget);
            Assert.IsTrue(sides.DualSideHullFliesForNone);
            Assert.IsTrue(sides.OpposingSidesHostileWithBreakOff);
            Assert.AreEqual(3, sides.Rules.Count);
            Assert.AreEqual("+chart", sides.CheckChartCommand);
            Assert.AreEqual("+ship", sides.CheckShipCommand);
            Assert.AreEqual("+market", sides.CheckMarketCommand);
        }

        [Test]
        public void SpaceThinkPoolAdvisor_ReportsOwnersSeatRolesFallbacksAndCaches()
        {
            var thinks = TacSimEconomyParsers.BuildSpaceThinkPoolRulesAdvisor(BuildWaveSRTradeFixture());
            Assert.AreEqual("space_thinks_rules_ready", thinks.Status);
            Assert.AreEqual(3, thinks.OwnerClassesCount);
            Assert.AreEqual(5, thinks.ThinkerSeatRolesCount);
            Assert.AreEqual(3, thinks.BackupFallbackSourcesCount);
            Assert.AreEqual(5, thinks.HeldWarnTicks);
            Assert.AreEqual(256, thinks.MaxCachedRunners);
            Assert.AreEqual(512, thinks.MaxCachedSealedMinds);
            Assert.IsTrue(thinks.LateStepHeldDeterministic);
            Assert.AreEqual(3, thinks.Rules.Count);
            Assert.AreEqual("+minds", thinks.CheckMindsCommand);
            Assert.AreEqual("+core", thinks.CheckCoreCommand);
            Assert.AreEqual("+ship", thinks.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSRButtonsAndResetsState()
        {
            var root = new GameObject("WaveSRRoot");
            try
            {
                var trade = BuildWaveSRTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestIsidisOpSidesRules);
                Assert.AreEqual("op_sides_rules_ready", panels.LatestIsidisOpSidesRules.Status);
                Assert.IsNotNull(panels.LatestSpaceThinkPoolRules);
                Assert.AreEqual("space_thinks_rules_ready", panels.LatestSpaceThinkPoolRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("op_sides_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("op_sides_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("op_sides_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_thinks_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_thinks_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_thinks_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart",
                        "+ship",
                        "+market",
                        "+minds",
                        "+core",
                        "+ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestIsidisOpSidesRules);
                Assert.IsNull(panels.LatestSpaceThinkPoolRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
