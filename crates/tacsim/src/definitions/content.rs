//! **The game's content, compiled in** (16b cut C.2; doc 16 §4 "Content
//! packs").
//!
//! Ten files under `crates/tacsim/content/` (the cores pack, 17b cut M3.1, the
//! tenth), `include_str!`ed here and pinned
//! by digest in `crates/tacsim/tests/content.rs`, in the shape
//! `mush_atlas::starter` already uses for the lot: **the game's own content
//! loads on every boot without an operator naming a path**.
//!
//! # Two routes, one loader, one place they meet
//!
//! `[tacsim].pack_paths` is the operator's route: the host reads the bytes and
//! [`crate::verify_sources`] parses and verifies them into the
//! [`crate::store::TacsimStore`]'s pack ledger, which `@tacsim/pack` reads. The
//! built-in route is the same bytes from `include_str!` through
//! [`sources`]. **Both go through one [`crate::pack::load_pack`]** — one strict
//! wire, one digest verification, one set of entry bounds — and both land in one
//! [`crate::definitions::Catalog::build_game`], which is what the composition
//! root's unit catalog, the module's registry descriptors and the arena
//! applier's bindings are all three readings of. There is no second loader and
//! no second validation, which is the only way two routes can be made to agree.
//!
//! What the built-in route deliberately does **not** enter is the operator's
//! pack *ledger*: no `tacsim:pack:` row, no `@tacsim/pack list` line, and
//! `[tacsim].enabled = false` stays E7 cut 1's promise that the layer is
//! bit-identical to one built before it existed. A compiled-in pack cannot
//! change under a running world, so the row that exists to catch a re-signed
//! file has nothing to catch; what a *changed* shipped definition does is move
//! its [`mush_core::mechanics::DefinitionRef`] digest, and a persisted unit
//! pointing at the old one then fails M32's own exact-definition check at boot —
//! which is the layer that owns the question. An operator who names one of these
//! files on `pack_paths` anyway gets it in the ledger **and** deduplicated out
//! of the catalog by `(id, version)`, so the definitions are registered once.
//!
//! # What ships, and through which latch
//!
//! | file | pack | kind | applied |
//! |---|---|---|---|
//! | `ammunition/he_105.json` | `tacsim.pack.he_105` | rules | never — a definition |
//! | `ammunition/ball_762.json` | `tacsim.pack.ball_762` | rules | never |
//! | `weapons/cannon_105.json` | `tacsim.pack.cannon_105` | rules | never |
//! | `weapons/mg_coax.json` | `tacsim.pack.mg_coax` | rules | never |
//! | `sensors/visual_mk1.json` | `tacsim.pack.visual_mk1` | rules | never |
//! | `cores/cores.json` | `tacsim.pack.cores` | rules | never (17b cut M3.1) |
//! | `plants/plants.json` | `tacsim.pack.plants` | rules | never (doc 39 cut IN.1) |
//! | `units/line_tank.json` | `tacsim.pack.line_tank` | rules | never |
//! | `resolution.json` | `tacsim.pack.resolution` | rules | never |
//! | `atlas/proving_ground.json` | `tacsim.proving_ground` | atlas region | the content latch, at a first boot |
//! | `arenas/proving_ground.json` | `tacsim.pack.proving_ground` | seed | the content latch, after it |
//!
//! A *definition* pack is verified and registered and applies nothing: there is
//! no world state in a weapon. The last two **instantiate** — the region's tiles
//! and the arena's room, domain and twelve tanks — so they go through
//! `mush_content`'s latch as boot packs, in that order, exactly as the lot's
//! three starter packs do.
//!
//! `resources.json` is not a pack at all; see [`super::resources`].
//!
//! # And what ships beside it without being shipped
//!
//! **16b cut X.1** adds three more files under `content/` — the laser, its charge
//! and the tank that carries it — which are [`EXTENSIONS`] and deliberately not
//! [`SOURCES`]. See that constant for why. **16b cut X.2** adds the biped as
//! [`EXTENSIONS_BIPED`], a table of its own: see that constant for why *that*.
//! **16b cut X.3** adds the thermal sight and the tank that mounts it as
//! [`EXTENSIONS_THERMAL`], on the same rule. **16b cut X.4** adds the jamming pod
//! and the tank that carries it as [`EXTENSIONS_ECM`], on the same rule again.
//! **16b cut X.5** adds the counter-jamming filter and its tank as
//! [`EXTENSIONS_ECCM`], the last of doc 16 §9's five. **16b cut O.3** adds the
//! range's target as [`EXTENSIONS_TARGET`], a sixth table on the same rule.
//! **16b cut AE.1** adds three chassis — a wheeled scout car, a heavy tank and
//! a second biped — as [`EXTENSIONS_CHASSIS`], a seventh:
//!
//! | file | pack | kind | applied |
//! |---|---|---|---|
//! | `units/scout_mk1.json` | `tacsim.pack.scout_mk1` | rules | never |
//! | `units/heavy_mk1.json` | `tacsim.pack.heavy_mk1` | rules | never |
//! | `units/biped_mk2.json` | `tacsim.pack.biped_mk2` | rules | never |
//!
//! **16b cut AE.2** adds two weapons and their rounds — the scout car's 30 mm
//! autocannon and the heavy's missile rack — as [`EXTENSIONS_ORDNANCE`], an
//! eighth, and moves the scout and the heavy to version 2 to carry them:
//!
//! | file | pack | kind | applied |
//! |---|---|---|---|
//! | `ammunition/ap_30.json` | `tacsim.pack.ap_30` | rules | never |
//! | `weapons/autocannon_30.json` | `tacsim.pack.autocannon_30` | rules | never |
//! | `ammunition/missile_round.json` | `tacsim.pack.missile_round` | rules | never |
//! | `weapons/missile_lr.json` | `tacsim.pack.missile_lr` | rules | never |
//!
//! **16b cut AE.3** adds the ground drone — a small tracked sight with no gun,
//! the one unit of class `drone` (doc 16 §2 W2) — as [`EXTENSIONS_DRONE`],
//! fielded after the chassis:
//!
//! | file | pack | kind | applied |
//! |---|---|---|---|
//! | `units/drone_mk1.json` | `tacsim.pack.drone_mk1` | rules | never |
//!
//! **Doc 18 cut IC2** adds the trade run's hull — the Dray, class `hauler`,
//! carrying `logistics` and `interior` (doc 18 §4.2, D-18-29) — as
//! [`EXTENSIONS_HAULER`], fielded after the drone and never in an arena:
//!
//! | file | pack | kind | applied |
//! |---|---|---|---|
//! | `units/dray.json` | `tacsim.pack.dray` | rules | never |
//!
//! **Doc 20 cut SM.3a** adds the terrain vehicle — class `vehicle`, stowage-only
//! logistics, no drive — and its carrier, the Dray-P (the Dray with a two-rig
//! vehicle bay), as [`EXTENSIONS_VEHICLES`], fielded after the
//! Dray and never in an arena:
//!
//! | file | pack | kind | applied |
//! |---|---|---|---|
//! | `units/tv_prospector.json` | `tacsim.pack.tv_prospector` | rules | never |
//! | `units/dray_p.json` | `tacsim.pack.dray_p` | rules | never |
//!
//! and, beside them and not packs at all, the three tools of doc 20 §4.1
//! ([`TOOL_SOURCES`]; see [`crate::definitions::tools`]): `tools/drill_core_mk1.json`,
//! `tools/scanner_mk1.json`, `tools/battery_mk1.json`.
//!
//! # The trade run's lane (doc 18 cut IC2)
//!
//! [`LANE_SOURCES`] is the 2350 game's one campaign-seed pack of its own:
//!
//! | file | pack | kind | applied |
//! |---|---|---|---|
//! | `lane/ceres_phobos.json` | `tacsim.lane.ceres_phobos` | seed | the content latch, after the stations |
//!
//! the `sol` region, Ceres, Mars, Pallas and Kirkwood at their true longitudes on
//! one real date (doc 18 §4.8, D-18-48; the numbers come from
//! `content/sky/fetch_horizons.py`), the three places and the two routes. It is
//! the one game pack that is both **loaded** into the [`crate::store::TacsimStore`]
//! (through [`game_seed_sources`], so its routes materialize) and **applied** by
//! the content latch (through [`lane_packs`], so its places are rooms), and both
//! are switched by the one `game_content` boolean the composition root passes
//! (lead ruling R2). `goods.json` beside it is a typed document, not a pack; see
//! [`super::goods`].
//!
//! # And what is **fielded**
//!
//! **16b cut Q.8** answers X.1 deviation 1's open question — *whether the
//! extensions join the shipped catalog* — with **yes for the game, and no for
//! the stock game**. [`fielded_sources`] is [`sources`] followed by every
//! extension table in `requires` order — doc 16 §9's five, since 16b cut O.3
//! the range's target, since 16b cut AE.2 the two weapons, since 16b cut
//! AE.1 the three chassis, since 16b cut AE.3 the drone, since doc 18 cut
//! IC2 the Dray (in the catalog, never in an arena), and each later cut's — and
//! [`super::Catalog::build_fielded`] is what the three production sites build
//! from, so `SIM UNIT` can offer a pilot a biped or a scout car, `@unit/create`
//! can name a laser tank on a shipped server, and `SIM RANGE` can field a
//! target.
//!
//! [`SOURCES`] and [`sources`] are untouched, and so is
//! [`super::Catalog::build_game`]: "the stock game" is a statement about the
//! packs in the table above — eight until **17b cut M3.1** added the cores pack
//! as a ninth, because every chassis fits a core from then on and a chassis
//! must find its core in the game it is loaded into — it is what every cut-X
//! acceptance compares
//! its own item against, and a cut that moved it would have rewritten seven
//! tests about lasers, bipeds and pods to say something about a lobby.
//!
//! Nothing here is **latched**. A unit, weapon, ammunition or sensor definition
//! applies no world state, so the catalog is rebuilt from these bytes at every
//! boot and [`boot_packs`] — the two packs that really do instantiate — is
//! unmoved. A live world takes the fielded catalog at its next restart and its
//! standing tanks are untouched until somebody picks a type.

use crate::config::PackSource;

/// `crates/tacsim/content/ammunition/he_105.json`.
pub const HE_105_JSON: &str = include_str!("../../content/ammunition/he_105.json");
/// `crates/tacsim/content/ammunition/ball_762.json`.
pub const BALL_762_JSON: &str = include_str!("../../content/ammunition/ball_762.json");
/// `crates/tacsim/content/weapons/cannon_105.json`.
pub const CANNON_105_JSON: &str = include_str!("../../content/weapons/cannon_105.json");
/// `crates/tacsim/content/weapons/mg_coax.json`.
pub const MG_COAX_JSON: &str = include_str!("../../content/weapons/mg_coax.json");
/// `crates/tacsim/content/sensors/visual_mk1.json`.
pub const VISUAL_MK1_JSON: &str = include_str!("../../content/sensors/visual_mk1.json");
/// `crates/tacsim/content/cores/cores.json` (17b cut M3.1).
pub const CORES_JSON: &str = include_str!("../../content/cores/cores.json");
/// `crates/tacsim/content/plants/plants.json` (doc 39 cut IN.1).
pub const PLANTS_JSON: &str = include_str!("../../content/plants/plants.json");
/// `crates/tacsim/content/units/line_tank.json`.
pub const LINE_TANK_JSON: &str = include_str!("../../content/units/line_tank.json");
/// `crates/tacsim/content/resolution.json`.
pub const RESOLUTION_JSON: &str = include_str!("../../content/resolution.json");
/// `crates/tacsim/content/arenas/proving_ground.json`.
pub const PROVING_GROUND_JSON: &str = include_str!("../../content/arenas/proving_ground.json");
/// `crates/tacsim/content/atlas/proving_ground.json` — the arena's ground, as an
/// ordinary atlas region pack.
pub const PROVING_GROUND_ATLAS_JSON: &str = include_str!("../../content/atlas/proving_ground.json");
/// `crates/tacsim/content/resources.json`.
pub const RESOURCES_JSON: &str = include_str!("../../content/resources.json");

