using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SS (PR 128): Surface Field Tow & Yielded Escort + Hull Retrieval Contracts & Tycho Floor.
    /// </summary>
    public sealed class TacSimWaveSSFieldTowAndRetrievalContractTests
    {
        private static TacSimTradeAndShipState BuildWaveSSTradeFixture(string venue = "ceres")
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
        public void SurfaceFieldTowAdvisor_ReportsReachTonnageYieldedEscortAndFieldLoad()
        {
            var tow = TacSimEconomyParsers.BuildSurfaceFieldTowRulesAdvisor(BuildWaveSSTradeFixture());
            Assert.AreEqual("field_tow_rules_ready", tow.Status);
            Assert.AreEqual(1500, tow.TowReachCm);
            Assert.AreEqual(64, tow.MaxTowActsPerSite);
            Assert.AreEqual(5, tow.TowVerbsCount);
            Assert.AreEqual(2, tow.TowTonnageCapMultiplier);
            Assert.IsTrue(tow.YieldedHullEscortsSelfDrives);
            Assert.IsTrue(tow.InTowRestrictsToDriveLoadRelease);
            Assert.AreEqual(3, tow.Rules.Count);
            Assert.AreEqual("+tv", tow.CheckTvCommand);
            Assert.AreEqual("+salvage", tow.CheckSalvageCommand);
            Assert.AreEqual("+chart/ground", tow.CheckGroundChartCommand);
        }

        [Test]
        public void RetrievalContractAdvisor_ReportsWindowsTychoFloorAndHandovers()
        {
            var ret = TacSimEconomyParsers.BuildRetrievalContractRulesAdvisor(BuildWaveSSTradeFixture());
            Assert.AreEqual("retrieval_job_rules_ready", ret.Status);
            Assert.AreEqual(28, ret.AcceptWindowIcDays);
            Assert.AreEqual(28, ret.PerformWindowIcDays);
            Assert.AreEqual(365, ret.MaxConfigWindowIcDays);
            Assert.AreEqual(28, ret.DebtGraceIcDays);
            Assert.AreEqual(4, ret.HandoverModesCount);
            Assert.IsTrue(ret.TychoQuoteIsPostingFloor);
            Assert.IsTrue(ret.RetrievalCustodyNotSalvageClaim);
            Assert.AreEqual(3, ret.Rules.Count);
            Assert.AreEqual("+salvage", ret.CheckSalvageCommand);
            Assert.AreEqual("+market", ret.CheckMarketCommand);
            Assert.AreEqual("+tv", ret.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSSButtonsAndResetsState()
        {
            var root = new GameObject("WaveSSRoot");
            try
            {
                var trade = BuildWaveSSTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSurfaceFieldTowRules);
                Assert.AreEqual("field_tow_rules_ready", panels.LatestSurfaceFieldTowRules.Status);
                Assert.IsNotNull(panels.LatestRetrievalContractRules);
                Assert.AreEqual("retrieval_job_rules_ready", panels.LatestRetrievalContractRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("field_tow_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("field_tow_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("field_tow_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("retrieval_job_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("retrieval_job_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("retrieval_job_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+salvage",
                        "+chart/ground",
                        "+salvage",
                        "+market",
                        "+tv"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSurfaceFieldTowRules);
                Assert.IsNull(panels.LatestRetrievalContractRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
