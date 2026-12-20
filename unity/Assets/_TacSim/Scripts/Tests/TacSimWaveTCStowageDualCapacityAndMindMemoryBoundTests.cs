using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TC (PR 138): Dual-Measure Stowage Capacity Function + Bounded Mind Memory &amp; Class Retention.
    /// </summary>
    public sealed class TacSimWaveTCStowageDualCapacityAndMindMemoryBoundTests
    {
        private static TacSimTradeAndShipState BuildWaveTCTradeFixture(string venue = "ceres")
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
        public void StowageDualCapacityAdvisor_ReportsDualMeasuresTriStateAndTruncatedDisplay()
        {
            var cap = TacSimEconomyParsers.BuildStowageDualCapacityRulesAdvisor(BuildWaveTCTradeFixture());
            Assert.AreEqual("stowage_dual_capacity_rules_ready", cap.Status);
            Assert.AreEqual(2, cap.HoldLimitedMeasuresCount);
            Assert.AreEqual(3, cap.AdmissionOutcomesCount);
            Assert.IsTrue(cap.MassAndPackedVolumeNeverCollapsed);
            Assert.IsTrue(cap.VolumeDisplayTruncatesNeverRoundsUp);
            Assert.IsTrue(cap.CheckedU64ArithmeticNoFloatDrift);
            Assert.AreEqual(3, cap.Rules.Count);
            Assert.AreEqual("+ship", cap.CheckShipCommand);
            Assert.AreEqual("+market", cap.CheckMarketCommand);
            Assert.AreEqual("+bay ship", cap.CheckBayCommand);
        }

        [Test]
        public void MindMemoryBoundAdvisor_ReportsPreAllocBoundRecordCapAndDegradedKeyRetention()
        {
            var mem = TacSimEconomyParsers.BuildMindMemoryBoundRulesAdvisor(BuildWaveTCTradeFixture());
            Assert.AreEqual("mind_memory_bound_rules_ready", mem.Status);
            Assert.AreEqual(256, mem.RigRecordMemoryMaxKiB);
            Assert.IsTrue(mem.BoundedBeforeAllocation);
            Assert.IsTrue(mem.NeverRunMindIsEmptyNotJsonBraces);
            Assert.IsTrue(mem.DegradedMindLawfullyRetainsEarlierKeys);
            Assert.IsTrue(mem.NonCanonicalMemoryRejected);
            Assert.AreEqual(3, mem.Rules.Count);
            Assert.AreEqual("+minds", mem.CheckMindsCommand);
            Assert.AreEqual("+core", mem.CheckCoreCommand);
            Assert.AreEqual("+tv", mem.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTCButtonsAndResetsState()
        {
            var root = new GameObject("WaveTCRoot");
            try
            {
                var trade = BuildWaveTCTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestStowageDualCapacityRules);
                Assert.AreEqual("stowage_dual_capacity_rules_ready", panels.LatestStowageDualCapacityRules.Status);
                Assert.IsNotNull(panels.LatestMindMemoryBoundRules);
                Assert.AreEqual("mind_memory_bound_rules_ready", panels.LatestMindMemoryBoundRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cap_dual_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cap_dual_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cap_dual_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mem_bnd_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mem_bnd_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mem_bnd_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+market",
                        "+bay ship",
                        "+minds",
                        "+core",
                        "+tv"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestStowageDualCapacityRules);
                Assert.IsNull(panels.LatestMindMemoryBoundRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
