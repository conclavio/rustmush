using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave YL (PR 277): TacticalUnit Structural Bounds &amp; Scratch-Clone Pipeline + Single-Source UnitView Projection.
    /// </summary>
    public sealed class TacSimWaveYLTacticalUnitBoundsAndUnitViewProjectionTests
    {
        private static TacSimTradeAndShipState BuildWaveYLTradeFixture(string venue = "ceres")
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
        public void TacticsUnitBoundsRulesAdvisor_Exposes256Sections8192CellsAndScratchClonePipeline()
        {
            var plan = TacSimEconomyParsers.BuildTacticsUnitBoundsRulesAdvisor(BuildWaveYLTradeFixture());

            Assert.AreEqual("tactics_unit_bounds_pipeline_rules_ready", plan.Status);
            Assert.AreEqual(64, plan.TacticalIdMax);
            Assert.AreEqual(4096, plan.MaxUnitCatalogDefinitions);
            Assert.AreEqual(33554432, plan.MaxUnitCatalogBytes);
            Assert.AreEqual(1048576, plan.MaxUnitSpecBytes);
            Assert.AreEqual(256, plan.MaxUnitSections);
            Assert.AreEqual(1024, plan.MaxUnitFacets);
            Assert.AreEqual(2048, plan.MaxUnitSlots);
            Assert.AreEqual(8192, plan.MaxUnitCells);
            Assert.AreEqual(4096, plan.MaxUnitComponents);
            Assert.AreEqual(4096, plan.MaxUnitCapabilities);
            Assert.AreEqual(128, plan.MaxUnitMobilityModes);
            Assert.IsTrue(plan.FlatMutationPlanAppliesAtomicallyOnScratchClone);
            Assert.IsTrue(plan.StrictCanonicalWireRejectsNonCanonicalIds);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+yard", plan.CheckYardCommand);
        }

        [Test]
        public void TacticsUnitViewProjectionRulesAdvisor_Exposes256KiBCap64ViewersAndUnifiedProjection()
        {
            var plan = TacSimEconomyParsers.BuildTacticsUnitViewProjectionRulesAdvisor(BuildWaveYLTradeFixture());

            Assert.AreEqual("tactics_unit_view_projection_rules_ready", plan.Status);
            Assert.AreEqual(262144, plan.MaxUnitViewBytes);
            Assert.AreEqual(64, plan.MaxUnitAudience);
            Assert.IsTrue(plan.ThreeReadersShareOneProjection);
            Assert.IsTrue(plan.AuthorityCheckedBeforeExistenceHidingUnauthorizedMissingDeployed);
            Assert.IsTrue(plan.PrivateRulesAndAssetIdsStrippedFromWire);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+tv", plan.CheckTvCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveYLButtonsAndResetsState()
        {
            var root = new GameObject("WaveYLRoot");
            try
            {
                var trade = BuildWaveYLTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTacticsUnitBoundsRules);
                Assert.AreEqual("tactics_unit_bounds_pipeline_rules_ready", panels.LatestTacticsUnitBoundsRules.Status);
                Assert.IsNotNull(panels.LatestTacticsUnitViewProjectionRules);
                Assert.AreEqual("tactics_unit_view_projection_rules_ready", panels.LatestTacticsUnitViewProjectionRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_unt_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_unt_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_unt_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_viw_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_viw_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_viw_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+tv",
                        "+yard",
                        "+tv",
                        "+ship",
                        "+bay ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTacticsUnitBoundsRules);
                Assert.IsNull(panels.LatestTacticsUnitViewProjectionRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_unt_bay", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_viw_tv", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
