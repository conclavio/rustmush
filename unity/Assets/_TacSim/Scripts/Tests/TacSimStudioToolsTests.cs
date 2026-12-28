// The Tools panel of the Content Studio window (doc 53, CS.10b). These tests press the buttons that an author
// presses, over the shipped content, with a stand-in for the server.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStudioToolsTests
    {
        /// <summary>A field that no editor knows. It is put into each object of a document that a tool can open.</summary>
        private const string Unknown = "zz_note_of_the_author";

        // ---- A studio window with a server behind it ----

        internal sealed class Studio : IDisposable
        {
            private readonly GameObject _go = new GameObject("StudioTools");
            private readonly MushWsClient _ws = new MushWsClient();
            private uint _seq;
            public readonly TacSimContentStudioModal Modal;
            public readonly Dictionary<string, JsonNode> Docs = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            public readonly Dictionary<string, string> Paths = new Dictionary<string, string>(StringComparer.Ordinal);
            /// <summary>The repository's text of a pack whose live text is another one.</summary>
            public readonly Dictionary<string, JsonNode> Merged = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
            /// <summary>The requests that the server got and has no text for: checks and publishes.</summary>
            public readonly List<JsonNode> Asked = new List<JsonNode>();
            /// <summary>What the server says to them. It refuses nothing by default.</summary>
            public Func<JsonNode, string, string> Answer = (req, service) => @"{""status"":""error"",""code"":""x"",""message"":""not in this test""}";

            public Studio(Action<Studio> change = null)
            {
                // In the order of their names: two versions of a pack have one id, and the later file is the newer.
                foreach (string dir in new[] { "atlas", "cast", "crew", "quests", "units", "lane", "market", "weapons", "ammunition", "sensors", "cores", "plants", "industry", "hardware", "relays", "arenas", "tools", "field", "proving", "space", "sky" })
                    foreach (string file in Directory.GetFiles(Content(dir), "*.json").OrderBy(f => f, StringComparer.Ordinal))
                        if (Path.GetFileName(file) != "golden.json") Add($"{dir}/{Path.GetFileName(file)}", File.ReadAllText(file));
                Add("resolution.json", File.ReadAllText(Path.Combine(Content("."), "resolution.json")));
                // A quest names the traveler of this pack.
                Add("passengers/ceres.json", File.ReadAllText(Path.Combine(Content("passengers"), "ceres.json")));
                foreach (string file in Directory.GetFiles(Content("../../mush-pixel/looks"), "*.json"))
                    Add("crates/mush-pixel/looks/" + Path.GetFileName(file), File.ReadAllText(file));
                change?.Invoke(this);

                Modal = _go.AddComponent<TacSimContentStudioModal>();
                Modal.BuildStudioUi();
                Modal.BindClient(_ws);
                Modal.SetStudioOpen(true);
                Serve();
            }

            private static string Content(string dir) =>
                Path.Combine(Path.GetDirectoryName(TacSimDeadControlTests.RepoPath("crates/tacsim/content/resolution.json")), dir);

            public string Add(string path, string text)
            {
                var doc = JsonNode.Parse(text);
                string id = doc["manifest"].IsObject ? doc["manifest"].Str("id", path) : path;
                Plant(doc);
                Docs[id] = doc;
                Paths[id] = path;
                return id;
            }

            public string IdOf(string path) => Paths.First(kv => kv.Value == path).Key;
            public JsonNode DocOf(string path) => Docs[IdOf(path)];

            // Maps from a name to a word or a number hold no field of their own.
            private static readonly HashSet<string> Maps = new HashSet<string>(StringComparer.Ordinal)
                { "measures", "limits", "weapons", "palette", "rooms", "details", "muzzles", "tariffs", "prices" };

            private static void Plant(JsonNode node, string key = "")
            {
                if (node.IsArray)
                {
                    foreach (var item in node.AsArray()) Plant(item);
                    return;
                }
                if (!node.IsObject || Maps.Contains(key)) return;
                bool named = false;
                foreach (var kv in node.AsObject())
                {
                    named |= !kv.Value.IsObject && !kv.Value.IsArray;
                    Plant(kv.Value, kv.Key);
                }
                if (named) node[Unknown] = JsonNode.FromString("kept");
            }

            private JsonNode Catalog()
            {
                string none = "[]";
                var cat = JsonNode.Parse($@"{{""ports"":{none},""stations"":{none},""npcs"":{none},""lore_pools"":{none},""goods"":{none},""packs"":{none},""units"":{none},""looks"":{none},
                    ""models"":[{{""id"":""mc.st.tank_lvl2"",""asset_pack"":""a"",""bytes"":10,""size_cm"":[640,240]}},{{""id"":""mc.st.unused"",""asset_pack"":""a"",""bytes"":10,""size_cm"":[100,100]}}],
                    ""interfaces"":[""hire"",""passenger"",""quest"",""help"",""coop""],""command_refs"":[""+market"",""+crew"",""+quest""]}}");
                foreach (var kv in Docs)
                {
                    string path = Paths[kv.Key];
                    var doc = kv.Value;
                    string dir = path.Split('/')[0];
                    string family = dir == "atlas" ? (kv.Key.StartsWith("neighborhood.") ? "station" : "corridor") : dir == "cast" || dir == "crew" ? "npc" : dir == "quests" ? "quest" : dir == "units" ? "unit"
                        : dir == "crates" ? "look" : dir == "lane" || dir == "sky" || kv.Key.StartsWith("tacsim.relay.") ? "corridor" : "component";
                    var pack = JsonNode.NewObject();
                    pack["id"] = JsonNode.FromString(kv.Key);
                    pack["repo_path"] = JsonNode.FromString(path);
                    pack["family"] = JsonNode.FromString(family);
                    pack["version"] = JsonNode.FromLong(doc["manifest"].IsObject ? doc["manifest"].Long("version", 1) : 1);
                    if (dir == "cast" || dir == "units") pack["latched_version"] = JsonNode.Null;
                    cat["packs"].Add(pack);
                    if (family == "look")
                    {
                        var look = doc.Clone();
                        look["id"] = JsonNode.FromString(kv.Key);
                        look["repo_path"] = JsonNode.FromString(path);
                        cat["looks"].Add(look);
                    }
                    if (path == "market/goods.json")
                        foreach (var good in doc["goods"].AsArray()) cat["goods"].Add(good.Clone());
                    if (family == "station") cat["stations"].Add(StationRow(kv.Key, path, doc));
                    if (!doc["entries"].IsObject) continue;
                    foreach (var entry in doc["entries"].AsObject())
                    {
                        var def = entry.Value["def"];
                        string kind = entry.Value.Str("kind");
                        if (kind == "unit") cat["units"].Add(UnitRow(kv.Key, path, entry.Key, def));
                        if (kind == "npc")
                            cat["npcs"].Add(Row(("pack_id", kv.Key), ("entry_id", entry.Key), ("name", def.Str("name")), ("room_pack", def.Str("room_pack")), ("room", def.Str("room")), ("tier", def.Str("tier", "minor"))));
                        if (kind == "port")
                        {
                            var port = Row(("id", entry.Key), ("venue", def.Str("venue")), ("location", def.Str("location")), ("area", def.Str("area")));
                            port["rooms"] = def["rooms"].IsObject ? def["rooms"].Clone() : JsonNode.NewObject();
                            cat["ports"].Add(port);
                        }
                    }
                }
                return cat;
            }

            private static JsonNode Row(params (string key, string value)[] fields)
            {
                var row = JsonNode.NewObject();
                foreach (var (key, value) in fields) row[key] = JsonNode.FromString(value ?? string.Empty);
                return row;
            }

            private static JsonNode StationRow(string id, string path, JsonNode doc)
            {
                var row = Row(("pack_id", id), ("name", id), ("repo_path", path));
                row["rooms"] = JsonNode.NewArray();
                foreach (var room in TacSimStationLayoutModel.ParseBlueprint(doc).Rooms) row["rooms"].Add(Row(("id", room.Id), ("name", room.Name)));
                return row;
            }

            private static JsonNode UnitRow(string packId, string path, string unitId, JsonNode def)
            {
                var unit = TacSimUnitDesignerModel.UnitCatalogRow(packId, path, unitId, def);
                var row = Row(("pack_id", packId), ("repo_path", path), ("unit_id", unitId), ("label", unit.Label), ("class", unit.UnitClass));
                row["is_ship"] = JsonNode.FromBool(unit.IsShip);
                row["total_armor"] = JsonNode.FromLong(unit.TotalArmor);
                row["total_internals"] = JsonNode.FromLong(unit.TotalInternals);
                row["section_count"] = JsonNode.FromLong(unit.SectionCount);
                row["sections"] = JsonNode.NewArray();
                foreach (string s in unit.Sections) row["sections"].Add(JsonNode.FromString(s));
                row["weapon_slots"] = JsonNode.NewArray();
                foreach (string s in unit.WeaponSlots) row["weapon_slots"].Add(JsonNode.FromString(s));
                return row;
            }

            /// <summary>Answer all that the window has asked, until it asks no more.</summary>
            public void Serve()
            {
                while (_ws.TryDequeueOutbound(out string wire))
                {
                    var invoke = JsonNode.Parse(wire)["d"];
                    string service = invoke["request"].Str("service");
                    var req = invoke["request"]["request"];
                    JsonNode result;
                    if (req.Str("op") == "catalog")
                    {
                        result = Row(("status", "catalog"));
                        result["catalog"] = Catalog();
                    }
                    else if (req.Str("op") == "read")
                    {
                        string id = req.Str("id").Replace("repository/", string.Empty);
                        result = Docs.TryGetValue(id, out var doc) ? Row(("status", "document"), ("id", req.Str("id")), ("repo_path", Paths[id])) : Row(("status", "error"), ("code", "not_found"), ("message", "no such pack"));
                        if (doc != null) result["content"] = (req.Str("id") != id && Merged.TryGetValue(id, out var merged) ? merged : doc).Clone();
                    }
                    else
                    {
                        Asked.Add(req.Clone());
                        result = JsonNode.Parse(Answer(req, service));
                    }
                    var data = JsonNode.NewObject();
                    data["id"] = JsonNode.FromULong(invoke.ULong("id"));
                    data["result"] = Row(("service", service));
                    data["result"]["result"] = result;
                    _ws.InjectSyntheticEnvelope(new MushEnvelope { Seq = ++_seq, EventType = "invoke_result", Data = data });
                    _ws.PumpMainThread();
                }
            }

            // ---- What an author does ----

            public void Open(string path, string entry = null)
            {
                Modal.OpenPackInEditor(IdOf(path));
                Serve();
                Assert.AreEqual(IdOf(path), Modal.SelectedDocumentId, path);
                if (entry != null) Modal.SelectEntry(entry);
                if (!Named("ToolsPanel").activeInHierarchy) Press("Tools");
            }

            public void OpenWorkspace()
            {
                Modal.SelectTab(ContentStudioTab.Workspace);
                Serve();
                if (!Named("ToolsPanel").activeInHierarchy) Press("Tools");
            }

            public GameObject Named(string name)
            {
                foreach (var t in _go.GetComponentsInChildren<Transform>(true))
                    if (t.gameObject.name == name) return t.gameObject;
                Assert.Fail("No object is called " + name);
                return null;
            }

            public void Press(string label, string within = null)
            {
                var root = within != null ? Named(within) : _go;
                foreach (var button in root.GetComponentsInChildren<Button>(true))
                {
                    if (!button.gameObject.activeInHierarchy || button.GetComponentInChildren<Text>(true)?.text != label) continue;
                    Assert.IsTrue(button.interactable, label + " is disabled");
                    button.onClick.Invoke();
                    return;
                }
                Assert.Fail("No button on screen says " + label);
            }

            private InputField Input(string name) => Named(name).GetComponent<InputField>();
            public string Result => Input("ToolResult").text;

            /// <summary>Pick a tool from the list, fill its boxes from the first on, and press Run.</summary>
            public string Run(string tool, params string[] boxes)
            {
                Pick(tool);
                for (int i = 0; i < boxes.Length; i++)
                    if (boxes[i] != null) Input("ToolInput" + (i + 1)).text = boxes[i];
                return RunAgain();
            }

            public string RunAgain()
            {
                Press("Run", "ToolForm");
                Serve();
                return Result;
            }

            /// <summary>Run a tool that lists its changes first, and confirm them.</summary>
            public string RunTwice(string tool, params string[] boxes)
            {
                string listed = Run(tool, boxes);
                Assert.That(listed, Does.StartWith("This would change:"), tool);
                Assert.That(RunAgain(), Does.Not.StartWith("This would change:"), tool);
                return listed;
            }

            public void Pick(string tool)
            {
                Input("ToolListFilter").text = tool;
                Press(tool, "ToolList");
            }

            public void PressNext(int box) => Named("ToolInput" + (box + 1)).transform.parent.GetComponentsInChildren<Button>(true)
                .Where(b => b.gameObject.activeSelf && b.GetComponentInChildren<Text>(true).text == "Next").ElementAt(
                    Modal.Tools.First(t => t.Label == Named("ToolForm").GetComponentsInChildren<Text>(true)[0].text).Fields.Take(box).Count(f => f.Choices != null)).onClick.Invoke();

            public JsonNode Staged(string path) => Modal.Workspace.Get(IdOf(path))?.CurrentDoc;

            public void Dispose()
            {
                _ws.Dispose();
                UnityEngine.Object.DestroyImmediate(_go);
            }
        }

        // ---- Every tool ----

        private static readonly (string Path, string Kind)[] Places =
        {
            ("atlas/neighborhood.ceres_freeport.json", null), ("cast/ceres_freeport.json", null), ("quests/first_steps.json", null),
            ("units/line_tank.json", null), ("units/corvette.json", null), ("crates/mush-pixel/looks/tracked_tank.json", null),
            ("market/goods.json", null), ("market/workshop_tariff.json", null), ("industry/cab_templates.json", null), ("tools/drill_core_mk1.json", null),
            ("field/raiders.json", null), ("proving/scenarios.json", null), ("space/picket_cast.json", null), ("relays/service-v1.json", null),
            ("weapons/cannon_105.json", "weapon"), ("space/fits.json", "space_fit"), ("sensors/ecm_mk1.json", "sensor"), ("industry/recipes-v2.json", "recipe"),
            ("hardware/governed_hardware.json", "hardware_catalogue"), ("hardware/governed_hardware.json", "hardware_recipe"), ("resolution.json", "resolution"), ("arenas/proving_ground.json", "arena"),
            ("lane/ceres_phobos.json", "port"), ("relays/luna_ceres.json", null), ("sky/outer_bodies.json", null), ("atlas/region.ceres_freeport.json", "region"),
            (Sprites, null), (Script, null),
        };

        private const string Sprites = "crates/mush-pixel/looks/wrecker.json";
        private const string Script = "minds/my_picket.rhai";

        // No shipped look has a sprite sheet, and the shipped scripts are read only here.
        private static void AddASheetAndAScript(Studio s)
        {
            string id = s.IdOf(Sprites);
            var look = TacSimSpriteSheetModel.ApplyToDoc(s.Docs[id], TacSimSpriteSheetModel.BuildStarterSheet());
            look["sprites"][Unknown] = JsonNode.FromString("kept");
            look["sprites"]["facings"]["front"][Unknown] = JsonNode.FromString("kept");
            s.Docs[id] = look;
            s.Add(Script, @"{""kind"":""mind_script"",""repo_path"":""minds/my_picket.rhai"",""source"":""fn think(v, c) {\n    help(v);\n}\n\nfn help(v) {\n    v\n}\n\nfn idle(v) {\n    v\n}\n""}");
        }

        // A tool that takes something out, or puts another thing in its place, takes its unknown fields along.
        // Balance Fairness gives the blue team the spawns of the red one.
        private static bool TakesOut(string tool) => tool.StartsWith("Remove ") ||
            new[] { "Loadout Preset", "Role Preset", "Fit Preset", "Arena Preset", "Stamp Doll", "Fit Doll to Units", "Balance Fairness" }.Contains(tool);

        private static int Kept(JsonNode doc) => Regex.Matches(doc.ToJson(), Unknown).Count;

        private static string EntryOf(Studio s, string path, string kind) =>
            kind == null ? null : kind == "last" ? s.DocOf(path)["entries"].AsObject().Keys.Last() : s.DocOf(path)["entries"].AsObject().First(e => e.Value.Str("kind") == kind).Key;

        /// <summary>
        /// Open each kind of shipped file and run every tool with the boxes as they come up. None may fail, stay
        /// silent or drop a field that it does not know, and Undo takes each edit back.
        /// </summary>
        [Test]
        public void EveryTool_RunsOnTheShippedContent_AndKeepsWhatItDoesNotKnow()
        {
            using (var s = new Studio(AddASheetAndAScript))
            {
                var worked = new HashSet<string>();
                var idle = new HashSet<string>();
                foreach (var (path, kind) in Places)
                {
                    string entry = EntryOf(s, path, kind);
                    s.Open(path, entry);
                    foreach (string tool in s.Modal.Tools.Select(t => t.Label).ToList())
                    {
                        s.Open(path, entry);
                        string before = s.Modal.ActiveDocument.ToJson();
                        s.Pick(tool);
                        var fields = s.Modal.Tools.First(t => t.Label == tool).Fields;
                        string told = s.Run(tool, fields.Select(f => f.Start().Length > 0 || f.Optional ? null : "Q").ToArray());
                        if (told.EndsWith("Press Run again.")) told = s.RunAgain();
                        if (told.StartsWith("This would change:")) told = s.RunAgain();
                        Assert.That(told, Is.Not.Null.And.Not.StartsWith("This would change:"), $"{path}: {tool}");
                        bool edited = s.Modal.Workspace.Count > 0;
                        if (edited || (told.Length > 0 && !told.StartsWith("This changes nothing"))) worked.Add(tool);
                        else idle.Add(tool);

                        var now = s.Staged(path);
                        if (now != null)
                        {
                            if (!TakesOut(tool)) Assert.GreaterOrEqual(Kept(now), Kept(JsonNode.Parse(before)), $"{path}: {tool} dropped a field");
                            // A shop comes with other files and opens its station, so it is a new start.
                            if (s.Modal.SelectedDocumentId != s.IdOf(path)) { s.Modal.ClearWorkspace(); continue; }
                            s.Press("Undo");
                            Assert.AreEqual(before, s.Modal.ActiveDocument.ToJson(), $"{path}: Undo after {tool}");
                        }
                        s.Modal.ClearWorkspace();
                    }
                }
                idle.ExceptWith(worked);
                CollectionAssert.IsSubsetOf(idle, Cases().Select(c => (string)c.Arguments[2]).ToList(), "Each tool that has nothing to do on shipped content needs a case below.");
            }
        }

        // These buttons of the views take a thing out, or put a stock one in its place.
        private static readonly string[] ViewsTakeOut = { "Delete", "Remove", "Top Template", "Upright", "Concord Std", "Wartime Surge", "Frontier Ration", "Mirror R->B", "Crossroads", "Twin Ridge", "Visual Mk1", "Thermal Mk1", "Filter Mk1" };

        /// <summary>The same for each button of the view and of the form beside it.</summary>
        [Test]
        public void EveryButtonOfAView_KeepsWhatItDoesNotKnow()
        {
            using (var s = new Studio(AddASheetAndAScript))
            {
                foreach (var (path, kind) in Places)
                    foreach (bool form in new[] { false, true })
                    {
                        string entry = EntryOf(s, path, kind);
                        List<Button> Buttons()
                        {
                            s.Modal.SetCorridorVisualsVisible(true);
                            s.Modal.SetQuestNpcGraphVisible(true);
                            s.Open(path, entry);
                            s.Press("Close Tools");
                            if (form) s.Modal.SetCorridorVisualsVisible(false);
                            if (form) s.Modal.SetQuestNpcGraphVisible(false);
                            // The doll has a button for each cell, which has no words.
                            return s.Named("RightPane").GetComponentsInChildren<Button>(true).Where(b => b.gameObject.activeInHierarchy && b.GetComponentInChildren<Text>(true)?.text.Length > 1).ToList();
                        }
                        int count = Buttons().Count;
                        for (int i = 0; i < count; i++)
                        {
                            // What an earlier press chose, such as a deck, can leave fewer.
                            var buttons = Buttons();
                            if (i >= buttons.Count) break;
                            var button = buttons[i];
                            string label = button.GetComponentInChildren<Text>(true).text;
                            int before = Kept(s.Modal.ActiveDocument);
                            // A repair lists its changes at the first press.
                            for (int press = 0; press < 2 && s.Modal.Workspace.Count == 0; press++) if (button.gameObject.activeInHierarchy) button.onClick.Invoke();
                            s.Serve();
                            if (s.Staged(path) != null && !ViewsTakeOut.Contains(label)) Assert.GreaterOrEqual(Kept(s.Staged(path)), before, $"{path}: {label} dropped a field");
                            s.Modal.ClearWorkspace();
                        }
                    }
            }
        }

        private static JsonNode Def(JsonNode doc, string kind) => doc["entries"].AsObject().Values.First(e => e.Str("kind") == kind)["def"];

        private static TestCaseData Case(string path, string kind, string tool, Action<JsonNode> fault, params string[] boxes) =>
            new TestCaseData(path, kind, tool, fault, boxes).SetName("ATool_ChangesTheFile: " + tool);

        /// <summary>The tools that need something to mend, or other boxes than those that come up.</summary>
        private static IEnumerable<TestCaseData> Cases()
        {
            const string station = "atlas/neighborhood.ceres_freeport.json", cast = "cast/ceres_freeport.json", quests = "quests/first_steps.json", tank = "units/line_tank.json", ship = "units/corvette.json";
            const string look = "crates/mush-pixel/looks/tracked_tank.json", arena = "arenas/proving_ground.json", relay = "relays/service-v1.json", hulls = "industry/hulls-v2.json", cabs = "industry/cab_templates.json";
            JsonNode N(long v) => JsonNode.FromLong(v);
            JsonNode S(string v) => JsonNode.FromString(v);
            JsonNode Unit(JsonNode d) => Def(d, "unit");
            void LongText(JsonNode d) => Def(d, "room")["short_desc"] = S(new string('a', 300));
            // Two rooms with a way that leads out of the first only.
            void OneWay(JsonNode d)
            {
                foreach (var e in d["entries"].AsObject().Values)
                    if (e.Str("kind") == "exit" && e["def"]["names"].Count == 2) { e["def"]["names"] = JsonNode.Parse(@"[""out"", null]"); return; }
            }

            yield return Case(station, null, "Connect Rooms", null, "room.c14_dockmaster", "room.c03_arrivals");
            yield return Case(station, null, "Repair Station", LongText);
            yield return Case(station, null, "Cut Long Texts", LongText);
            yield return Case(station, null, "Add Missing Way Back", OneWay);
            yield return Case(station, null, "Repair Walkability", OneWay);
            yield return Case(station, null, "Repair Floor Plan", d => Def(d, "room")["footprint"]["rect"][1].AsArray()[0] = JsonNode.Parse("31.7"));
            yield return Case(station, null, "Repair Port Roles", d => { foreach (var e in d["entries"].AsObject().Values) if (e.Str("kind") == "room") e["def"].RemoveKey("markers"); });
            yield return Case(station, null, "Repair Port Access", d => { foreach (var e in d["entries"].AsObject().Values) if (e.Str("kind") == "room") e["def"].RemoveKey("markers"); });
            yield return Case(cast, null, "Sync Commands", d => { Def(d, "npc")["profile"]["interfaces"] = JsonNode.Parse(@"[""quest""]"); Def(d, "npc")["profile"].RemoveKey("command_refs"); });
            yield return Case(cast, null, "Sync Commands of All", d => { Def(d, "npc")["profile"]["interfaces"] = JsonNode.Parse(@"[""quest""]"); Def(d, "npc")["profile"].RemoveKey("command_refs"); });
            yield return Case(quests, "last", "Move Checkpoint", null, "2", "up");
            yield return Case(quests, null, "Qualify Prerequisites", d => Def(d, "quest")["prerequisite"] = JsonNode.Parse(@"{""completed"":{""quest"":""quest.dov_fittings""}}"));
            yield return Case(quests, null, "Repair Quests", d => Def(d, "quest")["turn_in_destination"] = S("ceres"));
            yield return Case(quests, null, "Auto-Wire Rooms", d => { foreach (var e in d["entries"].AsObject().Values) if (e.Str("kind") == "quest") e["def"]["checkpoints"][0]["room_entry"] = S("room.gone"); });
            yield return Case(tank, null, "Mirror Armor", d => Unit(d)["sections"][0]["facets"][1]["armor"] = N(7));
            yield return Case(tank, null, "Sync Requires", d => d["manifest"]["requires"] = JsonNode.NewArray());
            yield return Case(tank, null, "Repair Hit Tables", d => Unit(d)["facets"] = JsonNode.Parse(@"[{""band"":""front"",""sections"":[{""section"":""hull"",""weight"":50}]},{""band"":""front"",""sections"":[{""section"":""turret"",""weight"":50}]}]"));
            yield return Case(tank, null, "Tune for Matchup", d => { foreach (var sec in Unit(d)["sections"].AsArray()) foreach (var facet in sec["facets"].AsArray()) facet["armor"] = N(1); });
            yield return Case(ship, null, "Connect Compartments", null, "airlock", "bridge");
            yield return Case(ship, null, "Sync Berths", d => Unit(d)["interior"]["berths_slot"]["maximum_items"] = N(9));
            yield return Case(ship, null, "Repair Interior", d => Unit(d)["interior"]["berths_slot"]["maximum_items"] = N(9));
            yield return Case(ship, null, "Repair Interior and Berths", d => Unit(d)["interior"]["berths_slot"]["maximum_items"] = N(9));
            yield return Case(ship, null, "Repair Logistics", d => Unit(d)["logistics"]["occupant_allowance_kg"] = N(5000));
            yield return Case(ship, null, "Repair Flight", d => Unit(d)["logistics"]["occupant_allowance_kg"] = N(5000));
            yield return Case(ship, null, "Size Tank and Provisions", d => Unit(d)["logistics"]["stowage"]["provisions"]["limits"]["si.mass_kg"] = N(1), "inner_corridor");
            yield return Case(look, null, "Add Glyph", null, "Q", "hull");
            yield return Case(look, null, "Mirror Doll", d => { var rows = d["doll"]["rows"]; rows.AsArray()[0] = S("F" + rows[0].AsString().Substring(1)); });
            yield return Case(look, null, "Center Frames", d => { var rows = d["doll"]["rows"].AsArray(); string blank = new string('.', rows[0].AsString().Length); for (int i = 0; i < rows.Count; i++) rows[i] = S(i == 0 ? "FF" + blank.Substring(2) : blank); });
            yield return Case(Sprites, null, "Repair Sprites", d => d["sprites"]["facings"]["front"]["still"].AsArray()[0] = S("FFF"));
            yield return Case(Sprites, null, "Sync Muzzles", d => { d["units"] = JsonNode.Parse(@"[""tacsim.unit.line_tank""]"); d["sprites"]["facings"]["front"].RemoveKey("muzzles"); });
            JsonNode Front(JsonNode d) => d["sprites"]["facings"]["front"];
            yield return Case(Sprites, null, "Mirror Facing", null, "right");
            yield return Case(Sprites, null, "Paint Livery", null, "faction_parade");
            yield return Case(Sprites, null, "Remove Muzzle", null, "front", "cannon");
            yield return Case(Sprites, null, "Remove Moving Frame", d => Front(d)["moving"].Add(Front(d)["moving"][0].Clone()), "front", "3");
            yield return Case(Sprites, null, "Animate Facings", d => { var moving = Front(d)["moving"].AsArray(); for (int i = 0; i < moving.Count; i++) moving[i] = Front(d)["still"].Clone(); });
            yield return Case(Sprites, null, "Boost Contrast", d => d["sprites"]["palette"] = JsonNode.Parse(@"{""d"":""steel"",""t"":""steel"",""l"":""steel"",""k"":""steel"",""s"":""steel"",""m"":""steel"",""h"":""steel"",""p"":""steel"",""r"":""steel"",""u"":""steel"",""g"":""steel""}"));
            yield return Case(Script, null, "Repair Script", d => d["source"] = S("fn help(v) {\n    v\n}\n"));
            yield return Case(relay, null, "Add Government", null, "vesta_port", "Free Port", "relay_concession");
            yield return Case(relay, null, "Remove Government", null, "1");
            yield return Case(arena, "arena", "Add Hold", d => Def(d, "arena")["modes"] = JsonNode.NewArray());
            yield return Case(arena, "arena", "Remove Hold", d => Def(d, "arena")["modes"].Add(JsonNode.Parse(@"{""mode"":""skirmish""}")), "1");
            yield return Case(arena, "arena", "Remove Spawn", null, "red_1");
            yield return Case(arena, "arena", "Road between Points", null, "ew_008", "ew_176");
            yield return Case(arena, "arena", "Balance Fairness", d => Def(d, "arena")["tanks"].AsArray().RemoveAll(t => t.Str("id") == "blue_1"));
            yield return Case("proving/scenarios.json", null, "Scenario Mode", d => d["scenarios"][0]["mode"] = S("hold"), "1", "skirmish");
            yield return Case("market/workshop_tariff.json", null, "Clamp to Bay Ceiling", d => d["tariff"]["labor_cost_replace_component"] = N(900000));
            yield return Case(cabs, null, "Repair Templates", d => { var t = d["templates"].AsObject().Values.ToList(); t[1]["applies"].Add(t[0]["applies"][0].Clone()); });
            yield return Case(cabs, null, "Assign Uncovered Units", d => { foreach (var t in d["templates"].AsObject().Values) t["applies"].AsArray().RemoveAll(u => u.AsString() == "tacsim.unit.line_tank"); });
            yield return Case("space/fits.json", "space_fit", "Balance Turning", d => Def(d, "space_fit")["rcs"]["damp_roll_mdeg_s_per_frame"] = N(1));
            yield return Case("sensors/ecm_mk1.json", "sensor", "Repair Sensor", d => Def(d, "sensor")["max_range_cells"] = N(9999));
            yield return Case("sensors/ecm_mk1.json", "sensor", "Repair Sensors", d => Def(d, "sensor")["max_range_cells"] = N(9999));
            yield return Case(hulls, "recipe", "Repair Hull Recipes", d => Def(d, "recipe")["work_units"] = N(0));
            yield return Case("ammunition/he_105.json", "ammunition", "Repair Pack", d => Def(d, "ammunition")["damage"] = N(0));
            yield return Case("relays/luna_ceres.json", null, "Sync Relay Coverage", d => d["entries"]["network"]["def"]["nodes"]["ceres"]["coverage"].AsArray().RemoveAt(0));
            yield return Case("sky/outer_bodies.json", null, "Repair Bodies", d => Def(d, "body")["radius_km"] = N(-5));
        }

        [TestCaseSource(nameof(Cases))]
        public void ATool_ChangesTheFile(string path, string kind, string tool, Action<JsonNode> fault, string[] boxes)
        {
            using (var s = new Studio(st => { AddASheetAndAScript(st); fault?.Invoke(st.DocOf(path)); }))
            {
                s.Open(path, EntryOf(s, path, kind));
                string told = s.Run(tool, boxes);
                if (told.StartsWith("This would change:"))
                {
                    Assert.AreEqual(0, s.Modal.Workspace.Count, "The first press only lists.");
                    told = s.RunAgain();
                }
                Assert.IsNotNull(s.Staged(path), told);
                if (!TakesOut(tool)) Assert.GreaterOrEqual(Kept(s.Staged(path)), Kept(s.DocOf(path)));
            }
        }

        [Test]
        public void APreset_KeepsTheFieldsThatItDoesNotKnow()
        {
            using (var s = new Studio())
            {
                s.Open("space/fits.json", EntryOf(s, "space/fits.json", "space_fit"));
                s.Run("Fit Preset", "raider_heavy");
                var fit = Def(s.Staged("space/fits.json"), "space_fit");
                Assert.AreEqual(("Belt raider", "kept", "kept"), (fit.Str("label"), fit.Str(Unknown), fit["rcs"].Str(Unknown)));

                s.Open("sensors/ecm_mk1.json", EntryOf(s, "sensors/ecm_mk1.json", "sensor"));
                s.Press("Close Tools");
                s.Press("Thermal Mk1");
                var sensor = Def(s.Staged("sensors/ecm_mk1.json"), "sensor");
                Assert.AreEqual(("Mk1 thermal sight", "kept"), (sensor.Str("label"), sensor.Str(Unknown)));
                Assert.IsTrue(sensor["jamming"].IsNull, "What the preset turns off is off.");
            }
        }

        // ---- The staged files ----

        private const string Cannon = "weapons/cannon_105.json", Shells = "ammunition/he_105.json", Goods = "market/goods.json";

        /// <summary>Open a file and change it, so that the workspace holds an edit.</summary>
        private static void Edit(Studio s, string path, Action<JsonNode> edit)
        {
            s.Open(path);
            var next = s.Modal.ActiveDocument.Clone();
            edit(next);
            s.Modal.ApplyDocumentEdit(next);
        }

        [Test]
        public void EveryWorkspaceTool_AnswersAboutTheStagedFiles()
        {
            using (var s = new Studio())
            {
                Edit(s, Cannon, d => Def(d, "weapon")["cycle_ms"] = JsonNode.FromLong(16000));
                Edit(s, Goods, d => d["goods"][0]["reference_major"] = JsonNode.FromLong(21));
                s.OpenWorkspace();
                string snapshot = s.Modal.ExportWorkspaceSnapshot();
                foreach (string tool in s.Modal.Tools.Select(t => t.Label).ToList())
                {
                    s.Modal.RestoreWorkspaceSnapshot(snapshot);
                    s.OpenWorkspace();
                    GUIUtility.systemCopyBuffer = snapshot;
                    s.Pick(tool);
                    var fields = s.Modal.Tools.First(t => t.Label == tool).Fields;
                    string told = s.Run(tool, fields.Select(f => f.Start().Length > 0 || f.Optional ? null : "market").ToArray());
                    if (told.StartsWith("This would change:")) told = s.RunAgain();
                    Assert.That(told, Is.Not.Null.And.Not.StartsWith("This would change:"), tool);
                    if (!s.Named("ToolsPanel").activeInHierarchy) continue;
                    Assert.That(told, Is.Not.Empty, tool);
                }
            }
        }

        [Test]
        public void HealAll_ListsItsChanges_AndOneUndoTakesThemBack()
        {
            using (var s = new Studio())
            {
                Edit(s, Shells, d => Def(d, "ammunition")["damage"] = JsonNode.FromLong(0));
                Edit(s, "sensors/ecm_mk1.json", d => Def(d, "sensor")["max_range_cells"] = JsonNode.FromLong(9999));
                s.OpenWorkspace();
                string listed = s.RunTwice("Heal All");
                Assert.That(listed, Does.Contain(Shells).And.Contain("sensors/ecm_mk1.json"));
                Assert.AreEqual(20, Def(s.Staged(Shells), "ammunition").Int("damage"));
                Assert.AreEqual(1024, Def(s.Staged("sensors/ecm_mk1.json"), "sensor").Int("max_range_cells"));
                s.Press("Undo");
                Assert.AreEqual(0, Def(s.Staged(Shells), "ammunition").Int("damage"));
                Assert.AreEqual(9999, Def(s.Staged("sensors/ecm_mk1.json"), "sensor").Int("max_range_cells"));
                Assert.That(s.Run("Heal All"), Does.StartWith("This would change:"));
            }
        }

        [Test]
        public void ABatchChange_AndFindAndReplace_ListFirst_AndTheOpenFileFollows()
        {
            using (var s = new Studio())
            {
                Edit(s, Goods, d => d["goods"][0]["reference_major"] = JsonNode.FromLong(21));
                s.OpenWorkspace();
                Assert.That(s.Run("Try Batch Change", "ScaleGoodsPrices", "50"), Does.Not.Contain("No batch changes"));
                Assert.AreEqual(21, s.Staged(Goods)["goods"][0].Int("reference_major"), "Trying changes nothing.");
                s.RunTwice("Batch Change", "ScaleGoodsPrices", "100");
                Assert.AreEqual(42, s.Staged(Goods)["goods"][0].Int("reference_major"));
                Assert.AreEqual(42, s.Modal.ActiveDocument["goods"][0].Int("reference_major"), "The next edit must start from the changed text.");
                s.Press("Undo");
                Assert.AreEqual(21, s.Staged(Goods)["goods"][0].Int("reference_major"));

                string label = s.Staged(Goods)["goods"][0].Str("label");
                s.RunTwice("Find and Replace", label, "quite another word", "no");
                Assert.That(s.Staged(Goods)["goods"][0].Str("label"), Does.Contain("quite another word"));
            }
        }

        // A change that reaches only the workspace is lost with the next edit of the open file.
        [Test]
        public void PreparingAPullRequest_ReachesTheOpenFile_AndUndoTakesItBack()
        {
            using (var s = new Studio(st => st.DocOf(Cannon)["manifest"]["version"] = JsonNode.FromLong(3)))
            {
                s.Modal.Catalog.Packs.Find(p => p.RepoPath == Cannon).LatchedVersion = 3;
                Edit(s, Cannon, d => Def(d, "weapon")["cycle_ms"] = JsonNode.FromLong(16000));
                s.Modal.Workspace.Get(s.IdOf(Cannon)).LatchedVersion = 3;
                s.OpenWorkspace();
                Assert.That(s.RunTwice("Prepare Pull Request"), Does.Contain("version"));
                Assert.AreEqual(4, s.Staged(Cannon)["manifest"].Int("version"));
                Assert.AreEqual(4, s.Modal.ActiveDocument["manifest"].Int("version"));
                s.Press("Undo");
                Assert.AreEqual(3, s.Staged(Cannon)["manifest"].Int("version"));
            }
        }

        [Test]
        public void ASnapshot_ComesBackFromTheClipboard_WithTheOpenFile()
        {
            using (var s = new Studio())
            {
                Edit(s, Goods, d => d["goods"][0]["reference_major"] = JsonNode.FromLong(21));
                s.OpenWorkspace();
                Assert.That(s.Run("Save Snapshot"), Does.StartWith("Copied 1 staged file(s)"));
                string saved = GUIUtility.systemCopyBuffer;
                s.RunTwice("Clear Workspace");
                Assert.AreEqual(0, s.Modal.Workspace.Count);
                Assert.AreNotEqual(21, s.Modal.ActiveDocument["goods"][0].Int("reference_major"));
                GUIUtility.systemCopyBuffer = saved;
                s.RunTwice("Restore Snapshot");
                Assert.AreEqual(21, s.Modal.ActiveDocument["goods"][0].Int("reference_major"));
                Assert.AreNotEqual(21, s.Modal.BaselineDocument["goods"][0].Int("reference_major"));
            }
        }

        [Test]
        public void ClearWorkspace_ClosesANewFile_SoThatItsNextEditDoesNotStageItAgain()
        {
            using (var s = new Studio())
            {
                s.Open(Cannon);
                s.Run("Clone Pack", "cannon_new");
                Assert.AreEqual("tacsim.pack.cannon_new", s.Modal.SelectedDocumentId);
                s.OpenWorkspace();
                s.RunTwice("Clear Workspace");
                Assert.AreEqual(0, s.Modal.Workspace.Count);
                Assert.IsNull(s.Modal.ActiveDocument);
            }
        }

        [Test]
        public void ASnapshotWithoutTheOpenFile_TakesItsEditsAway()
        {
            using (var s = new Studio())
            {
                Edit(s, Goods, d => d["goods"][0]["reference_major"] = JsonNode.FromLong(21));
                string saved = s.Modal.ExportWorkspaceSnapshot();
                s.Open(Cannon);
                s.Run("Clone Pack", "cannon_new");
                s.OpenWorkspace();
                GUIUtility.systemCopyBuffer = saved;
                s.RunTwice("Restore Snapshot");
                Assert.AreEqual(1, s.Modal.Workspace.Count);
                Assert.IsNull(s.Modal.ActiveDocument, "A new file has no text to go back to.");

                Edit(s, Cannon, d => Def(d, "weapon")["cycle_ms"] = JsonNode.FromLong(16000));
                s.OpenWorkspace();
                s.RunTwice("Restore Snapshot");
                Assert.AreEqual(s.DocOf(Cannon).ToPrettyJson(), s.Modal.ActiveDocument.ToPrettyJson());
                Assert.IsNull(s.Staged(Cannon));
            }
        }

        // A pack that was published live and never merged has an older text in the repository, which is its baseline.
        [Test]
        public void ASnapshotWithoutTheOpenFile_ShowsItsLiveText_NotTheRepositorys()
        {
            using (var s = new Studio())
            {
                GUIUtility.systemCopyBuffer = s.Modal.ExportWorkspaceSnapshot();
                s.Merged[s.IdOf(Cannon)] = s.DocOf(Cannon).Clone();
                Def(s.DocOf(Cannon), "weapon")["cycle_ms"] = JsonNode.FromLong(17000);
                Edit(s, Cannon, d => Def(d, "weapon")["cycle_ms"] = JsonNode.FromLong(16000));
                Assert.AreEqual(s.Merged[s.IdOf(Cannon)].ToPrettyJson(), s.Modal.Workspace.Get(s.IdOf(Cannon)).BaselinePrettyJson);
                s.OpenWorkspace();
                s.RunTwice("Restore Snapshot");
                Assert.AreEqual(0, s.Modal.Workspace.Count);
                Assert.AreEqual(17000, Def(s.Modal.ActiveDocument, "weapon").Int("cycle_ms"));
            }
        }

        [Test]
        public void KeepLiveText_ActsOnTheMarkedFile()
        {
            using (var s = new Studio())
            {
                Edit(s, Goods, d => d["goods"][0]["reference_major"] = JsonNode.FromLong(21));
                s.Open(Cannon);
                s.OpenWorkspace();
                Assert.That(s.Run("Keep Live Text", "yes"), Does.StartWith(Goods));
                Assert.IsTrue(s.Modal.Workspace.Get(s.IdOf(Goods)).PreserveHistorical);
                s.RunTwice("Clear Workspace");
                Assert.AreEqual("No file is staged.", s.Run("Keep Live Text", "yes"));
            }
        }

        // ---- The panel ----

        [Test]
        public void TheBoxes_RefuseWhatTheirToolCannotTake()
        {
            using (var s = new Studio())
            {
                s.Open("units/line_tank.json");
                Assert.AreEqual("Fill in \"Factor\" first.", s.Run("Scale Armor", " "));
                Assert.AreEqual("\"Factor\" takes a number.", s.Run("Scale Armor", "much"));
                Assert.AreEqual("\"Armor\" takes a whole number.", s.Run("Section Armor", "hull", "front", "1.5"));
                Assert.AreEqual("\"Part number\" counts from 1.", s.Run("Remove Part", "0"));
                Assert.That(s.Run("Spread Armor", "best"), Does.StartWith("\"Profile\" takes one of: balanced_line,"));
                Assert.That(s.Run("Change Part", "1", "tacsim.core.line"), Does.Contain("is a core"));
                Assert.AreEqual(0, s.Modal.Workspace.Count);
            }
        }

        [Test]
        public void HitWeight_TakesNoSideThatTheTablesLack()
        {
            // B-393: a new side would need a silhouette too, and the server refuses a unit without one.
            using (var s = new Studio(st => Def(st.DocOf("units/line_tank.json"), "unit")["facets"].AsArray().RemoveAll(f => f.Str("band") == "top")))
            {
                s.Open("units/line_tank.json");
                Assert.AreEqual("\"Side\" takes one of: front, left, right, rear.", s.Run("Hit Weight", "top", "hull", "5"));
                s.Run("Hit Weight", "rear", "hull", "5");
                Assert.AreEqual(5, Def(s.Staged("units/line_tank.json"), "unit")["facets"][3]["sections"][0].Int("weight"));
            }
        }

        [Test]
        public void Next_GoesThroughTheChoices()
        {
            using (var s = new Studio())
            {
                s.Open("units/line_tank.json");
                s.Pick("Section Armor");
                s.PressNext(1);
                Assert.AreEqual("left", s.Named("ToolInput2").GetComponent<InputField>().text);
                for (int i = 0; i < 5; i++) s.PressNext(1);
                Assert.AreEqual("front", s.Named("ToolInput2").GetComponent<InputField>().text);
            }
        }

        [Test]
        public void ARepair_AsksAgain_WhenTheFileOrABoxHasChanged()
        {
            using (var s = new Studio())
            {
                s.Open("relays/luna_ceres.json");
                Assert.That(s.Run("Harden Relay Ring", "8"), Does.StartWith("This would change:"));
                s.Named("ToolInput1").GetComponent<InputField>().text = "9";
                Assert.That(s.RunAgain(), Does.StartWith("This would change:"));
                Assert.AreEqual(0, s.Modal.Workspace.Count);
                Assert.That(s.RunAgain(), Does.StartWith("Added"));
            }
        }

        /// <summary>Git refuses a patch without its context or its last line break (B-396).</summary>
        [Test]
        public void FileDiff_CopiesAWholePatch_UnlessAFilterIsAskedFor()
        {
            using (var s = new Studio())
            {
                Edit(s, Goods, d => d["goods"][0]["reference_major"] = JsonNode.FromLong(21));
                s.OpenWorkspace();
                s.Run("File Diff");
                s.Press("Copy Result");
                Assert.That(GUIUtility.systemCopyBuffer, Does.Contain("\n   ").And.EndWith("\n"));
                Assert.AreEqual(s.Modal.BuildCombinedWorkspaceDiff(), GUIUtility.systemCopyBuffer);
                Assert.That(s.Run("File Diff", "yes"), Does.Not.Contain("\n   ").And.Contain("reference_major"));
            }
        }

        [Test]
        public void ALongResult_IsShownInPart_AndCopiedWhole()
        {
            using (var s = new Studio())
            {
                Edit(s, Goods, d => { foreach (var good in d["goods"].AsArray()) good["note"] = JsonNode.FromString(new string('n', 400)); });
                s.OpenWorkspace();
                Assert.That(s.Run("Diff of All Files"), Does.EndWith("Copy Result has all of it."));
                s.Press("Copy Result");
                Assert.AreEqual(s.Modal.BuildCombinedWorkspaceDiff(), GUIUtility.systemCopyBuffer);
            }
        }

        [Test]
        public void TheTools_FollowTheTabAndTheEntry()
        {
            using (var s = new Studio())
            {
                s.Open("hardware/governed_hardware.json", "tacsim.hardware.catalogue");
                Assert.IsTrue(s.Modal.Tools.Any(t => t.Label == "Chip Works"));
                s.Modal.SelectEntry(EntryOf(s, "hardware/governed_hardware.json", "hardware_recipe"));
                Assert.IsFalse(s.Modal.Tools.Any(t => t.Label == "Chip Works"));
                s.Modal.SelectTab(ContentStudioTab.Quests);
                s.Serve();
                Assert.IsTrue(s.Modal.Tools.Any(t => t.Label == "Auto-Wire Rooms"));
                s.Press("New Wizard");
                Assert.IsFalse(s.Named("ToolsPanel").activeInHierarchy, "One panel at a time.");
            }
        }

        [Test]
        public void TheTradeLane_ShowsItsMap_AndNoToolTakesAPortForABody()
        {
            using (var s = new Studio())
            {
                s.Open("lane/ceres_phobos.json", "ceres_port");
                Assert.That(s.Modal.CorridorView.TelemetryText, Does.StartWith("Trade Hubs:"));
                Assert.IsFalse(s.Modal.Tools.Any(t => t.Label == "Remove Body"));
                s.Modal.SelectEntry(EntryOf(s, "lane/ceres_phobos.json", "region"));
                Assert.That(s.Modal.CorridorView.TelemetryText, Does.StartWith("Body:"));
            }
        }

        [Test]
        public void ATool_ForTheCast_ReadsItFirst_AndKeepsAnEditThatIsStagedAlready()
        {
            using (var s = new Studio())
            {
                const string station = "atlas/neighborhood.ceres_freeport.json", cast = "cast/ceres_freeport.json";
                Edit(s, cast, d => Def(d, "npc")["name"] = JsonNode.FromString("Another Name"));
                s.Open(station);
                Assert.That(s.Run("Move Person", "npc.holm", "room.c03_arrivals"), Does.EndWith("Press Run again."));
                Assert.That(s.Run("Move Person", "npc.holm", "room.c03_arrivals"), Does.StartWith("Relocated npc.holm"));
                Assert.AreEqual("room.c03_arrivals", s.Staged(cast)["entries"]["npc.holm"]["def"].Str("room"));
                Assert.AreEqual("Another Name", Def(s.Staged(cast), "npc").Str("name"));
            }
        }

        // ---- The people and the shops of a station ----

        private const string Station = "atlas/neighborhood.ceres_freeport.json", Cast = "cast/ceres_freeport.json", Lane = "lane/ceres_phobos.json";

        private static JsonNode Person(JsonNode cast, string id) => cast["entries"][id]["def"];
        private static JsonNode Shops(JsonNode lane) => lane["entries"]["ceres_port"]["def"]["vendors"];

        /// <summary>Open the station, and read its cast and lane with the first press of a tool that needs them.</summary>
        private static void OpenStation(Studio s)
        {
            s.Open(Station);
            Assert.That(s.Run("Remove Shop", "99"), Does.EndWith("Press Run again."));
            Assert.AreEqual("This changes nothing.", s.RunAgain());
        }

        [Test]
        public void ChangingAPerson_KeepsWhatTheAuthorLeftEmpty_AndUndoTakesItBack()
        {
            using (var s = new Studio())
            {
                string major = s.DocOf(Cast)["entries"].AsObject().First(e => e.Value.Str("kind") == "npc" && e.Value["def"].Str("tier") == "major").Key;
                var before = Person(s.DocOf(Cast), major);
                OpenStation(s);
                Assert.AreNotEqual(before.Str("room"), s.Modal.SelectedEntryId, "They are not in the selected room.");
                s.Run("Add or Change Person", major, "Another Name");
                var want = before.Clone();
                want["name"] = JsonNode.FromString("Another Name");
                Assert.AreEqual(want.ToJson(), Person(s.Staged(Cast), major).ToJson());

                s.Run("Add or Change Person", major, null, "minor");
                Assert.AreEqual(("Another Name", "minor"), (Person(s.Staged(Cast), major).Str("name"), Person(s.Staged(Cast), major).Str("tier")));
                Assert.AreEqual(before.Str("room"), Person(s.Staged(Cast), major).Str("room"));
                s.Press("Undo");
                Assert.AreEqual("major", Person(s.Staged(Cast), major).Str("tier"));
                s.Press("Undo");
                Assert.IsNull(s.Staged(Cast), "It was not staged before the first change.");
                Assert.AreEqual("A new person needs a name.", s.Run("Add or Change Person", ""));
                Assert.AreEqual(0, s.Modal.Workspace.Count);
            }
        }

        [Test]
        public void UndoOfTheFirstChangeOfACast_ShowsItsLiveText_WhenTheCastIsOpen()
        {
            using (var s = new Studio())
            {
                s.Merged[s.IdOf(Cast)] = s.DocOf(Cast).Clone();
                Person(s.DocOf(Cast), "npc.holm")["name"] = JsonNode.FromString("Live Name");
                OpenStation(s);
                s.Run("Add or Change Person", "npc.holm", "Another Name");
                s.Open(Cast);
                s.Press("Undo");
                s.Serve();
                Assert.IsNull(s.Staged(Cast));
                Assert.AreEqual("Live Name", Person(s.Modal.ActiveDocument, "npc.holm").Str("name"));
            }
        }

        [Test]
        public void UndoOfAChangeThatPutAFileBackAtItsBaseline_StagesItAgain_AndLeavesOlderEdits()
        {
            using (var s = new Studio())
            {
                Edit(s, Station, d => Def(d, "room")["short_desc"] = JsonNode.FromString("Written by the author."));
                string station = s.Staged(Station).ToJson();
                Assert.That(s.Run("Remove Shop", "99"), Does.EndWith("Press Run again."));
                s.Run("Add or Change Shop", "", "another_org", "room.c03_arrivals", "npc.holm");
                int count = Shops(s.Staged(Lane)).Count;
                string added = s.Staged(Lane).ToJson();
                s.Modal.SetPreserveHistorical(s.IdOf(Lane), true);
                s.Run("Remove Shop", count.ToString());
                Assert.IsNull(s.Staged(Lane), "It is back at its baseline.");

                s.Press("Undo");
                Assert.AreEqual(added, s.Staged(Lane).ToJson());
                Assert.IsTrue(s.Modal.Workspace.Get(s.IdOf(Lane)).PreserveHistorical);
                Assert.AreEqual(s.DocOf(Lane).ToPrettyJson(), s.Modal.Workspace.Get(s.IdOf(Lane)).BaselinePrettyJson);
                Assert.AreEqual(station, s.Staged(Station).ToJson());
                s.Press("Undo");
                Assert.IsNull(s.Staged(Lane));
                Assert.AreEqual(station, s.Staged(Station).ToJson());
                s.Press("Undo");
                Assert.IsNull(s.Staged(Station));
            }
        }

        [Test]
        public void ChangingAShop_KeepsWhatTheAuthorLeftEmpty()
        {
            // The second shop only buys.
            using (var s = new Studio(st => { Shops(st.DocOf(Lane))[1].RemoveKey("asks"); Shops(st.DocOf(Lane))[1].RemoveKey("stock"); }))
            {
                OpenStation(s);
                foreach (int at in new[] { 0, 1 })
                {
                    var want = Shops(s.DocOf(Lane))[at].Clone();
                    want["org"] = JsonNode.FromString("another_org");
                    Assert.That(want.Str("signatory"), Is.Not.Empty);
                    s.Run("Add or Change Shop", (at + 1).ToString(), "another_org");
                    Assert.AreEqual(want.ToJson(), Shops(s.Staged(Lane))[at].ToJson());
                }
                int count = Shops(s.Staged(Lane)).Count;
                Assert.AreEqual($"The port has {count} shop(s).", s.Run("Add or Change Shop", "99", "another_org"));
                Assert.That(s.Run("Add or Change Shop", "", "another_org"), Does.EndWith("somebody who signs for it."));
                Assert.AreEqual(count, Shops(s.Staged(Lane)).Count);
                s.Run("Add or Change Shop", "", "another_org", "room.c03_arrivals", "npc.holm");
                Assert.AreEqual("neighborhood.ceres_freeport.npc.holm", Shops(s.Staged(Lane))[count].Str("signatory"));
                Assert.AreEqual(1, Shops(s.Staged(Lane))[count]["asks"].Count);
            }
        }

        [Test]
        public void SpreadTheCast_StartsFromTheStagedCast_ListsWhoMoves_AndUndoTakesItBack()
        {
            const string crowded = "room.c03_arrivals";
            using (var s = new Studio(st => { foreach (var e in st.DocOf(Cast)["entries"].AsObject().Values) if (e.Str("kind") == "npc") { e["def"]["room"] = JsonNode.FromString(crowded); e["def"]["tier"] = JsonNode.FromString("major"); } }))
            {
                s.Open(Station);
                Assert.That(s.Run("Spread the Cast"), Does.EndWith("Press Run again."));
                string listed = s.RunAgain();
                Assert.That(listed, Does.StartWith("This would change:").And.Contain("(major): " + crowded + " to "));
                Assert.AreEqual(0, s.Modal.Workspace.Count, "The first press only lists.");

                // The author moves one of those somewhere else by hand: the next plan leaves them there.
                var first = s.DocOf(Cast)["entries"].AsObject().First(e => e.Value.Str("kind") == "npc" && listed.Contains(e.Value["def"].Str("name") + " (major)"));
                string name = first.Value["def"].Str("name");
                s.Run("Move Person", first.Key, "room.c14_dockmaster");
                string moved = s.Staged(Cast).ToJson();
                Assert.That(s.RunTwice("Spread the Cast"), Does.Not.Contain(name + " (major)"));
                Assert.AreEqual("room.c14_dockmaster", Person(s.Staged(Cast), first.Key).Str("room"));
                Assert.AreNotEqual(moved, s.Staged(Cast).ToJson());
                s.Press("Undo");
                Assert.AreEqual(moved, s.Staged(Cast).ToJson());
            }
        }

        [Test]
        public void SpreadTheCast_LeavesAPersonThatTheCodeNames_AlsoWhenTheCastIsStaged()
        {
            const string crowded = "room.c03_arrivals";
            using (var s = new Studio(st => { foreach (var e in st.DocOf(Cast)["entries"].AsObject().Values) if (e.Str("kind") == "npc") e["def"]["room"] = JsonNode.FromString(crowded); }))
            {
                foreach (var npc in s.Modal.Catalog.Npcs) npc.CodeBound = npc.EntryId != "npc.holm";
                OpenStation(s);
                s.Run("Add or Change Person", "npc.holm", "Another Name");
                string listed = s.RunTwice("Spread the Cast");
                Assert.That(listed, Does.Contain("Another Name").And.Contain(crowded));
                Assert.AreEqual(1, Regex.Matches(listed, " to room").Count);
            }
        }

        [Test]
        public void NewShopWithClerk_RefusesATakenSlug_AndKeepsTheFirstClerk()
        {
            using (var s = new Studio())
            {
                s.Open(Lane);
                s.Run("New Shop with Clerk");
                s.Serve();
                Assert.AreEqual(3, s.Modal.Workspace.Count, s.Modal.ErrorMessage);
                Edit(s, Cast, d => Person(d, "npc.belt_factor_clerk")["profile"]["persona"] = JsonNode.FromString("Written by the author."));
                s.Open(Lane);
                Assert.That(s.Run("New Shop with Clerk"), Does.StartWith("Refused: ").And.EndWith("Choose a unique slug."));
                Assert.AreEqual("Written by the author.", Person(s.Staged(Cast), "npc.belt_factor_clerk")["profile"].Str("persona"));
            }
        }

        [Test]
        public void AddOrganization_TakesItsBoxes_AlsoWithoutAnId()
        {
            using (var s = new Studio())
            {
                s.Open(Lane, "ceres_port");
                s.Run("Add Organization", "", "Slow Freight", "1234", "company");
                var orgs = s.Staged(Lane)["entries"]["ceres_port"]["def"]["orgs"];
                var org = orgs[orgs.Count - 1];
                Assert.AreEqual(("Slow Freight", 1234, "company"), (org.Str("name"), org.Int("capital_major"), org.Str("faction")));
                Assert.That(org.Str("id"), Is.Not.Empty);
            }
        }

        // ---- The views behind Form View ----

        [Test]
        public void InFormView_AToolWorksOnTheOpenFile_AsItIsNow()
        {
            using (var s = new Studio())
            {
                const string other = "cast/aitken_highport.json";
                s.Open(Cast);
                s.Press("Close Tools");
                s.Press("Form View");
                s.Open(other);
                Edit(s, other, d => Def(d, "npc")["name"] = JsonNode.FromString("Another Name"));
                s.Run("Duplicate Person");
                Assert.IsNull(s.Staged(Cast));
                Assert.AreEqual("Another Name", Def(s.Staged(other), "npc").Str("name"));
                Assert.AreEqual(s.DocOf(other)["entries"].Count + 1, s.Staged(other)["entries"].Count);
                Assert.AreEqual(s.IdOf(other), s.Staged(other)["manifest"].Str("id"));

                s.Open(Lane, "ceres_port");
                s.Press("Close Tools");
                s.Modal.SetCorridorVisualsVisible(false);
                Edit(s, Lane, d => d["entries"]["ceres_port"]["def"]["venue"] = JsonNode.FromString("Another Venue"));
                s.Modal.SelectEntry("ceres_port");
                s.Run("Add Shop");
                Assert.AreEqual("Another Venue", s.Staged(Lane)["entries"]["ceres_port"]["def"].Str("venue"));
                Assert.AreEqual(Shops(s.DocOf(Lane)).Count + 1, Shops(s.Staged(Lane)).Count);
            }
        }

        // ---- Designs of the world's registry (doc 31 D-31-9) ----

        private const string Tank = "units/line_tank.json", TankLook = "crates/mush-pixel/looks/tracked_tank.json";
        private const string DesignPack = "tacsim.pack.design.heavy_mk1", DesignLook = "crates/mush-pixel/looks/design_heavy_mk1.json";

        [Test]
        public void ADesign_StartsFromTheOpenUnitAndItsLook()
        {
            using (var s = new Studio())
            {
                s.Open(Tank);
                s.Run("New Design from This Unit", "Heavy Mk1");
                Assert.AreEqual(DesignPack, s.Modal.SelectedDocumentId);
                var pack = s.Modal.Workspace.Get(DesignPack);
                Assert.AreEqual("units/design_heavy_mk1.json", pack.RepoPath);
                Assert.AreEqual(1, pack.CurrentDoc["manifest"].Int("version"));
                CollectionAssert.AreEqual(new[] { "tacsim.unit.design.heavy_mk1" }, pack.CurrentDoc["entries"].AsObject().Keys);
                var shipped = Def(s.DocOf(Tank), "unit").Clone();
                shipped["label"] = JsonNode.FromString("Heavy Mk1");
                Assert.AreEqual(shipped.ToJson(), Def(pack.CurrentDoc, "unit").ToJson());

                var look = s.Modal.Workspace.Get(DesignLook).CurrentDoc;
                Assert.IsTrue(TacSimUnitDesignModel.DrawsUnit(look, "tacsim.unit.design.heavy_mk1"));
                // The tank's look draws the tank with the laser too, which this one does not carry.
                CollectionAssert.AreEquivalent(new[] { "cannon", "machine_gun" }, look["weapons"].AsObject().Keys);
                Assert.AreEqual(s.DocOf(TankLook)["doll"].ToJson(), look["doll"].ToJson());
            }
        }

        [Test]
        public void PublishLive_SendsADesignToTheRegistry_AfterItsLookWasChecked()
        {
            using (var s = new Studio())
            {
                s.Open(Tank);
                s.Run("New Design from This Unit", "Heavy Mk1");
                s.Press("Tools");
                s.Run("Design Version", "2");
                Assert.AreEqual(2, s.Modal.ActiveDocument["manifest"].Int("version"));

                s.Answer = (req, service) => service == "unit_design"
                    ? @"{""status"":""published"",""id"":""tacsim.unit.design.heavy_mk1"",""version"":2,""refusals"":[]}"
                    : @"{""status"":""checked"",""id"":""look"",""refusals"":[""look: a fault""]}";
                s.Press("Publish Live");
                s.Serve();
                Assert.AreEqual(1, s.Asked.Count, "A look with a fault is not sent, because the registry keeps it for good.");
                Assert.AreEqual((DesignLook, "check", false), (s.Asked[0].Str("id"), s.Asked[0].Str("op"), s.Asked[0].Bool("live_check")));
                Assert.AreEqual("Publish refused: look: a fault", s.Modal.ErrorMessage);

                s.Asked.Clear();
                var published = s.Answer;
                s.Answer = (req, service) => service == "unit_design" ? published(req, service) : @"{""status"":""checked"",""id"":""look"",""refusals"":[]}";
                s.Press("Publish Live");
                s.Serve();
                Assert.AreEqual(2, s.Asked.Count);
                var sent = s.Asked[1];
                Assert.AreEqual(("publish", "tacsim.unit.design.heavy_mk1", 2), (sent.Str("op"), sent.Str("id"), sent.Int("version")));
                Assert.AreEqual(Def(s.Modal.ActiveDocument, "unit").ToJson(), sent["rules"].ToJson());
                Assert.AreEqual(s.Modal.Workspace.Get(DesignLook).CurrentDoc.ToJson(), sent["look"].ToJson());
                Assert.That(s.Modal.StatusMessage, Does.StartWith("Published tacsim.unit.design.heavy_mk1@2: the game fields it after the next restart."));
            }
        }

        [Test]
        public void ADesignWithoutALook_AndAShippedOne_DoNotGoToTheRegistry()
        {
            using (var s = new Studio(st => st.Add("units/design_old.json", st.DocOf(Tank).ToJson().Replace("tacsim.unit.line_tank", "tacsim.unit.design.old").Replace("tacsim.pack.line_tank", "tacsim.pack.design.old"))))
            {
                s.Open(Tank);
                s.Run("New Design from This Unit", "Heavy Mk1");
                s.Modal.Workspace.Remove(DesignLook);
                s.Press("Publish Live");
                s.Serve();
                Assert.AreEqual(0, s.Asked.Count);
                Assert.That(s.Modal.ErrorMessage, Does.StartWith("No look draws tacsim.unit.design.heavy_mk1."));

                // Once merged, a design is a unit like any other.
                s.Open("units/design_old.json");
                s.Press("Publish Live");
                s.Serve();
                Assert.AreEqual(1, s.Asked.Count);
                Assert.AreEqual("tacsim.pack.design.old", s.Asked[0].Str("id"));
            }
        }

        [Test]
        public void AnotherSight_KeepsTheRestOfItsRole()
        {
            using (var s = new Studio())
            {
                s.Open(Tank);
                var parts = Def(s.DocOf(Tank), "unit")["components"].AsArray();
                int at = parts.FindIndex(p => p["role"].Str("kind") == "sensor");
                s.Run("Change Part", (at + 1).ToString(), "tacsim.sensor.thermal_mk1");
                var role = Def(s.Modal.ActiveDocument, "unit")["components"][at]["role"];
                Assert.AreEqual("tacsim.sensor.thermal_mk1", role.Str("sensor"));
                Assert.AreEqual("kept", role.Str(Unknown));
            }
        }
    }
}