/// The atlas pack's id — the arena entry's `pack` field names it.
pub const PROVING_GROUND_ATLAS_PACK: &str = "tacsim.proving_ground";

/// The arena seed pack's id.
pub const PROVING_GROUND_PACK: &str = "tacsim.pack.proving_ground";

/// The arena definition the shipped content declares.
pub const PROVING_GROUND: &str = "tacsim.arena.proving_ground";

/// `crates/tacsim/content/ground/winter_valley.draft.json` (doc 30 §9, Q-30-7; cut WG.5).
pub const WINTER_VALLEY_DRAFT_JSON: &str =
    include_str!("../../content/ground/winter_valley.draft.json");
/// `crates/tacsim/content/arenas/winter_valley.json` (doc 30 §9, Q-30-7; cut WG.5).
pub const WINTER_VALLEY_JSON: &str = include_str!("../../content/arenas/winter_valley.json");
/// `crates/tacsim/content/atlas/winter_valley.json` — the second shipped arena's
/// ground, as an ordinary atlas region pack (doc 30 §9, Q-30-7; cut WG.5).
pub const WINTER_VALLEY_ATLAS_JSON: &str = include_str!("../../content/atlas/winter_valley.json");
/// The second shipped arena's atlas pack id.
pub const WINTER_VALLEY_ATLAS_PACK: &str = "tacsim.winter_valley";
/// The second shipped arena's campaign-seed pack id.
pub const WINTER_VALLEY_PACK: &str = "tacsim.pack.winter_valley";
/// The second shipped arena definition (`tacsim.arena.winter_valley`, doc 30 cut WG.5).
pub const WINTER_VALLEY: &str = "tacsim.arena.winter_valley";
/// **The second shipped arena** (doc 30 §9, Q-30-7; cut WG.5): the Winter Pack
/// valley draft (`winter_valley`) built through `ground-pack build`.
pub const EXTENSIONS_WINTER_VALLEY: [(&str, &str); 1] = [(
    "tacsim/content/arenas/winter_valley.json",
    WINTER_VALLEY_JSON,
)];

/// `crates/tacsim/content/ground/mars_canyon.draft.json` (doc 30 §9, Q-30-7).
pub const MARS_CANYON_DRAFT_JSON: &str =
    include_str!("../../content/ground/mars_canyon.draft.json");
/// `crates/tacsim/content/arenas/mars_canyon.json` (doc 30 §9, Q-30-7).
pub const MARS_CANYON_JSON: &str = include_str!("../../content/arenas/mars_canyon.json");
/// `crates/tacsim/content/atlas/mars_canyon.json` — the first non-temperate biome
/// arena's ground, as an ordinary atlas region pack (doc 30 §9, Q-30-7).
pub const MARS_CANYON_ATLAS_JSON: &str = include_str!("../../content/atlas/mars_canyon.json");
/// The `mars_canyon` arena's atlas pack id.
pub const MARS_CANYON_ATLAS_PACK: &str = "tacsim.mars_canyon";
/// The `mars_canyon` arena's campaign-seed pack id.
pub const MARS_CANYON_PACK: &str = "tacsim.pack.mars_canyon";
/// The first non-temperate biome arena definition (`tacsim.arena.mars_canyon`, doc 30 Q-30-7).
pub const MARS_CANYON: &str = "tacsim.arena.mars_canyon";
/// **The first non-temperate biome arena** (doc 30 §9, Q-30-7): the generator's
/// `mars_canyon` draft built through `ground-pack build`.
pub const EXTENSIONS_MARS_CANYON: [(&str, &str); 1] =
    [("tacsim/content/arenas/mars_canyon.json", MARS_CANYON_JSON)];

// ---------------------------------------------------------------------------
// The trade run's five IC stations (doc 18 §4.5, §4.7; cut IC1; doc 19 cut A.8)
// ---------------------------------------------------------------------------

/// Ceres' region pack: the body, the 2350 base theme, the port locality.
pub const CERES_REGION_PACK: &str = "region.ceres_freeport";
/// Ceres Freeport: thirteen rooms on three decks of the Freeport Hub, the Limbo
/// door `exit.limbo_arrivals` into Port Watch Arrivals (D-18-3), the cast, the
/// lore pools and the ambience (18a §1).
pub const CERES_PACK: &str = "neighborhood.ceres_freeport";
/// Stickney's region pack (Phobos).
pub const STICKNEY_REGION_PACK: &str = "region.stickney_yards";
/// Stickney Yards: twelve rooms on two decks of the Yard Rim, no foot route —
/// its Visiting Berth Gallery carries `port.dock` (D-18-19), 18a §2.
pub const STICKNEY_PACK: &str = "neighborhood.stickney_yards";
/// `crates/tacsim/content/atlas/region.ceres_freeport.json`.
pub const CERES_REGION_JSON: &str = include_str!("../../content/atlas/region.ceres_freeport.json");
/// `crates/tacsim/content/atlas/neighborhood.ceres_freeport.json`.
pub const CERES_JSON: &str = include_str!("../../content/atlas/neighborhood.ceres_freeport.json");
/// `crates/tacsim/content/atlas/region.stickney_yards.json`.
pub const STICKNEY_REGION_JSON: &str =
    include_str!("../../content/atlas/region.stickney_yards.json");
/// `crates/tacsim/content/atlas/neighborhood.stickney_yards.json`.
pub const STICKNEY_JSON: &str =
    include_str!("../../content/atlas/neighborhood.stickney_yards.json");
/// Aitken Highport's region pack (Luna; doc 19 cut A.8).
pub const AITKEN_REGION_PACK: &str = "region.aitken_highport";
/// Aitken Highport: the moon port's station (doc 19 cut A.8, D-19-19; 18a).
pub const AITKEN_PACK: &str = "neighborhood.aitken_highport";
/// `crates/tacsim/content/atlas/region.aitken_highport.json`.
pub const AITKEN_REGION_JSON: &str =
    include_str!("../../content/atlas/region.aitken_highport.json");
/// `crates/tacsim/content/atlas/neighborhood.aitken_highport.json`.
pub const AITKEN_JSON: &str = include_str!("../../content/atlas/neighborhood.aitken_highport.json");
/// Voltaire Anchorage's region pack (Deimos; doc 19 cut A.8).
pub const VOLTAIRE_REGION_PACK: &str = "region.voltaire_anchorage";
/// Voltaire Anchorage: the moon port's station (doc 19 cut A.8, D-19-19; 18a).
pub const VOLTAIRE_PACK: &str = "neighborhood.voltaire_anchorage";
/// `crates/tacsim/content/atlas/region.voltaire_anchorage.json`.
pub const VOLTAIRE_REGION_JSON: &str =
    include_str!("../../content/atlas/region.voltaire_anchorage.json");
/// `crates/tacsim/content/atlas/neighborhood.voltaire_anchorage.json`.
pub const VOLTAIRE_JSON: &str =
    include_str!("../../content/atlas/neighborhood.voltaire_anchorage.json");
/// Ligeia Terminal's region pack (Titan; doc 19 cut A.8).
pub const LIGEIA_REGION_PACK: &str = "region.ligeia_terminal";
/// Ligeia Terminal: the moon port's station (doc 19 cut A.8, D-19-19; 18a).
pub const LIGEIA_PACK: &str = "neighborhood.ligeia_terminal";
/// `crates/tacsim/content/atlas/region.ligeia_terminal.json`.
pub const LIGEIA_REGION_JSON: &str =
    include_str!("../../content/atlas/region.ligeia_terminal.json");
/// `crates/tacsim/content/atlas/neighborhood.ligeia_terminal.json`.
pub const LIGEIA_JSON: &str = include_str!("../../content/atlas/neighborhood.ligeia_terminal.json");
/// Isidis Concession's region pack (Mars; doc 50 cut OP.1, Q-50-17).
pub const ISIDIS_REGION_PACK: &str = "region.isidis_concession";
/// Isidis Concession: the landing field's gallery, the Factor's office, the tariff-free
/// market and Occator's tank farm (doc 50 cut OP.1, Q-50-17; doc 11 §5).
pub const ISIDIS_PACK: &str = "neighborhood.isidis_concession";
/// `crates/tacsim/content/atlas/region.isidis_concession.json`.
pub const ISIDIS_REGION_JSON: &str =
    include_str!("../../content/atlas/region.isidis_concession.json");
/// `crates/tacsim/content/atlas/neighborhood.isidis_concession.json`.
pub const ISIDIS_JSON: &str =
    include_str!("../../content/atlas/neighborhood.isidis_concession.json");
/// The twelve station packs in `requires` order (doc 18 §4.5, §4.7; doc 19 cut A.8
/// added the three moon stations, doc 50 cut OP.1 the Isidis Concession): each region
/// before its neighborhood, Ceres first — Stickney's and the moon stations' NPCs draw the `corridor_trade` and
/// `tycho` pools Ceres' pack authors (each lore tag is owned by exactly one pack).
pub const STATION_SOURCES: [(&str, &str); 12] = [
    (CERES_REGION_PACK, CERES_REGION_JSON),
    (CERES_PACK, CERES_JSON),
    (STICKNEY_REGION_PACK, STICKNEY_REGION_JSON),
    (STICKNEY_PACK, STICKNEY_JSON),
    (AITKEN_REGION_PACK, AITKEN_REGION_JSON),
    (AITKEN_PACK, AITKEN_JSON),
    (VOLTAIRE_REGION_PACK, VOLTAIRE_REGION_JSON),
    (VOLTAIRE_PACK, VOLTAIRE_JSON),
    (LIGEIA_REGION_PACK, LIGEIA_REGION_JSON),
    (LIGEIA_PACK, LIGEIA_JSON),
    (ISIDIS_REGION_PACK, ISIDIS_REGION_JSON),
    (ISIDIS_PACK, ISIDIS_JSON),
];
/// Ceres Freeport's cast pack (`tacsim.cast.ceres_freeport`, doc 34 cut CS.0b, D-34-3).
pub const CAST_CERES_PACK: &str = "tacsim.cast.ceres_freeport";
/// Stickney Yards' cast pack (`tacsim.cast.stickney_yards`, doc 34 cut CS.0b, D-34-3).
pub const CAST_STICKNEY_PACK: &str = "tacsim.cast.stickney_yards";
/// Aitken Highport's cast pack (`tacsim.cast.aitken_highport`, doc 34 cut CS.0b, D-34-3).
pub const CAST_AITKEN_PACK: &str = "tacsim.cast.aitken_highport";
/// Voltaire Anchorage's cast pack (`tacsim.cast.voltaire_anchorage`, doc 34 cut CS.0b, D-34-3).
pub const CAST_VOLTAIRE_PACK: &str = "tacsim.cast.voltaire_anchorage";
/// Ligeia Terminal's cast pack (`tacsim.cast.ligeia_terminal`, doc 34 cut CS.0b, D-34-3).
pub const CAST_LIGEIA_PACK: &str = "tacsim.cast.ligeia_terminal";
/// The Isidis Concession's cast pack (`tacsim.cast.isidis_concession`, doc 50 cut OP.1).
pub const CAST_ISIDIS_PACK: &str = "tacsim.cast.isidis_concession";
/// `crates/tacsim/content/cast/ceres_freeport.json`.
pub const CAST_CERES_JSON: &str = include_str!("../../content/cast/ceres_freeport.json");
/// `crates/tacsim/content/cast/stickney_yards.json`.
pub const CAST_STICKNEY_JSON: &str = include_str!("../../content/cast/stickney_yards.json");
/// `crates/tacsim/content/cast/aitken_highport.json`.
pub const CAST_AITKEN_JSON: &str = include_str!("../../content/cast/aitken_highport.json");
/// `crates/tacsim/content/cast/voltaire_anchorage.json`.
pub const CAST_VOLTAIRE_JSON: &str = include_str!("../../content/cast/voltaire_anchorage.json");
/// `crates/tacsim/content/cast/ligeia_terminal.json`.
pub const CAST_LIGEIA_JSON: &str = include_str!("../../content/cast/ligeia_terminal.json");
/// `crates/tacsim/content/cast/isidis_concession.json`.
pub const CAST_ISIDIS_JSON: &str = include_str!("../../content/cast/isidis_concession.json");
/// The six station cast packs in `requires` order (doc 34 cut CS.0b, D-34-3; doc 50 cut
/// OP.1 added the Isidis Concession's): Ceres first because Stickney and the moon stations draw `corridor_trade` and `tycho`
/// lore pools authored in `tacsim.cast.ceres_freeport`.
pub const CAST_SOURCES: [(&str, &str); 6] = [
    (CAST_CERES_PACK, CAST_CERES_JSON),
    (CAST_STICKNEY_PACK, CAST_STICKNEY_JSON),
    (CAST_AITKEN_PACK, CAST_AITKEN_JSON),
    (CAST_VOLTAIRE_PACK, CAST_VOLTAIRE_JSON),
    (CAST_LIGEIA_PACK, CAST_LIGEIA_JSON),
    (CAST_ISIDIS_PACK, CAST_ISIDIS_JSON),
];
/// Freeport Commons's region pack (Ceres; doc 20 cut SM.2).
pub const COMMONS_REGION_PACK: &str = "region.freeport_commons";
/// Freeport Commons: a mining site's pad (doc 20 cut SM.2, §3.1).
pub const COMMONS_PACK: &str = "neighborhood.freeport_commons";
/// `crates/tacsim/content/atlas/region.freeport_commons.json`.
pub const COMMONS_REGION_JSON: &str =
    include_str!("../../content/atlas/region.freeport_commons.json");
