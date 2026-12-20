using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RG: Port Facility Sale Eligibility Gate + Freeport Prospecting License Grace & Entitlement Rules.
    /// </summary>
    public sealed class TacSimWaveRGFacilitySaleAndLicenseGraceTests
    {
        private static TacSimTradeAndShipState BuildWaveRGTradeFixture(string venue = "ceres")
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
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void FacilitySaleEligibilityAdvisor_EnforcesSellableKindsAndPublicYardRule()
        {
            var sale = TacSimEconomyParsers.BuildFacilitySaleEligibilityAdvisor(BuildWaveRGTradeFixture());
            Assert.AreEqual("facility_sale_gates_ready", sale.Status);
            Assert.AreEqual(3, sale.SellableFacilityKindCount);
            Assert.AreEqual(4, sale.NonSellableFacilityKindCount);
            Assert.IsTrue(sale.RequiresIdleNoOpenOrders);
            Assert.IsTrue(sale.RequiresEmptyStores);
            Assert.IsTrue(sale.RequiresZeroRunningDebt);
            Assert.IsTrue(sale.RequiresLocalPortSale);
            Assert.IsTrue(sale.SoldYardStaysPublic);
            Assert.AreEqual(4, sale.Rules.Count);
            Assert.AreEqual("+market", sale.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", sale.CheckVendorsCommand);
            Assert.AreEqual("+works/quote structural_alloys", sale.CheckWorksQuoteCommand);
        }

        [Test]
        public void ProspectingLicenseGraceAdvisor_ReportsGraceAuthorizationAndFrozenResidueGuard()
        {
            var lic = TacSimEconomyParsers.BuildProspectingLicenseGraceAdvisor(BuildWaveRGTradeFixture());
            Assert.AreEqual("license_grace_ready", lic.Status);
            Assert.AreEqual(2500, lic.FeeCr);
            Assert.AreEqual(168, lic.TermIcDays);
            Assert.AreEqual(28, lic.GraceIcDays);
            Assert.AreEqual(3600, lic.SettleWindowSecs);
            Assert.IsTrue(lic.OneLicensePerAccount);
            Assert.IsTrue(lic.GraceStillAuthorizes);
            Assert.IsTrue(lic.LapseReadPureNoTickWrite);
            Assert.IsTrue(lic.ExpiryForfeitsEscrowToRegistry);
            Assert.IsTrue(lic.UnpaidResidueStaysFrozen);
            Assert.AreEqual(3, lic.Rules.Count);
            Assert.AreEqual("+survey", lic.CheckSurveyCommand);
            Assert.AreEqual("+tv", lic.CheckTvCommand);
            Assert.AreEqual("+chart/ground", lic.CheckGroundChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRGButtonsAndResetsState()
        {
            var root = new GameObject("WaveRGRoot");
            try
            {
                var trade = BuildWaveRGTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFacilitySaleEligibility);
                Assert.AreEqual("facility_sale_gates_ready", panels.LatestFacilitySaleEligibility.Status);
                Assert.IsNotNull(panels.LatestProspectingLicenseGrace);
                Assert.AreEqual("license_grace_ready", panels.LatestProspectingLicenseGrace.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("facility_sale_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("facility_sale_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("facility_sale_works", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("licence_gate_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("licence_gate_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("licence_gate_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+works/quote structural_alloys",
                        "+survey",
                        "+tv",
                        "+chart/ground"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFacilitySaleEligibility);
                Assert.IsNull(panels.LatestProspectingLicenseGrace);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
