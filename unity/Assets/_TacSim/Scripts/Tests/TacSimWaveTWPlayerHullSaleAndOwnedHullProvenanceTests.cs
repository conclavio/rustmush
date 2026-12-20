using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TW (PR 158): Player-to-Player Hull Sale & State Digest + Owned-Hull Provenance & Org Helm.
    /// </summary>
    public sealed class TacSimWaveTWPlayerHullSaleAndOwnedHullProvenanceTests
    {
        private static TacSimTradeAndShipState BuildWaveTWTradeFixture(string venue = "ceres")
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
        public void PlayerHullSaleAdvisor_ReportsCatalogPackCoredRoutingCleanAdmissionDigestAndAtomicHoldRehome()
        {
            var sal = TacSimEconomyParsers.BuildPlayerHullSaleRulesAdvisor(BuildWaveTWTradeFixture());
            Assert.AreEqual("player_hull_sale_rules_ready", sal.Status);
            Assert.AreEqual("tacsim.hulls", sal.HullCatalogPack);
            Assert.IsTrue(sal.CoredHullRoutedToPrivateCoreOffer);
            Assert.IsTrue(sal.LocalDockedEmptyHoldAndNoOccupantsRequired);
            Assert.IsTrue(sal.StateDigestBlocksPostQuoteStripOrFit);
            Assert.IsTrue(sal.HoldVaultRehomedToBuyerAtomically);
            Assert.AreEqual(3, sal.Rules.Count);
            Assert.AreEqual("+market", sal.CheckMarketCommand);
            Assert.AreEqual("+ship", sal.CheckShipCommand);
            Assert.AreEqual("+core", sal.CheckCoreCommand);
        }

        [Test]
        public void OwnedHullProvenanceAdvisor_ReportsSixteenPartsSeparatePoolDigestOrgDeployAndSingleFlyer()
        {
            var own = TacSimEconomyParsers.BuildOwnedHullProvenanceRulesAdvisor(BuildWaveTWTradeFixture());
            Assert.AreEqual("owned_hull_provenance_rules_ready", own.Status);
            Assert.AreEqual(16, own.MaxProvenanceParts);
            Assert.IsTrue(own.SeparateFromProgramSeedPool);
            Assert.IsTrue(own.ProvenancePinsDesignDigestKitAndPartLots);
            Assert.IsTrue(own.OrgDeployGrantEnablesNonOfficerHelm);
            Assert.IsTrue(own.SingleOrgFlyerAtATime);
            Assert.AreEqual(3, own.Rules.Count);
            Assert.AreEqual("+ship", own.CheckShipCommand);
            Assert.AreEqual("+yard", own.CheckYardCommand);
            Assert.AreEqual("+coop", own.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTWButtonsAndResetsState()
        {
            var root = new GameObject("WaveTWRoot");
            try
            {
                var trade = BuildWaveTWTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPlayerHullSaleRules);
                Assert.AreEqual("player_hull_sale_rules_ready", panels.LatestPlayerHullSaleRules.Status);
                Assert.IsNotNull(panels.LatestOwnedHullProvenanceRules);
                Assert.AreEqual("owned_hull_provenance_rules_ready", panels.LatestOwnedHullProvenanceRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hul_sal_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hul_sal_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hul_sal_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("own_prv_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("own_prv_yard", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("own_prv_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+ship",
                        "+core",
                        "+ship",
                        "+yard",
                        "+coop",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPlayerHullSaleRules);
                Assert.IsNull(panels.LatestOwnedHullProvenanceRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
