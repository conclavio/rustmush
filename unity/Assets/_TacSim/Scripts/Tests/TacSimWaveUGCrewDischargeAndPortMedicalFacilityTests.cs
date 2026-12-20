using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave UG (PR 168): Hired Crew Discharge Settlement + Port Medical Room Facility.
    /// </summary>
    public sealed class TacSimWaveUGCrewDischargeAndPortMedicalFacilityTests
    {
        private static TacSimTradeAndShipState BuildWaveUGTradeFixture(string venue = "ceres")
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
        public void CrewDischargeSettlementAdvisor_ReportsPortOnlyWholeDayDebtFallbackAndSafetyRefusals()
        {
            var dsc = TacSimEconomyParsers.BuildCrewDischargeSettlementRulesAdvisor(BuildWaveUGTradeFixture());
            Assert.AreEqual("crew_discharge_settlement_rules_ready", dsc.Status);
            Assert.IsTrue(dsc.EmployerOnlyAtPortStation);
            Assert.IsTrue(dsc.NeverRefusedForWantOfMoneyDebtFallback);
            Assert.IsTrue(dsc.WholeCurrentIcDayPlusArrearsSettled);
            Assert.IsTrue(dsc.RefusesCaptiveOpenFieldOrActiveSortie);
            Assert.IsTrue(dsc.VacatesSeatsAndReturnsToHirePoolRoom);
            Assert.AreEqual(3, dsc.Rules.Count);
            Assert.AreEqual("+sortie/crew", dsc.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", dsc.CheckPlansCommand);
            Assert.AreEqual("+ship", dsc.CheckShipCommand);
        }

        [Test]
        public void PortMedicalFacilityAdvisor_ReportsMedicalCapabilityBedSlotsWorkshopSeparationAndPreflight()
        {
            var med = TacSimEconomyParsers.BuildPortMedicalFacilityRulesAdvisor(BuildWaveUGTradeFixture());
            Assert.AreEqual("port_medical_facility_rules_ready", med.Status);
            Assert.AreEqual("medical", med.CapabilityWord);
            Assert.IsTrue(med.BedsStoredAsFacilityMaximumSlots);
            Assert.IsTrue(med.CannotShareWorkshopRoom);
            Assert.IsTrue(med.ZeroBedsReturnedWhenPortHasNone);
            Assert.IsTrue(med.PreflightRefusesMismatchedExistingFacility);
            Assert.AreEqual(3, med.Rules.Count);
            Assert.AreEqual("+sortie/crew", med.CheckCrewCommand);
            Assert.AreEqual("+ship", med.CheckShipCommand);
            Assert.AreEqual("+chart", med.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveUGButtonsAndResetsState()
        {
            var root = new GameObject("WaveUGRoot");
            try
            {
                var trade = BuildWaveUGTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestCrewDischargeSettlementRules);
                Assert.AreEqual("crew_discharge_settlement_rules_ready", panels.LatestCrewDischargeSettlementRules.Status);
                Assert.IsNotNull(panels.LatestPortMedicalFacilityRules);
                Assert.AreEqual("port_medical_facility_rules_ready", panels.LatestPortMedicalFacilityRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_dsc_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_dsc_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("crw_dsc_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_med_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_med_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_med_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/crew",
                        "+sortie/plans",
                        "+ship",
                        "+sortie/crew",
                        "+ship",
                        "+chart",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestCrewDischargeSettlementRules);
                Assert.IsNull(panels.LatestPortMedicalFacilityRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
