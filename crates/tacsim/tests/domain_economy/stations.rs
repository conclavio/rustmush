//! **Doc 18 cut IC1 acceptance** — the trade run's two IC stations, the IC door
//! and the IC-return rule, over the production composition (doc 18 §4.5, §4.6,
//! §4.7; D-18-3, D-18-19, D-18-35, D-18-49; 18a §0–§2).
//!
//! 1. the station packs (the corridor's four and, since doc 19 cut A.8, the moon
//!    ports' six) load, verify and are pinned (re-sign in place with
//!    `TACSIM_WRITE_CONTENT=1`, as `tests/content.rs` does);
//! 2. the production boot list and the atlas shelf carry them in order;
//! 3. they validate clean on the production roster;
//! 4. every door shares an edge and every exitless public seam is walled (pure,
//!    over 18a §0.4's boxes);
//! 5. the walls are walls on the rasterized floor each stands on, a door's seam
//!    is open, and every cross-deck portal point stands strictly inside both its
//!    rooms and clear of every restricted room;
//! 6. Stickney validates only because of its `port.dock` marker;
//! 7. a fresh world boots them;
//! 8. a kept world (dev1) takes them at its next boot and a third boot applies
//!    nothing;
//! 9. every public room is walkable by its authored aliases, and the three
//!    locked ways refuse a player and admit staff;
//! 10. the IC door refuses a pilot who left at Stickney, and `+ic` returns them;
//! 11. `+ic` and the door for a Ceres pilot and a new one;
//! 12. the principals never wake.
//!
//! Every test that boots the stations composes `content_module_with(true, true)`
//! through [`production_roster_with_starter`]; `support::roster_booting` is used
//! only for test 8's first boot, which needs the old boot list. Fixtures place
//! players with `World::move_to`, which emits no `Moved` and so stamps nothing;
//! `@teleport` would stamp.

use crate::support;

use std::collections::{BTreeMap, BTreeSet};
use std::path::{Path, PathBuf};

use mush_atlas::def::{ExitDef, FeatureDef, PortalAt, RoomDef, SurfaceDef};
use mush_atlas::raster::{Grid, shared_threshold};
use mush_atlas::{
    AtlasState, PointCm, RecordKey, Shape, SurfaceRef, TerrainClass, ValidateContext, blocking,
    validate,
};
use mush_content::{ContentState, Pack, parse_pack};
use mush_core::{Audience, CanonicalId, GOD, LIMBO, ObjId, ObjKind};
use mush_proto::OutputEvent;
use mush_testkit::{TestWorld, fold_module_ops, fold_module_ops_into};
use serde_json::Value;
use tacsim::TacsimConfig;
use tacsim::definitions::content::{
    AITKEN_PACK, AITKEN_REGION_PACK, AITKEN_ROOMS, CAST_AITKEN_PACK, CAST_CERES_PACK,
    CAST_ISIDIS_PACK, CAST_LIGEIA_PACK, CAST_SOURCES, CAST_STICKNEY_PACK, CAST_VOLTAIRE_PACK,
    CERES_PACK, CERES_REGION_PACK, CERES_ROOMS, ISIDIS_PACK, ISIDIS_REGION_PACK, ISIDIS_ROOMS,
    LANE_JSON, LANE_PACK, LANE_VERSION, LIGEIA_PACK, LIGEIA_REGION_PACK, LIGEIA_ROOMS,
    SITE_SOURCES, STATION_SOURCES, STICKNEY_PACK, STICKNEY_REGION_PACK, STICKNEY_ROOMS,
    VOLTAIRE_PACK, VOLTAIRE_REGION_PACK, VOLTAIRE_ROOMS, WIDE_SITE_SOURCES, boot_packs,
    station_packs, station_with_cast_value,
};
use tacsim::ic_return::{self, PORTS};

use support::ground::{UNSIGNED, sign};

// ---------------------------------------------------------------------------
// The pins
// ---------------------------------------------------------------------------

/// **The version each station pack ships at**: the region packs at 1;
/// `neighborhood.ceres_freeport` at 2 and `neighborhood.stickney_yards` at 3 since
/// doc 18 cut IC12 re-published both (the five 18a details under plain keys — C09
/// `hull registry board`, C14 `sailing plan forms`, P05 `sailing plan pad`, P11
/// `yard time board` and `insurers mark` — and Ceres' verb meta-text struck);
/// Stickney was 2 from cut IC8 (the P11 fittings card's text, lead 2c). Doc 18
/// cut IC14 (row 50, lead ruling L26) re-published Stickney at 4 with three verb
/// meta-text clauses struck — P04 `shift boards`, P07 `intake board`, P08 `price
/// board` — and nothing else ([`stickney_v3_json`] rebuilds v3 to its old pin). B-570
/// re-published Stickney at 5 with the two windows of the observation gallery
/// ([`before_the_windows`] rebuilds v4, and what stood on it, to the old pins).
fn station_version(pack: &str) -> u32 {
    match pack {
        CERES_PACK => 4,
        STICKNEY_PACK => 5,
        _ => 1,
    }
}

/// The pinned digests, in `STATION_SOURCES` order. An edit to a pack changes its
/// digest; the failure message prints the new values so a *reviewed* edit is a
/// line here plus the `digest` field in the pack itself.
const PINNED: [(&str, &str); 12] = [
    (
        CERES_REGION_PACK,
        "80b18bc047d703b5c6f2899155d4f914b68a190ab73a0e5695ffbaab6a4f83f0",
    ),
    (
        CERES_PACK,
        "4c82f80a84452b7259b5fa0201f91a707ff92c8bf73f6048e036d8dce4b75f62",
    ),
    (
        STICKNEY_REGION_PACK,
        "07e25b41e8e66f29e6d26773472f3783216f3c8d8967f5f2c091075047eeb2b1",
    ),
    (
        STICKNEY_PACK,
        "5720c2bda7b20183640d1061dc16dd885e7ecd12c4ddab4fb2390c66135f1a3b",
    ),
    // Doc 19 cut A.8: the three moon stations.
    (
        AITKEN_REGION_PACK,
        "4dd766c3ee4a31b0558502b93e2999366e4df3151cf878068bf61767af47f9c7",
    ),
    (
        AITKEN_PACK,
        "ffce4b47e94c21866470d622f5c40907e4cc4605aeaa6a614f1ff6afbd81e0a8",
    ),
    (
        VOLTAIRE_REGION_PACK,
        "98d9ceae7850a31f2124473952790cdfe526ee1f3ef65e060aff34870cc637f9",
    ),
    (
        VOLTAIRE_PACK,
        "9c7e01ed975d80ca98ebd9cfda1e021feaeaa7cb90a7f8b449b9831ef1e8d255",
    ),
    (
        LIGEIA_REGION_PACK,
        "73123abe208afc43b9dff7424fd3d3d004c35698025db3f8b71ed09d107861fe",
    ),
    (
        LIGEIA_PACK,
        "bd921f85e472ae0c8d99433d1bffac2df6e1957236f87b68c594f004e72b26d1",
    ),
    // Doc 50 cut OP.1: the Isidis Concession.
    (
        ISIDIS_REGION_PACK,
        "5bb2f7aa0a67a6e29218ef13361bf8332de1fadb03a18f8c3b3828278c675d6b",
    ),
    (
        ISIDIS_PACK,
        "e92e100a73027d9f418ef179d03f3f909b0bfa0718d7c4af336fab60a61b0045",
    ),
];

/// The six neighborhood packs (doc 19 cut A.8: the three moon stations joined; doc 50 cut
/// OP.1: the Isidis Concession).
const NEIGHBORHOODS: [&str; 6] = [
    CERES_PACK,
    STICKNEY_PACK,
    AITKEN_PACK,
    VOLTAIRE_PACK,
    LIGEIA_PACK,
    ISIDIS_PACK,
];

/// Stickney v3's pinned digest (doc 18 cut IC12), the content [`stickney_v3_json`]
/// rebuilds.
const STICKNEY_V3_DIGEST: &str = "df2e5af11f18c4a5c71bea9e0b5b187b7cdb97c037aecc6b433b9ee3a0d1b2eb";

const CERES_V2_DIGEST: &str = "641e1a3983447cca1a05bed6a839f98fe68c2afa683e0deee0c5e4e2904d8538";

fn restore_oduya_v2(doc: &mut Value) {
    restore_qureshi_v3(doc);
    doc["entries"]["npc.oduya"]["def"]["profile"] =
        serde_json::from_str(include_str!("../support/oduya_v2_profile.json"))
            .expect("the shipped v2 profile");
}

/// The Co-op wording as Ceres v1 to v3 published it: the registry's lay board and Oduya's
/// lore (the owner's 2026-11-17 ruling re-worded both in place for one stake per pilot and one
/// hull at a time).
fn restore_one_enrolment_wording(doc: &mut Value) {
    support::restore_ceres_before_2026_11_24(doc);
    let text = serde_json::to_string(doc)
        .expect("serializes")
        .replace(
            "ONE STAKE PER PILOT, ONE HULL AT A TIME.",
            "ONE ENROLMENT PER PILOT.",
        )
        .replace(
            "one stake per gateway account and one charter at a time, renewable after a recall or a release;",
            "one enrolment per gateway account;",
        );
    *doc = serde_json::from_str(&text).expect("parses");
}

fn restore_qureshi_v3(doc: &mut Value) {
    restore_one_enrolment_wording(doc);
    doc["entries"]["npc.qureshi"]["def"] =
        serde_json::from_str(include_str!("../support/qureshi_v3_def.json"))
            .expect("the shipped v3 Qureshi definition");
    doc["entries"]
        .as_object_mut()
        .expect("entries")
        .remove("lore.qureshi_personal");
}

fn ceres_v3_json() -> String {
    let mut doc = pack_json(CERES_PACK);
    doc["manifest"]["version"] = serde_json::json!(3);
    doc["manifest"]["digest"] = serde_json::json!(UNSIGNED);
    restore_qureshi_v3(&mut doc);
    sign(&serde_json::to_string_pretty(&doc).expect("serializes"))
}

fn ceres_v2_json() -> String {
    let mut doc = pack_json(CERES_PACK);
    doc["manifest"]["version"] = serde_json::json!(2);
    doc["manifest"]["digest"] = serde_json::json!(UNSIGNED);
    restore_oduya_v2(&mut doc);
    sign(&serde_json::to_string_pretty(&doc).expect("serializes"))
}

/// The files under `crates/tacsim/content/`, in `STATION_SOURCES` order.
const FILES: [&str; 12] = [
    "atlas/region.ceres_freeport.json",
    "atlas/neighborhood.ceres_freeport.json",
    "atlas/region.stickney_yards.json",
    "atlas/neighborhood.stickney_yards.json",
    "atlas/region.aitken_highport.json",
    "atlas/neighborhood.aitken_highport.json",
    "atlas/region.voltaire_anchorage.json",
    "atlas/neighborhood.voltaire_anchorage.json",
    "atlas/region.ligeia_terminal.json",
    "atlas/neighborhood.ligeia_terminal.json",
    "atlas/region.isidis_concession.json",
    "atlas/neighborhood.isidis_concession.json",
];

fn content_dir() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("content")
}

fn writing() -> bool {
    std::env::var("TACSIM_WRITE_CONTENT").is_ok_and(|v| v == "1")
}

// ---------------------------------------------------------------------------
// The rig
// ---------------------------------------------------------------------------

fn config() -> TacsimConfig {
    TacsimConfig {
        enabled: true,
        ..TacsimConfig::default()
    }
}

/// The production roster, composed as `mush_server::boot` composes it, with the
/// starter area and the game's boot packs on — `content_module_with(true, true)`,
/// so the ten station packs boot after the proving ground. A copy of
/// `tests/cockpit.rs`'s `roster_with`: the character sheet is left out for the
/// reason given there (its chargen payload handler cannot be registered twice in
/// one process), which also leaves out the onboarding gate, so a spawned player
/// walks.
fn production_roster_with_starter(cfg: TacsimConfig) -> Vec<Box<dyn mush_core::GameModule>> {
    use tacsim::composition as comp;

    let game = tacsim::GameEconomyConfig::default();
    // Doc 18 cut IC5: `tacsim` the third quantity delegate, the inventory cell
    // handed to the layer below.
    let (mut mods, inventory) = comp::domain_modules_with_economy(
        mush_economy::EconomyConfig::default(),
        mush_atlas::AtlasConfig::default(),
        &game,
    );
    mods.push(comp::npc_module(comp::npc_agent_adapter()));
    // Doc 18 cut IC2 (lead ruling R2): the production composition loads the game's
    // seed packs (the lane) on the same switch the content latch's boot list rides.
    mods.push(comp::tacsim_module_wired(cfg, true, inventory));
    mods.push(comp::content_module_with(true, true).expect("the content module composes"));
    mods
}

fn booted() -> TestWorld {
    TestWorld::with_modules(production_roster_with_starter(config()))
}

fn said(tw: &TestWorld, events: &[(Audience, OutputEvent)], who: ObjId) -> String {
    tw.seen_by(events, who).join("\n")
}

fn atlas(tw: &TestWorld) -> &AtlasState {
    tw.world().module_state::<AtlasState>().expect("atlas")
}

fn content(tw: &TestWorld) -> &ContentState {
    tw.world().module_state::<ContentState>().expect("content")
}

fn id(text: &str) -> CanonicalId {
    CanonicalId::new(text).expect("a canonical id")
}

/// The object a pack entry made, through the content latch (`limbo` is `#0`).
fn obj(tw: &TestWorld, pack: &str, entry: &str) -> ObjId {
    if entry == "limbo" {
        return LIMBO;
    }
    mush_atlas::travel::latched_object(tw.world(), &RecordKey::new(id(pack), id(entry)))
        .unwrap_or_else(|| panic!("{pack}.{entry} is not latched"))
}

fn location(tw: &TestWorld, who: ObjId) -> Option<ObjId> {
    tw.world().get(who).and_then(|o| o.location)
}

/// One latch as the kept-world test compares it: version, digest, entry → object.
type LatchView = (u32, String, BTreeMap<String, Option<ObjId>>);

/// Every latch, by pack.
fn latches(tw: &TestWorld) -> BTreeMap<String, LatchView> {
    content(tw)
        .latches
        .all()
        .map(|a| {
            (
                a.pack().to_string(),
                (
                    a.version(),
                    a.digest().to_hex(),
                    a.entries()
                        .iter()
                        .map(|(k, e)| (k.to_string(), e.object()))
                        .collect(),
                ),
            )
        })
        .collect()
}

fn live_objects(tw: &TestWorld) -> usize {
    tw.world()
        .iter()
        .filter(|o| !o.flags.contains(mush_core::Flags::GOING))
        .count()
}

/// The decoded JSON of a station pack's file (with its companion `tacsim.cast.<station>`
/// entries recombined for neighborhood packs so historical v1/v2/v3 rebuilds and
/// `entries_of(pack, "npc")` work across the CS.0b split).
fn pack_json(pack: &str) -> Value {
    let (_, json) = STATION_SOURCES
        .iter()
        .find(|(name, _)| *name == pack)
        .expect("a station pack");
    if let Some(station) = pack.strip_prefix("neighborhood.") {
        let cast_id = format!("tacsim.cast.{station}");
        if let Some((_, cast_json)) = CAST_SOURCES.iter().find(|(name, _)| *name == cast_id) {
            return station_with_cast_value(json, cast_json).expect("station with cast");
        }
    }
    serde_json::from_str(json).expect("the pack is JSON")
}

/// The entries of `kind` in a station pack, by id.
fn entries_of(pack: &str, kind: &str) -> BTreeMap<String, Value> {
    pack_json(pack)["entries"]
        .as_object()
        .expect("entries")
        .iter()
        .filter(|(_, e)| e["kind"] == kind)
        .map(|(k, e)| (k.clone(), e["def"].clone()))
        .collect()
}

fn rooms_of(pack: &str) -> BTreeMap<String, RoomDef> {
    entries_of(pack, "room")
        .into_iter()
        .map(|(k, v)| (k, serde_json::from_value(v).expect("a room def")))
        .collect()
}

fn exits_of(pack: &str) -> BTreeMap<String, ExitDef> {
    entries_of(pack, "exit")
        .into_iter()
        .map(|(k, v)| (k, serde_json::from_value(v).expect("an exit def")))
        .collect()
}

fn walls_of(pack: &str) -> BTreeMap<String, FeatureDef> {
    entries_of(pack, "feature")
        .into_iter()
        .map(|(k, v)| {
            (
                k,
                serde_json::from_value::<FeatureDef>(v).expect("a feature def"),
            )
        })
        .filter(|(_, f)| f.feature_kind == mush_atlas::record::FeatureKind::Wall)
        .collect()
}

