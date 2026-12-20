using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RM: Combat Ejection, Medical Beds & Hull Black-Box Audit + Surface Instrument Footing Sharpness Rulebook.
    /// </summary>
    public sealed class TacSimWaveRMEjectionMedicalAndReadingFootingTests
    {
        private static TacSimTradeAndShipState BuildWaveRMTradeFixture(string venue = "ceres")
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
                    ""hull_class"": ""dray_p"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void EjectionMedicalAndBlackBoxAdvisor_ReportsSeatedRuleMedicalBedsAndLedgerPairReserve()
        {
            var eject = TacSimEconomyParsers.BuildEjectionMedicalAndBlackBoxAdvisor(BuildWaveRMTradeFixture());
            Assert.AreEqual("ejection_medical_ready", eject.Status);
            Assert.AreEqual(4096, eject.BlackBoxMaxLines);
            Assert.AreEqual(2, eject.OpenReservesLineCount);
            Assert.AreEqual(1, eject.CloseReservesLineCount);
            Assert.AreEqual(2, eject.EpochHostCount);
            Assert.IsFalse(eject.RemoteConsoleCanEject);
            Assert.IsTrue(eject.CaptureDrawDeterministicFnv);
            Assert.IsTrue(eject.MedicalRoomAcceleratesTreatment);
            Assert.AreEqual(3, eject.Rules.Count);
            Assert.AreEqual("+sortie/crew", eject.CheckCrewCommand);
            Assert.AreEqual("+sortie/plans", eject.CheckPlansCommand);
            Assert.AreEqual("+ship", eject.CheckShipCommand);
        }

        [Test]
        public void SurfaceReadingFootingAdvisor_ReportsRockRegolithIceSharpnessAndNonNarrowingRule()
        {
            var footing = TacSimEconomyParsers.BuildSurfaceReadingFootingAdvisor(BuildWaveRMTradeFixture());
            Assert.AreEqual("reading_footing_ready", footing.Status);
            Assert.AreEqual(1, footing.ReadingRuleVersion);
            Assert.AreEqual(3, footing.InstrumentTierCount);
            Assert.AreEqual(3, footing.FootingClassCount);
            Assert.AreEqual(2, footing.RockSharpness);
            Assert.AreEqual(1, footing.RegolithSharpness);
            Assert.AreEqual(0, footing.IceSharpness);
            Assert.IsFalse(footing.RepeatScanNarrowsRegolithBand);
            Assert.IsFalse(footing.FootingChangesScanRange);
            Assert.AreEqual(3, footing.Footings.Count);
            Assert.AreEqual("rock", footing.Footings[2].Footing);
            Assert.AreEqual(2, footing.Footings[2].Sharpness);
            Assert.AreEqual("+chart/ground", footing.CheckGroundChartCommand);
            Assert.AreEqual("+survey", footing.CheckSurveyCommand);
            Assert.AreEqual("+tv", footing.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRMButtonsAndResetsState()
        {
            var root = new GameObject("WaveRMRoot");
            try
            {
                var trade = BuildWaveRMTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEjectionMedicalBlackBox);
                Assert.AreEqual("ejection_medical_ready", panels.LatestEjectionMedicalBlackBox.Status);
                Assert.IsNotNull(panels.LatestSurfaceReadingFooting);
                Assert.AreEqual("reading_footing_ready", panels.LatestSurfaceReadingFooting.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eject_med_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eject_med_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eject_med_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("reading_footing_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("reading_footing_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("reading_footing_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/crew",
                        "+sortie/plans",
                        "+ship",
                        "+chart/ground",
                        "+survey",
                        "+tv"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEjectionMedicalBlackBox);
                Assert.IsNull(panels.LatestSurfaceReadingFooting);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
