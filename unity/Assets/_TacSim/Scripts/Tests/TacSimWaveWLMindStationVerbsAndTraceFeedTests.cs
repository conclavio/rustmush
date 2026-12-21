using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WL (PR 225): Scripted Mind Station Verbs + Source-Free arena.mind Trace Feed.
    /// </summary>
    public sealed class TacSimWaveWLMindStationVerbsAndTraceFeedTests
    {
        private static TacSimTradeAndShipState BuildWaveWLTradeFixture(string venue = "ceres")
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
        public void MindStationVerbsRulesAdvisor_ExposesChannelsIntentCapWeaponBoundsAndRefusals()
        {
            var plan = TacSimEconomyParsers.BuildMindStationVerbsRulesAdvisor(BuildWaveWLTradeFixture());

            Assert.AreEqual("mind_station_verbs_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.StationChannelsCount);
            Assert.AreEqual(16, plan.MaxIntentsPerThink);
            Assert.AreEqual(64, plan.MaxWeaponIdBytes);
            Assert.AreEqual(1000, plan.ArmPermilleMax);
            Assert.IsTrue(plan.NoOrderReleasePlaceBoardOrExitVerbs);
            Assert.IsTrue(plan.UngrantedFireWritesTraceAndNeverFaults);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void MindTraceFeedRulesAdvisor_ExposesFollowersPayloadCapThinksAndConnectionBinding()
        {
            var plan = TacSimEconomyParsers.BuildMindTraceFeedRulesAdvisor(BuildWaveWLTradeFixture());

            Assert.AreEqual("mind_trace_feed_rules_ready", plan.Status);
            Assert.AreEqual(4096, plan.MaxFollowers);
            Assert.AreEqual(61440, plan.MaxPayloadBytes);
            Assert.AreEqual(64, plan.MaxThinksPerRead);
            Assert.IsTrue(plan.Sha256WatermarkSkipsUnchangedJson);
            Assert.IsTrue(plan.NewestFirstPackingCountsOmittedThinks);
            Assert.IsTrue(plan.ConnectionBoundBypassResumeRing);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWLButtonsAndResetsState()
        {
            var root = new GameObject("WaveWLRoot");
            try
            {
                var trade = BuildWaveWLTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindStationVerbsRules);
                Assert.AreEqual("mind_station_verbs_rules_ready", panels.LatestMindStationVerbsRules.Status);
                Assert.IsNotNull(panels.LatestMindTraceFeedRules);
                Assert.AreEqual("mind_trace_feed_rules_ready", panels.LatestMindTraceFeedRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_stn_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_stn_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_stn_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_trc_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_trc_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_trc_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+ship",
                        "+minds",
                        "+sortie/plans",
                        "+ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindStationVerbsRules);
                Assert.IsNull(panels.LatestMindTraceFeedRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_stn_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_trc_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
