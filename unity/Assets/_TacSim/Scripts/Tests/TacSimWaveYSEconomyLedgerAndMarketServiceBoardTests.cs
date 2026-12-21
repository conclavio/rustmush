using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YS (PR 284): Economy Ledger Accounts, Rolling Budgets &amp; Visibility Bounds + Market Exchange Service Board Rules.
    /// </summary>
    public sealed class TacSimWaveYSEconomyLedgerAndMarketServiceBoardTests
    {
        private static TacSimTradeAndShipState BuildWaveYSTradeFixture(string venue = "ceres")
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
        public void BuildEconomyLedgerAccountRecordRulesAdvisor_ExposesAccountBudgetAndVisibilityCaps()
        {
            var plan = TacSimEconomyParsers.BuildEconomyLedgerAccountRecordRulesAdvisor(null);
            Assert.AreEqual("economy_ledger_account_record_rules_ready", plan.Status);
            Assert.AreEqual(8, plan.MaxSymbolBytes);
            Assert.AreEqual(64, plan.MaxExternalRefFieldBytes);
            Assert.AreEqual(128, plan.MaxExternalRefIdBytes);
            Assert.AreEqual(32, plan.MaxAudience);
            Assert.AreEqual(7776000, plan.MaxApprovalWindowSecs);
            Assert.AreEqual(4, plan.InstrumentKindsCount);
            Assert.AreEqual(4, plan.AccountStatusesCount);
            Assert.AreEqual(4, plan.VisibilityModesCount);
            Assert.IsTrue(plan.NoImplicitExchangeBetweenInstruments);
            Assert.IsTrue(plan.RefundsNeverReopenRollingApprovalWindow);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void BuildMarketServiceBoardRulesAdvisor_ExposesServiceBoardAndWithdrawnHoldRules()
        {
            var plan = TacSimEconomyParsers.BuildMarketServiceBoardRulesAdvisor(null);
            Assert.AreEqual("market_service_board_rules_ready", plan.Status);
            Assert.AreEqual(32, plan.MaxServicesShown);
            Assert.AreEqual(6, plan.ServiceKindsCount);
            Assert.AreEqual(4, plan.ServiceTermsCount);
            Assert.AreEqual(86400, plan.IcDaySecs);
            Assert.IsTrue(plan.ReadOnlyHostProjectionStoresNothingInMarket);
            Assert.IsTrue(plan.WithdrawnHoldAuthSurvivesCrashUntilGone);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+passage", plan.CheckPassageCommand);
            Assert.AreEqual("+quest", plan.CheckQuestCommand);
        }

        [Test]
        public void EconomyPanels_WaveYSCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveYSPanelsTest");
            try
            {
                var trade = BuildWaveYSTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyLedgerAccountRecordRules);
                Assert.AreEqual("economy_ledger_account_record_rules_ready", panels.LatestEconomyLedgerAccountRecordRules.Status);
                Assert.IsNotNull(panels.LatestMarketServiceBoardRules);
                Assert.AreEqual("market_service_board_rules_ready", panels.LatestMarketServiceBoardRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_rec_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_rec_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_rec_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_srv_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_srv_passage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mkt_srv_quest", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+market",
                        "+coop",
                        "+market",
                        "+passage",
                        "+quest"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyLedgerAccountRecordRules);
                Assert.IsNull(panels.LatestMarketServiceBoardRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_rec_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("mkt_srv_market", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
