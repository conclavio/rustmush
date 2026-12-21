using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VZ (PR 213 — V-Series Complete): Refit Bay Part Catalog + House Procurement Ledger Index.
    /// </summary>
    public sealed class TacSimWaveVZRefitBayCatalogAndProcurementLedgerTests
    {
        private static TacSimTradeAndShipState BuildWaveVZTradeFixture(string venue = "ceres")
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
        public void RefitBayPartCatalogRulesAdvisor_ExposesGradesWorkUnitsAndCoreExclusion()
        {
            var plan = TacSimEconomyParsers.BuildRefitBayPartCatalogRulesAdvisor(BuildWaveVZTradeFixture());

            Assert.AreEqual("refit_bay_part_catalog_rules_ready", plan.Status);
            Assert.AreEqual("bay_refit", plan.RecipeId);
            Assert.AreEqual(9, plan.IntactReturnGrade);
            Assert.AreEqual(3, plan.WornReturnGrade);
            Assert.AreEqual(4, plan.BayWorkUnitsIcHours);
            Assert.AreEqual(100000, plan.DefaultMaxFeeMinor);
            Assert.IsTrue(plan.PartHardwareRowSharedAcrossHulls);
            Assert.IsTrue(plan.CoresExcludedFromBayPartCatalog);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", plan.CheckBayQuoteCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void ProcurementLedgerIndexRulesAdvisor_ExposesOrgKeyLayoutPhasesAndOpGuard()
        {
            var plan = TacSimEconomyParsers.BuildProcurementLedgerIndexRulesAdvisor(BuildWaveVZTradeFixture());

            Assert.AreEqual("procurement_ledger_index_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.RowFormatVersion);
            Assert.AreEqual(20, plan.OrgPrefixDigits);
            Assert.AreEqual(6, plan.OrdinalDigits);
            Assert.AreEqual(1, plan.MonthMin);
            Assert.AreEqual(12, plan.MonthMax);
            Assert.AreEqual(3, plan.PhasesCount);
            Assert.IsTrue(plan.RefundedPhaseExcludedFromMonthlyBudget);
            Assert.IsTrue(plan.OperationUniquenessIndexPreventsStaleDuplicates);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVZButtonsAndResetsState()
        {
            var root = new GameObject("WaveVZRoot");
            try
            {
                var trade = BuildWaveVZTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRefitBayPartCatalogRules);
                Assert.AreEqual("refit_bay_part_catalog_rules_ready", panels.LatestRefitBayPartCatalogRules.Status);
                Assert.IsNotNull(panels.LatestProcurementLedgerIndexRules);
                Assert.AreEqual("procurement_ledger_index_rules_ready", panels.LatestProcurementLedgerIndexRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_cat_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_cat_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_cat_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prc_ldg_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prc_ldg_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prc_ldg_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+bay/quote ship",
                        "+market",
                        "+minds",
                        "+market",
                        "+credit",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRefitBayPartCatalogRules);
                Assert.IsNull(panels.LatestProcurementLedgerIndexRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
