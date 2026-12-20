using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QY: Surface Extraction Field Terrain & Raid Director Atlas + Governed Core Tiers & Heavy Slipway Gate Atlas.
    /// </summary>
    public sealed class TacSimWaveQYSurfaceFieldsAndGovernedCoresTests
    {
        private static TacSimTradeAndShipState BuildWaveQYTradeFixture(string venue = "ceres")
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
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void SurfaceFieldTerrainAtlas_MapsSevenExtractionFieldsAndFrontierRaiders()
        {
            var fields = TacSimEconomyParsers.BuildSurfaceFieldTerrainAndRaidAtlas(BuildWaveQYTradeFixture());
            Assert.AreEqual("field_terrain_atlas_ready", fields.Status);
            Assert.AreEqual(15, fields.TotalAtlasRegions);
            Assert.AreEqual(7, fields.ExtractionSiteCount);
            Assert.AreEqual(7, fields.Sites.Count);
            Assert.AreEqual("urvara_reach", fields.LargestSiteId);
            Assert.AreEqual(5120, fields.LargestSiteSideM);
            Assert.AreEqual("juling_shadow", fields.IciestSiteId);
            Assert.AreEqual(40, fields.IciestSitePct);
            Assert.AreEqual(150, fields.MaxReliefCm);
            Assert.AreEqual(3, fields.RaidPresenceFlightsTrigger);
            Assert.AreEqual(1000, fields.RaidOreKgTrigger);
            Assert.AreEqual(12, fields.RaidCooldownIcHours);
            Assert.AreEqual(750, fields.Sites.Find(s => s.SiteId == "urvara_reach").RaiderResolvePermille);
            Assert.AreEqual(400, fields.Sites.Find(s => s.SiteId == "ahuna_flank").RaiderResolvePermille);
            Assert.AreEqual("+chart/ground", fields.CheckGroundChartCommand);
            Assert.AreEqual("+tv", fields.CheckTvCommand);
            Assert.AreEqual("+sortie/crew", fields.CheckSortieCrewCommand);
        }

        [Test]
        public void GovernedCoresAndSlipwayAtlas_Audits84MonthlyDiesAnd11HeavyHulls()
        {
            var cores = TacSimEconomyParsers.BuildGovernedCoresAndHeavySlipwayAtlas(BuildWaveQYTradeFixture());
            Assert.AreEqual("cores_and_slipway_ready", cores.Status);
            Assert.AreEqual(3, cores.CoreTierCount);
            Assert.AreEqual(3, cores.Tiers.Count);
            Assert.AreEqual(84, cores.TotalMonthlyDies);
            Assert.AreEqual(100, cores.FittingAndUngovernFeeCr);
            Assert.AreEqual(17, cores.TotalBuildableHulls);
            Assert.AreEqual(6, cores.StandardYardHullCount);
            Assert.AreEqual(11, cores.HeavySlipwayHullCount);
            Assert.AreEqual(7, cores.ArmorCabTemplateCount);
            Assert.AreEqual(2, cores.WalkerCabTemplateCount);
            Assert.AreEqual(720, cores.TychoLifterWorkUnits);
            Assert.AreEqual("+core", cores.CheckCoreCommand);
            Assert.AreEqual("+yard/quote line_tank", cores.QuoteLineTankCommand);
            Assert.AreEqual("+yard/quote dray", cores.QuoteDrayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQYButtonsAndResetsState()
        {
            var root = new GameObject("WaveQYRoot");
            try
            {
                var trade = BuildWaveQYTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSurfaceFieldTerrain);
                Assert.AreEqual("field_terrain_atlas_ready", panels.LatestSurfaceFieldTerrain.Status);
                Assert.IsNotNull(panels.LatestGovernedCoresAndSlipway);
                Assert.AreEqual("cores_and_slipway_ready", panels.LatestGovernedCoresAndSlipway.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("field_terrain_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("field_terrain_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("field_terrain_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("core_gov_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("core_gov_tank", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("core_gov_dray", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+tv",
                        "+sortie/crew",
                        "+core",
                        "+yard/quote line_tank",
                        "+yard/quote dray"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSurfaceFieldTerrain);
                Assert.IsNull(panels.LatestGovernedCoresAndSlipway);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
