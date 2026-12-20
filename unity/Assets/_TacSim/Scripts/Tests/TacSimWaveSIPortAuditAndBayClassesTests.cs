using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SI (PR 118): Docked Port Contraband Audit Odds + Carrier Bay vs Workshop Facility Classes.
    /// </summary>
    public sealed class TacSimWaveSIPortAuditAndBayClassesTests
    {
        private static TacSimTradeAndShipState BuildWaveSITradeFixture(string venue = "ceres")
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
        public void PortContrabandAuditAdvisor_ReportsStandingBandOddsAndGoodsStayAboard()
        {
            var audit = TacSimEconomyParsers.BuildPortContrabandAuditRulesAdvisor(BuildWaveSITradeFixture());
            Assert.AreEqual("port_audit_rules_ready", audit.Status);
            Assert.AreEqual(0, audit.TrustedChancePermille);
            Assert.AreEqual(125, audit.FriendlyChancePermille);
            Assert.AreEqual(250, audit.NeutralOrOrgChancePermille);
            Assert.AreEqual(500, audit.UnfriendlyChancePermille);
            Assert.AreEqual(1000, audit.HostileChancePermille);
            Assert.IsTrue(audit.GoodsStayAboardFinedByTonne);
            Assert.IsTrue(audit.RollsOncePerDockingKeyedHash);
            Assert.AreEqual(3, audit.Rules.Count);
            Assert.AreEqual("+ship", audit.CheckShipCommand);
            Assert.AreEqual("+market", audit.CheckMarketCommand);
            Assert.AreEqual("+chart", audit.CheckChartCommand);
        }

        [Test]
        public void BayFacilityClassesAdvisor_ReportsCarrierBayTimeFactorAndJobSplit()
        {
            var bay = TacSimEconomyParsers.BuildBayFacilityClassesRulesAdvisor(BuildWaveSITradeFixture());
            Assert.AreEqual("bay_facility_classes_ready", bay.Status);
            Assert.AreEqual(2, bay.CarrierBayTimeFactor);
            Assert.AreEqual(7, bay.TotalBayJobKinds);
            Assert.AreEqual(5, bay.CarrierBayEligibleKindsCount);
            Assert.AreEqual(2, bay.WorkshopOnlyKindsCount);
            Assert.AreEqual(6, bay.SelectorWordsCount);
            Assert.IsTrue(bay.CarrierBayDoublesTimeNotCost);
            Assert.IsTrue(bay.HoldFittedPartCostsZeroCatalogFee);
            Assert.AreEqual(3, bay.Rules.Count);
            Assert.AreEqual("+bay ship", bay.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", bay.CheckBayQuoteCommand);
            Assert.AreEqual("+works", bay.CheckWorksCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSIButtonsAndResetsState()
        {
            var root = new GameObject("WaveSIRoot");
            try
            {
                var trade = BuildWaveSITradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPortContrabandAuditRules);
                Assert.AreEqual("port_audit_rules_ready", panels.LatestPortContrabandAuditRules.Status);
                Assert.IsNotNull(panels.LatestBayFacilityClassesRules);
                Assert.AreEqual("bay_facility_classes_ready", panels.LatestBayFacilityClassesRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_audit_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_audit_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_audit_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_class_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_class_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bay_class_works", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+market",
                        "+chart",
                        "+bay ship",
                        "+bay/quote ship",
                        "+works"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPortContrabandAuditRules);
                Assert.IsNull(panels.LatestBayFacilityClassesRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
