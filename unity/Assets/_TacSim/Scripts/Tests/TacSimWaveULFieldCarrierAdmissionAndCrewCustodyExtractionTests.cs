using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UL (PR 173): Field Carrier Pad Admission + Crew Custody, Extraction & Port Treatment.
    /// </summary>
    public sealed class TacSimWaveULFieldCarrierAdmissionAndCrewCustodyExtractionTests
    {
        private static TacSimTradeAndShipState BuildWaveULTradeFixture(string venue = "ceres")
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
        public void FieldCarrierAdmissionAdvisor_ReportsEightCellPadSpreadFourCellUnstackAndLiveLiftGate()
        {
            var car = TacSimEconomyParsers.BuildFieldCarrierAdmissionRulesAdvisor(BuildWaveULTradeFixture());
            Assert.AreEqual("field_carrier_admission_rules_ready", car.Status);
            Assert.AreEqual(8, car.PadSpreadRadiusCells);
            Assert.AreEqual(4, car.AdmissionUnstackRadiusCells);
            Assert.IsTrue(car.QueuedDepartureBlockedRequiresLiveLeaveConfirm);
            Assert.IsTrue(car.CarrierMindAlwaysHoldsAndNeverLifts);
            Assert.IsTrue(car.DepartureRefusalPreservesFogOfWar);
            Assert.AreEqual(3, car.Rules.Count);
            Assert.AreEqual("+ship", car.CheckShipCommand);
            Assert.AreEqual("+tv", car.CheckTvCommand);
            Assert.AreEqual("+sortie/plans", car.CheckPlansCommand);
        }

        [Test]
        public void FieldCrewCustodyExtractionAdvisor_ReportsThreeControlSectionsSixLocationsStickneyFallbackAndTreatmentReset()
        {
            var crw = TacSimEconomyParsers.BuildFieldCrewCustodyExtractionRulesAdvisor(BuildWaveULTradeFixture());
            Assert.AreEqual("field_crew_custody_extraction_rules_ready", crw.Status);
            Assert.AreEqual(3, crw.ControlSectionsCount);
            Assert.AreEqual(6, crw.LocationVariantsCount);
            Assert.AreEqual("stickney", crw.FallbackExtractionPort);
            Assert.IsTrue(crw.LeavingPortResetsTreatmentClockInFull);
            Assert.IsTrue(crw.NonFriendLoadCapturesPcReturnsHiredNpcToPool);
            Assert.AreEqual(3, crw.Rules.Count);
            Assert.AreEqual("+sortie/crew", crw.CheckCrewCommand);
            Assert.AreEqual("+ship", crw.CheckShipCommand);
            Assert.AreEqual("+chart", crw.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveULButtonsAndResetsState()
        {
            var root = new GameObject("WaveULRoot");
            try
            {
                var trade = BuildWaveULTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFieldCarrierAdmissionRules);
                Assert.AreEqual("field_carrier_admission_rules_ready", panels.LatestFieldCarrierAdmissionRules.Status);
                Assert.IsNotNull(panels.LatestFieldCrewCustodyExtractionRules);
                Assert.AreEqual("field_crew_custody_extraction_rules_ready", panels.LatestFieldCrewCustodyExtractionRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_car_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_car_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_car_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_crw_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_crw_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("fld_crw_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+tv",
                        "+sortie/plans",
                        "+sortie/crew",
                        "+ship",
                        "+chart",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFieldCarrierAdmissionRules);
                Assert.IsNull(panels.LatestFieldCrewCustodyExtractionRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
