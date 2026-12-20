using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QT: Stock AI Doctrine & Field Pilot Mind Spec Matrix + Space Picket Cast & Proving Safe-Conduct Advisor.
    /// </summary>
    public sealed class TacSimWaveQTAiDoctrinesAndPicketProvingTests
    {
        private static TacSimTradeAndShipState BuildWaveQTTradeFixture(string venue = "ceres")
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
        public void StockAiDoctrineMatrix_AuditsSixClassOneDoctrinesAndFieldPilotSpec()
        {
            var plan = TacSimEconomyParsers.BuildStockAiDoctrineMatrix(BuildWaveQTTradeFixture());
            Assert.AreEqual("stock_doctrines_ready", plan.Status);
            Assert.AreEqual(6, plan.StockDoctrineCount);
            Assert.AreEqual(6, plan.Doctrines.Count);
            Assert.AreEqual(10, plan.StockApiVersion);
            Assert.AreEqual(3, plan.StockBuildNumber);
            Assert.AreEqual(1500, plan.StockOpsCeiling);
            Assert.IsTrue(plan.HasLinkLossBackup);
            Assert.IsTrue(plan.Doctrines.Exists(d => d.Id == "linkdead_return" && d.Role == "backup"));
            Assert.AreEqual("Field Pilot", plan.ReferenceMindName);
            Assert.AreEqual("II", plan.ReferenceMindClass);
            Assert.AreEqual(19313, plan.ReferenceMindBytes);
            Assert.AreEqual(3000, plan.ReferenceOpsLimit);
            Assert.AreEqual(500, plan.ReferenceThinkMs);
            Assert.AreEqual(450, plan.ReferenceDefaultBandM);
            Assert.AreEqual(18, plan.ReferenceTerrainLabelCount);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
            Assert.AreEqual("+core", plan.CheckCoreCommand);
            Assert.AreEqual("+bay ship", plan.CheckBayCommand);
        }

        [Test]
        public void PicketAndProvingScenarios_MapsSpacePicketsAndSafeConductSuite()
        {
            var plan = TacSimEconomyParsers.BuildPicketAndProvingScenariosAdvisor(BuildWaveQTTradeFixture());
            Assert.AreEqual("picket_and_proving_ready", plan.Status);
            Assert.AreEqual(4, plan.PicketActorCount);
            Assert.AreEqual(4, plan.Pickets.Count);
            Assert.AreEqual(6.0f, plan.Pickets.Find(p => p.Id == "corvette").SpawnRangeKm, 0.01f);
            Assert.AreEqual(18.0f, plan.Pickets.Find(p => p.Id == "interdictor").SpawnRangeKm, 0.01f);
            Assert.AreEqual("Kaelen Vane", plan.Pickets.Find(p => p.Id == "raider").Commander);
            Assert.AreEqual(120.0f, plan.Pickets.Find(p => p.Id == "raider").SpawnRangeKm, 0.01f);
            Assert.AreEqual(3, plan.ProvingScenarioCount);
            Assert.AreEqual("safe_conduct.ground.v1", plan.SafeConductName);
            Assert.AreEqual(5, plan.SafeConductSeedCount);
            Assert.AreEqual(120, plan.SafeConductMaxSeconds);
            Assert.AreEqual(8, plan.SafeConductTotalCases);
            Assert.AreEqual(6, plan.SafeConductEscortCases);
            Assert.AreEqual(6, plan.SafeConductTransitCases);
            Assert.AreEqual(2000, plan.SafeConductCarrierMassKg);
            Assert.AreEqual(4000, plan.SafeConductCarrierVolumeL);
            Assert.AreEqual("line_tank", plan.ClassOneTwoChassis);
            Assert.AreEqual("heavy_mk1", plan.ClassThreeChassis);
            Assert.AreEqual("+chart", plan.CheckChartCommand);
            Assert.AreEqual("+ship", plan.CheckShipCommand);
            Assert.AreEqual("+minds", plan.CheckMindsCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQTButtonsAndResetsState()
        {
            var root = new GameObject("WaveQTRoot");
            try
            {
                var trade = BuildWaveQTTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestStockAiDoctrines);
                Assert.AreEqual("stock_doctrines_ready", panels.LatestStockAiDoctrines.Status);
                Assert.IsNotNull(panels.LatestPicketAndProvingScenarios);
                Assert.AreEqual("picket_and_proving_ready", panels.LatestPicketAndProvingScenarios.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ai_doctrine_minds", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ai_doctrine_core", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ai_doctrine_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("picket_cast_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("picket_cast_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("picket_cast_minds", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+minds",
                        "+core",
                        "+bay ship",
                        "+chart",
                        "+ship",
                        "+minds"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestStockAiDoctrines);
                Assert.IsNull(panels.LatestPicketAndProvingScenarios);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
