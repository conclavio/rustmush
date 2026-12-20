using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SH (PR 117): Public Station Desk Affiliations + Port Vendor Storefront Vaults & Direct Clerk Withdraw Grants.
    /// </summary>
    public sealed class TacSimWaveSHDeskAffiliationsAndVendorVaultsTests
    {
        private static TacSimTradeAndShipState BuildWaveSHTradeFixture(string venue = "ceres")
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
        public void PublicDeskAffiliationsAdvisor_ReportsTwoCeresRepsMarkerAndSurveyFactor()
        {
            var desk = TacSimEconomyParsers.BuildPublicDeskAffiliationsAdvisor(BuildWaveSHTradeFixture());
            Assert.AreEqual("public_desk_affiliations_ready", desk.Status);
            Assert.AreEqual(2, desk.AuthoredCeresServiceRepsCount);
            Assert.IsTrue(desk.OneTimeMarkerSurvivesStaffEdits);
            Assert.IsTrue(desk.PriorExplicitStaffAffiliationWins);
            Assert.IsTrue(desk.OnlyNamedSurveyFactorLearnsCompletion);
            Assert.AreEqual(3, desk.Rules.Count);
            Assert.AreEqual("+survey", desk.CheckSurveyCommand);
            Assert.AreEqual("+coop", desk.CheckCoopCommand);
            Assert.AreEqual("+market/vendors", desk.CheckVendorsCommand);
        }

        [Test]
        public void VendorStorefrontVaultAdvisor_ReportsCatalogPacksClerkAndNonRetiringBids()
        {
            var vault = TacSimEconomyParsers.BuildVendorStorefrontVaultRulesAdvisor(BuildWaveSHTradeFixture());
            Assert.AreEqual("vendor_storefront_vaults_ready", vault.Status);
            Assert.AreEqual(4, vault.CatalogPacksLoadedOnApplyCount);
            Assert.AreEqual(1, vault.ClerksPerPort);
            Assert.IsTrue(vault.DirectClerkWithdrawNoMembership);
            Assert.IsTrue(vault.OneVaultPerBackingContainer);
            Assert.IsTrue(vault.ApplierPostsNoDrawListings);
            Assert.AreEqual(3, vault.Rules.Count);
            Assert.AreEqual("+market", vault.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", vault.CheckVendorsCommand);
            Assert.AreEqual("+works", vault.CheckWorksCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSHButtonsAndResetsState()
        {
            var root = new GameObject("WaveSHRoot");
            try
            {
                var trade = BuildWaveSHTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPublicDeskAffiliations);
                Assert.AreEqual("public_desk_affiliations_ready", panels.LatestPublicDeskAffiliations.Status);
                Assert.IsNotNull(panels.LatestVendorStorefrontVaultRules);
                Assert.AreEqual("vendor_storefront_vaults_ready", panels.LatestVendorStorefrontVaultRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("desk_bind_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("desk_bind_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("desk_bind_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("vendor_vault_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("vendor_vault_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("vendor_vault_works", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+survey",
                        "+coop",
                        "+market/vendors",
                        "+market",
                        "+market/vendors",
                        "+works"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPublicDeskAffiliations);
                Assert.IsNull(panels.LatestVendorStorefrontVaultRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
