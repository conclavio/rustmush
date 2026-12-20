using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RA: Hull Scrap & Part Strip Recovery Calculator + Orbital Cluster Velocity-Match & Claim-Jump Envelope.
    /// </summary>
    public sealed class TacSimWaveRAScrapStripAndOrbitalClusterTests
    {
        private static TacSimTradeAndShipState BuildWaveRATradeFixture(string venue = "ceres")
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
        public void HullScrapAndStripAdvisor_ComputesUsedPartPercentagesAndStructuralCap()
        {
            var scrap = TacSimEconomyParsers.BuildHullScrapAndStripRecoveryAdvisor(BuildWaveRATradeFixture());
            Assert.AreEqual("scrap_recovery_ready", scrap.Status);
            Assert.AreEqual(750, scrap.IntactPartUsedPermille);
            Assert.AreEqual(400, scrap.WornPartUsedPermille);
            Assert.AreEqual(5, scrap.StructuralCeilingDivisor);
            Assert.AreEqual(20, scrap.StructuralCeilingPct);
            Assert.AreEqual(1000, scrap.ScrapKgPerTonne);
            Assert.AreEqual(50, scrap.ScrapAlloyGrade);
            Assert.IsFalse(scrap.BaleReturnHasCeiling);
            Assert.IsTrue(scrap.BlocksHotPartFit);
            Assert.IsTrue(scrap.BlocksUnderSaleStrip);
            Assert.AreEqual(5, scrap.Rules.Count);
            Assert.AreEqual("+bay ship", scrap.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", scrap.QuoteBayCommand);
            Assert.AreEqual("+salvage", scrap.CheckSalvageCommand);
        }

        [Test]
        public void OrbitalClusterMatchAdvisor_EnforcesMatchGateAndClaimJumpBloom()
        {
            var orb = TacSimEconomyParsers.BuildOrbitalClusterMatchAndClaimAdvisor(BuildWaveRATradeFixture());
            Assert.AreEqual("orbital_mining_envelope_ready", orb.Status);
            Assert.AreEqual(4, orb.ClusterCount);
            Assert.AreEqual(3, orb.BlocksPerCluster);
            Assert.AreEqual(12, orb.TotalOrbitalBlocks);
            Assert.AreEqual(2000, orb.MaxMatchRangeM);
            Assert.AreEqual(5000, orb.MaxMatchRelSpeedMmps);
            Assert.AreEqual(2500, orb.LicenceFeeCr);
            Assert.AreEqual(168, orb.ClaimTermIcDays);
            Assert.AreEqual(30, orb.ContestWindowIcDays);
            Assert.AreEqual(18, orb.ClaimJumpHeatBloom);
            Assert.AreEqual(4, orb.MaxCollectorDrones);
            Assert.AreEqual(86, orb.DrayPHoldTonnes);
            Assert.AreEqual("+chart", orb.CheckChartCommand);
            Assert.AreEqual("+ship", orb.CheckShipCommand);
            Assert.AreEqual("+survey", orb.CheckSurveyCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRAButtonsAndResetsState()
        {
            var root = new GameObject("WaveRARoot");
            try
            {
                var trade = BuildWaveRATradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHullScrapAndStrip);
                Assert.AreEqual("scrap_recovery_ready", panels.LatestHullScrapAndStrip.Status);
                Assert.IsNotNull(panels.LatestOrbitalClusterMatch);
                Assert.AreEqual("orbital_mining_envelope_ready", panels.LatestOrbitalClusterMatch.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("scrap_yield_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("scrap_yield_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("scrap_yield_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cluster_match_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cluster_match_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("cluster_match_survey", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+bay/quote ship",
                        "+salvage",
                        "+chart",
                        "+ship",
                        "+survey"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHullScrapAndStrip);
                Assert.IsNull(panels.LatestOrbitalClusterMatch);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
