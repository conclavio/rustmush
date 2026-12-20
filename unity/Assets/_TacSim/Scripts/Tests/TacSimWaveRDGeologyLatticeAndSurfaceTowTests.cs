using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RD: 3-Level Geology Lattice & Claim Renewal Rulebook + Surface Casualty Tow, Coupled Drive & Salvage Custody.
    /// </summary>
    public sealed class TacSimWaveRDGeologyLatticeAndSurfaceTowTests
    {
        private static TacSimTradeAndShipState BuildWaveRDTradeFixture(string venue = "ceres")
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
                    ""hull_class"": ""dray_p"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void GeologyLatticeAndClaimRulesAdvisor_ExposesExactLatticeAndTenureConstants()
        {
            var geo = TacSimEconomyParsers.BuildGeologyLatticeAndClaimRulesAdvisor(BuildWaveRDTradeFixture());
            Assert.AreEqual("geology_claim_rules_ready", geo.Status);
            Assert.AreEqual(56, geo.ProvinceCols);
            Assert.AreEqual(28, geo.ProvinceRows);
            Assert.AreEqual(1568, geo.TotalProvincesPerBody);
            Assert.AreEqual(320, geo.FieldEdgeM);
            Assert.AreEqual(8, geo.PocketsPerFieldSide);
            Assert.AreEqual(64, geo.PocketsPerField);
            Assert.AreEqual(40, geo.PocketEdgeM);
            Assert.AreEqual(16, geo.MaxFieldOrePocketsPerFamily);
            Assert.AreEqual(2, geo.MaxFamiliesPerPocket);
            Assert.AreEqual(4, geo.OreFamilyCount);
            Assert.AreEqual(2, geo.MaxLiveClaimsPerAccount);
            Assert.AreEqual(168, geo.ClaimTermIcDays);
            Assert.AreEqual(168, geo.CoolingTermIcDays);
            Assert.AreEqual(50, geo.RenewalWorkedFloorT);
            Assert.AreEqual(100, geo.RegistrarSyndicateSuspendT);
            Assert.AreEqual(30, geo.ContestWindowIcDays);
            Assert.IsFalse(geo.PlanDiscoveriesQualifyStake);
            Assert.AreEqual(4, geo.Bands.Count);
            Assert.AreEqual("rich", geo.Bands[3].Word);
            Assert.AreEqual(16, geo.Bands[3].MaxPockets);
            Assert.AreEqual(24, geo.Bands[3].MaxTonnes);
            Assert.AreEqual("+chart/ground", geo.CheckGroundChartCommand);
            Assert.AreEqual("+survey", geo.CheckSurveyCommand);
            Assert.AreEqual("+tv", geo.CheckTvCommand);
        }

        [Test]
        public void SurfaceTowAndSalvageCustodyAdvisor_ReportsTowCapCustodyAndSafeUnload()
        {
            var tow = TacSimEconomyParsers.BuildSurfaceTowAndSalvageCustodyAdvisor(BuildWaveRDTradeFixture());
            Assert.AreEqual("surface_tow_custody_ready", tow.Status);
            Assert.AreEqual(2, tow.TowTonnageCapMultiple);
            Assert.AreEqual(1500, tow.TowReachCm);
            Assert.AreEqual(1, tow.PickupReachCells);
            Assert.AreEqual(64, tow.MaxTowActsPerSite);
            Assert.AreEqual(32, tow.MaxCustodyPerSite);
            Assert.IsTrue(tow.CoupledDriveBlocksSurveyMine);
            Assert.IsTrue(tow.FriendlyLoadReturnsCrewCancelsExtract);
            Assert.IsTrue(tow.WrittenOffLeaseRigReturnsNoClaim);
            Assert.IsTrue(tow.WholeUnloadNeverStrandsDeparture);
            Assert.AreEqual(4, tow.Rules.Count);
            Assert.AreEqual("+tv", tow.CheckTvCommand);
            Assert.AreEqual("+salvage", tow.CheckSalvageCommand);
            Assert.AreEqual("+bay ship", tow.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRDButtonsAndResetsState()
        {
            var root = new GameObject("WaveRDRoot");
            try
            {
                var trade = BuildWaveRDTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestGeologyLatticeRules);
                Assert.AreEqual("geology_claim_rules_ready", panels.LatestGeologyLatticeRules.Status);
                Assert.IsNotNull(panels.LatestSurfaceTowCustody);
                Assert.AreEqual("surface_tow_custody_ready", panels.LatestSurfaceTowCustody.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("geo_lattice_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("geo_lattice_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("geo_lattice_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_tow_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_tow_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_tow_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+survey",
                        "+tv",
                        "+tv",
                        "+salvage",
                        "+bay ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestGeologyLatticeRules);
                Assert.IsNull(panels.LatestSurfaceTowCustody);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
