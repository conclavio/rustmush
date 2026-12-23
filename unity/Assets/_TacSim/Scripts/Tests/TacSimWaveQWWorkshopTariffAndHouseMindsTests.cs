using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QW: Bay Workshop Labor Tariff Schedule.
    /// </summary>
    public sealed class TacSimWaveQWWorkshopTariffAndHouseMindsTests
    {
        private static TacSimTradeAndShipState BuildWaveQWTradeFixture(string venue = "stickney")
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
        public void WorkshopLaborTariff_SchedulesBaseRatesAndFlagsCeresMarkup()
        {
            var stickney = TacSimEconomyParsers.BuildWorkshopLaborTariffSchedule(BuildWaveQWTradeFixture("stickney"));
            Assert.AreEqual("base_rate_workshop", stickney.Status);
            Assert.AreEqual(1000, stickney.LocalMultiplierPermille);
            Assert.AreEqual(100, stickney.BaseHourlyRateCr);
            Assert.AreEqual(500, stickney.MinMultiplierPermille);
            Assert.AreEqual(2000, stickney.MaxMultiplierPermille);
            Assert.AreEqual(1000, stickney.BayRefitFeeCeilingCr);
            Assert.AreEqual(400, stickney.LocalRefitCostCr);
            Assert.AreEqual(5, stickney.Operations.Count);
            Assert.AreEqual(800f, stickney.Operations.Find(o => o.Id == "reconstruct_section").BaseCostCr, 0.01f);
            Assert.AreEqual("+bay ship", stickney.CheckBayCommand);
            Assert.AreEqual("+bay/quote ship", stickney.QuoteBayCommand);
            Assert.AreEqual("+market", stickney.CheckMarketCommand);

            var ceres = TacSimEconomyParsers.BuildWorkshopLaborTariffSchedule(BuildWaveQWTradeFixture("ceres"));
            Assert.AreEqual("premium_rate_workshop", ceres.Status);
            Assert.AreEqual(480, ceres.LocalRefitCostCr);
        }

        [Test]
        public void EconomyPanels_WiresWaveQWButtonsAndResetsState()
        {
            var root = new GameObject("WaveQWRoot");
            try
            {
                var trade = BuildWaveQWTradeFixture("stickney");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestWorkshopLaborTariff);
                Assert.AreEqual("base_rate_workshop", panels.LatestWorkshopLaborTariff.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("labor_tariff_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("labor_tariff_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("labor_tariff_market", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+bay ship",
                        "+bay/quote ship",
                        "+market"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestWorkshopLaborTariff);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