/// `crates/tacsim/content/atlas/neighborhood.freeport_commons.json`.
pub const COMMONS_JSON: &str =
    include_str!("../../content/atlas/neighborhood.freeport_commons.json");
/// Kerwan Floor's region pack (Ceres; doc 20 cut SM.2).
pub const KERWAN_REGION_PACK: &str = "region.kerwan_floor";
/// Kerwan Floor: a mining site's pad (doc 20 cut SM.2, §3.1).
pub const KERWAN_PACK: &str = "neighborhood.kerwan_floor";
/// `crates/tacsim/content/atlas/region.kerwan_floor.json`.
pub const KERWAN_REGION_JSON: &str = include_str!("../../content/atlas/region.kerwan_floor.json");
/// `crates/tacsim/content/atlas/neighborhood.kerwan_floor.json`.
pub const KERWAN_JSON: &str = include_str!("../../content/atlas/neighborhood.kerwan_floor.json");
/// Ahuna Flank's region pack (Ceres; doc 20 cut SM.2).
pub const AHUNA_REGION_PACK: &str = "region.ahuna_flank";
/// Ahuna Flank: a mining site's pad (doc 20 cut SM.2, §3.1).
pub const AHUNA_PACK: &str = "neighborhood.ahuna_flank";
/// `crates/tacsim/content/atlas/region.ahuna_flank.json`.
pub const AHUNA_REGION_JSON: &str = include_str!("../../content/atlas/region.ahuna_flank.json");
/// `crates/tacsim/content/atlas/neighborhood.ahuna_flank.json`.
pub const AHUNA_JSON: &str = include_str!("../../content/atlas/neighborhood.ahuna_flank.json");
/// Juling Shadow's region pack (Ceres; doc 20 cut SM.2).
pub const JULING_REGION_PACK: &str = "region.juling_shadow";
/// Juling Shadow: a mining site's pad (doc 20 cut SM.2, §3.1).
pub const JULING_PACK: &str = "neighborhood.juling_shadow";
/// `crates/tacsim/content/atlas/region.juling_shadow.json`.
pub const JULING_REGION_JSON: &str = include_str!("../../content/atlas/region.juling_shadow.json");
/// `crates/tacsim/content/atlas/neighborhood.juling_shadow.json`.
pub const JULING_JSON: &str = include_str!("../../content/atlas/neighborhood.juling_shadow.json");
/// Occator Rim's region pack (Ceres; doc 20 cut SM.2).
pub const OCCATOR_REGION_PACK: &str = "region.occator_rim";
/// Occator Rim: a mining site's pad (doc 20 cut SM.2, §3.1).
pub const OCCATOR_PACK: &str = "neighborhood.occator_rim";
/// `crates/tacsim/content/atlas/region.occator_rim.json`.
pub const OCCATOR_REGION_JSON: &str = include_str!("../../content/atlas/region.occator_rim.json");
/// `crates/tacsim/content/atlas/neighborhood.occator_rim.json`.
pub const OCCATOR_JSON: &str = include_str!("../../content/atlas/neighborhood.occator_rim.json");
/// Rheasilvia Commons's region pack (Vesta; doc 20 cut SM.2).
pub const RHEASILVIA_REGION_PACK: &str = "region.rheasilvia_commons";
/// Rheasilvia Commons: a mining site's pad (doc 20 cut SM.2, §3.1).
pub const RHEASILVIA_PACK: &str = "neighborhood.rheasilvia_commons";
/// `crates/tacsim/content/atlas/region.rheasilvia_commons.json`.
pub const RHEASILVIA_REGION_JSON: &str =
    include_str!("../../content/atlas/region.rheasilvia_commons.json");
/// `crates/tacsim/content/atlas/neighborhood.rheasilvia_commons.json`.
pub const RHEASILVIA_JSON: &str =
    include_str!("../../content/atlas/neighborhood.rheasilvia_commons.json");
/// **The twelve site packs** in `requires` order (doc 20 cut SM.2, §3.1): each
/// region before its neighborhood, in the lane's site order — Freeport Commons, Kerwan
/// Floor, Ahuna Flank, Juling Shadow, Occator Rim (Ceres), Rheasilvia Commons (Vesta).
/// Each is a 2,560 m surface region and one pad room carrying `port.dock`; they ride
/// [`station_packs`] after [`STATION_SOURCES`], so every place that applies the lane
/// has their pads first.
pub const SITE_SOURCES: [(&str, &str); 12] = [
    (COMMONS_REGION_PACK, COMMONS_REGION_JSON),
    (COMMONS_PACK, COMMONS_JSON),
    (KERWAN_REGION_PACK, KERWAN_REGION_JSON),
    (KERWAN_PACK, KERWAN_JSON),
    (AHUNA_REGION_PACK, AHUNA_REGION_JSON),
    (AHUNA_PACK, AHUNA_JSON),
    (JULING_REGION_PACK, JULING_REGION_JSON),
    (JULING_PACK, JULING_JSON),
    (OCCATOR_REGION_PACK, OCCATOR_REGION_JSON),
    (OCCATOR_PACK, OCCATOR_JSON),
    (RHEASILVIA_REGION_PACK, RHEASILVIA_REGION_JSON),
    (RHEASILVIA_PACK, RHEASILVIA_JSON),
];
/// Urvara Reach's region pack (Ceres; doc 32 cut S.1): a 5,120 m region, so a 512 site.
pub const URVARA_REGION_PACK: &str = "region.urvara_reach";
/// Urvara Reach: the first 512 site's pad (doc 32 cut S.1, §19).
pub const URVARA_PACK: &str = "neighborhood.urvara_reach";
/// `crates/tacsim/content/atlas/region.urvara_reach.json`.
pub const URVARA_REGION_JSON: &str = include_str!("../../content/atlas/region.urvara_reach.json");
/// `crates/tacsim/content/atlas/neighborhood.urvara_reach.json`.
pub const URVARA_JSON: &str = include_str!("../../content/atlas/neighborhood.urvara_reach.json");
/// **The wide site packs** (doc 32 cut S.1, ruling 2): sites whose region is wider than the
/// shipped 2,560 m — Urvara Reach, 5,120 m, so 512 cells a side. Kept apart from
/// [`SITE_SOURCES`] so the twelve 2,560 m packs and every pin over them stay as they were; they
/// ride [`station_packs`] right after them.
pub const WIDE_SITE_SOURCES: [(&str, &str); 2] = [
    (URVARA_REGION_PACK, URVARA_REGION_JSON),
    (URVARA_PACK, URVARA_JSON),
];
/// The rooms each site pack makes: the pad (doc 20 §3.1).
pub const SITE_ROOMS: usize = 1;
/// The rooms Ceres Freeport's pack makes (18a §1.3).
pub const CERES_ROOMS: usize = 13;
/// The rooms Stickney Yards' pack makes (18a §2.3).
pub const STICKNEY_ROOMS: usize = 12;
/// The rooms Aitken Highport's pack makes (18a §5; doc 19 cut A.8).
pub const AITKEN_ROOMS: usize = 12;
/// The rooms Voltaire Anchorage's pack makes (18a §6; doc 19 cut A.8).
pub const VOLTAIRE_ROOMS: usize = 11;
/// The rooms Ligeia Terminal's pack makes (18a §7; doc 19 cut A.8).
pub const LIGEIA_ROOMS: usize = 12;
/// The rooms the Isidis Concession's pack makes (doc 50 cut OP.1).
pub const ISIDIS_ROOMS: usize = 5;

/// The unit schema the shipped content declares.
pub const LINE_TANK: &str = "tacsim.unit.line_tank";

/// The resolution table the shipped content declares.
pub const RESOLUTION: &str = "tacsim.resolution.stock";

/// **The cores pack** (17b cut M3.1; doc 17 §9, D-UM-33): the doctrine core
/// (Class I), the line core (II) and the command core (III), which every
/// shipped chassis but the range's target fits one of.
pub const CORES: &str = "tacsim.pack.cores";

/// **The plants pack** (doc 39 cut IN.1; Q-39-35): the six power plants every shipped chassis's
/// `power` component names, four of them priced parts.
pub const PLANTS: &str = "tacsim.pack.plants";

/// The Class I core (`tacsim.pack.cores`): the scout's and the drone's.
pub const CORE_DOCTRINE: &str = "tacsim.core.doctrine";

/// The Class II core: the line tanks' and the bipeds'.
pub const CORE_LINE: &str = "tacsim.core.line";

/// The Class III core: the heavy's.
pub const CORE_COMMAND: &str = "tacsim.core.command";

// ---------------------------------------------------------------------------
// Doc 16 §9's extensions
// ---------------------------------------------------------------------------

/// `crates/tacsim/content/ammunition/laser_charge.json` (16b cut X.1).
pub const LASER_CHARGE_JSON: &str = include_str!("../../content/ammunition/laser_charge.json");
/// `crates/tacsim/content/weapons/laser_mk1.json` (16b cut X.1).
pub const LASER_MK1_JSON: &str = include_str!("../../content/weapons/laser_mk1.json");
/// `crates/tacsim/content/units/line_tank_laser.json` (16b cut X.1).
pub const LINE_TANK_LASER_JSON: &str = include_str!("../../content/units/line_tank_laser.json");

/// The laser weapon doc 16 §9 item 1 asks for.
pub const LASER_MK1: &str = "tacsim.weapon.laser_mk1";

/// The unit that carries it.
pub const LINE_TANK_LASER: &str = "tacsim.unit.line_tank_laser";

