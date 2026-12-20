using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RC: 6-DOF Docking Approach Envelope & Hard-Bounce Guard + Facility Upkeep, Idle Slot Discount & Mothball Recovery.
    /// </summary>
    public sealed class TacSimWaveRCSixDofDockingAndUpkeepMothballTests
    {
        private static TacSimTradeAndShipState BuildWaveRCTradeFixture(string venue = "ceres")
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
        public void SixDofDockingEnvelopeAdvisor_EnforcesAllFiveGatesAndBounceDamage()
        {
            var dock = TacSimEconomyParsers.BuildSixDofDockingEnvelopeAdvisor(BuildWaveRCTradeFixture());
            Assert.AreEqual("docking_envelope_ready", dock.Status);
            Assert.AreEqual(60, dock.DockingFps);
            Assert.AreEqual(3600, dock.MaxTapeFrames);
            Assert.AreEqual(60, dock.SessionTimeoutWallSecs);
            Assert.AreEqual(500, dock.MaxInitRangeM);
            Assert.AreEqual(15000, dock.MaxInitRelSpeedMmps);
            Assert.AreEqual(500, dock.MaxRangeZMm);
            Assert.AreEqual(250, dock.MaxLateralMm);
            Assert.AreEqual(300, dock.MaxLateralVelMmps);
            Assert.AreEqual(2000, dock.MaxAttitudeMdeg);
            Assert.AreEqual(3000, dock.MaxRollMdeg);
            Assert.AreEqual(500, dock.MaxAngRateMdegS);
            Assert.AreEqual(100, dock.MinClosureMmps);
            Assert.AreEqual(800, dock.MaxClosureMmps);
            Assert.AreEqual(15, dock.CollarScrapeFrontArmorDamage);
            Assert.AreEqual(2, dock.TowLineDryMassMultiple);
            Assert.AreEqual(5, dock.Gates.Count);
            Assert.AreEqual("+ship", dock.CheckShipCommand);
            Assert.AreEqual("+bay ship", dock.CheckBayCommand);
            Assert.AreEqual("+salvage", dock.CheckSalvageCommand);
        }

        [Test]
        public void FacilityUpkeepAndMothballAdvisor_ExposesIdleDiscountThrottleAndReopenReserve()
        {
            var upkeep = TacSimEconomyParsers.BuildFacilityUpkeepAndMothballAdvisor(BuildWaveRCTradeFixture());
            Assert.AreEqual("upkeep_mothball_ready", upkeep.Status);
            Assert.AreEqual(150, upkeep.PayrollPerHeadCr);
            Assert.AreEqual(100, upkeep.IdleSlotPermille);
            Assert.AreEqual(7, upkeep.ReopenStandingReserveDays);
            Assert.AreEqual(7, upkeep.MaxCatchUpDays);
            Assert.AreEqual(3600, upkeep.TallyCheckpointIcSecs);
            Assert.AreEqual(10, upkeep.ArrearsAskThrottlePctPerIcWeek);
            Assert.IsTrue(upkeep.CustomerEscrowRunsWhileMothballed);
            Assert.IsTrue(upkeep.MothballPausesStandingShare);
            Assert.IsTrue(upkeep.UpkeepPaidToSink);
            Assert.AreEqual(4, upkeep.Rules.Count);
            Assert.AreEqual("+market", upkeep.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", upkeep.CheckVendorsCommand);
            Assert.AreEqual("+coop", upkeep.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRCButtonsAndResetsState()
        {
            var root = new GameObject("WaveRCRoot");
            try
            {
                var trade = BuildWaveRCTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSixDofDockingEnvelope);
                Assert.AreEqual("docking_envelope_ready", panels.LatestSixDofDockingEnvelope.Status);
                Assert.IsNotNull(panels.LatestFacilityUpkeepMothball);
                Assert.AreEqual("upkeep_mothball_ready", panels.LatestFacilityUpkeepMothball.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("docking_gate_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("docking_gate_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("docking_gate_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("upkeep_moth_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("upkeep_moth_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("upkeep_moth_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+bay ship",
                        "+salvage",
                        "+market",
                        "+market/vendors",
                        "+coop"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSixDofDockingEnvelope);
                Assert.IsNull(panels.LatestFacilityUpkeepMothball);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
