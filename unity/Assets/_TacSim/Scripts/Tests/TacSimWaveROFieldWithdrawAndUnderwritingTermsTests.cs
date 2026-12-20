using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RO: Combat Field Ramp Withdrawal & Absent-Mind Posture Rules + Tycho Mutual Hull Underwriting & Safe-Conduct Terms.
    /// </summary>
    public sealed class TacSimWaveROFieldWithdrawAndUnderwritingTermsTests
    {
        private static TacSimTradeAndShipState BuildWaveROTradeFixture(string venue = "ceres")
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
        public void FieldRampWithdrawalAdvisor_ReportsRampCellOwnPowerAndSixRefusals()
        {
            var wd = TacSimEconomyParsers.BuildFieldRampWithdrawalAdvisor(BuildWaveROTradeFixture());
            Assert.AreEqual("field_withdrawal_ready", wd.Status);
            Assert.AreEqual(1, wd.RampChebyshevCells);
            Assert.AreEqual(4, wd.CarrierPadOffsetCells);
            Assert.AreEqual(6, wd.RefusalKindCount);
            Assert.IsTrue(wd.RequiresPowerControlLocomotion);
            Assert.IsTrue(wd.LostCarrierRefusesBoarding);
            Assert.IsTrue(wd.GuardOrHoldBlocksAutoHandover);
            Assert.AreEqual(3, wd.Rules.Count);
            Assert.AreEqual("+chart/ground", wd.CheckGroundChartCommand);
            Assert.AreEqual("+sortie/crew", wd.CheckCrewCommand);
            Assert.AreEqual("+tv", wd.CheckTvCommand);
        }

        [Test]
        public void TychoUnderwritingTermsAdvisor_ReportsBasePremiumSafeConductDiscountAndPayoutCap()
        {
            var uw = TacSimEconomyParsers.BuildTychoUnderwritingTermsAdvisor(BuildWaveROTradeFixture());
            Assert.AreEqual("underwriting_terms_ready", uw.Status);
            Assert.AreEqual(10, uw.BasePremiumPermille);
            Assert.AreEqual(100, uw.SafeConductDiscountPermille);
            Assert.AreEqual(800, uw.MaxPayoutPermille);
            Assert.AreEqual(24, uw.LaunchClaimDelayIcHours);
            Assert.AreEqual(90, uw.MaxTermIcDays);
            Assert.AreEqual(30, uw.MaxClaimDelayIcDays);
            Assert.AreEqual(81920, uw.PolicyMaxBytes);
            Assert.IsTrue(uw.LiabilityReservedBeforeIncome);
            Assert.IsTrue(uw.CapturedTermsImmutable);
            Assert.AreEqual(3, uw.Rules.Count);
            Assert.AreEqual("+ship", uw.CheckShipCommand);
            Assert.AreEqual("+minds", uw.CheckMindsCommand);
            Assert.AreEqual("+coop", uw.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveROButtonsAndResetsState()
        {
            var root = new GameObject("WaveRORoot");
            try
            {
                var trade = BuildWaveROTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestFieldRampWithdrawal);
                Assert.AreEqual("field_withdrawal_ready", panels.LatestFieldRampWithdrawal.Status);
                Assert.IsNotNull(panels.LatestTychoUnderwritingTerms);
                Assert.AreEqual("underwriting_terms_ready", panels.LatestTychoUnderwritingTerms.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("field_withdraw_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("field_withdraw_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("field_withdraw_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("underwrite_cov_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("underwrite_cov_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("underwrite_cov_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+chart/ground",
                        "+sortie/crew",
                        "+tv",
                        "+ship",
                        "+minds",
                        "+coop"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestFieldRampWithdrawal);
                Assert.IsNull(panels.LatestTychoUnderwritingTerms);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
