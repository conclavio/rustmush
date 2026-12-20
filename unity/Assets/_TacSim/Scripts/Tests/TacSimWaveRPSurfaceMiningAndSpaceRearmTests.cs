using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RP: Surface Ore Extraction Cycles, Blind-Core Room & Pocket Cursor + Space Ship Magazine Rearm Rules.
    /// </summary>
    public sealed class TacSimWaveRPSurfaceMiningAndSpaceRearmTests
    {
        private static TacSimTradeAndShipState BuildWaveRPTradeFixture(string venue = "ceres")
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
        public void SurfaceMiningCyclesAdvisor_ReportsYieldBandsBlindRoomAndDepositReroll()
        {
            var mine = TacSimEconomyParsers.BuildSurfaceMiningCyclesAdvisor(BuildWaveRPTradeFixture());
            Assert.AreEqual("surface_mining_cycles_ready", mine.Status);
            Assert.AreEqual(1, mine.Mk1LeanYieldT);
            Assert.AreEqual(2, mine.Mk1FairYieldT);
            Assert.AreEqual(3, mine.Mk1RichYieldT);
            Assert.AreEqual(3, mine.Mk1BlindCoreRoomT);
            Assert.AreEqual(24, mine.MaxPocketTonnes);
            Assert.AreEqual(64, mine.MaxCursorRows);
            Assert.AreEqual(1024, mine.MaxPocketNumber);
            Assert.AreEqual(8, mine.RunEndPrecedenceCount);
            Assert.IsTrue(mine.RockMultipliesCycleTime);
            Assert.IsTrue(mine.WorkedOutDepositRerolls);
            Assert.AreEqual(3, mine.Rules.Count);
            Assert.AreEqual("+tv", mine.CheckTvCommand);
            Assert.AreEqual("+chart/ground", mine.CheckGroundChartCommand);
            Assert.AreEqual("+survey", mine.CheckSurveyCommand);
        }

        [Test]
        public void SpaceMagazineRearmAdvisor_ReportsFiveHundredRoundBoxAndHoldBeforeStores()
        {
            var rearm = TacSimEconomyParsers.BuildSpaceMagazineRearmAdvisor(BuildWaveRPTradeFixture());
            Assert.AreEqual("space_rearm_rules_ready", rearm.Status);
            Assert.AreEqual(3, rearm.AmmoFamilyCount);
            Assert.AreEqual(500, rearm.PdBoxRounds);
            Assert.IsTrue(rearm.SpaceRearmWholeUnitsOnly);
            Assert.IsTrue(rearm.DrawsHoldBeforeWorkshopStores);
            Assert.IsTrue(rearm.GroundRearmRoundsUpUnit);
            Assert.IsTrue(rearm.ShortfallEscrowedAtCatalogPrice);
            Assert.AreEqual(3, rearm.Rules.Count);
            Assert.AreEqual("+bay ship", rearm.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", rearm.CheckBayQuoteCommand);
            Assert.AreEqual("+market", rearm.CheckMarketCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRPButtonsAndResetsState()
        {
            var root = new GameObject("WaveRPRoot");
            try
            {
                var trade = BuildWaveRPTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSurfaceMiningCycles);
                Assert.AreEqual("surface_mining_cycles_ready", panels.LatestSurfaceMiningCycles.Status);
                Assert.IsNotNull(panels.LatestSpaceMagazineRearm);
                Assert.AreEqual("space_rearm_rules_ready", panels.LatestSpaceMagazineRearm.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_mine_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_mine_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_mine_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mag_rearm_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mag_rearm_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mag_rearm_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+chart/ground",
                        "+survey",
                        "+bay ship",
                        "+bay/quote ship",
                        "+market"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSurfaceMiningCycles);
                Assert.IsNull(panels.LatestSpaceMagazineRearm);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
