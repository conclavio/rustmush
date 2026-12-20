using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SQ (PR 126): Arena 5-Step Sensor/ECM Mesh + Control Epochs & Continuous-vs-Discrete Intents.
    /// </summary>
    public sealed class TacSimWaveSQSensorMeshAndControlIntentsTests
    {
        private static TacSimTradeAndShipState BuildWaveSQTradeFixture(string venue = "ceres")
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
        public void SensorEcmMeshAdvisor_ReportsFiveStepsAttenuationAndColdOptics()
        {
            var sensor = TacSimEconomyParsers.BuildSensorEcmMeshRulesAdvisor(BuildWaveSQTradeFixture());
            Assert.AreEqual("sensor_mesh_rules_ready", sensor.Status);
            Assert.AreEqual(5, sensor.SensorPassStepsCount);
            Assert.AreEqual(1000, sensor.FullSignaturePermille);
            Assert.AreEqual(25, sensor.LightWoodsAttenuation);
            Assert.AreEqual(60, sensor.HeavyWoodsAttenuation);
            Assert.IsTrue(sensor.OpticsWorkWithoutPower);
            Assert.IsTrue(sensor.EccmInverseNeverBeatsUnjammed);
            Assert.AreEqual(3, sensor.Rules.Count);
            Assert.AreEqual("+bay ship", sensor.CheckBayCommand);
            Assert.AreEqual("+minds", sensor.CheckMindsCommand);
            Assert.AreEqual("+tv", sensor.CheckTvCommand);
        }

        [Test]
        public void ArenaControlIntentAdvisor_ReportsEpochsLatestWinsAndLinkdeadSplit()
        {
            var intent = TacSimEconomyParsers.BuildArenaControlIntentRulesAdvisor(BuildWaveSQTradeFixture());
            Assert.AreEqual("arena_intent_rules_ready", intent.Status);
            Assert.AreEqual(3, intent.ControlStatesCount);
            Assert.IsTrue(intent.ContinuousOrdersLatestWins);
            Assert.IsTrue(intent.EpochRaisePurgesStaleIntents);
            Assert.IsTrue(intent.LinkdeadKeepsContinuousBlocksDiscrete);
            Assert.IsTrue(intent.OrdersOnlyApplyToMachines);
            Assert.AreEqual(3, intent.Rules.Count);
            Assert.AreEqual("+minds", intent.CheckMindsCommand);
            Assert.AreEqual("+bay ship", intent.CheckBayCommand);
            Assert.AreEqual("+core", intent.CheckCoreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSQButtonsAndResetsState()
        {
            var root = new GameObject("WaveSQRoot");
            try
            {
                var trade = BuildWaveSQTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSensorEcmMeshRules);
                Assert.AreEqual("sensor_mesh_rules_ready", panels.LatestSensorEcmMeshRules.Status);
                Assert.IsNotNull(panels.LatestArenaControlIntentRules);
                Assert.AreEqual("arena_intent_rules_ready", panels.LatestArenaControlIntentRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sensor_mesh_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sensor_mesh_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("sensor_mesh_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_intent_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_intent_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_intent_core", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+minds",
                        "+tv",
                        "+minds",
                        "+bay ship",
                        "+core"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSensorEcmMeshRules);
                Assert.IsNull(panels.LatestArenaControlIntentRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
