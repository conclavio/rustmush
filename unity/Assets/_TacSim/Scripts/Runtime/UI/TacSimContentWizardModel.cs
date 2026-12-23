// Pure DOM-free C# parity Content Creation Wizards for Stations (+ companion Cast NPCs &
// optional Region Biome pack), Ships & Combat Units, and Components/Recipes.
// Generates JSON ready to edit visually and stage into a source-tree PR. The default output of
// every offered wizard is held to the golden files in
// `crates/tacsim/tests/support/studio_wizards/`, which pass the server's own Check.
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
        /// <summary>
        /// The wizards neither client offers, because the server refuses what they write, and why.
        /// A wizard leaves this map when its golden file passes the server's Check.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> UnofferedWizards =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["corridor"] = "The game reads one trade lane, lane/ceres_phobos.json. Add ports, bodies and routes to that pack in the Solar Corridor tab.",
                ["encounter"] = "The game reads one raider table, field/raiders.json. Add parties to that table in the studio.",
            };

        /// <summary>The ground resolutions the engine takes, centimeters (mush_atlas RESOLUTIONS_CM).</summary>
        private static readonly int[] GroundResolutionsCm = { 50, 100, 200, 500, 1000, 2500 };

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
            bool includeStarterCast = true,
            bool includeRegionPack = true)
        {
            string slug = SanitizeSlug(rawSlug, "new_station");
            string stationName = string.IsNullOrWhiteSpace(rawName) ? slug : rawName.Trim();
            int deckCount = Math.Max(1, Math.Min(3, decks));
            string packId = "neighborhood." + slug;
            string repoPath = "atlas/neighborhood." + slug + ".json";
            string regionId = includeRegionPack ? "region." + slug : "region.ceres_freeport";
            string structureId = "structure." + slug + "_hub";
            string localityId = includeRegionPack ? "locality." + slug : "locality.ceres_freeport";
            const string siteId = "site.main";

            bool isSurface = string.Equals(archetype, "mining_outpost", StringComparison.Ordinal);
            bool isRelay = string.Equals(archetype, "relay_platform", StringComparison.Ordinal);
            string setting = isSurface ? "surface" : "station";
            string siteKind = isRelay ? "relay_compound" : (isSurface ? "surface_site" : "site.transit");
            string localityKind = isRelay ? "facility" : (isSurface ? "outpost" : "port");

            string[] deckNames = GetDeckNames(archetype);
            var floors = JsonNode.NewArray();
            for (int d = 0; d < deckCount; d++)
            {
                var fl = JsonNode.NewObject();
                fl["index"] = JsonNode.FromLong(d);
                fl["name"] = JsonNode.FromString(d < deckNames.Length ? deckNames[d] : $"Deck {d + 1}");
                fl["z_offset_m"] = JsonNode.FromLong(d * 5L);
                fl["height_m"] = JsonNode.FromDouble(4.5);
                floors.Add(fl);
            }

            int totalRooms = 3 + (deckCount > 1 ? 2 : 0) + (deckCount > 2 ? 1 : 0);
            var entries = JsonNode.NewObject();

            // neighborhood entry
            var nbDef = JsonNode.NewObject();
            nbDef["name"] = JsonNode.FromString(stationName);
            nbDef["locality"] = JsonNode.FromString(localityId);
            nbDef["region"] = JsonNode.FromString(regionId);
            nbDef["setting"] = JsonNode.FromString(setting);
            nbDef["representation"] = JsonNode.FromString("authored");
            nbDef["resolution_cm"] = JsonNode.FromLong(100);
            nbDef["footprint"] = MakePoly4(90, 90, 215, 135);
            var hyd = JsonNode.NewObject();
            hyd["enabled"] = JsonNode.FromBool(false);
            hyd["max_player_sites"] = JsonNode.FromLong(0);
            nbDef["hydration"] = hyd;
            var budget = JsonNode.NewObject();
            budget["target"] = JsonNode.FromLong(totalRooms);
            budget["maximum"] = JsonNode.FromLong(totalRooms + 4);
            nbDef["room_budget"] = budget;
            entries["neighborhood"] = WrapEntry("neighborhood", nbDef);

            // site.main entry
            var siteDef = JsonNode.NewObject();
            siteDef["name"] = JsonNode.FromString(stationName);
            siteDef["site_kind"] = JsonNode.FromString(siteKind);
            siteDef["footprint"] = MakePoly4(90, 90, 215, 135);
            entries[siteId] = WrapEntry("site", siteDef);

            // structure entry (mush-atlas StructureDef strictly allows site, footprint, floors)
            var strDef = JsonNode.NewObject();
            strDef["site"] = JsonNode.FromString(siteId);
            strDef["footprint"] = MakePoly4(90, 90, 215, 135);
            strDef["floors"] = floors;
            entries[structureId] = WrapEntry("structure", strDef);

            var firstRoomPerDeck = new List<string>();
            var liftRoomPerDeck = new List<string>();
            for (int d = 0; d < deckCount; d++)
            {
                var specs = BuildDeckRoomSpecs(d, stationName);
                string deckLabel = d < deckNames.Length ? deckNames[d] : $"Deck {d + 1}";
                string prevRoom = null;
                string deckLiftRoom = null;
                for (int i = 0; i < specs.Length; i++)
                {
                    var sp = specs[i];
                    string rid = $"room.{slug}_{sp.Suffix}";
                    if (i == 0) firstRoomPerDeck.Add(rid);
                    if ((d == 0 && i == 1) || (d > 0 && i == 0)) deckLiftRoom = rid;

                    var rDef = JsonNode.NewObject();
                    rDef["name"] = JsonNode.FromString(sp.Name);
                    rDef["kind"] = JsonNode.FromString(sp.Kind);
                    rDef["site"] = JsonNode.FromString(siteId);
                    rDef["access"] = JsonNode.FromString("public");

                    var surface = JsonNode.NewObject();
                    var floorRef = JsonNode.NewArray();
                    floorRef.Add(JsonNode.FromString(structureId));
                    floorRef.Add(JsonNode.FromLong(d));
                    surface["floor"] = floorRef;
                    rDef["surface"] = surface;

                    var fp = JsonNode.NewObject();
                    var rect = JsonNode.NewArray();
                    var p0 = JsonNode.NewArray(); p0.Add(JsonNode.FromLong(sp.X0)); p0.Add(JsonNode.FromLong(sp.Y0));
                    var p1 = JsonNode.NewArray(); p1.Add(JsonNode.FromLong(sp.X1)); p1.Add(JsonNode.FromLong(sp.Y1));
                    rect.Add(p0); rect.Add(p1);
                    fp["rect"] = rect;
                    rDef["footprint"] = fp;

                    rDef["short_desc"] = JsonNode.FromString($"{sp.Name} aboard {stationName}.");
                    rDef["desc"] = JsonNode.FromString($"{sp.Name} occupies {deckLabel} of {stationName}. Scuffed deck plates, clear stencil signage, and sealed bulkheads frame the compartment.");
                    var det = JsonNode.NewObject();
                    det[sp.DetailKey] = JsonNode.FromString(sp.DetailProse);
                    rDef["details"] = det;

                    if (sp.IsDock)
                    {
                        var markers = JsonNode.NewArray();
                        markers.Add(JsonNode.FromString("port.dock"));
                        rDef["markers"] = markers;
                    }

                    entries[rid] = WrapEntry("room", rDef);

                    if (!string.IsNullOrEmpty(prevRoom))
                    {
                        AddExit(entries, $"exit.{prevRoom.Replace("room.", "")}_to_{sp.Suffix}", prevRoom, rid, new[] { "East <E>;e;east", "West <W>;w;west" }, "door", null, null);
                    }
                    prevRoom = rid;
                }
                liftRoomPerDeck.Add(deckLiftRoom ?? firstRoomPerDeck[d]);

                if (d > 0)
                {
                    string lo = liftRoomPerDeck[d - 1];
                    string hi = liftRoomPerDeck[d];
                    double zLo = (d - 1) * 5.0;
                    double zHi = d * 5.0;
                    AddExit(entries, $"exit.lift_{d - 1}_to_{d}", lo, hi, new[] { "Upper Deck <U>;u;up;lift", "Lower Deck <D>;d;down;lift" }, "ladder", 5.0, (152.5, 112.5, zLo, zHi));
                }
            }

            string storefrontRoom = $"room.{slug}_exchange";
            var itemDef = JsonNode.NewObject();
            itemDef["name"] = JsonNode.FromString($"{stationName} Exchange Manifold");
            itemDef["room"] = JsonNode.FromString(storefrontRoom);
            itemDef["desc"] = JsonNode.FromString($"Public trade terminal and manifest printer serving {stationName}.");
            entries[$"item.{slug}_manifold"] = WrapEntry("item", itemDef);

            var stationReqs = new[] { regionId };
            var doc = BuildPackEnvelope(packId, "neighborhood", entries, stationReqs);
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
            };

            if (includeStarterCast)
            {
                string castId = "tacsim.cast." + slug;
                string castPath = "cast/" + slug + ".json";
                var castEntries = JsonNode.NewObject();
                castEntries[$"npc.{slug}_dockmaster"] = MakeStarterNpc(
                    $"{stationName} Dockmaster",
                    "major",
                    packId,
                    firstRoomPerDeck[0],
                    new[] { "quest", "help" },
                    new[] { "+ship", "+quest" },
                    new[] { "corridor_trade", "port_" + slug },
                    $"Calm, exacting berthing officer keeping traffic orderly at {stationName}.",
                    $"Has overseen docking manifests and berth clearances at {stationName} for a decade.",
                    "Crisp, practical, and attentive to mass and clearance schedules.",
                    "Keep berths clear and manifests accurate.",
                    $"{stationName} berth traffic, deck layout, and corridor routes.",
                    "Sealed military fleet movement orders.",
                    "Berth log is open on my slate; give me a moment.");

                castEntries[$"npc.{slug}_factor"] = MakeStarterNpc(
                    $"{stationName} Trade Factor",
                    "minor",
                    packId,
                    storefrontRoom,
                    new[] { "help" },
                    new[] { "+market" },
                    new[] { "corridor_trade", "port_" + slug },
                    $"Straight-dealing commodity broker managing the storefront terminal at {stationName}.",
                    "Tracks spot asks, bids, and freight rates across the solar corridor.",
                    "Direct and numbers-focused.",
                    "Quote fair spot prices and settle cargo tallies promptly.",
                    $"{stationName} storefront bids, asks, and local stock.",
                    "Private syndicate ledgers.",
                    "Check the board for live quotes; I settle in credits only.");

                res.Companions.Add(new WizardGeneratedFile
                {
                    Id = castId,
                    RepoPath = castPath,
                    Tab = ContentStudioTab.Npcs,
                    Doc = BuildPackEnvelope(castId, "campaign_seed", castEntries, new[] { packId }),
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(castId, castPath),
                });
            }

            if (includeRegionPack)
            {
                string regionPath = "atlas/region." + slug + ".json";
                var regionEntries = JsonNode.NewObject();

                var regDef = JsonNode.NewObject();
                regDef["name"] = JsonNode.FromString(stationName);
                regDef["kind"] = JsonNode.FromString(isSurface ? "surface" : "orbital");
                regDef["body"] = JsonNode.FromString(isSurface ? "ceres" : "sol");
                var ext = JsonNode.NewArray();
                var e0 = JsonNode.NewArray(); e0.Add(JsonNode.FromLong(0)); e0.Add(JsonNode.FromLong(0));
                var e1 = JsonNode.NewArray(); e1.Add(JsonNode.FromLong(400)); e1.Add(JsonNode.FromLong(400));
                ext.Add(e0); ext.Add(e1);
                regDef["extent"] = ext;
                regDef["datum_m"] = JsonNode.FromLong(0);
                var bg = JsonNode.NewObject();
                bg["surface"] = JsonNode.FromString(isSurface ? "regolith" : "rock");
                bg["mix"] = JsonNode.NewArray();
                bg["relief_cm"] = JsonNode.FromLong(isSurface ? 120 : 0);
                bg["relief_period_cm"] = JsonNode.FromLong(1000);
                bg["seed"] = JsonNode.FromLong(2350);
                regDef["background"] = bg;
                regDef["ground_resolution_cm"] = JsonNode.FromLong(1000);

                var theme = JsonNode.NewObject();
                theme["name"] = JsonNode.FromString("TacSim 2350");
                theme["banned"] = MakeStringArray(new[] { "warp", "hyperspace", "FTL", "teleport", "alien", "android", "gravity plating", "you see" });
                theme["desc_length"] = JsonNode.FromString("medium");
                theme["pov_rules"] = JsonNode.FromString("Present tense, no second person, no \"you see\"; no named NPCs in a room desc.");
                regDef["theme"] = theme;
                regionEntries[regionId] = WrapEntry("region", regDef);

                var regLocDef = JsonNode.NewObject();
                regLocDef["region"] = JsonNode.FromString(regionId);
                regLocDef["name"] = JsonNode.FromString(stationName);
                regLocDef["kind"] = JsonNode.FromString(localityKind);
                regLocDef["footprint"] = MakePoly4(0, 0, 400, 400);
                regionEntries["locality." + slug] = WrapEntry("locality", regLocDef);

                res.Companions.Add(new WizardGeneratedFile
                {
                    Id = regionId,
                    RepoPath = regionPath,
                    Tab = ContentStudioTab.Corridor,
                    Doc = BuildPackEnvelope(regionId, "region", regionEntries, Array.Empty<string>()),
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(regionId, regionPath),
                });
            }

            var companionSummary = new List<string>();
            if (includeStarterCast) companionSummary.Add("starter Cast NPCs");
            if (includeRegionPack) companionSummary.Add("Region Biome pack");
            string suffix = companionSummary.Count > 0 ? " + " + string.Join(" + ", companionSummary) : string.Empty;
            // Check knows the packs that the server has applied, not the ones that are only staged.
            var publishOrder = new List<string>();
            if (includeRegionPack) publishOrder.Add(regionId);
            publishOrder.Add(packId);
            if (includeStarterCast) publishOrder.Add("tacsim.cast." + slug);
            string orderNote = publishOrder.Count > 1
                ? $" Publish in this order: {string.Join(", ", publishOrder)}. Check refuses a pack until the packs it requires are published."
                : string.Empty;
            res.Summary = $"Generated {deckCount}-deck {archetype} station {stationName} ({repoPath}){suffix}.{orderNote}";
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
            bool isCorvette = archetype == "corvette";
            bool isDrone = archetype == "drone";
            bool isScout = archetype == "scout_recon";
            bool isBiped = archetype == "assault_biped";

            string unitClass = archetype == "bulk_hauler"
                ? "hauler"
                : isCorvette
                    ? "capital"
                    : isBiped
                        ? "walker"
                        : isDrone
                            ? "drone"
                            : "armour";

            var sections = JsonNode.NewArray();
            if (isShip)
            {
                sections.Add(MakeSection(
                    "bow",
                    isCorvette ? 420 : 320,
                    new[] { ("front", isCorvette ? 180 : 120), ("left", isCorvette ? 140 : 80), ("right", isCorvette ? 140 : 80), ("top", isCorvette ? 100 : 60) },
                    new[] { MakeConsequence("destroy_unit") }));
                sections.Add(MakeSection(
                    "midships",
                    isCorvette ? 560 : 420,
                    new[] { ("left", isCorvette ? 160 : 80), ("right", isCorvette ? 160 : 80), ("top", isCorvette ? 120 : 60) },
                    new[] { MakeSlowConsequence(75) }));
                sections.Add(MakeSection(
                    "stern",
                    isCorvette ? 380 : 260,
                    new[] { ("rear", isCorvette ? 130 : 60), ("left", isCorvette ? 120 : 60), ("right", isCorvette ? 120 : 60) },
                    new[] { MakeConsequence("disable_motion") }));
            }
            else if (isDrone)
            {
                sections.Add(MakeSection(
                    "body",
                    60,
                    new[] { ("front", 60), ("left", 50), ("right", 50), ("rear", 40), ("top", 40) },
                    new[] { MakeConsequence("destroy_unit") }));
            }
            else
            {
                sections.Add(MakeSection(
                    "hull",
                    isScout ? 120 : 200,
                    new[]
                    {
                        ("front", isScout ? 200 : 400),
                        ("left", isScout ? 140 : 250),
                        ("right", isScout ? 140 : 250),
                        ("rear", isScout ? 100 : 150),
                        ("top", isScout ? 80 : 100),
                    },
                    new[] { MakeConsequence("destroy_unit") }));
                sections.Add(MakeSection(
                    "turret",
                    isScout ? 80 : 150,
                    new[]
                    {
                        ("front", isScout ? 150 : 350),
                        ("left", isScout ? 100 : 220),
                        ("right", isScout ? 100 : 220),
                        ("rear", isScout ? 80 : 140),
                    },
                    new[] { MakeRemoveWeaponsConsequence("turret"), MakeConsequence("destroy_core") }));
            }

            string weaponId = (isScout || isDrone) ? "tacsim.weapon.autocannon_30" : "tacsim.weapon.cannon_105";
            string weaponPackId = weaponId == "tacsim.weapon.autocannon_30" ? "tacsim.pack.autocannon_30" : "tacsim.pack.cannon_105";
            string sensorId = isScout ? "tacsim.sensor.thermal_mk1" : "tacsim.sensor.visual_mk1";
            string sensorPackId = sensorId == "tacsim.sensor.thermal_mk1" ? "tacsim.pack.thermal_mk1" : "tacsim.pack.visual_mk1";
            string coreId = isCorvette
                ? "tacsim.core.command"
                : (archetype == "line_tank" || isBiped ? "tacsim.core.line" : "tacsim.core.doctrine");
            string plantId = isCorvette
                ? "tacsim.plant.capital_mk1"
                : archetype == "bulk_hauler"
                    ? "tacsim.plant.hauler_mk1"
                    : isBiped
                        ? "tacsim.plant.walker_mk1"
                        : (isScout || isDrone ? "tacsim.plant.light_mk1" : "tacsim.plant.vehicle_mk1");

            string mainSection = isShip ? "midships" : (isDrone ? "body" : "hull");
            string weaponSection = isShip ? "bow" : (isDrone ? "body" : "turret");
            string plantSection = isShip ? "stern" : (isDrone ? "body" : "hull");

            var comps = JsonNode.NewArray();
            comps.Add(MakeWeaponComponent("primary_weapon", weaponSection, weaponId, false));
            var sensor = MakeSimpleComponent("main_sensor", weaponSection, "sensor", "sensor", sensorId);
            sensor["role"] = TacSimUnitDesignerModel.SensorRole(sensorId);
            comps.Add(sensor);
            comps.Add(MakeSimpleComponent("core_unit", mainSection, "core", "core", coreId));
            comps.Add(MakePowerComponent("power_plant", plantSection, plantId, isCorvette ? "online" : "off"));

            var def = JsonNode.NewObject();
            def["label"] = JsonNode.FromString(label);
            def["class"] = JsonNode.FromString(unitClass);
            def["sensor_height_cm"] = JsonNode.FromLong(isShip ? 1500L : (isBiped ? 900L : (isDrone ? 250L : 180L)));
            def["heat_max"] = JsonNode.FromLong(isShip ? 1000L : 100L);
            def["heat_dissipation_per_s"] = JsonNode.FromLong(isShip ? 30L : 10L);
            def["sections"] = sections;
            def["components"] = comps;
            def["mobility"] = BuildMobilityNode(isShip, isScout, isBiped, isDrone);
            def["facets"] = BuildFacetBands(isShip, isDrone);
            def["silhouettes"] = BuildSilhouettes(isShip, isScout, isBiped, isDrone);
            def["note"] = JsonNode.FromString($"Created via Content Studio Unit Wizard ({archetype}).");

            if (isShip)
            {
                var logi = JsonNode.NewObject();
                logi["dry_mass_t"] = JsonNode.FromLong(240);
                logi["berths"] = JsonNode.FromLong(2);
                logi["occupant_allowance_kg"] = JsonNode.FromLong(100);
                logi["payload_ceiling_kg"] = JsonNode.FromLong(isCorvette ? 121000 : 181000);

                var flip = JsonNode.NewObject();
                flip["accel_mg"] = JsonNode.FromLong(isCorvette ? 3000 : 1000);
                flip["exhaust_kms"] = JsonNode.FromLong(isCorvette ? 29394 : 26833);
                flip["landing_accel_mg"] = JsonNode.FromLong(isCorvette ? 500 : 50);
                var law = JsonNode.NewObject();
                law["flip"] = flip;
                var drive = JsonNode.NewObject();
                drive["class"] = JsonNode.FromString(isCorvette ? "patrol_corvette" : "coast_hauler");
                drive["law"] = law;
                logi["drive"] = drive;

                var stowage = JsonNode.NewObject();
                stowage["cargo"] = MakeStowageBay("stow.bulk", isCorvette ? 40000 : 100000, isCorvette ? 50000 : 120000);
                stowage["propellant"] = MakeStowageBay("stow.propellant", 80000, null);
                stowage["provisions"] = MakeStowageBay("stow.provisions", 480, 1200);
                logi["stowage"] = stowage;
                def["logistics"] = logi;

                var interior = JsonNode.NewObject();
                interior["space"] = JsonNode.FromString("airlock");
                interior["store"] = JsonNode.FromString("stowage");
                var berthSlot = JsonNode.NewObject();
                berthSlot["id"] = JsonNode.FromString("berths");
                berthSlot["maximum_items"] = JsonNode.FromLong(2);
                interior["berths_slot"] = berthSlot;

                var rooms = JsonNode.NewArray();
                rooms.Add(MakeInteriorRoom("airlock", "Airlock", "walkable",
                    $"{label} two-place boarding lock with pressure gauge.",
                    $"A two-place boarding lock aboard {label} with suit lockers, grab rails, and a pressure indicator beside the outer hatch."));
                rooms.Add(MakeInteriorRoom("deck", "Central Passage", "walkable",
                    $"{label} central passage linking lock, bridge, and drive bay.",
                    $"Pressurized central spine aboard {label} lined with cable trays, tie-points, and manifest slates."));
                rooms.Add(MakeInteriorRoom("bridge", "Bridge", "walkable",
                    $"{label} command bridge with acceleration couches and flight displays.",
                    $"Two acceleration couches face flight, tankage, and hold telemetry displays at the bow of {label}."));
                rooms.Add(MakeInteriorRoom("engineering", "Engineering", "walkable",
                    $"{label} reactor crawlway and reaction-mass manifold.",
                    $"Warm pump housings, reaction-mass isolation valves, and tank gauges fill the aft drive crawlway of {label}."));
                rooms.Add(MakeInteriorRoom("stowage", "Hold Stowage", "store",
                    null,
                    $"Sealed cargo racks, propellant tankage, and crew stores frames behind the bulkhead plating of {label}."));

                var exits = JsonNode.NewArray();
                exits.Add(MakeInteriorExit("airlock", "deck", new[] { "Inner Hatch <IN>;in;inner;deck", "Airlock <AL>;al;airlock;forward" }));
                exits.Add(MakeInteriorExit("deck", "bridge", new[] { "Bridge <U>;bridge;up;u", "Passage <D>;deck;passage;down;d" }));
                exits.Add(MakeInteriorExit("deck", "engineering", new[] { "Engineering <E>;e;engineering;aft", "Passage <F>;f;deck;passage;forward" }));

                var gauges = JsonNode.NewObject();
                gauges["cargo"] = MakeStringArray(new[] { "deck", "bridge" });
                gauges["propellant"] = MakeStringArray(new[] { "engineering", "bridge" });
                gauges["provisions"] = MakeStringArray(new[] { "deck", "bridge" });

                interior["rooms"] = rooms;
                interior["exits"] = exits;
                interior["gauges"] = gauges;
                def["interior"] = interior;
            }

            var entries = JsonNode.NewObject();
            entries[unitId] = WrapEntry("unit", def);

            string[] requires = { weaponPackId, sensorPackId, "tacsim.pack.cores", "tacsim.pack.plants" };

            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = packId,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Units,
                    Doc = BuildPackEnvelope(packId, "rules_definition", entries, requires),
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
            string folder = archetype == "recipe"
                ? "industry"
                : archetype == "sensor_ecm"
                    ? "sensors"
                    : archetype == "space_mount"
                        ? "space"
                        : "weapons";
            string repoPath = $"{folder}/{slug}.json";
            var entries = JsonNode.NewObject();
            var def = JsonNode.NewObject();
            def["label"] = JsonNode.FromString(label);

            string[] requires = Array.Empty<string>();

            if (archetype == "recipe")
            {
                var ins = JsonNode.NewArray();
                var l1 = JsonNode.NewObject(); l1["commodity"] = JsonNode.FromString("structural_alloys"); l1["units"] = JsonNode.FromLong(4); ins.Add(l1);
                var outs = JsonNode.NewArray();
                var l2 = JsonNode.NewObject(); l2["commodity"] = JsonNode.FromString("industrial_parts"); l2["units"] = JsonNode.FromLong(4); outs.Add(l2);
                def["inputs"] = ins;
                def["outputs"] = outs;
                def["work_units"] = JsonNode.FromLong(6);
                def["output_lots"] = JsonNode.FromString("pooled");
                def["requires"] = MakeStringArray(new[] { "tacsim.works" });
                entries[slug] = WrapEntry("recipe", def);
            }
            else if (archetype == "sensor_ecm")
            {
                def["max_range_cells"] = JsonNode.FromLong(1);
                def["max_attenuation"] = JsonNode.FromLong(0);
                def["classify_after_ms"] = JsonNode.FromLong(0);
                def["sees_wrecks"] = JsonNode.FromBool(false);
                def["share_range_cells"] = JsonNode.FromLong(0);
                def["signature"] = JsonNode.NewArray();
                def["emission"] = JsonNode.Null;
                var jam = JsonNode.NewObject();
                jam["radius_cells"] = JsonNode.FromLong(8);
                jam["attenuation_cost"] = JsonNode.FromLong(30);
                jam["signature_permille"] = JsonNode.FromLong(140);
                def["jamming"] = jam;
                def["note"] = JsonNode.FromString("Authored via Content Studio Component Wizard.");
                entries["tacsim.sensor." + slug] = WrapEntry("sensor", def);
            }
            else if (archetype == "space_mount")
            {
                var offMode = JsonNode.NewObject();
                offMode["cycle_ms"] = JsonNode.FromLong(5000);
                var defMode = JsonNode.NewObject();
                defMode["cycle_ms"] = JsonNode.FromLong(4000);
                var modes = JsonNode.NewObject();
                modes["offence"] = offMode;
                modes["defence"] = defMode;

                var laser = JsonNode.NewObject();
                laser["base_damage"] = JsonNode.FromLong(35);
                laser["falloff_half_m"] = JsonNode.FromLong(30000);
                laser["max_range_m"] = JsonNode.FromLong(140000);
                laser["defence_range_m"] = JsonNode.FromLong(45000);
                laser["heat_per_shot_permille"] = JsonNode.FromLong(140);
                laser["modes"] = modes;

                var family = JsonNode.NewObject();
                family["laser"] = laser;
                def["family"] = family;
                def["note"] = JsonNode.FromString("Authored via Content Studio Component Wizard.");
                entries["tacsim.space_mount." + slug] = WrapEntry("space_mount", def);
            }
            else
            {
                requires = new[] { "tacsim.pack.he_105" };
                def["delivery"] = JsonNode.FromString("direct");
                var mount = JsonNode.NewObject();
                mount["section"] = JsonNode.FromString("turret");
                mount["facet"] = JsonNode.FromString("front");
                def["mount"] = mount;
                def["cycle_ms"] = JsonNode.FromLong(8000);
                def["ammunition"] = JsonNode.FromString("tacsim.ammunition.he_105");
                def["burst_rounds"] = JsonNode.FromLong(1);
                def["muzzle_speed_cms"] = JsonNode.FromLong(110000);
                def["heat_per_shot"] = JsonNode.FromLong(0);
                var bands = JsonNode.NewArray();
                var b1 = JsonNode.NewObject(); b1["max_range_cm"] = JsonNode.FromLong(120000); b1["dispersion_mrad"] = JsonNode.FromLong(3); bands.Add(b1);
                var b2 = JsonNode.NewObject(); b2["max_range_cm"] = JsonNode.FromLong(240000); b2["dispersion_mrad"] = JsonNode.FromLong(6); bands.Add(b2);
                def["bands"] = bands;
                def["note"] = JsonNode.FromString("Authored via Content Studio Component Wizard.");
                entries["tacsim.weapon." + slug] = WrapEntry("weapon", def);
            }

            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = packId,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Components,
                    Doc = BuildPackEnvelope(packId, "rules_definition", entries, requires),
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(packId, repoPath),
                },
                Summary = $"Generated {archetype} pack {label} ({repoPath}).",
            };
        }

        /// <summary>A look for a unit. An empty list of slots is an unarmed unit; with none given, the
        /// look gets one mount to start from.</summary>
        public static WizardResult BuildNewLookDraft(
            string rawSlug,
            string rawLabel,
            string unitId = null,
            string shortCode = null,
            IReadOnlyList<string> sections = null,
            IReadOnlyList<string> weaponSlots = null,
            string spriteKind = "vehicle",
            bool includeStarterSprites = true)
        {
            string slug = SanitizeSlug(rawSlug, "custom_look");
            string label = string.IsNullOrWhiteSpace(rawLabel) ? slug : rawLabel.Trim();
            string resolvedUnit = string.IsNullOrWhiteSpace(unitId) ? "tacsim.unit." + slug : unitId.Trim();
            string kind = string.Equals(spriteKind, "walker", StringComparison.OrdinalIgnoreCase)
                ? "walker"
                : string.Equals(spriteKind, "drone", StringComparison.OrdinalIgnoreCase)
                    ? "drone"
                    : "vehicle";
            string view = kind == "walker" ? "upright" : "top";

            string badge;
            if (!string.IsNullOrWhiteSpace(shortCode))
            {
                string trimmed = shortCode.Trim().ToUpperInvariant();
                badge = trimmed.Length > 4 ? trimmed.Substring(0, 4) : trimmed;
            }
            else
            {
                var sb = new StringBuilder();
                for (int i = 0; i < slug.Length && sb.Length < 3; i++)
                {
                    char c = slug[i];
                    if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                        sb.Append(char.ToUpperInvariant(c));
                }
                badge = sb.Length > 0 ? sb.ToString() : "UNT";
            }

            var secList = new List<string>();
            if (sections != null && sections.Count > 0)
            {
                for (int i = 0; i < sections.Count; i++)
                    if (!string.IsNullOrWhiteSpace(sections[i])) secList.Add(sections[i].Trim());
            }
            if (secList.Count == 0)
            {
                if (kind == "walker") secList.AddRange(new[] { "head", "torso", "left_arm", "right_arm", "left_leg", "right_leg" });
                else if (kind == "drone") secList.Add("body");
                else secList.AddRange(new[] { "hull", "turret" });
            }

            var slotList = new List<string>();
            var wantedSlots = weaponSlots ?? new[] { "primary_weapon" };
            for (int i = 0; i < wantedSlots.Count; i++)
                if (!string.IsNullOrWhiteSpace(wantedSlots[i])) slotList.Add(wantedSlots[i].Trim());

            var lookModel = new StudioUnitLookModel
            {
                Label = label,
                Short = badge,
                SizeWidthCm = kind == "walker" ? 520 : (kind == "drone" ? 150 : 350),
                SizeHeightCm = kind == "walker" ? 1100 : (kind == "drone" ? 100 : 250),
                Doll = TacSimLookStudioModel.BuildUnitFittedDoll(secList, view),
                HasSprites = includeStarterSprites,
            };
            lookModel.Units.Add(resolvedUnit);

            for (int i = 0; i < slotList.Count; i++)
            {
                string slot = slotList[i];
                string low = slot.ToLowerInvariant();
                string wBadge;
                if (low.Contains("autocannon")) wBadge = "30MM";
                else if (low.Contains("cannon")) wBadge = "105";
                else if (low.Contains("laser")) wBadge = "LSR";
                else if (low.Contains("missile")) wBadge = "MSL";
                else if (low.Contains("machine_gun") || low.Contains("mg")) wBadge = "MG";
                else
                {
                    var wb = new StringBuilder();
                    for (int k = 0; k < slot.Length && wb.Length < 4; k++)
                    {
                        if (char.IsLetterOrDigit(slot[k])) wb.Append(char.ToUpperInvariant(slot[k]));
                    }
                    wBadge = wb.Length > 0 ? wb.ToString() : "WPN";
                }
                lookModel.Weapons[slot] = wBadge;
            }

            JsonNode doc = TacSimLookStudioModel.ApplyToDoc(null, lookModel);
            if (includeStarterSprites)
            {
                var sheet = TacSimSpriteSheetModel.BuildStarterSheet(kind, slotList.Count > 0 ? slotList[0] : "primary_weapon");
                if (slotList.Count == 0)
                    foreach (var facing in sheet.Facings.Values) facing.Muzzles.Clear();
                TacSimSpriteSheetModel.SyncMuzzlesToUnits(sheet, slotList);
                doc = TacSimSpriteSheetModel.ApplyToDoc(doc, sheet);
            }

            string repoPath = $"crates/mush-pixel/looks/{slug}.json";
            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = repoPath,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Looks,
                    Doc = doc,
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(repoPath, repoPath),
                },
                Summary = $"Generated {kind} unit look {label} ({repoPath}).",
            };
        }

        private readonly struct RoomSpec
        {
            public readonly string Suffix;
            public readonly string Name;
            public readonly string Kind;
            public readonly int X0;
            public readonly int Y0;
            public readonly int X1;
            public readonly int Y1;
            public readonly string DetailKey;
            public readonly string DetailProse;
            public readonly bool IsDock;

            public RoomSpec(string suffix, string name, string kind, int x0, int y0, int x1, int y1, string detailKey, string detailProse, bool isDock = false)
            {
                Suffix = suffix;
                Name = name;
                Kind = kind;
                X0 = x0;
                Y0 = y0;
                X1 = x1;
                Y1 = y1;
                DetailKey = detailKey;
                DetailProse = detailProse;
                IsDock = isDock;
            }
        }

        private static string[] GetDeckNames(string archetype)
        {
            switch (archetype)
            {
                case "mining_outpost":
                    return new[] { "Surface Landing Pad", "Assay & Ore Locker", "Operations Loft" };
                case "drydock_bay":
                    return new[] { "Slipway Apron", "Fabrication Gallery", "Yard Foreman Deck" };
                case "relay_platform":
                    return new[] { "Berth Airlock", "Signal Core Deck", "Sensor Cupola" };
                default:
                    return new[] { "Docking Concourse", "Public Exchange Deck", "Command & Registry" };
            }
        }

        private static RoomSpec[] BuildDeckRoomSpecs(int deckIndex, string stationName)
        {
            if (deckIndex == 0)
            {
                return new[]
                {
                    new RoomSpec("berth", stationName + " Berth", "circulation", 100, 100, 135, 125,
                        "berth manifest", $"Stamped cargo chits, seal indicators, and berth clearance slips posted beside the {stationName} lock.", true),
                    new RoomSpec("concourse", stationName + " Concourse", "circulation", 135, 100, 170, 125,
                        "status board", $"Backlit transit schedule and corridor arrival board bolted along the central bulkhead of {stationName}."),
                    new RoomSpec("exchange", stationName + " Storefront", "indoor", 170, 100, 205, 125,
                        "trade counter", $"Brass-edged ledger counter and spot commodity ticker serving active brokers at {stationName}."),
                };
            }
            if (deckIndex == 1)
            {
                return new[]
                {
                    new RoomSpec("gallery", "Upper Gallery", "circulation", 135, 100, 170, 125,
                        "deck directory", $"Riveted wayfinding plaque listing upper-deck corridors, lift shafts, and emergency bulkhead seals for {stationName}."),
                    new RoomSpec("registry", "Registry & Dispatch", "indoor", 170, 100, 205, 125,
                        "registry terminal", $"Sealed charter printer and customs clearance ledger bolted to the {stationName} dispatch counter."),
                };
            }
            return new[]
            {
                new RoomSpec("ops", "Operations Overlook", "indoor", 135, 100, 170, 125,
                    "watch console", $"Traffic telemetry screens and transponder logs tracking inbound hulls approaching {stationName}."),
            };
        }

        private static JsonNode BuildPackEnvelope(string packId, string kind, JsonNode entries, string[] requires)
        {
            var root = JsonNode.NewObject();
            var manifest = JsonNode.NewObject();
            manifest["id"] = JsonNode.FromString(packId);
            manifest["version"] = JsonNode.FromLong(1);
            manifest["kind"] = JsonNode.FromString(kind);
            manifest["digest"] = JsonNode.FromString(new string('0', 64));
            var reqArr = JsonNode.NewArray();
            if (requires != null)
            {
                for (int i = 0; i < requires.Length; i++)
                {
                    var req = JsonNode.NewObject();
                    req["id"] = JsonNode.FromString(requires[i]);
                    req["version"] = JsonNode.FromLong(1);
                    reqArr.Add(req);
                }
            }
            manifest["requires"] = reqArr;
            root["manifest"] = manifest;
            root["entries"] = entries;
            return root;
        }

        private static JsonNode WrapEntry(string kind, JsonNode def)
        {
            var entry = JsonNode.NewObject();
            entry["kind"] = JsonNode.FromString(kind);
            entry["def"] = def;
            return entry;
        }

        private static JsonNode MakeStringArray(string[] items)
        {
            var arr = JsonNode.NewArray();
            for (int i = 0; i < items.Length; i++) arr.Add(JsonNode.FromString(items[i]));
            return arr;
        }

        private static JsonNode MakePoly4(int x0, int y0, int x1, int y1)
        {
            var poly = JsonNode.NewArray();
            var c0 = JsonNode.NewArray(); c0.Add(JsonNode.FromLong(x0)); c0.Add(JsonNode.FromLong(y0)); poly.Add(c0);
            var c1 = JsonNode.NewArray(); c1.Add(JsonNode.FromLong(x1)); c1.Add(JsonNode.FromLong(y0)); poly.Add(c1);
            var c2 = JsonNode.NewArray(); c2.Add(JsonNode.FromLong(x1)); c2.Add(JsonNode.FromLong(y1)); poly.Add(c2);
            var c3 = JsonNode.NewArray(); c3.Add(JsonNode.FromLong(x0)); c3.Add(JsonNode.FromLong(y1)); poly.Add(c3);
            return poly;
        }

        private static void AddExit(JsonNode entries, string id, string from, string to, string[] names, string mode, double? dzM, (double x, double y, double z0, double z1)? portalAtSegment)
        {
            var d = JsonNode.NewObject();
            d["from"] = JsonNode.FromString(from);
            d["to"] = JsonNode.FromString(to);
            d["names"] = MakeStringArray(names);
            var portal = JsonNode.NewObject();
            portal["mode"] = JsonNode.FromString(mode);
            if (dzM.HasValue) portal["dz_m"] = JsonNode.FromDouble(dzM.Value);
            if (portalAtSegment.HasValue)
            {
                var seg = JsonNode.NewArray();
                var p0 = JsonNode.NewArray();
                p0.Add(JsonNode.FromDouble(portalAtSegment.Value.x));
                p0.Add(JsonNode.FromDouble(portalAtSegment.Value.y));
                p0.Add(JsonNode.FromDouble(portalAtSegment.Value.z0));
                var p1 = JsonNode.NewArray();
                p1.Add(JsonNode.FromDouble(portalAtSegment.Value.x));
                p1.Add(JsonNode.FromDouble(portalAtSegment.Value.y));
                p1.Add(JsonNode.FromDouble(portalAtSegment.Value.z1));
                seg.Add(p0);
                seg.Add(p1);
                portal["at"] = seg;
            }
            d["portal"] = portal;
            entries[id] = WrapEntry("exit", d);
        }

        private static JsonNode MakeStarterNpc(
            string name,
            string tier,
            string roomPack,
            string room,
            string[] interfaces,
            string[] commandRefs,
            string[] tags,
            string persona,
            string background,
            string speechStyle,
            string goal,
            string knows,
            string doesNotKnow,
            string fallback)
        {
            var npcDef = JsonNode.NewObject();
            npcDef["name"] = JsonNode.FromString(name);
            npcDef["tier"] = JsonNode.FromString(tier);
            npcDef["room_pack"] = JsonNode.FromString(roomPack);
            npcDef["room"] = JsonNode.FromString(room);
            npcDef["tags"] = MakeStringArray(tags);

            var prof = JsonNode.NewObject();
            prof["persona"] = JsonNode.FromString(persona);
            prof["background"] = JsonNode.FromString(background);
            prof["speech_style"] = JsonNode.FromString(speechStyle);
            prof["goals"] = MakeStringArray(new[] { goal });
            prof["knows"] = MakeStringArray(new[] { knows });
            prof["does_not_know"] = MakeStringArray(new[] { doesNotKnow });
            prof["fallback"] = MakeStringArray(new[] { fallback });
            prof["interfaces"] = MakeStringArray(interfaces);
            prof["command_refs"] = MakeStringArray(commandRefs);
            npcDef["profile"] = prof;
            return WrapEntry("npc", npcDef);
        }

        private static JsonNode MakeConsequence(string kind)
        {
            var c = JsonNode.NewObject();
            c["kind"] = JsonNode.FromString(kind);
            return c;
        }

        private static JsonNode MakeSlowConsequence(int percent)
        {
            var c = JsonNode.NewObject();
            c["kind"] = JsonNode.FromString("slow");
            c["percent"] = JsonNode.FromLong(percent);
            return c;
        }

        private static JsonNode MakeRemoveWeaponsConsequence(string section)
        {
            var c = JsonNode.NewObject();
            c["kind"] = JsonNode.FromString("remove_weapons");
            c["section"] = JsonNode.FromString(section);
            return c;
        }

        private static JsonNode MakeSection(string id, int internals, (string facetId, int armor)[] facets, JsonNode[] consequences)
        {
            var sec = JsonNode.NewObject();
            sec["id"] = JsonNode.FromString(id);
            sec["internals"] = JsonNode.FromLong(internals);
            var fArr = JsonNode.NewArray();
            for (int i = 0; i < facets.Length; i++)
            {
                var f = JsonNode.NewObject();
                f["id"] = JsonNode.FromString(facets[i].facetId);
                f["armor"] = JsonNode.FromLong(facets[i].armor);
                fArr.Add(f);
            }
            sec["facets"] = fArr;
            var cArr = JsonNode.NewArray();
            for (int i = 0; i < consequences.Length; i++) cArr.Add(consequences[i]);
            sec["consequences"] = cArr;
            return sec;
        }

        private static JsonNode MakeWeaponComponent(string id, string section, string weaponId, bool coaxial)
        {
            var c = JsonNode.NewObject();
            c["id"] = JsonNode.FromString(id);
            c["section"] = JsonNode.FromString(section);
            var role = JsonNode.NewObject();
            role["kind"] = JsonNode.FromString("weapon");
            role["weapon"] = JsonNode.FromString(weaponId);
            role["coaxial"] = JsonNode.FromBool(coaxial);
            c["role"] = role;
            return c;
        }

        private static JsonNode MakeSimpleComponent(string id, string section, string kind, string refKey, string refVal)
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

        private static JsonNode MakePowerComponent(string id, string section, string plantId, string initialState)
        {
            var c = JsonNode.NewObject();
            c["id"] = JsonNode.FromString(id);
            c["section"] = JsonNode.FromString(section);
            var role = JsonNode.NewObject();
            role["kind"] = JsonNode.FromString("power");
            role["plant"] = JsonNode.FromString(plantId);
            role["capability"] = JsonNode.FromString("tacsim.power");
            role["states"] = MakeStringArray(new[] { "off", "starting", "online" });
            role["initial"] = JsonNode.FromString(initialState);
            c["role"] = role;
            return c;
        }

        private static JsonNode BuildMobilityNode(bool isShip, bool isScout, bool isBiped, bool isDrone)
        {
            string mode = isScout ? "wheeled" : (isBiped ? "legged" : "tracked");
            int maxSpeed = isShip ? 0 : (isScout ? 2800 : (isBiped ? 1200 : (isDrone ? 2000 : 1500)));
            int accel = isShip ? 100 : (isScout ? 280 : (isBiped ? 160 : (isDrone ? 200 : 100)));
            int brake = isShip ? 200 : (isScout ? 380 : (isBiped ? 240 : (isDrone ? 300 : 200)));
            int turnRate = isShip ? 1000 : (isScout ? 55000 : (isBiped ? 45000 : (isDrone ? 90000 : 30000)));
            int revPct = isShip ? 0 : (isScout ? 60 : (isBiped ? 40 : (isDrone ? 100 : 50)));

            var inner = JsonNode.NewObject();
            inner["max_speed_cms"] = JsonNode.FromLong(maxSpeed);
            inner["accel_cms2"] = JsonNode.FromLong(accel);
            inner["brake_cms2"] = JsonNode.FromLong(brake);
            inner["turn_rate_mdeg_s"] = JsonNode.FromLong(turnRate);
            inner["reverse_factor_pct"] = JsonNode.FromLong(revPct);
            var mob = JsonNode.NewObject();
            mob[mode] = inner;
            return mob;
        }

        private static JsonNode BuildFacetBands(bool isShip, bool isDrone)
        {
            var bands = JsonNode.NewArray();
            if (isShip)
            {
                bands.Add(MakeFacetBand("front", new[] { ("bow", 100) }));
                bands.Add(MakeFacetBand("left", new[] { ("bow", 30), ("midships", 45), ("stern", 25) }));
                bands.Add(MakeFacetBand("right", new[] { ("bow", 30), ("midships", 45), ("stern", 25) }));
                bands.Add(MakeFacetBand("rear", new[] { ("stern", 70), ("midships", 30) }));
                bands.Add(MakeFacetBand("top", new[] { ("bow", 30), ("midships", 50), ("stern", 20) }));
            }
            else if (isDrone)
            {
                bands.Add(MakeFacetBand("front", new[] { ("body", 100) }));
                bands.Add(MakeFacetBand("left", new[] { ("body", 100) }));
                bands.Add(MakeFacetBand("right", new[] { ("body", 100) }));
                bands.Add(MakeFacetBand("rear", new[] { ("body", 100) }));
                bands.Add(MakeFacetBand("top", new[] { ("body", 100) }));
            }
            else
            {
                bands.Add(MakeFacetBand("front", new[] { ("hull", 50), ("turret", 50) }));
                bands.Add(MakeFacetBand("left", new[] { ("hull", 65), ("turret", 35) }));
                bands.Add(MakeFacetBand("right", new[] { ("hull", 65), ("turret", 35) }));
                bands.Add(MakeFacetBand("rear", new[] { ("hull", 70), ("turret", 30) }));
                bands.Add(MakeFacetBand("top", new[] { ("hull", 50), ("turret", 50) }));
            }
            return bands;
        }

        private static JsonNode MakeFacetBand(string band, (string section, int weight)[] weights)
        {
            var obj = JsonNode.NewObject();
            obj["band"] = JsonNode.FromString(band);
            var arr = JsonNode.NewArray();
            for (int i = 0; i < weights.Length; i++)
            {
                var w = JsonNode.NewObject();
                w["section"] = JsonNode.FromString(weights[i].section);
                w["weight"] = JsonNode.FromLong(weights[i].weight);
                arr.Add(w);
            }
            obj["sections"] = arr;
            return obj;
        }

        private static JsonNode BuildSilhouettes(bool isShip, bool isScout, bool isBiped, bool isDrone)
        {
            var arr = JsonNode.NewArray();
            if (isShip)
            {
                arr.Add(MakeSilhouette("front", 1800, 1600));
                arr.Add(MakeSilhouette("left", 6000, 1600));
                arr.Add(MakeSilhouette("right", 6000, 1600));
                arr.Add(MakeSilhouette("rear", 1800, 1600));
                arr.Add(MakeSilhouette("top", 6000, 1800));
            }
            else if (isBiped)
            {
                arr.Add(MakeSilhouette("front", 520, 1100));
                arr.Add(MakeSilhouette("left", 340, 1100));
                arr.Add(MakeSilhouette("right", 340, 1100));
                arr.Add(MakeSilhouette("rear", 520, 1100));
                arr.Add(MakeSilhouette("top", 520, 340));
            }
            else if (isDrone)
            {
                arr.Add(MakeSilhouette("front", 150, 100));
                arr.Add(MakeSilhouette("left", 250, 100));
                arr.Add(MakeSilhouette("right", 250, 100));
                arr.Add(MakeSilhouette("rear", 150, 100));
                arr.Add(MakeSilhouette("top", 250, 150));
            }
            else if (isScout)
            {
                arr.Add(MakeSilhouette("front", 260, 220));
                arr.Add(MakeSilhouette("left", 520, 220));
                arr.Add(MakeSilhouette("right", 520, 220));
                arr.Add(MakeSilhouette("rear", 260, 220));
                arr.Add(MakeSilhouette("top", 520, 260));
            }
            else
            {
                arr.Add(MakeSilhouette("front", 350, 250));
                arr.Add(MakeSilhouette("left", 700, 250));
                arr.Add(MakeSilhouette("right", 700, 250));
                arr.Add(MakeSilhouette("rear", 350, 250));
                arr.Add(MakeSilhouette("top", 700, 350));
            }
            return arr;
        }

        private static JsonNode MakeSilhouette(string band, int widthCm, int heightCm)
        {
            var s = JsonNode.NewObject();
            s["band"] = JsonNode.FromString(band);
            s["width_cm"] = JsonNode.FromLong(widthCm);
            s["height_cm"] = JsonNode.FromLong(heightCm);
            return s;
        }

        private static JsonNode MakeStowageBay(string acceptTag, long massKg, long? volumeL)
        {
            var bay = JsonNode.NewObject();
            bay["accepts"] = MakeStringArray(new[] { acceptTag });
            var limits = JsonNode.NewObject();
            limits["si.mass_kg"] = JsonNode.FromLong(massKg);
            if (volumeL.HasValue) limits["si.volume_l"] = JsonNode.FromLong(volumeL.Value);
            bay["limits"] = limits;
            return bay;
        }

        private static JsonNode MakeInteriorRoom(string id, string name, string kind, string shortDesc, string desc)
        {
            var r = JsonNode.NewObject();
            r["id"] = JsonNode.FromString(id);
            r["name"] = JsonNode.FromString(name);
            r["kind"] = JsonNode.FromString(kind);
            if (!string.IsNullOrEmpty(shortDesc)) r["short_desc"] = JsonNode.FromString(shortDesc);
            if (!string.IsNullOrEmpty(desc)) r["desc"] = JsonNode.FromString(desc);
            return r;
        }

        public sealed class WizardDraftQualityPreview
        {
            public int FileCount;
            public int AuditedCount;
            public StudioWorkspaceQualityRollupReport Rollup;
            public TacSimStagedCatalogOverlayModel.StudioWorkspaceCrossPackAuditReport CrossPack;
            /// <summary>This client's own audits found no error. Only the server's Check says a pack is ready.</summary>
            public bool ClientAuditsClean;
            public string Summary = string.Empty;
        }

        public static WizardDraftQualityPreview PreviewDraftQuality(
            WizardResult result,
            ContentStudioCatalog catalog = null)
        {
            var previewFiles = new List<StagedContentFile>();
            if (result != null)
            {
                if (result.Primary != null)
                {
                    previewFiles.Add(new StagedContentFile
                    {
                        Id = result.Primary.Id,
                        RepoPath = result.Primary.RepoPath,
                        CurrentDoc = result.Primary.Doc,
                    });
                }
                if (result.Companions != null)
                {
                    for (int i = 0; i < result.Companions.Count; i++)
                    {
                        var comp = result.Companions[i];
                        if (comp == null) continue;
                        previewFiles.Add(new StagedContentFile
                        {
                            Id = comp.Id,
                            RepoPath = comp.RepoPath,
                            CurrentDoc = comp.Doc,
                        });
                    }
                }
            }

            var rollup = TacSimWorkspaceQualityRollupModel.AnalyzeRollup(previewFiles, catalog);
            var crossPack = TacSimStagedCatalogOverlayModel.AuditCrossPackRefs(previewFiles, catalog);
            bool clientAuditsClean = rollup.TotalErrors == 0 && crossPack.BrokenLinksCount == 0;
            return new WizardDraftQualityPreview
            {
                FileCount = previewFiles.Count,
                AuditedCount = rollup.AuditedFiles,
                Rollup = rollup,
                CrossPack = crossPack,
                ClientAuditsClean = clientAuditsClean,
                Summary = $"Advice only, not checked by the server: Quality {rollup.OverallGrade} {rollup.OverallScore}% ({rollup.AuditedFiles}/{previewFiles.Count} audited, {rollup.TotalErrors} err, {rollup.TotalWarnings} warn) · Refs {crossPack.Grade} {crossPack.ConsistencyScore}%",
            };
        }

        public static WizardResult BuildNewCorridorDraft(
            string rawSlug,
            string rawLabel,
            string archetype = "belt_trade_spur",
            string rawOriginName = null,
            string rawTerminusName = null,
            bool includeMiningSite = true)
        {
            string slug = SanitizeSlug(rawSlug, "vesta_ceres_spur");
            string label = string.IsNullOrWhiteSpace(rawLabel) ? "Vesta-Ceres Trade Spur" : rawLabel.Trim();
            string originName = string.IsNullOrWhiteSpace(rawOriginName) ? label + " Anchor" : rawOriginName.Trim();
            string terminusName = string.IsNullOrWhiteSpace(rawTerminusName) ? label + " Terminus" : rawTerminusName.Trim();
            string arch = archetype == "outer_mining_loop" || archetype == "patrol_escort_lane" ? archetype : "belt_trade_spur";

            string packId = "tacsim.lane." + slug;
            string repoPath = "lane/" + slug + ".json";

            bool isOuter = arch == "outer_mining_loop";
            bool isPatrol = arch == "patrol_escort_lane";

            double orbitA = isOuter ? 5.15 : (isPatrol ? 1.52 : 2.36);
            int phaseA = isOuter ? 190 : (isPatrol ? 110 : 255);
            double orbitB = isOuter ? 5.45 : (isPatrol ? 2.15 : 2.77);
            int phaseB = isOuter ? 220 : (isPatrol ? 145 : 315);
            int transitSeconds = isOuter ? 518400 : (isPatrol ? 259200 : 345600);
            int routePropellant = isOuter ? 42 : (isPatrol ? 22 : 28);
            int hazard = (isOuter || isPatrol) ? 2 : 1;
            int interdiction = isPatrol ? 3 : (isOuter ? 2 : 1);
            int hubCapital = isPatrol ? 220000 : (isOuter ? 180000 : 150000);

            string bodyAId = slug + "_body_a";
            string bodyBId = slug + "_body_b";
            string locOriginId = slug + "_origin_loc";
            string locTermId = slug + "_terminus_loc";
            string locSiteId = slug + "_site_loc";
            string portOriginId = slug + "_origin_port";
            string portTermId = slug + "_terminus_port";
            string portSiteId = slug + "_site_port";
            string routeO2T = slug + "_origin_to_terminus";
            string routeT2O = slug + "_terminus_to_origin";
            string routeO2S = slug + "_origin_to_site";
            string routeS2O = slug + "_site_to_origin";
            string orgOriginId = slug + "_origin_exchange";
            string orgTermId = slug + "_terminus_exchange";

            JsonNode MakeAsk(string good, int price, int stock)
            {
                var a = JsonNode.NewObject();
                a["good"] = JsonNode.FromString(good);
                a["price_major"] = JsonNode.FromLong(price);
                a["stock"] = JsonNode.FromLong(stock);
                return a;
            }
            JsonNode MakeBid(string good, int price, int intake)
            {
                var b = JsonNode.NewObject();
                b["good"] = JsonNode.FromString(good);
                b["price_major"] = JsonNode.FromLong(price);
                b["intake"] = JsonNode.FromLong(intake);
                return b;
            }
            JsonNode MakeRouteDef(string from, string to, int durS, int prop, int haz, int intr)
            {
                var rd = JsonNode.NewObject();
                rd["from"] = JsonNode.FromString(from);
                rd["to"] = JsonNode.FromString(to);
                rd["duration_seconds"] = JsonNode.FromLong(durS);
                rd["propellant"] = JsonNode.FromLong(prop);
                var leg = JsonNode.NewObject();
                leg["to"] = JsonNode.FromString(to);
                leg["base_s"] = JsonNode.FromLong(durS);
                leg["hazard"] = JsonNode.FromLong(haz);
                leg["interdiction"] = JsonNode.FromLong(intr);
                var legs = JsonNode.NewArray();
                legs.Add(leg);
                rd["legs"] = legs;
                return rd;
            }

            var entries = JsonNode.NewObject();

            var bADef = JsonNode.NewObject();
            bADef["label"] = JsonNode.FromString(originName + " Primary");
            bADef["orbit_au"] = JsonNode.FromDouble(orbitA);
            bADef["phase_deg_at_epoch"] = JsonNode.FromLong(phaseA);
            entries[bodyAId] = WrapEntry("body", bADef);

            var bBDef = JsonNode.NewObject();
            bBDef["label"] = JsonNode.FromString(terminusName + " Primary");
            bBDef["orbit_au"] = JsonNode.FromDouble(orbitB);
            bBDef["phase_deg_at_epoch"] = JsonNode.FromLong(phaseB);
            entries[bodyBId] = WrapEntry("body", bBDef);

            var lODef = JsonNode.NewObject();
            lODef["label"] = JsonNode.FromString(originName);
            lODef["body"] = JsonNode.FromString(bodyAId);
            lODef["role"] = JsonNode.FromString("port");
            entries[locOriginId] = WrapEntry("location", lODef);

            var lTDef = JsonNode.NewObject();
            lTDef["label"] = JsonNode.FromString(terminusName);
            lTDef["body"] = JsonNode.FromString(bodyBId);
            lTDef["role"] = JsonNode.FromString("port");
            entries[locTermId] = WrapEntry("location", lTDef);

            // Origin port
            var pODef = JsonNode.NewObject();
            pODef["venue"] = JsonNode.FromString(originName);
            pODef["location"] = JsonNode.FromString(locOriginId);
            var orgO = JsonNode.NewObject();
            orgO["id"] = JsonNode.FromString(orgOriginId);
            orgO["name"] = JsonNode.FromString(originName + " Exchange");
            orgO["faction"] = JsonNode.FromString("company");
            orgO["capital_major"] = JsonNode.FromLong(hubCapital);
            var orgsO = JsonNode.NewArray(); orgsO.Add(orgO);
            pODef["orgs"] = orgsO;
            var vendO = JsonNode.NewObject();
            vendO["org"] = JsonNode.FromString(orgOriginId);
            vendO["agent"] = JsonNode.FromString(portOriginId + ".clerk");
            var asksO = JsonNode.NewArray();
            asksO.Add(MakeAsk("propellant", 45, 500));
            asksO.Add(MakeAsk("provisions", 12, 500));
            asksO.Add(MakeAsk("metals", 200, 400));
            asksO.Add(MakeAsk("volatiles", 100, 500));
            vendO["asks"] = asksO;
            var bidsO = JsonNode.NewArray();
            bidsO.Add(MakeBid("structural_alloys", 540, 200));
            bidsO.Add(MakeBid("industrial_parts", 620, 150));
            vendO["bids"] = bidsO;
            var vendsO = JsonNode.NewArray(); vendsO.Add(vendO);
            pODef["vendors"] = vendsO;
            pODef["routes"] = MakeStringArray(includeMiningSite ? new[] { routeO2T, routeO2S } : new[] { routeO2T });
            entries[portOriginId] = WrapEntry("port", pODef);

            // Terminus port
            var pTDef = JsonNode.NewObject();
            pTDef["venue"] = JsonNode.FromString(terminusName);
            pTDef["location"] = JsonNode.FromString(locTermId);
            var orgT = JsonNode.NewObject();
            orgT["id"] = JsonNode.FromString(orgTermId);
            orgT["name"] = JsonNode.FromString(terminusName + " Factor");
            orgT["faction"] = JsonNode.FromString("guild");
            orgT["capital_major"] = JsonNode.FromLong(hubCapital);
            var orgsT = JsonNode.NewArray(); orgsT.Add(orgT);
            pTDef["orgs"] = orgsT;
            var vendT = JsonNode.NewObject();
            vendT["org"] = JsonNode.FromString(orgTermId);
            vendT["agent"] = JsonNode.FromString(portTermId + ".clerk");
            var asksT = JsonNode.NewArray();
            asksT.Add(MakeAsk("propellant", 45, 500));
            asksT.Add(MakeAsk("provisions", 12, 500));
            asksT.Add(MakeAsk("structural_alloys", 400, 300));
            asksT.Add(MakeAsk("industrial_parts", 460, 250));
            vendT["asks"] = asksT;
            var bidsT = JsonNode.NewArray();
            bidsT.Add(MakeBid("metals", 280, 200));
            bidsT.Add(MakeBid("volatiles", 150, 250));
            vendT["bids"] = bidsT;
            var vendsT = JsonNode.NewArray(); vendsT.Add(vendT);
            pTDef["vendors"] = vendsT;
            pTDef["routes"] = MakeStringArray(new[] { routeT2O });
            entries[portTermId] = WrapEntry("port", pTDef);

            entries[routeO2T] = WrapEntry("route", MakeRouteDef(locOriginId, locTermId, transitSeconds, routePropellant, hazard, interdiction));
            entries[routeT2O] = WrapEntry("route", MakeRouteDef(locTermId, locOriginId, transitSeconds, routePropellant, hazard, interdiction));

            if (includeMiningSite)
            {
                var lSDef = JsonNode.NewObject();
                lSDef["label"] = JsonNode.FromString(originName + " Mining Claims");
                lSDef["body"] = JsonNode.FromString(bodyAId);
                lSDef["role"] = JsonNode.FromString("site");
                entries[locSiteId] = WrapEntry("location", lSDef);

                var pSDef = JsonNode.NewObject();
                pSDef["venue"] = JsonNode.FromString(originName + " Mining Claims");
                pSDef["location"] = JsonNode.FromString(locSiteId);
                pSDef["orgs"] = JsonNode.NewArray();
                pSDef["vendors"] = JsonNode.NewArray();
                pSDef["routes"] = MakeStringArray(new[] { routeS2O });
                var siteObj = JsonNode.NewObject();
                var tenObj = JsonNode.NewObject();
                tenObj["default"] = JsonNode.FromString("open");
                siteObj["tenure"] = tenObj;
                var blocksObj = JsonNode.NewObject();
                string[] letters = { "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "N", "O", "P" };
                for (int i = 0; i < letters.Length; i++)
                {
                    var blk = JsonNode.NewObject();
                    blk["tenure"] = JsonNode.FromString(i < 4 ? "commons" : "open");
                    blk["worked_permille"] = JsonNode.FromLong(0);
                    blocksObj[letters[i]] = blk;
                }
                siteObj["blocks"] = blocksObj;
                pSDef["site"] = siteObj;
                entries[portSiteId] = WrapEntry("port", pSDef);

                entries[routeO2S] = WrapEntry("route", MakeRouteDef(locOriginId, locSiteId, 14400, 4, 1, 0));
                entries[routeS2O] = WrapEntry("route", MakeRouteDef(locSiteId, locOriginId, 14400, 4, 1, 0));
            }

            var doc = BuildPackEnvelope(packId, "campaign_seed", entries, new string[0]);
            var res = new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = packId,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Corridor,
                    Doc = doc,
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(packId, repoPath),
                },
                Summary = $"Generated {arch} Solar Corridor {label} ({repoPath}, {(includeMiningSite ? "2 hubs + mining site" : "2 hubs")}).",
            };
            return res;
        }

        public static WizardResult BuildNewQuestPackDraft(
            string rawSlug,
            string rawLabel,
            string archetype = "station_onboarding",
            string rawStationPackId = null,
            string rawRoomEntry = null,
            string rawGiverNpc = null,
            string rawGiverNpcPack = null,
            string rawDestination = null,
            string rawRoomDetail = null)
        {
            string slug = SanitizeSlug(rawSlug, "freeport_dispatch");
            string label = string.IsNullOrWhiteSpace(rawLabel) ? "Freeport Dispatch" : rawLabel.Trim();
            string arch = archetype == "trade_delivery" || archetype == "branching_choice_arc"
                ? archetype
                : "station_onboarding";
            string stationPackId = string.IsNullOrWhiteSpace(rawStationPackId)
                ? "neighborhood.ceres_freeport"
                : rawStationPackId.Trim();
            string roomEntry = string.IsNullOrWhiteSpace(rawRoomEntry)
                ? "room.c07_exchange"
                : rawRoomEntry.Trim();
            // A public detail of the room for the look-at steps; the server refuses one the room lacks.
            string roomDetail = string.IsNullOrWhiteSpace(rawRoomDetail)
                ? "price board"
                : rawRoomDetail.Trim();
            string giverNpc = string.IsNullOrWhiteSpace(rawGiverNpc)
                ? "npc.petrossian"
                : rawGiverNpc.Trim();
            string giverNpcPack = string.IsNullOrWhiteSpace(rawGiverNpcPack)
                ? stationPackId
                : rawGiverNpcPack.Trim();
            string destination = string.IsNullOrWhiteSpace(rawDestination)
                ? "ceres"
                : rawDestination.Trim();
            string tradeOrigin = string.Equals(destination, "stickney", StringComparison.OrdinalIgnoreCase)
                ? "ceres"
                : "stickney";

            string packId = "tacsim.quests." + slug;
            string repoPath = "quests/" + slug + ".json";

            var entries = JsonNode.NewObject();
            string briefProse;
            int questCount = 2;

            JsonNode MakeQuestDef(
                string prereqQuestQualified,
                string choiceGroup,
                string choicePath,
                string title,
                string introduction,
                string completion,
                JsonNode checkpoints)
            {
                var def = JsonNode.NewObject();
                def["npc"] = JsonNode.FromString(giverNpc);
                def["npc_pack"] = JsonNode.FromString(giverNpcPack);
                if (string.IsNullOrEmpty(prereqQuestQualified))
                {
                    def["prerequisite"] = JsonNode.FromString("open");
                }
                else
                {
                    var completed = JsonNode.NewObject();
                    completed["quest"] = JsonNode.FromString(prereqQuestQualified);
                    var pre = JsonNode.NewObject();
                    pre["completed"] = completed;
                    def["prerequisite"] = pre;
                }
                if (!string.IsNullOrEmpty(choiceGroup))
                {
                    var ch = JsonNode.NewObject();
                    ch["group"] = JsonNode.FromString(choiceGroup);
                    ch["path"] = JsonNode.FromString(choicePath);
                    def["choice"] = ch;
                }
                def["title"] = JsonNode.FromString(title);
                def["introduction"] = JsonNode.FromString(introduction);
                def["destination"] = JsonNode.FromString(destination);
                def["checkpoints"] = checkpoints;
                def["completion"] = JsonNode.FromString(completion);
                return WrapEntry("quest", def);
            }

            JsonNode MakeCheckpoint(string id, string title, string instructions, string detail, JsonNode objective)
            {
                var cp = JsonNode.NewObject();
                cp["id"] = JsonNode.FromString(id);
                cp["title"] = JsonNode.FromString(title);
                cp["room_pack"] = JsonNode.FromString(stationPackId);
                cp["room_entry"] = JsonNode.FromString(roomEntry);
                if (!string.IsNullOrEmpty(detail))
                {
                    cp["detail"] = JsonNode.FromString(detail);
                }
                cp["instructions"] = JsonNode.FromString(instructions);
                if (objective != null)
                {
                    cp["objective"] = objective;
                }
                return cp;
            }

            JsonNode MakeTradeObj()
            {
                var o = JsonNode.NewObject();
                o["kind"] = JsonNode.FromString("trade");
                o["origin"] = JsonNode.FromString(tradeOrigin);
                o["destination"] = JsonNode.FromString(destination);
                o["commodity"] = JsonNode.FromString("industrial_parts");
                o["quantity"] = JsonNode.FromLong(1);
                return o;
            }

            JsonNode MakeSurveyObj(string mode)
            {
                var o = JsonNode.NewObject();
                o["kind"] = JsonNode.FromString("survey");
                o["mode"] = JsonNode.FromString(mode);
                return o;
            }

            JsonNode MakeCoopObj()
            {
                var o = JsonNode.NewObject();
                o["kind"] = JsonNode.FromString("coop_enrolment");
                return o;
            }

            if (arch == "station_onboarding")
            {
                string q1 = $"quest.{slug}_arrival";
                string q2 = $"quest.{slug}_credentials";
                briefProse = $"{label} offers a two-step station orientation: reading the {roomDetail} and confirming cooperative enrollment.";

                var cps1 = JsonNode.NewArray();
                cps1.Add(MakeCheckpoint(
                    "check_board",
                    $"Read the {roomDetail}",
                    $"Look at the {roomDetail} in the room, then report back to record your orientation.",
                    roomDetail,
                    null));
                entries[q1] = MakeQuestDef(
                    null,
                    null,
                    null,
                    $"{label}: Port Orientation",
                    $"Welcome aboard for {label}. Take a look at the {roomDetail}, then check back in at the desk.",
                    "Orientation confirmed. You now know your way to the desk and back.",
                    cps1);

                var cps2 = JsonNode.NewArray();
                cps2.Add(MakeCheckpoint(
                    "confirm_coop",
                    "Confirm cooperative enrollment status",
                    "Review the cooperative charter terms at the desk and verify your enrollment to close out the dossier.",
                    null,
                    MakeCoopObj()));
                entries[q2] = MakeQuestDef(
                    $"{packId}/{q1}",
                    null,
                    null,
                    $"{label}: Cooperative Papers",
                    $"Once oriented for {label}, review the cooperative charter terms and confirm your enrollment at the desk if it fits your plans.",
                    "Cooperative credentials verified and logged for station dispatch.",
                    cps2);
            }
            else if (arch == "trade_delivery")
            {
                string q1 = $"quest.{slug}_dispatch";
                string q2 = $"quest.{slug}_survey";
                briefProse = $"{label} pairs an optional fittings freight run with follow-up orbital survey readings.";

                var cps1 = JsonNode.NewArray();
                cps1.Add(MakeCheckpoint(
                    "deliver_parts",
                    $"Deliver industrial parts from {tradeOrigin} to {destination}",
                    $"Buy at least one tonne of industrial parts at {tradeOrigin}, sail to {destination}, sell into a live bid, and report back.",
                    null,
                    MakeTradeObj()));
                entries[q1] = MakeQuestDef(
                    null,
                    null,
                    null,
                    $"{label}: Fittings Consignment",
                    $"For {label}, pick up a tonne of industrial parts at {tradeOrigin} and settle a live delivery at {destination}.",
                    "Consignment delivery verified on the port manifest and logged cleanly.",
                    cps1);

                var cps2 = JsonNode.NewArray();
                cps2.Add(MakeCheckpoint(
                    "site_scan",
                    "Complete a broad surface scan",
                    "Run a surface scan on an active claims site and log the receipt at the exchange desk.",
                    null,
                    MakeSurveyObj("scan")));
                cps2.Add(MakeCheckpoint(
                    "site_sound",
                    "Complete a close surface sounding",
                    "Follow the scan with a surface sounding on the same or another site, then return to close out the survey.",
                    null,
                    MakeSurveyObj("sound")));
                entries[q2] = MakeQuestDef(
                    $"{packId}/{q1}",
                    null,
                    null,
                    $"{label}: Surface Readings",
                    $"With the freight leg settled for {label}, gather both a broad surface scan and a close sounding on an active site.",
                    "Both surface scan and sounding receipts verified without disclosing private chart data.",
                    cps2);
            }
            else
            {
                questCount = 3;
                string qRoot = $"quest.{slug}_briefing";
                string qTrade = $"quest.{slug}_trade_branch";
                string qSurvey = $"quest.{slug}_survey_branch";
                string choiceGroup = $"tacsim.{slug}_branch";
                briefProse = $"{label} begins with an open briefing and branches into two mutually exclusive contracts: commercial freight or field survey.";

                var cpsRoot = JsonNode.NewArray();
                cpsRoot.Add(MakeCheckpoint(
                    "review_brief",
                    $"Read the {roomDetail}",
                    $"Look at the {roomDetail} in the room, then return to pick your follow-up assignment.",
                    roomDetail,
                    null));
                entries[qRoot] = MakeQuestDef(
                    null,
                    null,
                    null,
                    $"{label}: Operations Briefing",
                    $"Read the {roomDetail} for {label} before choosing either the freight contract or the survey assignment.",
                    "Briefing logged. Both the commercial freight path and the survey path are now open.",
                    cpsRoot);

                var cpsTrade = JsonNode.NewArray();
                cpsTrade.Add(MakeCheckpoint(
                    "branch_trade",
                    $"Complete {tradeOrigin}-to-{destination} freight delivery",
                    $"Purchase industrial parts at {tradeOrigin}, sell them at {destination}, and return to confirm settlement.",
                    null,
                    MakeTradeObj()));
                entries[qTrade] = MakeQuestDef(
                    $"{packId}/{qRoot}",
                    choiceGroup,
                    "trade",
                    $"{label}: Commercial Freight Path",
                    $"Choose the freight track for {label} to haul industrial parts from {tradeOrigin} into {destination}. Selecting this branch closes the survey alternative.",
                    "Commercial freight branch completed and credited to your station record.",
                    cpsTrade);

                var cpsSurvey = JsonNode.NewArray();
                cpsSurvey.Add(MakeCheckpoint(
                    "branch_scan",
                    "Log a fresh surface scan",
                    "Complete a surface scan at an active site and check in at the exchange desk.",
                    null,
                    MakeSurveyObj("scan")));
                cpsSurvey.Add(MakeCheckpoint(
                    "branch_sound",
                    "Log a matching surface sounding",
                    "Complete a surface sounding and return to finalize the field survey branch.",
                    null,
                    MakeSurveyObj("sound")));
                entries[qSurvey] = MakeQuestDef(
                    $"{packId}/{qRoot}",
                    choiceGroup,
                    "survey",
                    $"{label}: Field Survey Path",
                    $"Choose the instrument track for {label} to log a fresh scan and sounding on an active site. Selecting this branch closes the freight alternative.",
                    "Field survey branch completed and verified at the exchange desk.",
                    cpsSurvey);
            }

            // The server fills in each pack that a quest names, at its live version.
            var doc = BuildPackEnvelope(packId, "campaign_seed", entries, new string[0]);
            var brief = JsonNode.NewObject();
            brief["prose"] = JsonNode.FromString(briefProse);
            doc["brief"] = brief;

            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = packId,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Quests,
                    Doc = doc,
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(packId, repoPath),
                },
                Summary = $"Generated {arch} quest pack {label} ({repoPath}, {questCount} quests).",
            };
        }

        /// <summary>
        /// A Tactical Arena pack on the shipped Proving Ground, the one arena ground that every world
        /// has. The compact archetype takes the ground's south-west quarter.
        /// </summary>
        public static WizardResult BuildNewArenaDraft(
            string rawSlug,
            string rawLabel,
            string archetype = "crossroads_skirmish",
            string rawUnitId = null,
            int? rawHoldSeconds = null)
        {
            string slug = SanitizeSlug(rawSlug, "dust_basin");
            string label = string.IsNullOrWhiteSpace(rawLabel) ? "Dust Basin" : rawLabel.Trim();
            string arch = archetype == "twin_ridge_assault" || archetype == "proving_duel_ground"
                ? archetype
                : "crossroads_skirmish";
            string unitId = string.IsNullOrWhiteSpace(rawUnitId) ? "tacsim.unit.line_tank" : rawUnitId.Trim();
            int defaultHoldS = arch == "twin_ridge_assault" ? 180 : arch == "proving_duel_ground" ? 90 : 120;
            int holdSeconds = rawHoldSeconds.HasValue
                ? Math.Max(10, Math.Min(3600, rawHoldSeconds.Value))
                : defaultHoldS;

            string packId = "tacsim.pack." + slug;
            string entryId = "tacsim.arena." + slug;
            string repoPath = "arenas/" + slug + ".json";
            bool isCompact = arch == "proving_duel_ground";
            int cols = isCompact ? 128 : 256;
            int rows = isCompact ? 128 : 256;
            int redEdgeX = 15;
            int blueStartX = cols - 16;
            int radiusCells = arch == "twin_ridge_assault" ? 8 : isCompact ? 5 : 6;

            var nodes = new List<(string id, int x, int y)>();
            var edges = new List<(string a, string b)>();
            var spots = new List<(string name, int x, int y)>();
            // The Proving Ground (tacsim::ground): a river at columns 62 to 66 with a ford at rows 92 to
            // 102, a road along row 97, and one along column 129.
            nodes.Add(("muster_red", 8, 97));
            if (isCompact)
            {
                nodes.Add(("west_bank", 32, 97));
                nodes.Add(("ford", 64, 97));
                nodes.Add(("east_bank", 96, 97));
                nodes.Add(("muster_blue", 120, 97));

                edges.Add(("muster_red", "west_bank"));
                edges.Add(("west_bank", "ford"));
                edges.Add(("ford", "east_bank"));
                edges.Add(("east_bank", "muster_blue"));

                spots.Add(("West Bank", 32, 97));
                spots.Add(("Central Ford", 64, 97));
                spots.Add(("East Bank", 96, 97));
            }
            else
            {
                nodes.Add(("west_ford", 64, 97));
                nodes.Add(("xroads", 129, 97));
                nodes.Add(("east_road", 200, 97));
                nodes.Add(("muster_blue", 248, 97));
                nodes.Add(("north_road", 129, 192));
                nodes.Add(("south_road", 129, 32));

                edges.Add(("muster_red", "west_ford"));
                edges.Add(("west_ford", "xroads"));
                edges.Add(("xroads", "east_road"));
                edges.Add(("east_road", "muster_blue"));
                edges.Add(("xroads", "north_road"));
                edges.Add(("xroads", "south_road"));

                if (arch == "twin_ridge_assault")
                {
                    nodes.Add(("north_barn", 106, 194));
                    nodes.Add(("east_compound", 208, 148));

                    edges.Add(("north_road", "north_barn"));
                    edges.Add(("east_road", "east_compound"));
                }

                spots.Add(("West Ford", 64, 97));
                spots.Add(("Central Crossroads", 129, 97));
                spots.Add(("East Road", 200, 97));
                spots.Add(("North Road", 129, 192));
                spots.Add(("South Road", 129, 32));
            }

            (int x, int y)[] redOffsets = arch == "twin_ridge_assault"
                ? new[] { (6, 97), (6, 95), (6, 99), (6, 93), (6, 101), (4, 94) }
                : isCompact
                    ? new[] { (6, 97), (4, 97) }
                    : new[] { (6, 97), (6, 95), (6, 99), (6, 93) };

            var def = JsonNode.NewObject();
            def["label"] = JsonNode.FromString(label);
            def["pack"] = JsonNode.FromString("tacsim.proving_ground");
            def["region"] = JsonNode.FromString("region.proving_ground");
            def["tiles"] = MakeStringArray(isCompact
                ? new[] { "field.q0_0" }
                : new[] { "field.q0_0", "field.q1_0", "field.q0_1", "field.q1_1" });
            var originArr = JsonNode.NewArray();
            originArr.Add(JsonNode.FromLong(20000));
            originArr.Add(JsonNode.FromLong(20000));
            def["origin_m"] = originArr;
            def["cols"] = JsonNode.FromLong(cols);
            def["rows"] = JsonNode.FromLong(rows);
            def["cell_cm"] = JsonNode.FromLong(1000);

            var zonesArr = JsonNode.NewArray();
            var zRed = JsonNode.NewObject();
            zRed["team"] = JsonNode.FromString("red");
            zRed["x0"] = JsonNode.FromLong(0);
            zRed["y0"] = JsonNode.FromLong(0);
            zRed["x1"] = JsonNode.FromLong(redEdgeX);
            zRed["y1"] = JsonNode.FromLong(rows - 1);
            zonesArr.Add(zRed);
            var zBlue = JsonNode.NewObject();
            zBlue["team"] = JsonNode.FromString("blue");
            zBlue["x0"] = JsonNode.FromLong(blueStartX);
            zBlue["y0"] = JsonNode.FromLong(0);
            zBlue["x1"] = JsonNode.FromLong(cols - 1);
            zBlue["y1"] = JsonNode.FromLong(rows - 1);
            zonesArr.Add(zBlue);
            def["entry_zones"] = zonesArr;

            var spotsArr = JsonNode.NewArray();
            for (int i = 0; i < spots.Count; i++)
            {
                var sp = JsonNode.NewObject();
                sp["name"] = JsonNode.FromString(spots[i].name);
                sp["x"] = JsonNode.FromLong(spots[i].x);
                sp["y"] = JsonNode.FromLong(spots[i].y);
                spotsArr.Add(sp);
            }
            def["key_spots"] = spotsArr;

            var wpObj = JsonNode.NewObject();
            var nodesArr = JsonNode.NewArray();
            for (int i = 0; i < nodes.Count; i++)
            {
                var n = JsonNode.NewObject();
                n["id"] = JsonNode.FromString(nodes[i].id);
                n["x"] = JsonNode.FromLong(nodes[i].x);
                n["y"] = JsonNode.FromLong(nodes[i].y);
                nodesArr.Add(n);
            }
            var edgesArr = JsonNode.NewArray();
            for (int i = 0; i < edges.Count; i++)
            {
                var e = JsonNode.NewArray();
                e.Add(JsonNode.FromString(edges[i].a));
                e.Add(JsonNode.FromString(edges[i].b));
                edgesArr.Add(e);
            }
            wpObj["nodes"] = nodesArr;
            wpObj["edges"] = edgesArr;
            def["waypoints"] = wpObj;

            var modesArr = JsonNode.NewArray();
            var mHold = JsonNode.NewObject();
            mHold["mode"] = JsonNode.FromString("hold");
            mHold["spot"] = JsonNode.FromString(isCompact ? "Central Ford" : "Central Crossroads");
            mHold["radius_cells"] = JsonNode.FromLong(radiusCells);
            mHold["hold_ms"] = JsonNode.FromLong(holdSeconds * 1000L);
            modesArr.Add(mHold);
            def["modes"] = modesArr;

            var tanksArr = JsonNode.NewArray();
            for (int i = 0; i < redOffsets.Length; i++)
            {
                var t = JsonNode.NewObject();
                t["id"] = JsonNode.FromString($"red_{i + 1}");
                t["name"] = JsonNode.FromString($"Red Tank {i + 1}");
                t["team"] = JsonNode.FromString("red");
                t["x"] = JsonNode.FromLong(redOffsets[i].x);
                t["y"] = JsonNode.FromLong(redOffsets[i].y);
                t["heading_mdeg"] = JsonNode.FromLong(90000);
                t["unit"] = JsonNode.FromString(unitId);
                tanksArr.Add(t);
            }
            for (int i = 0; i < redOffsets.Length; i++)
            {
                var t = JsonNode.NewObject();
                t["id"] = JsonNode.FromString($"blue_{i + 1}");
                t["name"] = JsonNode.FromString($"Blue Tank {i + 1}");
                t["team"] = JsonNode.FromString("blue");
                t["x"] = JsonNode.FromLong(cols - 1 - redOffsets[i].x);
                t["y"] = JsonNode.FromLong(redOffsets[i].y);
                t["heading_mdeg"] = JsonNode.FromLong(270000);
                t["unit"] = JsonNode.FromString(unitId);
                tanksArr.Add(t);
            }
            def["tanks"] = tanksArr;
            def["note"] = JsonNode.FromString($"Created via Content Studio Arena Wizard on the Proving Ground ({arch}, {cols}x{rows}, {redOffsets.Length}v{redOffsets.Length}).");

            var entries = JsonNode.NewObject();
            entries[entryId] = WrapEntry("arena", def);
            var doc = BuildPackEnvelope(packId, "campaign_seed", entries, new string[0]);

            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = packId,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Components,
                    Doc = doc,
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(packId, repoPath),
                },
                Summary = $"Generated {arch} tactical arena {label} ({repoPath}, {cols}x{rows}, {redOffsets.Length}v{redOffsets.Length}).",
            };
        }

        public static WizardResult BuildNewEncounterDraft(
            string rawSlug,
            string rawLabel,
            string archetype = "frontier_skirmish",
            string rawSitePortId = null,
            string rawCarrierUnit = null,
            string rawPrimaryHullUnit = null,
            string rawHeavyHullUnit = null)
        {
            string slug = SanitizeSlug(rawSlug, "belt_raiders");
            string label = string.IsNullOrWhiteSpace(rawLabel) ? "Belt Raiders" : rawLabel.Trim();
            string arch = archetype == "convoy_interdiction" || archetype == "heavy_raider_gauntlet"
                ? archetype
                : "frontier_skirmish";
            string sitePortId = string.IsNullOrWhiteSpace(rawSitePortId) ? "ahuna_port" : rawSitePortId.Trim();
            string carrierUnit = string.IsNullOrWhiteSpace(rawCarrierUnit) ? "tacsim.unit.dray" : rawCarrierUnit.Trim();
            string primaryHullUnit = string.IsNullOrWhiteSpace(rawPrimaryHullUnit) ? "tacsim.unit.line_tank" : rawPrimaryHullUnit.Trim();
            string heavyHullUnit = string.IsNullOrWhiteSpace(rawHeavyHullUnit) ? "tacsim.unit.heavy_mk1" : rawHeavyHullUnit.Trim();

            string packId = "tacsim.field." + slug;
            string repoPath = "field/" + slug + ".json";

            var raiders = JsonNode.NewArray();
            int totalHulls = 0;

            void AddWave(
                string suffix,
                string waveLabel,
                string leader,
                string org,
                int resolvePermille,
                string carrierName,
                int cellX, int cellY,
                int rampX, int rampY,
                int headingMdeg,
                (string unit, string name)[] hulls,
                int presenceFlights,
                int oreKg,
                int cooldownIcS)
            {
                totalHulls += hulls.Length;
                var party = JsonNode.NewObject();
                party["id"] = JsonNode.FromString($"tacsim.raider.{slug}_{suffix}");
                party["label"] = JsonNode.FromString(waveLabel);
                party["leader"] = JsonNode.FromString(leader);
                // The server takes an organization once in the table.
                party["organization"] = JsonNode.FromString(raiders.Count == 0 ? org : $"{org} {raiders.Count + 1}");
                party["resolve_permille"] = JsonNode.FromLong(resolvePermille);
                party["site"] = JsonNode.FromString(sitePortId);

                var carrier = JsonNode.NewObject();
                carrier["unit"] = JsonNode.FromString(carrierUnit);
                carrier["name"] = JsonNode.FromString(carrierName);
                var cellArr = JsonNode.NewArray();
                cellArr.Add(JsonNode.FromLong(cellX));
                cellArr.Add(JsonNode.FromLong(cellY));
                carrier["cell"] = cellArr;
                carrier["heading_mdeg"] = JsonNode.FromLong(headingMdeg);
                var rampArr = JsonNode.NewArray();
                rampArr.Add(JsonNode.FromLong(rampX));
                rampArr.Add(JsonNode.FromLong(rampY));
                carrier["ramp"] = rampArr;
                party["carrier"] = carrier;

                var unitsArr = JsonNode.NewArray();
                for (int i = 0; i < hulls.Length; i++)
                {
                    var u = JsonNode.NewObject();
                    u["unit"] = JsonNode.FromString(hulls[i].unit);
                    u["name"] = JsonNode.FromString(hulls[i].name);
                    u["heading_mdeg"] = JsonNode.FromLong(headingMdeg);
                    unitsArr.Add(u);
                }
                party["units"] = unitsArr;

                var dir = JsonNode.NewObject();
                dir["presence_flights"] = JsonNode.FromLong(presenceFlights);
                dir["ore_kg"] = JsonNode.FromLong(oreKg);
                dir["cooldown_ic_s"] = JsonNode.FromLong(cooldownIcS);
                dir["threat"] = JsonNode.FromLong(hulls.Length);
                party["director"] = dir;

                raiders.Add(party);
            }

            if (arch == "convoy_interdiction")
            {
                AddWave("picket", label + " Picket", "Dario Kest", label + " Corsairs", 500, label + " Cutter", 24, -6, 27, -6, 90000,
                    new[] { (primaryHullUnit, label + " Picket One"), (primaryHullUnit, label + " Picket Two") },
                    2, 800, 28800);
                AddWave("ambush", label + " Ambush", "Maren Voss", label + " Corsairs", 650, label + " Lander", -28, 10, -25, 10, 90000,
                    new[] { (primaryHullUnit, label + " Ambush One"), (primaryHullUnit, label + " Ambush Two"), (primaryHullUnit, label + " Ambush Three") },
                    3, 1500, 36000);
                AddWave("interdictor", label + " Interdictors", "Sora Lind", label + " Corsairs", 750, label + " Heavy Barge", 38, 16, 41, 16, 270000,
                    new[] { (primaryHullUnit, label + " Escort One"), (primaryHullUnit, label + " Escort Two"), (primaryHullUnit, label + " Escort Three"), (heavyHullUnit, label + " Hammer") },
                    4, 2400, 43200);
            }
            else if (arch == "heavy_raider_gauntlet")
            {
                AddWave("vanguard", label + " Vanguard", "Renn Taro", label + " Bastion", 600, label + " Vanguard Barge", 28, -8, 31, -8, 90000,
                    new[] { (primaryHullUnit, label + " Vanguard One"), (primaryHullUnit, label + " Vanguard Two"), (primaryHullUnit, label + " Vanguard Three") },
                    3, 1000, 28800);
                AddWave("breach", label + " Breach Column", "Kira Solis", label + " Bastion", 750, label + " Breach Barge", 36, 10, 39, 10, 270000,
                    new[] { (primaryHullUnit, label + " Breach One"), (primaryHullUnit, label + " Breach Two"), (primaryHullUnit, label + " Breach Three"), (heavyHullUnit, label + " Anvil") },
                    4, 2000, 43200);
                AddWave("siege", label + " Siege Line", "Vex Korin", label + " Bastion", 900, label + " Siege Barge", 42, -14, 39, -14, 270000,
                    new[] { (heavyHullUnit, label + " Siege One"), (heavyHullUnit, label + " Siege Two"), (heavyHullUnit, label + " Siege Three"), (primaryHullUnit, label + " Escort One"), (primaryHullUnit, label + " Escort Two"), (primaryHullUnit, label + " Escort Three") },
                    5, 3200, 57600);
            }
            else
            {
                AddWave("scouts", label + " Scouts", "Varga Kest", label + " Outriders", 450, label + " Skiff", 26, -4, 29, -4, 90000,
                    new[] { (primaryHullUnit, label + " Scout One"), (primaryHullUnit, label + " Scout Two") },
                    2, 600, 28800);
                AddWave("line", label + " Raiders", "Oda Marrin", label + " Syndicate", 650, label + " Barge", 36, 12, 39, 12, 270000,
                    new[] { (primaryHullUnit, label + " Raider One"), (primaryHullUnit, label + " Raider Two"), (primaryHullUnit, label + " Raider Three") },
                    3, 1200, 43200);
            }

            int waveCount = raiders.AsArray().Count;
            var doc = JsonNode.NewObject();
            doc["schema"] = JsonNode.FromLong(5);
            doc["brief"] = JsonNode.FromString($"{label} frontier raider encounter table ({arch}, {waveCount} escalating waves targeting {sitePortId}) created via Content Studio Encounter Wizard.");
            doc["raiders"] = raiders;

            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = packId,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Components,
                    Doc = doc,
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(packId, repoPath),
                },
                Summary = $"Generated {arch} frontier raider table {label} ({repoPath}, {waveCount} waves, {totalHulls} hulls).",
            };
        }

        public static WizardResult BuildNewCastPackDraft(
            string rawSlug,
            string rawLabel,
            string archetype = "station_operations",
            string rawStationPackId = null,
            string rawPrimaryRoom = null,
            string rawSecondaryRoom = null)
        {
            string slug = SanitizeSlug(rawSlug, "vesta_hub");
            string label = string.IsNullOrWhiteSpace(rawLabel) ? "Vesta Hub" : rawLabel.Trim();
            string arch = archetype == "trade_consortium" || archetype == "frontier_garrison"
                ? archetype
                : "station_operations";
            string stationPackId = string.IsNullOrWhiteSpace(rawStationPackId)
                ? "neighborhood.ceres_freeport"
                : rawStationPackId.Trim();
            string primaryRoom = string.IsNullOrWhiteSpace(rawPrimaryRoom)
                ? "room.c04_concourse"
                : rawPrimaryRoom.Trim();
            string secondaryRoom = string.IsNullOrWhiteSpace(rawSecondaryRoom)
                ? primaryRoom
                : rawSecondaryRoom.Trim();

            string packId = "tacsim.cast." + slug;
            string repoPath = "cast/" + slug + ".json";
            string loreTag = "hub_" + slug;
            string loreEntryId = $"lore.{slug}_briefing";

            var entries = JsonNode.NewObject();

            void AddLore(params (string tier, string subject, string fact)[] facts)
            {
                var def = JsonNode.NewObject();
                def["tag"] = JsonNode.FromString(loreTag);
                var arr = JsonNode.NewArray();
                for (int i = 0; i < facts.Length; i++)
                {
                    var f = JsonNode.NewObject();
                    f["tier"] = JsonNode.FromString(facts[i].tier);
                    f["subject"] = JsonNode.FromString(facts[i].subject);
                    f["fact"] = JsonNode.FromString(facts[i].fact);
                    arr.Add(f);
                }
                def["entries"] = arr;
                entries[loreEntryId] = WrapEntry("lore", def);
            }

            void AddNpc(
                string suffix,
                string name,
                string tier,
                string room,
                string persona,
                string background,
                string speechStyle,
                string[] goals,
                string[] knows,
                string[] doesNotKnow,
                string[] fallback,
                string[] interfaces,
                string[] commandRefs)
            {
                var prof = JsonNode.NewObject();
                prof["persona"] = JsonNode.FromString(persona);
                prof["background"] = JsonNode.FromString(background);
                prof["speech_style"] = JsonNode.FromString(speechStyle);
                prof["goals"] = MakeStringArray(goals);
                prof["knows"] = MakeStringArray(knows);
                prof["does_not_know"] = MakeStringArray(doesNotKnow);
                prof["fallback"] = MakeStringArray(fallback);
                prof["interfaces"] = MakeStringArray(interfaces);
                prof["command_refs"] = MakeStringArray(commandRefs);

                var def = JsonNode.NewObject();
                def["name"] = JsonNode.FromString(name);
                def["tier"] = JsonNode.FromString(tier);
                def["room_pack"] = JsonNode.FromString(stationPackId);
                def["room"] = JsonNode.FromString(room);
                def["tags"] = MakeStringArray(new[] { loreTag });
                def["profile"] = prof;

                entries[$"npc.{slug}_{suffix}"] = WrapEntry("npc", def);
            }

            if (arch == "trade_consortium")
            {
                AddLore(
                    ("public", $"{label} exchange ledger", $"{label} posts verified commodity asks and bids along the main gallery every shift change."),
                    ("guarded", $"{label} credit reserve", "Consortium factors settle bulk ore lots in cleared credits once assay seals pass berth inspection."));
                AddNpc(
                    "factor",
                    $"{label} Chief Factor",
                    "major",
                    primaryRoom,
                    $"Seasoned commodity broker coordinating spot bids, charter ledgers, and exchange terms at {label}.",
                    $"Has balanced multi-port freight ledgers and consortium reserves across {label} for years.",
                    "Measured, exact, and anchored in tonnage and credit spreads.",
                    new[] { "Keep exchange quotes liquid and freight contracts settled cleanly." },
                    new[] { $"{label} spot commodity prices, consortium terms, and active trade lanes." },
                    new[] { "Private competitor bids or off-ledger salvage deals." },
                    new[] { $"Quotes for {label} are posted live on the board; bring manifests to the counter." },
                    new[] { "quest", "help" },
                    new[] { "+quest", "+market" });
                AddNpc(
                    "assayer",
                    $"{label} Ore Assayer",
                    "minor",
                    secondaryRoom,
                    $"Methodical metallurgist testing belt ore purity, moisture content, and grade certificates at {label}.",
                    "Runs spectrographic benches beside the cargo locks to stamp incoming alloy lots.",
                    "Dry, technical, and concise.",
                    new[] { "Certify cargo purity accurately before settlement." },
                    new[] { $"{label} ore grading thresholds, smelter intakes, and sample queues." },
                    new[] { "Long-range fleet movements outside the trade corridor." },
                    new[] { "Leave ore samples on the tray; purity stamps clear in order of arrival." },
                    new[] { "help" },
                    new[] { "+market" });
                AddNpc(
                    "clerk",
                    $"{label} Manifest Clerk",
                    "minor",
                    primaryRoom,
                    $"Quick-minded customs and cooperative registry clerk logging incoming freight bills at {label}.",
                    $"Maintains cooperative member rolls and dockside bond clearances at {label}.",
                    "Crisp, polite, and organized.",
                    new[] { "Clear cooperative bills and berth chits without backlog." },
                    new[] { $"{label} cooperative enrollment rules, tariffs, and manifest filings." },
                    new[] { "Unregistered cargo holds outside customs inspection." },
                    new[] { "Keep your manifest number handy and I can stamp your clearance right away." },
                    new[] { "coop", "help" },
                    new[] { "+coop" });
            }
            else if (arch == "frontier_garrison")
            {
                AddLore(
                    ("public", $"{label} watch standing orders", $"{label} garrison pickets monitor approach vectors and publish corridor hazard advisories every watch."),
                    ("guarded", $"{label} escort response", $"Armed patrol cutters deploy from {label} whenever transponder squawks flag raider interdiction."));
                AddNpc(
                    "commander",
                    $"{label} Watch Commander",
                    "major",
                    primaryRoom,
                    $"Disciplined tactical watch officer directing perimeter pickets and convoy advisories from {label}.",
                    $"Has commanded frontier picket rotations and docking security at {label} through several belt seasons.",
                    "Clipped, steady, and focused on bearings and threat windows.",
                    new[] { "Keep approach corridors clear and coordinate escort readiness." },
                    new[] { $"{label} patrol schedules, raider sighting logs, and defensive readiness." },
                    new[] { "Private merchant profit margins or civilian passenger itineraries." },
                    new[] { $"Watch board at {label} is current; report any unscheduled burns immediately." },
                    new[] { "quest", "help" },
                    new[] { "+quest", "+ship" });
                AddNpc(
                    "warden",
                    $"{label} Patrol Warden",
                    "minor",
                    secondaryRoom,
                    $"Alert dockside security warden inspecting hull transponders and ordnance locks at {label}.",
                    $"Handles lock-side safety checks and cutter turnaround briefs for {label}.",
                    "Direct, vigilant, and plainspoken.",
                    new[] { "Verify safe weapon locks and clean departure clearances." },
                    new[] { $"{label} airlock protocols, cutter refit bays, and berth safety codes." },
                    new[] { "Encrypted high-command fleet dispatches." },
                    new[] { "Transponders stay active inside approach range; check the board for clearance slots." },
                    new[] { "help" },
                    new[] { "+ship" });
                AddNpc(
                    "liaison",
                    $"{label} Corridor Liaison",
                    "minor",
                    primaryRoom,
                    $"Resourceful civil-defense coordinator linking merchant cooperatives with {label} escort briefings.",
                    $"Coordinates joint convoy registries and mutual-aid notices across {label}.",
                    "Calm, practical, and reassuring.",
                    new[] { "Enroll independent haulers into corridor watch advisories." },
                    new[] { $"{label} cooperative watch schedules, escort sign-ups, and shelter drills." },
                    new[] { "Private syndicate drop points." },
                    new[] { "Log your hull on the cooperative watch slate before undocking into outer lanes." },
                    new[] { "coop", "help" },
                    new[] { "+coop" });
            }
            else
            {
                AddLore(
                    ("public", $"{label} berthing schedule", $"{label} rotates freighter berths on a strict four-hour window with priority for water and fuel carriers."),
                    ("guarded", $"{label} deck maintenance", $"Station crews inspect airlock seals and cargo gantry rails across {label} prior to every heavy offload."));
                AddNpc(
                    "dockmaster",
                    $"{label} Dockmaster",
                    "major",
                    primaryRoom,
                    $"Calm, exacting berthing officer keeping freighter arrivals and airlock clearances orderly at {label}.",
                    $"Has overseen docking manifests, tug schedules, and berth traffic at {label} for a decade.",
                    "Crisp, practical, and attentive to mass and clearance timings.",
                    new[] { "Keep berths cycling smoothly and departure manifests accurate." },
                    new[] { $"{label} berth traffic, deck layout, and corridor arrival windows." },
                    new[] { "Sealed military movement orders outside local traffic control." },
                    new[] { $"Berth slate for {label} is open on my console; state your hull and lock number." },
                    new[] { "quest", "help" },
                    new[] { "+quest", "+ship" });
                AddNpc(
                    "dispatcher",
                    $"{label} Berth Dispatcher",
                    "minor",
                    secondaryRoom,
                    $"Sharp-eyed cargo traffic coordinator routing freight carts and exchange deliveries around {label}.",
                    $"Tracks spot board movements and dock-to-exchange transfers throughout {label}.",
                    "Brisk, numbers-focused, and matter-of-fact.",
                    new[] { "Route cargo manifests cleanly between airlocks and trade floors." },
                    new[] { $"{label} cargo queues, exchange boards, and transfer delays." },
                    new[] { "Private broker credit lines." },
                    new[] { "Check the live board for bay assignments; cargo bays clear in manifest order." },
                    new[] { "help" },
                    new[] { "+market" });
                AddNpc(
                    "quartermaster",
                    $"{label} Hull Quartermaster",
                    "minor",
                    primaryRoom,
                    $"Dependable maintenance lead organizing spare gaskets, tool loans, and cooperative yard slots at {label}.",
                    $"Keeps repair lockers stocked and cooperative deck crews equipped at {label}.",
                    "Grounded, steady, and plain.",
                    new[] { "Keep station utilities pressurized and cooperative hulls serviced." },
                    new[] { $"{label} repair bay bookings, cooperative dues, and spare part inventories." },
                    new[] { "Deep-belt exploration claims beyond registered charts." },
                    new[] { "Sign the yard log for spare seals or cooperative workshop time." },
                    new[] { "coop", "help" },
                    new[] { "+coop" });
            }

            // The server fills in the station that the cast stands in, at its live version.
            var doc = BuildPackEnvelope(packId, "campaign_seed", entries, new string[0]);

            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = packId,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Npcs,
                    Doc = doc,
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(packId, repoPath),
                },
                Summary = $"Generated {arch} cast pack {label} ({repoPath}, 3 cast members, 1 lore pool).",
            };
        }

        private static int NearestGroundResolution(int cm)
        {
            int best = GroundResolutionsCm[0];
            for (int i = 1; i < GroundResolutionsCm.Length; i++)
            {
                if (Math.Abs(GroundResolutionsCm[i] - cm) < Math.Abs(best - cm)) best = GroundResolutionsCm[i];
            }
            return best;
        }

        public static WizardResult BuildNewRegionBiomeDraft(
            string rawSlug,
            string rawLabel,
            string archetype = "regolith_crater_basin",
            string rawBody = null,
            int? rawGroundResolutionCm = null)
        {
            string slug = SanitizeSlug(rawSlug, "vesta_basin");
            string label = string.IsNullOrWhiteSpace(rawLabel) ? "Vesta Basin" : rawLabel.Trim();
            string arch = archetype == "orbital_belt_cluster" || archetype == "canyon_ice_shelf"
                ? archetype
                : "regolith_crater_basin";
            bool isOrbital = arch == "orbital_belt_cluster";
            bool isIce = arch == "canyon_ice_shelf";
            string defaultBody = isOrbital ? "ceres" : isIce ? "europa" : "vesta";
            string body = string.IsNullOrWhiteSpace(rawBody) ? defaultBody : rawBody.Trim();
            int groundResCm = rawGroundResolutionCm.HasValue
                ? NearestGroundResolution(rawGroundResolutionCm.Value)
                : 1000;

            string packId = "region." + slug;
            string repoPath = "atlas/region." + slug + ".json";
            string regionKind = isOrbital ? "orbital" : "surface";
            int extW = isOrbital ? 400 : isIce ? 1000 : 800;
            int extH = isOrbital ? 400 : isIce ? 600 : 800;
            string areaStr = isOrbital ? "0.16" : isIce ? "0.6" : "0.64";

            JsonNode MakePt(int x, int y)
            {
                var p = JsonNode.NewArray();
                p.Add(JsonNode.FromLong(x));
                p.Add(JsonNode.FromLong(y));
                return p;
            }

            JsonNode MakePoly(params (int x, int y)[] pts)
            {
                var arr = JsonNode.NewArray();
                for (int i = 0; i < pts.Length; i++) arr.Add(MakePt(pts[i].x, pts[i].y));
                return arr;
            }

            // Each row is a terrain class of the engine and its weight out of 100.
            JsonNode MakeMix(params (string terrain, int weight)[] rows)
            {
                var arr = JsonNode.NewArray();
                for (int i = 0; i < rows.Length; i++)
                {
                    var row = JsonNode.NewArray();
                    row.Add(JsonNode.FromString(rows[i].terrain));
                    row.Add(JsonNode.FromLong(rows[i].weight));
                    arr.Add(row);
                }
                return arr;
            }

            var extent = JsonNode.NewArray();
            extent.Add(MakePt(0, 0));
            extent.Add(MakePt(extW, extH));

            var bg = JsonNode.NewObject();
            if (isOrbital)
            {
                bg["surface"] = JsonNode.FromString("rock");
                bg["mix"] = MakeMix(("regolith", 20), ("rubble", 15));
                bg["relief_cm"] = JsonNode.FromLong(90);
                bg["relief_period_cm"] = JsonNode.FromLong(1000);
                bg["seed"] = JsonNode.FromLong(2352);
            }
            else if (isIce)
            {
                bg["surface"] = JsonNode.FromString("ice");
                bg["mix"] = MakeMix(("rock", 15), ("rubble", 10));
                bg["relief_cm"] = JsonNode.FromLong(240);
                bg["relief_period_cm"] = JsonNode.FromLong(1500);
                bg["seed"] = JsonNode.FromLong(2353);
            }
            else
            {
                bg["surface"] = JsonNode.FromString("regolith");
                bg["mix"] = MakeMix(("rock", 25), ("rubble", 10));
                bg["relief_cm"] = JsonNode.FromLong(180);
                bg["relief_period_cm"] = JsonNode.FromLong(1200);
                bg["seed"] = JsonNode.FromLong(2351);
            }

            var theme = JsonNode.NewObject();
            theme["name"] = JsonNode.FromString("TacSim 2350");
            theme["banned"] = MakeStringArray(TacSimRegionBiomeAuditModel.Canonical2350BannedTerms);
            theme["desc_length"] = JsonNode.FromString("medium");
            theme["pov_rules"] = JsonNode.FromString(TacSimRegionBiomeAuditModel.Canonical2350PovRules);

            var regDef = JsonNode.NewObject();
            regDef["name"] = JsonNode.FromString(label);
            regDef["kind"] = JsonNode.FromString(regionKind);
            regDef["body"] = JsonNode.FromString(body);
            regDef["extent"] = extent;
            regDef["datum_m"] = JsonNode.FromLong(0);
            regDef["ground_resolution_cm"] = JsonNode.FromLong(groundResCm);
            regDef["background"] = bg;
            regDef["theme"] = theme;

            var entries = JsonNode.NewObject();
            entries[packId] = WrapEntry("region", regDef);

            void AddLoc(string id, string locName, string locKind, params (int x, int y)[] pts)
            {
                var lDef = JsonNode.NewObject();
                lDef["name"] = JsonNode.FromString(locName);
                lDef["kind"] = JsonNode.FromString(locKind);
                lDef["region"] = JsonNode.FromString(packId);
                lDef["footprint"] = MakePoly(pts);
                entries[id] = WrapEntry("locality", lDef);
            }

            if (isOrbital)
            {
                AddLoc($"locality.{slug}_anchor", $"{label} Orbital Anchor", "port", (40, 40), (180, 40), (180, 180), (40, 180));
                AddLoc($"locality.{slug}_relay", $"{label} Comms Relay", "relay", (220, 200), (360, 200), (360, 340), (220, 340));
            }
            else if (isIce)
            {
                AddLoc($"locality.{slug}_depot", $"{label} Melt Depot", "depot", (100, 100), (380, 100), (380, 320), (100, 320));
                AddLoc($"locality.{slug}_outpost", $"{label} Ridge Outpost", "outpost", (560, 240), (880, 240), (880, 500), (560, 500));
            }
            else
            {
                AddLoc($"locality.{slug}_pad", $"{label} Landing Pad", "port", (80, 80), (280, 80), (280, 260), (80, 260));
                AddLoc($"locality.{slug}_dig", $"{label} Ore Rim", "extraction", (420, 380), (720, 380), (720, 680), (420, 680));
            }

            var doc = BuildPackEnvelope(packId, "region", entries, new string[0]);

            return new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = packId,
                    RepoPath = repoPath,
                    Tab = ContentStudioTab.Corridor,
                    Doc = doc,
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(packId, repoPath),
                },
                Summary = $"Generated {arch} region biome {label} ({repoPath}, 2 localities, {areaStr} km2).",
            };
        }

        public static WizardResult BuildNewMindDoctrineDraft(
            string rawSlug,
            string rawLabel,
            string rawArchetype = "skirmish_picket",
            string rawPublisher = "house")
        {
            string slug = SanitizeSlug(rawSlug, "iron_picket");
            string label = string.IsNullOrWhiteSpace(rawLabel) ? "Iron Picket" : rawLabel.Trim();
            string publisher = SanitizeSlug(string.IsNullOrWhiteSpace(rawPublisher) ? "house" : rawPublisher, "house");
            string arch = (rawArchetype == "armored_vanguard" || rawArchetype == "command_overwatch")
                ? rawArchetype
                : "skirmish_picket";

            // The studio checks a draft by its id alone, so each file's id is its repository path.
            string manifestPath = $"minds/house/{slug}.manifest.json";
            string envelopePath = $"minds/house/{slug}.envelope.json";
            string scriptPath = $"minds/house/{slug}.rhai";
            string contentId = $"{publisher}.{slug}";

            string declaredClass = arch == "command_overwatch" ? "III" : arch == "armored_vanguard" ? "II" : "I";
            long opsCeiling = arch == "command_overwatch" ? 4500L : arch == "armored_vanguard" ? 3000L : 1500L;

            JsonNode MakeSliderField(string id, string fieldLabel, long defVal, string help, long maxVal, long minVal, long stepVal, string unit)
            {
                var w = JsonNode.NewObject();
                w["default"] = JsonNode.FromLong(defVal);
                w["help"] = JsonNode.FromString(help);
                w["kind"] = JsonNode.FromString("slider");
                w["max"] = JsonNode.FromLong(maxVal);
                w["min"] = JsonNode.FromLong(minVal);
                w["scale"] = JsonNode.FromLong(1L);
                w["step"] = JsonNode.FromLong(stepVal);
                w["unit"] = JsonNode.FromString(unit);

                var f = JsonNode.NewObject();
                f["id"] = JsonNode.FromString(id);
                f["label"] = JsonNode.FromString(fieldLabel);
                f["widget"] = w;
                return f;
            }

            JsonNode MakeToggleField(string id, string fieldLabel, bool defVal, string help)
            {
                var w = JsonNode.NewObject();
                w["default"] = JsonNode.FromBool(defVal);
                w["help"] = JsonNode.FromString(help);
                w["kind"] = JsonNode.FromString("toggle");

                var f = JsonNode.NewObject();
                f["id"] = JsonNode.FromString(id);
                f["label"] = JsonNode.FromString(fieldLabel);
                f["widget"] = w;
                return f;
            }

            JsonNode MakeSection(string id, string secLabel, string station, params JsonNode[] fields)
            {
                var arr = JsonNode.NewArray();
                for (int i = 0; i < fields.Length; i++) arr.Add(fields[i]);
                var s = JsonNode.NewObject();
                s["fields"] = arr;
                s["id"] = JsonNode.FromString(id);
                s["label"] = JsonNode.FromString(secLabel);
                s["station"] = JsonNode.FromString(station);
                return s;
            }

            JsonNode MakeProfile(string name, string behavior)
            {
                var p = JsonNode.NewObject();
                p["name"] = JsonNode.FromString(name);
                p["behavior"] = JsonNode.FromString(behavior);
                return p;
            }

            string scriptSource;
            string[] functions;
            string[] memoryKeys;
            var profilesArr = JsonNode.NewArray();
            var sectionsArr = JsonNode.NewArray();
            var presetsObj = JsonNode.NewObject();

            if (arch == "command_overwatch")
            {
                functions = new[] { "select_contact", "execute_fire", "think" };
                memoryKeys = new[] { "phase", "salvos" };
                profilesArr.Add(MakeProfile("Command", "Balanced long-range engagement with stealth emission control."));
                profilesArr.Add(MakeProfile("Overwatch", "Extended sensor watch and long stand-off firing discipline."));
                profilesArr.Add(MakeProfile("Reserve", "Conservative single-round defense at maximum stand-off."));
                profilesArr.Add(MakeProfile("Suppress", "High-cadence four-round salvos with active sensors."));

                scriptSource = string.Join("\n", new[]
                {
                    "fn select_contact(v, max_range) {",
                    "    best_hostile(v, 1, 0, 0, health_permille(v), (), max_range * 100, (), ())",
                    "}",
                    "",
                    "fn execute_fire(v, foe, max_range, stand_off, burst_cap) {",
                    "    if v.lock != foe { lock(foe); }",
                    "    let goal = stand_off_cell(v, foe, stand_off * 100);",
                    "    if goal != () { goto(goal); }",
                    "    let armed = 0;",
                    "    for weapon in v.weapons {",
                    "        if armed < min(burst_cap, slots()) && weapon.rounds > 0 && !would_overheat(v, weapon.id) {",
                    "            arm(weapon.id, foe, v.odds_floor_permille, 15, 0, 0, max_range);",
                    "            armed += 1;",
                    "        }",
                    "    }",
                    "    this.salvos = armed;",
                    "    trace(\"overwatch_fire\");",
                    "}",
                    "",
                    "fn think(v, c) {",
                    "    if v.power != \"online\" {",
                    "        if v.power == \"off\" { startup(); }",
                    "        return;",
                    "    }",
                    "    let max_range = c.get(\"engage_range_m\");",
                    "    let foe = select_contact(v, max_range);",
                    "    if foe != () {",
                    "        emcon(!c.get(\"use_emcon\"));",
                    "        this.phase = \"engage\";",
                    "        this.execute_fire(v, foe, max_range, c.get(\"stand_off_m\"), c.get(\"burst_cap\"));",
                    "        return;",
                    "    }",
                    "    emcon(false);",
                    "    this.phase = \"overwatch\";",
                    "    hold();",
                    "}",
                });

                void AddOwPreset(string pName, long burst, long engage, long standOff, bool useEmcon)
                {
                    var o = JsonNode.NewObject();
                    o["burst_cap"] = JsonNode.FromLong(burst);
                    o["engage_range_m"] = JsonNode.FromLong(engage);
                    o["stand_off_m"] = JsonNode.FromLong(standOff);
                    o["use_emcon"] = JsonNode.FromBool(useEmcon);
                    presetsObj[pName] = o;
                }
                AddOwPreset("Command", 2, 1000, 500, true);
                AddOwPreset("Overwatch", 2, 1400, 700, true);
                AddOwPreset("Reserve", 1, 700, 800, true);
                AddOwPreset("Suppress", 4, 1100, 400, false);

                sectionsArr.Add(MakeSection(
                    "helm",
                    "Positioning & Range",
                    "helm",
                    MakeSliderField("engage_range_m", "Engagement Range", 1000, "Maximum target distance to initiate lock and fire.", 1600, 300, 50, "m"),
                    MakeSliderField("stand_off_m", "Stand-Off Distance", 500, "Desired maneuvering distance from locked contact.", 900, 150, 50, "m")));
                sectionsArr.Add(MakeSection(
                    "weapons",
                    "Fire Control & Sensors",
                    "fire",
                    MakeSliderField("burst_cap", "Salvo Burst Cap", 2, "Maximum rounds fired per thermal cycle.", 4, 1, 1, "rds"),
                    MakeToggleField("use_emcon", "Stealth Emission Control", true, "Suppress active emissions during engagement.")));
            }
            else if (arch == "armored_vanguard")
            {
                functions = new[] { "engage_foe", "think" };
                memoryKeys = new[] { "phase", "salvos" };
                profilesArr.Add(MakeProfile("Assault", "Close-range three-round push against frontline armor."));
                profilesArr.Add(MakeProfile("Guard", "Single-round standoff defense holding ground."));
                profilesArr.Add(MakeProfile("Vanguard", "Balanced two-round maneuver drill at mid range."));

                scriptSource = string.Join("\n", new[]
                {
                    "fn engage_foe(v, foe, max_range, stand_off, burst_cap) {",
                    "    if v.lock != foe { lock(foe); }",
                    "    let goal = stand_off_cell(v, foe, stand_off * 100);",
                    "    if goal != () { goto(goal); }",
                    "    let armed = 0;",
                    "    for weapon in v.weapons {",
                    "        if armed < min(burst_cap, slots()) && weapon.rounds > 0 && !would_overheat(v, weapon.id) {",
                    "            arm(weapon.id, foe, v.odds_floor_permille, 15, 0, 0, max_range);",
                    "            armed += 1;",
                    "        }",
                    "    }",
                    "    this.salvos = armed;",
                    "    trace(\"vanguard_salvo\");",
                    "}",
                    "",
                    "fn think(v, c) {",
                    "    if v.power != \"online\" {",
                    "        if v.power == \"off\" { startup(); }",
                    "        return;",
                    "    }",
                    "    let max_range = c.get(\"engage_range_m\");",
                    "    let foe = best_hostile(v, 1, 0, 0, health_permille(v), (), max_range * 100, (), ());",
                    "    if foe != () {",
                    "        this.phase = \"engage\";",
                    "        this.engage_foe(v, foe, max_range, c.get(\"stand_off_m\"), c.get(\"burst_cap\"));",
                    "        return;",
                    "    }",
                    "    this.phase = \"hold\";",
                    "    hold();",
                    "}",
                });

                void AddVgPreset(string pName, long burst, long engage, long standOff)
                {
                    var o = JsonNode.NewObject();
                    o["burst_cap"] = JsonNode.FromLong(burst);
                    o["engage_range_m"] = JsonNode.FromLong(engage);
                    o["stand_off_m"] = JsonNode.FromLong(standOff);
                    presetsObj[pName] = o;
                }
                AddVgPreset("Assault", 3, 900, 200);
                AddVgPreset("Guard", 1, 600, 450);
                AddVgPreset("Vanguard", 2, 750, 300);

                sectionsArr.Add(MakeSection(
                    "helm",
                    "Positioning & Range",
                    "helm",
                    MakeSliderField("engage_range_m", "Engagement Range", 750, "Maximum hostile distance to initiate engagement.", 1200, 200, 50, "m"),
                    MakeSliderField("stand_off_m", "Stand-Off Distance", 300, "Preferred fighting separation from hostile hull.", 700, 100, 50, "m")));
                sectionsArr.Add(MakeSection(
                    "weapons",
                    "Fire Control",
                    "fire",
                    MakeSliderField("burst_cap", "Salvo Burst Cap", 2, "Maximum rounds fired per volley.", 3, 1, 1, "rds")));
            }
            else
            {
                functions = new[] { "pick_target", "think" };
                memoryKeys = new[] { "phase" };
                profilesArr.Add(MakeProfile("Picket", "Compact Class I perimeter watch with disciplined single-round fire."));
                profilesArr.Add(MakeProfile("Screen", "Wider screening reach with deeper stand-off margin."));

                scriptSource = string.Join("\n", new[]
                {
                    "fn pick_target(v, max_range) {",
                    "    best_hostile(v, 1, 0, 0, health_permille(v), (), max_range * 100, (), ())",
                    "}",
                    "",
                    "fn think(v, c) {",
                    "    if v.power != \"online\" {",
                    "        if v.power == \"off\" { startup(); }",
                    "        return;",
                    "    }",
                    "    let max_range = c.get(\"engage_range_m\");",
                    "    let stand_off = c.get(\"stand_off_m\");",
                    "    let foe = pick_target(v, max_range);",
                    "    if foe != () {",
                    "        this.phase = \"engage\";",
                    "        if v.lock != foe { lock(foe); }",
                    "        let goal = stand_off_cell(v, foe, stand_off * 100);",
                    "        if goal != () { goto(goal); }",
                    "        for weapon in v.weapons {",
                    "            if weapon.rounds > 0 && !would_overheat(v, weapon.id) {",
                    "                arm(weapon.id, foe, v.odds_floor_permille, 15, 0, 0, max_range);",
                    "                break;",
                    "            }",
                    "        }",
                    "        trace(\"picket_fire\");",
                    "        return;",
                    "    }",
                    "    this.phase = \"watch\";",
                    "    hold();",
                    "}",
                });

                void AddPkPreset(string pName, long engage, long standOff)
                {
                    var o = JsonNode.NewObject();
                    o["engage_range_m"] = JsonNode.FromLong(engage);
                    o["stand_off_m"] = JsonNode.FromLong(standOff);
                    presetsObj[pName] = o;
                }
                AddPkPreset("Picket", 600, 350);
                AddPkPreset("Screen", 800, 450);

                sectionsArr.Add(MakeSection(
                    "helm",
                    "Positioning & Range",
                    "helm",
                    MakeSliderField("engage_range_m", "Engagement Range", 600, "Maximum hostile distance to lock and engage.", 1000, 200, 50, "m"),
                    MakeSliderField("stand_off_m", "Stand-Off Distance", 350, "Desired maneuvering separation from locked target.", 600, 100, 50, "m")));
            }

            var schemaObj = JsonNode.NewObject();
            schemaObj["sections"] = sectionsArr;

            // The runtime envelope refuses an unknown or a missing field; the keys are in the server's order.
            var envelopeDoc = JsonNode.NewObject();
            envelopeDoc["declared_class"] = JsonNode.FromString(declaredClass);
            envelopeDoc["mind_abi"] = JsonNode.FromString(TacSimMindEnvelopeModel.CanonicalMindAbi);
            envelopeDoc["presets"] = presetsObj;
            envelopeDoc["profiles"] = presetsObj.Clone();
            envelopeDoc["rules"] = JsonNode.NewObject();
            envelopeDoc["schema"] = schemaObj;

            // The manifest pins the bytes of the exported file, which ends in a newline.
            scriptSource += "\n";
            long sourceBytes = System.Text.Encoding.UTF8.GetByteCount(scriptSource);
            string sourceSha256 = TacSimMindEnvelopeModel.ComputeSha256HexUtf8(scriptSource);
            string envelopeCanonicalText = envelopeDoc.ToPrettyJson() + "\n";
            string envelopeSha256 = TacSimMindEnvelopeModel.ComputeSha256HexUtf8(envelopeCanonicalText);

            var manifestDoc = JsonNode.NewObject();
            manifestDoc["name"] = JsonNode.FromString(label);
            manifestDoc["content_id"] = JsonNode.FromString(contentId);
            manifestDoc["content_version"] = JsonNode.FromLong(3L);
            manifestDoc["status"] = JsonNode.FromString("unfiled_combat_content");
            manifestDoc["declared_class"] = JsonNode.FromString(declaredClass);
            manifestDoc["ops_ceiling"] = JsonNode.FromLong(opsCeiling);
            manifestDoc["mind_abi"] = JsonNode.FromString(TacSimMindEnvelopeModel.CanonicalMindAbi);
            manifestDoc["source_sha256"] = JsonNode.FromString(sourceSha256);
            manifestDoc["source_bytes"] = JsonNode.FromLong(sourceBytes);
            manifestDoc["envelope_sha256"] = JsonNode.FromString(envelopeSha256);
            manifestDoc["profiles"] = profilesArr;
            manifestDoc["memory_keys"] = MakeStringArray(memoryKeys);
            manifestDoc["functions"] = MakeStringArray(functions);
            manifestDoc["authoring_choices"] = JsonNode.FromString($"Provisional {label} Class {declaredClass} tactical doctrine defaults generated by Content Studio.");
            manifestDoc["authority"] = JsonNode.FromString("Source, envelope, and manifest draft only; requires house review and filing prior to live distribution.");

            var scriptDoc = JsonNode.NewObject();
            scriptDoc["kind"] = JsonNode.FromString("mind_script");
            scriptDoc["repo_path"] = JsonNode.FromString(scriptPath);
            scriptDoc["source"] = JsonNode.FromString(scriptSource);

            var result = new WizardResult
            {
                Primary = new WizardGeneratedFile
                {
                    Id = manifestPath,
                    RepoPath = manifestPath,
                    Tab = ContentStudioTab.Components,
                    Doc = manifestDoc,
                    RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(manifestPath, manifestPath),
                },
                Summary = $"Generated {arch} mind doctrine triad {label} (Class {declaredClass}, {opsCeiling} ops, {profilesArr.Count} presets, 3 files). Publish the envelope and the script before you check the manifest, which pins both.",
            };
            result.Companions.Add(new WizardGeneratedFile
            {
                Id = envelopePath,
                RepoPath = envelopePath,
                Tab = ContentStudioTab.Components,
                Doc = envelopeDoc,
                RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(envelopePath, envelopePath),
            });
            result.Companions.Add(new WizardGeneratedFile
            {
                Id = scriptPath,
                RepoPath = scriptPath,
                Tab = ContentStudioTab.Components,
                Doc = scriptDoc,
                RegistrationSnippet = TacSimContentStudioModel.NewPackRegistrationSnippet(scriptPath, scriptPath),
            });
            return result;
        }

        private static JsonNode MakeInteriorExit(string from, string to, string[] names)
        {
            var e = JsonNode.NewObject();
            e["from"] = JsonNode.FromString(from);
            e["to"] = JsonNode.FromString(to);
            e["names"] = MakeStringArray(names);
            return e;
        }
    }
}
