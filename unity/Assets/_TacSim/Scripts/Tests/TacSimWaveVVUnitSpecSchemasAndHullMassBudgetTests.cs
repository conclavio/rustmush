using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VV (PR 209): Authored UnitSpec Schemas &amp; Default Hit Odds + Hull Dry-Mass Budget Partition.
    /// </summary>
    public sealed class TacSimWaveVVUnitSpecSchemasAndHullMassBudgetTests
    {
        private static TacSimTradeAndShipState BuildWaveVVTradeFixture(string venue = "ceres")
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
        public void AuthoredUnitSpecSchemasAdvisor_ReportsMobilitySchemasCoreCellAndDefaultHitOdds()
        {
            var unt = TacSimEconomyParsers.BuildAuthoredUnitSpecSchemasRulesAdvisor(BuildWaveVVTradeFixture());
            Assert.AreEqual("authored_unit_spec_schemas_rules_ready", unt.Status);
            Assert.AreEqual(3, unt.GroundLocomotionSchemasCount);
            Assert.AreEqual(1000000000, unt.MaxStowageVolumeLiters);
            Assert.AreEqual(3, unt.CoreClassMaxOrdinal);
            Assert.AreEqual(50, unt.DefaultComponentJamPermille);
            Assert.AreEqual(100, unt.DefaultComponentDamagePermille);
            Assert.IsTrue(unt.SingleBindMintGuaranteesCatalogAgreement);
            Assert.AreEqual(3, unt.Rules.Count);
            Assert.AreEqual("+bay ship", unt.CheckBayShipCommand);
            Assert.AreEqual("+core", unt.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", unt.CheckSortiePlansCommand);
        }

        [Test]
        public void HullMassBudgetPartitionAdvisor_ReportsLossScrapCoreMassesClassSharesAndYardMargin()
        {
            var mss = TacSimEconomyParsers.BuildHullMassBudgetPartitionRulesAdvisor(BuildWaveVVTradeFixture());
            Assert.AreEqual("hull_mass_budget_partition_rules_ready", mss.Status);
            Assert.AreEqual(30, mss.AssemblyLossPermille);
            Assert.AreEqual(600, mss.ScrapRecoveryPermille);
            Assert.AreEqual(6875, mss.YardWorkUnitMinor);
            Assert.AreEqual(250, mss.YardMarginPermille);
            Assert.AreEqual(150, mss.CoreClassIKg);
            Assert.AreEqual(250, mss.CoreClassIIKg);
            Assert.AreEqual(500, mss.CoreClassIIIKg);
            Assert.AreEqual(750, mss.ArmorVehicleHaulerStructureSharePermille);
            Assert.AreEqual(700, mss.WalkerStructureSharePermille);
            Assert.AreEqual(650, mss.DroneStructureSharePermille);
            Assert.IsTrue(mss.RepairsRoundUpScrapRoundsDown);
            Assert.AreEqual(3, mss.Rules.Count);
            Assert.AreEqual("+yard", mss.CheckYardCommand);
            Assert.AreEqual("+works", mss.CheckWorksCommand);
            Assert.AreEqual("+salvage", mss.CheckSalvageCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVVButtonsAndResetsState()
        {
            var root = new GameObject("WaveVVRoot");
            try
            {
                var trade = BuildWaveVVTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestAuthoredUnitSpecSchemasRules);
                Assert.AreEqual("authored_unit_spec_schemas_rules_ready", panels.LatestAuthoredUnitSpecSchemasRules.Status);
                Assert.IsNotNull(panels.LatestHullMassBudgetPartitionRules);
                Assert.AreEqual("hull_mass_budget_partition_rules_ready", panels.LatestHullMassBudgetPartitionRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_unt_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_unt_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_unt_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_mss_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_mss_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("def_mss_salvage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+core",
                        "+sortie/plans",
                        "+yard",
                        "+works",
                        "+salvage",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestAuthoredUnitSpecSchemasRules);
                Assert.IsNull(panels.LatestHullMassBudgetPartitionRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
