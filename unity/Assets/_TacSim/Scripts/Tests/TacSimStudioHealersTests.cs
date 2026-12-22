// The two rules of Q-53-21 that hold for every healer of the Content Studio: a healer leaves the
// shipped content as it is, and Heal All keeps a reference to something new in the same workspace.
// The web's twin is `web/src/lib/content/healers.test.ts`.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStudioHealersTests
    {
        /// <summary>The space fits heal belongs to the gun and unit tools. It drops five shipped fits of this file.</summary>
        private const string LeftToTheUnitTools = "space/fits.json";

        private static string Crates()
        {
            for (string dir = Directory.GetCurrentDirectory(); !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                string candidate = Path.Combine(dir, "crates");
                if (Directory.Exists(Path.Combine(candidate, "tacsim", "content"))) return candidate;
            }
            Assert.Fail("Could not locate crates/tacsim/content.");
            return string.Empty;
        }

        private static List<StagedContentFile> ReadContent(params string[] parts)
        {
            string root = Path.Combine(Crates(), Path.Combine(parts));
            var files = new List<StagedContentFile>();
            foreach (string path in Directory.GetFiles(root, "*.json", SearchOption.AllDirectories))
            {
                string repoPath = path.Substring(root.Length + 1).Replace('\\', '/');
                var doc = JsonNode.Parse(File.ReadAllText(path));
                files.Add(Staged(doc["manifest"].Str("id", repoPath), repoPath, doc));
            }
            return files;
        }

        private static StagedContentFile Staged(string id, string repoPath, JsonNode doc) =>
            new StagedContentFile { Id = id, RepoPath = repoPath, CurrentDoc = doc, BaselinePrettyJson = doc.ToPrettyJson() };

        private static StagedContentFile Find(List<StagedContentFile> files, string repoPath)
        {
            var file = files.Find(f => f.RepoPath == repoPath);
            Assert.IsNotNull(file, repoPath);
            return file;
        }

        private static string FirstKey(JsonNode doc, string prefix = "")
        {
            foreach (string key in doc["entries"].AsObject().Keys)
                if (key.StartsWith(prefix, StringComparison.Ordinal)) return key;
            Assert.Fail("No entry " + prefix);
            return string.Empty;
        }

        /// <summary>What the server's catalog holds when it runs the shipped content.</summary>
        private static ContentStudioCatalog Live(List<StagedContentFile> shipped) =>
            TacSimStagedCatalogOverlayModel.BuildEffectiveCatalog(shipped, ContentStudioCatalog.Empty()).Catalog;

        [Test]
        public void EveryHealer_FindsNothingToChangeInAnyShippedFile()
        {
            var shipped = ReadContent("tacsim", "content");
            var live = Live(shipped);
            var files = shipped.FindAll(f => f.RepoPath != LeftToTheUnitTools);
            files.AddRange(ReadContent("mush-pixel", "looks"));
            Assert.Greater(files.Count, 130);

            foreach (var catalog in new[] { null, live })
            {
                var changed = new List<string>();
                foreach (var file in files)
                    if (TacSimWorkspaceQualityRollupModel.HealStagedPacks(new[] { file }, catalog).Healed)
                        changed.Add(file.RepoPath);
                CollectionAssert.IsEmpty(changed);
                CollectionAssert.IsEmpty(
                    TacSimWorkspaceQualityRollupModel.HealStagedPacks(files, catalog).HealedFiles.ConvertAll(f => f.RepoPath));
            }

            var quests = files.FindAll(f => TacSimWorkspaceQualityRollupModel.DetectPackDomain(f.CurrentDoc, f.RepoPath) == "quest");
            Assert.Greater(quests.Count, 4);
            foreach (var file in quests)
            {
                TacSimQuestIntegrityModel.HealPackIntegrity(file.CurrentDoc, live, file.Id, out var result);
                Assert.IsFalse(result.Healed, file.RepoPath);
            }
        }

        [Test]
        public void HealAll_MendsARefusedFieldAndKeepsEachReferenceToSomethingNewInTheWorkspace()
        {
            var live = Live(ReadContent("tacsim", "content"));
            var shipped = ReadContent("tacsim", "content");

            // A new station with its starter cast, a new good and a new tank.
            var station = TacSimContentWizardModel.BuildNewStationDraft("vesta_outpost", "Vesta Outpost", "orbital_hub", 2, true);
            var staged = new List<StagedContentFile> { Staged(station.Primary.Id, station.Primary.RepoPath, station.Primary.Doc) };
            foreach (var draft in station.Companions) staged.Add(Staged(draft.Id, draft.RepoPath, draft.Doc));
            var cast = staged.Find(f => f.RepoPath.StartsWith("cast/", StringComparison.Ordinal));
            string newNpc = FirstKey(cast.CurrentDoc, "npc.");

            var goods = Find(shipped, "market/goods.json");
            var silk = goods.CurrentDoc["goods"][0].Clone();
            silk["id"] = JsonNode.FromString("belt_silk");
            silk["label"] = JsonNode.FromString("Belt Silk");
            goods.CurrentDoc["goods"].Add(silk);

            var unitDoc = Find(shipped, "units/line_tank.json").CurrentDoc.Clone();
            unitDoc["manifest"]["id"] = JsonNode.FromString("tacsim.pack.silk_tank");
            var tank = unitDoc["entries"][FirstKey(unitDoc)];
            unitDoc["entries"] = JsonNode.NewObject();
            unitDoc["entries"]["tacsim.unit.silk_tank"] = tank;

            // Each of these names something new, and has one field that the server refuses.
            var raiders = Find(shipped, "field/raiders.json");
            raiders.CurrentDoc["raiders"][0]["units"][0]["unit"] = JsonNode.FromString("tacsim.unit.silk_tank");
            string raidersMended = raiders.CurrentDoc.ToPrettyJson();
            raiders.CurrentDoc["schema"] = JsonNode.FromLong(4);

            var hardware = Find(shipped, "hardware/governed_hardware.json");
            var catalogue = hardware.CurrentDoc["entries"]["tacsim.hardware.catalogue"]["def"];
            catalogue["die_chain"][0][0]["good"] = JsonNode.FromString("belt_silk");
            catalogue["tank"] = JsonNode.FromString("tacsim.unit.line_tank");
            string hardwareMended = hardware.CurrentDoc.ToPrettyJson();
            catalogue["tank"] = JsonNode.FromString(string.Empty);

            var quest = Find(shipped, "quests/first_steps.json");
            string questId = FirstKey(quest.CurrentDoc);
            var questDef = quest.CurrentDoc["entries"][questId]["def"];
            questDef["npc"] = JsonNode.FromString(newNpc);
            questDef["npc_pack"] = JsonNode.FromString(cast.Id);
            quest.CurrentDoc["entries"]["quest.after"] = quest.CurrentDoc["entries"][questId].Clone();
            var after = quest.CurrentDoc["entries"]["quest.after"]["def"];
            after["prerequisite"] = JsonNode.Parse(@"{ ""completed"": { ""quest"": """ + quest.Id + "/" + questId + @""" } }");
            string questMended = quest.CurrentDoc.ToPrettyJson();
            after["prerequisite"]["completed"]["quest"] = JsonNode.FromString(questId);

            staged.AddRange(new[] { goods, Staged("tacsim.pack.silk_tank", "units/silk_tank.json", unitDoc), raiders, hardware, quest });
            var healed = TacSimWorkspaceQualityRollupModel.HealStagedPacks(staged, live).HealedFiles;
            CollectionAssert.AreEquivalent(
                new[] { "field/raiders.json", "hardware/governed_hardware.json", "quests/first_steps.json" },
                healed.ConvertAll(f => f.RepoPath));
            Assert.AreEqual(raidersMended, healed.Find(f => f.RepoPath == "field/raiders.json").NextDoc.ToPrettyJson());
            Assert.AreEqual(hardwareMended, healed.Find(f => f.RepoPath == "hardware/governed_hardware.json").NextDoc.ToPrettyJson());
            Assert.AreEqual(questMended, healed.Find(f => f.RepoPath == "quests/first_steps.json").NextDoc.ToPrettyJson());
        }

        // B-182: a clone renames entry ids and the references to them, and nothing else.
        [Test]
        public void CloneWithFreshEntryIds_RenamesOnlyEntryIdsAndReferencesToThem()
        {
            var shipped = ReadContent("tacsim", "content");
            var lane = Find(shipped, "lane/ceres_phobos.json");
            var clone = TacSimPackClonerModel.CloneWithFreshEntryIds(lane.CurrentDoc, lane.Id, lane.RepoPath, "outpost", "", null, null);
            var doc = clone.Result.Primary.Doc;
            CollectionAssert.IsEmpty(clone.Verification.CollidingEntryIds);
            Assert.AreEqual(lane.CurrentDoc["entries"].Count, doc["entries"].Count);
            var port = doc["entries"]["outpost_ceres_port"]["def"];
            var source = lane.CurrentDoc["entries"]["ceres_port"]["def"];
            Assert.AreEqual("outpost_ceres_freeport", port.Str("location"));
            Assert.AreEqual("outpost_ceres_aitken", port["routes"]["luna"][0].AsString());
            // Outside ids and organizations keep their names.
            Assert.AreEqual("ceres", port.Str("venue"));
            Assert.AreEqual(source.Str("area"), port.Str("area"));
            Assert.AreEqual(source["orgs"].ToJson(), port["orgs"].ToJson());

            var recipes = Find(shipped, "industry/recipes-v2.json");
            var copy = TacSimPackClonerModel.CloneWithFreshEntryIds(recipes.CurrentDoc, recipes.Id, recipes.RepoPath, "outpost", "", null, null)
                .Result.Primary.Doc["entries"].AsObject();
            var before = new List<string>();
            var afterDefs = new List<string>();
            foreach (var entry in recipes.CurrentDoc["entries"].AsObject()) before.Add(entry.Value.ToJson());
            foreach (var entry in copy)
            {
                StringAssert.StartsWith("outpost_", entry.Key);
                afterDefs.Add(entry.Value.ToJson());
            }
            CollectionAssert.AreEqual(before, afterDefs);
        }
    }
}
