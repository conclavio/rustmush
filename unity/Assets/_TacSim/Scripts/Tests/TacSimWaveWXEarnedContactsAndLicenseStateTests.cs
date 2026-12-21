using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WX (PR 237): Author Earned-Contacts Sensor Ring + Seal License State Precedence.
    /// </summary>
    public sealed class TacSimWaveWXEarnedContactsAndLicenseStateTests
    {
        private static TacSimTradeAndShipState BuildWaveWXTradeFixture(string venue = "ceres")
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
        public void MindEarnedContactsRingRulesAdvisor_ExposesRingSizeFormatIcOnlyAndOwnership()
        {
            var plan = TacSimEconomyParsers.BuildMindEarnedContactsRingRulesAdvisor(BuildWaveWXTradeFixture());

            Assert.AreEqual("mind_earned_contacts_ring_rules_ready", plan.Status);
            Assert.AreEqual(256, plan.MaxEarnedHullsPerAuthor);
            Assert.AreEqual(1, plan.RecordFormatVersion);
            Assert.IsTrue(plan.OocSimModesWriteNothing);
            Assert.IsTrue(plan.MeshAndDetectedBlipEarnNothing);
            Assert.IsTrue(plan.OwnerCheckedIndexLookup);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+sortie/plans", plan.CheckPlansCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
        }

        [Test]
        public void MindSealLicenseStateRulesAdvisor_ExposesPrecedenceTruthTableDigestAndOriginFallback()
        {
            var plan = TacSimEconomyParsers.BuildMindSealLicenseStateRulesAdvisor(BuildWaveWXTradeFixture());

            Assert.AreEqual("mind_seal_license_state_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.OverrideFlagsCount);
            Assert.AreEqual(4, plan.TermPhasesCount);
            Assert.AreEqual(32, plan.TruthTableRowsCount);
            Assert.IsTrue(plan.StateNeverMutatesMindSealDigest);
            Assert.IsTrue(plan.OriginFallbackMapsDoctrineDraftFiled);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWXButtonsAndResetsState()
        {
            var root = new GameObject("WaveWXRoot");
            try
            {
                var trade = BuildWaveWXTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindEarnedContactsRingRules);
                Assert.AreEqual("mind_earned_contacts_ring_rules_ready", panels.LatestMindEarnedContactsRingRules.Status);
                Assert.IsNotNull(panels.LatestMindSealLicenseStateRules);
                Assert.AreEqual("mind_seal_license_state_rules_ready", panels.LatestMindSealLicenseStateRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ern_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ern_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_ern_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_lic_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_lic_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_lic_core", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+sortie/plans",
                        "+tv",
                        "+minds",
                        "+market",
                        "+core"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindEarnedContactsRingRules);
                Assert.IsNull(panels.LatestMindSealLicenseStateRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_ern_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mnd_lic_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
