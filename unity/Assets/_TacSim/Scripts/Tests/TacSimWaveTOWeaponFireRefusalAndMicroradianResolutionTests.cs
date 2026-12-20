using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave TO (PR 150 MILESTONE): Weapon Fire Refusal Order &amp; Launch-Eye Trace + Microradian Shot Resolution.
    /// </summary>
    public sealed class TacSimWaveTOWeaponFireRefusalAndMicroradianResolutionTests
    {
        private static TacSimTradeAndShipState BuildWaveTOTradeFixture(string venue = "ceres")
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
        public void WeaponFireRefusalAdvisor_ReportsFourStepOrderAntiProbeAndLaunchEyeTrace()
        {
            var wpn = TacSimEconomyParsers.BuildWeaponFireRefusalRulesAdvisor(BuildWaveTOTradeFixture());
            Assert.AreEqual("weapon_fire_refusal_rules_ready", wpn.Status);
            Assert.AreEqual(4, wpn.RefusalChecksCount);
            Assert.AreEqual(4, wpn.FiredBySourcesCount);
            Assert.IsTrue(wpn.BlockedShotStillAcceptedNoFreeLosProbe);
            Assert.IsTrue(wpn.ImpactTracesFromRecordedLaunchPoint);
            Assert.IsTrue(wpn.BareFireDefaultsToCannonOrFirstWeapon);
            Assert.AreEqual(3, wpn.Rules.Count);
            Assert.AreEqual("+sortie/plans", wpn.CheckSortiePlansCommand);
            Assert.AreEqual("+minds", wpn.CheckMindsCommand);
            Assert.AreEqual("+core", wpn.CheckCoreCommand);
        }

        [Test]
        public void MicroradianResolutionAdvisor_ReportsFiveErrorTermsRefSpeedAndFacetReresolve()
        {
            var res = TacSimEconomyParsers.BuildMicroradianResolutionRulesAdvisor(BuildWaveTOTradeFixture());
            Assert.AreEqual("microradian_resolution_rules_ready", res.Status);
            Assert.AreEqual(5, res.AdditiveErrorTermsCount);
            Assert.AreEqual(1000, res.ReferenceSpeedCms);
            Assert.AreEqual(1000, res.TermUnitMicroradians);
            Assert.AreEqual(1, res.MinErrorConeMicroradians);
            Assert.IsTrue(res.FacetChangeReresolvesWithSameConeAndDraw);
            Assert.AreEqual(3, res.Rules.Count);
            Assert.AreEqual("+sortie/plans", res.CheckSortiePlansCommand);
            Assert.AreEqual("+bay ship", res.CheckBayCommand);
            Assert.AreEqual("+chart/ground", res.CheckGroundChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveTOButtonsAndResetsState()
        {
            var root = new GameObject("WaveTORoot");
            try
            {
                var trade = BuildWaveTOTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestWeaponFireRefusalRules);
                Assert.AreEqual("weapon_fire_refusal_rules_ready", panels.LatestWeaponFireRefusalRules.Status);
                Assert.IsNotNull(panels.LatestMicroradianResolutionRules);
                Assert.AreEqual("microradian_resolution_rules_ready", panels.LatestMicroradianResolutionRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wpn_ref_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wpn_ref_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wpn_ref_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("res_urd_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("res_urd_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("res_urd_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/plans",
                        "+minds",
                        "+core",
                        "+sortie/plans",
                        "+bay ship",
                        "+chart/ground"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestWeaponFireRefusalRules);
                Assert.IsNull(panels.LatestMicroradianResolutionRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
