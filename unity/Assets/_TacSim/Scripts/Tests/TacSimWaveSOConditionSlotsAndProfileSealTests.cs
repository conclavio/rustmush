using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SO (PR 124): Arena Condition Slots & Odds Law + Mind Origin Provenance & Profile Seal Digests.
    /// </summary>
    public sealed class TacSimWaveSOConditionSlotsAndProfileSealTests
    {
        private static TacSimTradeAndShipState BuildWaveSOTradeFixture(string venue = "ceres")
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
        public void ConditionSlotsLawAdvisor_ReportsCoreSlotLadderAndRefuseNotClamp()
        {
            var slots = TacSimEconomyParsers.BuildConditionSlotsLawRulesAdvisor(BuildWaveSOTradeFixture());
            Assert.AreEqual("cond_slot_rules_ready", slots.Status);
            Assert.AreEqual(1, slots.Class0Slots);
            Assert.AreEqual(2, slots.Class1Slots);
            Assert.AreEqual(4, slots.Class2Slots);
            Assert.AreEqual(6, slots.Class3Slots);
            Assert.AreEqual(4, slots.MaxPredicatesPerRule);
            Assert.AreEqual(10000, slots.HeldNoticeCooldownMs);
            Assert.IsTrue(slots.RefuseNotClampOddsFloor);
            Assert.IsTrue(slots.ReserveBypassedAnsweringFire);
            Assert.AreEqual(3, slots.Rules.Count);
            Assert.AreEqual("+core", slots.CheckCoreCommand);
            Assert.AreEqual("+minds", slots.CheckMindsCommand);
            Assert.AreEqual("+bay ship", slots.CheckBayCommand);
        }

        [Test]
        public void ProfileSealCertificateAdvisor_ReportsOriginsDigestsAndNoClamp()
        {
            var seal = TacSimEconomyParsers.BuildProfileSealCertificateRulesAdvisor(BuildWaveSOTradeFixture());
            Assert.AreEqual("profile_seal_rules_ready", seal.Status);
            Assert.AreEqual(3, seal.MindOriginKindsCount);
            Assert.AreEqual(6, seal.CertificateDigestFieldsCount);
            Assert.AreEqual(128, seal.MaxIdentityWordBytes);
            Assert.IsTrue(seal.MinimumClassAtLeastDeclared);
            Assert.IsTrue(seal.PreviewAndCheckoutNeverClamp);
            Assert.AreEqual(3, seal.Rules.Count);
            Assert.AreEqual("+minds", seal.CheckMindsCommand);
            Assert.AreEqual("+core", seal.CheckCoreCommand);
            Assert.AreEqual("+ship", seal.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSOButtonsAndResetsState()
        {
            var root = new GameObject("WaveSORoot");
            try
            {
                var trade = BuildWaveSOTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestConditionSlotsLawRules);
                Assert.AreEqual("cond_slot_rules_ready", panels.LatestConditionSlotsLawRules.Status);
                Assert.IsNotNull(panels.LatestProfileSealCertificateRules);
                Assert.AreEqual("profile_seal_rules_ready", panels.LatestProfileSealCertificateRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cond_slot_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cond_slot_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cond_slot_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("profile_seal_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("profile_seal_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("profile_seal_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+core",
                        "+minds",
                        "+bay ship",
                        "+minds",
                        "+core",
                        "+ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestConditionSlotsLawRules);
                Assert.IsNull(panels.LatestProfileSealCertificateRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
