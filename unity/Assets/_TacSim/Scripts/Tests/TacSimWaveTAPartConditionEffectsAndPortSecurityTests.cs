using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TA (PR 136): Combat Part Jammed vs Damaged Effects + Proven Offense &amp; Port Security Quarantine.
    /// </summary>
    public sealed class TacSimWaveTAPartConditionEffectsAndPortSecurityTests
    {
        private static TacSimTradeAndShipState BuildWaveTATradeFixture(string venue = "ceres")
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
        public void PartConditionEffectsAdvisor_ReportsSixSubsystemsJammedOffAndReadSideDegrade()
        {
            var eff = TacSimEconomyParsers.BuildPartConditionEffectsRulesAdvisor(BuildWaveTATradeFixture());
            Assert.AreEqual("part_condition_effects_rules_ready", eff.Status);
            Assert.AreEqual(6, eff.GovernedSubsystemsCount);
            Assert.IsTrue(eff.JammedIsOffDamagedIsDegraded);
            Assert.IsTrue(eff.JammedSightAgesOutContactsNotInstantWipe);
            Assert.IsTrue(eff.JammedOrDamagedPodAndFilterBothOff);
            Assert.IsTrue(eff.JammedMountPreservesRoundsOffFireTable);
            Assert.IsTrue(eff.DegradedCoreTrimsSlotsWithoutMutatingCell);
            Assert.AreEqual(3, eff.Rules.Count);
            Assert.AreEqual("+bay ship", eff.CheckBayCommand);
            Assert.AreEqual("+core", eff.CheckCoreCommand);
            Assert.AreEqual("+minds", eff.CheckMindsCommand);
        }

        [Test]
        public void PortSecurityOffenseAdvisor_ReportsEvidenceRingPolityScopeAndSitePadExemption()
        {
            var sec = TacSimEconomyParsers.BuildPortSecurityOffenseRulesAdvisor(BuildWaveTATradeFixture());
            Assert.AreEqual("port_security_offense_rules_ready", sec.Status);
            Assert.AreEqual(64, sec.SiteUnlawfulRingRows);
            Assert.IsTrue(sec.EvidenceNeverEnforcesUntilProven);
            Assert.IsTrue(sec.PolityScopedJurisdiction);
            Assert.IsTrue(sec.AnswererIsPilotOrOrgNeverCrewOrPassenger);
            Assert.IsTrue(sec.QuarantineBlocksOnlyPolityPortsNotSitePads);
            Assert.AreEqual(3, sec.Rules.Count);
            Assert.AreEqual("+salvage", sec.CheckSalvageCommand);
            Assert.AreEqual("+credit", sec.CheckCreditCommand);
            Assert.AreEqual("+ship", sec.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTAButtonsAndResetsState()
        {
            var root = new GameObject("WaveTARoot");
            try
            {
                var trade = BuildWaveTATradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPartConditionEffectsRules);
                Assert.AreEqual("part_condition_effects_rules_ready", panels.LatestPartConditionEffectsRules.Status);
                Assert.IsNotNull(panels.LatestPortSecurityOffenseRules);
                Assert.AreEqual("port_security_offense_rules_ready", panels.LatestPortSecurityOffenseRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("part_eff_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("part_eff_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("part_eff_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_sec_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_sec_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_sec_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+core",
                        "+minds",
                        "+salvage",
                        "+credit",
                        "+ship"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPartConditionEffectsRules);
                Assert.IsNull(panels.LatestPortSecurityOffenseRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
