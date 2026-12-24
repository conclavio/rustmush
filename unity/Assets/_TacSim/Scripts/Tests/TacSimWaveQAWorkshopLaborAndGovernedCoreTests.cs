using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QA: Workshop Labor Tariff Schedule Estimator + Governed Hardware Core Integration & Monthly Die Quota Advisor.
    /// </summary>
    public sealed class TacSimWaveQAWorkshopLaborAndGovernedCoreTests
    {
        private static TacSimTradeAndShipState BuildWaveQATradeFixture(string venue = "ceres", long creditsMinor = 3000000L)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": {creditsMinor},
                ""balance_text"": ""{creditsMinor / 100}.00cr"",
                ""listings"": [
                    {{ ""id"": 1, ""side"": ""ask"", ""good"": ""instrument_boards"", ""available_qty"": 10, ""unit_price_minor"": 90000, ""price_text"": ""900.00cr"", ""funded"": true }},
                    {{ ""id"": 2, ""side"": ""ask"", ""good"": ""strategic_ore"", ""available_qty"": 10, ""unit_price_minor"": 60000, ""price_text"": ""600.00cr"", ""funded"": true }}
                ],
                ""ship"": {{
                    ""hull_id"": ""#44"",
                    ""hull_name"": ""Line Tank"",
                    ""hull_class"": ""dray"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade.Charted();
        }

        [Test]
        public void GovernedCoreDieChainAdvisor_ComputesTurnkeyIntegrationAndMonthlyDieQuotas()
        {
            var cores = TacSimEconomyParsers.BuildGovernedCoreDieChainAdvisor(BuildWaveQATradeFixture("ceres", 3000000L));
            Assert.AreEqual(3, cores.Rows.Count);
            Assert.AreEqual(84, cores.TotalMonthlySystemDies);
            Assert.AreEqual("III", cores.HighestAffordableClass);
            Assert.AreEqual("class_iii_funded", cores.Status);
            Assert.AreEqual(2760000L, cores.Rows[2].TotalTurnkeyMinor);
            Assert.AreEqual(480000L, cores.Rows[2].DieChainBomMinor);
            Assert.AreEqual("+works/quote module_command", cores.QuoteModuleCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQAButtonsAndResetsState()
        {
            var root = new GameObject("WaveQARoot");
            try
            {
                var trade = BuildWaveQATradeFixture("ceres", 3000000L);
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.EconomyPanels.OpenedInPlaceOf += emitted.Add;
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestGovernedCoreDieChain);
                Assert.AreEqual("class_iii_funded", panels.LatestGovernedCoreDieChain.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gov_core_shop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gov_core_module", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gov_core_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[] { "+core", "+works/quote module_command", "+minds" },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestGovernedCoreDieChain);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