fn floor_of(def: &RoomDef) -> i16 {
    match &def.surface {
        SurfaceDef::Floor(_, index) => *index,
        SurfaceDef::Ground => panic!("a station room stands on a floor"),
    }
}

fn shape_of(def: &RoomDef) -> Shape {
    def.footprint
        .to_footprint()
        .shape()
        .expect("a room footprint")
}

fn cm(p: mush_atlas::Point2) -> PointCm {
    p.to_cm().expect("a point")
}

fn same_segment(a: (PointCm, PointCm), b: (PointCm, PointCm)) -> bool {
    a == b || (a.0 == b.1 && a.1 == b.0)
}

/// The first `;`-segment after an exit name's display segment.
fn first_alias(name: &str) -> &str {
    name.split(';')
        .nth(1)
        .map(str::trim)
        .unwrap_or_else(|| panic!("{name} has no alias"))
}

/// Validate every station pack against the production world it is applied in.
fn station_findings(tw: &TestWorld) -> Vec<(String, Vec<mush_atlas::Finding>)> {
    let w = tw.world();
    station_packs()
        .expect("the station packs verify")
        .iter()
        .map(|pack| {
            let cx = ValidateContext::for_pack(w, atlas(tw), content(tw), pack);
            (pack.manifest().id().to_string(), validate(pack, &cx))
        })
        .collect()
}

// ---------------------------------------------------------------------------
// 1. The pins
// ---------------------------------------------------------------------------

#[test]
fn ic1_the_station_packs_load_and_their_digests_are_pinned() {
    if writing() {
        // Re-sign **in place**, as `tests/content.rs` does: the declared digest's
        // hex is swapped for the placeholder and then for the computed value, so
        // the authored formatting survives and the diff of a re-sign is one line.
        for relative in FILES {
            let path = content_dir().join(relative);
            let raw = std::fs::read_to_string(&path).expect("the content file exists");
            let declared = parse_pack(&raw)
                .expect("the pack parses")
                .manifest()
                .digest()
                .to_hex();
            let unsigned = raw.replace(&declared, UNSIGNED);
            std::fs::write(&path, sign(&unsigned)).expect("the content file is writable");
        }
        return;
    }
    // Parsed without the digest compare, so one run reports every moved digest at
    // once — the content digest is what is pinned; `load_pack` is what boot uses.
    let mut report = Vec::new();
    for ((name, json), (pack, pinned)) in STATION_SOURCES.iter().zip(PINNED) {
        let parsed = parse_pack(json).expect(name);
        assert_eq!(parsed.manifest().id().as_str(), pack);
        assert_eq!(parsed.manifest().version(), station_version(pack), "{pack}");
        let actual = parsed.computed_digest().expect("digests").to_hex();
        if actual != pinned {
            report.push(format!("    ({pack:?}, {actual:?}),"));
        }
    }
    assert!(
        report.is_empty(),
        "station pack digests moved; if the edit was reviewed, pin them here and in each \
         pack's `digest` field:\n{}",
        report.join("\n")
    );
    assert_eq!(
        station_packs().expect("the station packs verify").len(),
        32,
        "the corridor's four, doc 19 cut A.8's six, doc 50 cut OP.1's Isidis station and cast, doc 34 cut CS.0b's five cast packs, doc 20 cut SM.2's twelve site packs, and doc 32 cut S.1's two wide site packs"
    );
}

#[test]
fn ic1_the_declared_digest_is_the_content_digest() {
    for (name, json) in STATION_SOURCES {
        let pack = parse_pack(json).expect(name);
        assert_eq!(
            pack.computed_digest().expect("digests").to_hex(),
            pack.manifest().digest().to_hex(),
            "{name}: the digest field must be re-derived, never hand-edited"
        );
    }
}

// ---------------------------------------------------------------------------
// 2. The boot list and the shelf
// ---------------------------------------------------------------------------

#[test]
fn ic1_the_boot_list_and_the_shelf_carry_the_stations_in_order() {
    use tacsim::composition::boot_pack_list;

    let ids = |packs: &[Pack]| -> Vec<String> {
        packs
            .iter()
            .map(|p| p.manifest().id().to_string())
            .collect()
    };
    let full = boot_pack_list(true, true).expect("the boot list loads");
    let mut want: Vec<String> = mush_atlas::starter::SOURCES
        .iter()
        .map(|(_, json)| {
            parse_pack(json)
                .expect("starter")
                .manifest()
                .id()
                .to_string()
        })
        .collect();
    want.extend(ids(&boot_packs().expect("the game packs")));
    want.extend(STATION_SOURCES.iter().map(|(name, _)| (*name).to_string()));
    // Doc 34 cut CS.0b: the five station cast packs ride `station_packs()` after `STATION_SOURCES`.
    want.extend(CAST_SOURCES.iter().map(|(name, _)| (*name).to_string()));
    // Doc 20 cut SM.2: the twelve site packs ride `station_packs()` after the stations.
    want.extend(SITE_SOURCES.iter().map(|(name, _)| (*name).to_string()));
    // Doc 32 cut S.1: the two wide site packs right after them.
    want.extend(
        WIDE_SITE_SOURCES
            .iter()
            .map(|(name, _)| (*name).to_string()),
    );
    // Doc 18 cut IC2: the lane after the stations (the game's thirteen boot packs
    // since doc 19 cut A.8, twenty-five since doc 20 cut SM.2).
    want.push(LANE_PACK.to_string());
    want.extend(
        [
            "region.kirkwood_depot",
            "region.mercury_relay",
            "neighborhood.malapert_exchange",
            "neighborhood.phobos_exchange",
            "neighborhood.kirkwood_depot",
            "neighborhood.mercury_relay",
            "tacsim.relay.luna_ceres",
            "tacsim.passengers.stickney",
            "tacsim.crew.ceres",
            "tacsim.passengers.ceres",
            "tacsim.quests.first_steps",
            "tacsim.quests.leila_followup",
            "tacsim.quests.port_connections",
            "tacsim.quests.safe_passage",
            "tacsim.quests.survey_work",
            "tacsim.quests.guided_onboarding",
        ]
        .into_iter()
        .map(str::to_string),
    );
    assert_eq!(ids(&full), want);
    assert_eq!(
        full.len(),
        54,
        "three starter, two proving ground, twelve stations, six station cast packs (doc 34 cut \
         CS.0b; doc 50 cut OP.1's Isidis), the twelve site packs (doc 20 cut SM.2), two wide site packs (doc 32 cut S.1), \
         the lane, seven R10 relay/geography \
         packs, two passenger packs, the crew pack and the optional & guided quests"
    );
    let site_regions: Vec<&str> = SITE_SOURCES
        .iter()
        .chain(WIDE_SITE_SOURCES.iter())
        .step_by(2)
        .map(|(name, _)| *name)
        .collect();
    // Region packs require nothing; each neighborhood requires its region at 1.
    for pack in &full[5..] {
        let requires: Vec<(String, u32)> = pack
            .manifest()
            .requires()
            .iter()
            .map(|r| (r.id.to_string(), r.version))
            .collect();
        match pack.manifest().id().as_str() {
            CERES_REGION_PACK | STICKNEY_REGION_PACK | AITKEN_REGION_PACK
            | VOLTAIRE_REGION_PACK | LIGEIA_REGION_PACK | ISIDIS_REGION_PACK => {
                assert!(requires.is_empty())
            }
            CERES_PACK => assert_eq!(requires, vec![(CERES_REGION_PACK.to_string(), 1)]),
            STICKNEY_PACK => assert_eq!(requires, vec![(STICKNEY_REGION_PACK.to_string(), 1)]),
            // Doc 19 cut A.8: the moon stations.
            AITKEN_PACK => assert_eq!(requires, vec![(AITKEN_REGION_PACK.to_string(), 1)]),
            VOLTAIRE_PACK => assert_eq!(requires, vec![(VOLTAIRE_REGION_PACK.to_string(), 1)]),
            LIGEIA_PACK => assert_eq!(requires, vec![(LIGEIA_REGION_PACK.to_string(), 1)]),
            // Doc 50 cut OP.1: the Isidis Concession.
            ISIDIS_PACK => assert_eq!(requires, vec![(ISIDIS_REGION_PACK.to_string(), 1)]),
            // Doc 34 cut CS.0b: the five station cast packs.
            CAST_CERES_PACK => assert_eq!(requires, vec![(CERES_PACK.to_string(), 4)]),
            CAST_STICKNEY_PACK => assert_eq!(requires, vec![(STICKNEY_PACK.to_string(), 5)]),
            CAST_AITKEN_PACK => assert_eq!(requires, vec![(AITKEN_PACK.to_string(), 1)]),
            CAST_VOLTAIRE_PACK => assert_eq!(requires, vec![(VOLTAIRE_PACK.to_string(), 1)]),
            CAST_LIGEIA_PACK => assert_eq!(requires, vec![(LIGEIA_PACK.to_string(), 1)]),
            CAST_ISIDIS_PACK => assert_eq!(requires, vec![(ISIDIS_PACK.to_string(), 1)]),
            // Doc 18 cut IC2: the lane requires nothing.
            LANE_PACK => assert!(requires.is_empty()),
            "tacsim.relay.luna_ceres" => assert_eq!(
                requires,
                vec![
                    (AITKEN_PACK.to_string(), 1),
                    (CERES_PACK.to_string(), 4),
                    ("neighborhood.malapert_exchange".into(), 1),
                    ("neighborhood.phobos_exchange".into(), 2),
                    ("neighborhood.kirkwood_depot".into(), 1),
                    ("neighborhood.mercury_relay".into(), 1),
                    (STICKNEY_PACK.into(), 5),
                    (VOLTAIRE_PACK.into(), 1),
                    // Doc 20 cut SM.12a: relay v3 requires lane v14 (v2 required v13).
                    // Doc 20 cut SM.12b: relay v4 requires lane v15.
                    // Doc 32 cut CF.6c: relay v7 requires lane v16.
                    // Doc 32 cut S.1: relay v8 requires lane v17.
                    // Doc 36 cut GC.7: relay v9 requires lane v18; cut GC.13: relay v10, v19; doc 39
                    // cut IN.1: relay v11, v20; doc 41 cut RS.1: relay v12, v21; doc 39 cut IN.6:
                    // relay v13, v22; doc 42 cut CR.2: relay v14, v23; doc 39 cut IN.5: relay v15, v24.
                    // Doc 39 cut IN.9: relay v18, v27; doc 41 cut RS.6a: relay v19, v28.
                    // Doc 39 cut IN.10: relay v20, v29; the player-response floor: relay v22, v31.
                    // Doc 39 cut IN.11: relay v23, v32; the IN.11 house-restock ruling: relay v24, v33.
                    // Doc 47 unit CO.10: relay v25, v34; doc 48 unit PL.1: relay v26, v35.
                    // Doc 48 unit PL.2: relay v27, v36; doc 48 unit PL.3: relay v28, v37.
                    // Doc 48 unit EX.3: relay v29, v38; doc 48 unit PL.5: relay v30, v39.
                    // Doc 48 unit PL.6: relay v31, v40; doc 48 unit PL.8: relay v32, v41.
                    // Doc 48 unit EX.9: relay v33, v42; doc 48 unit EX.10: relay v34, v43.
                    // Doc 48e lane L4: relay v35, v44; doc 50 cut KC.0: relay v36, v45.
                    // Doc 50 cut OP.1: relay v37, v46.
                    // Wave 168: relay v46, lane v55. B-570: relay v47, Stickney v5.
                    // Doc 53 unit CL.13b: relay v48, lane v56.
                    (LANE_PACK.into(), 56)
                ]
            ),
            "region.kirkwood_depot" | "region.mercury_relay" => assert!(requires.is_empty()),
            "neighborhood.malapert_exchange" => {
                assert_eq!(requires, vec![(AITKEN_REGION_PACK.into(), 1)])
            }
            "neighborhood.phobos_exchange" => assert_eq!(
                requires,
                vec![(STICKNEY_REGION_PACK.into(), 1), (STICKNEY_PACK.into(), 5)]
            ),
            "neighborhood.kirkwood_depot" => {
                assert_eq!(requires, vec![("region.kirkwood_depot".into(), 1)])
            }
            "neighborhood.mercury_relay" => {
                assert_eq!(requires, vec![("region.mercury_relay".into(), 1)])
            }
            "tacsim.passengers.stickney" | "tacsim.passengers.ceres" => assert_eq!(
                requires,
                vec![(CERES_PACK.into(), 4), (STICKNEY_PACK.into(), 5)]
            ),
            "tacsim.quests.first_steps" => assert_eq!(
                requires,
                vec![
                    (CERES_PACK.into(), 4),
                    (STICKNEY_PACK.into(), 5),
                    ("tacsim.passengers.ceres".into(), 2),
                ]
            ),
            "tacsim.quests.leila_followup" => assert_eq!(
                requires,
                vec![
                    ("tacsim.passengers.stickney".into(), 3),
                    (CERES_PACK.into(), 4),
                    (STICKNEY_PACK.into(), 5),
                ]
            ),
            "tacsim.crew.ceres" => assert_eq!(requires, vec![(CERES_PACK.into(), 4)]),
            "tacsim.quests.port_connections" => assert_eq!(requires, vec![(CERES_PACK.into(), 4)]),
            "tacsim.quests.safe_passage" => assert_eq!(
                requires,
                vec![
                    (CERES_PACK.into(), 4),
                    ("tacsim.passengers.ceres".into(), 2)
                ]
            ),
            "tacsim.quests.survey_work" => assert_eq!(
                requires,
                vec![
                    (CERES_PACK.into(), 4),
                    ("tacsim.quests.first_steps".into(), 3)
                ]
            ),
            "tacsim.quests.guided_onboarding" => assert_eq!(
                requires,
                vec![(CERES_PACK.into(), 4), (STICKNEY_PACK.into(), 5)]
            ),
            // Doc 20 cut SM.2: the site regions require nothing; each site
            // neighborhood requires its region at 1.
            site if site_regions.contains(&site) => assert!(requires.is_empty()),
            site if site.starts_with("neighborhood.") => {
                let region = site.replacen("neighborhood.", "region.", 1);
                assert!(site_regions.contains(&region.as_str()), "{site}");
                assert_eq!(requires, vec![(region, 1)], "{site}");
            }
            other => panic!("unexpected {other}"),
        }
    }
    // The stations are game content: no game content, no stations.
    let starter_only = ids(&boot_pack_list(true, false).expect("the boot list loads"));
    assert_eq!(starter_only.len(), 3);
    for (name, _) in STATION_SOURCES
        .iter()
        .chain(SITE_SOURCES.iter())
        .chain(WIDE_SITE_SOURCES.iter())
    {
        assert!(!starter_only.iter().any(|p| p == name));
    }
    assert!(!starter_only.iter().any(|p| p == LANE_PACK), "nor the lane");
    assert!(!starter_only.iter().any(|p| p == "tacsim.relay.luna_ceres"));
    for name in [
        "tacsim.passengers.stickney",
        "tacsim.passengers.ceres",
        "tacsim.crew.ceres",
        "tacsim.quests.first_steps",
        "tacsim.quests.leila_followup",
        "tacsim.quests.port_connections",
        "tacsim.quests.safe_passage",
        "tacsim.quests.survey_work",
        "tacsim.quests.guided_onboarding",
    ] {
        assert!(!starter_only.iter().any(|p| p == name), "{name}");
    }
    // On the production roster the shelf lists all ten, latched, and (doc 20 cut SM.2)
    // the twelve site packs at 1.
    let mut tw = booted();
    let events = tw.run(GOD, "@atlas/pack list");
    let out = said(&tw, &events, GOD);
    for (name, _) in STATION_SOURCES {
        assert!(
            out.contains(&format!(" {name}@{} (", station_version(name))),
            "{name}:\n{out}"
        );
    }
    for (name, _) in SITE_SOURCES.iter().chain(WIDE_SITE_SOURCES.iter()) {
        assert!(out.contains(&format!(" {name}@1 (")), "{name}:\n{out}");
    }
    assert!(out.contains(" tacsim.passengers.stickney@3 ("), "{out}");
    assert!(out.contains(" tacsim.passengers.ceres@2 ("), "{out}");
    assert!(out.contains(" tacsim.quests.first_steps@3 ("), "{out}");
    assert!(out.contains(" tacsim.quests.leila_followup@3 ("), "{out}");
    assert!(out.contains(" tacsim.quests.port_connections@1 ("), "{out}");
    assert!(out.contains(" tacsim.quests.safe_passage@2 ("), "{out}");
    assert!(out.contains(" tacsim.quests.survey_work@3 ("), "{out}");
    assert!(
        out.contains(" tacsim.quests.guided_onboarding@5 ("),
        "{out}"
    );
    // Doc 18 cut IC2: and the lane after them (at version 3 since cut IC8).
    assert!(
        out.contains(&format!(" {LANE_PACK}@{LANE_VERSION} (")),
        "{LANE_PACK}:\n{out}"
    );
}

