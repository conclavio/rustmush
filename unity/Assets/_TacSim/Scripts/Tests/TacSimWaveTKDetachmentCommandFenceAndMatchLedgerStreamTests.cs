using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TK (PR 146): Fenced Detachment Command Authority + Streamed 16 KiB Match Ledger Bounds.
    /// </summary>
    public sealed class TacSimWaveTKDetachmentCommandFenceAndMatchLedgerStreamTests
    {
        private static TacSimTradeAndShipState BuildWaveTKTradeFixture(string venue = "ceres")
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
        public void DetachmentCommandFenceAdvisor_ReportsMonotonicEpochsNoTtlAndThirtyTwoByteIds()
        {
            var det = TacSimEconomyParsers.BuildDetachmentCommandFenceRulesAdvisor(BuildWaveTKTradeFixture());
            Assert.AreEqual("detachment_command_fence_rules_ready", det.Status);
            Assert.AreEqual(32, det.MaxOrderIdentityBytes);
            Assert.IsTrue(det.StandingOrdersNeedNoPeriodicRenewal);
            Assert.IsTrue(det.LeaderlessSuccessionRetainsObjective);
            Assert.IsTrue(det.EpochsIndependentOfHelmSurviveAsTombstones);
            Assert.IsTrue(det.SquadIdsMetadataOnlyNoAuthority);
            Assert.AreEqual(3, det.Rules.Count);
            Assert.AreEqual("+sortie/plans", det.CheckSortiePlansCommand);
            Assert.AreEqual("+sortie/crew", det.CheckSortieCrewCommand);
            Assert.AreEqual("+minds", det.CheckMindsCommand);
        }

        [Test]
        public void MatchLedgerStreamAdvisor_ReportsSixteenKiBChunksBoundsAndThirtyFiveKinds()
        {
            var ldg = TacSimEconomyParsers.BuildMatchLedgerStreamRulesAdvisor(BuildWaveTKTradeFixture());
            Assert.AreEqual("match_ledger_stream_rules_ready", ldg.Status);
            Assert.AreEqual(16384, ldg.ChunkBytes);
            Assert.AreEqual(90, ldg.SummaryCutoffPercent);
            Assert.AreEqual(100, ldg.TimeoutCapPercent);
            Assert.AreEqual(35, ldg.EventKindsCount);
            Assert.IsTrue(ldg.OnlyUnflushedOverflowVoidsMatch);
            Assert.AreEqual(3, ldg.Rules.Count);
            Assert.AreEqual("+sortie/plans", ldg.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", ldg.CheckMindsCommand);
            Assert.AreEqual("+core", ldg.CheckCoreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTKButtonsAndResetsState()
        {
            var root = new GameObject("WaveTKRoot");
            try
            {
                var trade = BuildWaveTKTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestDetachmentCommandFenceRules);
                Assert.AreEqual("detachment_command_fence_rules_ready", panels.LatestDetachmentCommandFenceRules.Status);
                Assert.IsNotNull(panels.LatestMatchLedgerStreamRules);
                Assert.AreEqual("match_ledger_stream_rules_ready", panels.LatestMatchLedgerStreamRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("det_cmd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("det_cmd_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("det_cmd_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mat_ldg_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mat_ldg_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mat_ldg_core", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+sortie/crew",
                        "+minds",
                        "+sortie/plans",
                        "+minds",
                        "+core"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestDetachmentCommandFenceRules);
                Assert.IsNull(panels.LatestMatchLedgerStreamRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
