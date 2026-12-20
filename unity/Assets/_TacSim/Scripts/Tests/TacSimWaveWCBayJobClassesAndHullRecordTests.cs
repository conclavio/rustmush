using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WC (PR 216): Bay Facility Job Classes + Hull Bay Record &amp; Authority Rights.
    /// </summary>
    public sealed class TacSimWaveWCBayJobClassesAndHullRecordTests
    {
        private static TacSimTradeAndShipState BuildWaveWCTradeFixture(string venue = "ceres")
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
        public void BayFacilityJobClassesRulesAdvisor_ExposesCarrierFactorJobKindsAndFeeSplit()
        {
            var plan = TacSimEconomyParsers.BuildBayFacilityJobClassesRulesAdvisor(BuildWaveWCTradeFixture());

            Assert.AreEqual("bay_facility_job_classes_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.FacilityClassesCount);
            Assert.AreEqual(2, plan.CarrierBayTimeFactor);
            Assert.AreEqual(7, plan.BayJobVariantsCount);
            Assert.AreEqual(6, plan.OrderSelectorWordsCount);
            Assert.IsTrue(plan.CarrierBayDoublesTimeSameLaborCost);
            Assert.IsTrue(plan.RebuildAndReplaceRequireWorkshop);
            Assert.IsTrue(plan.FeeSplitsLaborAndStorePartPrice);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", plan.CheckBayQuoteCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void HullBayRecordAuthorityRulesAdvisor_ExposesBoundsRightsBaleAndRevisionGuards()
        {
            var plan = TacSimEconomyParsers.BuildHullBayRecordAuthorityRulesAdvisor(BuildWaveWCTradeFixture());

            Assert.AreEqual("hull_bay_record_authority_rules_ready", plan.Status);
            Assert.AreEqual(1, plan.SchemaVersion);
            Assert.AreEqual(64, plan.MaxOrderJobs);
            Assert.AreEqual(16, plan.MaxClaimLots);
            Assert.AreEqual(5, plan.AuthorityRightsCount);
            Assert.AreEqual(3, plan.OrderStatusesCount);
            Assert.AreEqual(1000, plan.KgPerMetricTon);
            Assert.IsTrue(plan.SubTonBaleTravelsWithHull);
            Assert.IsTrue(plan.UnitRevisionAndFeeConsentPinned);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", plan.CheckBayQuoteCommand);
            Assert.AreEqual("+salvage", plan.CheckSalvageCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWCButtonsAndResetsState()
        {
            var root = new GameObject("WaveWCRoot");
            try
            {
                var trade = BuildWaveWCTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestBayFacilityJobClassesRules);
                Assert.AreEqual("bay_facility_job_classes_rules_ready", panels.LatestBayFacilityJobClassesRules.Status);
                Assert.IsNotNull(panels.LatestHullBayRecordAuthorityRules);
                Assert.AreEqual("hull_bay_record_authority_rules_ready", panels.LatestHullBayRecordAuthorityRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_cls_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_cls_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_cls_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_hul_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_hul_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_hul_salvage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+bay/quote ship",
                        "+market",
                        "+bay ship",
                        "+bay/quote ship",
                        "+salvage",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestBayFacilityJobClassesRules);
                Assert.IsNull(panels.LatestHullBayRecordAuthorityRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
