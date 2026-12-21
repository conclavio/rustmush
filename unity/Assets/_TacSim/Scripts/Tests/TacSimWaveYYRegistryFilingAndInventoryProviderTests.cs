using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YY (PR 290 + 1,690 Unity Tests Milestone): Closed Mind-Filing Economy Participant + Prepared Five-Verb Inventory Provider Rules.
    /// </summary>
    public sealed class TacSimWaveYYRegistryFilingAndInventoryProviderTests
    {
        private static TacSimTradeAndShipState BuildWaveYYTradeFixture(string venue = "ceres")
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
        public void BuildEconomyRegistryFilingParticipantRulesAdvisor_ExposesHashedTermsAndSixteenSlots()
        {
            var plan = TacSimEconomyParsers.BuildEconomyRegistryFilingParticipantRulesAdvisor(null);
            Assert.AreEqual("economy_registry_filing_participant_rules_ready", plan.Status);
            Assert.AreEqual(16, plan.OptionalProductSlotsCount);
            Assert.AreEqual(4, plan.PolicyFieldsHashedIntoDefinitionCount);
            Assert.IsTrue(plan.NegativeFilingFeeRefused);
            Assert.IsTrue(plan.InitialFilingOutputNotDeserializable);
            Assert.IsTrue(plan.OrdinaryPostCallersGainNoAuthority);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
        }

        [Test]
        public void BuildInventoryPreparedProviderRulesAdvisor_ExposesFiveVerbsAndEndpointLimits()
        {
            var plan = TacSimEconomyParsers.BuildInventoryPreparedProviderRulesAdvisor(null);
            Assert.AreEqual("inventory_prepared_provider_rules_ready", plan.Status);
            Assert.AreEqual(5, plan.InventoryVerbsCount);
            Assert.AreEqual("inv_result", plan.SharedOutcomeId);
            Assert.AreEqual(64, plan.MaxEndpointChoices);
            Assert.AreEqual(64, plan.MaxCommodityBytes);
            Assert.AreEqual(512, plan.MaxLotListBytes);
            Assert.AreEqual(16, plan.MaxLotParents);
            Assert.IsTrue(plan.ZeroAmbientRngInProvider);
            Assert.IsTrue(plan.OfferRegeneratedBeforePrepareDropsStaleEndpoints);
            Assert.IsTrue(plan.UnreadablePoolRefusesNeverReadsAsZero);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+salvage", plan.CheckSalvageCommand);
        }

        [Test]
        public void EconomyPanels_WaveYYCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveYYPanelsTest");
            try
            {
                var trade = BuildWaveYYTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyRegistryFilingParticipantRules);
                Assert.AreEqual("economy_registry_filing_participant_rules_ready", panels.LatestEconomyRegistryFilingParticipantRules.Status);
                Assert.IsNotNull(panels.LatestInventoryPreparedProviderRules);
                Assert.AreEqual("inventory_prepared_provider_rules_ready", panels.LatestInventoryPreparedProviderRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_rfl_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_rfl_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_rfl_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_prv_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_prv_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("inv_prv_salvage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+credit",
                        "+core",
                        "+ship",
                        "+market",
                        "+salvage"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyRegistryFilingParticipantRules);
                Assert.IsNull(panels.LatestInventoryPreparedProviderRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_rfl_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("inv_prv_ship", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
