// Pure DOM-free C# parity Content Creation Wizards for Stations (+ companion Cast NPCs),
// Ships & Combat Units, and Components/Recipes (Content Studio PR 11).
using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;

namespace TacSim.UI
{
    public sealed class WizardGeneratedFile
    {
        public string Id = string.Empty;
        public string RepoPath = string.Empty;
        public ContentStudioTab Tab;
        public JsonNode Doc;
        public string RegistrationSnippet = string.Empty;
    }

    public sealed class WizardResult
    {
        public WizardGeneratedFile Primary;
        public readonly List<WizardGeneratedFile> Companions = new List<WizardGeneratedFile>();
        public string Summary = string.Empty;
    }

    public static class TacSimContentWizardModel
    {
        public static string SanitizeSlug(string raw, string fallback = "custom_entry")
        {
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            var sb = new StringBuilder();
            bool prevUnderscore = false;
            string trimmed = raw.Trim().ToLowerInvariant();
            for (int i = 0; i < trimmed.Length; i++)
            {
                char ch = trimmed[i];
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                    prevUnderscore = false;
                }
                else if (!prevUnderscore && sb.Length > 0)
                {
                    sb.Append('_');
                    prevUnderscore = true;
                }
            }
            string s = sb.ToString().Trim('_');
            return string.IsNullOrEmpty(s) ? fallback : s;
        }

