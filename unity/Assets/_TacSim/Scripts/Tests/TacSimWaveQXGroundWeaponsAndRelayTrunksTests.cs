using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QX: Malapert Relay Trunk Network Coverage Atlas.
    /// </summary>
    public sealed class TacSimWaveQXGroundWeaponsAndRelayTrunksTests
    {
        private static TacSimTradeAndShipState BuildWaveQXTradeFixture(string venue = "titan")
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
        public void RelayTrunkCoverageAtlas_MapsFourTrunksAndFlagsTitanDarkPort()
        {
            var titan = TacSimEconomyParsers.BuildRelayTrunkCoverageAtlas(BuildWaveQXTradeFixture("titan"));
            Assert.AreEqual("dark_port_private_relay_needed", titan.Status);
            Assert.IsFalse(titan.IsLocalPortCovered);
            Assert.AreEqual(4, titan.FixedTrunkPairCount);
            Assert.AreEqual(5, titan.FixedNodeCount);
            Assert.AreEqual(5, titan.Nodes.Count);
            Assert.AreEqual(57, titan.TotalCoveredRooms);
            Assert.AreEqual(1024, titan.TrunkBytesPerIcSec);
            Assert.AreEqual(48, titan.BlankWorkUnits);
            Assert.AreEqual(120, titan.PrivatePairWorkUnits);
            Assert.AreEqual("+relaypair", titan.CheckRelayPairCommand);
            Assert.AreEqual("+relayfleet", titan.CheckRelayFleetCommand);
            Assert.AreEqual("+chart", titan.CheckChartCommand);

            var deimos = TacSimEconomyParsers.BuildRelayTrunkCoverageAtlas(BuildWaveQXTradeFixture("deimos"));
            Assert.AreEqual("covered_by_fixed_trunk", deimos.Status);
            Assert.IsTrue(deimos.IsLocalPortCovered);
        }

        [Test]
        public void EconomyPanels_WiresWaveQXButtonsAndResetsState()
        {
            var root = new GameObject("WaveQXRoot");
            try
            {
                var trade = BuildWaveQXTradeFixture("titan");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestRelayTrunkCoverage);
                Assert.AreEqual("dark_port_private_relay_needed", panels.LatestRelayTrunkCoverage.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_trunk_pair", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_trunk_fleet", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("relay_trunk_chart", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+relaypair",
                        "+relayfleet",
                        "+chart"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestRelayTrunkCoverage);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
