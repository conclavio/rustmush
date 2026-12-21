using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VO (PR 202): Concord Relief Halcyon Mobile Program + Immutable Underwriting Product Declarations.
    /// </summary>
    public sealed class TacSimWaveVOConcordMobileAndUnderwritingProductTests
    {
        private static TacSimTradeAndShipState BuildWaveVOTradeFixture(string venue = "ceres")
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
        public void ConcordHalcyonMobileProgramAdvisor_ReportsEightSegmentsSixMonthlyPaymentsAndTrustGate()
        {
            var mbl = TacSimEconomyParsers.BuildConcordHalcyonMobileProgramRulesAdvisor(BuildWaveVOTradeFixture());
            Assert.AreEqual("concord_halcyon_mobile_program_rules_ready", mbl.Status);
            Assert.AreEqual(8, mbl.FleetFrontSegments);
            Assert.AreEqual(6, mbl.MaxDistinctPayments);
            Assert.AreEqual(1000000, mbl.MonthlyPaymentMinor);
            Assert.AreEqual(2592000, mbl.MonthIntervalSecs);
            Assert.IsTrue(mbl.LaunchRequiresFullEightSegments);
            Assert.IsTrue(mbl.CommanderBoundToActiveUnfrozenTrustAsset);
            Assert.AreEqual(3, mbl.Rules.Count);
            Assert.AreEqual("+relayfleet", mbl.CheckRelayFleetCommand);
            Assert.AreEqual("+relaypair", mbl.CheckRelayPairCommand);
            Assert.AreEqual("+ship", mbl.CheckShipCommand);
        }

        [Test]
        public void UnderwritingProductDeclarationsAdvisor_ReportsCapsRolesWreckTitleAndUngovernedCoreVoid()
        {
            var prd = TacSimEconomyParsers.BuildUnderwritingProductDeclarationsRulesAdvisor(BuildWaveVOTradeFixture());
            Assert.AreEqual("underwriting_product_declarations_rules_ready", prd.Status);
            Assert.AreEqual(1, prd.FormatVersion);
            Assert.AreEqual(65536, prd.MaxProductBytes);
            Assert.AreEqual(1, prd.MinQuoteSeconds);
            Assert.AreEqual(3600, prd.MaxQuoteSeconds);
            Assert.AreEqual(32, prd.MaxHullsPerProduct);
            Assert.AreEqual(32, prd.MaxZonesPerProduct);
            Assert.AreEqual(16, prd.MaxApprovalsPerProduct);
            Assert.AreEqual(4, prd.MaxExclusionsPerProduct);
            Assert.AreEqual(2, prd.SafeConductRolesCount);
            Assert.IsTrue(prd.PaidClaimConveysWreckTitleAtomically);
            Assert.IsTrue(prd.UngovernedCoreInspectionVoidsCoverage);
            Assert.AreEqual(3, prd.Rules.Count);
            Assert.AreEqual("+ship", prd.CheckShipCommand);
            Assert.AreEqual("+credit", prd.CheckCreditCommand);
            Assert.AreEqual("+minds", prd.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVOButtonsAndResetsState()
        {
            var root = new GameObject("WaveVORoot");
            try
            {
                var trade = BuildWaveVOTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestConcordHalcyonMobileProgramRules);
                Assert.AreEqual("concord_halcyon_mobile_program_rules_ready", panels.LatestConcordHalcyonMobileProgramRules.Status);
                Assert.IsNotNull(panels.LatestUnderwritingProductDeclarationsRules);
                Assert.AreEqual("underwriting_product_declarations_rules_ready", panels.LatestUnderwritingProductDeclarationsRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_mbl_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_mbl_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_mbl_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("und_prd_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("und_prd_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("und_prd_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relayfleet",
                        "+relaypair",
                        "+ship",
                        "+ship",
                        "+credit",
                        "+minds",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestConcordHalcyonMobileProgramRules);
                Assert.IsNull(panels.LatestUnderwritingProductDeclarationsRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
