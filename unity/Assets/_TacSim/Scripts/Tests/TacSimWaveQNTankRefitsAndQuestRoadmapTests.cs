using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QN: Line Tank Refit Variant Blueprint Advisor + Corridor Quest & Progression Roadmap Advisor.
    /// </summary>
    public sealed class TacSimWaveQNTankRefitsAndQuestRoadmapTests
    {
        private static TacSimTradeAndShipState BuildWaveQNTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray_p"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }
            }"));
            return trade;
        }

        [Test]
        public void LineTankVariantRefitAdvisor_BlueprintsAllFiveVariants()
        {
            var refits = TacSimEconomyParsers.BuildLineTankVariantRefitAdvisor(BuildWaveQNTradeFixture());
            Assert.AreEqual(5, refits.VariantCount);
            Assert.AreEqual(5, refits.Variants.Count);
            Assert.AreEqual(400, refits.BaseHullArmorFront);
            Assert.AreEqual("II", refits.BaseCoreClass);
            foreach (var v in refits.Variants) Assert.IsTrue(v.KeepsCannon105);

            var ecm = refits.Variants.Find(v => v.UnitId == "line_tank_ecm");
            Assert.IsNotNull(ecm);
            Assert.AreEqual("pod_ecm", ecm.WorksRecipeId);
            Assert.AreEqual(1440000L, ecm.VendorBuybackUnitMinor);

            var laser = refits.Variants.Find(v => v.UnitId == "line_tank_laser");
            Assert.IsNotNull(laser);
            Assert.AreEqual("mount_laser", laser.WorksRecipeId);
            Assert.AreEqual(160, laser.WorksWorkUnits);

            var thermal = refits.Variants.Find(v => v.UnitId == "line_tank_thermal");
            Assert.IsNotNull(thermal);
            Assert.IsTrue(thermal.ReplacesVisualSight);

            Assert.AreEqual("+bay ship", refits.CheckBayCommand);
            Assert.AreEqual("+works/quote pod_ecm", refits.QuoteEcmPodCommand);
            Assert.AreEqual("+works/quote mount_laser", refits.QuoteLaserMountCommand);
        }

        [Test]
        public void CorridorQuestRoadmapAdvisor_MapsAllSixteenQuestsAndLeilaBranch()
        {
            var road = TacSimEconomyParsers.BuildCorridorQuestRoadmapAdvisor(BuildWaveQNTradeFixture());
            Assert.AreEqual(16, road.TotalShippedQuests);
            Assert.AreEqual(7, road.GuidedStepCount);
            Assert.AreEqual(70, road.GuidedTotalTrustGain);
            Assert.AreEqual(35, road.GuidedTotalDispositionGain);
            Assert.AreEqual(2, road.LeilaBranchChoiceCount);
            Assert.AreEqual("tacsim.leila_next_work", road.LeilaChoiceGroupId);
            Assert.AreEqual(4, road.Tracks.Count);

            var leila = road.Tracks.Find(t => t.TrackId == "leila_branch");
            Assert.IsNotNull(leila);
            Assert.IsTrue(leila.MutuallyExclusive);

            Assert.AreEqual("+quest", road.CheckQuestCommand);
            Assert.AreEqual("+coop", road.CheckCoopCommand);
            Assert.AreEqual("+passage", road.CheckPassageCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQNButtonsAndResetsState()
        {
            var root = new GameObject("WaveQNRoot");
            try
            {
                var trade = BuildWaveQNTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestLineTankVariantRefit);
                Assert.AreEqual("tank_refits_ready", panels.LatestLineTankVariantRefit.Status);
                Assert.IsNotNull(panels.LatestCorridorQuestRoadmap);
                Assert.AreEqual("quest_roadmap_ready", panels.LatestCorridorQuestRoadmap.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tank_refit_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tank_refit_ecm", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tank_refit_laser", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("quest_road_list", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("quest_road_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("quest_road_passage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+works/quote pod_ecm",
                        "+works/quote mount_laser",
                        "+quest",
                        "+coop",
                        "+passage"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestLineTankVariantRefit);
                Assert.IsNull(panels.LatestCorridorQuestRoadmap);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