/// **Doc 16 §9 item 1's content, in `requires` order** (16b cut X.1): the laser,
/// its charge and the tank that carries it. Every later item of §9 has a table of
/// its own beside this one — see [`EXTENSIONS_BIPED`] for why.
///
/// Content the game **can** load and does not ship. It goes through exactly the
/// route an operator's `[tacsim].pack_paths` takes — one
/// [`crate::pack::load_pack`], one [`super::Catalog::build_game`], one set of C1
/// descriptors — and is kept out of [`SOURCES`] because doc 16 §9's whole rule is
/// that an extension passes *without changing* what the stock game is: the shipped
/// catalog is two weapons, one unit and one arena, and
/// `crates/tacsim/tests/definitions.rs` says so. An extension that quietly made it
/// three weapons would be a diff in a test this cut may not touch, and — more to
/// the point — would put a laser in a lobby that doc 16 §9 has not yet asked to
/// field one.
///
/// `crates/tacsim/tests/extensions.rs` loads it, pins every digest, and drives it
/// end to end.
pub const EXTENSIONS: [(&str, &str); 3] = [
    (
        "tacsim/content/ammunition/laser_charge.json",
        LASER_CHARGE_JSON,
    ),
    ("tacsim/content/weapons/laser_mk1.json", LASER_MK1_JSON),
    (
        "tacsim/content/units/line_tank_laser.json",
        LINE_TANK_LASER_JSON,
    ),
];

/// `crates/tacsim/content/units/biped_mk1.json` (16b cut X.2).
pub const BIPED_MK1_JSON: &str = include_str!("../../content/units/biped_mk1.json");

/// The biped doc 16 §9 item 2 asks for.
pub const BIPED_MK1: &str = "tacsim.unit.biped_mk1";

/// **Doc 16 §9 item 2's content** (16b cut X.2): the biped, which mounts the
/// shipped cannon, coaxial and sight and so requires no other extension row.
///
/// A table of its **own**, beside [`EXTENSIONS`] rather than inside it, and the
/// reason is the rule of cut X itself: X.1's acceptance asserts that the catalog
/// built from the laser rows is the stock game *plus the laser* — three weapons
/// and two unit schemas, exactly — and that test is one this cut may not touch.
/// A biped in the same table would make it three schemas and fail an assertion
/// about lasers that has nothing to do with bipeds. One table per item keeps each
/// acceptance a statement about its own content; the route, the loader, the
/// validation and the C1 descriptors are the one set X.1 established, through
/// [`extension_sources_of`].
pub const EXTENSIONS_BIPED: [(&str, &str); 1] =
    [("tacsim/content/units/biped_mk1.json", BIPED_MK1_JSON)];

/// `crates/tacsim/content/sensors/thermal_mk1.json` (16b cut X.3).
pub const THERMAL_MK1_JSON: &str = include_str!("../../content/sensors/thermal_mk1.json");
/// `crates/tacsim/content/units/line_tank_thermal.json` (16b cut X.3).
pub const LINE_TANK_THERMAL_JSON: &str = include_str!("../../content/units/line_tank_thermal.json");

/// The thermal sight doc 16 §9 item 3 asks for.
pub const THERMAL_MK1: &str = "tacsim.sensor.thermal_mk1";

/// The unit that mounts it.
pub const LINE_TANK_THERMAL: &str = "tacsim.unit.line_tank_thermal";

/// **Doc 16 §9 item 3's content, in `requires` order** (16b cut X.3): the thermal
/// sight and the tank that mounts it.
///
/// A table of its **own** beside [`EXTENSIONS`] and [`EXTENSIONS_BIPED`], for the
/// reason that constant gives: each item's acceptance states the whole of what its
/// own content adds to the catalog — here one sensor and one unit schema, and not
/// one weapon — and no later item may move an earlier one's count.
pub const EXTENSIONS_THERMAL: [(&str, &str); 2] = [
    ("tacsim/content/sensors/thermal_mk1.json", THERMAL_MK1_JSON),
    (
        "tacsim/content/units/line_tank_thermal.json",
        LINE_TANK_THERMAL_JSON,
    ),
];

/// `crates/tacsim/content/sensors/ecm_mk1.json` (16b cut X.4).
pub const ECM_MK1_JSON: &str = include_str!("../../content/sensors/ecm_mk1.json");
/// `crates/tacsim/content/units/line_tank_ecm.json` (16b cut X.4).
pub const LINE_TANK_ECM_JSON: &str = include_str!("../../content/units/line_tank_ecm.json");

/// The jamming pod doc 16 §9 item 4 asks for — a `sensor` row whose `jamming`
/// block is non-null, which is the item's own wording.
pub const ECM_MK1: &str = "tacsim.sensor.ecm_mk1";

/// The unit that carries it.
pub const LINE_TANK_ECM: &str = "tacsim.unit.line_tank_ecm";

/// **Doc 16 §9 item 4's content, in `requires` order** (16b cut X.4): the jamming
/// pod and the tank that carries it.
///
/// A table of its **own** beside the three before it, for the reason
/// [`EXTENSIONS_BIPED`] gives: each item's acceptance states the whole of what its
/// own content adds to the catalog — here one sensor row and one unit schema, and
/// no weapon — and no later item may move an earlier one's count.
pub const EXTENSIONS_ECM: [(&str, &str); 2] = [
    ("tacsim/content/sensors/ecm_mk1.json", ECM_MK1_JSON),
    (
        "tacsim/content/units/line_tank_ecm.json",
        LINE_TANK_ECM_JSON,
    ),
];

/// `crates/tacsim/content/sensors/eccm_mk1.json` (16b cut X.5).
pub const ECCM_MK1_JSON: &str = include_str!("../../content/sensors/eccm_mk1.json");
/// `crates/tacsim/content/units/line_tank_eccm.json` (16b cut X.5).
pub const LINE_TANK_ECCM_JSON: &str = include_str!("../../content/units/line_tank_eccm.json");

/// The counter-jamming filter doc 16 §9 item 5 asks for — a `sensor` row whose
/// `emission` block is non-null, which is the hook doc 16 §3.6 names.
pub const ECCM_MK1: &str = "tacsim.sensor.eccm_mk1";

/// The unit that carries it.
pub const LINE_TANK_ECCM: &str = "tacsim.unit.line_tank_eccm";

/// **Doc 16 §9 item 5's content, in `requires` order** (16b cut X.5): the filter and
/// the tank that carries it.
///
/// A table of its **own** beside the four before it, for the reason
/// [`EXTENSIONS_BIPED`] gives: each item's acceptance states the whole of what its
/// own content adds to the catalog — here one sensor row and one unit schema, and no
/// weapon and no pod — and no later item may move an earlier one's count.
pub const EXTENSIONS_ECCM: [(&str, &str); 2] = [
    ("tacsim/content/sensors/eccm_mk1.json", ECCM_MK1_JSON),
    (
        "tacsim/content/units/line_tank_eccm.json",
        LINE_TANK_ECCM_JSON,
    ),
];

/// `crates/tacsim/content/units/target_mk1.json` (16b cut O.3).
pub const TARGET_MK1_JSON: &str = include_str!("../../content/units/target_mk1.json");

/// **The range's target** (16b cut O.3; 16c N13): the stock hull with no weapon,
/// no sensor and no speed — what `SIM RANGE <n>` fields on the target side's
/// pods 1 to `n`.
pub const TARGET_MK1: &str = "tacsim.unit.target_mk1";

/// **The range's content** (16b cut O.3; 16c N13): one unit schema, which mounts
/// no weapon and no sensor and so requires no other pack at all.
///
/// A table of its **own** beside doc 16 §9's five, for the reason
/// [`EXTENSIONS_BIPED`] gives: each table's acceptance states the whole of what
/// its own content adds to the catalog — here one unit schema, and no weapon, no
/// ammunition and no sensor row — and no later table may move an earlier one's
/// count. It is not a §9 item; it is the fielded catalog's sixth table because
/// the range needs something on the pods to shoot at that does not shoot back,
/// and the fielded catalog is the one route a pod's tank can be refitted from.
pub const EXTENSIONS_TARGET: [(&str, &str); 1] =
    [("tacsim/content/units/target_mk1.json", TARGET_MK1_JSON)];

/// `crates/tacsim/content/ammunition/ap_30.json` (16b cut AE.2).
pub const AP_30_JSON: &str = include_str!("../../content/ammunition/ap_30.json");
/// `crates/tacsim/content/weapons/autocannon_30.json` (16b cut AE.2).
pub const AUTOCANNON_30_JSON: &str = include_str!("../../content/weapons/autocannon_30.json");
/// `crates/tacsim/content/ammunition/missile_round.json` (16b cut AE.2).
pub const MISSILE_ROUND_JSON: &str = include_str!("../../content/ammunition/missile_round.json");
/// `crates/tacsim/content/weapons/missile_lr.json` (16b cut AE.2).
pub const MISSILE_LR_JSON: &str = include_str!("../../content/weapons/missile_lr.json");

/// **The 30 mm autocannon** (16b cut AE.2; 16c N15): three rounds a pull every
/// ten seconds since doc 49 unit CC.2 (three before), in bites of 20, each round
/// its own draw under `burst:<seq>`. The scout car's first mount from its version
/// 2, so its bare `FIRE`.
pub const AUTOCANNON_30: &str = "tacsim.weapon.autocannon_30";

/// **The missile rack** (16b cut AE.2; 16c N15): four rounds, one every thirty
/// seconds since doc 49 unit CC.2 (six, one every ten, before), at 250 m/s — a
/// round with a flight time a moving target walks out from under. Doc 16 §3.5's
/// scheduled impact is the whole of its mechanism: a longer schedule and a due
/// event, and nothing new on the wire. The heavy's third mount from its version
/// 2, named `FIRE missiles`.
pub const MISSILE_LR: &str = "tacsim.weapon.missile_lr";

/// **The two weapons of 16b cut AE.2 and their ammunition, in `requires`
/// order** (16c N15): the 30 mm AP round, the autocannon that fires it, the
/// missile round and the rack that fires it — two weapons and two ammunition
/// families, and no unit schema.
///
/// A table of its **own**, for the reason [`EXTENSIONS_BIPED`] gives: its
/// acceptance states the whole of what it adds and no earlier table's count
/// moves. It is fielded **before** [`EXTENSIONS_CHASSIS`], because the scout
/// car and the heavy tank require the autocannon and the rack from their
/// version 2 on, and after [`EXTENSIONS_TARGET`], where every earlier table
/// already is.
pub const EXTENSIONS_ORDNANCE: [(&str, &str); 4] = [
    ("tacsim/content/ammunition/ap_30.json", AP_30_JSON),
    (
        "tacsim/content/weapons/autocannon_30.json",
        AUTOCANNON_30_JSON,
    ),
    (
        "tacsim/content/ammunition/missile_round.json",
        MISSILE_ROUND_JSON,
    ),
    ("tacsim/content/weapons/missile_lr.json", MISSILE_LR_JSON),
];

/// `crates/tacsim/content/units/scout_mk1.json` (16b cut AE.1).
pub const SCOUT_MK1_JSON: &str = include_str!("../../content/units/scout_mk1.json");

/// **The scout car** (16b cut AE.1; 16c N15): the fielded catalog's one
/// `wheeled` unit — thin, quick, and stopped by ground a tank crosses. From its
/// version 2 (16b cut AE.2) its first weapon is [`AUTOCANNON_30`] and the
/// coaxial is slaved to it.
pub const SCOUT_MK1: &str = "tacsim.unit.scout_mk1";

/// `crates/tacsim/content/units/heavy_mk1.json` (16b cut AE.1).
pub const HEAVY_MK1_JSON: &str = include_str!("../../content/units/heavy_mk1.json");

/// **The heavy tank** (16b cut AE.1; 16c N15): the stock tank's five sections
/// at 1.75 times the armour and two thirds the speed. From its version 2 (16b
/// cut AE.2) it carries [`MISSILE_LR`] beside the cannon, which stays its bare
/// `FIRE`.
pub const HEAVY_MK1: &str = "tacsim.unit.heavy_mk1";

