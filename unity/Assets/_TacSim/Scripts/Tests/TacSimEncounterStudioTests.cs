using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimEncounterStudioTests
    {
        [Test]
        public void EncounterModelAndView_AnalyzeRaidersScenariosAndPicketCast()
        {
            var raidersDoc = JsonNode.Parse(@"{
                ""schema"": 5,
                ""raiders"": [
                    {
                        ""id"": ""tacsim.raider.ahuna_skulks"",
                        ""label"": ""Skulk raiders"",
                        ""leader"": ""Varga Teodor"",
                        ""organization"": ""Skulk Syndicate"",
                        ""resolve_permille"": 400,
                        ""site"": ""ahuna_port"",
                        ""carrier"": { ""cell"": [28, -2], ""ramp"": [31, -2] },
                        ""units"": [{ ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Skulk One"" }],
                        ""director"": { ""presence_flights"": 3, ""ore_kg"": 1000 }
                    }
                ]
            }");
            Assert.AreEqual(ComponentDocShape.RaidersTable, TacSimContentStudioModel.DetectComponentDocShape(raidersDoc));

            var scenariosDoc = JsonNode.Parse(@"{
                ""format"": 1,
                ""ground"": ""tacsim.arena.proving_ground"",
                ""chassis"": { ""I"": ""tacsim.unit.line_tank"", ""II"": ""tacsim.unit.line_tank"", ""III"": ""tacsim.unit.heavy_mk1"" },
                ""scenarios"": [
                    { ""name"": ""duel"", ""mode"": ""skirmish"", ""red"": [[100, 97]], ""blue"": [[150, 97]] }
                ]
            }");
            Assert.AreEqual(ComponentDocShape.ProvingScenarios, TacSimContentStudioModel.DetectComponentDocShape(scenariosDoc));

            var picketDoc = JsonNode.Parse(@"{
                ""corvette"": { ""commander"": ""C"", ""hull_name"": ""Corvette"", ""doctrine"": ""kirkwood_picket"", ""doctrine_sha256"": ""00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e"", ""pos_m"": [-6000, 400, 0], ""vel_mmps"": [13800, 0, 0] },
                ""raider"": { ""commander"": ""R"", ""hull_name"": ""Raider"", ""doctrine"": ""belt_raider"", ""doctrine_sha256"": ""47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4"", ""pos_m"": [120000, 0, 0], ""vel_mmps"": [-20000, 0, 0] },
                ""interdictor"": { ""commander"": ""I"", ""hull_name"": ""Interdictor"", ""doctrine"": ""interdictor_patrol"", ""doctrine_sha256"": ""dce6882f4a92a7f69aab1cee83a314e9bcbb458a46e43d94eb0d87d052256eda"", ""pos_m"": [18000, 0, 0], ""vel_mmps"": [-20000, 0, 0] },
                ""drone"": { ""doctrine"": ""drone_mining"", ""doctrine_sha256"": ""f4dc7cde619e84175685b66d228a19c2c66001d114b6d94f70e8d026627eda04"" }
            }");
            Assert.AreEqual(ComponentDocShape.PicketCast, TacSimContentStudioModel.DetectComponentDocShape(picketDoc));

            var host = new GameObject("HostEnc");
            var view = new TacSimComponentStudioView(host.transform, null, (_, __) => { });

            view.Refresh(raidersDoc, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastRaidersReport);
            Assert.AreEqual(3, view.LastRaidersReport.Parties[0].RampChebyshevDist);
            Assert.IsTrue(view.LastRaidersReport.Parties[0].RampValid);

            view.Refresh(scenariosDoc, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastScenariosReport);
            Assert.AreEqual(500, view.LastScenariosReport.Scenarios[0].EngagementDistanceM);

            view.Refresh(picketDoc, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastPicketReport);
            Assert.AreEqual(0, view.LastPicketReport.Warnings.Count);
            Assert.Greater(view.LastPicketReport.ClosingSpeedMs, 30.0);
            Assert.Less(view.LastPicketReport.ClosestApproachKm, 1.0);
            Object.DestroyImmediate(host);
        }

        internal static JsonNode Shipped(params string[] under)
        {
            var path = new List<string> { "content" };
            path.AddRange(under);
            return TacSimContentWizardGoldenTests.Read(path.ToArray());
        }

        /// <summary><paramref name="doc"/> with a value put at a path of keys ("a.0.b").</summary>
        internal static JsonNode Put(JsonNode doc, string at, string json)
        {
            var next = doc.Clone();
            var node = next;
            string[] keys = at.Split('.');
            for (int i = 0; i < keys.Length - 1; i++)
                node = int.TryParse(keys[i], out int index) ? node[index] : node[keys[i]];
            string last = keys[keys.Length - 1];
            if (int.TryParse(last, out int row)) node.AsArray()[row] = JsonNode.Parse(json);
            else node[last] = JsonNode.Parse(json);
            return next;
        }

        internal static string Shown(GameObject host) =>
            string.Join("\n", System.Array.ConvertAll(host.GetComponentsInChildren<UnityEngine.UI.Text>(false), t => t.text));

        private static string Codes(StudioEncounterAuditReport rep) =>
            string.Join(" ", rep.Findings.ConvertAll(f => f.Code));

        [Test]
        public void EncounterHealButton_ShowsOnlyWhenThereIsAFaultAndNamesTheChanges()
        {
            JsonNode committed = null;
            var host = new GameObject("HostEncHeal");
            var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => committed = doc);
            view.SetVisible(true);
            int Buttons() => host.GetComponentsInChildren<UnityEngine.UI.Button>(false).Length;
            view.Refresh(Shipped("proving", "scenarios.json"), string.Empty, ContentStudioCatalog.Empty());
            int none = Buttons();
            var cases = new[]
            {
                (doc: Shipped("field", "raiders.json"), at: "raiders.1.carrier.heading_mdeg", bad: "-90000", stamps: 3),
                (doc: Shipped("proving", "scenarios.json"), at: "format", bad: "2", stamps: 0),
                (doc: Shipped("space", "picket_cast.json"), at: "drone.doctrine_sha256", bad: "\"F4DC7CDE619E84175685B66D228A19C2C66001D114B6D94F70E8D026627EDA04\"", stamps: 3),
            };
            foreach (var one in cases)
            {
                view.Refresh(one.doc, string.Empty, ContentStudioCatalog.Empty());
                Assert.That(Shown(host), Does.Not.Contain("Grade").And.Not.Contain("Heal would change"));
                Assert.AreEqual(none + one.stamps, Buttons(), one.at);

                view.Refresh(Put(one.doc, one.at, one.bad), string.Empty, ContentStudioCatalog.Empty());
                Assert.AreEqual(none + one.stamps + 1, Buttons(), one.at);
                string shown = Shown(host);
                string field = one.at.Substring(one.at.LastIndexOf('.') + 1);
                Assert.That(shown.Substring(shown.IndexOf("Heal would change: ")), Does.Contain(field));
                view.TriggerAction(1);
                TacSimContentWizardGoldenTests.AssertSame(one.doc, committed, one.at);
            }
            Object.DestroyImmediate(host);
        }

        // B-198: the server takes any schedule, so what is advice here is never rewritten.
        [Test]
        public void RaiderHeal_ChangesOnlyWhatTheServerRefuses()
        {
            var raiders = Shipped("field", "raiders.json");
            var cases = new[]
            {
                (at: "schema", bad: "4", code: "INVALID_RAIDER_SCHEMA", healed: "5"),
                (at: "raiders.1.id", bad: "\"tacsim.raider.ahuna_skulks\"", code: "DUPLICATE_RAIDER_ID", healed: "\"tacsim.raider.ahuna_skulks_2\""),
                (at: "raiders.1.organization", bad: "\"Skulk Syndicate\"", code: "DUPLICATE_RAIDER_ORGANIZATION", healed: "\"Skulk Syndicate 2\""),
                (at: "raiders.0.carrier.ramp", bad: "[40, -2]", code: "RAMP_OUT_OF_REACH", healed: "[31, -2]"),
                (at: "raiders.0.carrier.heading_mdeg", bad: "-90000", code: "INVALID_HEADING", healed: "270000"),
                (at: "raiders.0.units.1.heading_mdeg", bad: "360000", code: "INVALID_HEADING", healed: "0"),
                (at: "raiders.0.resolve_permille", bad: "1500", code: "INVALID_RESOLVE", healed: "1000"),
                (at: "raiders.0.units.0.resolve_permille", bad: "-5", code: "INVALID_RESOLVE", healed: "0"),
                (at: "raiders.0.director.threat", bad: "0", code: "INVALID_THREAT", healed: "1"),
                (at: "raiders.0.director.cooldown_ic_s", bad: "-1", code: "INVALID_COOLDOWN", healed: "0"),
                (at: "raiders.0.director.ore_kg", bad: "-1", code: "INVALID_DIRECTOR_THRESHOLD", healed: "0"),
            };
            foreach (var one in cases)
            {
                var broken = Put(raiders, one.at, one.bad);
                Assert.AreEqual(one.code, Codes(TacSimEncounterStudioModel.AuditRaiders(broken)), one.at);
                var res = TacSimEncounterStudioModel.HealEncounterSuite(broken, "raiders_table");
                Assert.AreEqual(1, res.TotalActions, one.at);
                Assert.AreEqual(1, res.BeforeReadiness.AutoFixableCount, one.at);
                TacSimContentWizardGoldenTests.AssertSame(Put(raiders, one.at, one.healed), res.Doc, one.at);
            }

            var kept = new[]
            {
                (at: "raiders.0.director.threat", value: "9", found: "THREAT_EXCEEDS_HULLS"),
                (at: "raiders.0.director.cooldown_ic_s", value: "0", found: ""),
                (at: "raiders.0.units", value: "[]", found: "INVALID_UNIT_COUNT THREAT_EXCEEDS_HULLS"),
                (at: "raiders.0.leader", value: "\" \"", found: "MISSING_RAIDER_NAME"),
                (at: "raiders.0.organization", value: "\"" + new string('o', 41) + "\"", found: "LONG_RAIDER_ORGANIZATION"),
            };
            foreach (var one in kept)
            {
                var doc = Put(raiders, one.at, one.value);
                Assert.AreEqual(one.found, Codes(TacSimEncounterStudioModel.AuditRaiders(doc)), one.at);
                Assert.AreSame(doc, TacSimEncounterStudioModel.HealEncounterSuite(doc, "raiders_table").Doc, one.at);
            }

            // A raider that only staff run has no director, and gets none.
            var staffRun = raiders.Clone();
            staffRun["raiders"][0].RemoveKey("director");
            Assert.AreEqual(string.Empty, Codes(TacSimEncounterStudioModel.AuditRaiders(staffRun)));
            Assert.AreSame(staffRun, TacSimEncounterStudioModel.HealEncounterSuite(staffRun, "raiders_table").Doc);
        }

        [Test]
        public void RaiderCurve_ComparesRaidersOnlyWithinOneSite()
        {
            string Found(JsonNode doc) =>
                string.Join(" ", TacSimEncounterStudioModel.AnalyzeRaiderCampaignCurve(doc).Findings.ConvertAll(f => f.Code));
            // The Reavers are at another site, so the stronger Skulks do not stand above or below them.
            var apart = Put(Shipped("field", "raiders.json"), "raiders.0.director.presence_flights", "1");
            var third = apart["raiders"][0]["units"][0].Clone();
            third["unit"] = JsonNode.FromString("tacsim.unit.heavy_mk1");
            third["name"] = JsonNode.FromString("Skulk Three");
            apart["raiders"][0]["units"].Add(third);
            Assert.AreEqual(string.Empty, Found(apart));
            Assert.AreEqual("INVERTED_THREAT_GATE", Found(Put(apart, "raiders.1.site", "\"ahuna_port\"")));
        }

        [Test]
        public void AddedAndDuplicatedRaiders_HaveAnOrganizationOfTheirOwn()
        {
            string Orgs(JsonNode doc) => string.Join("|", TacSimEncounterStudioModel.AnalyzeRaiders(doc).Parties.ConvertAll(p => p.Organization));
            var raiders = Shipped("field", "raiders.json");
            var twice = TacSimEncounterStudioModel.DuplicateRaiderParty(
                TacSimEncounterStudioModel.DuplicateRaiderParty(raiders, 0, out _, out _), 0, out _, out _);
            Assert.AreEqual("Skulk Syndicate|Skulk Syndicate 3|Skulk Syndicate 2|Reach Reavers", Orgs(twice));

            string accents = new string('\u00c9', 20);
            var longName = Put(raiders, "raiders.0.organization", $"\"{accents}\"");
            Assert.That(Orgs(TacSimEncounterStudioModel.DuplicateRaiderParty(longName, 0, out _, out _)), Does.StartWith($"{accents}|{accents.Substring(1)} 2|"));
        }

        // B-197: the runtime takes exactly duel, muster and hold.
        [Test]
        public void ProvingScenarios_AreTheThreeOfTheServerAndNoCellMoves()
        {
            var scenarios = Shipped("proving", "scenarios.json");
            foreach (string name in new[] { "melee", "duel", "" })
            {
                var other = Put(scenarios, "scenarios.1.name", $"\"{name}\"");
                Assert.AreEqual("INVALID_SCENARIO_SET", Codes(TacSimEncounterStudioModel.AuditProvingScenarios(other)));
                Assert.AreSame(other, TacSimEncounterStudioModel.HealEncounterSuite(other, "proving_scenarios").Doc);
            }
            var four = scenarios.Clone();
            four["scenarios"].Add(four["scenarios"][0].Clone());
            Assert.AreEqual("INVALID_SCENARIO_SET", Codes(TacSimEncounterStudioModel.AuditProvingScenarios(four)));
            var none = Put(scenarios, "scenarios", "[]");
            Assert.AreEqual("INVALID_SCENARIO_SET", Codes(TacSimEncounterStudioModel.AuditProvingScenarios(none)));
            Assert.AreSame(none, TacSimEncounterStudioModel.HealEncounterSuite(none, "proving_scenarios").Doc);

            var broken = Put(Put(Put(Put(scenarios, "format", "2"), "ground", "\"\""), "chassis", "{\"I\": \"tacsim.unit.line_tank\"}"), "scenarios.0.mode", "\"bogus\"");
            Assert.AreEqual(
                "INVALID_SCENARIOS_FORMAT MISSING_GROUND_ARENA MISSING_CHASSIS_TIER MISSING_CHASSIS_TIER INVALID_SCENARIO_MODE",
                Codes(TacSimEncounterStudioModel.AuditProvingScenarios(broken)));
            // Nothing says which mode "bogus" was.
            TacSimContentWizardGoldenTests.AssertSame(
                Put(scenarios, "scenarios.0.mode", "\"bogus\""), TacSimEncounterStudioModel.HealEncounterSuite(broken, "proving_scenarios").Doc, "healed fields");

            var shortSide = Put(scenarios, "scenarios.1.red", "[[100,97],[101,97]]");
            var healed = TacSimEncounterStudioModel.HealEncounterSuite(shortSide, "proving_scenarios");
            Assert.AreEqual(1, healed.TotalActions);
            TacSimContentWizardGoldenTests.AssertSame(
                Put(scenarios, "scenarios.1.red", "[[100,97],[101,97],[101,98],[101,99],[101,100],[101,101]]"), healed.Doc, "healed side");
            var stacked = Put(scenarios, "scenarios.0.blue.0", "[104,97]");
            Assert.AreEqual("DUPLICATE_SPAWN_CELL", Codes(TacSimEncounterStudioModel.AuditProvingScenarios(stacked)));
            Assert.AreSame(stacked, TacSimEncounterStudioModel.HealEncounterSuite(stacked, "proving_scenarios").Doc);
        }

        // B-196: a pin is checked against the text, and says so when there is no text.
        [Test]
        public void PicketPins_AreCheckedAgainstTheTextAndNoCourseIsRewritten()
        {
            var cast = Shipped("space", "picket_cast.json");
            string States(JsonNode doc, IReadOnlyDictionary<string, string> texts) =>
                string.Join(" ", TacSimEncounterStudioModel.AnalyzePicketCast(doc, texts).Actors.ConvertAll(a => a.DigestState));
            var sources = new Dictionary<string, string> { ["belt_raider"] = "fn think(v, c) { hold(); }\n" };
            Assert.AreEqual("unchecked unchecked unchecked", States(cast, null));
            Assert.AreEqual("unchecked stale unchecked", States(cast, sources));
            Assert.AreEqual("STALE_DOCTRINE_SHA256", Codes(TacSimEncounterStudioModel.AuditPicketCast(cast, null, sources)));
            var healed = TacSimEncounterStudioModel.HealEncounterSuite(cast, "picket_cast", null, sources);
            Assert.AreEqual(1, healed.TotalActions);
            Assert.AreEqual("unchecked match unchecked", States(healed.Doc, sources));
            // The digest is over the file that the pull request writes, whose last line ends.
            var typed = new Dictionary<string, string> { ["belt_raider"] = "fn think(v, c) { hold(); }" };
            Assert.AreEqual("unchecked match unchecked", States(healed.Doc, typed));
            Assert.AreEqual(0, TacSimEncounterStudioModel.HealEncounterSuite(healed.Doc, "picket_cast", null, typed).TotalActions);

            var capitals = Put(cast, "corvette.doctrine_sha256", $"\"{cast["corvette"].Str("doctrine_sha256").ToUpperInvariant()}\"");
            Assert.AreEqual("INVALID_DOCTRINE_SHA256", Codes(TacSimEncounterStudioModel.AuditPicketCast(capitals)));
            TacSimContentWizardGoldenTests.AssertSame(cast, TacSimEncounterStudioModel.HealEncounterSuite(capitals, "picket_cast").Doc, "capitals");
            var away = Put(cast, "interdictor.vel_mmps", "[90000, 0, 0]");
            Assert.AreEqual("DIVERGING_INTERCEPT_VECTOR", Codes(TacSimEncounterStudioModel.AuditPicketCast(away)));
            Assert.AreSame(away, TacSimEncounterStudioModel.HealEncounterSuite(away, "picket_cast").Doc);

            var host = new GameObject("HostPicketPins");
            var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => { });
            view.SetVisible(true);
            view.Refresh(cast, string.Empty, ContentStudioCatalog.Empty());
            Assert.That(Shown(host), Does.Contain("digest not checked").And.Not.Contain("digests passed"));
            Object.DestroyImmediate(host);
        }

        [Test]
        public void RaiderDefaults_MatchTheWebStudio()
        {
            // Missing carrier cell/ramp defaults match Web ([20,0] / [22,0]) and resolve_permille out-of-range warns in AnalyzeRaiders
            var defaultCellRaider = JsonNode.Parse(@"{
                ""schema"": 5,
                ""raiders"": [{
                    ""id"": ""default_cells"",
                    ""label"": ""Default"",
                    ""resolve_permille"": 1200,
                    ""carrier"": { ""unit"": ""tacsim.unit.dray"" },
                    ""units"": [{ ""unit"": ""tacsim.unit.line_tank"", ""name"": ""U1"" }],
                    ""director"": { ""presence_flights"": 1, ""ore_kg"": 100, ""cooldown_ic_s"": 3600, ""threat"": 1 }
                }]
            }");
            var rRep = TacSimEncounterStudioModel.AnalyzeRaiders(defaultCellRaider);
            Assert.AreEqual(2, rRep.Parties[0].RampChebyshevDist);
            Assert.IsTrue(rRep.Parties[0].RampValid);
            Assert.IsTrue(rRep.Parties[0].Warnings.Exists(w => w.Contains("Resolve permille")));
            var rAuditDef = TacSimEncounterStudioModel.AuditRaiders(defaultCellRaider);
            Assert.IsFalse(rAuditDef.Findings.Exists(f => f.Code == "RAMP_OUT_OF_REACH"));
        }

        [Test]
        public void EncounterLifecycle_DuplicateRemovePartiesScenariosAndSpawnsMatchWebParity()
        {
            var raidersDoc = JsonNode.Parse(@"{
                ""schema"": 5,
                ""raiders"": [{
                    ""id"": ""tacsim.raider.ahuna_skulks"",
                    ""label"": ""Skulk raiders"",
                    ""site"": ""ahuna_port"",
                    ""carrier"": { ""cell"": [28, -2], ""ramp"": [31, -2] },
                    ""units"": [{ ""unit"": ""tacsim.unit.line_tank"", ""name"": ""Skulk One"" }],
                    ""director"": { ""presence_flights"": 3, ""ore_kg"": 1000 }
                }]
            }");
            Assert.AreSame(raidersDoc, TacSimEncounterStudioModel.RemoveRaiderParty(raidersDoc, 0, out bool remSingleParty, out _));
            Assert.IsFalse(remSingleParty);

            JsonNode committed = null;
            var host = new GameObject("HostEncLife");
            var view = new TacSimComponentStudioView(host.transform, null, (doc, _) => committed = doc);

            view.Refresh(raidersDoc, string.Empty, ContentStudioCatalog.Empty());
            string newPartyId = view.TriggerDuplicateRaiderParty(0);
            Assert.AreEqual("tacsim.raider.ahuna_skulks_copy", newPartyId);
            Assert.AreEqual(2, committed["raiders"].Count);
            Assert.AreEqual("Skulk raiders (Copy)", committed["raiders"][1].Str("label"));

            var movedRamp = TacSimEncounterStudioModel.UpdateRaiderPartyCells(committed, 1, rampX: 30);
            Assert.AreEqual(30, movedRamp["raiders"][1]["carrier"]["ramp"][0].AsInt());

            view.Refresh(movedRamp, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsTrue(view.TriggerRemoveRaiderParty(1));
            Assert.AreEqual(1, committed["raiders"].Count);

            // Proving scenarios lifecycle + spawn cell CRUD + single-spawn guard
            var scDoc = JsonNode.Parse(@"{
                ""format"": 1,
                ""ground"": ""tacsim.arena.proving_ground"",
                ""chassis"": { ""I"": ""tacsim.unit.line_tank"", ""II"": ""tacsim.unit.line_tank"", ""III"": ""tacsim.unit.heavy_mk1"" },
                ""scenarios"": [{ ""name"": ""duel"", ""mode"": ""skirmish"", ""red"": [[100, 97], [102, 99]], ""blue"": [[150, 97]] }]
            }");
            Assert.AreSame(scDoc, TacSimEncounterStudioModel.MutateScenarioSpawn(scDoc, 0, "blue", false, removeIndex: 0));

            view.Refresh(scDoc, string.Empty, ContentStudioCatalog.Empty());
            view.TriggerMutateScenarioSpawn(0, "red", false, removeIndex: 1);
            Assert.AreEqual(1, committed["scenarios"][0]["red"].Count);

            var editedCell = TacSimEncounterStudioModel.UpdateScenarioSpawnCell(committed, 0, "red", 0, 108, 95);
            Assert.AreEqual(108, editedCell["scenarios"][0]["red"][0][0].AsInt());
            var held = TacSimEncounterStudioModel.UpdateProvingScenarioMode(editedCell, 0, "hold");
            Assert.AreEqual("hold", held["scenarios"][0].Str("mode"));
            Assert.AreSame(held, TacSimEncounterStudioModel.UpdateProvingScenarioMode(held, 0, "melee"));

            Object.DestroyImmediate(host);
        }

        [Test]
        public void AuditEncounterCatalogMatrix_ReportsEmptyAndDetectsShapes()
        {
            var empty = TacSimEncounterStudioModel.AuditEncounterCatalogMatrix(
                new[]
                {
                    new TacSimEncounterStudioModel.StudioEncounterCatalogPackInput
                    {
                        PackId = "other.json",
                        Doc = JsonNode.Parse(@"{""hello"":1}"),
                    },
                });
            Assert.AreEqual(0, empty.TotalPacks);
            Assert.AreEqual(0, empty.PortfolioScore);
            Assert.AreEqual("F", empty.Grade);
            Assert.AreEqual(1, empty.ErrorCount);
            Assert.AreEqual("EMPTY_ENCOUNTER_PORTFOLIO", empty.Findings[0].Code);
        }

        [Test]
        public void EncounterSuiteReadiness_ScoresProvingAndPicketPacksThroughView()
        {
            var host = new GameObject("HostEncSuite");
            var view = new TacSimComponentStudioView(host.transform, null, (_, __) => { });

            // Proving scenarios missing chassis and hold mode
            var brokenProving = JsonNode.Parse(@"{
                ""format"": 2,
                ""ground"": """",
                ""scenarios"": [{ ""name"": ""duel"", ""mode"": ""skirmish"", ""red"": [[100, 97]], ""blue"": [[100, 97]] }]
            }");
            view.Refresh(brokenProving, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastEncounterSuiteReadiness);
            Assert.AreEqual("proving_scenarios", view.LastEncounterSuiteReadiness.SuiteKind);
            Assert.IsFalse(view.LastEncounterSuiteReadiness.ReadyForRelease);
            Assert.Greater(view.LastEncounterSuiteReadiness.AutoFixableCount, 0);

            // Picket cast missing drone & diverging intercept
            var brokenPicket = JsonNode.Parse(@"{
                ""corvette"": { ""commander"": ""C"", ""hull_name"": ""Corvette"", ""unit"": ""tacsim.unit.corvette"", ""doctrine"": ""picket"", ""doctrine_sha256"": ""00dad81833f56d4b97759e0b9081e9487fb03221cbce1e74096488c6ece9d77e"", ""pos_m"": [0, 0, 0], ""vel_mmps"": [0, 20000, 0] },
                ""raider"": { ""commander"": ""R"", ""hull_name"": ""Raider"", ""unit"": ""tacsim.unit.raider_heavy"", ""doctrine"": ""raider"", ""doctrine_sha256"": ""47ca72c7efdaabd92c741850138258314966394fa9ee501309ce7140f05ccbe4"", ""pos_m"": [100000, 0, 0], ""vel_mmps"": [15000, 0, 0] }
            }");
            view.Refresh(brokenPicket, string.Empty, ContentStudioCatalog.Empty());
            Assert.AreEqual("picket_cast", view.LastEncounterSuiteReadiness.SuiteKind);
            Assert.IsFalse(view.LastEncounterSuiteReadiness.ReadyForRelease);
            Assert.IsNotNull(view.LastEncounterPortfolioMatrix);
            Assert.AreEqual(1, view.LastEncounterPortfolioMatrix.TotalPacks);
            Assert.AreEqual(0, view.LastEncounterPortfolioMatrix.ReadyPackCount);

            Object.DestroyImmediate(host);
        }
    }
}
