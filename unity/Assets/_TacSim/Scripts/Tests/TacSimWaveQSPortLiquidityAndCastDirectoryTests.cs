using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QS: Six-Port Institutional Liquidity & Buyer Solvency Atlas + Six-Port Signatory & Desk NPC Directory.
    /// </summary>
    public sealed class TacSimWaveQSPortLiquidityAndCastDirectoryTests
    {
        private static TacSimTradeAndShipState BuildWaveQSTradeFixture(string venue = "stickney")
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
        public void PortOrgLiquidityAtlas_FlagsShallowStickneyAndTotals16570k()
        {
            var atStickney = TacSimEconomyParsers.BuildPortOrgLiquidityAtlas(BuildWaveQSTradeFixture("stickney"));
            Assert.AreEqual("shallow_buyer_warning", atStickney.Status);
            Assert.AreEqual(29, atStickney.TotalOrgCount);
            Assert.AreEqual(16570000L, atStickney.TotalSystemCapitalMajor);
            Assert.AreEqual(54, atStickney.CeresLiquiditySharePct);
            Assert.AreEqual("freeport_exchange", atStickney.DeepestSingleBuyerOrgId);
            Assert.AreEqual(6, atStickney.Ports.Count);
            Assert.AreEqual("+market", atStickney.CheckMarketCommand);
            Assert.AreEqual("+market/vendors", atStickney.CheckVendorsCommand);
            Assert.AreEqual("+chart", atStickney.CheckChartCommand);

            var atCeres = TacSimEconomyParsers.BuildPortOrgLiquidityAtlas(BuildWaveQSTradeFixture("ceres"));
            Assert.AreEqual("deep_liquidity_port", atCeres.Status);
        }

        [Test]
        public void SixPortCastDirectory_MapsAll54NamedPortStaffByVenue()
        {
            var atTitan = TacSimEconomyParsers.BuildSixPortCastDirectory(BuildWaveQSTradeFixture("titan"));
            Assert.AreEqual(54, atTitan.TotalNamedNpcs);
            Assert.AreEqual(6, atTitan.Ports.Count);
            Assert.IsNotNull(atTitan.CurrentPortEntry);
            Assert.AreEqual("titan", atTitan.CurrentPortEntry.PortId);
            Assert.AreEqual(8, atTitan.CurrentPortEntry.NpcCount);
            StringAssert.Contains("Saoirse Tupou-Lindahl", atTitan.CurrentPortEntry.ReceivingContacts);
            Assert.AreEqual("+market/vendors", atTitan.CheckVendorsCommand);
            Assert.AreEqual("+quest", atTitan.CheckQuestCommand);
            Assert.AreEqual("+passage", atTitan.CheckPassageCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQSButtonsAndResetsState()
        {
            var root = new GameObject("WaveQSRoot");
            try
            {
                var trade = BuildWaveQSTradeFixture("stickney");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestPortOrgLiquidity);
                Assert.AreEqual("shallow_buyer_warning", panels.LatestPortOrgLiquidity.Status);
                Assert.IsNotNull(panels.LatestSixPortCast);
                Assert.AreEqual("cast_directory_ready", panels.LatestSixPortCast.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_cap_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_cap_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("org_cap_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_cast_vendors", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_cast_quest", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("port_cast_passage", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+market",
                        "+market/vendors",
                        "+chart",
                        "+market/vendors",
                        "+quest",
                        "+passage"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestPortOrgLiquidity);
                Assert.IsNull(panels.LatestSixPortCast);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
