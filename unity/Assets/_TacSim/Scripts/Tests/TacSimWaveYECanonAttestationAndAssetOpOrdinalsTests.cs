using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YE (PR 270 Milestone): Canon Attestation Observer &amp; Recovery Rescan + Economy Plan Revisions &amp; 11 Frozen AssetOp Ordinals.
    /// </summary>
    public sealed class TacSimWaveYECanonAttestationAndAssetOpOrdinalsTests
    {
        private static TacSimTradeAndShipState BuildWaveYETradeFixture(string venue = "ceres")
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
        public void EconomyCanonAttestationRulesAdvisor_Exposes8SyncSettlements64TailAndExactSourceGate()
        {
            var plan = TacSimEconomyParsers.BuildEconomyCanonAttestationRulesAdvisor(BuildWaveYETradeFixture());

            Assert.AreEqual("economy_canon_attestation_observer_rules_ready", plan.Status);
            Assert.AreEqual(8, plan.MaxObserverSettlementsPerEvent);
            Assert.AreEqual(64, plan.CanonRamTailDepth);
            Assert.AreEqual(2, plan.RescanTriggerKindsCount);
            Assert.IsTrue(plan.RequiresRegisteredOutcomeKindExactSourceAndPartyIntersection);
            Assert.IsTrue(plan.ProseAloneCannotReleaseEscrow);
            Assert.IsTrue(plan.ReentrancyLatchPreventsDuplicateRescanWalks);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyAssetOpOrdinalsRulesAdvisor_Exposes11FrozenOrdinals4AxesAndProvenanceAbandon()
        {
            var plan = TacSimEconomyParsers.BuildEconomyAssetOpOrdinalsRulesAdvisor(BuildWaveYETradeFixture());

            Assert.AreEqual("economy_asset_op_ordinals_rules_ready", plan.Status);
            Assert.AreEqual(11, plan.AssetOpVariantsCount);
            Assert.AreEqual(10, plan.HighestAssetOpOrdinal);
            Assert.AreEqual(4, plan.IndependentAssetAxesCount);
            Assert.IsTrue(plan.RevisionGuardsExcludedFromPlanHashSoApprovalsSurvive);
            Assert.IsTrue(plan.OrdinalsNeverRenumberedToPreservePlanHashes);
            Assert.IsTrue(plan.AbandonRetainsTitleOwnerForProvenanceWithoutMovingCustody);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYEButtonsAndResetsState()
        {
            var root = new GameObject("WaveYERoot");
            try
            {
                var trade = BuildWaveYETradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyCanonAttestationRules);
                Assert.AreEqual("economy_canon_attestation_observer_rules_ready", panels.LatestEconomyCanonAttestationRules.Status);
                Assert.IsNotNull(panels.LatestEconomyAssetOpOrdinalsRules);
                Assert.AreEqual("economy_asset_op_ordinals_rules_ready", panels.LatestEconomyAssetOpOrdinalsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_att_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_att_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_att_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_aop_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_aop_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_aop_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+market",
                        "+coop",
                        "+market",
                        "+credit",
                        "+ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyCanonAttestationRules);
                Assert.IsNull(panels.LatestEconomyAssetOpOrdinalsRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ecn_att_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ecn_aop_market", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