/// `crates/tacsim/content/units/biped_mk2.json` (16b cut AE.1).
pub const BIPED_MK2_JSON: &str = include_str!("../../content/units/biped_mk2.json");

/// **The second biped** (16b cut AE.1; 16c N15): the laser in an arm, the
/// thermal sight in the head, the heat of the laser tank.
pub const BIPED_MK2: &str = "tacsim.unit.biped_mk2";

/// **The three chassis of 16b cut AE.1** (16c N15): the scout car, the heavy
/// tank and the second biped, in that order — three unit schemas, and no
/// weapon, ammunition or sensor row of their own.
///
/// A table of its **own**, for the reason [`EXTENSIONS_BIPED`] gives: its
/// acceptance states the whole of what it adds (three unit schemas) and no
/// earlier table's count moves. It is fielded **after** [`EXTENSIONS_TARGET`]
/// because the Mk2 biped requires the laser of [`EXTENSIONS`] and the thermal
/// sight of [`EXTENSIONS_THERMAL`], so it has to follow both; and, since **16b
/// cut AE.2** moved the scout and the heavy to version 2, after
/// [`EXTENSIONS_ORDNANCE`] too, whose autocannon and rack they carry.
pub const EXTENSIONS_CHASSIS: [(&str, &str); 3] = [
    ("tacsim/content/units/scout_mk1.json", SCOUT_MK1_JSON),
    ("tacsim/content/units/heavy_mk1.json", HEAVY_MK1_JSON),
    ("tacsim/content/units/biped_mk2.json", BIPED_MK2_JSON),
];

/// `crates/tacsim/content/units/drone_mk1.json` (16b cut AE.3).
pub const DRONE_MK1_JSON: &str = include_str!("../../content/units/drone_mk1.json");

/// **The ground drone** (16b cut AE.3; 16c N15; doc 16 §2 W2): a small tracked
/// sensor platform on a 250 cm mast, one `body` section, **no gun** — what it
/// sees its side sees through the mesh, and a laser kills it. The one unit
/// that declares `"class": "drone"`, so `[tacsim.arena].max_units_by_class`
/// caps it at one a side by default, and the end rules read it as the machine
/// that decides nothing (`Arena::eliminated`, `Arena::hold_presence`).
pub const DRONE_MK1: &str = "tacsim.unit.drone_mk1";

/// **The drone of 16b cut AE.3**, one unit schema and no weapon, ammunition or
/// sensor row of its own.
///
/// A table of its **own**, for the reason [`EXTENSIONS_BIPED`] gives: its
/// acceptance states the whole of what it adds (one unit schema) and no earlier
/// table's count moves. It requires only the stock sight, so it could go
/// anywhere after [`SOURCES`]; it is fielded **last**, after
/// [`EXTENSIONS_CHASSIS`], so every earlier table keeps its place.
pub const EXTENSIONS_DRONE: [(&str, &str); 1] =
    [("tacsim/content/units/drone_mk1.json", DRONE_MK1_JSON)];

/// `crates/tacsim/content/units/dray.json` (doc 18 cut IC2).
pub const DRAY_JSON: &str = include_str!("../../content/units/dray.json");

/// The Dray's pack id.
pub const DRAY_PACK: &str = "tacsim.pack.dray";

/// **The Dray** (doc 18 cut IC2; doc 18 §4.2, D-18-29): the Stickney-built bulk
/// hauler a First Captain charters — 240 t dry, a 100 t / 120 m³ hold, an
/// 80 t tank, a 120 crew-day locker, two berths, a `coast_hauler` drive — class
/// `hauler`, so never fielded in an arena.
pub const DRAY: &str = "tacsim.unit.dray";

/// **The trade run's hull, one unit schema and no weapon, ammunition or sensor
/// row of its own** (doc 18 cut IC2; doc 18 §4.2, D-18-29).
///
/// A table of its **own**, for the reason [`EXTENSIONS_BIPED`] gives: its
/// acceptance states the whole of what it adds (one unit schema, class
/// `hauler`, carrying `logistics` and `interior`) and no earlier table's count
/// moves. It requires nothing, so it could go anywhere; it is fielded **last**,
/// after [`EXTENSIONS_DRONE`], so every earlier table keeps its place. It is
/// fielded into the catalog (the drive table, the port code and the hull
/// template read it there) and **never fielded in an arena**:
/// `crate::definitions::UnitClass::fieldable` is false for a hauler, so the
/// lobby never offers one, `Arena::new` refuses one and the class-cap config
/// refuses the word.
pub const EXTENSIONS_HAULER: [(&str, &str); 1] = [("tacsim/content/units/dray.json", DRAY_JSON)];

/// `crates/tacsim/content/units/tv_prospector.json` (doc 20 cut SM.3a).
pub const TV_PROSPECTOR_JSON: &str = include_str!("../../content/units/tv_prospector.json");

/// The terrain vehicle's pack id.
pub const TV_PROSPECTOR_PACK: &str = "tacsim.pack.tv_prospector";

/// **The prospector terrain vehicle** (doc 20 cut SM.3a; doc 20 §4.1, D-20-6): a
/// 6 t tracked rig with a 12 t / 13.2 m³ ore hopper, a mast on a boom and an
/// empty cab — teleoperated in phase 1 (Q-20-4) — stowage-only logistics and no
/// drive, class `vehicle`, so never fielded in an arena. Occator leases it into
/// a Dray-P's bay (`+tv/lease`).
pub const TV_PROSPECTOR: &str = "tacsim.unit.tv_prospector";

/// `crates/tacsim/content/units/tv_escort.json` (doc 32 cut CF.6c).
pub const TV_ESCORT_JSON: &str = include_str!("../../content/units/tv_escort.json");

/// The escort line tank's pack id.
pub const TV_ESCORT_PACK: &str = "tacsim.pack.tv_escort";

/// **The escort line tank** (doc 32 cut CF.6c): the arena's stock line tank's combat profile
/// verbatim with an 8 t dry mass and a one-seat cab, class `vehicle`, so never fielded in an
/// arena. Occator leases it into a Dray-P's bay for escort work (`+tv/lease escort`).
pub const TV_ESCORT: &str = "tacsim.unit.tv_escort";

/// **The armed lease's design, one unit schema and no row of its own** (doc 32 cut CF.6c),
/// fielded **last**, after every earlier table, so none moves.
pub const EXTENSIONS_ESCORT: [(&str, &str); 1] =
    [("tacsim/content/units/tv_escort.json", TV_ESCORT_JSON)];

/// `crates/tacsim/content/units/tv_tender.json` (doc 41 cut RS.1).
pub const TV_TENDER_JSON: &str = include_str!("../../content/units/tv_tender.json");

/// The tender's pack id.
pub const TV_TENDER_PACK: &str = "tacsim.pack.tv_tender";

/// **The tender terrain vehicle** (doc 41 cut RS.1; §4.1, Q-41-1): the prospector's chassis
/// without the drill, 7 t dry, unarmed, a 2.7 t / 4.8 m³ `stow.bulk` stores compartment named by
/// `logistics.tender`, and the `recovery_optimized` tow coupling (3×, Q-41-27). Class `vehicle`,
/// never fielded in an arena. Occator leases it into a Dray-P's bay (`+tv/lease tender`).
pub const TV_TENDER: &str = "tacsim.unit.tv_tender";

/// **The tender, one unit schema and no row of its own** (doc 41 cut RS.1), fielded **last**,
/// after every earlier table, so none moves.
pub const EXTENSIONS_TENDER: [(&str, &str); 1] =
    [("tacsim/content/units/tv_tender.json", TV_TENDER_JSON)];

/// `crates/tacsim/content/units/tycho_crawler.json` (doc 41 cut RS.6a).
pub const TYCHO_CRAWLER_JSON: &str = include_str!("../../content/units/tycho_crawler.json");

/// The crawler's pack id.
pub const TYCHO_CRAWLER_PACK: &str = "tacsim.pack.tycho_crawler";

/// **Tycho Mutual's heavy recovery crawler** (doc 41 cut RS.6a; §4.4, Q-41-15, Q-41-29): 130 t
/// dry, tracked, unarmed, a crew of two, the `heavy` tow coupling (twice its mass, laden). Class
/// `vehicle`, never fielded in an arena. Rides in a lifter's bay.
pub const TYCHO_CRAWLER: &str = "tacsim.unit.tycho_crawler";

/// `crates/tacsim/content/units/tycho_lifter.json` (doc 41 cut RS.6a).
pub const TYCHO_LIFTER_JSON: &str = include_str!("../../content/units/tycho_lifter.json");

/// The lifter's pack id.
pub const TYCHO_LIFTER_PACK: &str = "tacsim.pack.tycho_lifter";

/// **Tycho Mutual's heavy lifter** (doc 41 cut RS.6a; §4.4, Q-41-15): the Dray-P's hull grown to
/// 600 t dry, one recovery bay of two places (the crawler and a 300 t load). Class `hauler`, never
/// fielded.
pub const TYCHO_LIFTER: &str = "tacsim.unit.tycho_lifter";

/// **Tycho's two designs, two unit schemas and no row of their own** (doc 41 cut RS.6a), fielded
/// **last**, after every earlier table, so none moves.
pub const EXTENSIONS_TYCHO: [(&str, &str); 2] = [
    (
        "tacsim/content/units/tycho_crawler.json",
        TYCHO_CRAWLER_JSON,
    ),
    ("tacsim/content/units/tycho_lifter.json", TYCHO_LIFTER_JSON),
];

/// `crates/tacsim/content/units/tv_wrecker.json` (doc 47 unit CO.10).
pub const TV_WRECKER_JSON: &str = include_str!("../../content/units/tv_wrecker.json");

/// The wrecker's pack id.
pub const TV_WRECKER_PACK: &str = "tacsim.pack.tv_wrecker";

/// **The wrecker terrain vehicle** (doc 47 unit CO.10): Occator's heavy recovery rig, the
/// tender's chassis widened and ballasted to 12 t dry (provisional), unarmed, a 1 t tool locker
/// and no tender stores, on the `recovery_optimized` coupling (3×, Q-41-27): 36 t laden, so a
/// player's tug takes in a raider's 29.9 t line tank. Class `vehicle`, never fielded in an
/// arena. Occator leases it into a Dray-P's bay (`+tv/lease wrecker`).
pub const TV_WRECKER: &str = "tacsim.unit.tv_wrecker";

/// **The wrecker, one unit schema and no row of its own** (doc 47 unit CO.10), fielded **last**,
/// after every earlier table, so none moves.
pub const EXTENSIONS_WRECKER: [(&str, &str); 1] =
    [("tacsim/content/units/tv_wrecker.json", TV_WRECKER_JSON)];

/// `crates/tacsim/content/units/raider_heavy.json` (doc 49 unit CC.6; Q-49-11).
pub const RAIDER_HEAVY_JSON: &str = include_str!("../../content/units/raider_heavy.json");

/// The belt raider's pack id.
pub const RAIDER_HEAVY_PACK: &str = "tacsim.pack.raider_heavy";

/// **The belt raider** (doc 49 unit CC.6; Q-49-11): her own unit file, where a Rust overlay over
/// the corvette stood. Her sections, drive, stowage and interior are the corvette's; her fit is
/// `tacsim.space_fit.raider_heavy`. Class `capital`, so never fielded in a ground arena.
pub const RAIDER_HEAVY: &str = "tacsim.unit.raider_heavy";

/// **The belt raider, one unit schema and no row of its own** (doc 49 unit CC.6), fielded after
/// every earlier table, so none moves.
pub const EXTENSIONS_RAIDER_HEAVY: [(&str, &str); 1] =
    [("tacsim/content/units/raider_heavy.json", RAIDER_HEAVY_JSON)];

