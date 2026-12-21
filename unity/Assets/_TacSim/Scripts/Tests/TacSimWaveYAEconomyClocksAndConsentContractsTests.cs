using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YA (PR 266 — Y-Series Launch): Named Economic Clocks &amp; Catch-Up + Hashed-Consent Economic Contracts.
    /// </summary>
    public sealed class TacSimWaveYAEconomyClocksAndConsentContractsTests
    {
        private static TacSimTradeAndShipState BuildWaveYATradeFixture(string venue = "ceres")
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
        public void EconomyClockDeadlinesRulesAdvisor_Exposes4NamedClocksCatchUpCapAndDowntimeGap()
        {
            var plan = TacSimEconomyParsers.BuildEconomyClockDeadlinesRulesAdvisor(BuildWaveYATradeFixture());

            Assert.AreEqual("economy_clock_deadlines_rules_ready", plan.Status);
            Assert.AreEqual(4, plan.EconomicClockKindsCount);
            Assert.AreEqual(3, plan.DefaultCatchUp);
            Assert.AreEqual(8, plan.MaxCatchUpCap);
            Assert.AreEqual(30, plan.SweepPeriodSecs);
            Assert.AreEqual(60, plan.SweepGapDowntimeSecs);
            Assert.IsTrue(plan.DeadlinesCarryExplicitNamedClockNeverBareInt);
            Assert.IsTrue(plan.BackwardClockYieldsZeroDuePeriodsNeverCharges);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
        }

        [Test]
        public void EconomyConsentContractsRulesAdvisor_ExposesFrozenHashPartyCapsAndExpiryWindows()
        {
            var plan = TacSimEconomyParsers.BuildEconomyConsentContractsRulesAdvisor(BuildWaveYATradeFixture());

            Assert.AreEqual("economy_consent_contracts_rules_ready", plan.Status);
            Assert.AreEqual(16, plan.MaxParties);
            Assert.AreEqual(2, plan.MaxOrgPartiesPerContract);
            Assert.AreEqual(1, plan.MaxUnconsentedOrgParties);
            Assert.AreEqual(2, plan.MaxUnacceptedContractsPerExternalOrg);
            Assert.AreEqual(16, plan.MaxConditions);
            Assert.AreEqual(16, plan.MaxDeliverables);
            Assert.AreEqual(32, plan.MaxShares);
            Assert.AreEqual(8, plan.MaxOutcomes);
            Assert.AreEqual(32, plan.MaxAmendments);
            Assert.AreEqual(1, plan.MaxDeposits);
            Assert.AreEqual(16, plan.MaxOpenContractsPerIssuer);
            Assert.AreEqual(100, plan.MaxLiveContractsPerParty);
            Assert.AreEqual(8, plan.MaxSettleAttempts);
            Assert.AreEqual(604800, plan.DraftTtlSecs);
            Assert.AreEqual(259200, plan.DisputeTtlSecs);
            Assert.AreEqual(604800, plan.StaleContractAgeSecs);
            Assert.IsTrue(plan.FrozenConsentHashInvalidatesAcceptancesOnEdit);
            Assert.IsTrue(plan.ConditionsReverifiedLiveAtSettlementWithoutStoredCredentials);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYAButtonsAndResetsState()
        {
            var root = new GameObject("WaveYARoot");
            try
            {
                var trade = BuildWaveYATradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyClockDeadlinesRules);
                Assert.AreEqual("economy_clock_deadlines_rules_ready", panels.LatestEconomyClockDeadlinesRules.Status);
                Assert.IsNotNull(panels.LatestEconomyConsentContractsRules);
                Assert.AreEqual("economy_consent_contracts_rules_ready", panels.LatestEconomyConsentContractsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_clk_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_clk_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_clk_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_cnt_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_cnt_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ecn_cnt_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+market",
                        "+chart",
                        "+market",
                        "+credit",
                        "+coop"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyClockDeadlinesRules);
                Assert.IsNull(panels.LatestEconomyConsentContractsRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ecn_clk_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("ecn_cnt_market", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
