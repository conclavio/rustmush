using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave XR (PR 257): Salvage Title Contests &amp; Black-Box Forensics + Pool Seizure Hold Release.
    /// </summary>
    public sealed class TacSimWaveXRSalvageTitleAndPoolSeizureTests
    {
        private static TacSimTradeAndShipState BuildWaveXRTradeFixture(string venue = "ceres")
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
        public void TacticsSalvageTitleRulesAdvisor_Exposes48HrContestTenureLockAndBlackBoxCaps()
        {
            var plan = TacSimEconomyParsers.BuildTacticsSalvageTitleRulesAdvisor(BuildWaveXRTradeFixture());

            Assert.AreEqual("tactics_salvage_title_contest_rules_ready", plan.Status);
            Assert.AreEqual(172800, plan.ContestWindowAvailableRealSecs);
            Assert.AreEqual(1024, plan.MaxAuthoritativeRecoveryRecords);
            Assert.AreEqual(1024, plan.MaxSalvageClaims);
            Assert.AreEqual(64, plan.MaxClaimEntriesPerClaim);
            Assert.AreEqual(32, plan.MaxNonVacatingContestsPerClaim);
            Assert.AreEqual(256, plan.MaxBlackBoxEntriesPerHull);
            Assert.AreEqual(64, plan.MaxSettledBlackBoxHullsSoftCap);
            Assert.IsTrue(plan.GroundTenureLockedAtPhysicalAttachStart);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+salvage", plan.CheckSalvageCommand);
            Assert.AreEqual("+chart/ground", plan.CheckChartCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void InventoryPoolSeizureRulesAdvisor_ExposesOrderedHoldReleaseAndLineageTransfer()
        {
            var plan = TacSimEconomyParsers.BuildInventoryPoolSeizureRulesAdvisor(BuildWaveXRTradeFixture());

            Assert.AreEqual("inventory_pool_seizure_hold_release_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.WritesPerEndpointPoolPair);
            Assert.IsTrue(plan.ReleasesNamedHoldsOnlyUntilDrawCovered);
            Assert.IsTrue(plan.ReturnsTakenCountAndOrderedReleasedHoldIds);
            Assert.IsTrue(plan.TransferModeCarriesLineageWithoutMintOrDestroy);
            Assert.IsTrue(plan.RejectsSameSourceAndDestinationEndpoint);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveXRButtonsAndResetsState()
        {
            var root = new GameObject("WaveXRRoot");
            try
            {
                var trade = BuildWaveXRTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTacticsSalvageTitleRules);
                Assert.AreEqual("tactics_salvage_title_contest_rules_ready", panels.LatestTacticsSalvageTitleRules.Status);
                Assert.IsNotNull(panels.LatestInventoryPoolSeizureRules);
                Assert.AreEqual("inventory_pool_seizure_hold_release_rules_ready", panels.LatestInventoryPoolSeizureRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_slv_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_slv_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_slv_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_szr_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_szr_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_szr_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+salvage",
                        "+chart/ground",
                        "+ship",
                        "+market",
                        "+ship",
                        "+chart"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTacticsSalvageTitleRules);
                Assert.IsNull(panels.LatestInventoryPoolSeizureRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_slv_salvage", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("inv_szr_market", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