/// `crates/tacsim/content/space/mounts.json` (doc 49 unit CC.6): the space mount rows.
pub const SPACE_MOUNTS_JSON: &str = include_str!("../../content/space/mounts.json");

/// The space mount rows' pack id.
pub const SPACE_MOUNTS_PACK: &str = "tacsim.pack.space_mounts";

/// `crates/tacsim/content/space/fits.json` (doc 49 unit CC.6): each hull's fit.
pub const SPACE_FITS_JSON: &str = include_str!("../../content/space/fits.json");

/// The hull fits' pack id.
pub const SPACE_FITS_PACK: &str = "tacsim.pack.space_fits";

/// **Space content as data** (doc 49 unit CC.6; Q-49-11): the mount rows and the fits that name
/// them, in `requires` order, fielded **last**, after every unit a fit names. Neither pack
/// mints a definition (`crate::definitions::space_mount`), so the registry is unmoved.
pub const EXTENSIONS_SPACE: [(&str, &str); 2] = [
    ("tacsim/content/space/mounts.json", SPACE_MOUNTS_JSON),
    ("tacsim/content/space/fits.json", SPACE_FITS_JSON),
];

/// `crates/tacsim/content/units/corvette.json` (doc 35b cut SF.R12).
pub const CORVETTE_JSON: &str = include_str!("../../content/units/corvette.json");

/// The corvette's pack id.
pub const CORVETTE_PACK: &str = "tacsim.pack.corvette";

/// **The customs patrol corvette** (doc 35b cut SF.R12): an armed capital hull
/// (`hull`, `hold`, `drive`) checked out through custody for Kirkwood picket
/// corvettes and non-picket interdiction cutters, class `capital`, so never
/// fielded in a ground arena.
pub const CORVETTE: &str = "tacsim.unit.corvette";

/// **The customs patrol corvette, one unit schema and no row of its own** (doc 35b cut SF.R12),
/// fielded **last**, after every earlier table, so none moves.
pub const EXTENSIONS_CORVETTE: [(&str, &str); 1] =
    [("tacsim/content/units/corvette.json", CORVETTE_JSON)];

/// `crates/tacsim/content/units/dray_p.json` (doc 20 cut SM.3a).
pub const DRAY_P_JSON: &str = include_str!("../../content/units/dray_p.json");

/// The Dray-P's pack id.
pub const DRAY_P_PACK: &str = "tacsim.pack.dray_p";

/// **The Dray-P** (doc 20 cut SM.3a; doc 20 §4.3, D-20-7): the Dray with a
/// two-rig vehicle bay aft of the hold and an 86 t / 103.2 m³ hold that takes
/// bulk and ore; tank, locker, berths, rail and drive the Dray's own. Class
/// `hauler`, never fielded in an arena. `+coop/refit prospector` re-binds a
/// chartered Dray to it in place (`crate::port::refit`).
pub const DRAY_P: &str = "tacsim.unit.dray_p";

/// **The terrain vehicle and its carrier, two unit schemas and no weapon,
/// ammunition or sensor row of their own** (doc 20 cut SM.3a; §4.1, §4.3).
///
/// A table of its **own**, for the reason [`EXTENSIONS_BIPED`] gives: its
/// acceptance states the whole of what it adds (the TV, class `vehicle`, and
/// the Dray-P, class `hauler`) and no earlier table's count moves. The TV
/// requires the stock sight, the Dray-P nothing; it is fielded **after**
/// [`EXTENSIONS_HAULER`], so every earlier table keeps its
/// place. Both are fielded into the catalog (each binds and mints a
/// `DefinitionRef`; the Dray-P has a burn-table row, the drive-less TV none) and
/// **neither is ever fielded in an arena**: `UnitClass::fieldable` is false for
/// both classes.
pub const EXTENSIONS_VEHICLES: [(&str, &str); 2] = [
    (
        "tacsim/content/units/tv_prospector.json",
        TV_PROSPECTOR_JSON,
    ),
    ("tacsim/content/units/dray_p.json", DRAY_P_JSON),
];

// ---------------------------------------------------------------------------
// The terrain vehicle's tools (doc 20 cut SM.3a; §4.1)
// ---------------------------------------------------------------------------

/// `crates/tacsim/content/tools/drill_core_mk1.json` (doc 20 cut SM.3a).
pub const DRILL_CORE_MK1_JSON: &str = include_str!("../../content/tools/drill_core_mk1.json");
/// `crates/tacsim/content/tools/scanner_mk1.json` (doc 20 cut SM.3a).
pub const SCANNER_MK1_JSON: &str = include_str!("../../content/tools/scanner_mk1.json");
/// `crates/tacsim/content/tools/battery_mk1.json` (doc 20 cut SM.3a).
pub const BATTERY_MK1_JSON: &str = include_str!("../../content/tools/battery_mk1.json");

/// The Mk1 core drill's id (doc 20 §4.1).
pub const DRILL_CORE_MK1: &str = "tacsim.tool.drill_core_mk1";
/// The Mk1 survey mast's id (doc 20 §4.1).
pub const SCANNER_MK1: &str = "tacsim.tool.scanner_mk1";
/// The Mk1 rig battery's id (doc 20 §4.1 "Charge", as data).
pub const BATTERY_MK1: &str = "tacsim.tool.battery_mk1";

/// **The tools, compiled in** (doc 20 cut SM.3a): three typed documents, not
/// packs ([`super::tools`] says why), read by
/// [`super::tools::tools_table`] and pinned by digest in
/// `crates/tacsim/tests/content.rs`.
pub const TOOL_SOURCES: [(&str, &str); 3] = [
    (
        "tacsim/content/tools/drill_core_mk1.json",
        DRILL_CORE_MK1_JSON,
    ),
    ("tacsim/content/tools/scanner_mk1.json", SCANNER_MK1_JSON),
    ("tacsim/content/tools/battery_mk1.json", BATTERY_MK1_JSON),
];

// ---------------------------------------------------------------------------
// The trade run's lane (doc 18 §4.4, §4.8; cut IC2)
// ---------------------------------------------------------------------------

