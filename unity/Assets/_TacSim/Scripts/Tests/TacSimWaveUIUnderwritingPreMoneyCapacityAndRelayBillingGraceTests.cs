using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UI (PR 170): Underwriting Pre-Money Capacity Accounting + Relay Billing Grace & Cure.
    /// </summary>
    public sealed class TacSimWaveUIUnderwritingPreMoneyCapacityAndRelayBillingGraceTests
    {
        private static TacSimTradeAndShipState BuildWaveUITradeFixture(string venue = "ceres")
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
        public void UnderwritingPreMoneyCapacityAdvisor_ReportsFiveFamiliesCloseProofSlotAndZeroNullPersistence()
        {
            var cap = TacSimEconomyParsers.BuildUnderwritingPreMoneyCapacityRulesAdvisor(BuildWaveUITradeFixture());
            Assert.AreEqual("underwriting_pre_money_capacity_rules_ready", cap.Status);
            Assert.AreEqual(5, cap.CheckedStateFamiliesCount);
            Assert.AreEqual(4096, cap.ReservedCloseProofSlotBytes);
            Assert.AreEqual(1, cap.SchemaVersionRequired);
            Assert.IsTrue(cap.AccountingRunsBeforeMoneyMoves);
            Assert.IsTrue(cap.NullAccountingSlotsNeverPersisted);
            Assert.AreEqual(3, cap.Rules.Count);
            Assert.AreEqual("+ship", cap.CheckShipCommand);
            Assert.AreEqual("+credit", cap.CheckCreditCommand);
            Assert.AreEqual("+market", cap.CheckMarketCommand);
        }

        [Test]
        public void RelayBillingGraceAdvisor_ReportsOwnerEightGovsOneGracePeriodAndOrphanBootAudit()
        {
            var bil = TacSimEconomyParsers.BuildRelayBillingGraceRulesAdvisor(BuildWaveUITradeFixture());
            Assert.AreEqual("relay_billing_grace_rules_ready", bil.Status);
            Assert.AreEqual("relay.billing", bil.OwnerNamespace);
            Assert.AreEqual(8, bil.MaxRecognizedGovernments);
            Assert.AreEqual(1, bil.GracePeriodsCount);
            Assert.IsTrue(bil.SovereignRequiresRecognizedGovernmentOrg);
            Assert.IsTrue(bil.InactiveOrgPausesAndOrphanObligationRefusesBoot);
            Assert.AreEqual(3, bil.Rules.Count);
            Assert.AreEqual("+relayfleet", bil.CheckRelayFleetCommand);
            Assert.AreEqual("+credit", bil.CheckCreditCommand);
            Assert.AreEqual("+coop", bil.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUIButtonsAndResetsState()
        {
            var root = new GameObject("WaveUIRoot");
            try
            {
                var trade = BuildWaveUITradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestUnderwritingPreMoneyCapacityRules);
                Assert.AreEqual("underwriting_pre_money_capacity_rules_ready", panels.LatestUnderwritingPreMoneyCapacityRules.Status);
                Assert.IsNotNull(panels.LatestRelayBillingGraceRules);
                Assert.AreEqual("relay_billing_grace_rules_ready", panels.LatestRelayBillingGraceRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_cap_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_cap_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("uw_cap_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_bil_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_bil_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_bil_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+credit",
                        "+market",
                        "+relayfleet",
                        "+credit",
                        "+coop",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestUnderwritingPreMoneyCapacityRules);
                Assert.IsNull(panels.LatestRelayBillingGraceRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
