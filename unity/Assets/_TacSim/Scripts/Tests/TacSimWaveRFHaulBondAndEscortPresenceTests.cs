using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RF: Player Haul Contract Bond, Hold Custody & Late-Return Rules + Armed Escort Presence, Hop & Linkdead Grace.
    /// </summary>
    public sealed class TacSimWaveRFHaulBondAndEscortPresenceTests
    {
        private static TacSimTradeAndShipState BuildWaveRFTradeFixture(string venue = "ceres")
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
        public void HaulContractBondAndCustodyAdvisor_ReportsBondCapWindowsAndCustodyLock()
        {
            var haul = TacSimEconomyParsers.BuildHaulContractBondAndCustodyAdvisor(BuildWaveRFTradeFixture());
            Assert.AreEqual("haul_rules_ready", haul.Status);
            Assert.AreEqual(250, haul.BondPermille);
            Assert.AreEqual(28, haul.AcceptWindowIcDays);
            Assert.AreEqual(28, haul.HaulTermIcDays);
            Assert.AreEqual(28, haul.ReturnGraceIcDays);
            Assert.AreEqual(16, haul.MaxOpenHaulsPerActor);
            Assert.AreEqual(512, haul.MaxOpenHaulsGlobal);
            Assert.AreEqual(8, haul.MaxLegTries);
            Assert.IsTrue(haul.HeldLotCannotBeSoldOrBurned);
            Assert.IsTrue(haul.LateReturnAutomaticAtNextPort);
            Assert.IsTrue(haul.WreckReleasesGoodsIntoWreck);
            Assert.AreEqual(4, haul.Rules.Count);
            Assert.AreEqual("+market", haul.CheckMarketCommand);
            Assert.AreEqual("+ship", haul.CheckShipCommand);
            Assert.AreEqual("+coop", haul.CheckCoopCommand);
        }

        [Test]
        public void EscortContractPresenceAndGraceAdvisor_ReportsNinetyPercentFloorAndGraceWindows()
        {
            var escort = TacSimEconomyParsers.BuildEscortContractPresenceAndGraceAdvisor(BuildWaveRFTradeFixture());
            Assert.AreEqual("escort_rules_ready", escort.Status);
            Assert.AreEqual(28, escort.AcceptWindowIcDays);
            Assert.AreEqual(28, escort.EscortTermIcDays);
            Assert.AreEqual(900, escort.NearPresencePermille);
            Assert.AreEqual(3600, escort.TogetherDepartureIcSecs);
            Assert.AreEqual(60, escort.LaunchGraceWallSecs);
            Assert.AreEqual(7200, escort.LinkdeadGraceIcSecs);
            Assert.AreEqual(86400, escort.DecideLeadIcSecs);
            Assert.AreEqual(16, escort.MaxOpenEscortsPerActor);
            Assert.AreEqual(512, escort.MaxOpenEscortsGlobal);
            Assert.IsTrue(escort.HopDockingCountsNeitherTotal);
            Assert.IsTrue(escort.SupportsUnboundHaulEscort);
            Assert.AreEqual(4, escort.Rules.Count);
            Assert.AreEqual("+ship", escort.CheckShipCommand);
            Assert.AreEqual("+sortie/crew", escort.CheckCrewCommand);
            Assert.AreEqual("+chart", escort.CheckChartCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRFButtonsAndResetsState()
        {
            var root = new GameObject("WaveRFRoot");
            try
            {
                var trade = BuildWaveRFTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestHaulContractRules);
                Assert.AreEqual("haul_rules_ready", panels.LatestHaulContractRules.Status);
                Assert.IsNotNull(panels.LatestEscortContractRules);
                Assert.AreEqual("escort_rules_ready", panels.LatestEscortContractRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_rule_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_rule_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("haul_rule_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("escort_rule_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("escort_rule_crew", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("escort_rule_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+ship",
                        "+coop",
                        "+ship",
                        "+sortie/crew",
                        "+chart"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestHaulContractRules);
                Assert.IsNull(panels.LatestEscortContractRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
