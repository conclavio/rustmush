using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QR: System-Wide Daily Export Demand Sinks Atlas + NPC Port Mill Throughput & Restock Floor Atlas.
    /// </summary>
    public sealed class TacSimWaveQRExportSinksAndPortMillsTests
    {
        private static TacSimTradeAndShipState BuildWaveQRTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""ceres""
                }
            }"));
            return trade;
        }

        [Test]
        public void SystemExportSinksAtlas_Totals73130CreditsPerDayAcrossEightSinks()
        {
            var sinks = TacSimEconomyParsers.BuildSystemExportSinksAtlas(BuildWaveQRTradeFixture());
            Assert.AreEqual(8, sinks.SinkCount);
            Assert.AreEqual(8, sinks.Sinks.Count);
            Assert.AreEqual(73130L, sinks.TotalDailyExportCreditsMajor);
            Assert.AreEqual(51750L, sinks.DeimosDailyExportCreditsMajor);
            Assert.AreEqual(71, sinks.DeimosSharePct);
            Assert.AreEqual(21120L, sinks.TitanDailyExportCreditsMajor);
            Assert.AreEqual(29, sinks.TitanSharePct);

            var titanBoards = sinks.Sinks.Find(s => s.PortId == "titan" && s.GoodId == "instrument_boards");
            Assert.IsNotNull(titanBoards);
            Assert.AreEqual(5, titanBoards.DaysToAbsorb40tLot);

            Assert.AreEqual("+market", sinks.CheckMarketCommand);
            Assert.AreEqual("+market/depth tacsim:instrument_boards", sinks.CheckBoardsDepthCommand);
            Assert.AreEqual("+market/depth tacsim:structural_alloys", sinks.CheckAlloysDepthCommand);
        }

        [Test]
        public void PortMillThroughputAtlas_CatalogsAllSixteenNpcMillLines()
        {
            var mills = TacSimEconomyParsers.BuildPortMillThroughputAtlas(BuildWaveQRTradeFixture());
            Assert.AreEqual(16, mills.MillLineCount);
            Assert.AreEqual(16, mills.Lines.Count);
            Assert.AreEqual(3, mills.CeresMillCount);
            Assert.AreEqual(8, mills.StickneyMillCount);
            Assert.AreEqual(2, mills.LunaMillCount);
            Assert.AreEqual(3, mills.TitanMillCount);
            Assert.AreEqual(2080, mills.CrisiumBoardsFloor);
            Assert.AreEqual(5000, mills.OccatorPropellantFloor);
            Assert.AreEqual(8, mills.StickneyTorpedoFloor);

            Assert.AreEqual("+market/vendors", mills.CheckVendorsCommand);
            Assert.AreEqual("+works/quote metals", mills.QuoteMetalsCommand);
            Assert.AreEqual("+works/quote structural_alloys", mills.QuoteAlloysCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQRButtonsAndResetsState()
        {
            var root = new GameObject("WaveQRRoot");
            try
            {
                var trade = BuildWaveQRTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSystemExportSinks);
                Assert.AreEqual("export_sinks_ready", panels.LatestSystemExportSinks.Status);
                Assert.IsNotNull(panels.LatestPortMillThroughput);
                Assert.AreEqual("port_mills_ready", panels.LatestPortMillThroughput.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("export_sink_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("export_sink_boards", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("export_sink_alloys", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_mill_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_mill_metals", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_mill_alloys", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/depth tacsim:instrument_boards",
                        "+market/depth tacsim:structural_alloys",
                        "+market/vendors",
                        "+works/quote metals",
                        "+works/quote structural_alloys"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSystemExportSinks);
                Assert.IsNull(panels.LatestPortMillThroughput);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
