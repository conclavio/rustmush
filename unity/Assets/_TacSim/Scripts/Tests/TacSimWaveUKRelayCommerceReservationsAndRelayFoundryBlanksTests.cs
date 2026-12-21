using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UK (PR 172): Relay Message Commerce Reservations + Relay Foundry Blanks & Pair Cap.
    /// </summary>
    public sealed class TacSimWaveUKRelayCommerceReservationsAndRelayFoundryBlanksTests
    {
        private static TacSimTradeAndShipState BuildWaveUKTradeFixture(string venue = "ceres")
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
        public void RelayCommerceReservationAdvisor_ReportsPurposeOperatingAccountSevenDayGcAndBootAudit()
        {
            var cmr = TacSimEconomyParsers.BuildRelayCommerceReservationRulesAdvisor(BuildWaveUKTradeFixture());
            Assert.AreEqual("relay_commerce_reservation_rules_ready", cmr.Status);
            Assert.AreEqual("relay.message", cmr.ReservationPurpose);
            Assert.AreEqual("Malapert Exchange/operating", cmr.OperatingAccountName);
            Assert.AreEqual(7, cmr.TerminalHoldRetentionRealDays);
            Assert.IsTrue(cmr.CapturesAtFirstTransmissionOrReleasesUnconsumed);
            Assert.IsTrue(cmr.BootRefusesOrphanReservationsAndSecondCapitalization);
            Assert.AreEqual(3, cmr.Rules.Count);
            Assert.AreEqual("+relayfleet", cmr.CheckRelayFleetCommand);
            Assert.AreEqual("+credit", cmr.CheckCreditCommand);
            Assert.AreEqual("+market", cmr.CheckMarketCommand);
        }

        [Test]
        public void RelayFoundryBlanksAdvisor_ReportsPackV2EightBlanksThirteenPairsAndCradleRetention()
        {
            var fnd = TacSimEconomyParsers.BuildRelayFoundryBlanksRulesAdvisor(BuildWaveUKTradeFixture());
            Assert.AreEqual("relay_foundry_blanks_rules_ready", fnd.Status);
            Assert.AreEqual(2, fnd.ManufacturePackVersion);
            Assert.AreEqual(8, fnd.InitialStaffStockBlanks);
            Assert.AreEqual(13, fnd.DefaultInstallablePrivatePairs);
            Assert.AreEqual(2, fnd.NodesConsumedPerPrivatePair);
            Assert.IsTrue(fnd.DismountedFleetPairRetainsOriginalCradles);
            Assert.AreEqual(3, fnd.Rules.Count);
            Assert.AreEqual("+relaypair", fnd.CheckRelayPairCommand);
            Assert.AreEqual("+relaypair/stock", fnd.CheckRelayStockCommand);
            Assert.AreEqual("+relayfleet", fnd.CheckRelayFleetCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUKButtonsAndResetsState()
        {
            var root = new GameObject("WaveUKRoot");
            try
            {
                var trade = BuildWaveUKTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRelayCommerceReservationRules);
                Assert.AreEqual("relay_commerce_reservation_rules_ready", panels.LatestRelayCommerceReservationRules.Status);
                Assert.IsNotNull(panels.LatestRelayFoundryBlanksRules);
                Assert.AreEqual("relay_foundry_blanks_rules_ready", panels.LatestRelayFoundryBlanksRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_cmr_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_cmr_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_cmr_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_fnd_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_fnd_stock", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rly_fnd_fleet", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relayfleet",
                        "+credit",
                        "+market",
                        "+relaypair",
                        "+relaypair/stock",
                        "+relayfleet",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRelayCommerceReservationRules);
                Assert.IsNull(panels.LatestRelayFoundryBlanksRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
