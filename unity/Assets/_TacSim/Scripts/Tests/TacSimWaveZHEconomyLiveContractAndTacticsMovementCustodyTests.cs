using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave ZH (PR 299): Live Contract Escrow &amp; Sealer Standing Seam + Tactics Movement Custody Read Service.
    /// </summary>
    public sealed class TacSimWaveZHEconomyLiveContractAndTacticsMovementCustodyTests
    {
        private static TacSimTradeAndShipState BuildWaveZHTradeFixture(string venue = "ceres")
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
                    ""name"": ""MV Horizon"",
                    ""status"": ""docked"",
                    ""location"": ""{venue}"",
                    ""cargo_used_kg"": 0,
                    ""cargo_cap_kg"": 10000
                }}
            }}"));
            return trade;
        }

        [Test]
        public void BuildEconomyLiveContractSeamRulesAdvisor_ExposesIndependentDebitEscrowAndSealerGate()
        {
            var plan = TacSimEconomyParsers.BuildEconomyLiveContractSeamRulesAdvisor(null);
            Assert.AreEqual("economy_live_contract_seam_rules_ready", plan.Status);
            Assert.AreEqual(3, plan.TerminalKeyPrefixesCount);
            Assert.AreEqual(4, plan.StandingNamedRolesCount);
            Assert.IsTrue(plan.DebitAuthorityProvedIndependentlyOfAcceptRight);
            Assert.IsTrue(plan.EscrowBelongsToContractSystemBeneficiaryContractAuthOnly);
            Assert.IsTrue(plan.PlanLandsBeforeStateChangeWithPendingTerminalRecovery);
            Assert.IsTrue(plan.UnviewableAndNonexistentRenderIdenticalNoSuchContract);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+credit", plan.CheckCreditCommand);
            Assert.AreEqual("+coop", plan.CheckCoopCommand);
            Assert.AreEqual("+market", plan.CheckMarketCommand);
        }

        [Test]
        public void BuildTacticsMovementCustodyReaderRulesAdvisor_ExposesSimScopedFlagsAndBudgets()
        {
            var plan = TacSimEconomyParsers.BuildTacticsMovementCustodyReaderRulesAdvisor(null);
            Assert.AreEqual("tactics_movement_custody_reader_rules_ready", plan.Status);
            Assert.AreEqual("sim", plan.AllowedCallerOwnerId);
            Assert.AreEqual("tactics.movement.custody_preimage.v1", plan.DigestDomain);
            Assert.AreEqual(1024, plan.MaxSingleTextFieldBytes);
            Assert.AreEqual(65536, plan.TotalTextBudgetBytes);
            Assert.AreEqual(4, plan.FactFlagsCount);
            Assert.IsTrue(plan.OpaqueUnitCellsAndHistoryNeverLeaveService);
            Assert.IsTrue(plan.ActiveUnitRecordMismatchMarksHeldRecordFailClosed);
            Assert.AreEqual(3, plan.Rules.Count);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void EconomyPanels_WaveZHCards_WireButtonsAndResetCleanly()
        {
            var root = new GameObject("WaveZHPanelsTest");
            try
            {
                var trade = BuildWaveZHTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestEconomyLiveContractSeamRules);
                Assert.AreEqual("economy_live_contract_seam_rules_ready", panels.LatestEconomyLiveContractSeamRules.Status);
                Assert.IsNotNull(panels.LatestTacticsMovementCustodyReaderRules);
                Assert.AreEqual("tactics_movement_custody_reader_rules_ready", panels.LatestTacticsMovementCustodyReaderRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_clv_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_clv_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("eco_clv_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_mvc_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_mvc_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tac_mvc_bay", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+credit",
                        "+coop",
                        "+market",
                        "+ship",
                        "+chart",
                        "+bay ship"
                    },
                    emitted
                );

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestEconomyLiveContractSeamRules);
                Assert.IsNull(panels.LatestTacticsMovementCustodyReaderRules);
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("eco_clv_credit", string.Empty));
                Assert.IsFalse(panels.TriggerProfitAdvisorActionForTests("tac_mvc_ship", string.Empty));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