// ---------------------------------------------------------------------------
// 3. Validate clean
// ---------------------------------------------------------------------------

#[test]
fn ic1_the_station_packs_validate_clean() {
    let tw = booted();
    for (pack, findings) in station_findings(&tw) {
        assert_eq!(
            blocking(&findings),
            0,
            "{pack} blocks: {:#?}\nwarnings: {:#?}",
            findings
                .iter()
                .filter(|f| f.blocks())
                .map(mush_atlas::Finding::line)
                .collect::<Vec<_>>(),
            findings
                .iter()
                .filter(|f| f.severity == mush_atlas::Severity::Warning)
                .map(mush_atlas::Finding::line)
                .collect::<Vec<_>>()
        );
        // As the starter's model test pins (`mush-atlas/tests/validate.rs`): no
        // warning either. A banned theme word only warns, and both stations ship
        // a `banned` list beside the 2350 base, so this is their only gate. The
        // `secrets.staff_only` lines are info and pass.
        let warnings: Vec<_> = findings
            .iter()
            .filter(|f| f.severity == mush_atlas::Severity::Warning)
            .map(mush_atlas::Finding::line)
            .collect();
        assert!(warnings.is_empty(), "{pack} warns: {warnings:#?}");
    }
}

// ---------------------------------------------------------------------------
// 4. The adjacency check over 18a §0.4's boxes
// ---------------------------------------------------------------------------

#[test]
fn ic1_every_door_shares_an_edge_and_every_exitless_seam_is_walled() {
    let expected: [(&str, &[&str]); 5] = [
        (
            CERES_PACK,
            &[
                "feature.wall_c01_c08",
                "feature.wall_c01_c10",
                "feature.wall_c02_c10",
                "feature.wall_c05_c06",
                "feature.wall_c06_c09",
                "feature.wall_c08_c10",
            ],
        ),
        (
            STICKNEY_PACK,
            &[
                "feature.wall_p01_p10",
                "feature.wall_p02_p10",
                "feature.wall_p03_p05",
                "feature.wall_p05_p08",
                "feature.wall_p08_p11",
                "feature.wall_p09_p12",
                "feature.wall_p11_p12",
            ],
        ),
        // Doc 19 cut A.8: the moon stations' walls.
        (AITKEN_PACK, &["feature.wall_l01_l12"]),
        (
            VOLTAIRE_PACK,
            &[
                "feature.wall_d01_d04",
                "feature.wall_d01_d06",
                "feature.wall_d02_d04",
                "feature.wall_d03_d05",
                "feature.wall_d05_d08",
                "feature.wall_d08_d09",
                "feature.wall_d09_d10",
            ],
        ),
        (
            LIGEIA_PACK,
            &[
                "feature.wall_t01_t04",
                "feature.wall_t01_t05",
                "feature.wall_t05_t07",
                "feature.wall_t10_t06",
            ],
        ),
    ];
    for (pack, want_walls) in expected {
        let rooms = rooms_of(pack);
        let exits = exits_of(pack);
        let walls = walls_of(pack);
        // Every plain same-floor exit joins two footprints that share an edge.
        let mut joined: BTreeSet<(String, String)> = BTreeSet::new();
        for (entry, exit) in &exits {
            let (Some(a), Some(b)) = (rooms.get(&exit.from), rooms.get(&exit.to)) else {
                continue; // the Limbo door
            };
            joined.insert((exit.from.clone(), exit.to.clone()));
            joined.insert((exit.to.clone(), exit.from.clone()));
            if floor_of(a) != floor_of(b) {
                assert!(
                    exit.portal.at.is_some(),
                    "{entry}: a cross-deck exit gives portal.at"
                );
                continue;
            }
            assert!(
                exit.portal.at.is_none(),
                "{entry}: a same-floor exit gives no portal.at"
            );
            assert!(
                shared_threshold(&shape_of(a), &shape_of(b)).is_some(),
                "{entry}: {} and {} share no edge",
                exit.from,
                exit.to
            );
        }
        // Every pair of public rooms on one floor that share an edge and have no
        // exit carries a wall along exactly that seam — and every wall is such a seam.
        let public: Vec<(&String, &RoomDef)> = rooms
            .iter()
            .filter(|(_, d)| d.access == mush_atlas::Access::Public)
            .collect();
        let mut seams: Vec<(String, String, (PointCm, PointCm))> = Vec::new();
        for (i, (ka, a)) in public.iter().enumerate() {
            for (kb, b) in public.iter().skip(i + 1) {
                if floor_of(a) != floor_of(b) || joined.contains(&((*ka).clone(), (*kb).clone())) {
                    continue;
                }
                if let Some(seam) = shared_threshold(&shape_of(a), &shape_of(b)) {
                    seams.push(((*ka).clone(), (*kb).clone(), seam));
                }
            }
        }
        let mut matched: BTreeSet<String> = BTreeSet::new();
        for (a, b, seam) in &seams {
            let wall = walls.iter().find(|(_, f)| {
                let line = f.polyline.as_ref().expect("a wall is a polyline");
                line.len() == 2 && same_segment((cm(line[0]), cm(line[1])), *seam)
            });
            let Some((wall_id, _)) = wall else {
                panic!("{pack}: the seam {a}|{b} has no wall feature");
            };
            matched.insert(wall_id.clone());
        }
        let all: BTreeSet<String> = walls.keys().cloned().collect();
        assert_eq!(matched, all, "{pack}: every wall lies on an exitless seam");
        assert_eq!(
            all,
            want_walls
                .iter()
                .map(|w| (*w).to_string())
                .collect::<BTreeSet<_>>(),
            "{pack}: 18a's wall list"
        );
    }
    // The validator agrees: no `geometry.portal_gap` (the applier refuses the same).
    let tw = booted();
    for (pack, findings) in station_findings(&tw) {
        assert!(
            !findings.iter().any(|f| f.code == "geometry.portal_gap"),
            "{pack}: {findings:#?}"
        );
    }
}

// ---------------------------------------------------------------------------
// 5. Walled on the map
// ---------------------------------------------------------------------------

#[test]
fn ic1_the_seams_are_walled_on_the_map() {
    let tw = booted();
    let records = &atlas(&tw).records;
    // Doc 19 cut A.8: all five stations, each wall and each door on its own deck
    // (Aitken's one wall stands on the Drum Deck, floor 0; every other on floor 1).
    let mut walls_checked = 0;
    for (pack, structure) in [
        (CERES_PACK, "structure.freeport_hub"),
        (STICKNEY_PACK, "structure.yard_rim"),
        (AITKEN_PACK, "structure.aitken_drum"),
        (VOLTAIRE_PACK, "structure.moorings_block"),
        (LIGEIA_PACK, "structure.ligeia_spar"),
    ] {
        let on_structure = |surface: &SurfaceDef| -> i16 {
            match surface {
                SurfaceDef::Floor(s, index) if s == structure => *index,
                other => panic!("{pack}: {other:?} is not on {structure}"),
            }
        };
        let tiles_of = |index: i16| {
            let surface = SurfaceRef::Floor {
                structure: RecordKey::new(id(pack), id(structure)),
                index,
            };
            let tiles: Vec<_> = records
                .tiles
                .values()
                .filter(|t| t.surface == surface)
                .collect();
            assert!(!tiles.is_empty(), "{pack}: floor {index} rasterized");
            tiles
        };
        let class_at = |index: i16, p: PointCm| -> TerrainClass {
            for tile in tiles_of(index) {
                let bbox = tile.bbox.to_cm().expect("a bbox");
                if p.x < bbox.min.x || p.y < bbox.min.y || p.x >= bbox.max.x || p.y >= bbox.max.y {
                    continue;
                }
                let grid = Grid {
                    origin: bbox.min,
                    resolution_cm: tile.resolution_cm,
                    width: tile.cells.width(),
                    height: tile.cells.height(),
                };
                let (x, y) = grid.cell_of(p).expect("inside the tile");
                return tile.cells.get(x, y).expect("a cell").class;
            }
            panic!("{pack}: no floor {index} tile holds {p:?}");
        };
        // Every cell the rasterizer's own walk yields along a wall seam is Wall,
        // on the floor the wall is authored on.
        for (wall_id, wall) in walls_of(pack) {
            let index = on_structure(&wall.surface);
            let tiles = tiles_of(index);
            let line = wall.polyline.expect("a polyline");
            let ends = [cm(line[0]), cm(line[1])];
            let tile = tiles
                .iter()
                .find(|t| {
                    let b = t.bbox.to_cm().expect("a bbox");
                    ends.iter().all(|p| {
                        p.x >= b.min.x && p.y >= b.min.y && p.x <= b.max.x && p.y <= b.max.y
                    })
                })
                .unwrap_or_else(|| panic!("{wall_id}: no floor {index} tile holds the seam"));
            let bbox = tile.bbox.to_cm().expect("a bbox");
            let grid = Grid {
                origin: bbox.min,
                resolution_cm: tile.resolution_cm,
                width: tile.cells.width(),
                height: tile.cells.height(),
            };
            let cells = grid.cells_along(&ends);
            assert!(!cells.is_empty(), "{wall_id}");
            for (x, y) in cells {
                assert_eq!(
                    tile.cells.get(x, y).map(|c| c.class),
                    Some(TerrainClass::Wall),
                    "{pack}: {wall_id} cell ({x}, {y}) on floor {index} is not walled on +map"
                );
            }
            walls_checked += 1;
        }
        // At a same-floor door's threshold midpoint, neither cell straddling the
        // seam is Wall (seams lie on whole metres, so the midpoint is on a cell
        // boundary: never "the cell at the midpoint") — on whichever floor the
        // door joins its two rooms.
        let rooms = rooms_of(pack);
        for (entry, exit) in exits_of(pack) {
            let (Some(a), Some(b)) = (rooms.get(&exit.from), rooms.get(&exit.to)) else {
                continue;
            };
            let index = on_structure(&a.surface);
            if index != on_structure(&b.surface) {
                continue;
            }
            let (s, e) = shared_threshold(&shape_of(a), &shape_of(b)).expect("a threshold");
            let m = PointCm {
                x: (s.x + e.x) / 2,
                y: (s.y + e.y) / 2,
            };
            let half = 50;
            let (p, q) = if s.x == e.x {
                (
                    PointCm {
                        x: m.x - half,
                        y: m.y,
                    },
                    PointCm {
                        x: m.x + half,
                        y: m.y,
                    },
                )
            } else {
                (
                    PointCm {
                        x: m.x,
                        y: m.y - half,
                    },
                    PointCm {
                        x: m.x,
                        y: m.y + half,
                    },
                )
            };
            for side in [p, q] {
                assert_ne!(
                    class_at(index, side),
                    TerrainClass::Wall,
                    "{pack}: {entry}'s threshold on floor {index} is walled at {side:?}"
                );
            }
        }
    }
    // 18a's thirteen corridor walls and doc 19 cut A.8's twelve.
    assert_eq!(walls_checked, 6 + 7 + 1 + 7 + 4);
}

/// Whether `p` lies on an edge of `shape` (a disc's boundary is outside
/// [`Shape::contains`] already).
fn on_edge(shape: &Shape, p: PointCm) -> bool {
    match shape {
        Shape::Polygon(poly) => poly.edges().any(|(a, b)| {
            let cross = i128::from(b.x - a.x) * i128::from(p.y - a.y)
                - i128::from(b.y - a.y) * i128::from(p.x - a.x);
            cross == 0
                && p.x >= a.x.min(b.x)
                && p.x <= a.x.max(b.x)
                && p.y >= a.y.min(b.y)
                && p.y <= a.y.max(b.y)
        }),
        Shape::Disc(_) => false,
    }
}

/// **Doc 19 cut A.8 (review)**: the validator skips geometry for an exit that
/// gives `portal.at` and the applier takes the point as given (design §4.1), so
/// the packs must place it right: every cross-deck exit's point lies strictly
/// inside both rooms' footprints, and outside (not on the edge of) every
/// restricted room on the decks it spans other than its own two ends.
#[test]
fn ic1_every_cross_deck_portal_stands_inside_both_rooms_and_clear_of_restricted_ones() {
    let mut checked = 0;
    for pack in NEIGHBORHOODS {
        let rooms = rooms_of(pack);
        for (entry, exit) in exits_of(pack) {
            let (Some(a), Some(b)) = (rooms.get(&exit.from), rooms.get(&exit.to)) else {
                continue; // the Limbo door
            };
            let (fa, fb) = (floor_of(a), floor_of(b));
            if fa == fb {
                continue;
            }
            let ends: Vec<mush_atlas::Point3> = match exit.portal.at.clone() {
                Some(PortalAt::Point(p)) => vec![p],
                Some(PortalAt::Segment(p, q)) => vec![p, q],
                None => panic!("{pack}: {entry}: a cross-deck exit gives portal.at"),
            };
            let (lo, hi) = (fa.min(fb), fa.max(fb));
            for end in ends {
                let p = cm(mush_atlas::Point2(end.0, end.1));
                for (room, def) in [(&exit.from, a), (&exit.to, b)] {
                    let shape = shape_of(def);
                    assert!(
                        shape.contains(p) && !on_edge(&shape, p),
                        "{pack}: {entry}'s portal {p:?} is not strictly inside {room}"
                    );
                }
                for (room, def) in &rooms {
                    if room == &exit.from
                        || room == &exit.to
                        || def.access != mush_atlas::Access::Restricted
                        || !(lo..=hi).contains(&floor_of(def))
                    {
                        continue;
                    }
                    let shape = shape_of(def);
                    assert!(
                        !shape.contains(p) && !on_edge(&shape, p),
                        "{pack}: {entry}'s portal {p:?} stands in the restricted {room}"
                    );
                }
            }
            checked += 1;
        }
    }
    // Ceres's two, Stickney's one; Aitken's two, Voltaire's one, Ligeia's one.
    assert_eq!(checked, 2 + 1 + 2 + 1 + 1);
}

// ---------------------------------------------------------------------------
// 6. Stickney and its dock marker
// ---------------------------------------------------------------------------

#[test]
fn ic1_stickney_validates_only_because_of_its_dock_marker() {
    let tw = booted();
    let stickney = station_packs()
        .expect("the station packs")
        .into_iter()
        .find(|p| p.manifest().id().as_str() == STICKNEY_PACK)
        .expect("Stickney");
    let cx = ValidateContext::for_pack(tw.world(), atlas(&tw), content(&tw), &stickney);
    let findings = validate(&stickney, &cx);
    assert_eq!(blocking(&findings), 0, "{findings:#?}");

    // The same pack with P01's markers removed, re-signed.
    let mut doc = pack_json(STICKNEY_PACK);
    let markers = doc["entries"]["room.p01_berth_gallery"]["def"]
        .as_object_mut()
        .expect("P01's def")
        .remove("markers");
    assert_eq!(markers, Some(serde_json::json!(["port.dock"])));
    doc["manifest"]["digest"] = Value::String(UNSIGNED.to_string());
    let unmarked =
        mush_content::load_pack(&sign(&serde_json::to_string_pretty(&doc).expect("json")))
            .expect("the edited pack verifies");
    let cx = ValidateContext::for_pack(tw.world(), atlas(&tw), content(&tw), &unmarked);
    let findings = validate(&unmarked, &cx);
    let unreachable: BTreeSet<String> = findings
        .iter()
        .filter(|f| f.code == "topology.unreachable")
        .filter_map(|f| f.entry.clone())
        .collect();
    let public: BTreeSet<String> = rooms_of(STICKNEY_PACK)
        .into_iter()
        .filter(|(_, d)| d.access == mush_atlas::Access::Public)
        .map(|(k, _)| k)
        .collect();
    assert_eq!(public.len(), 11);
    assert_eq!(unreachable, public, "{findings:#?}");
}

// ---------------------------------------------------------------------------
// 7. A fresh world
// ---------------------------------------------------------------------------

