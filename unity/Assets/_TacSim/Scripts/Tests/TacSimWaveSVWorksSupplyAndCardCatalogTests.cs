using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SV (PR 131): Works House Storefront Auto-Buy Supply + Immutable Arena Runtime Card Catalog.
    /// </summary>
    public sealed class TacSimWaveSVWorksSupplyAndCardCatalogTests
    {
        private static TacSimTradeAndShipState BuildWaveSVTradeFixture(string venue = "stickney")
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
        public void WorksHouseSupplyAdvisor_ReportsOneLotDailyAskFirstAndSoldWorksStop()
        {
            var sup = TacSimEconomyParsers.BuildWorksHouseSupplyRulesAdvisor(BuildWaveSVTradeFixture());
            Assert.AreEqual("works_house_supply_rules_ready", sup.Status);
            Assert.AreEqual(1, sup.LotsPerIcDayPerRow);
            Assert.AreEqual(1, sup.MaxExcessOverFloorLots);
            Assert.IsTrue(sup.LowersAskBeforeMovingLot);
            Assert.IsTrue(sup.WaitsForUnsettledDrawQuote);
            Assert.IsTrue(sup.NeverBuysForPlayersOrSoldWorks);
            Assert.IsTrue(sup.RestartRederivesInFlightWithoutDoublePay);
            Assert.AreEqual(3, sup.Rules.Count);
            Assert.AreEqual("+works", sup.CheckWorksCommand);
            Assert.AreEqual("+market", sup.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", sup.CheckVendorsCommand);
        }

        [Test]
        public void RuntimeCardCatalogAdvisor_ReportsFiveTwelveDefsTwoMibAndTamperRefusal()
        {
            var cat = TacSimEconomyParsers.BuildRuntimeCardCatalogRulesAdvisor(BuildWaveSVTradeFixture());
            Assert.AreEqual("runtime_card_catalog_rules_ready", cat.Status);
            Assert.AreEqual(512, cat.MaxCardDefinitions);
            Assert.AreEqual(2097152, cat.MaxCardCatalogBytes);
            Assert.AreEqual("tacsim.card-program.v1", cat.CanonicalDigestDomain);
            Assert.IsTrue(cat.DeduplicatedAcrossMatchingHulls);
            Assert.IsTrue(cat.MissingOrTamperedCardRefusesAdmission);
            Assert.IsTrue(cat.NeverReconstructsPresetOrDefault);
            Assert.AreEqual(3, cat.Rules.Count);
            Assert.AreEqual("+minds", cat.CheckMindsCommand);
            Assert.AreEqual("+core", cat.CheckCoreCommand);
            Assert.AreEqual("+ship", cat.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSVButtonsAndResetsState()
        {
            var root = new GameObject("WaveSVRoot");
            try
            {
                var trade = BuildWaveSVTradeFixture("stickney");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestWorksHouseSupplyRules);
                Assert.AreEqual("works_house_supply_rules_ready", panels.LatestWorksHouseSupplyRules.Status);
                Assert.IsNotNull(panels.LatestRuntimeCardCatalogRules);
                Assert.AreEqual("runtime_card_catalog_rules_ready", panels.LatestRuntimeCardCatalogRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_sup_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_sup_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("works_sup_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("card_cat_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("card_cat_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("card_cat_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+works",
                        "+market",
                        "+market/vendors",
                        "+minds",
                        "+core",
                        "+ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestWorksHouseSupplyRules);
                Assert.IsNull(panels.LatestRuntimeCardCatalogRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
