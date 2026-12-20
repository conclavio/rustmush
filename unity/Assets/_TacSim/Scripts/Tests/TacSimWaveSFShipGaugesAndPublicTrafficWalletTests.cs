using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SF (PR 115): Ship Room Gauges & Truncated Capacity + Public Berth Boards & Pilot Wallet Semantics.
    /// </summary>
    public sealed class TacSimWaveSFShipGaugesAndPublicTrafficWalletTests
    {
        private static TacSimTradeAndShipState BuildWaveSFTradeFixture(string venue = "ceres")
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
        public void ShipRoomGaugesAdvisor_ReportsFiveInstrumentsTruncationAndDarkFallback()
        {
            var gauges = TacSimEconomyParsers.BuildShipRoomGaugesRulesAdvisor(BuildWaveSFTradeFixture());
            Assert.AreEqual("ship_gauges_ready", gauges.Status);
            Assert.AreEqual(5, gauges.NamedRoomInstrumentsCount);
            Assert.AreEqual(3, gauges.NamedCompartmentCount);
            Assert.IsTrue(gauges.TruncatesNeverRoundsUp);
            Assert.IsTrue(gauges.DarkReadOnCapacityError);
            Assert.IsTrue(gauges.FullFlagsEveryBindingMeasure);
            Assert.AreEqual(3, gauges.Rules.Count);
            Assert.AreEqual("+ship", gauges.CheckShipCommand);
            Assert.AreEqual("+ship/plan ceres", gauges.CheckShipPlanCommand);
            Assert.AreEqual("+market", gauges.CheckMarketCommand);
        }

        [Test]
        public void PublicTrafficAndWalletAdvisor_ReportsHeadDeparturePrivacyAndSelfCredit()
        {
            var pub = TacSimEconomyParsers.BuildPublicTrafficAndWalletRulesAdvisor(BuildWaveSFTradeFixture());
            Assert.AreEqual("public_traffic_wallet_ready", pub.Status);
            Assert.AreEqual(3, pub.WalletFieldsCount);
            Assert.IsTrue(pub.OnlyActiveHeadDeparturePublic);
            Assert.IsTrue(pub.HiddenOrgShownAsPrivateRegistry);
            Assert.IsTrue(pub.CreditReadsAnywhereNoDebtColumn);
            Assert.AreEqual(3, pub.Rules.Count);
            Assert.AreEqual("+credit", pub.CheckCreditCommand);
            Assert.AreEqual("+ship", pub.CheckShipCommand);
            Assert.AreEqual("+chart", pub.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSFButtonsAndResetsState()
        {
            var root = new GameObject("WaveSFRoot");
            try
            {
                var trade = BuildWaveSFTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestShipRoomGaugesRules);
                Assert.AreEqual("ship_gauges_ready", panels.LatestShipRoomGaugesRules.Status);
                Assert.IsNotNull(panels.LatestPublicTrafficAndWalletRules);
                Assert.AreEqual("public_traffic_wallet_ready", panels.LatestPublicTrafficAndWalletRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ship_gauges_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ship_gauges_plan", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ship_gauges_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("public_traffic_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("public_traffic_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("public_traffic_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+ship/plan ceres",
                        "+market",
                        "+credit",
                        "+ship",
                        "+chart"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestShipRoomGaugesRules);
                Assert.IsNull(panels.LatestPublicTrafficAndWalletRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
