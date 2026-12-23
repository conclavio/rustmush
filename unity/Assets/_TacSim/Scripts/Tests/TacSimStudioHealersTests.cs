// The rules of Q-53-21 for Heal All: it leaves the shipped content as it is, keeps a reference to
// something new in the same workspace, and writes only a field that the server refuses.
// The web's twin, `web/src/lib/content/healers.test.ts`, also presses each repair button on its own.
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

        internal static string ContentPath(string repoPath) => Path.Combine(Crates(), "tacsim", "content", repoPath);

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
        public void HealAll_FindsNothingToChangeInAnyShippedFile()
        {
            var shipped = ReadContent("tacsim", "content");
            var live = Live(shipped);
            var files = new List<StagedContentFile>(shipped);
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
        public void HealAll_MendsAQuestAndKeepsEachReferenceToSomethingNewInTheWorkspace()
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

            // Each of these names something new.
            var raiders = Find(shipped, "field/raiders.json");
            raiders.CurrentDoc["raiders"][0]["units"][0]["unit"] = JsonNode.FromString("tacsim.unit.silk_tank");
            var hardware = Find(shipped, "hardware/governed_hardware.json");
            hardware.CurrentDoc["entries"]["tacsim.hardware.catalogue"]["def"]["die_chain"][0][0]["good"] = JsonNode.FromString("belt_silk");
            var rounds = Find(shipped, "ammunition/ap_30.json").CurrentDoc["entries"];
            rounds["tacsim.ammunition.ap_35"] = rounds["tacsim.ammunition.ap_30"].Clone();
            var gun = Find(shipped, "weapons/autocannon_30.json");
            gun.CurrentDoc["entries"]["tacsim.weapon.autocannon_30"]["def"]["ammunition"] = JsonNode.FromString("tacsim.ammunition.ap_35");
            var mounts = Find(shipped, "space/mounts.json").CurrentDoc["entries"];
            mounts["tacsim.space_mount.new_laser"] = mounts["tacsim.space_mount.turret_laser"].Clone();
            var fits = Find(shipped, "space/fits.json");
            fits.CurrentDoc["entries"]["tacsim.space_fit.dray"]["def"]["mounts"][0]["mount"] = JsonNode.FromString("tacsim.space_mount.new_laser");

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

            staged.AddRange(new[]
            {
                goods, Staged("tacsim.pack.silk_tank", "units/silk_tank.json", unitDoc), raiders, hardware, gun, fits, quest,
                Find(shipped, "ammunition/ap_30.json"), Find(shipped, "space/mounts.json"),
            });
            var healed = TacSimWorkspaceQualityRollupModel.HealStagedPacks(staged, live).HealedFiles;
            CollectionAssert.AreEqual(new[] { "quests/first_steps.json" }, healed.ConvertAll(f => f.RepoPath));
            Assert.AreEqual(questMended, healed[0].NextDoc.ToPrettyJson());
        }

        [Test]
        public void HealAll_LeavesALegalButUnusualValueAndAnUnknownNameAsWritten()
        {
            var live = Live(ReadContent("tacsim", "content"));
            var noUnit = JsonNode.FromString("tacsim.unit.line_tnak");
            var edits = new List<(string repoPath, Action<JsonNode> change)>
            {
                ("market/goods.json", d =>
                {
                    foreach (var good in d["goods"].AsArray())
                        if (good.Str("id") == "metals") good["reference_major"] = JsonNode.FromLong(60);
                }),
                ("field/raiders.json", d => d["raiders"][0]["units"][0]["ore_kg"] = JsonNode.FromLong(900)),
                ("field/raiders.json", d => d["raiders"][0]["units"][0]["unit"] = noUnit),
                ("field/raiders.json", d => d["raiders"][1]["director"] = JsonNode.Null),
                ("proving/conduct.json", d => d["escort"] = noUnit),
                ("proving/scenarios.json", d => d["chassis"]["I"] = noUnit),
                ("space/picket_cast.json", d => d["raider"]["doctrine"] = JsonNode.FromString("belt_radier")),
                ("space/picket_cast.json", d => d["raider"]["unit"] = noUnit),
                ("sky/outer_bodies.json", d => d["entries"]["triton"]["def"]["parent"] = JsonNode.FromString("neptuen")),
                ("industry/hulls-v2.json", d => d["entries"]["dray"]["def"]["outputs"][0]["commodity"] = JsonNode.FromString("tacsim.hull_kit.drya")),
                ("industry/hulls-v2.json", d => d["entries"]["dray"]["def"]["inputs"][0]["commodity"] = JsonNode.FromString("structural_aloys")),
                ("industry/hulls-v2.json", d => d["entries"]["dray"]["def"]["work_units"] = JsonNode.FromLong(d["entries"]["dray"]["def"].Int("work_units", 0) + 7)),
                ("relays/service-v1.json", d => d["billing"]["governments"][0]["port"] = JsonNode.FromString("cers_port")),
                ("relays/service-v1.json", d => d["policy"]["burst_units"] = JsonNode.FromLong(9)),
                ("market/workshop_tariff.json", d => d["tariff"]["max_multiplier_permille"] = JsonNode.FromLong(2500)),
                ("relays/service-v1.json", d => d["billing"]["governments"] = JsonNode.NewArray()),
                ("sensors/thermal_mk1.json", d => d["entries"]["tacsim.sensor.thermal_mk1"]["def"]["max_attenuation"] = JsonNode.FromLong(0)),
                ("sensors/visual_mk1.json", d => d["entries"]["tacsim.sensor.visual_mk1"]["def"]["share_range_cells"] = JsonNode.FromLong(200)),
                ("sensors/visual_mk1.json", d => d["entries"]["tacsim.sensor.visual_mk1"]["def"]["signature"][0]["moving_permille"] = JsonNode.FromLong(10)),
                ("sensors/ecm_mk1.json", d => d["entries"]["tacsim.sensor.ecm_mk1"]["def"]["jamming"]["signature_permille"] = JsonNode.FromLong(990)),
                ("sensors/eccm_mk1.json", d => d["entries"]["tacsim.sensor.eccm_mk1"]["def"]["emission"]["signature_recovery_permille"] = JsonNode.FromLong(1000)),
                ("plants/plants.json", d => d["entries"]["tacsim.plant.light_mk1"]["def"]["mass_kg"] = JsonNode.FromLong(900)),
                ("plants/plants.json", d => d["entries"]["tacsim.plant.light_mk1"]["def"]["states"] = JsonNode.Parse(@"[""off"", ""online""]")),
                ("cores/cores.json", d => d["entries"]["tacsim.core.line"]["def"]["governed"] = JsonNode.FromBool(false)),
                ("ammunition/ap_30.json", d => d["entries"]["tacsim.ammunition.ap_30"]["def"]["penetration_class"] = JsonNode.FromString("frangible")),
                ("resolution.json", d =>
                {
                    var def = d["entries"]["tacsim.resolution.stock"]["def"];
                    def["p_min"] = JsonNode.FromLong(500);
                    def["p_max"] = JsonNode.FromLong(500);
                }),
                ("proving/scenarios.json", d => d["scenarios"][2]["mode"] = JsonNode.FromString("hodl")),
                ("sky/outer_bodies.json", d => d["entries"]["ceres_halo"]["def"]["outer_kind"] = JsonNode.FromString("asteroid_clutser")),
                ("sky/outer_bodies.json", d =>
                {
                    d["entries"]["ceres_halo"]["def"]["outer_kind"] = JsonNode.FromString("asteroid_clutser");
                    d["entries"]["ceres_halo"]["def"]["radius_km"] = JsonNode.FromLong(0);
                }),
                ("cores/cores.json", d => d["entries"]["tacsim.core.command"]["def"]["class"] = JsonNode.FromString("iii")),
                ("industry/hulls-v2.json", d => d["entries"]["dray"]["def"]["inputs"][0]["commodity"] = JsonNode.FromString(string.Empty)),
                ("sensors/eccm_mk1.json", d => d["entries"]["tacsim.sensor.eccm_mk1"]["def"]["emission"] = JsonNode.Parse(@"{ ""attenuation_recvery"": 40 }")),
                ("sensors/eccm_mk1.json", d => d["entries"]["tacsim.sensor.eccm_mk1"]["def"]["emission"] = JsonNode.Parse(@"{ ""band"": ""radar"" }")),
                // The heals of guns, fits and mounts put stock content here, so Heal All leaves these kinds out.
                ("weapons/cannon_105.json", d => d["entries"]["tacsim.weapon.cannon_105"]["def"]["ammunition"] = JsonNode.FromString("tacsim.ammunition.he_501")),
                ("space/fits.json", d => d["entries"]["tacsim.space_fit.dray"]["def"]["mounts"][0]["mount"] = JsonNode.FromString("tacsim.space_mount.turret_lazer")),
                ("space/mounts.json", d =>
                {
                    var def = d["entries"]["tacsim.space_mount.turret_laser"]["def"];
                    var laser = def["family"]["laser"].Clone();
                    laser["base_damage"] = JsonNode.FromLong(41);
                    def["family"] = JsonNode.NewObject();
                    def["family"]["lazer"] = laser;
                }),
                // No such section. The escort also has no drive, which is legal.
                ("units/tv_escort.json", d => d["entries"]["tacsim.unit.tv_escort"]["def"]["components"][0]["section"] = JsonNode.FromString("nose")),
            };
            foreach (var (repoPath, change) in edits)
            {
                var file = Find(ReadContent("tacsim", "content"), repoPath);
                change(file.CurrentDoc);
                Assert.AreNotEqual(file.BaselinePrettyJson, file.CurrentDoc.ToPrettyJson(), repoPath);
                CollectionAssert.IsEmpty(TacSimWorkspaceQualityRollupModel.HealStagedPacks(new[] { file }, live).HealedFiles, repoPath);
            }
        }

        // The packs that only a button of their own panel repairs.
        [Test]
        public void ARepairButton_LeavesALegalButUnusualValueAndAnUnknownNameAsWritten()
        {
            JsonNode Unit(JsonNode d) => d["entries"][FirstKey(d, "tacsim.unit.")]["def"];
            JsonNode Front(JsonNode d)
            {
                var facets = Unit(d)["facets"];
                for (int i = 0; i < facets.Count; i++)
                    if (facets[i].Str("band") == "front") return facets[i]["sections"];
                Assert.Fail("No front band.");
                return null;
            }
            JsonNode Consequence(JsonNode d, string kind)
            {
                foreach (var section in Unit(d)["sections"].AsArray())
                    foreach (var c in section["consequences"].AsArray() ?? new List<JsonNode>())
                        if (c.Str("kind") == kind) return c;
                Assert.Fail("No consequence " + kind);
                return null;
            }
            JsonNode Roads(JsonNode d) => d["entries"][FirstKey(d, "tacsim.arena.")]["def"]["waypoints"];
            JsonNode Catalogue(JsonNode d) => d["entries"]["tacsim.hardware.catalogue"]["def"];
            JsonNode S(string text) => JsonNode.FromString(text);
            JsonNode N(long value) => JsonNode.FromLong(value);

            void Rename(JsonNode node, string from, string to)
            {
                node[to] = node[from].Clone();
                node.RemoveKey(from);
            }

            JsonNode Vulnerability(JsonNode d)
            {
                Assert.IsFalse(TacSimUnitVulnerabilityModel.AnalyzeSurvivabilityProfile(d).NeedsHealing, "The button shows.");
                return TacSimUnitVulnerabilityModel.HealVulnerabilityIntegrity(d, out _);
            }
            JsonNode Loadout(JsonNode d) => TacSimUnitHardpointAuditModel.HealLoadout(d, out _);
            JsonNode Interior(JsonNode d) => TacSimShipInteriorAuditModel.HealInteriorFull(d, out _);
            JsonNode Graph(JsonNode d) => TacSimArenaRouteAuditModel.HealGraphAndSpawns(d, out _);
            JsonNode Hardware(JsonNode d) => TacSimHardwareRelayModel.RepairGovernedHardware(d, "tacsim.hardware.catalogue", out _);
            JsonNode Tool(JsonNode d) => TacSimResourceToolAuditModel.NormalizeToolSortieParams(d, out _);
            JsonNode Codes(JsonNode d) => TacSimResourceToolAuditModel.NormalizeResourceCodes(d, out _);
            JsonNode Station(JsonNode d) => TacSimStationReleaseGateModel.HealStationFull(d, null).Doc;

            var edits = new List<(string repoPath, Func<JsonNode, JsonNode> heal, Action<JsonNode> change)>
            {
                ("units/conduct_carrier.json", Vulnerability, d => { }),
                ("units/line_tank.json", Vulnerability, d => Front(d)[0]["section"] = S("huull")),
                ("units/line_tank.json", Vulnerability, d =>
                {
                    Front(d)[0]["section"] = S("huull");
                    for (int i = 0; i < Front(d).Count; i++) Front(d)[i]["weight"] = N(0);
                }),
                ("units/line_tank.json", Vulnerability, d =>
                {
                    for (int i = 0; i < Front(d).Count; i++) Rename(Front(d)[i], "weight", "wieght");
                }),
                ("units/line_tank.json", Vulnerability, d =>
                {
                    for (int i = 0; i < Front(d).Count; i++) Front(d)[i]["weight"] = N(0);
                    Front(d)[0].RemoveKey("weight");
                }),
                ("units/line_tank.json", Vulnerability, d =>
                {
                    var facets = Unit(d)["facets"];
                    for (int i = 0; i < facets.Count; i++)
                        if (facets[i].Str("band") == "front") Rename(facets[i], "sections", "sectoins");
                }),
                ("units/line_tank.json", Vulnerability, d =>
                {
                    var again = JsonNode.Parse(@"{ ""band"": ""front"", ""sections"": [{ ""wieght"": 5 }] }");
                    again["sections"][0]["section"] = Front(d)[0]["section"].Clone();
                    Unit(d)["facets"].Add(again);
                }),
                ("units/biped_mk1.json", Vulnerability, d => Consequence(d, "disable_motion_when_all_of")["sections"].AsArray()[0] = S("left_lge")),
                ("units/biped_mk1.json", Vulnerability, d => Consequence(d, "remove_weapons")["section"] = S("toros")),
                ("units/line_tank_laser.json", Loadout, d => Unit(d)["heat_max"] = N(8)),
                ("units/dray.json", Interior, d => Unit(d)["interior"]["exits"][1]["to"] = S("brdige")),
                ("units/dray.json", Interior, d => Unit(d)["interior"]["gauges"]["cargo"].AsArray()[0] = S("hodl")),
                ("units/dray.json", Interior, d => Unit(d)["interior"]["space"] = S("arilock")),
                ("units/dray.json", Interior, d => Unit(d)["interior"]["store"] = S("stowgae")),
                ("units/dray_p.json", Interior, d => Unit(d)["interior"]["bays"][0]["room"] = S("bya")),
                ("arenas/mars_canyon.json", Graph, d =>
                {
                    string last = Roads(d)["nodes"][Roads(d)["nodes"].Count - 1].Str("id");
                    Roads(d)["edges"].AsArray().RemoveAll(e => e[0].AsString() == last || e[1].AsString() == last);
                }),
                ("arenas/mars_canyon.json", Graph, d => Roads(d)["edges"][0].AsArray()[1] = S("ew_2480")),
                ("arenas/mars_canyon.json", Graph, d => Roads(d)["edges"].Add(Roads(d)["edges"][0].Clone())),
                ("hardware/governed_hardware.json", Hardware, d => Catalogue(d)["core_minor"] = JsonNode.Parse("[300000, 800000, 800000]")),
                ("hardware/governed_hardware.json", Hardware, d => Catalogue(d)["core_minor"].AsArray()[0] = N(2000)),
                ("hardware/governed_hardware.json", Hardware, d => Catalogue(d)["monthly_dies"] = JsonNode.Parse("[4, 16, 64]")),
                ("hardware/governed_hardware.json", Hardware, d => Catalogue(d)["die_chain"][0][0]["good"] = S(string.Empty)),
                ("hardware/governed_hardware.json", Hardware, d => Rename(Catalogue(d)["die_chain"][2][0], "units", "unit")),
                ("hardware/governed_hardware.json", Hardware, d => Catalogue(d)["die_chain"][2][0].RemoveKey("units")),
                ("hardware/governed_hardware.json", Hardware, d =>
                {
                    foreach (var line in Catalogue(d)["die_chain"][2].AsArray())
                    {
                        var good = line["good"];
                        var units = line["units"];
                        line.AsObject().Clear();
                        line["units"] = units;
                        line["good"] = good;
                    }
                }),
                ("tools/battery_mk1.json", Tool, d => d["role"]["battery"]["reserve_permille"] = N(300)),
                ("tools/battery_mk1.json", Tool, d => d["role"]["battery"]["bay_recharge_cu_per_ic_hour"] = N(10000)),
                ("resources.json", Codes, d => d["resources"][0]["code"] = S("ALLOYS")),
                ("resources.json", Codes, d => d["resources"][0]["code"] = d["resources"][1]["code"].Clone()),
                ("atlas/neighborhood.ceres_freeport.json", Station, d => d["entries"]["exit.c05_c16"]["def"]["to"] = S("room.c16_authorty")),
                ("atlas/neighborhood.ceres_freeport.json", Station, d => d["entries"]["exit.c05_c16"]["def"]["to"] = S("limbo")),
                ("atlas/neighborhood.ceres_freeport.json", Station, d => d["entries"]["exit.c05_c16"]["def"]["to"] = S("neighborhood.ceres_freeport.room.c16_authority")),
            };
            for (int i = 0; i < edits.Count; i++)
            {
                var (repoPath, heal, change) = edits[i];
                var doc = Find(ReadContent("tacsim", "content"), repoPath).CurrentDoc;
                change(doc);
                Assert.AreEqual(doc.ToPrettyJson(), heal(doc).ToPrettyJson(), $"{repoPath}, edit {i}");
            }
        }

        [Test]
        public void HealAll_AddsNoStockEntryToANewPackThatHoldsOne()
        {
            var live = Live(ReadContent("tacsim", "content"));
            var packs = new List<(string repoPath, string only)>
            {
                ("space/mounts.json", "tacsim.space_mount.twin_tubes"),
                ("plants/plants.json", "tacsim.plant.light_mk1"),
                ("cores/cores.json", "tacsim.core.line"),
                ("industry/hulls-v2.json", "dray"),
                ("sky/outer_bodies.json", "ceres_halo"),
            };
            foreach (var (repoPath, only) in packs)
            {
                var file = Find(ReadContent("tacsim", "content"), repoPath);
                Assert.IsTrue(file.CurrentDoc["entries"].ContainsKey(only), repoPath);
                var entry = file.CurrentDoc["entries"][only];
                file.CurrentDoc["entries"] = JsonNode.NewObject();
                file.CurrentDoc["entries"][only] = entry;
                CollectionAssert.IsEmpty(TacSimWorkspaceQualityRollupModel.HealStagedPacks(new[] { file }, live).HealedFiles, repoPath);
            }
        }

        [Test]
        public void HealAll_WritesOnlyTheFieldThatTheServerRefuses()
        {
            var live = Live(ReadContent("tacsim", "content"));
            var blank = JsonNode.FromString(string.Empty);
            var breaks = new List<(string repoPath, Func<JsonNode, JsonNode> holder, string key, JsonNode bad)>
            {
                // The givers of these two are in the quest's own pack, so npc_pack is not written.
                ("quests/guided_onboarding.json", d => d["entries"]["quest.guide_01_coop_enroll"]["def"]["checkpoints"][0], "id", blank),
                ("passengers/stickney.json", d => d["entries"]["quest.leila_second_reading"]["def"]["checkpoints"][0], "id", blank),
                ("ammunition/ap_30.json", d => d["entries"]["tacsim.ammunition.ap_30"]["def"], "damage", JsonNode.FromLong(0)),
                ("cores/cores.json", d => d["entries"]["tacsim.core.line"]["def"], "governed", JsonNode.FromString("yes")),
                ("plants/plants.json", d => d["entries"]["tacsim.plant.light_mk1"]["def"], "mass_kg", JsonNode.FromLong(0)),
                ("industry/hulls-v2.json", d => d["entries"]["dray"]["def"], "work_units", JsonNode.FromLong(0)),
                ("sensors/visual_mk1.json", d => d["entries"]["tacsim.sensor.visual_mk1"]["def"], "max_attenuation", JsonNode.FromLong(101)),
                ("relays/service-v1.json", d => d["policy"], "burst_units", JsonNode.FromLong(1)),
                ("proving/scenarios.json", d => d, "format", JsonNode.FromLong(2)),
                ("proving/scenarios.json", d => d["scenarios"][2], "mode", JsonNode.FromString(" hold ")),
                ("resolution.json", d => d["entries"]["tacsim.resolution.stock"]["def"], "p_max", JsonNode.FromLong(1200)),
                ("resolution.json", d => d["entries"]["tacsim.resolution.stock"]["def"], "p_min", JsonNode.FromLong(1200)),
                ("resolution.json", d => d["entries"]["tacsim.resolution.stock"]["def"], "hit_curve", JsonNode.Parse("[[0, -5], [1000, 350]]")),
            };
            foreach (var (repoPath, holder, key, bad) in breaks)
            {
                var file = Find(ReadContent("tacsim", "content"), repoPath);
                holder(file.CurrentDoc)[key] = bad;
                string broken = file.CurrentDoc.ToPrettyJson();
                var healed = TacSimWorkspaceQualityRollupModel.HealStagedPacks(new[] { file }, live).HealedFiles;
                Assert.AreEqual(1, healed.Count, repoPath);
                Assert.AreNotEqual(bad.ToJson(), holder(healed[0].NextDoc)[key].ToJson(), repoPath);
                holder(healed[0].NextDoc)[key] = bad;
                Assert.AreEqual(broken, healed[0].NextDoc.ToPrettyJson(), repoPath);
            }
        }

        [Test]
        public void HealAll_LeavesAHitCurveThatIsOutOfOrderOrTooShortToTheAuthor()
        {
            var live = Live(ReadContent("tacsim", "content"));
            foreach (string curve in new[]
            {
                "[[0,0],[250,500],[500,150],[1000,350]]",
                "[[0,0],[250,50],[50,150],[1000,350]]",
                "[[0,0],[250,1500],[500,150],[1000,350]]",
                "[[0,0]]",
            })
            {
                var file = Find(ReadContent("tacsim", "content"), "resolution.json");
                var def = file.CurrentDoc["entries"]["tacsim.resolution.stock"]["def"];
                def["hit_curve"] = JsonNode.Parse(curve);
                var report = TacSimBallisticsPowerModel.AnalyzePackReadiness(file.CurrentDoc);
                Assert.AreEqual((1, 0), (report.TotalErrors, report.AutoFixableCount), curve);
                CollectionAssert.IsEmpty(TacSimWorkspaceQualityRollupModel.HealStagedPacks(new[] { file }, live).HealedFiles, curve);

                // A second fault that has a mend does not take the curve along.
                def["p_max"] = JsonNode.FromLong(1200);
                var healed = TacSimWorkspaceQualityRollupModel.HealStagedPacks(new[] { file }, live).HealedFiles;
                Assert.AreEqual(1, healed.Count, curve);
                var after = healed[0].NextDoc["entries"]["tacsim.resolution.stock"]["def"];
                Assert.AreEqual((1000, curve), (after.Int("p_max", -1), after["hit_curve"].ToJson()));
            }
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

        [Test]
        public void ClonedQuests_FollowEachOtherAndNotTheSourcePack()
        {
            var chain = Find(ReadContent("tacsim", "content"), "quests/guided_onboarding.json");
            Assert.AreEqual(6, PrerequisiteQuests(chain.CurrentDoc).Count);
            var clones = new List<(string id, JsonNode doc)>();
            var single = TacSimPackClonerModel.CloneWithFreshEntryIds(chain.CurrentDoc, chain.Id, chain.RepoPath, "outpost").Result.Primary;
            clones.Add((single.Id, single.Doc));
            var batch = TacSimPackClonerModel.CloneVariantFamilyBatch(
                chain.CurrentDoc, chain.Id, chain.RepoPath, TacSimPackClonerModel.ParseVariantFamilySpecs("east, west"));
            foreach (var variant in batch.Variants) clones.Add((variant.WizardFile.Id, variant.WizardFile.Doc));
            Assert.AreEqual(3, clones.Count);
            foreach (var (id, doc) in clones)
            {
                var links = PrerequisiteQuests(doc);
                Assert.AreEqual(6, links.Count);
                foreach (string link in links)
                {
                    StringAssert.StartsWith(id + "/", link);
                    Assert.IsTrue(doc["entries"].ContainsKey(link.Substring(id.Length + 1)), link);
                }
            }
        }

        private static List<string> PrerequisiteQuests(JsonNode doc)
        {
            var links = new List<string>();
            foreach (var entry in doc["entries"].AsObject().Values)
            {
                var done = entry["def"]["prerequisite"]["completed"];
                if (done.IsObject) links.Add(done.Str("quest"));
            }
            return links;
        }
    }
}