/// The 18a tables' NPCs (the thirteen) and principals (the nine), by entry.
const CAST: [&str; 34] = [
    "npc.oduya",
    "npc.halvorsen",
    "npc.qureshi",
    "npc.sondergaard",
    "npc.akintola",
    "npc.mbatha",
    "npc.petrossian",
    "npc.ilunga_brandt",
    "npc.achterberg",
    "npc.castillo_haugen",
    "npc.adeyinka_rusk",
    "npc.okonkwo",
    "npc.abubakar_lange",
    // Doc 19 cut A.8: the moon stations' cast.
    "npc.albrecht_sato",
    "npc.batista_okeke",
    "npc.devereux_anand",
    "npc.ferro_wainwright",
    "npc.holt_iversen",
    "npc.kowalczyk_amadi",
    "npc.mwangi_eriksen",
    "npc.okafor_thistlewood",
    "npc.rasmussen_oto",
    "npc.abiodun_fleck",
    "npc.kettunen_ade",
    "npc.rautio_grant",
    "npc.strand_villanueva",
    "npc.szabo_mensah",
    "npc.tsai_barros",
    "npc.abara_vos",
    "npc.adichie_brun",
    "npc.marangoni_teague",
    "npc.oyelowo_krauss",
    "npc.quayle_ibekwe",
    "npc.tupou_lindahl",
];
const PRINCIPALS: [&str; 18] = [
    "npc.wen",
    "npc.varga",
    "npc.ndiaye",
    "npc.osei_ferrante",
    "npc.holm",
    "npc.kalu",
    "npc.castellanos",
    "npc.tanaka",
    "npc.bask",
    // Doc 19 cut A.8: the moon stations' principals.
    "npc.ferreira_lund",
    "npc.kwarteng_fairweather",
    "npc.moravec_ansah",
    "npc.rourke_haddad",
    "npc.bergstrom_nwachukwu",
    "npc.delgado_mertens",
    "npc.okwuosa_brandao",
    "npc.asante_pryce",
    "npc.varela_nwosu",
];

fn npc_pack(entry: &str) -> &'static str {
    STATION_SOURCES
        .iter()
        .map(|(pack, _)| *pack)
        .find(|pack| entries_of(pack, "npc").contains_key(entry))
        .unwrap_or_else(|| panic!("{entry} is an NPC of no station pack"))
}

fn profile(tw: &TestWorld, npc: ObjId) -> mush_npc::AgentProfile {
    let value = tw
        .world()
        .get(npc)
        .and_then(|o| o.attrs.get(mush_npc::PROFILE_ATTR))
        .and_then(|a| match &a.value {
            mush_core::attr::AttrValue::Json(v) => Some(v.clone()),
            mush_core::attr::AttrValue::Text(_) => None,
        })
        .expect("a profile");
    serde_json::from_value(value).expect("the profile decodes")
}

fn station_rooms(tw: &TestWorld) -> BTreeMap<ObjId, &'static str> {
    atlas(tw)
        .records
        .roomgeo
        .values()
        .filter_map(|g| {
            STATION_SOURCES
                .iter()
                .find(|(pack, _)| *pack == g.neighborhood.pack.as_str())
                .map(|(pack, _)| (g.room, *pack))
        })
        .collect()
}

#[test]
fn ic1_a_fresh_world_boots_the_stations() {
    let mut tw = booted();
    for (name, _) in STATION_SOURCES {
        let latch = content(&tw)
            .latches
            .applied(&id(name))
            .unwrap_or_else(|| panic!("{name} is latched"));
        assert_eq!(latch.version(), station_version(name), "{name}");
        assert_eq!(latch.anomaly(), None, "{name}");
    }
    let rooms = station_rooms(&tw);
    assert_eq!(
        rooms.values().filter(|p| **p == CERES_PACK).count(),
        CERES_ROOMS
    );
    assert_eq!(
        rooms.values().filter(|p| **p == STICKNEY_PACK).count(),
        STICKNEY_ROOMS
    );
    // Doc 19 cut A.8: the moon stations.
    assert_eq!(
        rooms.values().filter(|p| **p == AITKEN_PACK).count(),
        AITKEN_ROOMS
    );
    assert_eq!(
        rooms.values().filter(|p| **p == VOLTAIRE_PACK).count(),
        VOLTAIRE_ROOMS
    );
    assert_eq!(
        rooms.values().filter(|p| **p == LIGEIA_PACK).count(),
        LIGEIA_ROOMS
    );
    // Doc 50 cut OP.1: the Isidis Concession.
    assert_eq!(
        rooms.values().filter(|p| **p == ISIDIS_PACK).count(),
        ISIDIS_ROOMS
    );
    // `port.dock` on the six galleries and the six site pads (doc 20 cut SM.2), and no
    // other room (doc 19 cut A.8: L01, D01 and T01 joined C01 and P01).
    let c01 = obj(&tw, CERES_PACK, "room.c01_berth_gallery");
    let p01 = obj(&tw, STICKNEY_PACK, "room.p01_berth_gallery");
    let l01 = obj(&tw, AITKEN_PACK, "room.l01_berth_gallery");
    let d01 = obj(&tw, VOLTAIRE_PACK, "room.d01_berth_gallery");
    let t01 = obj(&tw, LIGEIA_PACK, "room.t01_berth_gallery");
    let i01 = obj(&tw, ISIDIS_PACK, "room.i01_landing_field");
    let docks: BTreeSet<ObjId> = tw
        .world()
        .iter()
        .filter(|o| o.kind == ObjKind::Room && tw.world().has_marker(o.id, "port.dock"))
        .map(|o| o.id)
        .collect();
    let mut want_docks = BTreeSet::from([c01, p01, l01, d01, t01, i01]);
    for (name, _) in SITE_SOURCES
        .iter()
        .chain(WIDE_SITE_SOURCES.iter())
        .skip(1)
        .step_by(2)
    {
        want_docks.insert(obj(&tw, name, "room.pad"));
    }
    assert_eq!(docks, want_docks);
    // C01's one-line description is 18a's *Short.* line, on `short_desc`.
    assert_eq!(
        tw.world()
            .get(c01)
            .and_then(|o| o.attrs.get("short_desc"))
            .and_then(|a| a.as_text()),
        Some(
            "A long armourglass gallery over the visiting berths, pressure doors to the lobby at its back."
        )
    );
    // Hydration off; twelve ambience lines each.
    for pack in NEIGHBORHOODS {
        let nb = atlas(&tw)
            .records
            .neighborhoods
            .get(&RecordKey::new(id(pack), id("neighborhood")))
            .expect("the neighborhood record");
        assert!(!nb.hydration.enabled, "{pack}");
        assert_eq!(nb.ambience.len(), 12, "{pack}");
    }
    // 22 NPCs in the corridor's 25 rooms and the moons' own (doc 19 cut A.8): the cast
    // enabled, fronting real providers, with fallbacks; the principals disabled.
    let npcs: Vec<ObjId> = tw
        .world()
        .iter()
        .filter(|o| o.kind == ObjKind::Npc && o.location.is_some_and(|l| rooms.contains_key(&l)))
        .map(|o| o.id)
        .collect();
    // Doc 19 cut A.8: the moon stations' 30 (cast and principals) joined the 22; doc 32 cut
    // CF.6 added the Slack Line's third crew member, the combat-duty escort.
    assert_eq!(
        npcs.len(),
        60,
        "the station cast (doc 50 cut OP.1: Isidis's two), two independent travelers, three permanent crew, and Maren Halvorsen (guided onboarding)"
    );
    let leila = obj(&tw, "tacsim.passengers.stickney", "npc.leila_mensah_kovacs");
    assert_eq!(
        location(&tw, leila),
        Some(obj(&tw, STICKNEY_PACK, "room.p10_shift_board"))
    );
    assert!(
        profile(&tw, leila)
            .interfaces
            .iter()
            .any(|id| id == "passenger")
    );
    let nadia = obj(&tw, "tacsim.passengers.ceres", "npc.nadia_okafor_sato");
    assert_eq!(
        location(&tw, nadia),
        Some(obj(&tw, CERES_PACK, "room.c10_slack_line"))
    );
    assert!(
        profile(&tw, nadia)
            .interfaces
            .iter()
            .any(|id| id == "passenger")
    );
    let providers = [
        "atlas",
        "travel",
        "help",
        "market",
        "coop",
        "npc.lore",
        "npc.relationship",
        "quest",
    ];
    for entry in CAST {
        let p = profile(&tw, obj(&tw, npc_pack(entry), entry));
        assert!(p.enabled, "{entry}");
        assert!(!p.fallback_lines.is_empty(), "{entry}");
        assert!(
            p.interfaces.iter().all(|i| providers.contains(&i.as_str())),
            "{entry}: {:?}",
            p.interfaces
        );
    }
    for entry in PRINCIPALS {
        let p = profile(&tw, obj(&tw, npc_pack(entry), entry));
        assert!(!p.enabled, "{entry}");
        assert!(p.interfaces.is_empty(), "{entry}");
    }
    // Three secrets, six storefront items.
    let secrets = atlas(&tw)
        .records
        .secrets
        .keys()
        .filter(|k| NEIGHBORHOODS.contains(&k.pack.as_str()))
        .count();
    assert_eq!(secrets, 6, "three of the corridor and the moons' 3");
    let c15 = obj(&tw, CERES_PACK, "room.c15_maintenance");
    let p15 = obj(&tw, STICKNEY_PACK, "room.p15_maintenance");
    let items = tw
        .world()
        .iter()
        .filter(|o| {
            o.kind == ObjKind::Thing && (o.location == Some(c15) || o.location == Some(p15))
        })
        .count();
    // Six storefront items, and since doc 18 cut IC8 each port's stock clerk (a DARK
    // Thing in the staff spine).
    // R1 also installs the Ceres relay node in the maintenance spine.
    assert_eq!(items, 9);
    // A non-staff player in Limbo types `c` and stands in Port Watch Arrivals.
    let pilot = tw.spawn_player("Pilot");
    let events = tw.run(pilot, "c");
    assert_eq!(
        location(&tw, pilot),
        Some(obj(&tw, CERES_PACK, "room.c03_arrivals")),
        "{}",
        said(&tw, &events, pilot)
    );
}

// ---------------------------------------------------------------------------
// 8. A kept world
// ---------------------------------------------------------------------------

#[test]
fn ic1_a_kept_world_takes_the_stations_at_its_next_boot() {
    // First boot: the old list, the starter's three and the proving ground's two.
    let mut old = mush_atlas::starter::packs().expect("the starter packs");
    old.extend(boot_packs().expect("the game packs"));
    let mut tw = TestWorld::with_modules(support::roster_booting(config(), old));
    let walker = tw.spawn_player("Walker");
    let _ = tw.run(walker, "o");
    let ooc = location(&tw, walker).expect("somewhere");
    assert_ne!(ooc, LIMBO, "`o` walked into the OOC area");
    let before = latches(&tw);
    assert_eq!(before.len(), 5, "{:?}", before.keys().collect::<Vec<_>>());
    let mut store = fold_module_ops(tw.take_module_ops());

    // Second boot: a new binary over the kept store.
    let mut tw = tw
        .reboot_into(production_roster_with_starter(config()), store.clone())
        .expect("a kept world boots the new list without refusal");
    let after = latches(&tw);
    for (pack, latch) in &before {
        assert_eq!(
            after.get(pack),
            Some(latch),
            "{pack} was re-applied or changed"
        );
    }
    for (name, _) in STATION_SOURCES {
        assert_eq!(
            after.get(name).map(|l| l.0),
            Some(station_version(name)),
            "{name}"
        );
    }
    // Doc 18 cut IC2: the lane too (was nine latches), at version 3 since cut IC8.
    assert_eq!(
        after.get(LANE_PACK).map(|l| l.0),
        Some(LANE_VERSION),
        "{LANE_PACK}"
    );
    for (name, _) in SITE_SOURCES.iter().chain(WIDE_SITE_SOURCES.iter()) {
        assert_eq!(after.get(*name).map(|l| l.0), Some(1), "{name}");
    }
    assert_eq!(
        after.len(),
        54,
        "five, twelve stations, six station cast packs (doc 50 cut OP.1 added Isidis's three), the twelve site packs (doc 20 cut SM.2), two wide site packs (doc 32 cut S.1), the lane, seven R10 relay/geography packs, two passenger packs, the crew pack and the optional & guided quests"
    );
    // Doc 20 cut SM.12a: the relay seed ships at 3 (v2 re-signed for lane v14).
    // Doc 20 cut SM.12b: relay v4 requires lane v15.
    // Qureshi's trust service: relay v6 requires Ceres v4.
    assert_eq!(after.get("tacsim.relay.luna_ceres").map(|l| l.0), Some(48));
    assert_eq!(
        after.get("tacsim.passengers.stickney").map(|l| l.0),
        Some(3)
    );
    // Doc 32 cut CF.6: the crew pack's version 2 adds the combat-duty escort offer. Version 3
    // tells its people that a hire is paid a wage (B-462).
    assert_eq!(after.get("tacsim.crew.ceres").map(|l| l.0), Some(3));
    // B-570 moved every one of them that needs Stickney one version on.
    for (name, version) in [
        ("tacsim.passengers.ceres", 2),
        ("tacsim.quests.port_connections", 1),
        ("tacsim.quests.safe_passage", 2),
    ] {
        assert_eq!(after.get(name).map(|l| l.0), Some(version), "{name}");
    }
    // The 2026-11-24 playtest's "To <verb> it, type:" wording had moved these three to 2.
    for name in [
        "tacsim.quests.first_steps",
        "tacsim.quests.leila_followup",
        "tacsim.quests.survey_work",
    ] {
        assert_eq!(after.get(name).map(|l| l.0), Some(3), "{name}");
    }
    assert_eq!(
        location(&tw, walker),
        Some(ooc),
        "the walker stands where they stood"
    );
    let fresh = tw.spawn_player("Fresh");
    let events = tw.run(fresh, "c");
    assert_eq!(
        location(&tw, fresh),
        Some(obj(&tw, CERES_PACK, "room.c03_arrivals")),
        "{}",
        said(&tw, &events, fresh)
    );

    // Third boot: the store is every batch drained since the first boot.
    fold_module_ops_into(&mut store, tw.take_module_ops());
    let objects = live_objects(&tw);
    let next = tw.world().iter().map(|o| o.id.0).max();
    let latched = latches(&tw);
    let tw = tw
        .reboot_into(production_roster_with_starter(config()), store)
        .expect("the third boot boots");
    assert_eq!(live_objects(&tw), objects, "a third boot creates no object");
    assert_eq!(tw.world().iter().map(|o| o.id.0).max(), next);
    assert_eq!(latches(&tw), latched, "a third boot changes no latch");
}

// ---------------------------------------------------------------------------
// 9. Every public room is walkable
// ---------------------------------------------------------------------------

#[test]
fn ic1_every_public_room_is_walkable_by_its_authored_aliases() {
    let mut tw = booted();
    let walker = tw.spawn_player("Walker");
    let mut locked = Vec::new();
    for pack in NEIGHBORHOODS {
        for (entry, exit) in exits_of(pack) {
            let from = obj(&tw, pack, &exit.from);
            let to = obj(&tw, pack, &exit.to);
            let there = first_alias(&exit.names[0]);
            // The Limbo door is one way since the 2026-11-24 playtest: `+ooc` is the way out.
            let back = exit.names.get(1).map(|name| first_alias(name));
            if exit.lock.is_some() {
                locked.push(entry.clone());
                tw.world_mut().move_to(walker, from).expect("placed");
                let events = tw.run(walker, there);
                assert_eq!(
                    location(&tw, walker),
                    Some(from),
                    "{entry}: a player passed a staff lock: {}",
                    said(&tw, &events, walker)
                );
                tw.world_mut().move_to(GOD, from).expect("placed");
                let events = tw.run(GOD, there);
                assert_eq!(
                    location(&tw, GOD),
                    Some(to),
                    "{entry}: {}",
                    said(&tw, &events, GOD)
                );
                let events = tw.run(GOD, back.expect("a locked exit is a pair"));
                assert_eq!(
                    location(&tw, GOD),
                    Some(from),
                    "{entry}: {}",
                    said(&tw, &events, GOD)
                );
                continue;
            }
            // The Limbo leg by a fresh player, whom no earlier leg has stamped.
            let who = if from == LIMBO {
                tw.spawn_player("Newcomer")
            } else {
                tw.world_mut().move_to(walker, from).expect("placed");
                walker
            };
            let events = tw.run(who, there);
            assert_eq!(
                location(&tw, who),
                Some(to),
                "{entry}: `{there}` from {}: {}",
                exit.from,
                said(&tw, &events, who)
            );
            let Some(back) = back else {
                assert_eq!(
                    entry, "exit.limbo_arrivals",
                    "only the Limbo door is one way"
                );
                continue;
            };
            let events = tw.run(who, back);
            assert_eq!(
                location(&tw, who),
                Some(from),
                "{entry}: `{back}` back from {}: {}",
                exit.to,
                said(&tw, &events, who)
            );
        }
    }
    locked.sort();
    assert_eq!(
        locked,
        [
            "exit.c05_c16",
            "exit.c14_c15",
            "exit.d07_d15",
            "exit.i04_i05",
            "exit.l08_l15",
            "exit.p07_p15",
            "exit.t11_t15"
        ]
    );
}

