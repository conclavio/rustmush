using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QL: Surface Mining Site Tenure, Block Prospectivity & Customs Duty Atlas + Slack Line Persistent Crew Directory.
    /// </summary>
    public sealed class TacSimWaveQLMiningTenureAndSlackLineCrewTests
    {
        private static TacSimTradeAndShipState BuildWaveQLTradeFixture(string venue = "ceres")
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
        public void MiningSiteTenureAtlas_Maps7SitesOccator5kBondAndRegionalCustoms()
        {
            var atlas = TacSimEconomyParsers.BuildMiningSiteTenureAtlas(BuildWaveQLTradeFixture("ceres"));
            Assert.AreEqual(7, atlas.SiteCount);
            Assert.AreEqual(7, atlas.Sites.Count);
            Assert.AreEqual(250000L, atlas.CeresLicenseFeeMinor);
            Assert.AreEqual(200000L, atlas.ClaimStakeMinor);
            Assert.AreEqual(500000L, atlas.OccatorOuterBondMinor);
            Assert.AreEqual(12, atlas.OccatorBonusBlocks);
            Assert.AreEqual(4, atlas.OccatorHeldBlocks);
            Assert.AreEqual(50, atlas.IsidisImportDutyPermille);
            Assert.AreEqual("strategic_ore", atlas.CeresRestrictedGood);

            var commons = atlas.Sites.Find(s => s.SiteId == "commons");
            Assert.IsNotNull(commons);
            Assert.AreEqual(400, commons.PreWorkedPermille);

            var occator = atlas.Sites.Find(s => s.SiteId == "occator");
            Assert.IsNotNull(occator);
            Assert.AreEqual("pallas_syndicate", occator.PaperIssuer);
            Assert.AreEqual(12, occator.BonusProspectivityBlockCount);

            var vesta = atlas.Sites.Find(s => s.SiteId == "rheasilvia");
            Assert.IsNotNull(vesta);
            Assert.AreEqual("36.2d", vesta.TransitFromCeresLabel);

            Assert.AreEqual("+chart/ground", atlas.CheckGroundChartCommand);
            Assert.AreEqual("+ship/plan commons", atlas.PlanCommonsCommand);
            Assert.AreEqual("+ship/plan occator", atlas.PlanOccatorCommand);
        }

        [Test]
        public void SlackLineCrewDirectory_ListsThreePersistentCrewWithExactDutyScopes()
        {
            var atCeres = TacSimEconomyParsers.BuildSlackLineCrewDirectory(BuildWaveQLTradeFixture("ceres"));
            Assert.IsTrue(atCeres.AtCeresSlackLinePort);
            Assert.AreEqual("at_slack_line_port", atCeres.Status);
            Assert.AreEqual(3, atCeres.CrewCount);
            Assert.AreEqual(2, atCeres.MiningCapableCount);
            Assert.AreEqual(1, atCeres.CommanderCapableCount);
            Assert.AreEqual(1, atCeres.CombatEscortCount);

            var sana = atCeres.Crew.Find(c => c.Name == "Sana Okonkwo");
            Assert.IsNotNull(sana);
            Assert.AreEqual("detachment_commander", sana.MissionScope);

            var rook = atCeres.Crew.Find(c => c.Name == "Rook Adeyemi");
            Assert.IsNotNull(rook);
            Assert.IsFalse(rook.CanMine);
            Assert.IsTrue(rook.CanEscortCombat);

            Assert.AreEqual("+sortie/crew", atCeres.CheckSortieCrewCommand);
            Assert.AreEqual("+sortie/plans", atCeres.CheckSortiePlansCommand);
            Assert.AreEqual("+tv", atCeres.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQLButtonsAndResetsState()
        {
            var root = new GameObject("WaveQLRoot");
            try
            {
                var trade = BuildWaveQLTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMiningSiteTenure);
                Assert.AreEqual("tenure_atlas_ready", panels.LatestMiningSiteTenure.Status);
                Assert.IsNotNull(panels.LatestSlackLineCrew);
                Assert.AreEqual("at_slack_line_port", panels.LatestSlackLineCrew.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_tenure_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_tenure_commons", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("site_tenure_occator", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("slack_crew_offers", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("slack_crew_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("slack_crew_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+ship/plan commons",
                        "+ship/plan occator",
                        "+sortie/crew",
                        "+sortie/plans",
                        "+tv"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMiningSiteTenure);
                Assert.IsNull(panels.LatestSlackLineCrew);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
