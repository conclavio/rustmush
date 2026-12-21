using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave WB (PR 215): Underwriting Boot Audit Inverse + Core Fitting Counter Pacer.
    /// </summary>
    public sealed class TacSimWaveWBUnderwritingAuditAndCoreCounterTests
    {
        private static TacSimTradeAndShipState BuildWaveWBTradeFixture(string venue = "ceres")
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
        public void UnderwritingBootAuditRulesAdvisor_ExposesFamiliesPaginationParityAndZeroAuthorityFromBytes()
        {
            var plan = TacSimEconomyParsers.BuildUnderwritingBootAuditRulesAdvisor(BuildWaveWBTradeFixture());

            Assert.AreEqual("underwriting_boot_audit_rules_ready", plan.Status);
            Assert.AreEqual(8, plan.AuditedFamiliesCount);
            Assert.AreEqual(128, plan.ScanPageSize);
            Assert.AreEqual(65536, plan.MaxRowsPerFamily);
            Assert.AreEqual(8, plan.HullKeyHexDigits);
            Assert.IsTrue(plan.EnforcesUniqueCommitsRequestsAndOpens);
            Assert.IsTrue(plan.LoadedBytesNeverMintDepartureOrLossAuthority);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void CoreFittingCounterPacerRulesAdvisor_ExposesTickPeriodPatienceConsentAndRestartResume()
        {
            var plan = TacSimEconomyParsers.BuildCoreFittingCounterPacerRulesAdvisor(BuildWaveWBTradeFixture());

            Assert.AreEqual("core_fitting_counter_pacer_rules_ready", plan.Status);
            Assert.AreEqual(2, plan.TickPeriodSeconds);
            Assert.AreEqual(3, plan.StepPatienceFires);
            Assert.AreEqual(4, plan.MaxStepTries);
            Assert.AreEqual(1, plan.MaxConcurrentRequestsPerPlayer);
            Assert.IsTrue(plan.ExplicitGoConsentRequired);
            Assert.IsTrue(plan.DurableProjectionResumesAcrossRestarts);
            Assert.IsTrue(plan.NonGodShopAgentOnly);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveWBButtonsAndResetsState()
        {
            var root = new GameObject("WaveWBRoot");
            try
            {
                var trade = BuildWaveWBTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestUnderwritingBootAuditRules);
                Assert.AreEqual("underwriting_boot_audit_rules_ready", panels.LatestUnderwritingBootAuditRules.Status);
                Assert.IsNotNull(panels.LatestCoreFittingCounterPacerRules);
                Assert.AreEqual("core_fitting_counter_pacer_rules_ready", panels.LatestCoreFittingCounterPacerRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("und_aud_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("und_aud_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("und_aud_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hdw_cnt_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hdw_cnt_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hdw_cnt_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+ship",
                        "+market",
                        "+core",
                        "+bay ship",
                        "+coop",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestUnderwritingBootAuditRules);
                Assert.IsNull(panels.LatestCoreFittingCounterPacerRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
