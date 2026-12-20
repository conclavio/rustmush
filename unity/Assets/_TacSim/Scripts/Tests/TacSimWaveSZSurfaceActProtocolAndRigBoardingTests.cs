using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SZ (PR 135): Two-Action Surface Act Protocol + Physical Rig Boarding &amp; Console Release Gate.
    /// </summary>
    public sealed class TacSimWaveSZSurfaceActProtocolAndRigBoardingTests
    {
        private static TacSimTradeAndShipState BuildWaveSZTradeFixture(string venue = "ceres")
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
        public void SurfaceActProtocolAdvisor_ReportsTwoActionsImpliedLaunchAndReserveRules()
        {
            var act = TacSimEconomyParsers.BuildSurfaceActProtocolRulesAdvisor(BuildWaveSZTradeFixture());
            Assert.AreEqual("surface_act_protocol_rules_ready", act.Status);
            Assert.AreEqual(2, act.SurfaceActionPairCount);
            Assert.AreEqual(5, act.BatteryReserveFloorPercent);
            Assert.IsTrue(act.ScanOrSoundFromBayPrependsLaunch);
            Assert.IsTrue(act.OnlyMiningReadsLicenseAndTenure);
            Assert.IsTrue(act.LivePlanBlocksHandStart);
            Assert.IsTrue(act.UnloadReadsNoLicenseTenureOrBattery);
            Assert.AreEqual(3, act.Rules.Count);
            Assert.AreEqual("+tv", act.CheckTvCommand);
            Assert.AreEqual("+chart/ground", act.CheckGroundChartCommand);
            Assert.AreEqual("+survey", act.CheckSurveyCommand);
        }

        [Test]
        public void RigBoardingConsoleAdvisor_ReportsSingleConsoleBilletGuardAndFlightLock()
        {
            var brd = TacSimEconomyParsers.BuildRigBoardingConsoleRulesAdvisor(BuildWaveSZTradeFixture());
            Assert.AreEqual("rig_boarding_console_rules_ready", brd.Status);
            Assert.AreEqual(1, brd.RequiredAuthoredHelmConsoles);
            Assert.IsTrue(brd.ArmedRigConsoleAddsSensorsAndFire);
            Assert.IsTrue(brd.MustBeInSelectedCarrierBay);
            Assert.IsTrue(brd.RefusesIfAnotherOccupiesHelm);
            Assert.IsTrue(brd.LeavingBlocksOnOpenFlightOrHeldControl);
            Assert.AreEqual(3, brd.Rules.Count);
            Assert.AreEqual("+tv", brd.CheckTvCommand);
            Assert.AreEqual("+bay ship", brd.CheckBayCommand);
            Assert.AreEqual("+sortie/crew", brd.CheckSortieCrewCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSZButtonsAndResetsState()
        {
            var root = new GameObject("WaveSZRoot");
            try
            {
                var trade = BuildWaveSZTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSurfaceActProtocolRules);
                Assert.AreEqual("surface_act_protocol_rules_ready", panels.LatestSurfaceActProtocolRules.Status);
                Assert.IsNotNull(panels.LatestRigBoardingConsoleRules);
                Assert.AreEqual("rig_boarding_console_rules_ready", panels.LatestRigBoardingConsoleRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_act_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_act_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("surf_act_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_brd_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_brd_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_brd_crew", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+tv",
                        "+chart/ground",
                        "+survey",
                        "+tv",
                        "+bay ship",
                        "+sortie/crew"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSurfaceActProtocolRules);
                Assert.IsNull(panels.LatestRigBoardingConsoleRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
