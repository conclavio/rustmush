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

        /// <summary>The industry tab with the lines in its log, and the commands that its buttons send.</summary>
        private GameObject Desk(List<string> sent, params string[] lines)
        {
            if (_root != null) Object.DestroyImmediate(_root);
            _root = new GameObject("WorksAndYardRoot");
            var hud = _root.AddComponent<TacSimHudController>();
            hud.OnCommandSubmitted += sent.Add;
            hud.BuildHud();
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
            string noPart = One(Rust("tacsim/src/port/bay_work/mod.rs"), @"NO_PART: &str =\s*""([^""]+)""").Replace("{part}", "light power plant");
            Assert.AreEqual("power=tacsim.part.plant.light_mk1",
                Needs(Report("      power  destroyed", "  replace power                          400.00cr  4h00", "    " + noPart), null));
            Assert.AreEqual("power=tacsim.part.plant.hauler_mk1", Needs(Report("      power  destroyed"), Ship("#88", "tacsim.unit.dray_p", "Dray-P")));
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