        public static WizardResult BuildNewStationDraft(
            string rawSlug,
            string rawName,
            string archetype = "orbital_hub",
            int decks = 2,
            bool includeStarterCast = true)
        {
            string slug = SanitizeSlug(rawSlug, "new_station");
            string stationName = string.IsNullOrWhiteSpace(rawName) ? slug : rawName.Trim();
            int deckCount = Math.Max(1, Math.Min(3, decks));
            string packId = "neighborhood." + slug;
            string repoPath = "atlas/neighborhood." + slug + ".json";
            string structureId = "structure." + slug + "_hub";

            var floors = JsonNode.NewArray();
            string[] deckNames = { "Docking Concourse", "Public Exchange Deck", "Command & Registry" };
            for (int d = 0; d < deckCount; d++)
            {
                var fl = JsonNode.NewObject();
                fl["index"] = JsonNode.FromLong(d);
                fl["name"] = JsonNode.FromString(d < deckNames.Length ? deckNames[d] : $"Deck {d + 1}");
                fl["z_offset_m"] = JsonNode.FromLong(d * 5L);
                fl["height_m"] = JsonNode.FromDouble(4.5);
                floors.Add(fl);
            }

            var entries = JsonNode.NewObject();
            var strDef = JsonNode.NewObject();
            strDef["name"] = JsonNode.FromString(stationName);
            strDef["setting"] = JsonNode.FromString(archetype == "mining_outpost" ? "surface" : "station");
            strDef["floors"] = floors;
            var strEntry = JsonNode.NewObject();
            strEntry["kind"] = JsonNode.FromString("structure");
            strEntry["def"] = strDef;
            entries[structureId] = strEntry;

            var firstRoomPerDeck = new List<string>();
            for (int d = 0; d < deckCount; d++)
            {
                var specs = d == 0
                    ? new[] { ("berth", stationName + " Berth", "circulation", 100, 100, 130, 125), ("concourse", stationName + " Concourse", "circulation", 135, 100, 170, 125), ("exchange", stationName + " Storefront", "indoor", 175, 100, 205, 125) }
                    : new[] { ($"deck{d}_gallery", $"Deck {d + 1} Gallery", "circulation", 135, 100, 170, 125), ($"deck{d}_ops", $"Deck {d + 1} Operations", "indoor", 175, 100, 205, 125) };

                string prevRoom = null;
                for (int i = 0; i < specs.Length; i++)
                {
                    var sp = specs[i];
                    string rid = $"room.{slug}_{sp.Item1}";
                    if (i == 0) firstRoomPerDeck.Add(rid);

                    var rDef = JsonNode.NewObject();
                    rDef["name"] = JsonNode.FromString(sp.Item2);
                    rDef["kind"] = JsonNode.FromString(sp.Item3);
                    rDef["structure"] = JsonNode.FromString(structureId);
                    rDef["floor"] = JsonNode.FromLong(d);
                    var fp = JsonNode.NewObject();
                    var rect = JsonNode.NewArray();
                    var p0 = JsonNode.NewArray(); p0.Add(JsonNode.FromLong(sp.Item4)); p0.Add(JsonNode.FromLong(sp.Item5));
                    var p1 = JsonNode.NewArray(); p1.Add(JsonNode.FromLong(sp.Item6)); p1.Add(JsonNode.FromLong(sp.Item7));
                    rect.Add(p0); rect.Add(p1);
                    fp["rect"] = rect;
                    rDef["footprint"] = fp;
                    rDef["short_desc"] = JsonNode.FromString($"{sp.Item2} aboard {stationName}.");
                    rDef["desc"] = JsonNode.FromString($"{sp.Item2} inside {stationName}.");
                    var det = JsonNode.NewObject();
                    det["board"] = JsonNode.FromString($"Status board for {stationName}.");
                    rDef["details"] = det;

                    var rEnt = JsonNode.NewObject();
                    rEnt["kind"] = JsonNode.FromString("room");
                    rEnt["def"] = rDef;
                    entries[rid] = rEnt;

                    if (!string.IsNullOrEmpty(prevRoom))
                    {
                        AddExit(entries, $"exit.{prevRoom.Replace("room.", "")}_to_{sp.Item1}", prevRoom, rid, "east", "door", null);
                        AddExit(entries, $"exit.{sp.Item1}_to_{prevRoom.Replace("room.", "")}", rid, prevRoom, "west", "door", null);
                    }
                    prevRoom = rid;
                }

                if (d > 0)
                {
                    string lo = firstRoomPerDeck[d - 1];
                    string hi = firstRoomPerDeck[d];
                    AddExit(entries, $"exit.lift_{d - 1}_to_{d}", lo, hi, "up", "lift", 5.0);
                    AddExit(entries, $"exit.lift_{d}_to_{d - 1}", hi, lo, "down", "lift", -5.0);
                }
            }

            string storefrontRoom = $"room.{slug}_exchange";
            var itemDef = JsonNode.NewObject();
            itemDef["name"] = JsonNode.FromString($"{stationName} Exchange Manifold");
            itemDef["room"] = JsonNode.FromString(storefrontRoom);
            itemDef["desc"] = JsonNode.FromString($"Public trade terminal serving {stationName}.");
            var itemEnt = JsonNode.NewObject();
            itemEnt["kind"] = JsonNode.FromString("item");
            itemEnt["def"] = itemDef;
            entries[$"item.{slug}_manifold"] = itemEnt;

            var doc = BuildPackEnvelope(packId, "neighborhood", entries);
            var res = new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = packId,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Stations,
                    Doc = doc,
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(packId, repoPath),
                },
                Summary = $"Generated {deckCount}-deck {archetype} station {stationName} ({repoPath}).",
            };

            if (includeStarterCast)
            {
                string castId = "tacsim.cast." + slug;
                string castPath = "cast/" + slug + ".json";
                var castEntries = JsonNode.NewObject();
                var npcDef = JsonNode.NewObject();
                npcDef["name"] = JsonNode.FromString($"{stationName} Dockmaster");
                npcDef["tier"] = JsonNode.FromString("major");
                npcDef["room_pack"] = JsonNode.FromString(packId);
                npcDef["room"] = JsonNode.FromString(firstRoomPerDeck[0]);
                var prof = JsonNode.NewObject();
                prof["persona"] = JsonNode.FromString($"Calm berthing officer managing traffic at {stationName}.");
                prof["background"] = JsonNode.FromString($"Ten years overseeing manifests at {stationName}.");
                prof["speech_style"] = JsonNode.FromString("Crisp and practical.");
                npcDef["profile"] = prof;
                var npcEnt = JsonNode.NewObject();
                npcEnt["kind"] = JsonNode.FromString("npc");
                npcEnt["def"] = npcDef;
                castEntries[$"npc.{slug}_dockmaster"] = npcEnt;

                res.Companions.Add(new WizardGeneratedFile
                {
                    Id = castId,
                    RepoPath = castPath,
                    Tab = ContentStudioTab.Npcs,
                    Doc = BuildPackEnvelope(castId, "campaign_seed", castEntries),
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(castId, castPath),
                });
            }

            return res;
        }

        public static WizardResult BuildNewUnitDraft(string rawSlug, string rawLabel, string archetype = "corvette")
        {
            string slug = SanitizeSlug(rawSlug, "custom_unit");
            string label = string.IsNullOrWhiteSpace(rawLabel) ? slug : rawLabel.Trim();
            string packId = "tacsim.pack." + slug;
            string repoPath = "units/" + slug + ".json";
            string unitId = "tacsim.unit." + slug;

            bool isShip = archetype == "bulk_hauler" || archetype == "corvette";
            string unitClass = archetype == "bulk_hauler" ? "hauler" : (archetype == "corvette" ? "capital" : (archetype == "assault_biped" ? "walker" : "armour"));

            var sections = JsonNode.NewArray();
            if (isShip)
            {
                sections.Add(MakeSection("bow", archetype == "corvette" ? 180 : 90, archetype == "corvette" ? 420 : 280));
                sections.Add(MakeSection("midships", archetype == "corvette" ? 160 : 80, archetype == "corvette" ? 560 : 420));
                sections.Add(MakeSection("stern", archetype == "corvette" ? 130 : 60, archetype == "corvette" ? 380 : 260));
            }
            else
            {
                sections.Add(MakeSection("hull", 140, 180));
                sections.Add(MakeSection("turret", 150, 120));
            }

            var comps = JsonNode.NewArray();
            comps.Add(MakeComponent("primary_weapon", isShip ? "bow" : "turret", "weapon", "weapon", "tacsim.weapon.cannon_105"));
            comps.Add(MakeComponent("main_sensor", isShip ? "bow" : "turret", "sensor", "sensor", "tacsim.sensor.visual_mk1"));
            comps.Add(MakeComponent("core_unit", isShip ? "midships" : "hull", "core", "core", "tacsim.core.class_1"));
            comps.Add(MakeComponent("power_plant", isShip ? "stern" : "hull", "plant", "plant", isShip ? "tacsim.plant.capital_mk1" : "tacsim.plant.vehicle_mk1"));

            var def = JsonNode.NewObject();
            def["label"] = JsonNode.FromString(label);
            def["class"] = JsonNode.FromString(unitClass);
            def["sensor_height_cm"] = JsonNode.FromLong(isShip ? 400L : 180L);
            def["sections"] = sections;
            def["components"] = comps;

            if (isShip)
            {
                var logi = JsonNode.NewObject();
                logi["dry_mass_t"] = JsonNode.FromDouble(archetype == "corvette" ? 240.0 : 140.0);
                logi["propellant_t"] = JsonNode.FromDouble(archetype == "corvette" ? 120.0 : 80.0);
                var flip = JsonNode.NewObject();
                flip["accel_mg"] = JsonNode.FromDouble(archetype == "corvette" ? 1200.0 : 500.0);
                flip["exhaust_kms"] = JsonNode.FromDouble(archetype == "corvette" ? 450.0 : 320.0);
                flip["landing_accel_mg"] = JsonNode.FromDouble(400.0);
                var law = JsonNode.NewObject(); law["flip"] = flip;
                var drive = JsonNode.NewObject(); drive["law"] = law;
                logi["drive"] = drive;
                def["logistics"] = logi;

                var interior = JsonNode.NewObject();
                var rooms = JsonNode.NewArray();
                rooms.Add(MakeInteriorRoom("bridge", "Bridge"));
                rooms.Add(MakeInteriorRoom("deck", "Main Deck"));
                rooms.Add(MakeInteriorRoom("engineering", "Engineering"));
                var exits = JsonNode.NewArray();
                exits.Add(MakeInteriorExit("bridge", "deck"));
                exits.Add(MakeInteriorExit("deck", "bridge"));
                exits.Add(MakeInteriorExit("deck", "engineering"));
                exits.Add(MakeInteriorExit("engineering", "deck"));
                interior["rooms"] = rooms;
                interior["exits"] = exits;
                def["interior"] = interior;
            }

            var entries = JsonNode.NewObject();
            var uEnt = JsonNode.NewObject();
            uEnt["kind"] = JsonNode.FromString("unit");
            uEnt["def"] = def;
            entries[unitId] = uEnt;

            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = packId,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Units,
                    Doc = BuildPackEnvelope(packId, "rules_definition", entries),
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(packId, repoPath),
                },
                Summary = $"Generated {archetype} design {label} ({repoPath}).",
            };
        }

        public static WizardResult BuildNewComponentDraft(string rawSlug, string rawLabel, string archetype = "weapon")
        {
            string slug = SanitizeSlug(rawSlug, "custom_component");
            string label = string.IsNullOrWhiteSpace(rawLabel) ? slug : rawLabel.Trim();
            string packId = "tacsim.pack." + slug;
            string repoPath = archetype == "recipe" ? $"industry/{slug}.json" : $"weapons/{slug}.json";
            var entries = JsonNode.NewObject();
            var ent = JsonNode.NewObject();
            var def = JsonNode.NewObject();
            def["label"] = JsonNode.FromString(label);

            if (archetype == "recipe")
            {
                ent["kind"] = JsonNode.FromString("recipe");
                var ins = JsonNode.NewArray();
                var l1 = JsonNode.NewObject(); l1["commodity"] = JsonNode.FromString("structural_alloys"); l1["units"] = JsonNode.FromLong(4); ins.Add(l1);
                var outs = JsonNode.NewArray();
                var l2 = JsonNode.NewObject(); l2["commodity"] = JsonNode.FromString("industrial_parts"); l2["units"] = JsonNode.FromLong(4); outs.Add(l2);
                def["inputs"] = ins;
                def["outputs"] = outs;
                def["work_units"] = JsonNode.FromLong(6);
                def["output_lots"] = JsonNode.FromString("pooled");
                ent["def"] = def;
                entries[slug] = ent;
            }
            else
            {
                ent["kind"] = JsonNode.FromString("weapon");
                def["delivery"] = JsonNode.FromString("direct");
                def["cycle_ms"] = JsonNode.FromLong(8000);
                def["burst_rounds"] = JsonNode.FromLong(1);
                def["muzzle_speed_cms"] = JsonNode.FromLong(110000);
                def["heat_per_shot"] = JsonNode.FromLong(0);
                var bands = JsonNode.NewArray();
                var b1 = JsonNode.NewObject(); b1["max_range_cm"] = JsonNode.FromLong(120000); b1["dispersion_mrad"] = JsonNode.FromLong(3); bands.Add(b1);
                var b2 = JsonNode.NewObject(); b2["max_range_cm"] = JsonNode.FromLong(240000); b2["dispersion_mrad"] = JsonNode.FromLong(6); bands.Add(b2);
                def["bands"] = bands;
                ent["def"] = def;
                entries["tacsim.weapon." + slug] = ent;
            }

            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = packId,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Components,
                    Doc = BuildPackEnvelope(packId, "rules_definition", entries),
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(packId, repoPath),
                },
                Summary = $"Generated {archetype} pack {label} ({repoPath}).",
            };
        }

        private static JsonNode BuildPackEnvelope(string packId, string kind, JsonNode entries)
        {
            var root = JsonNode.NewObject();
            var manifest = JsonNode.NewObject();
            manifest["id"] = JsonNode.FromString(packId);
            manifest["version"] = JsonNode.FromLong(1);
            manifest["kind"] = JsonNode.FromString(kind);
            manifest["requires"] = JsonNode.NewArray();
            root["manifest"] = manifest;
            root["entries"] = entries;
            return root;
        }

        private static void AddExit(JsonNode entries, string id, string from, string to, string name, string mode, double? dzM)
        {
            var d = JsonNode.NewObject();
            d["from"] = JsonNode.FromString(from);
            d["to"] = JsonNode.FromString(to);
            var names = JsonNode.NewArray(); names.Add(JsonNode.FromString(name));
            d["names"] = names;
            d["portal_mode"] = JsonNode.FromString(mode);
            if (dzM.HasValue) d["dz_m"] = JsonNode.FromDouble(dzM.Value);
            var e = JsonNode.NewObject();
            e["kind"] = JsonNode.FromString("exit");
            e["def"] = d;
            entries[id] = e;
        }

        private static JsonNode MakeSection(string id, int frontArmor, int internals)
        {
            var sec = JsonNode.NewObject();
            sec["id"] = JsonNode.FromString(id);
            sec["internals"] = JsonNode.FromLong(internals);
            var facets = JsonNode.NewArray();
            var f1 = JsonNode.NewObject(); f1["id"] = JsonNode.FromString("front"); f1["armor"] = JsonNode.FromLong(frontArmor); facets.Add(f1);
            var f2 = JsonNode.NewObject(); f2["id"] = JsonNode.FromString("side"); f2["armor"] = JsonNode.FromLong(Math.Max(10, frontArmor * 7 / 10)); facets.Add(f2);
            sec["facets"] = facets;
            sec["consequences"] = JsonNode.NewArray();
            return sec;
        }

        private static JsonNode MakeComponent(string id, string section, string kind, string refKey, string refVal)
        {
            var c = JsonNode.NewObject();
            c["id"] = JsonNode.FromString(id);
            c["section"] = JsonNode.FromString(section);
            var role = JsonNode.NewObject();
            role["kind"] = JsonNode.FromString(kind);
            role[refKey] = JsonNode.FromString(refVal);
            c["role"] = role;
            return c;
        }

        private static JsonNode MakeInteriorRoom(string id, string name)
        {
            var r = JsonNode.NewObject();
            r["id"] = JsonNode.FromString(id);
            r["name"] = JsonNode.FromString(name);
            r["kind"] = JsonNode.FromString("walkable");
            return r;
        }

        private static JsonNode MakeInteriorExit(string from, string to)
        {
            var e = JsonNode.NewObject();
            e["from"] = JsonNode.FromString(from);
            e["to"] = JsonNode.FromString(to);
            return e;
        }
    }
}
