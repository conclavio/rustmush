using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave SD (PR 113): Ship-Aboard Filed Mind Sealing & Claim Epoch + Occator Leased Rig Operational Capability Grants.
    /// </summary>
    public sealed class TacSimWaveSDShipMindSealAndRigLoanCapabilitiesTests
    {
        private static TacSimTradeAndShipState BuildWaveSDTradeFixture(string venue = "ceres")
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
        public void ShipMindSealAdvisor_ReportsBerthRuleRefitLockAndAutoVoid()
        {
            var seal = TacSimEconomyParsers.BuildShipMindSealRulesAdvisor(BuildWaveSDTradeFixture());
            Assert.AreEqual("hull_mind_claim_ready", seal.Status);
            Assert.AreEqual(5, seal.MaxOpenClaimTries);
            Assert.IsTrue(seal.RequiresBerthAndFiledLicense);
            Assert.IsTrue(seal.SealedMindHoldsSeatUntilPortDock);
            Assert.IsTrue(seal.BlocksRefitStripScrapWhileSealed);
            Assert.IsTrue(seal.AutoVoidsOnCoreOrTitleChange);
            Assert.AreEqual(3, seal.Rules.Count);
            Assert.AreEqual("+ship", seal.CheckShipCommand);
            Assert.AreEqual("+minds", seal.CheckMindsCommand);
            Assert.AreEqual("+core", seal.CheckCoreCommand);
        }

        [Test]
        public void RigLoanCapabilitiesAdvisor_ReportsFourOrgGrantsAndNoSilentRepair()
        {
            var loan = TacSimEconomyParsers.BuildRigLoanCapabilitiesAdvisor(BuildWaveSDTradeFixture());
            Assert.AreEqual("rig_loan_caps_ready", loan.Status);
            Assert.AreEqual(4, loan.LeasedCapabilityCount);
            Assert.IsTrue(loan.LeaseConsentAloneNotPermission);
            Assert.IsTrue(loan.DelegableLessorRootGrants);
            Assert.IsTrue(loan.RevokedGrantsNeverAutoRepaired);
            Assert.AreEqual(3, loan.Rules.Count);
            Assert.AreEqual("+tv", loan.CheckTvCommand);
            Assert.AreEqual("+sortie/crew", loan.CheckCrewCommand);
            Assert.AreEqual("+coop", loan.CheckCoopCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveSDButtonsAndResetsState()
        {
            var root = new GameObject("WaveSDRoot");
            try
            {
                var trade = BuildWaveSDTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestShipMindSealRules);
                Assert.AreEqual("hull_mind_claim_ready", panels.LatestShipMindSealRules.Status);
                Assert.IsNotNull(panels.LatestRigLoanCapabilities);
                Assert.AreEqual("rig_loan_caps_ready", panels.LatestRigLoanCapabilities.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hull_mind_claim_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hull_mind_claim_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("hull_mind_claim_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_loan_tv", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_loan_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("rig_loan_coop", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+minds",
                        "+core",
                        "+tv",
                        "+sortie/crew",
                        "+coop"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestShipMindSealRules);
                Assert.IsNull(panels.LatestRigLoanCapabilities);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
