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
    /// Wave PK: Bay Workshop Tariff Multiplier Auditor & Order-Book Depth VWAP Slippage Calculator.
    /// </summary>
    public sealed class TacSimWavePKWorkshopTariffAndDepthSlippageTests
    {
        private static TacSimTradeAndShipState BuildWavePKTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 1000000,
                ""balance_text"": ""10,000.00cr"",
                ""listings"": [],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 60000, ""cargo_l"": 0, ""cargo_limit_l"": 80000, ""items"": [] }
                }
            }"));
            return trade.Charted();
        }

        private static readonly string[] HighMarkupBayLines =
        {
            "Phoenix (#77) stands in a workshop.",
            "Condition: operational.",
            "hull  damaged  60/100",
            "      thruster  damaged",
            "mend hull  120.00cr  1h00",
            "mend thruster  300.00cr  2h00"
        };

        private static readonly string[] ThinWallDepthLines =
        {
            "tacsim:metals in ceres",
            "last trade: 180.00cr  band: 170.00cr..215.00cr  volume (7d): 12,400.00cr",
            "depth: 180.00cr×10 183.00cr×15 215.00cr×40"
        };

        [Test]
        public void BuildWorkshopTariffAuditor_BenchmarksQuotesAgainstWorkshopTariffSchedule()
        {
            var bay = TacSimEconomyParsers.ParseBayLines(HighMarkupBayLines);
            var audit = TacSimEconomyParsers.BuildWorkshopTariffAuditor(bay, BuildWavePKTradeFixture(), "#77");

            Assert.AreEqual(40, audit.StructuralPointsMissing);
            Assert.AreEqual(1, audit.DamagedComponentsCount);
            Assert.AreEqual(24000L, audit.BaselineTariffMinor, "40*100 + 20,000 = 24,000 minor (240.00cr).");
            Assert.AreEqual(12000L, audit.MinBandMinor);
            Assert.AreEqual(48000L, audit.MaxBandMinor);
            Assert.AreEqual(42000L, audit.ActualQuotedLaborMinor);
            Assert.AreEqual(1750, audit.ImpliedMultiplierPermille, "42,000 / 24,000 = 1.75x (1750 permille).");
            Assert.AreEqual("markup", audit.Verdict);
            Assert.AreEqual("+ship/plan stickney", audit.AltWorkshopPlanCommand);
        }

        [Test]
        public void BuildMarketDepthSlippageAdvisor_ComputesVwapSlippageAndSafeLowSlipBuyQty()
        {
            var trade = BuildWavePKTradeFixture();
            var book = TacSimMarketDepthParser.ParseMarketDepthLines(ThinWallDepthLines);
            var slip = TacSimEconomyParsers.BuildMarketDepthSlippageAdvisor(book, trade);

            Assert.IsTrue(slip.HasDepth);
            Assert.AreEqual(60, slip.TargetHoldQty);
            Assert.AreEqual(60, slip.FilledQty);
            Assert.IsFalse(slip.BookExhausted);
            Assert.AreEqual(18000L, slip.TopPriceMinor);
            Assert.AreEqual(20117L, slip.VwapMinor);
            Assert.AreEqual(1176, slip.SlippageBps);
            Assert.AreEqual(25, slip.LowSlippageQty, "10t @ 180 + 15t @ 183 <= 183.60cr (+2%).");
            Assert.AreEqual("thin_slippage", slip.LiquidityGrade);
            Assert.AreEqual("+market/depth tacsim:metals", slip.RefreshDepthCommand);
            Assert.AreEqual("+market/buy metals 25", slip.SafeBuyQuoteCommand);
        }

        [Test]
        public void EconomyPanels_WavePKTariffAuditAndDepthSlippageButtonsEmitVerifiedCommands()
        {
            var root = new GameObject("WavePKRoot");
            try
            {
                var trade = BuildWavePKTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.IngestTabEchoLines(TradeTerminalTab.History, ThinWallDepthLines);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, HighMarkupBayLines);
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestWorkshopTariffAudit);
                Assert.AreEqual("markup", panels.LatestWorkshopTariffAudit.Verdict);
                Assert.IsNotNull(panels.LatestMarketDepthSlippage);
                Assert.AreEqual("thin_slippage", panels.LatestMarketDepthSlippage.LiquidityGrade);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("tariff_audit_alt", string.Empty));
                Assert.AreEqual("+ship/plan stickney", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("depth_slip_refresh", string.Empty));
                Assert.AreEqual("+market/depth tacsim:metals", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("depth_slip_buy", string.Empty));
                Assert.AreEqual("+market/buy metals 25", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
