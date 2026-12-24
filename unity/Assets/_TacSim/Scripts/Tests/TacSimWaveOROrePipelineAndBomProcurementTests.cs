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
    /// Wave OR: Multi-Stage Ore Haul Refining Pipeline Planner & Shipyard/Refit BOM Procurement Readiness Calculator.
    /// </summary>
    public sealed class TacSimWaveOROrePipelineAndBomProcurementTests
    {
        private static TacSimTradeAndShipState BuildTradeFixture()
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                ""enabled"": true,
                ""venue"": ""ceres"",
                ""credits_minor"": 350000,
                ""balance_text"": ""3,500.00cr"",
                ""listings"": [
                    { ""id"": 501, ""side"": ""ask"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 3, ""unit_price_minor"": 38000, ""price_text"": ""380.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 502, ""side"": ""ask"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 10, ""unit_price_minor"": 42000, ""price_text"": ""420.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 503, ""side"": ""ask"", ""good"": ""industrial_parts"", ""good_label"": ""Industrial Parts"", ""available_qty"": 10, ""unit_price_minor"": 45000, ""price_text"": ""450.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 504, ""side"": ""ask"", ""good"": ""instrument_boards"", ""good_label"": ""Instrument Boards"", ""available_qty"": 2, ""unit_price_minor"": 90000, ""price_text"": ""900.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 505, ""side"": ""ask"", ""good"": ""carbon_ore"", ""good_label"": ""Carbon Ore"", ""available_qty"": 20, ""unit_price_minor"": 5000, ""price_text"": ""50.00cr"", ""vendor_name"": ""Ceres Exchange"", ""funded"": true },
                    { ""id"": 601, ""side"": ""bid"", ""good"": ""metal_ore"", ""good_label"": ""Metal Ore"", ""available_qty"": 100, ""unit_price_minor"": 7000, ""price_text"": ""70.00cr"", ""funded"": true, ""vendor_name"": ""Ceres Foundry"" },
                    { ""id"": 602, ""side"": ""bid"", ""good"": ""metals"", ""good_label"": ""Refined Metals"", ""available_qty"": 100, ""unit_price_minor"": 21000, ""price_text"": ""210.00cr"", ""funded"": true, ""vendor_name"": ""Ceres Foundry"" },
                    { ""id"": 603, ""side"": ""bid"", ""good"": ""structural_alloys"", ""good_label"": ""Structural Alloys"", ""available_qty"": 100, ""unit_price_minor"": 42000, ""price_text"": ""420.00cr"", ""funded"": true, ""vendor_name"": ""Ceres Yard"" },
                    { ""id"": 604, ""side"": ""bid"", ""good"": ""industrial_parts"", ""good_label"": ""Industrial Parts"", ""available_qty"": 100, ""unit_price_minor"": 48000, ""price_text"": ""480.00cr"", ""funded"": true, ""vendor_name"": ""Ceres Yard"" }
                ],
                ""ship"": {
                    ""hull_id"": ""#77"",
                    ""hull_name"": ""Phoenix"",
                    ""docked"": true,
                    ""port"": ""ceres"",
                    ""stowage"": {
                        ""cargo_kg"": 75000,
                        ""cargo_limit_kg"": 100000,
                        ""items"": [
                            { ""good"": ""metal_ore"", ""label"": ""Metal Ore"", ""qty"": 50, ""unit"": ""t"", ""mass_kg"": 50000 },
                            { ""good"": ""metals"", ""label"": ""Refined Metals"", ""qty"": 25, ""unit"": ""t"", ""mass_kg"": 25000 },
                            { ""good"": ""structural_alloys"", ""label"": ""Structural Alloys"", ""qty"": 2, ""unit"": ""t"", ""mass_kg"": 2000 }
                        ]
                    }
                },
                ""locker"": {
                    ""open"": true,
                    ""venue"": ""ceres"",
                    ""items"": [
                        { ""good"": ""industrial_parts"", ""label"": ""Industrial Parts"", ""qty"": 1, ""unit"": ""t"", ""mass_kg"": 1000 }
                    ]
                }
            }"));
            return trade;
        }

        [Test]
        public void Parsers_ComputeMultiStageOrePipelinesAndBomProcurementAcrossAllCatalogRecipes()
        {
            for (int i = 0; i < TacSimEconomyParsers.YardCatalog.Length; i++)
            {
                var r = TacSimEconomyParsers.YardCatalog[i];
                var parsed = TacSimEconomyParsers.ParseRecipeInputsSummary(r.InputsSummary);
                Assert.GreaterOrEqual(parsed.Count, 1, $"Yard recipe {r.Id} BOM must parse");
            }
            for (int i = 0; i < TacSimEconomyParsers.WorksCatalog.Length; i++)
            {
                var r = TacSimEconomyParsers.WorksCatalog[i];
                var parsed = TacSimEconomyParsers.ParseRecipeInputsSummary(r.InputsSummary);
                Assert.GreaterOrEqual(parsed.Count, 1, $"Works recipe {r.Id} BOM must parse");
            }

            var trade = BuildTradeFixture();
            var pipes = TacSimEconomyParsers.BuildOreHaulPipelinePlan(trade);
            var metalPipe = pipes.Find(p => p.Id == "metal_ore_chain");
            Assert.IsNotNull(metalPipe);
            Assert.IsFalse(metalPipe.IsPreview);
            Assert.AreEqual(50, metalPipe.StowedQty);
            Assert.AreEqual(5, metalPipe.Stage1Batches);
            Assert.AreEqual(20, metalPipe.Stage1OutputQty);
            Assert.AreEqual(30, metalPipe.Stage1MassSavedTonnes);
            Assert.AreEqual(17000, metalPipe.Stage1VolumeSavedLiters);
            Assert.AreEqual(4, metalPipe.Stage2Batches);
            Assert.AreEqual(16, metalPipe.Stage2OutputQty);
            Assert.AreEqual(46, metalPipe.Stage2TotalWorkUnits);
            Assert.AreEqual(34, metalPipe.Stage2MassSavedTonnes);
            Assert.AreEqual(20200, metalPipe.Stage2VolumeSavedLiters);
            Assert.AreEqual("stage2", metalPipe.BestStage);
            Assert.AreEqual(322000L, metalPipe.Stage2DeltaVsRawMinor);
            Assert.AreEqual("+works/quote metals 5", metalPipe.Stage1QuoteCommand);
            Assert.AreEqual("+works/order metals 5", metalPipe.Stage1OrderCommand);
            Assert.AreEqual("+works/quote structural_alloys 4", metalPipe.Stage2QuoteCommand);

            var fittingsPipe = pipes.Find(p => p.Id == "metals_fittings_chain");
            Assert.IsNotNull(fittingsPipe);
            Assert.AreEqual(5, fittingsPipe.Stage1Batches);
            Assert.AreEqual(4, fittingsPipe.Stage2Batches);
            Assert.IsTrue(fittingsPipe.Stage2AuxInputNote.Contains("4 carbon_ore"));
            Assert.Less(fittingsPipe.Stage2VolumeSavedLiters, 0);

            var prospector = TacSimEconomyParsers.BuildRecipeProcurementPlan(trade, "tv_prospector", 1);
            Assert.IsNotNull(prospector);
            Assert.IsTrue(prospector.IsYard);
            Assert.AreEqual(43, prospector.ReadinessPct);
            Assert.IsFalse(prospector.AllStowed);
            Assert.IsTrue(prospector.AllLocallyBuyable);
            Assert.AreEqual(159000L, prospector.EstimatedShortfallCostMinor);
            Assert.IsTrue(prospector.Affordable);
            Assert.AreEqual("+yard/quote tv_prospector", prospector.QuoteRecipeCommand);
            Assert.AreEqual("+yard/order tv_prospector", prospector.OrderRecipeCommand);
            var alloyIng = prospector.Ingredients.Find(x => x.GoodId == "structural_alloys");
            Assert.IsNotNull(alloyIng);
            Assert.AreEqual(3, alloyIng.ShortfallQty);
            Assert.AreEqual("+market/quote 501=3", alloyIng.MarketQuoteCommand);

            var laser = TacSimEconomyParsers.BuildRecipeProcurementPlan(trade, "mount_laser", 2);
            Assert.IsNotNull(laser);
            Assert.IsFalse(laser.IsYard);
            Assert.AreEqual(2, laser.Batches);
            Assert.AreEqual(320, laser.TotalWorkUnits);
            Assert.AreEqual(391000L, laser.EstimatedShortfallCostMinor);
            Assert.IsFalse(laser.Affordable);
            Assert.AreEqual(41000L, laser.CreditShortfallMinor);
            Assert.AreEqual("+works/quote mount_laser 2", laser.QuoteRecipeCommand);
            Assert.AreEqual("+works/order mount_laser 2", laser.OrderRecipeCommand);

            var ranked = TacSimEconomyParsers.RankProcurementReadyRecipes(trade, "all", 5);
            Assert.AreEqual(5, ranked.Count);
            Assert.AreEqual("mount_mg", ranked[0].RecipeId);
            Assert.IsTrue(ranked[0].AllStowed);
            Assert.AreEqual(100, ranked[0].ReadinessPct);
        }

        [Test]
        public void EconomyPanels_DispatchesOrePipelineAndBomProcurementActionsWithConfirmation()
        {
            var root = new GameObject("WaveORRoot");
            try
            {
                var trade = BuildTradeFixture();
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.EconomyPanels.OpenedInPlaceOf += emitted.Add;
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);
                Assert.AreEqual(4, panels.LatestOreHaulPipelines.Count);
                Assert.IsNotNull(panels.LatestBomProcurementPlan);
                Assert.AreEqual("tv_prospector", panels.LatestBomProcurementPlan.RecipeId);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pipe_s1_quote", "metal_ore_chain"));
                Assert.AreEqual("+works/quote metals 5", emitted[emitted.Count - 1]);

                int beforePipeOrd = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pipe_s1_order", "metal_ore_chain"));
                Assert.AreEqual(beforePipeOrd, emitted.Count);
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pipe_s1_order", "metal_ore_chain"));
                Assert.AreEqual("+works/order metals 5", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("pipe_s2_quote", "metal_ore_chain"));
                Assert.AreEqual("+works/quote structural_alloys 4", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bom_shortfall_quote", "structural_alloys"));
                Assert.AreEqual("+market/quote 501=3", emitted[emitted.Count - 1]);

                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bom_quote_recipe", string.Empty));
                Assert.AreEqual("+yard/quote tv_prospector", emitted[emitted.Count - 1]);

                int beforeBomOrd = emitted.Count;
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bom_order_recipe", string.Empty));
                Assert.AreEqual(beforeBomOrd, emitted.Count);
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bom_order_recipe", string.Empty));
                Assert.AreEqual("+yard/order tv_prospector", emitted[emitted.Count - 1]);

                panels.SetBomProcurementSelectionForTests("mount_laser", 2);
                Assert.AreEqual("mount_laser", panels.LatestBomProcurementPlan.RecipeId);
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("bom_quote_recipe", string.Empty));
                Assert.AreEqual("+works/quote mount_laser 2", emitted[emitted.Count - 1]);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