// ---------------------------------------------------------------------------
// 10–11. The IC door and `+ic`
// ---------------------------------------------------------------------------

#[test]
fn ic1_the_ic_door_refuses_a_pilot_who_left_at_stickney() {
    let mut tw = booted();
    let p01 = obj(&tw, STICKNEY_PACK, "room.p01_berth_gallery");
    let p04 = obj(&tw, STICKNEY_PACK, "room.p04_concourse");
    let pilot = tw.spawn_player("Pilot");
    tw.world_mut().move_to(pilot, p04).expect("placed");
    // Limbo's global `o`, typed at Stickney, is no way out of the port any more.
    let events = tw.run(pilot, "o");
    assert!(said(&tw, &events, pilot).contains(ic_return::LIMBO_WAY));
    assert_eq!(location(&tw, pilot), Some(p04));
    // `+ooc` is: stamped Stickney, the concourse remembered.
    let events = tw.run(pilot, "+ooc");
    let out = said(&tw, &events, pilot);
    assert!(out.contains(&ic_return::ooc_line(&PORTS[1])), "{out}");
    assert_eq!(location(&tw, pilot), Some(LIMBO));
    assert_eq!(ic_return::last_port(tw.world(), pilot), Some(&PORTS[1]));
    assert!(
        tw.world()
            .has_marker(pilot, "tacsim.ooc_room.room.p04_concourse")
    );
    // The door refuses with doc 18 §4.5's line.
    let events = tw.run(pilot, "c");
    let out = said(&tw, &events, pilot);
    assert!(
        out.contains("You left the corridor at Stickney Yards; +ic returns you there."),
        "{out}"
    );
    assert_eq!(location(&tw, pilot), Some(LIMBO));
    // `+ic` puts the pilot back in the concourse they left, and forgets it.
    let events = tw.run(pilot, "+ic");
    let out = said(&tw, &events, pilot);
    assert!(
        out.contains("You return to the corridor at Stickney Yards."),
        "{out}"
    );
    assert_eq!(location(&tw, pilot), Some(p04));
    assert!(
        !tw.world()
            .has_marker(pilot, "tacsim.ooc_room.room.p04_concourse")
    );
    // Limbo's global `c`, typed at Stickney (which has no local `c`), is refused too.
    let events = tw.run(pilot, "c");
    assert!(said(&tw, &events, pilot).contains(ic_return::LIMBO_WAY));
    assert_eq!(location(&tw, pilot), Some(p04));
    let events = tw.run(pilot, "+ic");
    assert!(said(&tw, &events, pilot).contains("You are already in the corridor."));
    assert_eq!(location(&tw, pilot), Some(p04));
    // `home` from Stickney stamps too: the skip the rule exists to close. With no
    // room remembered, `+ic` lands in the berth gallery.
    let second = tw.spawn_player("Second");
    tw.world_mut().move_to(second, p04).expect("placed");
    let _ = tw.run(second, "home");
    assert_eq!(location(&tw, second), Some(LIMBO));
    assert_eq!(ic_return::last_port(tw.world(), second), Some(&PORTS[1]));
    assert!(tw.world().has_marker(second, "tacsim.last_port.stickney"));
    assert!(!tw.world().has_marker(second, "tacsim.last_port.ceres"));
    let _ = tw.run(second, "+ic");
    assert_eq!(location(&tw, second), Some(p01));
}

#[test]
fn ic1_ic_and_the_door_for_a_ceres_pilot_and_a_new_one() {
    let mut tw = booted();
    let c03 = obj(&tw, CERES_PACK, "room.c03_arrivals");
    let pilot = tw.spawn_player("Pilot");
    assert_eq!(ic_return::last_port(tw.world(), pilot), None);
    let _ = tw.run(pilot, "c");
    assert_eq!(location(&tw, pilot), Some(c03));
    let _ = tw.run(pilot, "+ooc");
    assert_eq!(location(&tw, pilot), Some(LIMBO));
    assert_eq!(ic_return::last_port(tw.world(), pilot), Some(&PORTS[0]));
    let _ = tw.run(pilot, "c");
    assert_eq!(
        location(&tw, pilot),
        Some(c03),
        "a Ceres stamp passes the door"
    );
    let _ = tw.run(pilot, "+ooc");
    let events = tw.run(pilot, "+ic");
    assert!(said(&tw, &events, pilot).contains("You return to the corridor at Ceres Freeport."));
    assert_eq!(location(&tw, pilot), Some(c03));
    // A character with no stamp goes to Ceres, where the Limbo door goes.
    let fresh = tw.spawn_player("Fresh");
    let _ = tw.run(fresh, "+ic");
    assert_eq!(location(&tw, fresh), Some(c03));
}

/// **`+ooc` and `+ic` round-trip to the exact room** (the 2026-11-24 playtest): out of
/// the Ceres concourse and back into the concourse, not the arrivals hall; and the
/// room is forgotten by any other way out.
#[test]
fn ooc_and_ic_round_trip_to_the_exact_room() {
    let mut tw = booted();
    let c03 = obj(&tw, CERES_PACK, "room.c03_arrivals");
    let c04 = obj(&tw, CERES_PACK, "room.c04_concourse");
    let pilot = tw.spawn_player("Pilot");
    let watcher = tw.spawn_player("Watcher");
    tw.world_mut().move_to(pilot, c04).expect("placed");
    tw.world_mut().move_to(watcher, c04).expect("placed");
    let events = tw.run(pilot, "+ooc");
    assert!(said(&tw, &events, pilot).contains(&ic_return::ooc_line(&PORTS[0])));
    assert!(said(&tw, &events, watcher).contains("Pilot leaves."));
    assert_eq!(location(&tw, pilot), Some(LIMBO));
    assert_eq!(ic_return::last_port(tw.world(), pilot), Some(&PORTS[0]));
    // `+ooc` again, from Limbo: already out, nothing moves.
    let events = tw.run(pilot, "+ooc");
    assert_eq!(
        told(&tw, &events, pilot),
        vec![ic_return::ALREADY_OUT.to_owned()]
    );
    let events = tw.run(pilot, "+ic");
    assert!(said(&tw, &events, pilot).contains("You return to the corridor at Ceres Freeport."));
    assert!(said(&tw, &events, watcher).contains("Pilot has arrived."));
    assert_eq!(location(&tw, pilot), Some(c04), "the room they left");
    // With no room remembered (`home` forgot it), `+ic` lands at the arrivals hall.
    let _ = tw.run(pilot, "home");
    assert_eq!(location(&tw, pilot), Some(LIMBO));
    let _ = tw.run(pilot, "+ic");
    assert_eq!(location(&tw, pilot), Some(c03), "`home` forgot the room");
    // Out in the OOC area, `+ooc` is already out.
    let _ = tw.run(pilot, "+ooc");
    let _ = tw.run(pilot, "o");
    assert_ne!(location(&tw, pilot), Some(LIMBO));
    let events = tw.run(pilot, "+ooc");
    assert_eq!(
        told(&tw, &events, pilot),
        vec![ic_return::ALREADY_OUT.to_owned()]
    );
}

/// **A room closed to the character falls back to the arrivals** (the 2026-11-24
/// playtest): a player who stepped out of a staff-locked room comes back at the
/// arrivals hall with [`ic_return::fell_back_line`]; a wizard, whom the lock admits,
/// comes back to the room itself.
#[test]
fn ooc_a_room_closed_to_the_character_falls_back_to_the_arrivals() {
    let mut tw = booted();
    let c03 = obj(&tw, CERES_PACK, "room.c03_arrivals");
    let locked = obj(&tw, CERES_PACK, "room.c16_authority");
    let pilot = tw.spawn_player("Pilot");
    tw.world_mut().move_to(pilot, locked).expect("placed");
    let _ = tw.run(pilot, "+ooc");
    assert_eq!(location(&tw, pilot), Some(LIMBO));
    let events = tw.run(pilot, "+ic");
    assert!(
        said(&tw, &events, pilot).contains(&ic_return::fell_back_line(&PORTS[0])),
        "{}",
        said(&tw, &events, pilot)
    );
    assert_eq!(location(&tw, pilot), Some(c03));
    let staff = tw.spawn_player("Warden");
    tw.world_mut()
        .get_mut(staff)
        .expect("the staffer")
        .flags
        .insert(mush_core::Flags::WIZARD);
    tw.world_mut().move_to(staff, locked).expect("placed");
    let _ = tw.run(staff, "+ooc");
    let _ = tw.run(staff, "+ic");
    assert_eq!(location(&tw, staff), Some(locked));
}

/// **No IC exit leads into Limbo** (the 2026-11-24 playtest): Limbo's global exit words,
/// typed in every port's arrival room, leave nobody in Limbo or the OOC area, and `o` is
/// answered with [`ic_return::LIMBO_WAY`]; from Limbo itself they still work.
#[test]
fn ooc_limbos_global_exits_are_not_offered_from_a_port_room() {
    let mut tw = booted();
    let pilot = tw.spawn_player("Pilot");
    for port in &PORTS {
        let arrival = obj(&tw, port.area, port.arrival);
        for word in ["o", "s", "c", "ooc", "staff", "ceres"] {
            tw.world_mut().move_to(pilot, arrival).expect("placed");
            let events = tw.run(pilot, word);
            let here = location(&tw, pilot).expect("somewhere");
            assert!(
                ic_return::port_of_room(tw.world(), here).is_some(),
                "{}: `{word}` left the corridor: {}",
                port.id,
                said(&tw, &events, pilot)
            );
        }
        tw.world_mut().move_to(pilot, arrival).expect("placed");
        let events = tw.run(pilot, "o");
        assert!(
            said(&tw, &events, pilot).contains(ic_return::LIMBO_WAY),
            "{}",
            port.id
        );
        assert_eq!(location(&tw, pilot), Some(arrival));
    }
    tw.world_mut().move_to(pilot, LIMBO).expect("placed");
    let _ = tw.run(pilot, "o");
    assert_ne!(
        location(&tw, pilot),
        Some(LIMBO),
        "Limbo's own `o` still works"
    );
}

// ---------------------------------------------------------------------------
// 12. The principals never wake
// ---------------------------------------------------------------------------

/// Doc 44 cut MW.18 (Q-44-47): `[npc].wake_majors` is the switch a bring-up sets. The
/// shipped cast packs author their eighteen majors `"enabled": false`; a box that sets
/// the key applies the same packs with every one of them enabled, and the rest of the
/// cast as it was. `ic1_the_principals_never_wake` below is the same boot without it.
#[test]
fn mw18_wake_majors_applies_the_shipped_principals_enabled() {
    use tacsim::composition as comp;

    let game = tacsim::GameEconomyConfig::default();
    let (mut mods, inventory) = comp::domain_modules_with_economy(
        mush_economy::EconomyConfig::default(),
        mush_atlas::AtlasConfig::default(),
        &game,
    );
    let npc = match comp::npc_agent_adapter() {
        Some(grounding) => mush_npc::NpcModule::with_grounding(grounding),
        None => mush_npc::NpcModule::new(),
    };
    mods.push(Box::new(npc.with_wake_majors(true)));
    mods.push(comp::tacsim_module_wired(config(), true, inventory));
    mods.push(comp::content_module_with(true, true).expect("the content module composes"));
    let tw = TestWorld::with_modules(mods);

    for principal in PRINCIPALS {
        let p = profile(&tw, obj(&tw, npc_pack(principal), principal));
        assert!(p.enabled, "{principal} was applied parked");
        assert_eq!(p.tier, mush_npc::NpcTier::Major, "{principal}");
    }
    for entry in CAST {
        assert!(
            profile(&tw, obj(&tw, npc_pack(entry), entry)).enabled,
            "{entry}"
        );
    }
}

#[test]
fn ic1_the_principals_never_wake() {
    let mut tw = booted();
    // Finish the first public desk role reconciliation before anyone asks the
    // NPC for guidance; its dialogue tick runs before the port's coarse tick.
    tw.set_now(1_000);
    let _ = tw.fire_due(1_000_000);
    let c05 = obj(&tw, CERES_PACK, "room.c05_registry");
    let c16 = obj(&tw, CERES_PACK, "room.c16_authority");
    let kalu = obj(&tw, CERES_PACK, "npc.kalu");
    let wen = obj(&tw, CERES_PACK, "npc.wen");
    let oduya = obj(&tw, CERES_PACK, "npc.oduya");
    for principal in PRINCIPALS {
        assert!(
            !profile(&tw, obj(&tw, npc_pack(principal), principal)).enabled,
            "{principal}"
        );
    }
    tw.set_now(1_000);
    let pilot = tw.spawn_player("Pilot");
    tw.world_mut().move_to(pilot, c05).expect("placed");
    tw.world_mut().move_to(GOD, c16).expect("placed");
    let _ = tw.run(pilot, "say Matthias Kalu, a word about Thursdays?");
    let _ = tw.run(GOD, "say Tomasz Wen, a word?");
    let _ = tw.run(pilot, "say Ilse Oduya-Brandt, how do I enroll?");
    // Past every cooldown and coalescing window, driving each NPC turn the tick
    // defers exactly as the world task does: the off-loop runner on the LLM seam
    // (here the shipped default, `[llm].enabled = false`, no route, no provider),
    // then `ModuleAsyncDone` back through the module's completion. A disabled
    // service is an error to the turn, which degrades to one fallback line
    // (`mush-npc/src/turn.rs` `degrade`), so the enabled NPC's answer is observable.
    let llm = mush_llm::LlmService::builder()
        .global_enabled(false)
        .build();
    let rt = tokio::runtime::Builder::new_current_thread()
        .enable_all()
        .build()
        .expect("a runtime for the off-loop turn");
    let mut heard = Vec::new();
    let mut turns: Vec<ObjId> = Vec::new();
    for step in 1..=12 {
        let now = 1_000 + step * 30;
        tw.set_now(now);
        let mut out = mush_core::Outbox::new();
        let mut fx = mush_core::Effects::new();
        tw.engine_mut().fire_due(now * 1_000, &mut out, &mut fx);
        heard.extend(out.take());
        for effect in fx.drain() {
            let mush_core::Effect::ModuleAsync {
                module,
                actor,
                correlation,
                payload,
            } = effect
            else {
                continue;
            };
            if module.as_str() != "npc" {
                continue;
            }
            if actor == oduya {
                let snap: mush_npc::TurnSnapshot =
                    serde_json::from_str(&payload).expect("Oduya's real turn");
                snap.validate().expect("bounded service context");
                assert_eq!(snap.actor, Some(pilot));
                assert_eq!(snap.command_guidance.len(), 7);
                assert!(
                    snap.interfaces
                        .iter()
                        .any(|tool| tool.ability.name == "coop.statement")
                );
                let prompt = mush_npc::user_prompt(&snap);
                for command in [
                    "+coop/enroll",
                    "+coop/buyout",
                    "+license",
                    "+claim/stake",
                    "+survey",
                    "+standing",
                    "+quest/offer",
                ] {
                    assert!(prompt.contains(command), "missing command {command}");
                }
                assert!(snap.profile.persona.contains("form-proud"));
                assert!(
                    snap.profile
                        .goals
                        .iter()
                        .any(|goal| goal.contains("next step"))
                );
            }
            turns.push(actor);
            let outcome = rt.block_on(mush_npc::run_npc_turn_async(&llm, &payload));
            heard.extend(tw.apply(mush_core::WorldCommand::ModuleAsyncDone {
                module,
                actor,
                correlation,
                payload: outcome,
            }));
        }
    }
    let spoken_by = |name: &str| -> Vec<String> {
        heard
            .iter()
            .filter_map(|(_, ev)| match ev {
                OutputEvent::Narrative {
                    actor: Some(a),
                    text,
                    ..
                } if a.name == name => Some(text.to_plain_text()),
                _ => None,
            })
            .collect()
    };
    let host = tw
        .world()
        .module_state::<mush_npc::NpcHostState>()
        .expect("the NPC host");
    for (name, principal) in [("Matthias Kalu", kalu), ("Tomasz Wen", wen)] {
        let woke = host
            .runtime(principal)
            .is_some_and(|rt| !rt.mailbox.is_empty() || rt.in_flight || rt.last_turn_at.is_some());
        assert!(!woke, "{name} woke");
        assert!(!turns.contains(&principal), "{name} took a turn");
        let spoke = spoken_by(name);
        assert!(spoke.is_empty(), "{name} spoke: {spoke:?}");
    }
    // The enabled NPC took the stimulus, fired her turn, and with the LLM off
    // answered the room with one of her pack's fallback lines, verbatim.
    assert!(turns.contains(&oduya), "Oduya never fired a turn");
    let fallbacks: Vec<String> = entries_of(CERES_PACK, "npc")["npc.oduya"]["profile"]["fallback"]
        .as_array()
        .expect("Oduya's fallback lines")
        .iter()
        .filter_map(|l| l.as_str().map(str::to_owned))
        .collect();
    assert!(!fallbacks.is_empty(), "Oduya ships fallback lines");
    let said_by_oduya = spoken_by("Ilse Oduya-Brandt");
    assert!(
        said_by_oduya
            .iter()
            .any(|t| fallbacks.iter().any(|f| t.contains(f.as_str()))),
        "Oduya did not answer with a fallback line: {said_by_oduya:?}"
    );
}

