using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SX (PR 133): Space Mind Intent Applier &amp; Seat Rules + Ship Voyage Seal Epoch Lifecycle.
    /// </summary>
    public sealed class TacSimWaveSXSpaceApplierAndVoyageEpochTests
    {
        private static TacSimTradeAndShipState BuildWaveSXTradeFixture(string venue = "ceres")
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
        public void SpaceIntentApplierAdvisor_ReportsBlowdownSalvoCapAndAbsentSeats()
        {
            var app = TacSimEconomyParsers.BuildSpaceIntentApplierRulesAdvisor(BuildWaveSXTradeFixture());
            Assert.AreEqual("space_applier_rules_ready", app.Status);
            Assert.AreEqual(650, app.BlowdownHeatPermille);
            Assert.AreEqual(8, app.MaxTorpedoesPerSalvo);
            Assert.IsTrue(app.CuttingDriveAlwaysAllowed);
            Assert.IsTrue(app.ShotWithoutLockDropped);
            Assert.IsTrue(app.AbsentDroneKeepsHelmDropsCollector);
            Assert.IsTrue(app.SealedBackupLocksNoFireHouseAnswers);
            Assert.AreEqual(3, app.Rules.Count);
            Assert.AreEqual("+ship", app.CheckShipCommand);
            Assert.AreEqual("+minds", app.CheckMindsCommand);
            Assert.AreEqual("+core", app.CheckCoreCommand);
        }

        [Test]
        public void ShipVoyageEpochAdvisor_ReportsHangarScopeThreeRetriesAndBlackBoxPair()
        {
            var ep = TacSimEconomyParsers.BuildShipVoyageEpochRulesAdvisor(BuildWaveSXTradeFixture());
            Assert.AreEqual("ship_epoch_rules_ready", ep.Status);
            Assert.AreEqual(3, ep.MaxEpochAttemptsPerBoot);
            Assert.AreEqual("tacsim.ship_epoch", ep.EpochFamilyName);
            Assert.IsTrue(ep.OpensOnDepartClosesAtHangarPort);
            Assert.IsTrue(ep.InstantUsesDepartedAtNeverFireTime);
            Assert.IsTrue(ep.WritesBlackBoxMindSealedAndSortieClosed);
            Assert.AreEqual(3, ep.Rules.Count);
            Assert.AreEqual("+ship", ep.CheckShipCommand);
            Assert.AreEqual("+chart", ep.CheckChartCommand);
            Assert.AreEqual("+minds", ep.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSXButtonsAndResetsState()
        {
            var root = new GameObject("WaveSXRoot");
            try
            {
                var trade = BuildWaveSXTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSpaceIntentApplierRules);
                Assert.AreEqual("space_applier_rules_ready", panels.LatestSpaceIntentApplierRules.Status);
                Assert.IsNotNull(panels.LatestShipVoyageEpochRules);
                Assert.AreEqual("ship_epoch_rules_ready", panels.LatestShipVoyageEpochRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_app_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_app_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_app_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ship_ep_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ship_ep_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ship_ep_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+minds",
                        "+core",
                        "+ship",
                        "+chart",
                        "+minds"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpaceIntentApplierRules);
                Assert.IsNull(panels.LatestShipVoyageEpochRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
