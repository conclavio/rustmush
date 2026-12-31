// Holds what Unity's studio tools write to the golden files that the web test
// `studio-preset-goldens.test.ts` writes in `crates/tacsim/tests/support/studio_presets/` and that the
// Rust module `studio_presets` runs through the server's own Check and Publish.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStudioPresetGoldenTests
    {
        /// <summary>Compare each case of a tool with what <paramref name="build"/> makes of the shipped file.</summary>
        private static void Holds(string tool, Func<string, JsonNode, JsonNode> build)
        {
            var cases = TacSimContentWizardGoldenTests.Read("tests", "support", "studio_presets", tool + ".json")["cases"].AsArray();
            Assert.IsNotEmpty(cases);
            foreach (var one in cases)
            {
                var file = one["files"][0];
                string path = file.Str("repo_path");
                var made = build(one.Str("name"), TacSimContentWizardGoldenTests.Read(("content/" + path).Split('/')));
                TacSimContentWizardGoldenTests.AssertSame(TacSimContentWizardGoldenTests.Whole(file), made, tool + " " + one.Str("name"));
            }
        }

        [Test]
        public void TradeLeg() => Holds("trade_leg", (name, lane) =>
        {
            JsonNode Leg(string good, double ask, double bid, string seller = null, string buyer = null)
            {
                var doc = TacSimCorridorVoyageModel.UpsertCorridorTradeLeg(
                    lane, "ceres_port", "stickney_port", good, ask, bid, out string refusal,
                    buyVendorOrg: seller, sellVendorOrg: buyer);
                Assert.IsNull(refusal);
                return doc;
            }
            switch (name)
            {
                case "first_vendors": return Leg("carbon_feedstock", 9.55, 14.2);
                case "named_vendors": return Leg("metals", 210, 285, "coop", "stickney_yards");
                default: return Leg("metals", 180.55, 243);
            }
        });

        [Test]
        public void ComponentPresets() => Holds("component_presets", (name, doc) =>
        {
            string kind = name.Split(' ')[0], preset = name.Split(' ')[1];
            string first = string.Empty;
            if (doc["entries"].IsObject)
                foreach (var entry in doc["entries"].AsObject()) { first = entry.Key; break; }
            switch (kind)
            {
                case "ammunition": return TacSimBallisticsPowerModel.ApplyAmmunitionPreset(doc, first, preset);
                case "core": return TacSimBallisticsPowerModel.ApplyComputeCorePreset(doc, first, preset);
                case "plant": return TacSimBallisticsPowerModel.ApplyPowerPlantPreset(doc, first, preset);
                case "curve": return TacSimBallisticsPowerModel.ApplyResolutionCurvePreset(doc, first, preset);
                case "sensor": return TacSimSensorEwMatrixModel.ApplySensorEwPreset(doc, first, preset);
                case "mount": return TacSimSpaceMountBallisticsModel.ApplySpaceMountPreset(doc, "tacsim.space_mount." + preset, preset);
                case "fit": return TacSimSpaceFitAuditModel.ApplySpaceFitPreset(doc, first, preset);
                case "good": return TacSimGoodsAuditModel.StampGoodPreset(doc, preset, out _);
                case "tool": return TacSimResourceToolAuditModel.ApplyMiningToolPreset(doc, preset);
                case "recipe": return TacSimIndustryAuditModel.StampIndustryRecipePreset(doc, preset, out _);
                case "hull": return TacSimHullLayupAuditModel.StampHullLayupPreset(doc, preset, out _);
                case "tariff": return TacSimWorkshopCabAuditModel.ApplyWorkshopTariffPreset(doc, preset);
                case "cores": return TacSimHardwareRelayModel.ApplyGovernedHardwarePreset(doc, "tacsim.hardware.catalogue", preset);
                case "arena": return TacSimArenaStudioModel.ApplyScenarioPreset(doc, preset);
                default: throw new ArgumentException(name);
            }
        });

        [Test]
        public void Raiders() => Holds("raiders", (name, table) =>
        {
            if (name == "healed")
            {
                var broken = table.Clone();
                broken["raiders"][1]["organization"] = JsonNode.FromString("Skulk Syndicate");
                broken["raiders"][1]["director"]["threat"] = JsonNode.FromLong(0);
                broken["raiders"][1]["director"]["cooldown_ic_s"] = JsonNode.FromLong(-60);
                broken["raiders"][1]["carrier"]["ramp"] = JsonNode.Parse("[60, 20]");
                return TacSimEncounterStudioModel.HealEncounterSuite(broken, "raiders_table").Doc;
            }
            var doc = TacSimEncounterStudioModel.DuplicateRaiderParty(table, 1, out _, out _);
            foreach (string preset in new[] { "scout_probe", "armored_picket", "convoy_ambush", "heavy_siege_line", "scout_probe" })
                doc = TacSimEncounterStudioModel.AddRaiderWaveFromPreset(doc, preset, null, out _, out _);
            return doc;
        });

        [Test]
        public void ProvingScenarios() => Holds("proving_scenarios", (name, table) =>
        {
            if (name == "mode") return TacSimEncounterStudioModel.UpdateProvingScenarioMode(table, 1, "hold");
            var two = TacSimEncounterStudioModel.MutateScenarioSpawn(table, 1, "red", true, 104, 97);
            two = TacSimEncounterStudioModel.MutateScenarioSpawn(two, 1, "red", true, 105, 97);
            return TacSimEncounterStudioModel.HealEncounterSuite(two, "proving_scenarios").Doc;
        });

        [Test]
        public void PicketCast() => Holds("picket_cast", (name, cast) =>
        {
            if (name.StartsWith("preset "))
                return TacSimEncounterStudioModel.ApplyPicketEngagementPreset(cast, name.Substring(7));
            // This client has no box for a doctrine: its heal pins the digest of the text.
            var next = cast.Clone();
            next["raider"]["doctrine"] = JsonNode.FromString("interdictor_patrol");
            var sources = new Dictionary<string, string>
            {
                ["interdictor_patrol"] = TacSimContentWizardGoldenTests.ReadText("content", "minds", "interdictor_patrol.rhai"),
            };
            return TacSimEncounterStudioModel.HealEncounterSuite(next, "picket_cast", null, sources).Doc;
        });

        [Test]
        public void ProvingConduct() => Holds("proving_conduct", (name, conduct) =>
        {
            var heavy = conduct.Clone();
            heavy["escort"] = JsonNode.FromString("tacsim.unit.heavy_mk1");
            heavy["maximum_ms"] = JsonNode.FromLong(180000);
            heavy["seeds"] = JsonNode.Parse("[2350]");
            heavy["escort_cases"] = conduct["cases"].Clone();
            heavy["cargo"]["commodity"] = JsonNode.FromString("structural_alloys");
            heavy["cargo"]["quantity"] = JsonNode.FromLong(2);
            return name == "healed"
                ? TacSimRelayConductModel.HealSuite(heavy, "proving_conduct").Doc
                : TacSimRelayConductModel.ApplyStandardConvoy(heavy);
        });

        [Test]
        public void RelayService() => Holds("relay_service", (name, relay) =>
        {
            if (name != "healed") return TacSimRelayConductModel.ApplyRelayServicePreset(relay, name.Substring(7));
            var broken = relay.Clone();
            broken["policy"]["burst_units"] = JsonNode.FromLong(4);
            broken["policy"]["window_start_s"] = JsonNode.FromLong(86000);
            broken["policy"]["deferred_min_s"] = JsonNode.FromLong(-1);
            broken["retail"]["priority_minor"] = JsonNode.FromLong(100);
            return TacSimRelayConductModel.HealSuite(broken, "relay_service").Doc;
        });

        /// <summary>The parts of the server's catalog that a move to another port reads.</summary>
        private static ContentStudioCatalog ShippedCatalog()
        {
            var catalog = ContentStudioCatalog.Empty();
            foreach (var kv in TacSimStationTestGround.Shipped("lane/ceres_phobos.json")["entries"].AsObject())
            {
                if (kv.Value.Str("kind") != "port") continue;
                string area = kv.Value["def"].Str("area");
                catalog.Ports.Add(new StudioPortEntry { Id = kv.Key, Venue = kv.Value["def"].Str("venue"), Area = area });
                var atlas = TacSimStationTestGround.Shipped("atlas/" + area + ".json");
                catalog.Packs.Add(new StudioPackSummary { Id = area, Version = atlas["manifest"].Int("version") });
                var station = new StudioStationEntry { PackId = area };
                foreach (var entry in atlas["entries"].AsObject())
                    if (entry.Value.Str("kind") == "room") station.Rooms.Add(new StudioRoomEntry { Id = entry.Key });
                catalog.Stations.Add(station);
            }
            return catalog;
        }

        [Test]
        public void People()
        {
            var catalog = ShippedCatalog();
            foreach (var one in TacSimContentWizardGoldenTests.Read("tests", "support", "studio_presets", "people.json")["cases"].AsArray())
            {
                bool moved = one.Str("name") == "moved";
                foreach (var file in one["files"].AsArray())
                {
                    var doc = TacSimStationTestGround.Shipped(file.Str("repo_path"));
                    foreach (var npc in TacSimContentStudioModel.ExtractNpcModels(doc))
                    {
                        if (!moved) npc.Persona += " Keeps a spare seal.";
                        else if (npc.Role != "station")
                        {
                            // Only this client also renames the `port_` tag of the person.
                            var tags = new List<string>(npc.Tags);
                            string at = npc.CrewTerms != null ? npc.CrewTerms.Port : npc.PassengerTerms.Origin;
                            TacSimContentStudioModel.RelocateNpcToPort(npc, at == "ceres" ? "stickney_port" : "ceres_port", catalog);
                            npc.Tags.Clear();
                            npc.Tags.AddRange(tags);
                        }
                        doc = TacSimContentStudioModel.ApplyNpcModelToDoc(doc, npc, catalog);
                    }
                    foreach (var quest in TacSimContentStudioModel.ExtractQuestModels(doc))
                    {
                        if (moved) continue;
                        quest.Title += " again";
                        quest.Checkpoints[0].Title += " again";
                        doc = TacSimContentStudioModel.ApplyQuestModelToDoc(doc, quest, catalog);
                    }
                    TacSimContentWizardGoldenTests.AssertSame(
                        TacSimContentWizardGoldenTests.Whole(file), doc, one.Str("name") + " " + file.Str("repo_path"));
                }
            }
        }

        [Test]
        public void StarterMinds()
        {
            foreach (var mind in TacSimContentWizardGoldenTests.Read("tests", "support", "studio_presets", "starter_minds.json")["minds"].AsArray())
                Assert.AreEqual(mind.Str("source"), TacSimMindScriptModel.BuildStarterTemplate(mind.Str("kind")), mind.Str("kind"));
        }

        [Test]
        public void OuterBodies() => Holds("outer_bodies", (name, sky) =>
        {
            string[] step = name.Split(' ');
            switch (step[0])
            {
                case "preset": return TacSimOuterBodiesModel.StampOuterBodyPreset(sky, step[1], out _);
                case "add": return TacSimOuterBodiesModel.AddOuterBody(sky, out _, "", step[1]);
                case "duplicate": return TacSimOuterBodiesModel.DuplicateOuterBody(sky, step[1], out _);
                default:
                    return TacSimOuterBodiesModel.UpdateOuterBodyMetadata(
                        sky, step[1], orbitAu: 2.7, phaseDegAtEpoch: 50.0, recalcKeplerPeriod: true);
            }
        });
    }
}