// ---------------------------------------------------------------------------
// Doc 18 cut IC12: the five details, the old versions, and `+ic`'s refusals
// ---------------------------------------------------------------------------

/// The five 18a details cut IC12 ships, as `(pack, room entry, key, opening words)`.
const IC12_DETAILS: [(&str, &str, &str, &str); 5] = [
    (
        CERES_PACK,
        "room.c09_tycho",
        "hull registry board",
        "Registry marks, hull names, insured value, title holder.",
    ),
    (
        CERES_PACK,
        "room.c14_dockmaster",
        "sailing plan forms",
        "DEPART AT. LOAD: WHAT, FROM WHERE, WHEN.",
    ),
    (
        STICKNEY_PACK,
        "room.p05_harbourmaster",
        "sailing plan pad",
        "Departure at, destination, manifest sealed Y/N,",
    ),
    (
        STICKNEY_PACK,
        "room.p11_service",
        "yard time board",
        "Drydock-days by cradle.",
    ),
    (
        STICKNEY_PACK,
        "room.p11_service",
        "insurers mark",
        "TYCHO MUTUAL ASSURANCE & SALVAGE",
    ),
];

/// The one money figure a station detail may print: the Yard's list price for a
/// new Dray, a fiction figure with no live render (cut IC12 lead ruling L8, owner
/// item O3). Every live market figure is on a board or a listing, never painted.
const FICTION_FIGURE: &str = "120,000cr";

/// Whether `text` paints a money figure other than [`FICTION_FIGURE`]: a digit
/// directly followed by `cr`.
fn paints_a_price(text: &str) -> bool {
    let scrubbed = text.replace(FICTION_FIGURE, "");
    scrubbed
        .as_bytes()
        .windows(3)
        .any(|w| w[0].is_ascii_digit() && w[1] == b'c' && w[2] == b'r')
}

/// **The five details ship under plain keys** (doc 18 cut IC12 items 4.1–4.2; 18a
/// §1.3 C09/C14, §2.3 P05/P11; lead ruling L7: the 18a names with hyphens and the
/// apostrophe dropped). A fresh boot latches Ceres at 2 and Stickney at 4; a player
/// standing in each room reads each detail by its key; no detail in either pack
/// paints a market figure or names an engine word; and no detail in either pack
/// names a verb (Ceres since IC12, Stickney since its v4, doc 18 cut IC14 row 50).
#[test]
fn ic12_the_five_details_ship_under_plain_keys() {
    let mut tw = booted();
    for (name, _) in STATION_SOURCES {
        assert_eq!(
            content(&tw).latches.applied(&id(name)).map(|l| l.version()),
            Some(station_version(name)),
            "{name}"
        );
    }
    let reader = tw.spawn_player("Reader");
    for (pack, room, key, opening) in IC12_DETAILS {
        let text = rooms_of(pack)[room]
            .details
            .get(key)
            .cloned()
            .unwrap_or_else(|| panic!("{room} ships `{key}`"));
        assert!(text.starts_with(opening), "{room} `{key}`: {text}");
        let here = obj(&tw, pack, room);
        tw.world_mut().move_to(reader, here).expect("placed");
        let events = tw.run(reader, &format!("look {key}"));
        let out = said(&tw, &events, reader);
        assert!(out.contains(opening), "`look {key}` in {room}: {out}");
    }
    for pack in NEIGHBORHOODS {
        for (room, def) in rooms_of(pack) {
            for (key, text) in &def.details {
                assert!(
                    !paints_a_price(text),
                    "{pack} {room} `{key}` paints a price: {text}"
                );
                for word in ["LookRendered", "look_rendered"] {
                    assert!(!text.contains(word), "{pack} {room} `{key}`: {word}");
                }
            }
        }
    }
    // The verb meta-text is struck (lead ruling L8's "engine word"; Stickney's
    // three clauses by IC14's v4): no `+` directly before a letter anywhere in a
    // detail of either pack — a verb in parentheses or quotes is caught as surely
    // as one standing alone.
    for pack in NEIGHBORHOODS {
        for (room, def) in rooms_of(pack) {
            for (key, text) in &def.details {
                assert!(
                    !names_a_verb(text),
                    "{pack} {room} `{key}` names a verb: {text}"
                );
            }
        }
    }
}

/// Stickney's three v3 clauses IC14's v4 struck, as `(room, detail, v4 text, v3
/// text)`: each v3 text is its v4 text with the clause and its punctuation back.
const STICKNEY_V3_CLAUSES: [(&str, &str, &str, &str); 3] = [
    (
        "room.p04_concourse",
        "shift boards",
        " marked YARD PERSONNEL.",
        " marked YARD PERSONNEL (+atlas has the same map, in words).",
    ),
    (
        "room.p07_receiving",
        "intake board",
        "the figures are the board's own and change",
        "the figures are the board's own (it is what +market/list prints here) and change",
    ),
    (
        "room.p08_exchange",
        "price board",
        "The figures are Kasei's and change when Kasei says so.",
        "The figures are Kasei's and change when Kasei says so; +market/list has them to the credit.",
    ),
];

/// Take the two windows of the observation gallery out of `doc`: v5 is v4 with them.
fn remove_stickney_windows(doc: &mut Value) {
    let entries = doc["entries"].as_object_mut().expect("entries");
    for window in STICKNEY_WINDOWS {
        assert!(entries.remove(window).is_some(), "{window}");
    }
}

/// Put Stickney's three struck clauses back into `doc` (the v4 document).
fn restore_stickney_clauses(doc: &mut Value) {
    for (room, key, v4, v3) in STICKNEY_V3_CLAUSES {
        let text = doc["entries"][room]["def"]["details"][key]
            .as_str()
            .unwrap_or_else(|| panic!("{room} `{key}`"))
            .to_owned();
        assert_eq!(text.matches(v4).count(), 1, "{room} `{key}`: {text}");
        doc["entries"][room]["def"]["details"][key] = serde_json::json!(text.replace(v4, v3));
    }
}

/// The bytes of Stickney v3 (doc 18 cut IC12), rebuilt from the shipped pack: the
/// windows removed, the three clauses restored and the version put back, re-signed.
/// Checked against v3's pinned digest, so v4 differs from v3 by exactly the three clauses.
fn stickney_v3_json() -> String {
    let mut doc = pack_json(STICKNEY_PACK);
    doc["manifest"]["digest"] = serde_json::json!(UNSIGNED);
    remove_stickney_windows(&mut doc);
    restore_stickney_clauses(&mut doc);
    doc["manifest"]["version"] = serde_json::json!(3);
    sign(&serde_json::to_string_pretty(&doc).expect("serializes"))
}

/// **Doc 18 cut IC14 row 50 (lead ruling L26): Stickney v4 strikes three clauses
/// and nothing else.** The document with the windows of v5 removed, the three clauses restored
/// and the version put back is v3's content exactly (its digest is v3's pin), and a world
/// latched at v3 takes the shipped version through `@atlas/pack plan` then `apply`, making no
/// object, after which the three boards read without a verb.
#[test]
fn ic14_stickney_v4_strikes_three_clauses_and_nothing_else() {
    let v3 = stickney_v3_json();
    let parsed = parse_pack(&v3).expect("the rebuild parses");
    assert_eq!(parsed.manifest().version(), 3);
    assert_eq!(
        parsed.computed_digest().expect("digests").to_hex(),
        STICKNEY_V3_DIGEST,
        "v4 is v3 less the three clauses"
    );
    let mut old = mush_atlas::starter::packs().expect("the starter packs");
    old.extend(boot_packs().expect("the game packs"));
    for (name, json) in STATION_SOURCES {
        let bytes = if name == STICKNEY_PACK {
            v3.clone()
        } else {
            json.to_owned()
        };
        old.push(mush_content::load_pack(&bytes).expect("the station pack verifies"));
    }
    for (name, json) in CAST_SOURCES {
        if name != CAST_STICKNEY_PACK {
            old.push(mush_content::load_pack(json).expect("the cast pack verifies"));
        }
    }
    let mut tw = TestWorld::with_modules(support::roster_booting(config(), old));
    let version = |tw: &TestWorld| {
        content(tw)
            .latches
            .applied(&id(STICKNEY_PACK))
            .map(mush_content::Applied::version)
    };
    assert_eq!(version(&tw), Some(3));
    let store = fold_module_ops(tw.take_module_ops());
    let mut tw = tw
        .reboot_into(production_roster_with_starter(config()), store)
        .expect("a kept world boots the new binary");
    assert_eq!(version(&tw), Some(3), "the boot pass never upgrades");
    let objects = live_objects(&tw);
    let (plan, apply) = plan_and_apply(&mut tw, STICKNEY_PACK);
    assert!(
        apply.contains(&format!(
            "Applied {STICKNEY_PACK}@{}: ",
            station_version(STICKNEY_PACK)
        )),
        "{plan}\n{apply}"
    );
    assert!(!apply.contains("STOPPED"), "{apply}");
    assert_eq!(version(&tw), Some(station_version(STICKNEY_PACK)));
    assert_eq!(live_objects(&tw), objects, "an update makes no object");
    let reader = tw.spawn_player("Reader");
    for (room, key, v4, _) in STICKNEY_V3_CLAUSES {
        let here = obj(&tw, STICKNEY_PACK, room);
        tw.world_mut().move_to(reader, here).expect("placed");
        let events = tw.run(reader, &format!("look {key}"));
        let out = said(&tw, &events, reader);
        assert!(out.contains(v4.trim()), "`look {key}` in {room}: {out}");
        assert!(!names_a_verb(&out), "`look {key}` in {room}: {out}");
    }
}

/// The windows of the Yard Observation Gallery, which Stickney has since version 5.
const STICKNEY_WINDOWS: [&str; 2] = ["feature.window_p12_east", "feature.window_p12_west"];

/// The packs that B-570 raised, each with the version and the digest that it had before, and the
/// lane before Stickney sold decoy canisters (doc 53 unit CL.13b), which the relay pack pins too.
const BEFORE_THE_WINDOWS: [(&str, u32, &str); 12] = [
    (
        STICKNEY_PACK,
        4,
        "43fc3279b531a93eb1479371549bfdc1270216dc6a6ebdaba56043c5009daafd",
    ),
    (
        CAST_STICKNEY_PACK,
        1,
        "6ec16c00e8ae9d8e38c27b869880501b7e3ef2426a21392423eb1eed0137b1ce",
    ),
    (
        "neighborhood.phobos_exchange",
        1,
        "c186a5bc336ed6572d54e6caf47d471b0bb7081c745152fb270b55137d220b70",
    ),
    (
        LANE_PACK,
        55,
        "3c3acf6c94f01536d8c1b630c1027f9bb25988425230e2d99262f4a7af23ba55",
    ),
    (
        "tacsim.relay.luna_ceres",
        46,
        "add29cbf2d4eb2f5023ac339d96f99a8e262486faf7829ea834492838df93984",
    ),
    (
        "tacsim.passengers.stickney",
        2,
        "417b0d61dd460e746cb9b0b75be1f7460610f81e6c0c152cb665cbc569095561",
    ),
    (
        "tacsim.passengers.ceres",
        1,
        "301e09f0fa594021b296a2ec356d54a64dc117345084e3b1c4d15dc99804aa48",
    ),
    (
        "tacsim.quests.first_steps",
        2,
        "28df05748cea045a81c2d98b712f2bd58d6f1010abe5ff52d61d6a3fe06ace26",
    ),
    (
        "tacsim.quests.leila_followup",
        2,
        "11ebc86cf02e4276474755824fd2acb62dbf62948152263226dc3c6e5baba4ac",
    ),
    (
        "tacsim.quests.safe_passage",
        1,
        "ca683a10cc932f89affa4ad5ff731d89c2d66759ae865bda8c2bee29ddeeb059",
    ),
    (
        "tacsim.quests.survey_work",
        2,
        "a1a48dc6fecc292d89ecaf177f19a82106234c6afb04783ab5b957236d2710ed",
    ),
    (
        "tacsim.quests.guided_onboarding",
        4,
        "c60d5a6fbaace49dee1d186bdf070255a005228408eec5ac17ebaa579975b0e6",
    ),
];

/// The boot list as it was before B-570. Stickney loses its windows, the lane loses its decoy
/// canisters, and every other raised pack gets back its version and its pins and nothing else: the
/// digests are the old ones.
fn before_the_windows() -> Vec<Pack> {
    let before = |pack: &str| BEFORE_THE_WINDOWS.iter().find(|(id, ..)| *id == pack);
    tacsim::composition::boot_pack_list(true, true)
        .expect("the boot list")
        .into_iter()
        .map(|pack| {
            let id = pack.manifest().id().to_string();
            let Some((_, version, digest)) = before(&id) else {
                return pack;
            };
            let pack = if id == STICKNEY_PACK {
                // Not [`pack_json`]: that one puts the cast back into its station.
                let (_, text) = STATION_SOURCES
                    .iter()
                    .find(|(name, _)| *name == STICKNEY_PACK)
                    .expect("Stickney");
                let mut doc: Value = serde_json::from_str(text).expect("the pack is JSON");
                doc["manifest"]["digest"] = serde_json::json!(UNSIGNED);
                remove_stickney_windows(&mut doc);
                let text = serde_json::to_string_pretty(&doc).expect("serializes");
                mush_content::load_pack(&sign(&text)).expect("the pack without its windows")
            } else if id == LANE_PACK {
                let mut doc: Value = serde_json::from_str(LANE_JSON).expect("the lane is JSON");
                doc["manifest"]["digest"] = serde_json::json!(UNSIGNED);
                support::lane_chain::strip_decoy_canisters(&mut doc);
                let text = serde_json::to_string_pretty(&doc).expect("serializes");
                mush_content::load_pack(&sign(&text)).expect("the lane without the canisters")
            } else {
                pack
            };
            let old = pack
                .raised(*version, |pin| before(pin.id.as_str()).map(|(_, v, _)| *v))
                .expect("signs");
            assert_eq!(old.manifest().digest().to_hex(), *digest, "{id}");
            old
        })
        .collect()
}

