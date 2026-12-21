using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZI (PR 300 Milestone): House Mind Purchase Closed Action Protocol + Original Mind Trade Consent Protocol &amp; Source Forms.
    /// </summary>
    public sealed class TacSimWaveZIMindHouseAndOriginalTradeProtocolTests
    {
        private static TacSimTradeAndShipState BuildWaveZITradeFixture(string venue = "ceres")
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
        public void BuildMarketMindHouseProtocolRulesAdvisor_ExposesClosedTransitionsDomainsAndCombatManifest()
        {
            var plan = TacSimEconomyParsers.BuildMarketMindHouseProtocolRulesAdvisor(null);
            Assert.AreEqual("market_mind_house_protocol_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.ProtocolVersionsCount);
            Assert.AreEqual(3, plan.ClosedTransitionsCount);
            Assert.AreEqual(6, plan.ContentDomainsCount);
            Assert.AreEqual("tacsim", plan.ManifestOwner);
            Assert.AreEqual("registry_manifest", plan.ManifestKind);
            Assert.AreEqual("combat", plan.ManifestId);
            Assert.AreEqual(1, plan.ManifestVersion);
            Assert.IsTrue(plan.DataRefsConferZeroParticipantGrant);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void BuildMarketOriginalMindTradeProtocolRulesAdvisor_ExposesDualProtocolsAndThreeSourceForms()
        {
            var plan = TacSimEconomyParsers.BuildMarketOriginalMindTradeProtocolRulesAdvisor(null);
            Assert.AreEqual("market_original_mind_trade_protocol_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.ProtocolVersionsCount);
            Assert.AreEqual(3, plan.SourceFormVariantsCount);
            Assert.AreEqual(3, plan.ContentDomainsPerVersionCount);
            Assert.IsTrue(plan.ConsentIdentityNeverConfersSourceAccessCapability);
            Assert.IsTrue(plan.V2SourceFormMapsExactlyToSignedPaidForm);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WaveZICards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZIPanelsTest");
            try
            {
                var trade = BuildWaveZITradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMarketMindHouseProtocolRules);
                Assert.AreEqual("market_mind_house_protocol_rules_ready", panels.LatestMarketMindHouseProtocolRules.Status);
                Assert.IsNotNull(panels.LatestMarketOriginalMindTradeProtocolRules);
                Assert.AreEqual("market_original_mind_trade_protocol_rules_ready", panels.LatestMarketOriginalMindTradeProtocolRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_mhp_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_mhp_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_mhp_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_mtp_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_mtp_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_mtp_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+market",
                        "+credit",
                        "+minds",
                        "+market",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMarketMindHouseProtocolRules);
                Assert.IsNull(panels.LatestMarketOriginalMindTradeProtocolRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_mhp_minds", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_mtp_minds", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
