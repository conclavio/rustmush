using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QP: Tycho Heavy Recovery & Relay Destruction Risk Advisor + Ground Arena Mobility & Objective Tactical Atlas.
    /// </summary>
    public sealed class TacSimWaveQPTychoRecoveryAndArenaAtlasTests
    {
        private static TacSimTradeAndShipState BuildWaveQPTradeFixture()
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
        public void TychoRecoveryAndRelayRiskAdvisor_ModelsLifterBayCrawlerTowAndRelayRisk()
        {
            var tycho = TacSimEconomyParsers.BuildTychoRecoveryAndRelayRiskAdvisor(BuildWaveQPTradeFixture());
            Assert.AreEqual("TMA-LF-01", tycho.LifterMark);
            Assert.AreEqual(600, tycho.LifterDryMassTonnes);
            Assert.AreEqual(430, tycho.LifterBayMassTonnes);
            Assert.AreEqual(1600, tycho.LifterBayVolumeM3);
            Assert.AreEqual(300, tycho.LifterCasualtyMassTonnes);
            Assert.IsTrue(tycho.LifterRequiresHeavyYard);
            Assert.AreEqual("TMA-CR-01", tycho.CrawlerMark);
            Assert.AreEqual(400, tycho.CrawlerTowCapTonnes);
            Assert.IsTrue(tycho.RelayCoreLossPermanent);
            Assert.IsTrue(tycho.RelayPowerLossRepairable);

            Assert.AreEqual("+salvage", tycho.CheckSalvageCommand);
            Assert.AreEqual("+yard/quote tycho_lifter", tycho.QuoteLifterCommand);
            Assert.AreEqual("+yard/quote tycho_crawler", tycho.QuoteCrawlerCommand);
        }

        [Test]
        public void ArenaMobilityAndObjectiveAtlas_MapsAllThree6v6Arenas()
        {
            var arenas = TacSimEconomyParsers.BuildArenaMobilityAndObjectiveAtlas(BuildWaveQPTradeFixture());
            Assert.AreEqual(3, arenas.ArenaCount);
            Assert.AreEqual(3, arenas.Arenas.Count);
            Assert.AreEqual(6, arenas.TeamSlotsPerSide);
            Assert.AreEqual(7, arenas.BluffHeightMeters);
            Assert.IsTrue(arenas.BluffClimbedByLegsOnly);

            var winter = arenas.Arenas.Find(a => a.ArenaId == "winter_valley");
            Assert.IsNotNull(winter);
            Assert.AreEqual(88, winter.WheeledPassablePct);
            Assert.AreEqual(95, winter.TrackedPassablePct);
            Assert.AreEqual(100, winter.LeggedPassablePct);
            Assert.AreEqual(20, winter.RoadGradePct);

            var mars = arenas.Arenas.Find(a => a.ArenaId == "mars_canyon");
            Assert.IsNotNull(mars);
            Assert.AreEqual(80, mars.MaxGradePct);
            Assert.AreEqual(120, mars.HoldDurationSeconds);

            Assert.AreEqual("+bay ship", arenas.CheckBayCommand);
            Assert.AreEqual("+minds", arenas.CheckMindsCommand);
            Assert.AreEqual("+core", arenas.CheckCoreCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQPButtonsAndResetsState()
        {
            var root = new GameObject("WaveQPRoot");
            try
            {
                var trade = BuildWaveQPTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTychoRecoveryRisk);
                Assert.AreEqual("tycho_recovery_ready", panels.LatestTychoRecoveryRisk.Status);
                Assert.IsNotNull(panels.LatestArenaMobilityAtlas);
                Assert.AreEqual("arena_atlas_ready", panels.LatestArenaMobilityAtlas.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tycho_spec_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tycho_spec_lifter", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tycho_spec_crawler", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_atlas_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_atlas_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("arena_atlas_core", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+salvage",
                        "+yard/quote tycho_lifter",
                        "+yard/quote tycho_crawler",
                        "+bay ship",
                        "+minds",
                        "+core"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTychoRecoveryRisk);
                Assert.IsNull(panels.LatestArenaMobilityAtlas);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