/// **A world that runs takes the windows of the observation gallery and loses nothing** (B-570).
/// It holds twelve packs at their versions of before. A restart upgrades none of them and refuses
/// none. Staff then apply Stickney, which adds two windows and touches nothing else, the lane, which
/// changes Stickney's port alone (doc 53 unit CL.13b), and the other ten, which have no changed
/// entry: only the version moves. A later version of a pack that pins one
/// of them goes in the same way. Every person, room and quest is the object that it was, and the
/// four things in the view can be looked at.
#[test]
fn b570_a_running_world_takes_the_gallery_windows_and_loses_nothing() {
    // The production roster, with the packs of before in its content module.
    let mut roster = production_roster_with_starter(config());
    roster.pop();
    roster.extend(support::roster_booting(config(), before_the_windows()).pop());
    let mut tw = TestWorld::with_modules(roster);
    let gallery = obj(&tw, STICKNEY_PACK, "room.p12_observation");
    let visitor = tw.spawn_player("Visitor");
    tw.world_mut().move_to(visitor, gallery).expect("placed");
    // Every entry of the twelve packs and the object it made, the windows apart.
    let made = |tw: &TestWorld| -> Vec<(String, Option<ObjId>)> {
        BEFORE_THE_WINDOWS
            .iter()
            .flat_map(|(pack, ..)| {
                let latch = content(tw).latches.applied(&id(pack)).expect("latched");
                latch
                    .entries()
                    .iter()
                    .filter(|(entry, _)| !STICKNEY_WINDOWS.contains(&entry.as_str()))
                    .map(move |(entry, applied)| (format!("{pack} {entry}"), applied.object()))
            })
            .collect()
    };
    let version = |tw: &TestWorld, pack: &str| {
        content(tw)
            .latches
            .applied(&id(pack))
            .map(mush_content::Applied::version)
    };
    let (before, objects) = (made(&tw), live_objects(&tw));

    let mut store = fold_module_ops(tw.take_module_ops());
    let mut tw = tw
        .reboot_into(production_roster_with_starter(config()), store.clone())
        .expect("a kept world boots the new binary");
    for (pack, old, _) in BEFORE_THE_WINDOWS {
        assert_eq!(version(&tw, pack), Some(old), "{pack}");
    }
    let (plan, apply) = plan_and_apply(&mut tw, STICKNEY_PACK);
    assert!(
        apply.contains("neighborhood.stickney_yards@5: 2 created, 0 updated, 0 retired"),
        "{plan}\n{apply}"
    );
    // A pack goes in after the packs that it pins, and not before.
    let (early, _) = plan_and_apply(&mut tw, "tacsim.quests.safe_passage");
    assert!(
        early.contains("requires tacsim.passengers.ceres@2"),
        "{early}"
    );
    for (pack, old, _) in &BEFORE_THE_WINDOWS[1..] {
        let (plan, apply) = plan_and_apply(&mut tw, pack);
        let (new, updated) = match *pack {
            LANE_PACK => (old + 1, 1),
            "tacsim.relay.luna_ceres" => (48, 0),
            _ => (old + 1, 0),
        };
        assert!(
            (updated > 0 || plan.contains(&format!("from version {old} to {new}.")))
                && apply.contains(&format!(
                    "{pack}@{new}: 0 created, {updated} updated, 0 retired"
                )),
            "{plan}\n{apply}"
        );
        let events = tw.run(GOD, &format!("@atlas/pack plan {pack}"));
        let again = said(&tw, &events, GOD);
        assert!(again.contains("Nothing to do."), "{pack}: {again}");
    }

    fold_module_ops_into(&mut store, tw.take_module_ops());
    let mut tw = tw
        .reboot_into(production_roster_with_starter(config()), store)
        .expect("the world boots with the new gallery");
    assert_eq!(version(&tw, STICKNEY_PACK), Some(5));
    assert_eq!(made(&tw), before);
    assert_eq!(live_objects(&tw), objects);
    assert_eq!(location(&tw, visitor), Some(gallery));
    let windows = atlas(&tw).records.features.values().filter(|f| {
        f.kind == mush_atlas::record::FeatureKind::Window && !f.blocks.sight && f.blocks.movement
    });
    assert_eq!(windows.count(), STICKNEY_WINDOWS.len());
    for (thing, seen) in [
        ("Mars", "A quarter of the sky"),
        ("drydocks", "Six cradles in two rows"),
        ("Guard pad", "Two Vigil-class cutters"),
        ("refinery", "Kasei's stacks beyond the pad"),
    ] {
        let events = tw.run(visitor, &format!("look {thing}"));
        let out = said(&tw, &events, visitor);
        assert!(out.contains(seen), "look {thing}: {out}");
    }

    // The next version of a quest pack, with a real change, finds the versions that it pins.
    let quest = "tacsim.quests.safe_passage";
    let mut doc = serde_json::to_value(&atlas(&tw).shelf[&id(quest)]).expect("serializes");
    doc["manifest"]["version"] = serde_json::json!(3);
    doc["manifest"]["digest"] = serde_json::json!(UNSIGNED);
    doc["entries"]["quest.ma_safe_passage"]["def"]["title"] = serde_json::json!("A safer passage");
    let next = mush_content::load_pack(&sign(&doc.to_string())).expect("the next version");
    let engine = tw.engine_mut();
    let mut ctx = mush_core::Ctx {
        w: &mut engine.world,
        actor: GOD,
        switches: Default::default(),
        args: Default::default(),
        out: &mut mush_core::Outbox::new(),
        reg: &engine.registry,
        module: Some("atlas".into()),
        typed_state: mush_core::ModuleActionState::unavailable(),
    };
    mush_atlas::stage_pack(&mut ctx, next).expect("on the shelf");
    let (plan, apply) = plan_and_apply(&mut tw, quest);
    assert!(
        apply.contains(&format!("{quest}@3: 0 created, 1 updated, 0 retired")),
        "{plan}\n{apply}"
    );
}

/// Whether `text` names a verb: a `+` directly followed by an ASCII letter, at any
/// position (`(+market/sell)` and `"+ship"` as well as `+atlas`).
fn names_a_verb(text: &str) -> bool {
    text.as_bytes()
        .windows(2)
        .any(|w| w[0] == b'+' && w[1].is_ascii_alphabetic())
}

/// Ceres v1's concourse map detail, struck in v2 and restored by
/// [`old_station_json`].
const CERES_V1_MAP: &str = "The Public Deck and the Freight Deck in cutaway, with a pulsing dot \
                            at the pedestal. It is also what +atlas shows, and the map says so \
                            in small letters: ATLAS SERVICE AVAILABLE.";

/// The bytes of a station pack's previous published version, rebuilt from the
/// shipped one: Ceres v1 (cut IC1) and Stickney v2 (cut IC8) — the five details
/// removed, Ceres' four struck clauses and Stickney's three (doc 18 cut IC14)
/// restored, the version put back, re-signed.
/// The rebuild is checked against the old pinned digests, so it is exactly what a
/// kept world latched.
fn old_station_json(pack: &str) -> String {
    let mut doc = pack_json(pack);
    doc["manifest"]["digest"] = serde_json::json!(UNSIGNED);
    for (owner, room, key, _) in IC12_DETAILS {
        if owner == pack {
            doc["entries"][room]["def"]["details"]
                .as_object_mut()
                .expect("details")
                .remove(key);
        }
    }
    if pack == CERES_PACK {
        restore_oduya_v2(&mut doc);
        doc["manifest"]["version"] = serde_json::json!(1);
        let board = doc["entries"]["room.c07_exchange"]["def"]["details"]["price board"]
            .as_str()
            .expect("the price board")
            .to_owned();
        doc["entries"]["room.c07_exchange"]["def"]["details"]["price board"] =
            serde_json::json!(format!("{board} This is what +market/list prints."));
        let schedules = doc["entries"]["room.c08_chandlery"]["def"]["details"]["loading schedules"]
            .as_str()
            .expect("the schedules")
            .trim_end_matches('.')
            .to_owned();
        doc["entries"]["room.c08_chandlery"]["def"]["details"]["loading schedules"] = serde_json::json!(
            format!("{schedules}; +ship/plan is the version that counts.")
        );
        doc["entries"]["room.c04_concourse"]["def"]["details"]["map"] =
            serde_json::json!(CERES_V1_MAP);
        let chit = doc["entries"]["room.c08_chandlery"]["def"]["details"]["chit board"]
            .as_str()
            .expect("the chit board")
            .replace("sells them here.", "sells them here (+market/sell).");
        doc["entries"]["room.c08_chandlery"]["def"]["details"]["chit board"] =
            serde_json::json!(chit);
    } else {
        remove_stickney_windows(&mut doc);
        restore_stickney_clauses(&mut doc);
        doc["manifest"]["version"] = serde_json::json!(2);
    }
    sign(&serde_json::to_string_pretty(&doc).expect("serializes"))
}

/// `@atlas/pack plan <pack>` then `@atlas/pack apply <fingerprint>`, as GOD.
fn plan_and_apply(tw: &mut TestWorld, pack: &str) -> (String, String) {
    let events = tw.run(GOD, &format!("@atlas/pack plan {pack}"));
    let plan = said(tw, &events, GOD);
    let fingerprint = plan
        .split("@atlas/pack apply ")
        .nth(1)
        .map(|rest| rest.split_whitespace().next().unwrap_or("").to_owned())
        .unwrap_or_default();
    let events = tw.run(GOD, &format!("@atlas/pack apply {fingerprint}"));
    let apply = said(tw, &events, GOD);
    (plan, apply)
}

/// **A world latched at the old station versions takes the new ones through plan
/// and apply** (doc 18 cut IC12 item 4.3; doc 18 §4.7 "the boot pass never upgrades
/// a latched pack"). Ceres v1 and Stickney v2 are rebuilt from the shipped bytes to
/// their pinned digests; a world boots them; a new binary booted over the kept store
/// leaves both latches where they were; `@atlas/pack plan` then `apply` takes Ceres
/// and Stickney to their shipped versions, after which
/// the five details read in their rooms and no object was made.
#[test]
fn ic12_a_world_latched_at_the_old_station_versions_takes_the_new_through_plan_and_apply() {
    let ceres_v1 = old_station_json(CERES_PACK);
    let stickney_v2 = old_station_json(STICKNEY_PACK);
    for (json, version, pinned) in [
        (
            &ceres_v1,
            1,
            "383e0b135c1723100853df6b2cbe9bd3ee98eb6d752c0d00a825a365301dc1cf",
        ),
        (
            &stickney_v2,
            2,
            "39aab74e2f7a56e2b71ee7cffcdd34168ad706fbc1317240d989d2dc95c42d42",
        ),
    ] {
        let parsed = parse_pack(json).expect("the rebuild parses");
        assert_eq!(parsed.manifest().version(), version);
        assert_eq!(
            parsed.computed_digest().expect("digests").to_hex(),
            pinned,
            "the rebuild is the published version's content"
        );
    }
    // First boot: the starter, the game's packs and the OLD stations.
    let mut old = mush_atlas::starter::packs().expect("the starter packs");
    old.extend(boot_packs().expect("the game packs"));
    for (name, json) in STATION_SOURCES {
        let bytes = match name {
            CERES_PACK => ceres_v1.clone(),
            STICKNEY_PACK => stickney_v2.clone(),
            _ => json.to_owned(),
        };
        old.push(mush_content::load_pack(&bytes).expect("the station pack verifies"));
    }
    for (name, json) in CAST_SOURCES {
        if !matches!(name, CAST_CERES_PACK | CAST_STICKNEY_PACK) {
            old.push(mush_content::load_pack(json).expect("the cast pack verifies"));
        }
    }
    let mut tw = TestWorld::with_modules(support::roster_booting(config(), old));
    let version = |tw: &TestWorld, pack: &str| {
        content(tw)
            .latches
            .applied(&id(pack))
            .map(mush_content::Applied::version)
    };
    assert_eq!(version(&tw, CERES_PACK), Some(1));
    assert_eq!(version(&tw, STICKNEY_PACK), Some(2));
    let mut store = fold_module_ops(tw.take_module_ops());
    // Second boot: the new binary over the kept store never upgrades a latch.
    let mut tw = tw
        .reboot_into(production_roster_with_starter(config()), store.clone())
        .expect("a kept world boots the new binary");
    assert_eq!(
        version(&tw, "tacsim.relay.luna_ceres"),
        None,
        "the relay seed waits for the explicit Ceres upgrade"
    );
    assert!(tacsim::relay_mobile::current(tw.world()).is_none());
    assert!(
        !tw.world()
            .iter()
            .any(|o| o.name == "Postmaster Solveig Adebayo-Krishnan"),
        "a deferred Exchange must not leave a half-created Fleet program"
    );
    assert_eq!(
        version(&tw, CERES_PACK),
        Some(1),
        "the boot pass never upgrades"
    );
    assert_eq!(
        version(&tw, STICKNEY_PACK),
        Some(2),
        "the boot pass never upgrades"
    );
    let objects = live_objects(&tw);
    // The operator's two acts per pack.
    for (pack, to) in [
        (CERES_PACK, station_version(CERES_PACK)),
        (STICKNEY_PACK, station_version(STICKNEY_PACK)),
    ] {
        let (plan, apply) = plan_and_apply(&mut tw, pack);
        assert!(
            apply.contains(&format!("Applied {pack}@{to}: ")),
            "{pack}:\n{plan}\n{apply}"
        );
        assert!(!apply.contains("STOPPED"), "{apply}");
        assert_eq!(version(&tw, pack), Some(to), "{pack}");
    }
    // An update makes no object; Ceres v4 drops one: the Limbo door's return exit, one way
    // since the 2026-11-24 playtest (`+ooc` is the way out).
    assert_eq!(live_objects(&tw), objects - 1, "an update makes no object");
    let reader = tw.spawn_player("Reader");
    for (pack, room, key, opening) in IC12_DETAILS {
        let here = obj(&tw, pack, room);
        tw.world_mut().move_to(reader, here).expect("placed");
        let events = tw.run(reader, &format!("look {key}"));
        let out = said(&tw, &events, reader);
        assert!(out.contains(opening), "`look {key}` in {room}: {out}");
    }
    fold_module_ops_into(&mut store, tw.take_module_ops());
    let mut tw = tw
        .reboot_into(production_roster_with_starter(config()), store.clone())
        .expect("the relay seed installs after the station upgrade");
    // Doc 20 cut SM.12a: the shipped relay seed is v3 (v2 re-signed for lane v14).
    // Doc 20 cut SM.12b: relay v4 requires lane v15.
    // Qureshi's trust service: relay v6 requires Ceres v4.
    assert_eq!(version(&tw, "tacsim.relay.luna_ceres"), Some(48));
    let registry = tw
        .world()
        .module_state::<mush_sim::relay::RelayStore>()
        .and_then(mush_sim::relay::RelayStore::registry)
        .expect("relay installed")
        .clone();
    assert!(registry.reconcile(tw.world()).is_ok());
    let objects = live_objects(&tw);
    fold_module_ops_into(&mut store, tw.take_module_ops());
    let tw = tw
        .reboot_into(production_roster_with_starter(config()), store)
        .expect("the relay seed is idempotent");
    assert_eq!(live_objects(&tw), objects);
    assert_eq!(
        tw.world()
            .module_state::<mush_sim::relay::RelayStore>()
            .and_then(mush_sim::relay::RelayStore::registry),
        Some(&registry)
    );
}

/// Upgrading the authored desk role does not replace the character in play.
#[test]
fn oduya_desk_upgrade_preserves_identity_location_inventory_and_memory() {
    let old_ceres = ceres_v2_json();
    let parsed = parse_pack(&old_ceres).expect("v2 parses");
    assert_eq!(
        parsed.computed_digest().expect("digests").to_hex(),
        CERES_V2_DIGEST
    );
    let mut packs = mush_atlas::starter::packs().expect("starter");
    packs.extend(boot_packs().expect("game packs"));
    for (name, json) in STATION_SOURCES {
        packs.push(
            mush_content::load_pack(if name == CERES_PACK { &old_ceres } else { json })
                .expect("published pack"),
        );
    }
    for (name, json) in CAST_SOURCES {
        if name != CAST_CERES_PACK {
            packs.push(mush_content::load_pack(json).expect("published cast pack"));
        }
    }
    let mut tw = TestWorld::with_modules(support::roster_booting(config(), packs));
    let oduya = obj(&tw, CERES_PACK, "npc.oduya");
    let moved_to = obj(&tw, CERES_PACK, "room.c04_concourse");
    tw.world_mut().move_to(oduya, moved_to).expect("off duty");
    let ledger = tw
        .world_mut()
        .create(ObjKind::Thing, "Personal ledger", GOD, Some(oduya))
        .expect("carried ledger");
    tw.world_mut()
        .set_attr(
            oduya,
            mush_npc::SUMMARY_ATTR,
            mush_core::Attr::text("A returning captain asked about the lay.", GOD),
        )
        .expect("memory");
    let store = fold_module_ops(tw.take_module_ops());
    let mut tw = tw
        .reboot_into(production_roster_with_starter(config()), store)
        .expect("new binary over kept world");
    assert!(
        profile(&tw, oduya).command_refs.is_empty(),
        "boot must not silently upgrade authored profiles"
    );
    assert_eq!(
        content(&tw)
            .latches
            .applied(&id(CERES_PACK))
            .unwrap()
            .version(),
        2
    );
    let objects = live_objects(&tw);
    let (plan, apply) = plan_and_apply(&mut tw, CERES_PACK);
    assert!(
        apply.contains("Applied neighborhood.ceres_freeport@4:"),
        "{plan}\n{apply}"
    );
    assert_eq!(obj(&tw, CERES_PACK, "npc.oduya"), oduya);
    // One object fewer: v4's one-way Limbo door drops its return exit.
    assert_eq!(live_objects(&tw), objects - 1);
    assert_eq!(location(&tw, oduya), Some(moved_to));
    assert_eq!(location(&tw, ledger), Some(oduya));
    assert_eq!(
        tw.world()
            .get(oduya)
            .unwrap()
            .attrs
            .get(mush_npc::SUMMARY_ATTR)
            .unwrap()
            .value,
        mush_core::attr::AttrValue::Text("A returning captain asked about the lay.".into())
    );
    let updated = profile(&tw, oduya);
    assert!(updated.interfaces.iter().any(|id| id == "coop"));
    assert_eq!(updated.command_refs.len(), 5);
    assert_eq!(updated.goals.len(), 3);
}

