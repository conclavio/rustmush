using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TE (PR 140): Arena Opening Snapshot Capacity Budget + Incremental Space Bubble Snapshot Persistence.
    /// </summary>
    public sealed class TacSimWaveTESnapshotCapacityAndBubbleIncrementalSaveTests
    {
        private static TacSimTradeAndShipState BuildWaveTETradeFixture(string venue = "ceres")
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
        public void SnapshotCapacityBudgetAdvisor_ReportsStorageCeilingAndPerEntityEnvelopes()
        {
            var cap = TacSimEconomyParsers.BuildSnapshotCapacityBudgetRulesAdvisor(BuildWaveTETradeFixture());
            Assert.AreEqual("snapshot_capacity_budget_rules_ready", cap.Status);
            Assert.AreEqual(16, cap.SnapshotMinMiB);
            Assert.AreEqual(480, cap.SnapshotMaxMiB);
            Assert.AreEqual(160, cap.HullTableEnvelopeKiB);
            Assert.AreEqual(1344, cap.ContactPairBytes);
            Assert.AreEqual(4096, cap.ProjectileBytes);
            Assert.AreEqual(256, cap.DueEventBytes);
            Assert.IsTrue(cap.AdmittedBeforeCheckoutPublication);
            Assert.AreEqual(3, cap.Rules.Count);
            Assert.AreEqual("+sortie/plans", cap.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", cap.CheckMindsCommand);
            Assert.AreEqual("+core", cap.CheckCoreCommand);
        }

        [Test]
        public void BubbleIncrementalSaveAdvisor_ReportsTwoDocSplitSlotSafetyAndStaffHold()
        {
            var save = TacSimEconomyParsers.BuildBubbleIncrementalSaveRulesAdvisor(BuildWaveTETradeFixture());
            Assert.AreEqual("bubble_incremental_save_rules_ready", save.Status);
            Assert.AreEqual("tacsim:space:bubble_snapshot:", save.SnapshotStoreKeyPrefix);
            Assert.AreEqual(2, save.SnapshotDocumentPartsCount);
            Assert.IsTrue(save.EachSnapshotWrittenOnceNeverMutated);
            Assert.IsTrue(save.SlotNeverReusedWhileReferenced);
            Assert.IsTrue(save.MissingSnapshotHoldsDomainForStaff);
            Assert.AreEqual(3, save.Rules.Count);
            Assert.AreEqual("+ship", save.CheckShipCommand);
            Assert.AreEqual("+chart", save.CheckChartCommand);
            Assert.AreEqual("+minds", save.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTEButtonsAndResetsState()
        {
            var root = new GameObject("WaveTERoot");
            try
            {
                var trade = BuildWaveTETradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSnapshotCapacityBudgetRules);
                Assert.AreEqual("snapshot_capacity_budget_rules_ready", panels.LatestSnapshotCapacityBudgetRules.Status);
                Assert.IsNotNull(panels.LatestBubbleIncrementalSaveRules);
                Assert.AreEqual("bubble_incremental_save_rules_ready", panels.LatestBubbleIncrementalSaveRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("snap_cap_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("snap_cap_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("snap_cap_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bub_save_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bub_save_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bub_save_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+minds",
                        "+core",
                        "+ship",
                        "+chart",
                        "+minds"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSnapshotCapacityBudgetRules);
                Assert.IsNull(panels.LatestBubbleIncrementalSaveRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
