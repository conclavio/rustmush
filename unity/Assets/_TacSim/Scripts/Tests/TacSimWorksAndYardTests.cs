using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The works, the yard and the bay (review 53a). The words come from the server's own source, so a sentence
    /// that changes there fails here. The web's twin is `web/src/lib/tacsim/worksAndYard.test.ts`.
    /// </summary>
    public sealed class TacSimWorksAndYardTests
    {
        private GameObject _root;

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        private static string Rust(string path) => File.ReadAllText(TacSimDeadControlTests.RepoPath("crates/" + path));

        private static string One(string source, string pattern)
        {
            var found = Regex.Match(source, pattern);
            Assert.IsTrue(found.Success, $"the server no longer says {pattern}");
            return found.Groups[1].Value;
        }

        private TacSimHudController Hud()
        {
            if (_root != null) Object.DestroyImmediate(_root);
            _root = new GameObject("WorksAndYardRoot");
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            return hud;
        }

        /// <summary>The industry tab with the lines in its log, and the commands that its buttons send.</summary>
        private GameObject Desk(List<string> sent, params string[] lines)
        {
            var hud = Hud();
            hud.OnCommandSubmitted += sent.Add;
            hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, lines);
            return hud.EconomyPanels.IndustryTabBody;
        }

        private static Button Find(GameObject root, string label) =>
            root.GetComponentsInChildren<Button>(true).FirstOrDefault(b => b.GetComponentInChildren<Text>(true)?.text == label);

        private static TacSimTradeAndShipState Ship(string hullId, string unit, string cls, params string[] hold)
        {
            string items = string.Join(",", hold.Select(good => $@"{{ ""good"": ""{good}"", ""label"": ""{good}"", ""qty"": 1, ""unit"": ""each"" }}"));
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true, ""venue"": ""ceres"", ""listings"": [],
                ""ship"": {{ ""hull_id"": ""{hullId}"", ""hull_name"": ""Vanguard"", ""class"": ""{cls}"", ""unit"": ""{unit}"", ""docked"": true, ""port"": ""ceres_port"",
                    ""stowage"": {{ ""items"": [{items}] }} }}
            }}"));
            return trade;
        }

        [Test]
        public void ADrayPIsKnownByHerUnitIdOnEveryCard()
        {
            string word = One(Rust("tacsim/src/port/ship.rs"), @"const HULL_CLASS_PROSPECTOR: &str = ""([^""]+)""");
            foreach (var drayP in new[] { Ship("#77", "tacsim.unit.dray_p", word), Ship("#77", string.Empty, word) })
            {
                Assert.AreEqual("dray_p", TacSimEconomyParsers.ShipUnitKey(drayP), "B-062");
                Assert.IsTrue(TacSimEconomyParsers.BuildDrayPBayPairingPlanner(drayP).IsDrayP);
                Assert.AreEqual("dray_p", TacSimEconomyParsers.BuildShipInteriorAndStowageAtlas(drayP).ActiveEntry.HullId);
                Assert.AreEqual("dray_p", TacSimEconomyParsers.BuildSpaceRcsAndMagazineAtlas(drayP).ActiveEntry.FitId);
                Assert.AreEqual("dray_p", TacSimEconomyParsers.BuildSpaceOrdnanceReadinessAdvisor(drayP).FitId);
                Assert.IsTrue(TacSimEconomyParsers.BuildOrbitalClusterMiningPlanner(drayP).IsProspectorHull);
                Assert.AreEqual("dray_p", TacSimEconomyParsers.BuildSpaceCombatMountAndScreenPlanner(drayP).ActiveHullClass);
                Assert.AreEqual("dray_p", TacSimEconomyParsers.BuildOuterSystemBodiesAtlas(drayP).HullClass);
            }
        }

        [Test]
        public void TheRefitPlannerTakesThePartOfEachSlotFromTheWorkshop_AndSaysWhichSlotHasNone()
        {
            var bay = TacSimBayRows.Of(@"""components"":[{""component"":""autocannon"",""part"":{""good"":""tacsim.part.weapon.autocannon_30""}},{""component"":""power"",""part"":null}]",
                TacSimBayRows.Job("replace:autocannon", 400), TacSimBayRows.Job("mend:machine_gun", 200), TacSimBayRows.Job("replace:power", 400));
            var slots = TacSimEconomyParsers.BayPartsNeeded(bay, out var unnamed);
            CollectionAssert.AreEqual(new[] { "autocannon=tacsim.part.weapon.autocannon_30" }, slots.Select(p => $"{p.Value}={p.Key}"));
            CollectionAssert.AreEqual(new[] { "power" }, unnamed);
            CollectionAssert.IsEmpty(TacSimEconomyParsers.BayPartsNeeded(null, out _));

            var hold = Ship("#1", "tacsim.unit.dray", "Dray", "tacsim.part.weapon.autocannon_30", "tacsim.part.weapon.cannon_105");
            var needed = TacSimEconomyParsers.BuildBayRefitPartsPlan(hold, bay).FindAll(row => row.NeededByCurrentBay);
            Assert.AreEqual(("tacsim.part.weapon.autocannon_30", "autocannon", "stowed"), (needed.Single().PartId, needed.Single().MatchingBaySlot, needed.Single().Verdict));
        }

        /// <summary>A rich player at Stickney, where every works's product pays more than its inputs.</summary>
        private static TacSimTradeAndShipState Rich()
        {
            string Row(int id, string side, string good, int price) =>
                $@"{{ ""id"": {id}, ""side"": ""{side}"", ""good"": ""{good}"", ""good_label"": ""{good}"", ""available_qty"": 400, ""unit_price_minor"": {price}, ""price_text"": ""x"", ""funded"": true }}";
            string Held(string good, int qty) => $@"{{ ""good"": ""{good}"", ""label"": ""{good}"", ""qty"": {qty}, ""unit"": ""t"" }}";
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true, ""venue"": ""stickney"", ""balance_minor"": 900000000, ""balance_text"": ""9,000,000.00cr"",
                ""listings"": [{Row(1, "ask", "structural_alloys", 40000)}, {Row(2, "ask", "industrial_parts", 40000)}, {Row(3, "ask", "metal_ore", 3000)},
                    {Row(4, "ask", "carbon_ore", 5000)}, {Row(5, "ask", "volatiles", 10000)}, {Row(6, "ask", "ammo_he_105", 15000)},
                    {Row(7, "bid", "metals", 30000)}, {Row(8, "bid", "metal_ore", 3000)}, {Row(9, "bid", "structural_alloys", 45000)}],
                ""ship"": {{ ""hull_id"": ""#77"", ""hull_name"": ""Vanguard"", ""class"": ""Dray"", ""unit"": ""tacsim.unit.dray"", ""docked"": true, ""port"": ""stickney"",
                    ""stowage"": {{ ""cargo_limit_kg"": 100000, ""cargo_limit_l"": 120000, ""items"": [{Held("metal_ore", 20)}, {Held("structural_alloys", 5)}, {Held("industrial_parts", 5)}] }} }}
            }}"));
            return trade;
        }

        // No card may give a verdict that the fee, or the rest of a hull's bill, can turn.
        private static readonly Regex Verdict = new Regex(
            @"profit|sav(?:e|ing)s?\b|% off|afford|cheaper|\bROI\b|bargain|premium price|pays back|payback|break-even|\bfunded\b|frees|\+[\d,.]+k?cr", RegexOptions.IgnoreCase);

        [Test]
        public void NoCardClaimsAProfitOrABillThatOnlyTheServerCanPrice()
        {
            Assert.AreEqual("; fee ", One(Rust("tacsim/src/port/works.rs"), @"FEE_CLAUSE: &str = ""([^""]+)"""));
            const string fee = TacSimEconomyParsers.BeforeWorksFee, bulk = TacSimEconomyParsers.BulkMaterialsOnly;
            var rich = Rich();
            var craft = new (string Label, string Note)[]
            {
                (TacSimEconomyParsers.BuildWorkshopThroughputOptimizer(rich).StatusLabel, TacSimEconomyParsers.BuildWorkshopThroughputOptimizer(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildModuleCraftVsBuyAdvisor(rich).StatusLabel, TacSimEconomyParsers.BuildModuleCraftVsBuyAdvisor(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildGroundWeaponMountCraftAdvisor(rich).StatusLabel, TacSimEconomyParsers.BuildGroundWeaponMountCraftAdvisor(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildPowerPlantWorksAdvisor(rich).StatusLabel, TacSimEconomyParsers.BuildPowerPlantWorksAdvisor(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildSpaceOrdnanceWorksEstimator(rich).StatusLabel, TacSimEconomyParsers.BuildSpaceOrdnanceWorksEstimator(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildRefitPlantAndCoreBudgetAdvisor(rich).StatusLabel, TacSimEconomyParsers.BuildRefitPlantAndCoreBudgetAdvisor(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildGroundMunitionsRefitAdvisor(rich).StatusLabel, TacSimEconomyParsers.BuildGroundMunitionsRefitAdvisor(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildSensorEwRefitAdvisor(rich).StatusLabel, TacSimEconomyParsers.BuildSensorEwRefitAdvisor(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildRelayManufacturingAdvisor(rich).StatusLabel, TacSimEconomyParsers.BuildRelayManufacturingAdvisor(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildTwoStageRelayChainPlanner(rich).StatusLabel, TacSimEconomyParsers.BuildTwoStageRelayChainPlanner(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildRelayServiceTariffAdvisor(rich).StatusLabel, TacSimEconomyParsers.BuildRelayServiceTariffAdvisor(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildSpaceOrdnanceReadinessAdvisor(rich).StatusLabel, TacSimEconomyParsers.BuildSpaceOrdnanceReadinessAdvisor(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildHullSelfSmeltAdvisor(rich).StatusLabel, TacSimEconomyParsers.BuildHullSelfSmeltAdvisor(rich).AdvisoryNote)
            };
            foreach (var (label, note) in craft)
            {
                StringAssert.Contains(fee, note, "B-065 " + label);
                StringAssert.DoesNotMatch(Verdict.ToString(), $"{label} {note}".ToLowerInvariant(), "B-065 " + label);
            }
            Assert.AreEqual("ask_fee", TacSimEconomyParsers.AnalyzeRefiningMargins(rich).Find(r => r.RecipeId == "metals").Verdict);
            StringAssert.Contains(fee, TacSimEconomyParsers.BuildOreHaulPipelinePlan(rich).Find(r => r.Id == "metal_ore_chain").BestStageLabel);
            var cargo = TacSimEconomyParsers.BuildCargoLiquidationPlan(rich).Rows.Find(r => r.GoodId == "metal_ore");
            Assert.AreEqual(("sell_local", 60000L, (long?)240000L), (cargo.BestAction, cargo.BestValueMinor, cargo.RefinedValueMinor));

            var yard = TacSimEconomyParsers.BuildShipyardHullCommissionScheduler(rich);
            var lease = TacSimEconomyParsers.BuildRigLeaseVsBuildAdvisor(rich);
            var recovery = TacSimEconomyParsers.BuildHeavyRecoveryFleetAdvisor(rich);
            foreach (string note in new[] { yard.AdvisoryNote, lease.AdvisoryNote, recovery.AdvisoryNote }) StringAssert.Contains(bulk, note, "B-073, B-074");
            foreach (string text in new[] { yard.StatusLabel + yard.AdvisoryNote, lease.StatusLabel + lease.AdvisoryNote })
                StringAssert.DoesNotMatch(Verdict.ToString(), text.ToLowerInvariant());
            Assert.AreEqual("Wrecker Lease Funded (36t Tow)", recovery.StatusLabel);

            // The escort's bulk goods are all in the hold, and her bill still wants a part for each slot.
            var escort = TacSimEconomyParsers.BuildRecipeProcurementPlan(rich, "tv_escort");
            Assert.AreEqual((100, true, bulk), (escort.ReadinessPct, escort.IsYard, escort.LeavesOut), "B-086");
            Assert.AreEqual(fee, TacSimEconomyParsers.BuildRecipeProcurementPlan(rich, "metals").LeavesOut);

            var hud = Hud();
            hud.BindTradeState(rich);
            hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Jobs, new[]
            {
                "Hulls for sale by the recovery houses:",
                "#950 Dray Freighter, restored by Ceres Recovery at Ceres: 150,000.00cr.",
                "#951 Escort Mk1, restored by Ceres Recovery at Ceres: 2,500.00cr."
            });
            hud.EconomyPanels.SetProfitAdvisorOpen(true);
            hud.EconomyPanels.SetBomProcurementSelectionForTests("tv_escort");
            string drawn = string.Join("\n", hud.EconomyPanels.IndustryTabBody.GetComponentsInChildren<Text>(true).Select(t => t.text));
            StringAssert.Contains("[QUOTE WORKS FEE]", drawn);
            StringAssert.Contains($"[BULK 100%] Escort hull x1 (48 WU) · Bulk materials stowed ({bulk})", drawn);
            StringAssert.Contains($"#951 Escort Mk1 · 2,500.00cr · A new build takes 1,600cr of {bulk}", drawn);
            StringAssert.DoesNotMatch("smelt profit|craft cheaper|refine first|all materials stowed|value-add|premium price|bargain|pair funded", drawn.ToLowerInvariant());
        }

        [Test]
        public void EachFixedWorksOrYardCommandNamesAShippedRecipe()
        {
            var has = new Dictionary<string, string>
            {
                ["works"] = Rust("tacsim/content/industry/recipes-v2.json"),
                ["yard"] = Rust("tacsim/content/industry/hulls-v2.json")
            };
            string ui = Path.GetDirectoryName(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimEconomyPanels.cs"));
            foreach (string file in Directory.GetFiles(ui, "*.cs"))
                foreach (Match m in Regex.Matches(File.ReadAllText(file), @"\+(works|yard)/(?:quote|order) ([a-z][a-z0-9_]*)"))
                    StringAssert.IsMatch($@"\n    ""{m.Groups[2].Value}"": \{{", has[m.Groups[1].Value], $"B-064 {Path.GetFileName(file)}: {m.Value}");
        }

    }
}
