// Holds the Unity wizards to the golden files that the web test
// `studio-wizard-goldens.test.ts` writes in `crates/tacsim/tests/support/studio_wizards/` and that
// the Rust module `studio_wizards` runs through the server's own Check and Publish.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimContentWizardGoldenTests
    {
        private static string TacsimDir()
        {
            string dir = Directory.GetCurrentDirectory();
            while (!string.IsNullOrEmpty(dir))
            {
                string candidate = Path.Combine(dir, "crates", "tacsim");
                if (Directory.Exists(Path.Combine(candidate, "tests", "support", "studio_wizards"))) return candidate;
                dir = Path.GetDirectoryName(dir);
            }
            Assert.Fail("Could not locate crates/tacsim/tests/support/studio_wizards.");
            return string.Empty;
        }

        internal static JsonNode Read(params string[] parts) =>
            JsonNode.Parse(ReadText(parts));

        internal static string ReadText(params string[] parts) =>
            File.ReadAllText(Path.Combine(TacsimDir(), Path.Combine(parts))).Replace("\r\n", "\n");

        internal static void AssertSame(JsonNode expected, JsonNode actual, string at)
        {
            if (expected.IsNumber && actual.IsNumber)
            {
                Assert.AreEqual(expected.AsDouble(), actual.AsDouble(), 1e-9, at);
                return;
            }
            Assert.AreEqual(expected.Kind, actual.Kind, at);
            if (expected.IsObject)
            {
                var want = expected.AsObject();
                var have = actual.AsObject();
                CollectionAssert.AreEquivalent(want.Keys, have.Keys, at);
                foreach (var field in want) AssertSame(field.Value, have[field.Key], at + "/" + field.Key);
            }
            else if (expected.IsArray)
            {
                Assert.AreEqual(expected.Count, actual.Count, at);
                for (int i = 0; i < expected.Count; i++) AssertSame(expected[i], actual[i], at + "/" + i);
            }
            else
            {
                Assert.AreEqual(expected.ToJson(), actual.ToJson(), at);
            }
        }

        /// <summary>What the golden says the whole file is: its document, its script, or a shipped pack and additions.</summary>
        internal static JsonNode Whole(JsonNode file)
        {
            if (!file.ContainsKey("adds")) return file["doc"];
            var parts = new List<string> { "content" };
            parts.AddRange(file.Str("repo_path").Split('/'));
            var doc = Read(parts.ToArray());
            foreach (var add in file["adds"].AsArray())
            {
                string[] path = add.Str("at").Split('/');
                var parent = doc;
                for (int i = 1; i < path.Length - 1; i++)
                    parent = parent.IsArray ? parent[int.Parse(path[i])] : parent[path[i]];
                if (parent.IsArray) parent.Add(add["value"].Clone());
                else parent[path[path.Length - 1]] = add["value"].Clone();
            }
            return doc;
        }

        private static void Holds(string wizard, Func<string, int, WizardResult> build)
        {
            var cases = Read("tests", "support", "studio_wizards", wizard + ".json")["cases"].AsArray();
            Assert.IsNotEmpty(cases);
            for (int c = 0; c < cases.Count; c++)
            {
                string name = cases[c].Str("name");
                var result = build(name, c);
                var drafts = new Dictionary<string, WizardGeneratedFile> { [result.Primary.Id] = result.Primary };
                foreach (var companion in result.Companions) drafts.Add(companion.Id, companion);
                var files = cases[c]["files"].AsArray();
                Assert.AreEqual(files.Count, drafts.Count, wizard + " " + name);
                foreach (var file in files)
                {
                    string at = wizard + " " + name + " " + file.Str("id");
                    Assert.IsTrue(drafts.TryGetValue(file.Str("id"), out var draft), at);
                    Assert.AreEqual(file.Str("repo_path"), draft.RepoPath, at);
                    if (file.ContainsKey("source")) Assert.AreEqual(file.Str("source"), draft.Doc.Str("source"), at);
                    else AssertSame(Whole(file), draft.Doc, at);
                }
            }
        }

        private static string Slug(string slug, int index) => index == 0 ? slug : slug + "_" + (index + 1);

        [Test]
        public void EveryOfferedWizardHasAGoldenFile()
        {
            var have = new List<string>();
            foreach (string path in Directory.GetFiles(Path.Combine(TacsimDir(), "tests", "support", "studio_wizards")))
                have.Add(Path.GetFileNameWithoutExtension(path));
            var want = new List<string>
            {
                "arena", "cast", "component", "corridor", "encounter", "look",
                "mind", "quest", "region", "station", "storefront", "unit",
            };
            want.RemoveAll(w => TacSimContentWizardModel.UnofferedWizards.ContainsKey(w));
            CollectionAssert.AreEquivalent(want, have);
        }

        [Test]
        public void Station() => Holds("station", (name, i) =>
            TacSimContentWizardModel.BuildNewStationDraft("vesta_outpost", "Vesta Outpost", name));

        [Test]
        public void Unit() => Holds("unit", (name, i) =>
            TacSimContentWizardModel.BuildNewUnitDraft("clipper_mk1", "Clipper Fast Hauler", name));

        [Test]
        public void Look() => Holds("look", (name, i) =>
            TacSimContentWizardModel.BuildNewLookDraft(
                "vanguard_tank",
                "Vanguard Tank",
                "tacsim.unit.vanguard_tank",
                "VGD",
                sections: new[] { "hull", "turret" },
                weaponSlots: new[] { "cannon_105", "coax_mg" },
                spriteKind: name));

        [Test]
        public void Component() => Holds("component", (name, i) =>
            TacSimContentWizardModel.BuildNewComponentDraft("rail_75", "75 mm railgun", name));

        /// <summary>
        /// Press the modal's `New Wizard` button on the corridor tab and send its form. The catalog lists
        /// the ports in the server's order, a mining site first.
        /// </summary>
        private static WizardResult PressNewWizardOnTheCorridorTab()
        {
            var go = new GameObject("NewWizardButton");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                var station = Read("content", "atlas", "neighborhood.ceres_freeport.json");
                var lane = Read("content", "lane", "ceres_phobos.json");
                modal.Workspace.StageEdit("neighborhood.ceres_freeport", "atlas/neighborhood.ceres_freeport.json", station, station);
                modal.Workspace.StageEdit("tacsim.cast.ceres_freeport", "cast/ceres_freeport.json", null, Read("content", "cast", "ceres_freeport.json"));
                modal.Workspace.StageEdit("tacsim.lane.ceres_phobos", "lane/ceres_phobos.json", lane, lane);
                foreach (string id in new[] { "ahuna_port", "ceres_port" })
                {
                    var def = lane["entries"][id]["def"];
                    var port = new StudioPortEntry { Id = id, Location = def.Str("location"), Area = def.Str("area") };
                    if (def.ContainsKey("rooms"))
                        foreach (var room in def["rooms"].AsObject()) port.Rooms[room.Key] = room.Value.AsString(string.Empty);
                    modal.Catalog.Ports.Add(port);
                }
                var freeport = new StudioStationEntry { PackId = "neighborhood.ceres_freeport" };
                freeport.Rooms.Add(new StudioRoomEntry { Id = "room.c01_berth_gallery" });
                modal.Catalog.Stations.Add(freeport);
                modal.SelectTab(ContentStudioTab.Corridor);

                foreach (var button in go.GetComponentsInChildren<Button>(true))
                {
                    var label = button.GetComponentInChildren<Text>(true);
                    if (label != null && label.text == "New Wizard") button.onClick.Invoke();
                }
                TacSimStudioWindowTests.FillWizardForm(go, "Custom Factor 4", "custom_factor_4");

                WizardGeneratedFile Staged(string id)
                {
                    var file = modal.Workspace.Get(id);
                    return new WizardGeneratedFile { Id = id, RepoPath = file.RepoPath, Doc = file.CurrentDoc };
                }
                var result = new WizardResult { Primary = Staged("neighborhood.ceres_freeport") };
                result.Companions.Add(Staged("tacsim.cast.ceres_freeport"));
                result.Companions.Add(Staged("tacsim.lane.ceres_phobos"));
                return result;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void Storefront() => Holds("storefront", (name, i) =>
        {
            if (name == "unity_new_wizard") return PressNewWizardOnTheCorridorTab();
            bool sells = name == "sells";
            var goods = sells
                ? new[] { new StorefrontGoodSpec { Good = "structural_alloys", AskPriceMajor = 720, StockQty = 240 } }
                : new[]
                {
                    new StorefrontGoodSpec { Good = "provisions", AskPriceMajor = 12, StockQty = 40 },
                    new StorefrontGoodSpec { Good = "carbon_ore", AskPriceMajor = 0, StockQty = 0, BidPriceMajor = 50, IntakeQty = 60 },
                };
            return TacSimStorefrontBundleModel.BuildBundle(
                "ceres_freeport",
                "ceres_port",
                "room.c10_slack_line",
                sells ? "belt_alloys_factor" : "slack_line_chandler",
                sells ? "Belt Alloys Factor" : "Slack Line Chandler",
                sells ? "Tamsin Sato" : "Ines Okoro",
                60000,
                "company",
                goods,
                Read("content", "atlas", "neighborhood.ceres_freeport.json"),
                Read("content", "cast", "ceres_freeport.json"),
                Read("content", "lane", "ceres_phobos.json"));
        });

        [Test]
        public void Quest() => Holds("quest", (name, i) =>
            TacSimContentWizardModel.BuildNewQuestPackDraft(
                Slug("freeport_dispatch", i),
                "Freeport Dispatch",
                name,
                rawGiverNpc: i == 2 ? "npc.qureshi" : "npc.petrossian"));

        [Test]
        public void Arena() => Holds("arena", (name, i) =>
            TacSimContentWizardModel.BuildNewArenaDraft(
                Slug("dust_basin", i), "Dust Basin", name, "tacsim.unit.line_tank", 120));

        [Test]
        public void Cast() => Holds("cast", (name, i) =>
            TacSimContentWizardModel.BuildNewCastPackDraft(
                Slug("vesta_hub", i), "Vesta Hub", name, null, "room.c04_concourse", "room.c07_exchange"));

        [Test]
        public void Region() => Holds("region", (name, i) =>
            TacSimContentWizardModel.BuildNewRegionBiomeDraft(Slug("vesta_basin", i), "Vesta Basin", name, "vesta", 1000));

        [Test]
        public void Mind() => Holds("mind", (name, i) =>
            TacSimContentWizardModel.BuildNewMindDoctrineDraft(Slug("iron_picket", i), "Iron Picket", name));
    }
}
