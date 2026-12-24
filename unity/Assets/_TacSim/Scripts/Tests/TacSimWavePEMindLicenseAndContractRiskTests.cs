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
    /// Wave PE: Mind License & AI Fleet Operating Economics + Active Contract & Escort Risk Advisor.
    /// </summary>
    public sealed class TacSimWavePEMindLicenseAndContractRiskTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 600000,
                ""balance_text"": ""6,000.00cr"",
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }
            }"));
            return trade;
        }

        private static readonly string[] ActiveHaulLines =
        {
            "Your hauls:",
            "#501 20 structural_alloys on hire from Ceres to Stickney: loaded, ready to sail"
        };

        private static readonly string[] CorridorInterdictedLines =
        {
            "Corridor ceres_stickney: interdicted.",
            "leg 1: hazard 4, interdiction 3 — crossing this boundary raises an interception"
        };

        [Test]
        public void BuildActiveContractPortfolioAdvisor_CountsTheContractsByKind()
        {
            var contracts = TacSimEconomyParsers.ParseActiveContractsLines(ActiveHaulLines);
            var plan = TacSimEconomyParsers.BuildActiveContractPortfolioAdvisor(contracts);

            Assert.AreEqual(1, plan.TotalActiveCount);
            Assert.AreEqual(1, plan.HaulCount);
            Assert.AreEqual(0, plan.EscortCount);
            Assert.AreEqual("active_commitments", plan.Status);
        }

        [Test]
        public void EconomyPanels_WavePEAdvisorEmitsContractActions()
        {
            var root = new GameObject("WavePERoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.Jobs, ActiveHaulLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestActiveContractPortfolio);
                Assert.AreEqual(1, panels.LatestActiveContractPortfolio.HaulCount);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("contract_port_find_escort", string.Empty));
                Assert.AreEqual("+market/jobs escort", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
