using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YJ (PR 275 Milestone): Detachment Order Book &amp; Standing Directives + Tactics Dedicated Hull Custody &amp; Checkpointed Compaction.
    /// </summary>
    public sealed class TacSimWaveYJDetachmentOrderBookAndTacticsIcCustodyTests
    {
        private static TacSimTradeAndShipState BuildWaveYJTradeFixture(string venue = "ceres")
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
        public void TacticsDetachmentOrderBookRulesAdvisor_ExposesSlotAllAbleTargetsAndStandingOrders()
        {
            var plan = TacSimEconomyParsers.BuildTacticsDetachmentOrderBookRulesAdvisor(BuildWaveYJTradeFixture());

            Assert.AreEqual("tactics_detachment_order_book_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.OrderTargetModesCount);
            Assert.AreEqual(2, plan.DirectiveKindsCount);
            Assert.AreEqual(2, plan.ResponseKindsCount);
            Assert.AreEqual(2, plan.ExecutionObservationsCount);
            Assert.AreEqual(2, plan.MaxPendingAndDeliveredPerSlot);
            Assert.IsTrue(plan.IssuingIsNotAcknowledgmentAndCompletionNeverInventsAttempt);
            Assert.IsTrue(plan.StandingOrdersCarryNoArenaTtlAndDiscardKeepsDelivered);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+sortie/crew", plan.CheckCrewCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void TacticsIcCustodyRulesAdvisor_Exposes1024Open8192HistoryAndChainedCheckpoint()
        {
            var plan = TacSimEconomyParsers.BuildTacticsIcCustodyRulesAdvisor(BuildWaveYJTradeFixture());

            Assert.AreEqual("tactics_ic_custody_checkpoint_rules_ready", plan.Status);
            Assert.AreEqual(1024, plan.MaxOpenCustodyRows);
            Assert.AreEqual(8192, plan.MaxHistoryRows);
            Assert.AreEqual(1048576, plan.MaxUnitBytes);
            Assert.AreEqual(8192, plan.MaxHistoryRecordBytes);
            Assert.AreEqual(1, plan.CustodyFormatVersion);
            Assert.IsTrue(plan.CompactedClosedRowsChainCryptographicCheckpointDigest);
            Assert.IsTrue(plan.DecodedHistoryNeverGrantsHostCloseCapability);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYJButtonsAndResetsState()
        {
            var root = new GameObject("WaveYJRoot");
            try
            {
                var trade = BuildWaveYJTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTacticsDetachmentOrderBookRules);
                Assert.AreEqual("tactics_detachment_order_book_rules_ready", panels.LatestTacticsDetachmentOrderBookRules.Status);
                Assert.IsNotNull(panels.LatestTacticsIcCustodyRules);
                Assert.AreEqual("tactics_ic_custody_checkpoint_rules_ready", panels.LatestTacticsIcCustodyRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_ord_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_ord_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_ord_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_icc_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_icc_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_icc_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+sortie/crew",
                        "+tv",
                        "+tv",
                        "+sortie/plans",
                        "+ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTacticsDetachmentOrderBookRules);
                Assert.IsNull(panels.LatestTacticsIcCustodyRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_ord_plans", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_icc_tv", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