/// **The lane pack's id** (doc 18 cut IC2; doc 18 §4.8, D-18-48).
///
/// **A published version is never mutated** (the store's rule,
/// `boot_reconcile`): IC2's v1 was published to every enabled world that booted
/// it, so cut IC3 publishes **v2** (the routes re-timed for the Dray's re-fitted
/// 226 km/s cruise, and the two `port` entries) and cut IC8 publishes v3 (the
/// vendors: v2's ten non-port entries and both ports' fields byte-for-byte, plus
/// each port's `vendors` array), and doc 19 cut A.1 publishes v4 (the astronomy
/// engine's sky: eleven real bodies and Kirkwood with semi-annual element tables
/// from JPL Horizons, 2340–2400; the two routes re-timed to the three-dimensional
/// chords at the epoch), and doc 19 cut A.4 publishes v5 (the two ports' `premium`
/// blocks). A world that latched v1, v2, v3 or v4 keeps that ledger
/// row and takes the shipped version by
/// `@atlas/pack plan tacsim.lane.ceres_phobos` / `@atlas/pack apply` — the boot
/// pass applies only never-latched packs (`mush-content/src/module.rs`). Address
/// lane symbols by ([`LANE_PACK`], version), never by bare id:
/// `TacsimStore::resolve` picks a bare id across loaded packs, and the lane
/// shares `sol`, `ceres`, `mars` and `ceres_freeport` with the corridor
/// fixtures. Only [`LANE_VERSION`] is a game source; v1's and v2's bytes are no longer
/// compiled in.
pub const LANE_PACK: &str = "tacsim.lane.ceres_phobos";
/// **The lane version this server ships** (doc 18 cut IC3; v3 since cut IC8; v4
/// since doc 19 cut A.1: the twelve bodies with element tables, the sky in three
/// dimensions, the routes re-timed to the epoch's 3D chords; v5 since doc 19 cut
/// A.4: both ports' `premium` blocks, the reach premium on demand-side bids; **v6
/// since doc 19 cut A.4b: both ports' `emergency` blocks, the emergency Wanted
/// bids; **v7 since doc 19 cut A.7**: the four moons — Luna about Earth, Phobos and
/// Deimos about Mars, Titan about Saturn — and Stickney Yards on Phobos; **v8 since
/// doc 19 cut A.8**: the three moon ports — Aitken Highport on Luna, Voltaire
/// Anchorage on Deimos, Ligeia Terminal on Titan — their six direct routes, Ceres's
/// `luna` key and the programme's two reference rows for goods v2; **v9 since doc 20
/// cut SM.2**: the six mining sites — Freeport Commons, Kerwan Floor, Ahuna Flank,
/// Juling Shadow and Occator Rim on Ceres, Rheasilvia Commons on Vesta — as places of
/// role `extraction` with their coordinates, six vendor-less site ports, twelve routes
/// (five same-body hops and the Rheasilvia passage, each both ways), the eight bodies'
/// surface figures, Ceres's and Vesta's geology tables, the Freeport's coordinates,
/// the Freeport Registry org and Ceres's six site routes keys); **v10 since doc 20 cut
/// SM.3a**: the programme's `refits` row (`prospector` → the Dray-P) and Occator's rig
/// pool (`ceres_port.vehicles`: eight terrain vehicles laid up in Occator's shed, leased
/// at the Exchange); **v11 since doc 20 cut SM.5**: the Exchange's three ore intakes
/// (`metal_ore`, `carbon_ore`, `strategic_ore`) and Occator's `ice_ore` intake, each
/// with its daily `refresh`, the programme's fixed `reference_minor` for the four ore
/// goods, Occator's appended capital raise (`raises: [250000]`) and the Freeport
/// Registry's prospecting `licence` block; **v12 since doc 20 cut SM.10**: the claim fees
/// beside the licence's (`claim_stake_major`, `claim_term_major`), the Pallas Syndicate
/// (`pallas_syndicate`, a Ceres org), Occator Rim's paper (`papers.occator_outer` and the
/// twelve outer blocks' `paper`); **v13 since relay cut R9b** (doc 15a): the Concord
/// Fleet Relief Command org at Luna and its `concord.relief` programme; **v14 since doc
/// 20 cut SM.12a**: the Exchange's and Occator's mills (`mill` rows: metal ore into
/// metal concentrate and ice ore into water ice, five to two, 20 t of ore a batch, at
/// most 40 t of ore an IC day); **v15 since doc 20 cut SM.12b**: Occator's yard at Occator
/// Rim (`site.yard`: a Dray-P hull settled on the pad, two rigs of Occator's pool in its
/// bay, its dispatcher working blocks F and G for ice ore, re-armed an IC hour after a
/// plan ends); **v16 since doc 32 cut CF.6c**: Occator's escort design (`vehicles.designs`: two
/// escort line tanks, `+tv/lease escort`, under the escort clearance); **v17 since doc 32 cut S.1**:
/// Urvara Reach, the first 512 site (a 5,120 m region, [`WIDE_SITE_SOURCES`]): its location on
/// Ceres, its open-tenure site port, its two routes and Ceres's `urvara` routes key; **v18 since
/// doc 36 cut GC.7**: the four munitions goods stocked and asked by the Co-op's chandlery at Ceres
/// and by Stickney Yards, and both ports' `workshop` blocks (Ceres's at the Dockmaster's Office,
/// Occator's, two berths at 1.2x the tariff; Stickney's at the Service Counter, the Yard's, four
/// berths at 1x), each opened as a `bay_refit` facility; **v19 since doc 36 cut GC.13**: both
/// ports' `medical` blocks (Ceres's at the arrivals hall, the Co-op's, two beds; Stickney's at
/// the customs hall, the Yard's, four beds), each opened as a `medical` facility that crew
/// treatment reads; **v21 since doc 41 cut RS.1**: Occator's third lease design, the tender
/// (`+tv/lease tender`, pool 2, 1,800 + 7,000 for 168 IC days, provisional); **v22 since doc 39
/// cut IN.6**: the seeded part rows; **v23 since doc 42 cut CR.2**: the five IC ports'
/// `authority` and `release_fee_cr` (the captive handover); **v24 since doc 39 cut IN.5**: Stickney's refinery (Kasei's
/// `kind: refine` mill row, concentrate into alloys at five to four, and its bid's `refresh`) and
/// works (Stickney Yards', its house purchase of Kasei's alloys), and the Ceres works of Freeport
/// Works (the new org), which stocks and asks carbon ore; **v31 since the player-response floor**
/// (owner rule, 2026-11-04; doc 20's cut notes): the Freeport Registry licence's `grace_ic_days`
/// 3 → 28 (v30 is doc 39 cut IN.11's, open beside it); **v34 since doc 47 unit CO.10**: Occator's
/// wrecker design (`vehicles.designs`: two `tv_wrecker` rigs, `+tv/lease wrecker`); **v35 since doc
/// 48 unit PL.1**: Occator's refine of water into propellant (a `kind: refine` mill row of its own
/// `volatiles` ask, five to four, 20 t a batch and an IC day, under a 5,000 t `floor_t` of
/// propellant) and the Ceres refinery Occator operates for it, at the Pressure Lobby; **v36 since doc
/// 48 unit PL.2**: the house processes (`kind: process` mill rows) — the Lunar Habitat Board's farm
/// and Titan Concession's of water and carbon feedstock into provisions, Crisium Instruments' fab
/// of strategic ore and metals into instrument boards with its two bids — and Titan Concession's
/// carbon-ore mill into feedstock with its carbon-ore bid, and the two farms' provisions asks; **v37 since
/// doc 48 unit PL.3**: Stickney Yards' seven munitions processes (alloys and carbon ore into
/// each ground and space munitions good, the works recipes' bill less its water), its alloys
/// bid, and its torpedo, spinal-round and point-defence stock and asks; **v38 since doc 48 unit
/// EX.3**: the port orgs' market roles (`roles: ["acceptor"]` on the orgs the board accepts
/// for, Q-48-9); **v56 since doc 53 unit CL.13b**: Stickney Yards' decoy canisters (Q-53-13), a
/// process, a stock row and an ask beside its torpedoes'. The port readiness report
/// (`crate::port::readiness`) reads the latched version against it, and every test
/// that names the lane's version reads it here.
///
/// **The relay seed moves with it** (doc 20 cut SM.12a). The relay pack
/// `tacsim.relay.luna_ceres` requires this lane at an exact version
/// (`mush_content::PackRequirement` is never a range), so a shipped relay seed that
/// requires the old lane refuses every fresh boot of a new one. Every lane version
/// therefore re-signs `crates/tacsim/content/relays/luna_ceres.json` at its next
/// version, requiring the new lane, entries unchanged: lane v13 ↔ relay v2 (relay cut
/// R10), lane v14 ↔ relay v3, lane v15 ↔ relay v4 (doc 20 cut SM.12b). Relay v5
/// follows Ceres v3's Oduya guidance update; relay v6 follows Ceres v4's Qureshi trust
/// service. Both still require lane v15, and their entries
/// remain unchanged. Lane v16 ↔ relay v7 (doc 32 cut CF.6c), lane v17 ↔ relay v8 (doc 32 cut
/// S.1), lane v18 ↔ relay v9 (doc 36 cut GC.7), lane v19 ↔ relay v10 (doc 36 cut GC.13), lane v20 ↔ relay v11 (doc 39 cuts IN.1 and IN.4), lane v21 ↔ relay v12 (doc 41 cut RS.1), lane v22 ↔ relay v13 (doc 39 cut IN.6), lane v23 ↔ relay v14 (doc 42 cut CR.2), lane v24 ↔ relay v15 (doc 39 cut IN.5), lane v31 ↔ relay v22 (the player-response floor; IN.11 holds lane v30 ↔ relay v21), lane v34 ↔ relay v25 (doc 47 unit CO.10), lane v35 ↔ relay v26 (doc 48 unit PL.1), lane v36 ↔ relay v27 (doc 48 unit PL.2), lane v37 ↔ relay v28 (doc 48 unit PL.3), lane v38 ↔ relay v29 (doc 48 unit EX.3), lane v39 ↔ relay v30 (doc 48 unit PL.5), lane v40 ↔ relay v31 (doc 48 unit PL.6), lane v41 ↔ relay v32 (doc 48 unit PL.8), lane v42 ↔ relay v33 (doc 48 unit EX.9), lane v43 ↔ relay v34 (doc 48 unit EX.10), lane v44 ↔ relay v35 (doc 48e lane L4), lane v45 ↔ relay v36 (doc 50 cut KC.0), lane v46 ↔ relay v37 (doc 50 cut OP.1), lane v47 ↔ relay v38 (doc 50 cut KC.2), lane v48 ↔ relay v39 (doc 50 cut KC.4), lane v49 ↔ relay v40 (doc 50 cut OP.4), lane v50 ↔ relay v41 (doc 50 cut OP.5), lane v51 ↔ relay v42 (doc 50 cut OP.7), lane v52 ↔ relay v43 (doc 50b item 9), lane v53 ↔ relay v44 (doc 50 cut OP.8 retune), lane v54 ↔ relay v45 (doc 50 cut OP.8's second Ceres hull), lane v55 ↔ relay v46 (Wave 168), lane v56 ↔ relay v48 (doc 53 unit CL.13b; relay v47 is B-570's), entries unchanged. The relay code reads any version from 2 as the full star
/// (`relay_world`'s `full_star`, `relay_content`'s upgrade preflight), so a kept world
/// whose relay latch stays at an older version — `@atlas/pack plan` reads "Nothing to
/// do." when no entry differs — keeps its star. The pins that move with it are the
/// relay digest in `mush-server/tests/split_boundary/relay_registry.rs`, the relay version in
/// `tests/stations.rs` and `mush-server/tests/split_boundary/boot_parity.rs`, the lane requirement in
/// `tests/stations.rs`, and the kept-world upgrade test in `relay_registry.rs`
/// (`sm12b_a_kept_v13_star_takes_lane_v15_and_relay_v6`), whose
/// `lane_v13` rebuilds the
/// published v13 by stripping every row added since: the next lane cut strips its own
/// rows there too and extends the test to its versions.
pub const LANE_VERSION: u32 = 56;
/// `crates/tacsim/content/lane/ceres_phobos.json`.
pub const LANE_JSON: &str = include_str!("../../content/lane/ceres_phobos.json");
/// The lane as one source, in apply order.
pub const LANE_SOURCES: [(&str, &str); 1] = [("tacsim/content/lane/ceres_phobos.json", LANE_JSON)];
/// **The industry recipes' pack id** (doc 39 cut IN.5, §4.3): the works' menu — `fittings`
/// (five tonnes of alloys and one of carbon ore into five of fittings, six work units, pooled);
/// IN.7 adds the part recipes at v2 (the mounts, the sights, the pods and the plants, each
/// `output_lots: each`, so the works arm commissions them); doc 48 unit PL.2 adds
/// `carbon_feedstock` at v3 (five tonnes of carbon ore pressed into four of feedstock, four work
/// units, pooled; provisional); doc 48 unit PL.3 adds the seven munitions rows at v4 (`ap_30`,
/// `ball_762`, `he_105`, `missile`, `torpedo`, `spinal_round`, `pd_box`: a tonne each of alloys,
/// carbon ore and water, sized by output count and work units so a produced round costs about
/// its GC.7 price; provisional); doc 48 unit PL.4 adds the houses' three conversions at v5, at
/// their ratios (`metals`: ten tonnes of metal ore into four of metals, two work units;
/// `volatiles`: twenty tonnes of ice ore into eight of water, two work units;
/// `structural_alloys`: five tonnes of metals into four of alloys, nine work units; pooled, each
/// fee about the house's own spread; provisional); doc 53 unit CL.13b adds `decoy_canister` at v6,
/// sized as the munitions rows are (provisional).
pub const INDUSTRY_RECIPES_PACK: &str = "tacsim.industry.recipes";
/// The pack's shipped version.
pub const INDUSTRY_RECIPES_VERSION: u32 = 6;
/// `crates/tacsim/content/industry/recipes-v2.json`.
pub const INDUSTRY_RECIPES_JSON: &str = include_str!("../../content/industry/recipes-v2.json");
/// The outbound route: Ceres Freeport by Kirkwood Depot to Stickney Yards.
pub const LANE_ROUTE_OUT: &str = "ceres_stickney";
/// The return route: Stickney Yards by Kirkwood Depot to Ceres Freeport.
pub const LANE_ROUTE_BACK: &str = "stickney_ceres";

/// The lane pack, loaded and digest-verified (doc 18 cut IC2). The production
/// boot list appends it after [`station_packs`] when `[tacsim].enabled`, and the
/// atlas shelves it after them.
///
/// # Errors
///
/// A message naming the file when the shipped pack does not verify — a build
/// error, since `crates/tacsim/tests/lane.rs` pins its digest.
pub fn lane_packs() -> Result<Vec<mush_content::Pack>, String> {
    LANE_SOURCES
        .iter()
        .map(|(name, json)| {
            mush_content::load_pack(json).map_err(|error| format!("{name}: {error}"))
        })
        .collect()
}

/// **The game's own seed sources** (doc 18 cut IC2; lead ruling R2): the lane,
/// named `<built-in …>`, which [`crate::verify_sources_with`] reads ahead of the
/// operator's files when the game content is on, so the store loads the lane
/// whose places the content latch applies and its routes materialize; beside it the
/// relay's manufacture recipe and (doc 39 cut IN.5, §4.3) the industry recipes, so every
/// deploy with the game on publishes the works' menu ([`INDUSTRY_RECIPES_PACK`]).
#[must_use]
pub fn game_seed_sources() -> Vec<PackSource> {
    LANE_SOURCES
        .iter()
        .chain(
            [
                (
                    "relays/manufacture-v1.json",
                    include_str!("../../content/relays/manufacture-v1.json"),
                ),
                ("industry/recipes-v2.json", INDUSTRY_RECIPES_JSON),
                // Doc 39 cut IN.9: the yard's hull recipes (each row pinned to its design's
                // bill, `crate::port::bill`).
                ("industry/hulls-v2.json", INDUSTRY_HULLS_JSON),
            ]
            .iter(),
        )
        .map(|(name, bytes)| PackSource {
            name: format!("<built-in {name}>"),
            bytes: (*bytes).to_string(),
        })
        .collect()
}

/// **The yard's hull recipes** (doc 39 cut IN.9, §4.7): `tacsim.industry.hulls` v3 (doc 39 cut IN.9b: the nine
/// templated designs beside v1's five), one recipe a buildable design, each a kit lot from its bill's bulk lines over its days.
/// Doc 48 unit PL.6: v3, every hull but the six light ones requiring `tacsim.yard.heavy` too
/// ([`crate::port::works::YARD_HEAVY_CAPABILITY`]), so Ceres's yard builds the light hulls.
pub const INDUSTRY_HULLS_JSON: &str = include_str!("../../content/industry/hulls-v2.json");

/// The extension packs as sources [`crate::verify_sources`] reads exactly as it
/// reads an operator's.
#[must_use]
pub fn extension_sources() -> Vec<PackSource> {
    extension_sources_of(&EXTENSIONS)
}

/// **One item's extension rows as operator sources** (16b cut X.2), the shape
/// every §9 item's acceptance loads its own content through.
#[must_use]
pub fn extension_sources_of(rows: &[(&str, &str)]) -> Vec<PackSource> {
    rows.iter()
        .map(|(name, bytes)| PackSource {
            name: format!("<extension {name}>"),
            bytes: (*bytes).to_string(),
        })
        .collect()
}

