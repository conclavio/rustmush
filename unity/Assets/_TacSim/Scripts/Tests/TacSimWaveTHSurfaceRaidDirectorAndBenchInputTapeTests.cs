using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TH (PR 143): Surface Raid Director Triggers &amp; Withdrawal + Deterministic Bench Input Tape.
    /// </summary>
    public sealed class TacSimWaveTHSurfaceRaidDirectorAndBenchInputTapeTests
    {
        private static TacSimTradeAndShipState BuildWaveTHTradeFixture(string venue = "ceres")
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
        public void SurfaceRaidDirectorAdvisor_ReportsLandingConditionsPermanentAttritionAndWithdraw()
        {
            var raid = TacSimEconomyParsers.BuildSurfaceRaidDirectorRulesAdvisor(BuildWaveTHTradeFixture());
            Assert.AreEqual("surface_raid_director_rules_ready", raid.Status);
            Assert.AreEqual(4, raid.RaidLandingConditionsCount);
            Assert.AreEqual(3, raid.RaidWithdrawalTriggersCount);
            Assert.IsTrue(raid.RaiderLossesArePermanentNoRespawn);
            Assert.IsTrue(raid.LandingBroadcastHidesRaiderIdentity);
            Assert.IsTrue(raid.NeverTouchesStaffLaunchedRaids);
            Assert.AreEqual(3, raid.Rules.Count);
            Assert.AreEqual("+chart/ground", raid.CheckGroundChartCommand);
            Assert.AreEqual("+tv", raid.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", raid.CheckSortiePlansCommand);
        }

        [Test]
        public void BenchInputTapeAdvisor_ReportsFormatEngineTagBoundsAndTrueMindReplay()
        {
            var tape = TacSimEconomyParsers.BuildBenchInputTapeRulesAdvisor(BuildWaveTHTradeFixture());
            Assert.AreEqual("bench_input_tape_rules_ready", tape.Status);
            Assert.AreEqual(2, tape.TapeFormatVersion);
            Assert.AreEqual("tacsim-engine-cc3-v1", tape.ReplayEngineTag);
            Assert.AreEqual(64, tape.DefaultMaxMiB);
            Assert.AreEqual(8192, tape.MaxChunks);
            Assert.AreEqual(250000, tape.MaxEvents);
            Assert.AreEqual(4096, tape.MaxWitnesses);
            Assert.IsTrue(tape.NeverFeedsRecordedMindOutputAsInput);
            Assert.IsTrue(tape.TapeCursorExcludedFromStateHash);
            Assert.AreEqual(3, tape.Rules.Count);
            Assert.AreEqual("+minds", tape.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", tape.CheckSortiePlansCommand);
            Assert.AreEqual("+core", tape.CheckCoreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTHButtonsAndResetsState()
        {
            var root = new GameObject("WaveTHRoot");
            try
            {
                var trade = BuildWaveTHTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSurfaceRaidDirectorRules);
                Assert.AreEqual("surface_raid_director_rules_ready", panels.LatestSurfaceRaidDirectorRules.Status);
                Assert.IsNotNull(panels.LatestBenchInputTapeRules);
                Assert.AreEqual("bench_input_tape_rules_ready", panels.LatestBenchInputTapeRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("raid_dir_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("raid_dir_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("raid_dir_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("in_tape_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("in_tape_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("in_tape_core", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+tv",
                        "+sortie/plans",
                        "+minds",
                        "+sortie/plans",
                        "+core"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSurfaceRaidDirectorRules);
                Assert.IsNull(panels.LatestBenchInputTapeRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
