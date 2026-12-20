using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VE (PR 192): Mind Input Tape Store + Freeport Prospecting License.
    /// </summary>
    public sealed class TacSimWaveVEMindTapeStoreAndProspectingLicenseTests
    {
        private static TacSimTradeAndShipState BuildWaveVETradeFixture(string venue = "ceres")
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
        public void MindInputTapeStoreAdvisor_ReportsBytesLimitsMarkerReserveAndPinnedLeaseGuard()
        {
            var tap = TacSimEconomyParsers.BuildMindInputTapeStoreRulesAdvisor(BuildWaveVETradeFixture());
            Assert.AreEqual("mind_input_tape_store_rules_ready", tap.Status);
            Assert.AreEqual(134217728L, tap.DefaultRetainedBytes);
            Assert.AreEqual(1073741824L, tap.MaxRetainedBytes);
            Assert.AreEqual(4096, tap.MarkerReservationBytes);
            Assert.AreEqual(240, tap.FailureReasonMaxChars);
            Assert.IsTrue(tap.KeepsPayloadsEncodedUntilAdmittedBench);
            Assert.IsTrue(tap.ActiveLeasePinBlocksEviction);
            Assert.AreEqual(3, tap.Rules.Count);
            Assert.AreEqual("+minds", tap.CheckMindsCommand);
            Assert.AreEqual("+core", tap.CheckCoreCommand);
            Assert.AreEqual("+sortie/plans", tap.CheckSortiePlansCommand);
        }

        [Test]
        public void FreeportProspectingLicenseAdvisor_ReportsFeeTermGraceWindowAndFrozenUntilPaid()
        {
            var lic = TacSimEconomyParsers.BuildFreeportProspectingLicenseRulesAdvisor(BuildWaveVETradeFixture());
            Assert.AreEqual("freeport_prospecting_license_rules_ready", lic.Status);
            Assert.AreEqual(2500, lic.LicenseFeeCredits);
            Assert.AreEqual(168, lic.TermIcDays);
            Assert.AreEqual(28, lic.GraceIcDays);
            Assert.AreEqual(3600, lic.SettleWindowRealSeconds);
            Assert.IsTrue(lic.OneLicensePerGatewayAccount);
            Assert.IsTrue(lic.NeverActiveUnpaidFrozenUntilContractActivates);
            Assert.AreEqual(3, lic.Rules.Count);
            Assert.AreEqual("+survey", lic.CheckSurveyCommand);
            Assert.AreEqual("+chart/ground", lic.CheckGroundChartCommand);
            Assert.AreEqual("+credit", lic.CheckCreditCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVEButtonsAndResetsState()
        {
            var root = new GameObject("WaveVERoot");
            try
            {
                var trade = BuildWaveVETradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestMindInputTapeStoreRules);
                Assert.AreEqual("mind_input_tape_store_rules_ready", panels.LatestMindInputTapeStoreRules.Status);
                Assert.IsNotNull(panels.LatestFreeportProspectingLicenseRules);
                Assert.AreEqual("freeport_prospecting_license_rules_ready", panels.LatestFreeportProspectingLicenseRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_tap_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_tap_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("mnd_tap_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_lic_survey", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_lic_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("prt_lic_credit", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+sortie/plans",
                        "+survey",
                        "+chart/ground",
                        "+credit",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestMindInputTapeStoreRules);
                Assert.IsNull(panels.LatestFreeportProspectingLicenseRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