/// Every TacSim pack this crate ships, in `requires` order — a pack after every
/// pack it names.
///
/// **17b cut M3.1** puts the cores pack ([`CORES`]) ninth, before
/// `line_tank.json`, which requires it from its version 3 — and every chassis
/// of the extension tables after it does too, which this table being ahead of
/// all of them satisfies.
///
/// **Doc 39 cut IN.1** puts the plants pack ([`PLANTS`]) after it, before every chassis, each of
/// which requires it for its power component's plant.
pub const SOURCES: [(&str, &str); 10] = [
    ("tacsim/content/ammunition/he_105.json", HE_105_JSON),
    ("tacsim/content/ammunition/ball_762.json", BALL_762_JSON),
    ("tacsim/content/weapons/cannon_105.json", CANNON_105_JSON),
    ("tacsim/content/weapons/mg_coax.json", MG_COAX_JSON),
    ("tacsim/content/sensors/visual_mk1.json", VISUAL_MK1_JSON),
    ("tacsim/content/cores/cores.json", CORES_JSON),
    ("tacsim/content/plants/plants.json", PLANTS_JSON),
    ("tacsim/content/units/line_tank.json", LINE_TANK_JSON),
    ("tacsim/content/resolution.json", RESOLUTION_JSON),
    (
        "tacsim/content/arenas/proving_ground.json",
        PROVING_GROUND_JSON,
    ),
];

/// The shipped packs as sources [`crate::verify_sources`] reads exactly as it
/// reads an operator's.
#[must_use]
pub fn sources() -> Vec<PackSource> {
    SOURCES
        .iter()
        .map(|(name, bytes)| PackSource {
            name: format!("<built-in {name}>"),
            bytes: (*bytes).to_string(),
        })
        .collect()
}

/// **Every pack the fielded game loads** (16b cut Q.8): [`SOURCES`], then doc 16
/// §9's five extension items, then the range's target (16b cut O.3), in
/// `requires` order — a pack after every pack it names.
///
/// The six tables carry no dependency on one another: each armed unit requires
/// the stock cannon, coaxial and sight (plus, for the laser tank, the two laser
/// packs of its own table), the target requires nothing, and every sensor and
/// ammunition row requires nothing. So the order below is `EXTENSIONS`,
/// `EXTENSIONS_BIPED`, `EXTENSIONS_THERMAL`, `EXTENSIONS_ECM`, `EXTENSIONS_ECCM`,
/// which is the order doc 16 §9 numbers its items in, and then
/// `EXTENSIONS_TARGET`; `crates/tacsim/tests/content.rs` pins that every named
/// requirement is satisfied by a pack ahead of it.
///
/// **16b cut AE.1** appends a seventh, [`EXTENSIONS_CHASSIS`], after the
/// target: its Mk2 biped requires the laser and the thermal sight, which are
/// ahead of it here.
///
/// **16b cut AE.2** inserts an eighth, [`EXTENSIONS_ORDNANCE`], between the
/// target and the chassis: the scout car's version 2 requires the autocannon
/// and the heavy's the missile rack, so both weapons (and the two rounds they
/// fire, ahead of them in their own table) come first.
///
/// **16b cut AE.3** appends [`EXTENSIONS_DRONE`]: it requires only the stock
/// sight, and a table appended moves no earlier one.
///
/// **Doc 18 cut IC2** appends [`EXTENSIONS_HAULER`] after it: the Dray
/// requires nothing. It is in the catalog and
/// never in an arena (class `hauler`; doc 18 §4.2, D-18-29).
///
/// **Doc 20 cut SM.3a** appends [`EXTENSIONS_VEHICLES`] after that:
/// the terrain vehicle requires the stock sight (in [`SOURCES`]), the Dray-P
/// nothing. Both are in the catalog and never
/// in an arena (classes `vehicle` and `hauler`; D-20-6, D-20-7).
///
/// Every later table follows in the order of the array below.
///
/// Named `<built-in …>` like [`sources`], and not `<extension …>` like
/// [`extension_sources_of`]: through this route every table is shipped content
/// and not an operator's file, and the name is what a refusal quotes.
#[must_use]
pub fn fielded_sources() -> Vec<PackSource> {
    let mut out = sources();
    for table in [
        EXTENSIONS.as_slice(),
        EXTENSIONS_BIPED.as_slice(),
        EXTENSIONS_THERMAL.as_slice(),
        EXTENSIONS_ECM.as_slice(),
        EXTENSIONS_ECCM.as_slice(),
        EXTENSIONS_TARGET.as_slice(),
        EXTENSIONS_ORDNANCE.as_slice(),
        EXTENSIONS_CHASSIS.as_slice(),
        EXTENSIONS_DRONE.as_slice(),
        EXTENSIONS_HAULER.as_slice(),
        EXTENSIONS_VEHICLES.as_slice(),
        &[(
            "units/halcyon.json",
            include_str!("../../content/units/halcyon.json"),
        )],
        &[(
            "units/relay_station.json",
            include_str!("../../content/units/relay_station.json"),
        )],
        EXTENSIONS_WINTER_VALLEY.as_slice(),
        EXTENSIONS_MARS_CANYON.as_slice(),
        EXTENSIONS_ESCORT.as_slice(),
        EXTENSIONS_CORVETTE.as_slice(),
        EXTENSIONS_TENDER.as_slice(),
        EXTENSIONS_TYCHO.as_slice(),
        EXTENSIONS_WRECKER.as_slice(),
        // Doc 49 unit CC.6: the belt raider's unit file, then space content as data.
        EXTENSIONS_RAIDER_HEAVY.as_slice(),
        EXTENSIONS_SPACE.as_slice(),
    ] {
        out.extend(table.iter().map(|(name, bytes)| PackSource {
            name: format!("<built-in {name}>"),
            bytes: (*bytes).to_string(),
        }));
    }
    out
}

/// The two packs the content latch applies at a first boot, in order: the
/// arena's ground, then the arena.
///
/// # Errors
///
/// A message naming the file when a shipped pack does not verify — a build
/// error, since `crates/tacsim/tests/content.rs` pins both digests.
pub fn boot_packs() -> Result<Vec<mush_content::Pack>, String> {
    [
        (
            "tacsim/content/atlas/proving_ground.json",
            PROVING_GROUND_ATLAS_JSON,
        ),
        (
            "tacsim/content/arenas/proving_ground.json",
            PROVING_GROUND_JSON,
        ),
    ]
    .iter()
    .map(|(name, json)| mush_content::load_pack(json).map_err(|error| format!("{name}: {error}")))
    .collect()
}

/// The two packs of the second shipped arena (`winter_valley`, doc 30 cut WG.5),
/// in apply order: the atlas region pack (`tacsim.winter_valley`), then the
/// campaign-seed arena pack (`tacsim.pack.winter_valley`).
///
/// # Errors
///
/// A message naming the file when a shipped pack does not verify — a build
/// error, since `crates/tacsim/tests/domain_arena/content.rs` pins both digests.
pub fn winter_valley_packs() -> Result<Vec<mush_content::Pack>, String> {
    [
        (
            "tacsim/content/atlas/winter_valley.json",
            WINTER_VALLEY_ATLAS_JSON,
        ),
        (
            "tacsim/content/arenas/winter_valley.json",
            WINTER_VALLEY_JSON,
        ),
    ]
    .iter()
    .map(|(name, json)| mush_content::load_pack(json).map_err(|error| format!("{name}: {error}")))
    .collect()
}

/// The two packs of the first non-temperate biome arena (`mars_canyon`, doc 30 Q-30-7),
/// in apply order: the atlas region pack (`tacsim.mars_canyon`), then the
/// campaign-seed arena pack (`tacsim.pack.mars_canyon`).
///
/// # Errors
///
/// A message naming the file when a shipped pack does not verify — a build
/// error, since `crates/tacsim/tests/domain_arena/content.rs` pins both digests.
pub fn mars_canyon_packs() -> Result<Vec<mush_content::Pack>, String> {
    [
        (
            "tacsim/content/atlas/mars_canyon.json",
            MARS_CANYON_ATLAS_JSON,
        ),
        ("tacsim/content/arenas/mars_canyon.json", MARS_CANYON_JSON),
    ]
    .iter()
    .map(|(name, json)| mush_content::load_pack(json).map_err(|error| format!("{name}: {error}")))
    .collect()
}

/// The six station cast packs, loaded and digest-verified (doc 34 cut CS.0b, D-34-3).
///
/// # Errors
///
/// A message naming the pack when a shipped pack does not verify.
pub fn cast_packs() -> Result<Vec<mush_content::Pack>, String> {
    CAST_SOURCES
        .iter()
        .map(|(name, json)| {
            mush_content::load_pack(json).map_err(|error| format!("{name}: {error}"))
        })
        .collect()
}

/// Recombine a split station neighborhood JSON document with its companion cast pack
/// JSON (inserting `npc` and `lore` entries before the trailing `secret` entries, with
/// `"room_pack"` stripped from each `npc` def) so tests that reconstruct historical
/// pre-split v1/v2/v3 neighborhood packs reproduce the exact historical SHA-256 digests.
///
/// # Errors
///
/// Returns an error if either JSON document does not parse or lacks an `entries` array.
pub fn station_with_cast_value(
    station_json: &str,
    cast_json: &str,
) -> Result<serde_json::Value, String> {
    let mut doc: serde_json::Value =
        serde_json::from_str(station_json).map_err(|e| format!("station json: {e}"))?;
    let cast_doc: serde_json::Value =
        serde_json::from_str(cast_json).map_err(|e| format!("cast json: {e}"))?;
    let cast_entries = cast_doc
        .get("entries")
        .and_then(serde_json::Value::as_object)
        .ok_or_else(|| "cast json missing entries".to_owned())?;
    let entries = doc
        .get_mut("entries")
        .and_then(serde_json::Value::as_object_mut)
        .ok_or_else(|| "station json missing entries".to_owned())?;
    for (id, entry) in cast_entries {
        let mut entry = entry.clone();
        if entry.get("kind").and_then(serde_json::Value::as_str) == Some("npc")
            && let Some(def) = entry
                .get_mut("def")
                .and_then(serde_json::Value::as_object_mut)
        {
            def.remove("room_pack");
        }
        entries.insert(id.clone(), entry);
    }
    Ok(doc)
}

/// The station packs, loaded and digest-verified, in apply order
/// ([`STATION_SOURCES`], the six [`CAST_SOURCES`] of doc 34 cut CS.0b and doc 50 cut OP.1, then since doc 20
/// cut SM.2 the twelve [`SITE_SOURCES`]: a site port's apply needs its pad room, so the
/// site packs ride wherever the lane is applied; since doc 32 cut S.1 the
/// [`WIDE_SITE_SOURCES`] after them). They are the 2350 game's content: the
/// production boot list appends them after [`boot_packs`] when `[tacsim].enabled`
/// (doc 18 §4.7), and the atlas shelves them always. [`boot_packs`] itself stays the
/// proving ground's two, because the arena fixtures `pop()` the arena off its end.
///
/// # Errors
///
/// A message naming the pack when a shipped pack does not verify — a build error,
/// since `crates/tacsim/tests/stations.rs` pins the twelve station digests and
/// `crates/tacsim/tests/sites.rs` the twelve site digests.
pub fn station_packs() -> Result<Vec<mush_content::Pack>, String> {
    STATION_SOURCES
        .iter()
        .chain(CAST_SOURCES.iter())
        .chain(SITE_SOURCES.iter())
        .chain(WIDE_SITE_SOURCES.iter())
        .map(|(name, json)| {
            mush_content::load_pack(json).map_err(|error| format!("{name}: {error}"))
        })
        .collect()
}
