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
        public void WorkshopLaborScheduleAdvisor_BillsParsedBayDamageAndComputesStickneySavings()
        {
            var damagedBay = TacSimEconomyParsers.ParseBayLines(new[]
            {
                "Line Tank (#44) stands in a workshop.",
                "  hull      damaged    100/200",
                "  turret    destroyed  0/100",
                "      cannon    damaged  20/40 rounds",
                "      sensor    destroyed"
            });

            var labor = TacSimEconomyParsers.BuildWorkshopLaborScheduleAdvisor(BuildWaveQATradeFixture("ceres"), damagedBay);
            Assert.AreEqual(1200, labor.LocalMultiplierPermille);
            Assert.AreEqual(200, labor.MissingStructuralPoints);
            Assert.AreEqual(1, labor.DestroyedSectionsCount);
            Assert.AreEqual(1, labor.DamagedComponentsCount);
            Assert.AreEqual(1, labor.DestroyedComponentsCount);
            Assert.AreEqual(20, labor.MissingAmmoRounds);
            Assert.AreEqual(160500L, labor.EstimatedBaseLaborMinor);
            Assert.AreEqual(192600L, labor.EstimatedLocalLaborMinor);
            Assert.AreEqual(32100L, labor.EstimatedStickneySavingsMinor);
            Assert.AreEqual("active_damage_billed", labor.Status);
            Assert.AreEqual("+bay ship", labor.InspectBayCommand);
            Assert.AreEqual("+bay/quote ship", labor.QuoteBayCommand);
            Assert.AreEqual("+ship/plan stickney", labor.PlanWorkshopCommand);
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
            Assert.AreEqual("+core", cores.CheckCoreCommand);
            Assert.AreEqual("+works/quote module_command", cores.QuoteModuleCommand);
            Assert.AreEqual("+minds", cores.CheckMindsCommand);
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
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);
                panels.IngestTabEchoLines(TradeTerminalTab.Industry, new[]
                {
                    "Line Tank (#44) stands in a workshop.",
                    "  hull      damaged    100/200",
                    "  turret    destroyed  0/100",
                    "      cannon    damaged  20/40 rounds",
                    "      sensor    destroyed"
                });

                Assert.IsNotNull(panels.LatestWorkshopLaborSchedule);
                Assert.AreEqual("active_damage_billed", panels.LatestWorkshopLaborSchedule.Status);
                Assert.AreEqual(192600L, panels.LatestWorkshopLaborSchedule.EstimatedLocalLaborMinor);
                Assert.IsNotNull(panels.LatestGovernedCoreDieChain);
                Assert.AreEqual("class_iii_funded", panels.LatestGovernedCoreDieChain.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("labor_sched_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("labor_sched_quote", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("labor_sched_plan", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gov_core_shop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gov_core_module", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("gov_core_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[] { "+bay ship", "+bay/quote ship", "+ship/plan stickney", "+core", "+works/quote module_command", "+minds" },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestWorkshopLaborSchedule);
                Assert.IsNull(panels.LatestGovernedCoreDieChain);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
