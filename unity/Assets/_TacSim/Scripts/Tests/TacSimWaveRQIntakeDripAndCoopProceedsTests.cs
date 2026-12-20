using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RQ (PR 100): Port Stock Clerk Intake Drip & Lapsed-Hold Release + Co-op Proceeds Margin Share Rules.
    /// </summary>
    public sealed class TacSimWaveRQIntakeDripAndCoopProceedsTests
    {
        private static TacSimTradeAndShipState BuildWaveRQTradeFixture(string venue = "ceres")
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
        public void PortIntakeDripAdvisor_ReportsDailyCapBankedDripAndOwnerScopedHoldRelease()
        {
            var drip = TacSimEconomyParsers.BuildPortIntakeDripAndHoldReleaseAdvisor(BuildWaveRQTradeFixture());
            Assert.AreEqual("port_intake_drip_ready", drip.Status);
            Assert.AreEqual(64, drip.MaxClerkRows);
            Assert.AreEqual(3, drip.MaxStockAttemptsPerBoot);
            Assert.AreEqual(1, drip.MaxDripsPerIcDay);
            Assert.AreEqual(1, drip.MaxBankedDripsAtCap);
            Assert.AreEqual(64, drip.MaxReleasingInFlight);
            Assert.AreEqual(24, drip.ReleaseGraceFires);
            Assert.AreEqual(240, drip.ReleaseWatchFires);
            Assert.IsTrue(drip.LapsedHoldReleasedAsVaultOwner);
            Assert.IsTrue(drip.DowntimeAccruesAtMostOneDrip);
            Assert.AreEqual(3, drip.Rules.Count);
            Assert.AreEqual("+market", drip.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", drip.CheckVendorsCommand);
            Assert.AreEqual("+market/depth tacsim:metal_ore", drip.CheckOreDepthCommand);
        }

        [Test]
        public void CoopProceedsShareRulesAdvisor_ReportsPermilleReferenceTiersAndFrozenBuyout()
        {
            var share = TacSimEconomyParsers.BuildCoopProceedsShareRulesAdvisor(BuildWaveRQTradeFixture());
            Assert.AreEqual("coop_proceeds_share_ready", share.Status);
            Assert.AreEqual(250, share.DefaultSharePermille);
            Assert.AreEqual(300, share.KirkwoodHoldSharePermille);
            Assert.AreEqual(3, share.ReferenceTiersCount);
            Assert.IsTrue(share.FloorRoundsInPilotFavor);
            Assert.IsTrue(share.ZeroShareAtOrBelowReference);
            Assert.IsTrue(share.OrgAskOfCharteredHoldRefused);
            Assert.IsTrue(share.GraduatedEnrollmentFoldsZeroShare);
            Assert.IsTrue(share.BuyoutPriceFrozenAtEnrollment);
            Assert.AreEqual(3, share.Rules.Count);
            Assert.AreEqual("+coop", share.CheckCoopCommand);
            Assert.AreEqual("+market", share.CheckMarketCommand);
            Assert.AreEqual("+ship", share.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRQButtonsAndResetsState()
        {
            var root = new GameObject("WaveRQRoot");
            try
            {
                var trade = BuildWaveRQTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPortIntakeDripAndHoldRelease);
                Assert.AreEqual("port_intake_drip_ready", panels.LatestPortIntakeDripAndHoldRelease.Status);
                Assert.IsNotNull(panels.LatestCoopProceedsShareRules);
                Assert.AreEqual("coop_proceeds_share_ready", panels.LatestCoopProceedsShareRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("intake_drip_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("intake_drip_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("intake_drip_ore", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_share_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_share_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("coop_share_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+market/depth tacsim:metal_ore",
                        "+coop",
                        "+market",
                        "+ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPortIntakeDripAndHoldRelease);
                Assert.IsNull(panels.LatestCoopProceedsShareRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
