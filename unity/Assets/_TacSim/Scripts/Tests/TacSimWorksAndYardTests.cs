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
        private static readonly string Command = Rust("tacsim/src/port/bay_work/command.rs");
        private static readonly string Jobs = Rust("tacsim/src/port/bay_work/jobs.rs");
        private static readonly string Workshop = One(Jobs, @"Self::Workshop => ""([^""]+)""");
        private static readonly string CarrierBay = One(Jobs, @"Self::CarrierBay => ""([^""]+)""");
        private static readonly string Factor = One(Command, @"format!\(""( \(at \{\}x the workshop's time\))""").Replace("{}", "2");
        private static readonly string Away = One(Command, @"""( away from port \(at \{\}x the workshop's time, from her hold; no fee\))""").Replace("{}", "2");
        private static readonly string NoPart = One(Rust("tacsim/src/port/bay_work/mod.rs"), @"NO_PART: &str =\s*""([^""]+)""");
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

        private static string Stands(string name, int id, string word, string factor = "") =>
            One(Command, @"""(\{name\} \(#\{\}\) stands in a \{\}\{factor\}\.)""")
                .Replace("{name}", name).Replace("(#{})", $"(#{id})").Replace("{}", word).Replace("{factor}", factor);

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

        [Test]
        public void TheBayReportStartsAgainAtAHullThatNoFacilityWorksOn()
        {
            string mod = Rust("tacsim/src/port/bay_work/mod.rs");
            string body = mod.Substring(mod.IndexOf("pub fn facility_of(", System.StringComparison.Ordinal));
            body = body.Substring(0, body.IndexOf("fn field_over(", System.StringComparison.Ordinal));
            var reasons = Regex.Matches(body, @"ok_or\(\s*""([^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            CollectionAssert.Contains(reasons, "That hull is in no bay and no workshop.");
            string head = One(Command, @"format!\(""(\{name\} \(#\{\}\): \{why\})"", hull\.0\)");
            foreach (string why in reasons)
            {
                // The desk keeps each line apart, and both reports are in its log.
                var bay = TacSimEconomyParsers.ParseBayLines(new[]
                {
                    Stands("Phoenix", 88, Workshop),
                    "  Condition: damaged.",
                    "    hull                         damaged       40/100",
                    head.Replace("{name}", "Salt Moth").Replace("{}", "99").Replace("{why}", why),
                    "  Condition: operational.",
                    "    hull                         intact       100/100"
                });
                Assert.AreEqual(("Salt Moth", "#99", why), (bay.HullName, bay.HullRef, bay.FacilitySummary), "B-058");
                Assert.AreEqual((1, false), (bay.Sections.Count, bay.InWorkshop), why);
            }

            // The lines on a claim come before the heading, and belong to it. A crew list is no report.
            var claimed = TacSimEconomyParsers.ParseBayLines(new[]
            {
                Stands("Phoenix", 88, Workshop), "  Condition: damaged.",
                "Salt Moth is held for Anya: a carrier of theirs takes her (+bay/stow Salt Moth=<carrier>).",
                Stands("Salt Moth", 99, Workshop), "  Condition: operational.",
                "Mitya (#801): gunner, in the turret"
            });
            Assert.AreEqual(("#99", "Anya"), (claimed.HullRef, claimed.HeldForOwner));
        }

        [Test]
        public void AWorkshopsWorkIsOfferedOnlyInAWorkshop()
        {
            foreach (var (word, factor, workshop) in new[] { (Workshop, "", true), (CarrierBay, Factor, false), (CarrierBay, Away, false) })
            {
                var lines = new[]
                {
                    Stands("Phoenix", 88, word, factor), "  Condition: operational.",
                    "    hull                         intact       100/100", "      cannon                     intact",
                    "  Your right: title (everything)."
                };
                var bay = TacSimEconomyParsers.ParseBayLines(lines);
                Assert.AreEqual((workshop, !workshop, factor == Away), (bay.InWorkshop, bay.InCarrierBay, bay.AwayFromPort), "B-059 " + lines[0]);
                Assert.AreEqual(workshop ? "+bay/strip #88=cannon" : string.Empty,
                    TacSimEconomyParsers.BuildBayStripVsRepairPlan(bay, null).Parts.Single().StripCommand, lines[0]);
                var desk = Desk(new List<string>(), lines);
                foreach (string label in new[] { "STRIP", "RETURN BALE", "SCRAP HULL" })
                    Assert.AreEqual(workshop, Find(desk, label) != null, $"{label}: {lines[0]}");
            }
        }

        [Test]
        public void ARechargeIsOrderedByItsPart_AndAKindOfWorkOnlyWhenTheQuoteHasIt()
        {
            Assert.AreEqual("recharge", One(Jobs, @"format!\(""(recharge) \{\} \(\{rounds\} rounds\)"""));
            var lines = new[]
            {
                Stands("Phoenix", 88, Workshop), "  Condition: operational.",
                "    hull                         damaged       40/100",
                "  recharge laser (4 rounds)               20.00cr  0h30",
                "  rearm cannon (10 rounds, 10 ammo_he_105)   30.00cr  0h30"
            };
            var bay = TacSimEconomyParsers.ParseBayLines(lines);
            CollectionAssert.AreEqual(new[] { "laser", "cannon" }, bay.QuotedJobs.Select(j => j.OrderToken), "B-090");
            var plan = TacSimEconomyParsers.BuildBayTriagePlan(bay, 1_000_000L, new[] { "laser" });
            Assert.AreEqual((1, "+bay/order #88=laser"), (plan.Selected.JobCount, plan.Selected.OrderCommand));
            Assert.AreEqual("+bay/order #88=laser,cannon", plan.FullOverhaul.OrderCommand);

            var sent = new List<string>();
            var desk = Desk(sent, lines);
            Assert.IsNull(Find(desk, "ARMOR"), "B-071: the quote has no armor work");
            Find(desk, "REARM").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+bay/order #88=rearm" }, sent.Where(c => c.StartsWith("+bay/order")));
            Assert.IsNotNull(Find(Desk(sent, lines.Append("  armor hull                            120.00cr  4h00").ToArray()), "ARMOR"));
        }

        [Test]
        public void AReloadIsOrderedOnEveryCardOnlyFromTheReportsOwnQuote()
        {
            // A mount that is short by less than one unit of its good gets no job, so the quote can be empty.
            StringAssert.IsMatch(@"if units == 0 \{\s*continue;", Jobs);
            string nothing = One(Command, @"""(  Nothing needs doing\.)""");
            string[] Orders(params string[] lines)
            {
                var bay = TacSimEconomyParsers.ParseBayLines(lines);
                Assert.IsTrue(bay.HasReport, lines[0]);
                return new[]
                {
                    TacSimEconomyParsers.BuildMunitionsRestockPlan(null, bay, "#7").BayRearmCommand,
                    TacSimEconomyParsers.BuildVoyagePreflightChecklist(null, "stickney", bay, "#7").RearmBayCommand,
                    TacSimEconomyParsers.BuildFleetBayReadinessAdvisor(null, bay, null, null, "#7").RearmBayCommand
                };
            }
            var none = new[] { string.Empty, string.Empty, string.Empty };
            var topped = new[]
            {
                Stands("Phoenix", 90, Workshop), "  Condition: operational.", "    hull                         intact       100/100",
                "      machine_gun                intact 460/500 rounds", nothing
            };
            CollectionAssert.AreEqual(none, Orders(topped), "B-071");
            var low = topped.Take(3).Append("      machine_gun                intact 60/500 rounds")
                .Append("  rearm machine_gun (400 rounds, 4 ammo_ball_762)   100.00cr  0h30").ToArray();
            CollectionAssert.AreEqual(Enumerable.Repeat("+bay/order #90=rearm", 3), Orders(low));
            // The reply to a berth names no hull that a card could order for.
            CollectionAssert.AreEqual(none, Orders(One(Command, @"""(\{name\} is towed out of [^""]+)""").Replace("{name}", "Phoenix")));

            // The full service and the two buttons on the top row order nothing when the quote for the hull is empty.
            var bayReport = TacSimEconomyParsers.ParseBayLines(topped);
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.BuildBayFullOrder(bayReport, "#90", out _, out _));
            Assert.AreEqual(string.Empty, TacSimEconomyParsers.BuildBayRearmOrder(bayReport, "#90"));
            Assert.AreEqual("+bay/order #91=all", TacSimEconomyParsers.BuildBayFullOrder(bayReport, "#91", out _, out _));
            Assert.AreEqual("+bay/order #91=rearm", TacSimEconomyParsers.BuildBayRearmOrder(bayReport, "#91"));
            var desk = Desk(new List<string>(), topped);
            Assert.IsFalse(Find(desk, "FULL SVC").interactable);
            Assert.IsNull(Find(desk, "REARM"));
        }

        [Test]
        public void TheStripCardCountsThePartsInAnyFacility_AndGivesNoVerdictThatAnUnknownPartCouldTurn()
        {
            string[] Report(string head, string slots, string quote) =>
                new[] { head, "  Condition: operational.", "    hull                         damaged       40/100" }
                    .Concat(slots.Split(' ').Select(slot => $"      {slot}  intact")).Concat(quote.Split('\n')).ToArray();
            BayStripVsRepairPlan Appraise(string head, string slots, string quote) =>
                TacSimEconomyParsers.BuildBayStripVsRepairPlan(TacSimEconomyParsers.ParseBayLines(Report(head, slots, quote)), null);
            const string guns = "cannon machine_gun visual_sensor";
            string All(string cost) => $"  all                                    {cost}  9h00";
            string Armor(string cost) => $"  armor hull                             {cost}  9h00\n{All(cost)}";
            string dear = Armor("35,000.00cr"), cheap = Armor("10,000.00cr");
            foreach (string head in new[] { Stands("Phoenix", 88, Workshop), Stands("Phoenix", 88, CarrierBay, Factor) })
            {
                bool workshop = head == Stands("Phoenix", 88, Workshop);
                var known = Appraise(head, guns, dear);
                Assert.AreEqual((3_950_000L, "strip_first", workshop ? 3 : 0), (known.TotalIntactPartsValueMinor, known.Verdict, known.StrippableCount), "B-059 " + head);
                Assert.AreEqual(!workshop, known.VerdictNote.Contains("Parts come off only in a workshop."), head);
                Assert.AreEqual("repair", Appraise(head, guns, cheap).Verdict, head);

                var unknown = Appraise(head, guns + " power core", dear);
                Assert.AreEqual((3_950_000L, "unknown", "No Verdict"), (unknown.TotalIntactPartsValueMinor, unknown.Verdict, unknown.VerdictLabel), head);
                // More hardware makes this repair no worse, so the verdict stands.
                Assert.AreEqual("repair", Appraise(head, guns + " power core", cheap).Verdict, head);
                Assert.IsTrue(Desk(new List<string>(), Report(head, guns + " power core", dear)).GetComponentsInChildren<Text>(true)
                    .Any(t => t.text.StartsWith("[NO VERDICT]") && t.text.Contains("leaves out power, core")), head);
            }

            // Away from port there is no fee, and in no facility there is no quote.
            foreach (var plan in new[]
            {
                Appraise(Stands("Phoenix", 88, CarrierBay, Away), guns, "  armor hull                                   no fee  9h00"),
                Appraise("Phoenix (#88): That hull is in no bay and no workshop.", guns, "  Your right: title (everything).")
            })
                Assert.AreEqual(("unknown", "The report has no price for the damage."), (plan.Verdict, plan.VerdictNote));

            // The figures decide for a wreck too: she is no reason to call a cheap repair dear.
            var wreck = Report(Stands("Phoenix", 88, Workshop), guns, Armor("2,400.00cr"));
            wreck[1] = "  Condition: wreck.";
            Assert.AreEqual("repair", TacSimEconomyParsers.BuildBayStripVsRepairPlan(TacSimEconomyParsers.ParseBayLines(wreck), null).Verdict);

            // The total counts each part at its list price, in the stores or not.
            string mod = Rust("tacsim/src/port/bay_work/mod.rs");
            StringAssert.IsMatch(@"for job in quote\.jobs\.iter_mut\(\)[^{]*\{\s*if let BayJob::Replace [^=]*= &job\.job \{\s*job\.part_minor = part_price\(", mod);
            StringAssert.IsMatch(@"""all"",\s*price\(ctx, BayQuote::fee_minor\(&priced\)\)", Command);
            string Replace(string slot, string part) => $"  replace {slot,-26}         400.00cr  4h00\n    {NoPart.Replace("{part}", part)}";
            string workshopHead = Stands("Phoenix", 88, Workshop), bayHead = Stands("Phoenix", 88, CarrierBay, Factor);
            var gutted = Appraise(workshopHead, "machine_gun visual_sensor",
                string.Join("\n", Replace("cannon", "105 mm cannon mount"), Replace("laser", "laser mount, mark 1"), All("66,930.00cr")));
            Assert.AreEqual((6_693_000L, 1_150_000L, "strip_first"), (gutted.TotalRepairCostMinor, gutted.TotalIntactPartsValueMinor, gutted.Verdict));
            Assert.AreEqual("repair", Appraise(workshopHead, guns, Replace("laser", "laser mount, mark 1") + "\n" + All("30,400.00cr")).Verdict);

            // A part with no list price: the server names the slot. The plant of a corvette is one.
            StringAssert.IsMatch(@"part_price\(ctx\.w, hull, component\)\s*\.ok_or_else\(\|\| NO_PART\.replace\(""\{part\}"", component\.as_str\(\)\)\)", mod);
            // Rounds that neither the hold nor the stores have, and work that a carrier's bay can not do.
            string shortOf = One(Rust("tacsim/src/port/bay_work/magazines.rs"), @"SHORT_OF_ROUNDS: &str =\s*""([^""]+)""")
                .Replace("{need}", "3").Replace("{good}", "pd_box").Replace("{hold}", "1").Replace("{store}", "0");
            string elsewhere = One(Command, @"""(  \{:<34\} needs a \{\})""");
            string Elsewhere(string job) => elsewhere.Replace("{:<34}", job.PadRight(34)).Replace("{}", Workshop);
            foreach (var (head, unpriced, words) in new[]
            {
                (workshopHead, Replace("power", "power"), "the part for power"),
                (workshopHead, "  " + shortOf, "the rounds that are short"),
                (bayHead, string.Join("\n", new[] { "rebuild turret", "replace cannon", "replace laser" }.Select(Elsewhere)), "rebuild turret, replace cannon, replace laser")
            })
            {
                var low = Appraise(head, "machine_gun visual_sensor", Armor("250.00cr") + "\n" + unpriced);
                Assert.AreEqual((25_000L, "unknown", "No Verdict"), (low.TotalRepairCostMinor, low.Verdict, low.VerdictLabel), words);
                StringAssert.Contains($"leaves out {words}: the report has no price for that", low.VerdictNote);
                // More work makes this repair no better, so the verdict stands.
                var high = Appraise(head, "machine_gun visual_sensor", Armor("35,000.00cr") + "\n" + unpriced);
                Assert.AreEqual("strip_first", high.Verdict, words);
                StringAssert.Contains($"leaves out {words}", high.VerdictNote);
            }
        }

        [Test]
        public void ACardFromAReplyThatNamesNoHull_ActsOnNoHull()
        {
            string berthed = One(Command, @"""(\{name\} is towed out of [^""]+)""").Replace("{name}", "Phoenix");
            const string taken = "Order 5 taken in the workshop: armor hull. 120.00cr is held until the work is done, in 4h00 IC time.";
            // The tab keeps only so many lines, so a long log can drop the line that names her and keep her quote.
            const string quote = "  armor hull                             120.00cr  4h00", all = "  all                                    120.00cr  4h00";
            foreach (string[] lines in new[] { new[] { berthed }, new[] { taken }, new[] { quote, all } })
            {
                string reply = lines[0];
                var desk = Desk(new List<string>(), lines);
                Assert.IsTrue(desk.GetComponentsInChildren<Text>(true).Any(t => t.text.Contains("No hull is named: read Bay Status")), reply);
                Assert.IsFalse(Find(desk, "FULL SVC").interactable, reply);
                foreach (string label in new[] { "CANCEL BAY", "STOW", "REARM", "ARMOR" }) Assert.IsNull(Find(desk, label), $"{label}: {reply}");
            }
            // The report that names her has them all.
            var report = Desk(new List<string>(), Stands("Phoenix", 88, Workshop), "  Condition: operational.", quote, all,
                "  Berthed in this workshop; +bay/stow returns her to her carrier.", "  Order 5: workshop for 120.00cr, open, done in 3h30.");
            foreach (string label in new[] { "CANCEL BAY", "STOW", "ARMOR", "FULL SVC" }) Assert.IsNotNull(Find(report, label), label);
        }

        [Test]
        public void ADeadOrderOnTheTopRow_SaysThatTheLastReportHasNone_AndHowToReadANewOne()
        {
            var hud = Hud();
            hud.EconomyPanels.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { Stands("Phoenix", 88, Workshop), "  Condition: operational.", "  Nothing needs doing." });
            var desk = hud.EconomyPanels.IndustryTabBody;
            desk.GetComponentsInChildren<InputField>(true).Single(i => i.name == "Input_Ship").text = "#88";
            foreach (string label in new[] { "Rearm Magazines", "Full Repair" })
            {
                Find(desk, label).onClick.Invoke();
                Assert.IsTrue(desk.GetComponentsInChildren<Text>(true).Any(t => t.text.Contains("to order for #88 in the last bay report. Read Bay Status again.")), label);
            }
        }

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
                Assert.AreEqual("dray_p", TacSimEconomyParsers.BuildSpacecraftHullComparisonMatrix(drayP).ActiveHullClass);
                Assert.AreEqual("dray_p", TacSimEconomyParsers.BuildSpaceCombatMountAndScreenPlanner(drayP).ActiveHullClass);
                Assert.AreEqual("dray_p", TacSimEconomyParsers.BuildOuterSystemBodiesAtlas(drayP).HullClass);
            }
        }

        [Test]
        public void TheRefitPlannerMapsEachSlotToItsOwnPart_OrSaysThatItCanNot()
        {
            ParsedBayReport Report(params string[] lines) =>
                TacSimEconomyParsers.ParseBayLines(new[] { Stands("Scout", 88, Workshop), "  Condition: operational." }.Concat(lines).ToArray());
            string Needs(ParsedBayReport bay, TacSimTradeAndShipState trade)
            {
                var slots = TacSimEconomyParsers.BayPartsNeeded(bay, trade, out var unnamed);
                return string.Join(",", slots.Select(p => $"{p.Value}={p.Key}").Concat(unnamed.Select(slot => slot + "=?")));
            }

            int seen = 0;
            foreach (string file in Directory.GetFiles(Path.GetDirectoryName(TacSimDeadControlTests.RepoPath("crates/tacsim/content/units/dray.json")), "*.json"))
                foreach (Match slot in Regex.Matches(File.ReadAllText(file), @"""id"":\s*""([a-z_]+)"",\s*""section"":[^{]*\{[^}]*?""(?:weapon|sensor|plant|core)"":\s*""tacsim\.([a-z0-9_.]+)"""))
                {
                    string id = slot.Groups[1].Value;
                    if (Regex.IsMatch(slot.Groups[2].Value, "capital|station")) continue; // No yard builds these plants.
                    seen++;
                    string expected = id == "power" || id == "core" ? id + "=?" : $"{id}=tacsim.part.{slot.Groups[2].Value}";
                    Assert.AreEqual(expected, Needs(Report($"      {id}  destroyed"), null), $"B-067 {Path.GetFileName(file)}");
                }
            Assert.Greater(seen, 50);

            var hold = Ship("#1", "tacsim.unit.dray", "Dray", "tacsim.part.weapon.autocannon_30", "tacsim.part.weapon.cannon_105");
            var plan = TacSimEconomyParsers.BuildBayRefitPartsPlan(hold, Report("      autocannon  destroyed", "      machine_gun  damaged"));
            CollectionAssert.AreEqual(new[] { "+bay/fit #88=autocannon tacsim.part.weapon.autocannon_30" },
                plan.Select(r => r.FitCommand).Where(c => !string.IsNullOrEmpty(c)));

            // The workshop's own words name the plant, and so does the player's own ship.
            // One label can hold another: the counter-jamming pod's has the jamming pod's in it.
            foreach (var part in TacSimEconomyParsers.ShippedRefitParts)
                Assert.AreEqual($"{part.Slot}={part.PartId}",
                    Needs(Report($"      {part.Slot}  destroyed", $"  replace {part.Slot}                          400.00cr  4h00",
                        "    " + NoPart.Replace("{part}", part.Label.ToLowerInvariant())), null));
            Assert.AreEqual("power=tacsim.part.plant.hauler_mk1", Needs(Report("      power  destroyed"), Ship("#88", "tacsim.unit.dray_p", "Dray-P")));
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
                (TacSimEconomyParsers.BuildHullSelfSmeltAdvisor(rich).StatusLabel, TacSimEconomyParsers.BuildHullSelfSmeltAdvisor(rich).AdvisoryNote),
                (TacSimEconomyParsers.BuildWorksRefiningAndAmmoMatrix(rich).StatusLabel, TacSimEconomyParsers.BuildWorksRefiningAndAmmoMatrix(rich).AdvisoryNote)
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

        [Test]
        public void AWorkOrderIsDeliveredCanceledAndClosedAsTheServerDoes()
        {
            string workorder = Rust("mush-industry/src/workorder.rs");
            string provider = Rust("mush-industry/src/provider.rs");
            // `@wo/list` prints the state as Rust writes it, with the fields that some carry.
            var states = Regex.Matches(One(workorder, @"pub enum WorkOrderState \{([\s\S]*?)\n\}"), @"^ {4}([A-Z][A-Za-z]+)( \{)?", RegexOptions.Multiline)
                .Cast<Match>().Select(m => m.Groups[2].Success ? m.Groups[1].Value + " { cause: TimelineChanged }" : m.Groups[1].Value).ToList();
            Assert.AreEqual(9, states.Count);
            ParsedFacilityWorkOrderDesk Orders(string state) =>
                TacSimEconomyParsers.ParseFacilityWorkOrderLines(new[] { $"wo#1111222233334444: {state} at facility #43, quantity 2." });
            string[] Where(System.Func<ParsedWorkOrderRow, bool> rule) =>
                states.Where(s => rule(Orders(s).WorkOrders.Single())).Select(s => s.Split(' ')[0]).ToArray();
            string[] Names(string source) => Regex.Matches(source, "WorkOrderState::([A-Za-z]+)").Cast<Match>().Select(m => m.Groups[1].Value).ToArray();

            string deliver = provider.Substring(provider.IndexOf("fn wo_deliver(", System.StringComparison.Ordinal));
            CollectionAssert.AreEquivalent(Names(One(deliver, @"match order\.state\(\) \{\s*([^=]+)=> \{\}")), Where(r => r.IsDeliverable), "B-078");
            string[] terminal = Names(One(workorder, @"fn is_terminal[\s\S]*?matches!\(([\s\S]*?)\)\s*\}"));
            CollectionAssert.AreEquivalent(terminal, Where(r => r.IsTerminal));
            string[] done = Names(One(provider, @"fn cancel_cutoff\([^{]*\{\s*if \*order\.state\(\) == ([^{]+)\{"));
            CollectionAssert.AreEquivalent(terminal.Concat(done), Where(r => !r.IsCancelable));

            var desk = Desk(new List<string>(), "wo#1111222233334444: AwaitingDelivery at facility #43, quantity 2.");
            Assert.IsNotNull(Find(desk, "DELIVER"));
            Assert.IsNull(Find(desk, "CANCEL"));
            Assert.AreEqual("@wo/deliver wo#1111222233334444", TacSimEconomyParsers.BuildFacilityWorkOrderRouter(Orders("AwaitingDelivery")).PriorityActionCommand);
            Assert.IsTrue(string.IsNullOrEmpty(TacSimEconomyParsers.BuildFacilityWorkOrderRouter(Orders("Running")).PriorityActionCommand));
        }

        [Test]
        public void TheRecoveryDeskReadsEachRefusal_AndStartsAgainAtEachStatus()
        {
            string body = One(Rust("mush-campaign/src/recovery.rs"), @"pub const fn public\(self\)[^{]*\{([\s\S]*?)\n {4}\}");
            var refusals = Regex.Matches(body, @"""([^""]+)""").Cast<Match>().Select(m => m.Groups[1].Value)
                .Where(line => !line.StartsWith("Recovery is not enabled")).ToList();
            Assert.AreEqual(3, refusals.Count);
            const string status = "Recovery: 0 waiting, 1 loaners out, tiers [scout].";
            const string eligible = "You are eligible (0 accessible operational assets).";
            foreach (string refusal in refusals)
            {
                var desk = TacSimEconomyParsers.ParseRecoveryAndContactsLines(new[] { status, eligible, status, refusal });
                Assert.AreEqual(((bool?)false, refusal, (int?)null), (desk.Eligible, desk.EligibilityText, desk.AccessibleAssets), "B-066");
                Assert.IsTrue(Desk(new List<string>(), status, refusal).GetComponentsInChildren<Text>(true)
                    .Any(t => t.text == refusal && t.transform.parent.name == "RecoveryEligibilityCard"), refusal);
            }
            Assert.IsNull(TacSimEconomyParsers.ParseRecoveryAndContactsLines(new[] { status, eligible, status }).Eligible);
        }
    }
}
