using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QG: Space Ordnance Works Production & Reload Cost Estimator + Corridor Passenger Fare Negotiation & Follow-Up Directory.
    /// </summary>
    public sealed class TacSimWaveQGSpaceOrdnanceAndPassengersTests
    {
        private static TacSimTradeAndShipState BuildWaveQGTradeFixture(string venue = "ceres")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""ask"", ""good"": ""structural_alloys"", ""available_qty"": 200, ""unit_price_minor"": 40000, ""price_text"": ""400.00cr"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""ask"", ""good"": ""carbon_ore"", ""available_qty"": 200, ""unit_price_minor"": 4500, ""price_text"": ""45.00cr"", ""funded"": true }},
                    {{ ""id"": 3, ""side"": ""ask"", ""good"": ""volatiles"", ""available_qty"": 200, ""unit_price_minor"": 16000, ""price_text"": ""160.00cr"", ""funded"": true }},
                    {{ ""id"": 4, ""side"": ""ask"", ""good"": ""provisions"", ""available_qty"": 200, ""unit_price_minor"": 1000, ""price_text"": ""10.00cr"", ""funded"": true }}
                ],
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
        public void SpaceOrdnanceWorksEstimator_ComputesSharedBomAndReloadSavings()
        {
            var ord = TacSimEconomyParsers.BuildSpaceOrdnanceWorksEstimator(BuildWaveQGTradeFixture("ceres"));
            Assert.AreEqual(3, ord.Rows.Count);
            Assert.AreEqual(60500L, ord.SharedBatchBomMinor);
            Assert.AreEqual(200000L, ord.DrayFullPdVendorMinor);
            Assert.AreEqual(20167L, ord.DrayFullPdCraftedMinor);
            Assert.AreEqual(4940000L, ord.CorvetteFullReloadVendorMinor);

            var torp = ord.Rows.Find(r => r.RecipeId == "torpedo");
            Assert.IsNotNull(torp);
            Assert.AreEqual(800000L, torp.BatchRefValueMinor);
            Assert.AreEqual(92, torp.SavingsPct);
            Assert.AreEqual("+works/quote pd_box", ord.QuotePdBoxCommand);
            Assert.AreEqual("+works/quote torpedo", ord.QuoteTorpedoCommand);
            Assert.AreEqual("+bay ship", ord.CheckBayCommand);
        }

        [Test]
        public void CorridorPassengerDirectoryAdvisor_HighlightsLocalTravelerAndNetMargins()
        {
            var atCeres = TacSimEconomyParsers.BuildCorridorPassengerDirectoryAdvisor(BuildWaveQGTradeFixture("ceres"));
            Assert.AreEqual("local_traveler_available", atCeres.Status);
            Assert.IsNotNull(atCeres.LocalTraveler);
            Assert.AreEqual("Nadia Okafor-Sato", atCeres.LocalTraveler.Name);
            Assert.AreEqual(19000L, atCeres.LocalTraveler.OpeningNetMarginMinor);
            Assert.AreEqual(39000L, atCeres.LocalTraveler.MaxNetMarginMinor);
            Assert.AreEqual(78000L, atCeres.RoundTripMaxNetMinor);
            Assert.AreEqual("+passage", atCeres.CheckPassageCommand);
            Assert.AreEqual("+quest", atCeres.CheckQuestCommand);
            Assert.AreEqual("+ship/plan stickney", atCeres.PlanPassageLegCommand);

            var atStickney = TacSimEconomyParsers.BuildCorridorPassengerDirectoryAdvisor(BuildWaveQGTradeFixture("stickney"));
            Assert.IsNotNull(atStickney.LocalTraveler);
            Assert.AreEqual("Leila Mensah-Kovács", atStickney.LocalTraveler.Name);
            Assert.AreEqual("+ship/plan ceres", atStickney.PlanPassageLegCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQGButtonsAndResetsState()
        {
            var root = new GameObject("WaveQGRoot");
            try
            {
                var trade = BuildWaveQGTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSpaceOrdnanceWorks);
                Assert.AreEqual("works_ordnance_ready", panels.LatestSpaceOrdnanceWorks.Status);
                Assert.IsNotNull(panels.LatestCorridorPassengers);
                Assert.AreEqual("local_traveler_available", panels.LatestCorridorPassengers.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_ord_works_pd", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_ord_works_torp", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_ord_works_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("passenger_dir_desk", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("passenger_dir_quest", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("passenger_dir_plan", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+works/quote pd_box",
                        "+works/quote torpedo",
                        "+bay ship",
                        "+passage",
                        "+quest",
                        "+ship/plan stickney"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpaceOrdnanceWorks);
                Assert.IsNull(panels.LatestCorridorPassengers);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
