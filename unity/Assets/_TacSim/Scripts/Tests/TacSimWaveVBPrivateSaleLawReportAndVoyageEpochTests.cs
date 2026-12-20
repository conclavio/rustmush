using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VB (PR 189): Restricted Private-Sale Law Reports + Ship Voyage Seal Epoch.
    /// </summary>
    public sealed class TacSimWaveVBPrivateSaleLawReportAndVoyageEpochTests
    {
        private static TacSimTradeAndShipState BuildWaveVBTradeFixture(string venue = "ceres")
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
        public void PrivateSaleLawReportAdvisor_ReportsSixteenReceiptsTwentyFourHourWindowAndAnonymousTwentyPercentShare()
        {
            var law = TacSimEconomyParsers.BuildPrivateSaleLawReportRulesAdvisor(BuildWaveVBTradeFixture());
            Assert.AreEqual("private_sale_law_report_rules_ready", law.Status);
            Assert.AreEqual(16, law.MaxReceiptsPerParty);
            Assert.AreEqual(86400, law.ReportWindowIcSeconds);
            Assert.AreEqual(16, law.MaxOfferRows);
            Assert.AreEqual(4096, law.MaxLandedCache);
            Assert.AreEqual(20, law.ReporterFineSharePercent);
            Assert.IsTrue(law.OffenderNeverToldReporterIdentity);
            Assert.AreEqual(3, law.Rules.Count);
            Assert.AreEqual("+market", law.CheckMarketCommand);
            Assert.AreEqual("+credit", law.CheckCreditCommand);
            Assert.AreEqual("+ship", law.CheckShipCommand);
        }

        [Test]
        public void ShipVoyageSealEpochAdvisor_ReportsFamilyThreeAttemptsHangarScopeAndDepartedAtAnchor()
        {
            var epc = TacSimEconomyParsers.BuildShipVoyageSealEpochRulesAdvisor(BuildWaveVBTradeFixture());
            Assert.AreEqual("ship_voyage_seal_epoch_rules_ready", epc.Status);
            Assert.AreEqual("tacsim.ship_epoch", epc.EpochFamilyId);
            Assert.AreEqual(3, epc.MaxEpochAttemptsPerBoot);
            Assert.IsTrue(epc.StaysOpenAcrossMiningAndFieldSites);
            Assert.IsTrue(epc.LapsedBurnOpensNothing);
            Assert.IsTrue(epc.TimestampsAnchoredToDepartedAtNeverFire);
            Assert.AreEqual(3, epc.Rules.Count);
            Assert.AreEqual("+ship", epc.CheckShipCommand);
            Assert.AreEqual("+chart", epc.CheckChartCommand);
            Assert.AreEqual("+minds", epc.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVBButtonsAndResetsState()
        {
            var root = new GameObject("WaveVBRoot");
            try
            {
                var trade = BuildWaveVBTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPrivateSaleLawReportRules);
                Assert.AreEqual("private_sale_law_report_rules_ready", panels.LatestPrivateSaleLawReportRules.Status);
                Assert.IsNotNull(panels.LatestShipVoyageSealEpochRules);
                Assert.AreEqual("ship_voyage_seal_epoch_rules_ready", panels.LatestShipVoyageSealEpochRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("law_rpt_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("law_rpt_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("law_rpt_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("shp_epc_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("shp_epc_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("shp_epc_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+credit",
                        "+ship",
                        "+ship",
                        "+chart",
                        "+minds",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPrivateSaleLawReportRules);
                Assert.IsNull(panels.LatestShipVoyageSealEpochRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
