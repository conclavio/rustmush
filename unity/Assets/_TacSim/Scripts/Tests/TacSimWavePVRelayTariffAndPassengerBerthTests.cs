using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PV: Entanglement Relay Service Tariff Economics + Passenger Cabin Berth & Provisions Margin Advisor.
    /// </summary>
    public sealed class TacSimWavePVRelayTariffAndPassengerBerthTests
    {
        private static TacSimTradeAndShipState BuildWavePVTradeFixture(string venue = "stickney", int storesDays = 10)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 300000,
                ""balance_text"": ""3,000.00cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 50, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""ask"", ""good"": ""instrument_boards"", ""available_qty"": 50, ""unit_price_minor"": 90000, ""price_text"": ""900.00cr"", ""funded"": true }},
                    {{ ""id"": 3, ""side"": ""ask"", ""good"": ""provisions"", ""available_qty"": 100, ""unit_price_minor"": 1000, ""price_text"": ""10.00cr"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}"",
                    ""stowage"": {{
                        ""cargo_kg"": 0,
                        ""cargo_limit_kg"": 100000,
                        ""cargo_l"": 0,
                        ""cargo_limit_l"": 120000,
                        ""tank_kg"": 40000,
                        ""tank_limit_kg"": 80000,
                        ""stores_days"": {storesDays},
                        ""stores_limit_days"": 120,
                        ""items"": []
                    }}
                }}
            }}"));
            return trade;
        }

        [Test]
        public void BuildRelayServiceTariffAdvisor_ComputesPaybackDaysAcrossSubscriptionAndRetailTiers()
        {
            var relay = TacSimEconomyParsers.BuildRelayServiceTariffAdvisor(BuildWavePVTradeFixture());
            Assert.AreEqual(350000L, relay.PairInputBomMinor, "2 alloys and 3 boards.");
        }

        [Test]
        public void BuildPassengerBerthEconomicsAdvisor_ComputesNetFareAndProvisionsTopUp()
        {
            var paxShort = TacSimEconomyParsers.BuildPassengerBerthEconomicsAdvisor(BuildWavePVTradeFixture("stickney", 10));
            Assert.AreEqual("top_up_provisions", paxShort.Status);
            Assert.IsNotNull(paxShort.LocalTraveler);
            Assert.AreEqual("leila", paxShort.LocalTraveler.Id);
            Assert.IsTrue(paxShort.LocalTraveler.HasFollowUpQuest);
            Assert.AreEqual(18000L, paxShort.LocalTraveler.OpeningNetMarginMinor);
            Assert.AreEqual(38000L, paxShort.LocalTraveler.MaxNetMarginMinor);
            Assert.AreEqual(14, paxShort.MissingProvisionsDays); // two people for 12 days, and 10 aboard
            Assert.AreEqual("+market/buy provisions 14", paxShort.BuyProvisionsPreviewCommand);

            var paxReady = TacSimEconomyParsers.BuildPassengerBerthEconomicsAdvisor(BuildWavePVTradeFixture("ceres", 24));
            Assert.AreEqual("local_traveler_ready", paxReady.Status);
            Assert.AreEqual("nadia", paxReady.LocalTraveler.Id);
            Assert.AreEqual(0, paxReady.MissingProvisionsDays);
            Assert.AreEqual(string.Empty, paxReady.BuyProvisionsPreviewCommand);
        }

        [Test]
        public void EconomyPanels_WavePVRelayTariffAndPassengerBerthButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePVRoot");
            try
            {
                var trade = BuildWavePVTradeFixture("stickney", 10);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRelayServiceTariff);
                Assert.IsNotNull(panels.LatestPassengerBerthEconomics);
                Assert.AreEqual("top_up_provisions", panels.LatestPassengerBerthEconomics.Status);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_tariff_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_tariff_stock", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_tariff_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pax_berth_passage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pax_berth_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pax_berth_stores", string.Empty));

                Assert.AreEqual(2, emitted.FindAll(c => c == "+relaypair").Count, "The pair and stock buttons both read.");
                Assert.IsFalse(emitted.Contains("+relaypair/stock"));
                Assert.Contains("+relayfleet", emitted);
                Assert.Contains("+passage", emitted);
                Assert.Contains("+ship", emitted);
                Assert.Contains("+market/buy provisions 14", emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRelayServiceTariff);
                Assert.IsNull(panels.LatestPassengerBerthEconomics);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
