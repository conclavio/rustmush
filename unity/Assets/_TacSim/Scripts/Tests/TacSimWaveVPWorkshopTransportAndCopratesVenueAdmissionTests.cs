using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VP (PR 203): Typed Mind Workshop Transport + Coprates House Eligibility &amp; Mind Counter Venue Gate.
    /// </summary>
    public sealed class TacSimWaveVPWorkshopTransportAndCopratesVenueAdmissionTests
    {
        private static TacSimTradeAndShipState BuildWaveVPTradeFixture(string venue = "ceres")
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
        public void TypedMindWorkshopTransportAdvisor_ReportsTtlLeaseBindingSessionFreeMarketAndOfflineRelease()
        {
            var wrk = TacSimEconomyParsers.BuildTypedMindWorkshopTransportRulesAdvisor(BuildWaveVPTradeFixture());
            Assert.AreEqual("typed_mind_workshop_transport_rules_ready", wrk.Status);
            Assert.AreEqual(120, wrk.RemoteJobTtlSecs);
            Assert.IsTrue(wrk.ConnectionLeaseBoundInAdditionToPrincipal);
            Assert.IsTrue(wrk.TypedMarketActionsBypassAuthorSession);
            Assert.IsTrue(wrk.OfflineBareConnectionReleasesIdleSessionImmediately);
            Assert.IsTrue(wrk.AllResponsesStrictlyBounded);
            Assert.AreEqual(3, wrk.Rules.Count);
            Assert.AreEqual("+minds", wrk.CheckMindsCommand);
            Assert.AreEqual("+market", wrk.CheckMarketCommand);
            Assert.AreEqual("+core", wrk.CheckCoreCommand);
        }

        [Test]
        public void CopratesVenueAdmissionAdvisor_ReportsRepublicMemberGatePhysicalCounterAndPortForwarding()
        {
            var adm = TacSimEconomyParsers.BuildCopratesVenueAdmissionRulesAdvisor(BuildWaveVPTradeFixture());
            Assert.AreEqual("coprates_venue_admission_rules_ready", adm.Status);
            Assert.AreEqual(1, adm.EligibilityFormatVersion);
            Assert.IsFalse(adm.HistoricalPaidUseAllowed);
            Assert.IsTrue(adm.RequiresLiveRepublicFactionMembership);
            Assert.IsTrue(adm.RequiresPhysicalPresenceAtMindCatalogCounter);
            Assert.IsTrue(adm.ForwardsIndivisibleAndWornPartRefusalToPortGate);
            Assert.AreEqual(3, adm.Rules.Count);
            Assert.AreEqual("+minds", adm.CheckMindsCommand);
            Assert.AreEqual("+market", adm.CheckMarketCommand);
            Assert.AreEqual("+coop", adm.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVPButtonsAndResetsState()
        {
            var root = new GameObject("WaveVPRoot");
            try
            {
                var trade = BuildWaveVPTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestTypedMindWorkshopTransportRules);
                Assert.AreEqual("typed_mind_workshop_transport_rules_ready", panels.LatestTypedMindWorkshopTransportRules.Status);
                Assert.IsNotNull(panels.LatestCopratesVenueAdmissionRules);
                Assert.AreEqual("coprates_venue_admission_rules_ready", panels.LatestCopratesVenueAdmissionRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wrk_str_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wrk_str_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wrk_str_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("lnc_adm_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("lnc_adm_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("lnc_adm_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+market",
                        "+core",
                        "+minds",
                        "+market",
                        "+coop",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestTypedMindWorkshopTransportRules);
                Assert.IsNull(panels.LatestCopratesVenueAdmissionRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
