using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZX (PR 315 Milestone): Per-License Seal Mark Ring &amp; Ungoverned Evidence Retention + Dependent Owner Qualification Replacement &amp; Title Fence.
    /// </summary>
    public sealed class TacSimWaveZXRollSealMarksAndOwnerQualificationTests
    {
        private static TacSimTradeAndShipState BuildWaveZXTradeFixture(string venue = "ceres")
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
                    ""name"": ""MV Horizon"",
                    ""status"": ""docked"",
                    ""location"": ""{venue}"",
                    ""cargo_used_kg"": 0,
                    ""cargo_cap_kg"": 10000
                }}
            }}"));
            return trade;
        }

        [Test]
        public void BuildRollSealMarkRingRulesAdvisor_Exposes64MarkCapAndGovernedFirstEviction()
        {
            var plan = TacSimEconomyParsers.BuildRollSealMarkRingRulesAdvisor(null);
            Assert.AreEqual("roll_seal_mark_ring_rules_ready", plan.Status);
            Assert.AreEqual(64, plan.MaxMarksPerLicense);
            Assert.AreEqual(16384, plan.MaxRingBytes);
            Assert.AreEqual(64, plan.MaxSortieBytes);
            Assert.AreEqual("roll.registry.seal_mark", plan.SealMarkCapability);
            Assert.AreEqual("record_licence_seal_mark", plan.WriterActionId);
            Assert.IsTrue(plan.EvictsOldestGovernedBeforeAnyUngovernedMark);
            Assert.IsTrue(plan.UnifiedAttestationWindowMatchesUnattestableFact);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildRollOwnerQualificationFenceRulesAdvisor_ExposesRootAnchorsAndTitleFence()
        {
            var plan = TacSimEconomyParsers.BuildRollOwnerQualificationFenceRulesAdvisor(null);
            Assert.AreEqual("roll_owner_qualification_fence_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.OriginalRootAnchorsCount);
            Assert.IsTrue(plan.PreservesSourceAncestryAcquisitionAndPaidGrants);
            Assert.IsTrue(plan.TitleChecksRequireActiveUnfrozenUnstolenEconomyAsset);
            Assert.IsTrue(plan.QualificationFenceRechecksTitleRevisionAndParentFreshness);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WaveZXCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZXPanelsTest");
            try
            {
                var trade = BuildWaveZXTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRollSealMarkRingRules);
                Assert.AreEqual("roll_seal_mark_ring_rules_ready", panels.LatestRollSealMarkRingRules.Status);
                Assert.IsNotNull(panels.LatestRollOwnerQualificationFenceRules);
                Assert.AreEqual("roll_owner_qualification_fence_rules_ready", panels.LatestRollOwnerQualificationFenceRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_slm_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_slm_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_slm_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_qlf_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_qlf_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rll_qlf_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+ship",
                        "+coop",
                        "+minds",
                        "+credit",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRollSealMarkRingRules);
                Assert.IsNull(panels.LatestRollOwnerQualificationFenceRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_slm_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("rll_qlf_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
