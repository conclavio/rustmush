using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SE (PR 114): Conservation-of-Matter Census + Organization Haul Storefront Ask Squaring.
    /// </summary>
    public sealed class TacSimWaveSEMatterCensusAndStorefrontHaulSquaringTests
    {
        private static TacSimTradeAndShipState BuildWaveSETradeFixture(string venue = "ceres")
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
        public void MatterCensusConservationAdvisor_ReportsNineteenTermsAndBoundedScans()
        {
            var census = TacSimEconomyParsers.BuildMatterCensusConservationAdvisor(BuildWaveSETradeFixture());
            Assert.AreEqual("matter_census_ready", census.Status);
            Assert.AreEqual(9, census.ChainBulkGoodsCount);
            Assert.AreEqual(2, census.ExtraCountedBulkCount);
            Assert.AreEqual(5, census.SourceTermsCount);
            Assert.AreEqual(14, census.HoldingAndSinkTermsCount);
            Assert.AreEqual(256, census.ScanPageSize);
            Assert.AreEqual(4096, census.MaxScanPages);
            Assert.IsTrue(census.ZeroDriftWindowInvariant);
            Assert.AreEqual(3, census.Rules.Count);
            Assert.AreEqual("+market", census.CheckMarketCommand);
            Assert.AreEqual("+works", census.CheckWorksCommand);
            Assert.AreEqual("+yard", census.CheckYardCommand);
        }

        [Test]
        public void StorefrontHaulSquaringAdvisor_ReportsAskFloorAtomicOutboxAndQuoteSafety()
        {
            var sq = TacSimEconomyParsers.BuildStorefrontHaulSquaringAdvisor(BuildWaveSETradeFixture());
            Assert.AreEqual("haul_square_ready", sq.Status);
            Assert.AreEqual(1, sq.MinStandingListingUnits);
            Assert.IsTrue(sq.SquaredInSameOutboxAsListing);
            Assert.IsTrue(sq.WaitsForUnsettledDrawQuotes);
            Assert.IsTrue(sq.AdjustsBothLoadAndDeliveryLegs);
            Assert.AreEqual(3, sq.Rules.Count);
            Assert.AreEqual("+market", sq.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", sq.CheckVendorsCommand);
            Assert.AreEqual("+ship", sq.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSEButtonsAndResetsState()
        {
            var root = new GameObject("WaveSERoot");
            try
            {
                var trade = BuildWaveSETradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMatterCensusConservation);
                Assert.AreEqual("matter_census_ready", panels.LatestMatterCensusConservation.Status);
                Assert.IsNotNull(panels.LatestStorefrontHaulSquaring);
                Assert.AreEqual("haul_square_ready", panels.LatestStorefrontHaulSquaring.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("matter_census_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("matter_census_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("matter_census_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_square_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_square_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_square_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+works",
                        "+yard",
                        "+market",
                        "+market/vendors",
                        "+ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMatterCensusConservation);
                Assert.IsNull(panels.LatestStorefrontHaulSquaring);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
