using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SK (PR 120): Surface Rig Mind Dispatch Sealing + Excursion Timings, Caps & Umbilical Charge.
    /// </summary>
    public sealed class TacSimWaveSKRigMindDispatchAndExcursionTests
    {
        private static TacSimTradeAndShipState BuildWaveSKTradeFixture(string venue = "ceres")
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
        public void RigMindDispatchAdvisor_ReportsWordCapDraftGateAndRomFallback()
        {
            var mind = TacSimEconomyParsers.BuildRigMindDispatchRulesAdvisor(BuildWaveSKTradeFixture());
            Assert.AreEqual("rig_mind_dispatch_ready", mind.Status);
            Assert.AreEqual(96, mind.MaxMindWordBytes);
            Assert.IsTrue(mind.GovernedCoreRefusesUnfiledDrafts);
            Assert.IsTrue(mind.LapsedOrRevokedFallsToRom);
            Assert.IsTrue(mind.PendingTransferRefusesSeal);
            Assert.IsTrue(mind.ChecksSeatsAndHullAuthorityAtGo);
            Assert.AreEqual(3, mind.Rules.Count);
            Assert.AreEqual("+tv", mind.CheckTvCommand);
            Assert.AreEqual("+minds", mind.CheckMindsCommand);
            Assert.AreEqual("+core", mind.CheckCoreCommand);
        }

        [Test]
        public void RigExcursionAdvisor_ReportsTimingsCapsWaypointsAndReserveExemption()
        {
            var exc = TacSimEconomyParsers.BuildRigExcursionRulesAdvisor(BuildWaveSKTradeFixture());
            Assert.AreEqual("rig_excursion_rules_ready", exc.Status);
            Assert.AreEqual(300, exc.LaunchAndRecoverIcSecs);
            Assert.AreEqual(600, exc.UnloadIcSecs);
            Assert.AreEqual(0, exc.DumpIcSecs);
            Assert.AreEqual(4, exc.MaxExcursionsPerOperator);
            Assert.AreEqual(1024, exc.MaxExcursionsWorld);
            Assert.AreEqual(8, exc.ClosedActKindsCount);
            Assert.AreEqual(32, exc.MaxLegWaypointsStandard);
            Assert.AreEqual(64, exc.MaxLegWaypointsWide);
            Assert.AreEqual(16, exc.MaxTvLogLines);
            Assert.IsTrue(exc.FivePercentReserveRecoverExempt);
            Assert.AreEqual(3, exc.Rules.Count);
            Assert.AreEqual("+tv", exc.CheckTvCommand);
            Assert.AreEqual("+chart/ground", exc.CheckGroundChartCommand);
            Assert.AreEqual("+sortie/crew", exc.CheckCrewCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSKButtonsAndResetsState()
        {
            var root = new GameObject("WaveSKRoot");
            try
            {
                var trade = BuildWaveSKTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRigMindDispatchRules);
                Assert.AreEqual("rig_mind_dispatch_ready", panels.LatestRigMindDispatchRules.Status);
                Assert.IsNotNull(panels.LatestRigExcursionRules);
                Assert.AreEqual("rig_excursion_rules_ready", panels.LatestRigExcursionRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_mind_seal_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_mind_seal_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_mind_seal_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_excur_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_excur_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_excur_crew", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+minds",
                        "+core",
                        "+tv",
                        "+chart/ground",
                        "+sortie/crew"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRigMindDispatchRules);
                Assert.IsNull(panels.LatestRigExcursionRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