#[test]
fn qureshi_trust_upgrade_keeps_identity_memory_and_staff_affiliation() {
    let old_ceres = ceres_v3_json();
    assert_eq!(
        parse_pack(&old_ceres)
            .unwrap()
            .computed_digest()
            .unwrap()
            .to_hex(),
        "ade2697a534d7887934346d96593c61571e9c5105c87e1cba56cde24660e515f"
    );
    let mut packs = tacsim::composition::boot_pack_list(true, true).unwrap();
    packs.retain(|pack| {
        !matches!(
            pack.manifest().id().as_str(),
            CAST_CERES_PACK
                | "tacsim.relay.luna_ceres"
                | "tacsim.passengers.stickney"
                | "tacsim.passengers.ceres"
                | "tacsim.crew.ceres"
                | "tacsim.quests.first_steps"
                | "tacsim.quests.leila_followup"
                | "tacsim.quests.port_connections"
                | "tacsim.quests.safe_passage"
                | "tacsim.quests.survey_work"
                | "tacsim.quests.guided_onboarding"
        )
    });
    for pack in &mut packs {
        if pack.manifest().id().as_str() == CERES_PACK {
            *pack = mush_content::load_pack(&old_ceres).unwrap();
        }
    }
    // Qureshi must countersign the lane's initial vendor bootstrap at her authored
    // desk before this kept world moves her or changes her mutable affiliation.
    // Keep the genuine site's prerequisites. This older world predates the relay
    // and passenger/quest packs; the production reboot defers them until Ceres v4.
    let mut tw = TestWorld::with_modules(support::roster_booting(config(), packs));
    assert_eq!(
        content(&tw)
            .latches
            .applied(&id(CERES_PACK))
            .unwrap()
            .version(),
        3
    );
    assert_eq!(
        content(&tw)
            .latches
            .applied(&id(LANE_PACK))
            .unwrap()
            .version(),
        LANE_VERSION
    );
    let qureshi = obj(&tw, CERES_PACK, "npc.qureshi");
    let off_duty = obj(&tw, CERES_PACK, "room.c04_concourse");
    tw.world_mut().move_to(qureshi, off_duty).unwrap();
    let stamp = tw
        .world_mut()
        .create(ObjKind::Thing, "Old stamp", GOD, Some(qureshi))
        .unwrap();
    tw.world_mut()
        .set_attr(
            qureshi,
            mush_npc::SUMMARY_ATTR,
            mush_core::Attr::text("A captain returned the borrowed pencil.", GOD),
        )
        .unwrap();
    tw.run(GOD, "@faction/create Visiting Desk");
    tw.run(
        GOD,
        &format!("@agent/set {qureshi}/public_faction=Visiting Desk"),
    );
    let affiliation =
        mush_npc::public_faction_for(tw.world(), qureshi).expect("explicit staff role");
    let pilot = tw.spawn_player("Returning Captain");
    tw.run(GOD, &format!("@agent/relationship {qureshi}/{pilot}=trust:20; disposition:-5; cause:staff:legacy; reason:Earlier verified work"));
    let receipts = tw
        .world()
        .module_state::<mush_npc::NpcHostState>()
        .unwrap()
        .relationships
        .record_for(qureshi, pilot)
        .cloned()
        .expect("legacy relationship");
    let saved = fold_module_ops(tw.take_module_ops());
    let mut tw = tw
        .reboot_into(production_roster_with_starter(config()), saved)
        .unwrap();
    for name in [
        "tacsim.passengers.stickney",
        "tacsim.passengers.ceres",
        "tacsim.crew.ceres",
        "tacsim.quests.first_steps",
        "tacsim.quests.leila_followup",
        "tacsim.quests.port_connections",
        "tacsim.quests.safe_passage",
        "tacsim.quests.survey_work",
        "tacsim.quests.guided_onboarding",
    ] {
        assert!(
            content(&tw).latches.applied(&id(name)).is_none(),
            "{name} waits for the kept world's Ceres upgrade"
        );
    }
    assert!(
        !profile(&tw, qureshi)
            .interfaces
            .iter()
            .any(|id| id == "npc.lore"),
        "boot does not upgrade authored content"
    );
    let objects = live_objects(&tw);
    let (plan, apply) = plan_and_apply(&mut tw, CERES_PACK);
    assert!(
        apply.contains("Applied neighborhood.ceres_freeport@4:"),
        "{plan}\n{apply}"
    );
    assert_eq!(obj(&tw, CERES_PACK, "npc.qureshi"), qureshi);
    // One object fewer: v4's one-way Limbo door drops its return exit.
    assert_eq!(live_objects(&tw), objects - 1);
    assert_eq!(location(&tw, qureshi), Some(off_duty));
    assert_eq!(location(&tw, stamp), Some(qureshi));
    assert_eq!(
        mush_npc::public_faction_for(tw.world(), qureshi),
        Some(affiliation)
    );
    assert_eq!(
        tw.world()
            .attr(qureshi, mush_npc::SUMMARY_ATTR)
            .and_then(|attr| attr.as_text()),
        Some("A captain returned the borrowed pencil.")
    );
    assert_eq!(
        tw.world()
            .module_state::<mush_npc::NpcHostState>()
            .unwrap()
            .relationships
            .record_for(qureshi, pilot),
        Some(&receipts)
    );
    let updated = profile(&tw, qureshi);
    for interface in ["market", "npc.lore", "npc.relationship"] {
        assert!(updated.interfaces.iter().any(|id| id == interface));
    }
    assert!(updated.command_refs.iter().any(|name| name == "+npc"));
    assert!(
        !updated
            .persona
            .contains("My first Occator stamp came back backwards")
    );
    assert!(
        !updated
            .knowledge
            .knows
            .iter()
            .any(|text| text.contains("My first Occator stamp came back backwards"))
    );
}

#[test]
fn npc_public_desk_bindings_survive_restart_and_respect_staff_removal() {
    let mut tw = booted();
    let oduya = obj(&tw, CERES_PACK, "npc.oduya");
    let qureshi = obj(&tw, CERES_PACK, "npc.qureshi");
    tw.set_now(1_000);
    let _ = tw.fire_due(1_000_000);
    let coop = mush_npc::public_faction_for(tw.world(), oduya).expect("public Co-op desk");
    let occator = mush_npc::public_faction_for(tw.world(), qureshi).expect("public Occator factor");
    assert_ne!(coop, occator);
    let factions = tw
        .world()
        .module_state::<mush_faction::FactionState>()
        .unwrap();
    let port = tacsim::port::coop::programme_port(tw.world()).unwrap();
    assert_eq!(
        factions.factions[&coop].org,
        port.trust().and_then(|principal| match principal {
            mush_org::PrincipalId::Organization(org) => Some(org),
            _ => None,
        })
    );
    assert_eq!(
        factions.factions[&occator].org.unwrap().0,
        port.map.orgs[&id("occator")].org
    );
    assert!(!factions.is_member(oduya, coop));
    assert!(!factions.is_member(qureshi, occator));
    assert!(profile(&tw, oduya).principal.is_none());
    assert!(profile(&tw, qureshi).principal.is_none());

    let removed = tw.run(GOD, &format!("@agent/set {qureshi}/public_faction="));
    assert_eq!(
        mush_npc::public_faction_for(tw.world(), qureshi),
        None,
        "{}",
        said(&tw, &removed, GOD)
    );
    let store = fold_module_ops(tw.take_module_ops());
    let mut tw = tw
        .reboot_into(production_roster_with_starter(config()), store)
        .unwrap();
    tw.set_now(1_010);
    let _ = tw.fire_due(1_010_000);
    assert_eq!(mush_npc::public_faction_for(tw.world(), oduya), Some(coop));
    assert_eq!(mush_npc::public_faction_for(tw.world(), qureshi), None);
}

/// What `who` was told, line by line, blank lines dropped.
fn told(tw: &TestWorld, events: &[(Audience, OutputEvent)], who: ObjId) -> Vec<String> {
    tw.seen_by(events, who)
        .into_iter()
        .filter(|line| !line.trim().is_empty())
        .collect()
}

/// **`+ic` from something that is not a character** answers exactly
/// [`ic_return::NOT_A_CHARACTER`] and moves nothing (doc 18 cut IC12 item 1.9; IC1's
/// untested arm, carry-forward line 5). The tree has no puppet `@force` (the verb of
/// that name is the campaign's order of battle), so the Thing types the line the way
/// any non-player actor's command reaches dispatch: the engine run as that actor.
#[test]
fn ic12_ic_refuses_a_non_character() {
    let mut tw = booted();
    let thing = tw
        .world_mut()
        .create(ObjKind::Thing, "Crate", GOD, Some(LIMBO))
        .expect("a thing");
    let events = tw.run(thing, "+ic");
    assert_eq!(
        told(&tw, &events, thing),
        vec![ic_return::NOT_A_CHARACTER.to_owned()]
    );
    assert_eq!(location(&tw, thing), Some(LIMBO), "nothing moved");
}

/// **`+ic` on a world without a corridor** answers exactly
/// [`ic_return::NO_CORRIDOR`] (doc 18 cut IC12 item 1.9): the layer is enabled but
/// no station pack is applied — the boot list is the starter and the game's boot
/// packs only (`support::roster_booting`, test 8's first boot) — so Ceres' arrival
/// room is on no latch.
#[test]
fn ic12_ic_refuses_a_world_without_a_corridor() {
    let mut old = mush_atlas::starter::packs().expect("the starter packs");
    old.extend(boot_packs().expect("the game packs"));
    let mut tw = TestWorld::with_modules(support::roster_booting(config(), old));
    assert!(
        content(&tw).latches.applied(&id(CERES_PACK)).is_none(),
        "no station on this world"
    );
    let pilot = tw.spawn_player("Pilot");
    let events = tw.run(pilot, "+ic");
    assert_eq!(
        told(&tw, &events, pilot),
        vec![ic_return::NO_CORRIDOR.to_owned()]
    );
    assert_eq!(location(&tw, pilot), Some(LIMBO), "nothing moved");
}

/// **The IC door has no staff exemption** (doc 18 §4.5, D-18-3; `ic_return.rs`'s
/// "No staff exemption"; cut IC12 item 1.9): a WIZARD who stepped out at Stickney
/// is refused at the door with `left_at_line`'s Stickney text, exactly as a player.
#[test]
fn ic12_the_ic_door_has_no_staff_exemption() {
    let mut tw = booted();
    let p04 = obj(&tw, STICKNEY_PACK, "room.p04_concourse");
    let staff = tw.spawn_player("Warden");
    tw.world_mut()
        .get_mut(staff)
        .expect("the staffer")
        .flags
        .insert(mush_core::Flags::WIZARD);
    tw.world_mut().move_to(staff, p04).expect("placed");
    let _ = tw.run(staff, "+ooc");
    assert_eq!(ic_return::last_port(tw.world(), staff), Some(&PORTS[1]));
    assert_eq!(location(&tw, staff), Some(LIMBO));
    let events = tw.run(staff, "c");
    let out = said(&tw, &events, staff);
    assert!(out.contains(&ic_return::left_at_line(&PORTS[1])), "{out}");
    assert_eq!(location(&tw, staff), Some(LIMBO), "the door held");
}

/// **`+ic` inside the corridor answers `ALREADY_IN`** (doc 18 cut IC14 row 37; doc 18
/// §4.5): a character standing in Ceres' concourse types `+ic` and hears exactly
/// [`ic_return::ALREADY_IN`], and nothing moves.
#[test]
fn ic14_ic_inside_the_corridor_answers_already_in() {
    let mut tw = booted();
    let c04 = obj(&tw, CERES_PACK, "room.c04_concourse");
    let pilot = tw.spawn_player("Pilot");
    tw.world_mut().move_to(pilot, c04).expect("placed");
    let events = tw.run(pilot, "+ic");
    assert_eq!(
        told(&tw, &events, pilot),
        vec![ic_return::ALREADY_IN.to_owned()]
    );
    assert_eq!(location(&tw, pilot), Some(c04), "not moved");
}

/// **A locked way says it is locked** (the owner's 2026-11-24 playtest): in the Registry the
/// staff ladder, typed by its key, by `goto` and by the room it leads to, answers that it is
/// locked to staff, and so does the Dockmaster's hatch; never the "You can't go that way." of
/// an exit that is not there. Staff climb it.
#[test]
fn a_staff_locked_way_at_ceres_says_it_is_locked() {
    let mut tw = booted();
    let registry = obj(&tw, CERES_PACK, "room.c05_registry");
    let dockmaster = obj(&tw, CERES_PACK, "room.c14_dockmaster");
    let pilot = tw.spawn_player("Pilot");
    for (room, typed, refusal) in [
        (registry, "u", "The ladder is locked: staff only."),
        (registry, "goto up", "The ladder is locked: staff only."),
        (registry, "authority", "The ladder is locked: staff only."),
        (dockmaster, "h", "The hatch is locked: staff only."),
    ] {
        tw.world_mut().move_to(pilot, room).expect("placed");
        let events = tw.run(pilot, typed);
        let text = said(&tw, &events, pilot);
        assert!(text.contains(refusal), "`{typed}`: {text}");
        assert!(!text.contains("can't go that way"), "`{typed}`: {text}");
        assert_eq!(location(&tw, pilot), Some(room), "`{typed}` moved nobody");
    }
    tw.world_mut().move_to(GOD, registry).expect("placed");
    let _ = tw.run(GOD, "authority");
    assert_eq!(
        location(&tw, GOD),
        Some(obj(&tw, CERES_PACK, "room.c16_authority"))
    );
}

/// **Every shipped atlas exit's key is one of its own words, and no exit is named for a bare
/// direction** (the owner's 2026-11-24 playtest; PR #769's rule for ship interiors): the
/// bracketed label in an exit's display name walks it, and the name says where it goes
/// ("Down" did not). Read from every atlas pack the game and the starter ship. The one
/// exception is `<L>`, which the lobby and lounge exits show while `l` stays `look` (16b cut
/// D.5); their word is the room's name. An exit with no label shows no key.
#[test]
fn every_shipped_atlas_exit_label_is_one_of_its_aliases_and_names_a_place() {
    const DIRECTIONS: [&str; 12] = [
        "up",
        "down",
        "north",
        "south",
        "east",
        "west",
        "northeast",
        "northwest",
        "southeast",
        "southwest",
        "in",
        "out",
    ];
    let root = Path::new(env!("CARGO_MANIFEST_DIR"));
    let dirs = [
        root.join("content/atlas"),
        root.join("../mush-atlas/content"),
    ];
    let mut exits = 0;
    let mut stray = Vec::new();
    for dir in &dirs {
        let mut files: Vec<PathBuf> = std::fs::read_dir(dir)
            .expect("an atlas content folder")
            .map(|e| e.expect("an entry").path())
            .filter(|p| p.extension().is_some_and(|x| x == "json"))
            .collect();
        files.sort();
        for file in files {
            let text = std::fs::read_to_string(&file).expect("reads");
            let doc: Value = serde_json::from_str(&text).expect("json");
            let Some(entries) = doc["entries"].as_object() else {
                continue;
            };
            let pack = file.file_name().unwrap_or_default().to_string_lossy();
            for (id, entry) in entries {
                if entry["kind"] != "exit" {
                    continue;
                }
                for name in entry["def"]["names"].as_array().into_iter().flatten() {
                    let name = name.as_str().expect("a name");
                    exits += 1;
                    let mut segments = name.split(';').map(str::trim);
                    let display = segments.next().unwrap_or_default();
                    let (place, label) = match display.rsplit_once('<') {
                        Some((place, rest)) => (place.trim(), rest.strip_suffix('>')),
                        None => (display, None),
                    };
                    if DIRECTIONS.iter().any(|d| place.eq_ignore_ascii_case(d)) {
                        stray.push(format!("{pack} {id}: `{name}` is named for a direction"));
                    }
                    if let Some(label) = label
                        && label != "L"
                        && !segments.any(|alias| alias.eq_ignore_ascii_case(label))
                    {
                        stray.push(format!(
                            "{pack} {id}: `{name}` shows <{label}> and has no alias `{}`",
                            label.to_lowercase()
                        ));
                    }
                }
            }
        }
    }
    assert!(
        exits >= 40,
        "the shipped atlas exits are read (read {exits})"
    );
    assert!(stray.is_empty(), "{}", stray.join("\n"));
}
