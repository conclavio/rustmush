using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave PF: Treasury Liquidity & Governance Action Advisor + Wreck Salvage Recovery Logistics Planner.
    /// </summary>
    public sealed class TacSimWavePFTreasuryLiquidityAndWreckLogisticsTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 1000000,
                ""balance_text"": ""10,000.00cr"",
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }
            }"));
            return trade;
        }

        private static readonly string[] CustodyLines =
        {
            "#501 Ceres Vault — owner player [Active]"
        };

        private static readonly string[] WreckLines =
        {
            "Wreck #701 (in #55): endpoint 810 — @salvage/recover 701/810/<lot>=<endpoint>",
            "metals — 2 held reservation(s)"
        };

        [Test]
        public void BuildWreckRecoveryLogisticsAdvisor_ResolvesDestinationVaultAndWreckLotCommands()
        {
            var wrkDesk = TacSimEconomyParsers.ParseWreckAndLedgerLines(WreckLines);
            var custodyDesk = TacSimEconomyParsers.ParseFleetCustodyLines(CustodyLines);
            var plan = TacSimEconomyParsers.BuildWreckRecoveryLogisticsAdvisor(wrkDesk, custodyDesk, null);

            Assert.AreEqual(1, plan.WreckSiteCount);
            Assert.AreEqual(1, plan.ActivePoolCount);
            Assert.AreEqual("501", plan.RecommendedDestEndpointId);
            Assert.AreEqual("wrecks_available", plan.Status);
            Assert.AreEqual("@inv/show 501", plan.InspectDestPoolCommand);
            Assert.AreEqual("@inv/lots 810", plan.TopWreckListLotsCommand);
        }

        [Test]
        public void EconomyPanels_WavePFAdvisorEmitsTreasuryConfirmGuardAndWreckLogisticsActions()
        {
            var root = new GameObject("WavePFRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.History, CustodyLines);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, WreckLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestWreckRecoveryLogistics);
                Assert.AreEqual("501", panels.LatestWreckRecoveryLogistics.RecommendedDestEndpointId);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wreck_log_scan", string.Empty));
                Assert.AreEqual("@salvage/status", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wreck_log_dest", string.Empty));
                Assert.AreEqual("@inv/show 501", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("wreck_log_lots", "701"));
                Assert.AreEqual("@inv/lots 810", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
