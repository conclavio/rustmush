using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UO (PR 176): Field Own-Sensor Contact Testimony + Verified Private Mind Replay.
    /// </summary>
    public sealed class TacSimWaveUOFieldOwnSensorTestimonyAndMindVerifiedResimulationTests
    {
        private static TacSimTradeAndShipState BuildWaveUOTradeFixture(string venue = "ceres")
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
        public void FieldOwnSensorTestimonyAdvisor_ReportsOwnDrawProvenanceAdmissionAttributionAndPerChunkPersistence()
        {
            var tst = TacSimEconomyParsers.BuildFieldOwnSensorTestimonyRulesAdvisor(BuildWaveUOTradeFixture());
            Assert.AreEqual("field_own_sensor_testimony_rules_ready", tst.Status);
            Assert.IsTrue(tst.RequiresOwnSensorClassifyDrawLabel);
            Assert.IsTrue(tst.MeshSharesAndDetectedBlipsEarnNothing);
            Assert.IsTrue(tst.CreditsAdmissionPilotElsePartyLeader);
            Assert.IsTrue(tst.MidFieldBoarderEarnsFromNextAdmission);
            Assert.IsTrue(tst.PersistsPerChunkLosingAtMostUnshippedTail);
            Assert.AreEqual(3, tst.Rules.Count);
            Assert.AreEqual("+sortie/plans", tst.CheckPlansCommand);
            Assert.AreEqual("+tv", tst.CheckTvCommand);
            Assert.AreEqual("+minds", tst.CheckMindsCommand);
        }

        [Test]
        public void MindVerifiedResimulationAdvisor_ReportsFivePartStampArtifactDomainHermeticReplayAndSettledFork()
        {
            var rsm = TacSimEconomyParsers.BuildMindVerifiedResimulationRulesAdvisor(BuildWaveUOTradeFixture());
            Assert.AreEqual("mind_verified_resimulation_rules_ready", rsm.Status);
            Assert.AreEqual(5, rsm.EngineStampComponentsCount);
            Assert.AreEqual("tacsim-tape-artifact-v1", rsm.ArtifactHashDomain);
            Assert.IsTrue(rsm.RejectsExtraTailChunksAndEngineDrift);
            Assert.IsTrue(rsm.HidesArenaDuringPartialPulseAndForksSettledOnly);
            Assert.IsTrue(rsm.NeverTouchesLiveWorldProviderHullOrLlm);
            Assert.AreEqual(3, rsm.Rules.Count);
            Assert.AreEqual("+minds", rsm.CheckMindsCommand);
            Assert.AreEqual("+core", rsm.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", rsm.CheckPlansCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUOButtonsAndResetsState()
        {
            var root = new GameObject("WaveUORoot");
            try
            {
                var trade = BuildWaveUOTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFieldOwnSensorTestimonyRules);
                Assert.AreEqual("field_own_sensor_testimony_rules_ready", panels.LatestFieldOwnSensorTestimonyRules.Status);
                Assert.IsNotNull(panels.LatestMindVerifiedResimulationRules);
                Assert.AreEqual("mind_verified_resimulation_rules_ready", panels.LatestMindVerifiedResimulationRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_tst_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_tst_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_tst_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_rsm_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_rsm_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_rsm_plans", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+tv",
                        "+minds",
                        "+minds",
                        "+core",
                        "+sortie/plans",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFieldOwnSensorTestimonyRules);
                Assert.IsNull(panels.LatestMindVerifiedResimulationRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
