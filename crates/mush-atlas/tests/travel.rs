//! S2's travel system (14-spatial-implementation-plan §3.2): never-skip under every
//! clock path (lens N), the clock arithmetic across rates, floors, caps and
//! generations (C), one location per traveler under carrier motion (S), and what a
//! rendering may reveal (K).

#![allow(clippy::too_many_lines)]

use std::collections::HashMap;

use mush_atlas::{AtlasModule, AtlasState, JourneyState, Node, starter};
use mush_content::{Appliers, ContentModule, parse_pack};
use mush_core::clock::ClockRef;
use mush_core::engine::{Effects, Inbound};
use mush_core::{
    Audience, DetachedTypedState, GOD, GameModule, ModuleBootData, ModuleWrite, ObjId, ObjKind,
    Outbox, TypedStateLens,
};
use mush_proto::OutputEvent;
use mush_testkit::TestWorld;
use serde_json::{Value, json};
use smol_str::SmolStr;

const T0: i64 = 1_000;

/// The store-less lens these engine-side calls are taken with: this suite holds
/// no live `ActionStateStore`, and WS03-S7 made a call say so rather than let
/// "no typed state" be the shorter spelling.
const DETACHED: TypedStateLens<'static> = TypedStateLens::Detached(DetachedTypedState::Test);

// ---------------------------------------------------------------------------
// Fixtures
// ---------------------------------------------------------------------------

fn signed(mut doc: Value) -> String {
    doc["manifest"]["digest"] = Value::String("0".repeat(64));
    let unsigned = serde_json::to_string(&doc).expect("json");
    let digest = parse_pack(&unsigned)
        .expect("parses")
        .computed_digest()
        .expect("digests")
        .to_hex();
    doc["manifest"]["digest"] = Value::String(digest);
    serde_json::to_string(&doc).expect("json")
}

/// A test region: two neighborhoods joined by a foot road with two checkpoints, a
/// hidden second road to a third neighborhood, and a timed farm road inside the west.
fn region_pack() -> String {
    signed(json!({
        "manifest": { "id": "region.test", "version": 1, "kind": "region", "digest": "", "requires": [] },
        "entries": {
            "region.test": { "kind": "region", "def": {
                "name": "Testland", "kind": "surface", "body": "earth",
                "extent": [[0, 0], [400, 400]], "datum_m": 0.0,
                "background": { "surface": "grass", "mix": [["paved", 4]], "relief_cm": 0,
                                "relief_period_cm": 800, "seed": 7 },
                "ground_resolution_cm": 1000 } },
            "locality.test": { "kind": "locality", "def": {
                "region": "region.test", "name": "The Test Valley", "kind": "district",
                "footprint": [[0, 0], [400, 0], [400, 400], [0, 400]] } },
            "checkpoint.mid1": { "kind": "checkpoint", "def": {
                "region": "region.test", "name": "First Milestone", "point": [100, 100, 0] } },
            "checkpoint.mid2": { "kind": "checkpoint", "def": {
                "region": "region.test", "name": "Second Milestone", "point": [200, 200, 0] } },
            "checkpoint.ford": { "kind": "checkpoint", "def": {
                "region": "region.test", "name": "The Ford", "point": [60, 300, 0] } },
            "connection.road": { "kind": "connection", "def": {
                "region": "region.test", "name": "Valley Road", "kind": "journey",
                "from": { "neighborhood": "neighborhood.west", "point": [30, 30, 0] },
                "to": { "neighborhood": "neighborhood.east", "point": [320, 320, 0] },
                "direction": "both", "modes": ["foot", "car"],
                "corridor": [[30, 30, 0], [100, 100, 0], [200, 200, 0], [320, 320, 0]],
                "legs": [
                    { "to": "checkpoint.mid1", "base_s": 60 },
                    { "to": "checkpoint.mid2", "base_s": 60 },
                    { "to": "connection.road", "base_s": 60 } ],
                "visibility": "public", "status": "active" } },
            "connection.long": { "kind": "connection", "def": {
                "region": "region.test", "name": "Long Drive", "kind": "journey",
                "from": { "neighborhood": "neighborhood.west", "point": [30, 30, 0] },
                "to": { "neighborhood": "neighborhood.east", "point": [320, 320, 0] },
                "direction": "both", "modes": ["car"],
                "corridor": [[30, 30, 0], [320, 320, 0]],
                "legs": [
                    { "to": "checkpoint.mid1", "base_s": 3600 },
                    { "to": "checkpoint.mid2", "base_s": 3600 },
                    { "to": "connection.long", "base_s": 7200 } ],
                "visibility": "public", "status": "active" } },
            "connection.secret": { "kind": "connection", "def": {
                "region": "region.test", "name": "Smugglers' Path", "kind": "journey",
                "from": { "neighborhood": "neighborhood.west", "point": [30, 30, 0] },
                "to": { "neighborhood": "neighborhood.hollow", "point": [60, 340, 0] },
                "direction": "both", "modes": ["foot"],
                "corridor": [[30, 30, 0], [60, 300, 0], [60, 340, 0]],
                "legs": [
                    { "to": "checkpoint.ford", "base_s": 40 },
                    { "to": "connection.secret", "base_s": 40 } ],
                "visibility": "hidden", "status": "active" } }
        }
    }))
}

fn neighborhood(id: &str, name: &str, footprint: Value, rooms: Value) -> String {
    let mut entries = serde_json::Map::new();
    entries.insert(
        "neighborhood".into(),
        json!({ "kind": "neighborhood", "def": {
            "region": "region.test", "locality": "locality.test", "name": name,
            "setting": "rural", "footprint": footprint,
            "room_budget": { "target": 2, "maximum": 8 } } }),
    );
    if let Value::Object(map) = rooms {
        entries.extend(map);
    }
    signed(json!({
        "manifest": { "id": id, "version": 1, "kind": "neighborhood", "digest": "",
                      "requires": [{ "id": "region.test", "version": 1 }] },
        "entries": Value::Object(entries)
    }))
}

fn west() -> String {
    neighborhood(
        "neighborhood.west",
        "West End",
        json!([[0, 0], [80, 0], [80, 120], [0, 120]]),
        json!({
            "room.gate": { "kind": "room", "def": { "name": "West Gate", "surface": "ground",
                "footprint": { "rect": [[10, 10], [50, 50]] }, "desc": "The road east starts here." } },
            "room.farm": { "kind": "room", "def": { "name": "Farmhouse", "surface": "ground",
                "footprint": { "rect": [[10, 80], [50, 110]] }, "desc": "A farmhouse at the end of its road." } },
            "exit.farm_road": { "kind": "exit", "def": { "from": "room.gate", "to": "room.farm",
                "names": ["Farm Road <FARM>;farm;north", "Back to the Gate <GATE>;gate;south"],
                "portal": { "distance_m": 420, "timed": ["foot"] } } },
            "room.shed": { "kind": "room", "def": { "name": "Shed", "surface": "ground",
                "footprint": { "rect": [[50, 10], [70, 50]] } } },
            "exit.gate_shed": { "kind": "exit", "def": { "from": "room.gate", "to": "room.shed",
                "names": ["Shed <SHED>;shed;east", "Gate <GATE>;gate;west"] } }
        }),
    )
}

fn east() -> String {
    neighborhood(
        "neighborhood.east",
        "East End",
        json!([[280, 280], [400, 280], [400, 400], [280, 400]]),
        json!({
            "room.gate": { "kind": "room", "def": { "name": "East Gate", "surface": "ground",
                "footprint": { "rect": [[300, 300], [340, 340]] }, "desc": "The road west starts here." } }
        }),
    )
}

fn hollow() -> String {
    neighborhood(
        "neighborhood.hollow",
        "The Hollow",
        json!([[40, 320], [100, 320], [100, 380], [40, 380]]),
        json!({
            "room.hollow": { "kind": "room", "def": { "name": "The Hollow", "surface": "ground",
                "footprint": { "rect": [[50, 330], [90, 370]] } } }
        }),
    )
}

fn modules(packs: Vec<String>) -> Vec<Box<dyn GameModule>> {
    modules_shelved(packs, Vec::new())
}

/// [`modules`], with `shelf` on the atlas's shelf for `@atlas/pack plan`/`apply`.
fn modules_shelved(packs: Vec<String>, shelf: Vec<String>) -> Vec<Box<dyn GameModule>> {
    let mut appliers = Appliers::new();
    mush_atlas::register_appliers(&mut appliers).expect("atlas appliers");
    mush_npc::content::register_appliers(&mut appliers).expect("npc appliers");
    let packs = packs
        .iter()
        .map(|p| parse_pack(p).expect("test pack parses"))
        .collect();
    vec![
        Box::new(mush_npc::NpcModule::new()),
        Box::new(
            AtlasModule::new().with_shelf(
                shelf
                    .iter()
                    .map(|p| parse_pack(p).expect("shelf pack parses"))
                    .collect(),
            ),
        ),
        Box::new(
            ContentModule::new()
                .with_appliers(appliers)
                .with_boot_packs(packs),
        ),
    ]
}

/// The test valley, booted at `T0`, with the first tick fired.
fn valley() -> TestWorld {
    let mut tw = TestWorld::with_modules(modules(vec![region_pack(), west(), east(), hollow()]));
    tw.set_now(T0);
    let _ = tw.fire_due(T0 * 1000);
    tw
}

/// The starter lot, booted at `T0`, with the first tick fired (so the bus service
/// stands at the OOC stop).
fn lot() -> TestWorld {
    let packs: Vec<String> = starter::SOURCES
        .iter()
        .map(|(_, j)| (*j).to_string())
        .collect();
    let mut tw = TestWorld::with_modules(modules(packs));
    tw.set_now(T0);
    let _ = tw.fire_due(T0 * 1000);
    tw
}

fn room(tw: &TestWorld, name: &str) -> ObjId {
    tw.world()
        .iter()
        .find(|o| {
            o.kind == ObjKind::Room && o.name == name && !o.flags.contains(mush_core::Flags::GOING)
        })
        .unwrap_or_else(|| panic!("no room named {name}"))
        .id
}

fn player(tw: &mut TestWorld, name: &str, at: ObjId) -> ObjId {
    tw.world_mut()
        .create(ObjKind::Player, name, GOD, Some(at))
        .expect("player")
}

fn thing(tw: &mut TestWorld, name: &str, at: ObjId) -> ObjId {
    tw.world_mut()
        .create(ObjKind::Thing, name, GOD, Some(at))
        .expect("thing")
}

fn loc(tw: &TestWorld, who: ObjId) -> Option<ObjId> {
    tw.world().get(who).and_then(|o| o.location)
}

fn seen(tw: &TestWorld, events: &[(Audience, OutputEvent)], who: ObjId) -> String {
    tw.seen_by(events, who).join("\n")
}

fn run(tw: &mut TestWorld, who: ObjId, line: &str) -> String {
    let events = tw.run(who, line);
    seen(tw, &events, who)
}

/// Advance the world to real second `t` and fire every due tick.
fn tick_at(tw: &mut TestWorld, t: i64) -> Vec<(Audience, OutputEvent)> {
    tw.set_now(t);
    tw.fire_due(t * 1000)
}

fn can_see(tw: &TestWorld, observer: ObjId, subject: ObjId) -> bool {
    mush_core::module::can_perceive(tw.registry(), tw.world(), observer, subject, DETACHED)
}

/// What the engine does on a clean last disconnect, module-side: the hook, then
/// the world event.
fn disconnect(tw: &mut TestWorld, who: ObjId) {
    let mut out = Outbox::new();
    let engine = tw.engine_mut();
    mush_core::module::fire_conn_hook(
        &engine.registry,
        &mut engine.world,
        &mut out,
        who,
        // 16b cut K.2: the dispatcher's `connected: bool` became a word, so that
        // linkdead onset and revival could be published too.
        mush_core::ConnTransition::Disconnected,
        DETACHED,
    );
    mush_core::module::emit_world_event(
        &engine.registry,
        &mut engine.world,
        &mut out,
        &mush_core::WorldEvent::Disconnected { who },
        DETACHED,
    );
}

fn atlas(tw: &TestWorld) -> &AtlasState {
    tw.world().module_state::<AtlasState>().expect("atlas")
}

fn journey_of(tw: &TestWorld, who: ObjId) -> Option<mush_atlas::JourneyRec> {
    atlas(tw).travel.journey_of(who).cloned()
}

fn transit_room(tw: &TestWorld) -> ObjId {
    room(tw, "Valley Road, under way")
}

fn set_rate(tw: &mut TestWorld, rate: u32) {
    let epoch = tw
        .world()
        .next_world_timeline_epoch(rate)
        .expect("a new world-IC rate epoch");
    tw.world_mut()
        .append_world_timeline_epoch(epoch)
        .expect("the epoch appends");
}

/// Fold the persisted ops into boot data and re-hydrate every module (a restart).
fn reboot(tw: &mut TestWorld) {
    let ops = tw.take_module_ops();
    let mut boot: HashMap<SmolStr, ModuleBootData> = HashMap::new();
    for op in ops {
        let data = boot.entry(op.ns.clone()).or_default();
        match op.op {
            ModuleWrite::JsonSet { key, value } => {
                data.kv.retain(|(k, _)| *k != key);
                data.kv.push((key, value));
            }
            ModuleWrite::Del { key } => data.kv.retain(|(k, _)| *k != key),
            ModuleWrite::StreamAppend { .. } => {}
        }
    }
    tw.modules_loaded(boot);
}

// ---------------------------------------------------------------------------
// N — never skip
// ---------------------------------------------------------------------------

#[test]
fn n1_a_traveler_visits_every_checkpoint_in_order_at_or_after_its_due_time() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let east_gate = room(&tw, "East Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let listing = run(&mut tw, alice, "+travel");
    assert!(listing.contains("East End"), "{listing}");
    assert!(listing.contains("Valley Road"), "{listing}");
    let out = run(&mut tw, alice, "+travel East End");
    assert!(
        out.contains("You set off along the Valley Road by foot"),
        "{out}"
    );
    assert_eq!(loc(&tw, alice), Some(transit_room(&tw)));
    let j = journey_of(&tw, alice).expect("a journey");
    assert_eq!(j.legs_ic, vec![60, 60, 60], "rate 1, no floor or cap bites");
    assert_eq!(j.cursor, 0);

    // Second by second: the cursor moves exactly at each due stamp, never before.
    let mut seen_cursors = Vec::new();
    for t in (T0 + 1)..=(T0 + 181) {
        let _ = tick_at(&mut tw, t);
        let cursor = journey_of(&tw, alice).map_or(3, |j| j.cursor);
        if seen_cursors.last() != Some(&cursor) {
            seen_cursors.push(cursor);
            let expected_at = T0 + 60 * i64::from(cursor);
            assert!(
                t >= expected_at,
                "cursor {cursor} moved at {t}, before its due time {expected_at}"
            );
            assert!(t <= expected_at + 1, "cursor {cursor} moved late at {t}");
        }
    }
    assert_eq!(seen_cursors, vec![0, 1, 2, 3], "every checkpoint in order");
    assert_eq!(loc(&tw, alice), Some(east_gate), "arrived");
    assert!(
        journey_of(&tw, alice).is_none(),
        "the record is retired on arrival"
    );
}

#[test]
fn n2_a_catch_up_after_a_clock_jump_lands_in_one_move_with_no_narration() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let east_gate = room(&tw, "East Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let bob = player(&mut tw, "Bob", east_gate);
    let _ = run(&mut tw, alice, "+travel East End");
    // Downtime: the clock jumps past every boundary; one fire catches up.
    let events = tick_at(&mut tw, T0 + 600);
    assert_eq!(
        loc(&tw, alice),
        Some(east_gate),
        "one move to the right place"
    );
    let bob_saw = seen(&tw, &events, bob);
    assert!(
        bob_saw.is_empty(),
        "a stale arrival is silent to the room: {bob_saw}"
    );
    assert!(journey_of(&tw, alice).is_none());
}

/// While staff skip the clock ahead a second is an IC hour, so whoever arrives in it arrives now, and
/// the room sees them come in.
#[test]
fn an_arrival_during_a_skip_is_seen() {
    let mut tw = valley();
    let (west_gate, east_gate) = (room(&tw, "West Gate"), room(&tw, "East Gate"));
    let alice = player(&mut tw, "Alice", west_gate);
    let bob = player(&mut tw, "Bob", east_gate);
    let _ = run(&mut tw, alice, "+travel East End");
    let mut skipping = tw.world().world_timeline().clone();
    skipping.start_skip(T0, 7_200).expect("a skip");
    tw.world_mut().set_world_timeline(skipping);
    let events = tick_at(&mut tw, T0 + 1);
    assert_eq!(loc(&tw, alice), Some(east_gate));
    let bob_saw = seen(&tw, &events, bob);
    assert!(bob_saw.contains("Alice"), "{bob_saw}");
}

#[test]
fn n3_a_watcher_at_a_checkpoint_sees_the_traveler_even_in_a_catch_up() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let watcher = player(&mut tw, "Watcher", west_gate);
    let out = run(&mut tw, watcher, "+stakeout Second Milestone");
    assert!(out.contains("You settle in at Second Milestone"), "{out}");
    let patch = room(&tw, "Second Milestone");
    assert_eq!(loc(&tw, watcher), Some(patch));
    let _ = run(&mut tw, alice, "+travel East End");
    // Jump past everything: the traveler is still stopped at the watched checkpoint.
    let events = tick_at(&mut tw, T0 + 600);
    assert_eq!(
        loc(&tw, alice),
        Some(patch),
        "held at the watched checkpoint"
    );
    let j = journey_of(&tw, alice).expect("held, not arrived");
    assert!(
        matches!(j.state, JourneyState::Held { .. }),
        "{:?}",
        j.state
    );
    assert_eq!(j.cursor, 2);
    let watcher_saw = seen(&tw, &events, watcher);
    assert!(
        watcher_saw.contains("Watcher stops Alice at Second Milestone"),
        "{watcher_saw}"
    );
    // Release: the schedule shifts by the hold, and the remaining leg runs whole.
    let _ = tick_at(&mut tw, T0 + 700);
    let out = run(&mut tw, watcher, "+stakeout/end");
    assert!(out.contains("You give up the watch"), "{out}");
    assert_eq!(
        loc(&tw, watcher),
        Some(west_gate),
        "the watcher walked back"
    );
    assert_eq!(loc(&tw, alice), Some(transit_room(&tw)), "back on the road");
    let j = journey_of(&tw, alice).expect("under way again");
    assert_eq!(j.state, JourneyState::UnderWay);
    let arrival = j.arrival_at().expect("arrival");
    assert_eq!(
        arrival,
        T0 + 700 + 60,
        "the last leg runs whole after the hold"
    );
    let _ = tick_at(&mut tw, T0 + 759);
    assert!(journey_of(&tw, alice).is_some(), "not yet");
    let _ = tick_at(&mut tw, T0 + 760);
    assert_eq!(loc(&tw, alice), Some(room(&tw, "East Gate")));
    // The patch is gone once nobody watches, nobody is held and nothing stands there.
    assert!(
        tw.world()
            .iter()
            .all(|o| o.name != "Second Milestone" || o.flags.contains(mush_core::Flags::GOING)),
        "the idle patch was retired"
    );
}

// ---------------------------------------------------------------------------
// C — clocks
// ---------------------------------------------------------------------------

#[test]
fn c1_a_rate_of_four_arrives_sooner_but_never_inside_the_dwell_floor() {
    let mut tw = valley();
    set_rate(&mut tw, 4);
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let _ = run(&mut tw, alice, "+travel East End");
    let j = journey_of(&tw, alice).expect("journey");
    // 60 IC seconds is 15 real at rate 4; the floor lifts every checkpoint dwell to
    // 30 real = 120 IC. The first leg has no dwell before it.
    assert_eq!(j.legs_ic, vec![60, 120, 120], "{:?}", j.legs_ic);
    let real = (60 + 120 + 120) / 4;
    assert!(real < 180, "sooner than rate 1's 180 s");
    let _ = tick_at(&mut tw, T0 + real - 1);
    assert!(journey_of(&tw, alice).is_some());
    let _ = tick_at(&mut tw, T0 + real);
    assert_eq!(loc(&tw, alice), Some(room(&tw, "East Gate")));
}

#[test]
fn c2_the_cap_holds_a_four_hour_drive_to_real_cap_s() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let listing = run(&mut tw, alice, "+travel");
    assert!(listing.contains("Long Drive"), "{listing}");
    let _ = run(&mut tw, alice, "+travel East End/car");
    let j = journey_of(&tw, alice).expect("journey");
    let total: u32 = j.legs_ic.iter().sum();
    assert!(total <= 180, "capped: {:?}", j.legs_ic);
    assert!(
        j.legs_ic.iter().skip(1).all(|l| *l >= 30),
        "floor: {:?}",
        j.legs_ic
    );
    assert_eq!(j.mode, "car");
    let _ = tick_at(&mut tw, T0 + 181);
    assert_eq!(
        loc(&tw, alice),
        Some(room(&tw, "East Gate")),
        "there within the cap"
    );
}

#[test]
fn c3_a_rate_change_mid_journey_re_anchors_and_never_strands() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let _ = run(&mut tw, alice, "+travel East End");
    let before = journey_of(&tw, alice).expect("journey");
    assert_eq!(before.departed.clock, ClockRef::WorldIc { generation: 1 });
    let _ = tick_at(&mut tw, T0 + 30);
    set_rate(&mut tw, 2);
    let _ = tick_at(&mut tw, T0 + 31);
    let after = journey_of(&tw, alice).expect("journey");
    assert_eq!(
        after.departed.clock,
        ClockRef::WorldIc { generation: 2 },
        "relabelled"
    );
    assert_eq!(after.departed.at, before.departed.at, "not re-based");
    assert_eq!(after.arrival_at(), before.arrival_at(), "no boundary moved");
    assert_eq!(after.cursor, 0);
    // 150 IC seconds remain at 2 IC/s: 75 real seconds, so arrival at T0 + 30 + 75.
    let mut cursors = vec![0];
    for t in (T0 + 32)..=(T0 + 106) {
        let _ = tick_at(&mut tw, t);
        let c = journey_of(&tw, alice).map_or(3, |j| j.cursor);
        if cursors.last() != Some(&c) {
            cursors.push(c);
        }
    }
    assert_eq!(
        cursors,
        vec![0, 1, 2, 3],
        "every checkpoint, none skipped, none stranded"
    );
    assert_eq!(loc(&tw, alice), Some(room(&tw, "East Gate")));
}

// ---------------------------------------------------------------------------
// S — travelers, subtree integrity, holds
// ---------------------------------------------------------------------------

#[test]
fn s1_a_plain_object_traverses_the_road_and_a_destroyed_one_ends_its_journey() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let parcel = thing(&mut tw, "Parcel", west_gate);
    let out = run(
        &mut tw,
        GOD,
        &format!("@atlas/journey send #{}=East End", parcel.0),
    );
    assert!(out.contains("Parcel is on its way"), "{out}");
    assert_eq!(loc(&tw, parcel), Some(transit_room(&tw)));
    let _ = tick_at(&mut tw, T0 + 61);
    assert_eq!(journey_of(&tw, parcel).map(|j| j.cursor), Some(1));
    let listing = run(&mut tw, GOD, "@atlas/journey list");
    assert!(listing.contains("Parcel"), "{listing}");
    let _ = run(&mut tw, GOD, &format!("@destroy #{}", parcel.0));
    assert!(
        journey_of(&tw, parcel).is_none(),
        "a destroyed traveler ends the journey"
    );
    let listing = run(&mut tw, GOD, "@atlas/journey list");
    assert!(!listing.contains("Parcel"), "{listing}");
}

#[test]
fn s2_the_tour_bus_carries_three_players_and_a_prop_with_one_location_each() {
    let mut tw = lot();
    let bus = room(&tw, "Studio Tour Bus");
    let stop = room(&tw, "Bus Stop (OOC)");
    let forecourt = room(&tw, "Forecourt & Bus Stop");
    let riders: Vec<ObjId> = ["Cady", "Janis", "Damian"]
        .iter()
        .map(|n| player(&mut tw, n, stop))
        .collect();
    let prop = thing(&mut tw, "Mounted Camera", bus);
    for r in &riders {
        let out = run(&mut tw, *r, "board");
        assert!(!out.contains("is not here"), "{out}");
        assert_eq!(loc(&tw, *r), Some(bus), "boarded at the OOC stop");
    }
    // The forecourt door is closed while the bus is at the OOC stop.
    let out = run(&mut tw, riders[0], "lot");
    assert!(
        out.contains("is moving") || out.contains("wait for the next stop"),
        "{out}"
    );
    assert_eq!(loc(&tw, riders[0]), Some(bus));
    // The service departs after its dwell (90 s) and runs the loop; every rider and
    // the prop have exactly one location throughout: the bus.
    let mut departed_at = None;
    let mut arrived_at = None;
    for t in (T0 + 1)..=(T0 + 600) {
        let events = tick_at(&mut tw, t);
        let saw = seen(&tw, &events, riders[0]);
        if saw.contains("departing") && departed_at.is_none() {
            departed_at = Some(t);
        }
        if saw.contains("Mind the step") {
            arrived_at = Some(t);
            break;
        }
        for r in &riders {
            assert_eq!(loc(&tw, *r), Some(bus), "rider left the bus at {t}");
        }
        assert_eq!(loc(&tw, prop), Some(bus));
    }
    let departed = departed_at.expect("the bus departed");
    let arrived = arrived_at.expect("the bus arrived");
    assert!(departed >= T0 + 90, "dwell first: {departed}");
    assert!(
        arrived - departed <= 181,
        "within the bus cap: {}",
        arrived - departed
    );
    // At the forecourt the far door opens and the near one is closed.
    let out = run(&mut tw, riders[0], "ooc");
    assert!(out.contains("is moving") || out.contains("wait"), "{out}");
    let out = run(&mut tw, riders[1], "lot");
    assert!(!out.contains("is moving"), "{out}");
    assert_eq!(loc(&tw, riders[1]), Some(forecourt), "off at the forecourt");
    assert_eq!(loc(&tw, riders[0]), Some(bus));
    assert_eq!(loc(&tw, prop), Some(bus));
    // A new passenger boards at the forecourt.
    let newcomer = player(&mut tw, "Newcomer", forecourt);
    let _ = run(&mut tw, newcomer, "board");
    assert_eq!(loc(&tw, newcomer), Some(bus));
}

#[test]
fn s3_a_passenger_boarding_at_a_held_checkpoint_rides_the_rest() {
    let mut tw = lot();
    let bus = room(&tw, "Studio Tour Bus");
    let forecourt = room(&tw, "Forecourt & Bus Stop");
    let watcher = player(&mut tw, "Watcher", forecourt);
    let out = run(&mut tw, watcher, "+stakeout Water Tower");
    assert!(out.contains("You settle in at Water Tower"), "{out}");
    let patch = room(&tw, "Water Tower");
    // Run until the bus is held at the tower.
    let mut held = false;
    for t in (T0 + 1)..=(T0 + 400) {
        let _ = tick_at(&mut tw, t);
        if journey_of(&tw, bus).is_some_and(|j| matches!(j.state, JourneyState::Held { .. })) {
            held = true;
            break;
        }
    }
    assert!(held, "the bus was held at the watched tower");
    // The doors open onto the patch: the watcher boards.
    let out = run(&mut tw, watcher, "board");
    assert!(!out.contains("is not here"), "{out}");
    assert_eq!(loc(&tw, watcher), Some(bus));
    let now = tw.world().now();
    // Their watch ends (they are no longer in the patch), the bus is released and
    // arrives with them aboard.
    let mut arrived = false;
    for t in (now + 1)..=(now + 400) {
        let _ = tick_at(&mut tw, t);
        if journey_of(&tw, bus).is_none() {
            arrived = true;
            break;
        }
        assert_eq!(loc(&tw, watcher), Some(bus));
    }
    assert!(arrived, "the bus arrived");
    assert!(
        atlas(&tw).travel.watches.is_empty(),
        "the watch ended when the watcher boarded"
    );
    let _ = run(&mut tw, watcher, "lot");
    assert_eq!(
        loc(&tw, watcher),
        Some(forecourt),
        "rode the rest and got off"
    );
    assert!(
        tw.world()
            .get(patch)
            .is_none_or(|o| o.flags.contains(mush_core::Flags::GOING)),
        "the patch was retired"
    );
}

#[test]
fn s7_a_passenger_who_steps_off_at_a_held_checkpoint_holds_the_road_and_can_walk_back() {
    let mut tw = lot();
    let bus = room(&tw, "Studio Tour Bus");
    let stop = room(&tw, "Bus Stop (OOC)");
    let forecourt = room(&tw, "Forecourt & Bus Stop");
    let watcher = player(&mut tw, "Watcher", forecourt);
    let rider = player(&mut tw, "Rider", stop);
    let _ = run(&mut tw, rider, "board");
    assert_eq!(loc(&tw, rider), Some(bus));
    let _ = run(&mut tw, watcher, "+stakeout Water Tower");
    let patch = room(&tw, "Water Tower");
    let mut held = false;
    for t in (T0 + 1)..=(T0 + 400) {
        let _ = tick_at(&mut tw, t);
        if journey_of(&tw, bus).is_some_and(|j| matches!(j.state, JourneyState::Held { .. })) {
            held = true;
            break;
        }
    }
    assert!(held);
    // The rider steps off; the watcher gives up and walks home; the bus stays held,
    // because the rider standing in the road is a watcher too.
    // ("off" is also the two stops' door alias; the patch door answers to "out".)
    let out = run(&mut tw, rider, "out");
    assert_eq!(loc(&tw, rider), Some(patch), "{out}");
    let _ = run(&mut tw, watcher, "+stakeout/end");
    assert_eq!(loc(&tw, watcher), Some(forecourt));
    let now = tw.world().now();
    let _ = tick_at(&mut tw, now + 1);
    assert!(
        journey_of(&tw, bus).is_some_and(|j| matches!(j.state, JourneyState::Held { .. })),
        "still held by the rider in the road: {:?} / watches {:?} / rider at {:?} patch {:?}",
        journey_of(&tw, bus).map(|j| j.state),
        atlas(&tw).travel.watches,
        loc(&tw, rider),
        patch
    );
    // The rider walks back to the road's first end; the bus goes on and the patch goes.
    let out = run(&mut tw, rider, "+stakeout/end");
    assert!(out.contains("give up the watch"), "{out}");
    assert_eq!(
        loc(&tw, rider),
        Some(stop),
        "back at the OOC stop, the road's first end"
    );
    let now = tw.world().now();
    let _ = tick_at(&mut tw, now + 1);
    assert!(
        journey_of(&tw, bus).is_some_and(|j| j.state == JourneyState::UnderWay),
        "released"
    );
    let mut arrived = false;
    for t in (now + 2)..=(now + 400) {
        let _ = tick_at(&mut tw, t);
        if journey_of(&tw, bus).is_none() {
            arrived = true;
            break;
        }
    }
    assert!(arrived);
    assert!(
        tw.world()
            .get(patch)
            .is_none_or(|o| o.flags.contains(mush_core::Flags::GOING)),
        "the patch was retired"
    );
}

#[test]
fn s4_cancel_leaves_the_traveler_at_its_last_checkpoint_and_the_road_offers_both_ends() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let _ = run(&mut tw, alice, "+travel East End");
    // Before the first checkpoint: cancel turns back to the gate.
    let out = run(&mut tw, alice, "+travel/cancel");
    assert!(out.contains("Your journey ends"), "{out}");
    assert_eq!(loc(&tw, alice), Some(west_gate), "turned back");
    // Past a checkpoint: cancel stops on the road, at that checkpoint.
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = tick_at(&mut tw, T0 + 61);
    let out = run(&mut tw, alice, "+travel/cancel");
    assert!(out.contains("at First Milestone"), "{out}");
    assert_eq!(
        loc(&tw, alice),
        Some(transit_room(&tw)),
        "stopped on the road"
    );
    let status = run(&mut tw, alice, "+travel/status");
    assert!(status.contains("stopped on the Valley Road"), "{status}");
    let ends = run(&mut tw, alice, "+travel");
    assert!(
        ends.contains("West Gate") && ends.contains("East Gate"),
        "{ends}"
    );
    // Going on: two legs remain, from the first milestone.
    let out = run(&mut tw, alice, "+travel East Gate");
    assert!(out.contains("You set off"), "{out}");
    let j = journey_of(&tw, alice).expect("journey");
    assert_eq!(j.legs_ic.len(), 2);
    assert_eq!(j.nodes.len(), 3);
    assert!(matches!(j.nodes.first(), Some(Node::Checkpoint { .. })));
    let now = tw.world().now();
    let _ = tick_at(&mut tw, now + 120);
    assert_eq!(loc(&tw, alice), Some(room(&tw, "East Gate")));
}

#[test]
fn s5_a_restart_resumes_from_the_cursor() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = tick_at(&mut tw, T0 + 61);
    assert_eq!(journey_of(&tw, alice).map(|j| j.cursor), Some(1));
    reboot(&mut tw);
    let j = journey_of(&tw, alice).expect("the journey came back through its wire");
    assert_eq!(j.cursor, 1);
    assert_eq!(loc(&tw, alice), Some(transit_room(&tw)));
    // It goes on at the same stamps: arrival at T0 + 180, not a second later.
    let _ = tick_at(&mut tw, T0 + 179);
    assert!(journey_of(&tw, alice).is_some());
    let _ = tick_at(&mut tw, T0 + 180);
    assert_eq!(loc(&tw, alice), Some(room(&tw, "East Gate")));
}

#[test]
fn s6_staff_hold_and_release_and_a_traveler_under_way_cannot_walk_off_the_road() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = tick_at(&mut tw, T0 + 61);
    let out = run(&mut tw, GOD, "@atlas/journey hold Alice");
    assert!(out.contains("held"), "{out}");
    assert_eq!(
        loc(&tw, alice),
        Some(room(&tw, "First Milestone")),
        "held at the milestone's patch"
    );
    let out = run(&mut tw, GOD, "@atlas/journey show Alice");
    assert!(
        out.contains("Held") && out.contains("First Milestone"),
        "{out}"
    );
    let _ = tick_at(&mut tw, T0 + 100);
    let out = run(&mut tw, GOD, "@atlas/journey release Alice");
    assert!(out.contains("released"), "{out}");
    assert_eq!(loc(&tw, alice), Some(transit_room(&tw)));
    // The gate: no exit and no teleport moves a traveler off the road.
    let out = run(
        &mut tw,
        GOD,
        &format!("@teleport #{}=#{}", alice.0, west_gate.0),
    );
    assert!(
        out.contains("on your way") || loc(&tw, alice) == Some(transit_room(&tw)),
        "{out}"
    );
    assert_eq!(loc(&tw, alice), Some(transit_room(&tw)));
    let out = run(&mut tw, GOD, "@atlas/journey abort Alice testing");
    assert!(out.contains("ended"), "{out}");
    assert!(journey_of(&tw, alice).is_none());
}

#[test]
fn s8_intercept_holds_a_vehicle_at_the_stop_and_release_lets_it_go() {
    let mut tw = lot();
    let bus = room(&tw, "Studio Tour Bus");
    let stop = room(&tw, "Bus Stop (OOC)");
    let blocker = player(&mut tw, "Blocker", stop);
    let out = run(&mut tw, blocker, "+intercept bus");
    assert!(out.contains("You hold the Studio Tour Bus here"), "{out}");
    // Well past the dwell: the bus stays.
    let _ = tick_at(&mut tw, T0 + 300);
    assert!(
        journey_of(&tw, bus).is_none(),
        "held at the stop, not departed"
    );
    let listing = run(&mut tw, GOD, "@atlas/journey list");
    assert!(listing.contains("held by Blocker"), "{listing}");
    let out = run(&mut tw, blocker, "+intercept/release bus");
    assert!(out.contains("You let the Studio Tour Bus go"), "{out}");
    let _ = tick_at(&mut tw, T0 + 301);
    assert!(journey_of(&tw, bus).is_some(), "departed once released");
    // Aboard, the status and the look name the next stop.
    let rider = player(&mut tw, "Rider", stop);
    let out = run(&mut tw, rider, "board");
    assert!(out.contains("is not here"), "the bus has gone: {out}");
    let status = run(&mut tw, blocker, "+travel/status");
    assert!(status.contains("not traveling"), "{status}");
    let show = run(&mut tw, GOD, "@atlas/journey show bus");
    assert!(
        show.contains("Security Gate") && show.contains("Water Tower"),
        "{show}"
    );
    assert!(show.contains("Carrier"), "{show}");
}

#[test]
fn s9_stakeout_lists_what_a_road_out_of_here_passes() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let out = run(&mut tw, alice, "+stakeout");
    assert!(
        out.contains("First Milestone") && out.contains("Second Milestone"),
        "{out}"
    );
    assert!(out.contains("Valley Road"), "{out}");
    assert!(
        !out.contains("The Ford"),
        "a hidden road's checkpoints are not offered: {out}"
    );
    let out = run(&mut tw, alice, "+stakeout Nowhere");
    assert!(out.contains("No checkpoint called"), "{out}");
    let _ = run(&mut tw, alice, "+stakeout First Milestone");
    // From the patch there is no road out: the road is what passes here.
    let out = run(&mut tw, alice, "+travel East End");
    assert!(out.contains("no way"), "{out}");
}

/// The region at version 2: the Valley Road's last leg is longer, so the road's
/// record is updated (its revision moves up) under any journey along it.
fn region_v2() -> String {
    let mut doc: Value = serde_json::from_str(&region_pack()).expect("the region parses");
    doc["manifest"]["version"] = json!(2);
    doc["entries"]["connection.road"]["def"]["legs"][2]["base_s"] = json!(90);
    signed(doc)
}

/// Doc 18 cut IC1 moved this lens here from `tacsim/tests/s9_corridor.rs`, whose
/// copy flew a corridor by atlas `+travel` (the path Q-18-6 removes): a journey
/// carries the revision of the way it set off on, and a re-applied way ends it
/// where it stands (`travel.rs` "the way changed under it").
#[test]
fn s10_a_journey_under_way_ends_where_it_stands_when_its_road_is_reapplied() {
    let mut tw = TestWorld::with_modules(modules_shelved(
        vec![region_pack(), west(), east(), hollow()],
        vec![region_v2()],
    ));
    tw.set_now(T0);
    let _ = tw.fire_due(T0 * 1000);
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let out = run(&mut tw, alice, "+travel East End");
    assert!(out.contains("You set off"), "{out}");
    let revision_of = |tw: &TestWorld| {
        atlas(tw)
            .records
            .connections
            .iter()
            .find(|(k, _)| {
                k.pack.as_str() == "region.test" && k.entry.as_str() == "connection.road"
            })
            .map(|(_, c)| c.revision)
    };
    let before = revision_of(&tw).expect("the road is applied");
    assert_eq!(
        journey_of(&tw, alice).map(|j| j.applied_revision),
        Some(before)
    );
    // Past the first checkpoint, on the road.
    let _ = tick_at(&mut tw, T0 + 61);
    assert_eq!(journey_of(&tw, alice).map(|j| j.cursor), Some(1));

    // The road is re-applied under the journey.
    let events = tw.run(GOD, "@atlas/pack plan region.test");
    let planned = seen(&tw, &events, GOD);
    let fingerprint = planned
        .lines()
        .find_map(|l| l.trim().strip_prefix("fingerprint "))
        .and_then(|rest| rest.split_whitespace().next())
        .unwrap_or_else(|| panic!("no fingerprint in:\n{planned}"))
        .to_string();
    let applied = run(&mut tw, GOD, &format!("@atlas/pack apply {fingerprint}"));
    assert!(applied.contains("Applied"), "{planned}\n{applied}");
    assert!(
        revision_of(&tw).is_some_and(|r| r > before),
        "the re-applied road's revision moved up"
    );

    // The next tick ends the journey where it stands: on the road, at the
    // checkpoint it last passed, and says why.
    let events = tick_at(&mut tw, T0 + 62);
    let told = seen(&tw, &events, alice);
    assert!(
        told.contains("Your journey ends at First Milestone (the way changed under it)."),
        "{told}"
    );
    assert!(journey_of(&tw, alice).is_none(), "the journey is retired");
    assert_eq!(
        loc(&tw, alice),
        Some(transit_room(&tw)),
        "stopped on the road"
    );
    // And no later tick walks it on along the stale route.
    let _ = tick_at(&mut tw, T0 + 400);
    assert_eq!(loc(&tw, alice), Some(transit_room(&tw)));
}

// ---------------------------------------------------------------------------
// Portals
// ---------------------------------------------------------------------------

#[test]
fn p1_the_farm_road_is_a_timed_portal_and_a_short_door_stays_instant() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let farm = room(&tw, "Farmhouse");
    let shed = room(&tw, "Shed");
    let alice = player(&mut tw, "Alice", west_gate);
    // The short door: instant.
    let _ = run(&mut tw, alice, "shed");
    assert_eq!(loc(&tw, alice), Some(shed));
    let _ = run(&mut tw, alice, "gate");
    assert_eq!(loc(&tw, alice), Some(west_gate));
    // The farm road: a departure, not a step. 420 m on foot at 1.4 m/s = 300 s IC,
    // capped to 180 real at rate 1.
    let out = run(&mut tw, alice, "farm");
    assert!(out.contains("You set off along Farm Road by foot"), "{out}");
    assert_eq!(
        loc(&tw, alice),
        Some(west_gate),
        "still here until the tick"
    );
    let _ = tick_at(&mut tw, T0 + 1);
    let j = journey_of(&tw, alice).expect("the tick departed");
    assert_eq!(loc(&tw, alice), Some(room(&tw, "Farm Road, on the way")));
    assert_eq!(j.legs_ic.len(), 1);
    assert!(j.legs_ic[0] <= 180, "{:?}", j.legs_ic);
    let arrival = j.arrival_at().expect("arrival");
    let _ = tick_at(&mut tw, arrival - 1);
    assert!(journey_of(&tw, alice).is_some());
    let _ = tick_at(&mut tw, arrival);
    assert_eq!(loc(&tw, alice), Some(farm));
    // And back: the same portal the other way.
    let _ = run(&mut tw, alice, "south");
    let _ = tick_at(&mut tw, arrival + 1);
    let j = journey_of(&tw, alice).expect("back on the road");
    assert_eq!(j.destination(), Some(west_gate));
}

// ---------------------------------------------------------------------------
// K — knowledge
// ---------------------------------------------------------------------------

#[test]
fn k1_travel_lists_only_known_places() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let hollow_room = room(&tw, "The Hollow");
    let alice = player(&mut tw, "Alice", west_gate);
    let listing = run(&mut tw, alice, "+travel");
    assert!(listing.contains("East End"), "{listing}");
    assert!(
        !listing.contains("Hollow"),
        "a hidden road is not offered: {listing}"
    );
    let out = run(&mut tw, alice, "+travel The Hollow");
    assert!(out.contains("You know no way"), "{out}");
    // Staff see everything.
    let staff = run(
        &mut tw,
        GOD,
        &format!("@teleport #{}=#{}", GOD.0, west_gate.0),
    );
    let _ = staff;
    let listing = run(&mut tw, GOD, "+travel");
    assert!(listing.contains("Hollow"), "{listing}");
    // Visiting the hollow teaches it (staff take her there: a visit is a visit).
    let _ = run(
        &mut tw,
        GOD,
        &format!("@teleport #{}=#{}", alice.0, hollow_room.0),
    );
    assert_eq!(loc(&tw, alice), Some(hollow_room));
    let _ = run(
        &mut tw,
        GOD,
        &format!("@teleport #{}=#{}", alice.0, west_gate.0),
    );
    assert_eq!(loc(&tw, alice), Some(west_gate));
    let listing = run(&mut tw, alice, "+travel");
    assert!(listing.contains("Hollow"), "known now: {listing}");
    let out = run(&mut tw, alice, "+travel Hollow");
    assert!(
        out.contains("You set off along the Smugglers' Path"),
        "{out}"
    );
}

#[test]
fn dt_self_loop_exit_still_teaches_its_neighborhood() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let actor = player(&mut tw, "Loop Walker", west_gate);
    let exit = tw
        .world_mut()
        .create(ObjKind::Exit, "circle", GOD, Some(west_gate))
        .expect("self-loop exit");
    tw.world_mut()
        .link_exit(exit, Some(west_gate))
        .expect("self-loop destination");
    let _ = tw.take_module_ops();
    tw.run(actor, "circle");
    assert_eq!(loc(&tw, actor), Some(west_gate));
    let planned = tw
        .world()
        .module_state::<AtlasState>()
        .expect("Atlas")
        .travel
        .known
        .get(&actor)
        .cloned()
        .expect("self-loop discovers the place");
    let key = format!("known:{}", actor.0);
    let writes: Vec<_> = tw
        .take_module_ops()
        .into_iter()
        .filter_map(|op| {
            if op.ns.as_str() != "atlas" {
                return None;
            }
            match op.op {
                ModuleWrite::JsonSet {
                    key: written,
                    value,
                } if written.as_str() == key => Some(value),
                _ => None,
            }
        })
        .collect();
    assert_eq!(writes, vec![serde_json::json!({ "places": planned })]);
}

#[test]
fn k2_intercept_reveals_no_destination_and_no_route() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let east_gate = room(&tw, "East Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let bob = player(&mut tw, "Bob", west_gate);
    let carol = player(&mut tw, "Carol", east_gate);
    let hollow_room = room(&tw, "The Hollow");
    let dave = player(&mut tw, "Dave", hollow_room);
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = run(&mut tw, bob, "+travel East End");
    // Carol, where they are going, and Dave, where they are not, get the same words.
    let at_dest = run(&mut tw, carol, "+intercept Alice");
    let elsewhere = run(&mut tw, dave, "+intercept Bob");
    assert_eq!(
        at_dest.replace("Alice", "X"),
        elsewhere.replace("Bob", "X"),
        "an intercept confirms nothing about the route"
    );
    assert!(!at_dest.contains("East"), "{at_dest}");
    // Alice's own status names the road and the next milestone, never Bob's; a
    // stranger's look at the road sees no destination.
    let status = run(&mut tw, alice, "+travel/status");
    assert!(
        status.contains("Valley Road") && status.contains("First Milestone"),
        "{status}"
    );
    // Carol's intercept lands when Alice arrives: Alice is held at the East Gate.
    let _ = tick_at(&mut tw, T0 + 400);
    assert_eq!(loc(&tw, alice), Some(east_gate));
    assert!(
        journey_of(&tw, alice).is_none(),
        "arrival is arrival; the hold was at the room"
    );
    // Bob's journey was never touched by Dave.
    assert_eq!(loc(&tw, bob), Some(east_gate));
}

#[test]
fn k3_two_travelers_at_different_points_of_one_road_do_not_see_each_other() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let bob = player(&mut tw, "Bob", west_gate);
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = tick_at(&mut tw, T0 + 61);
    let _ = run(&mut tw, bob, "+travel East End");
    assert_eq!(loc(&tw, alice), loc(&tw, bob), "one transit room");
    assert_ne!(
        journey_of(&tw, alice).map(|j| j.cursor),
        journey_of(&tw, bob).map(|j| j.cursor)
    );
    assert!(!can_see(&tw, alice, bob), "a mile apart on the same road");
    let _ = tick_at(&mut tw, T0 + 122);
    assert_eq!(journey_of(&tw, bob).map(|j| j.cursor), Some(1));
    assert_eq!(journey_of(&tw, alice).map(|j| j.cursor), Some(2));
    assert!(!can_see(&tw, alice, bob));
}

/// Who sees whom at the moment when a move is told: the mover, somebody else there, and whether either
/// sees the other.
#[derive(Clone, Default)]
struct SeenAtMove(std::sync::Arc<std::sync::Mutex<Vec<(ObjId, ObjId, bool)>>>);

impl GameModule for SeenAtMove {
    fn name(&self) -> &'static str {
        "seen_at_move"
    }

    fn register(
        &mut self,
        reg: &mut mush_core::module::Registrar<'_>,
    ) -> Result<(), mush_core::module::ModError> {
        let seen = self.0.clone();
        let observer = move |ctx: &mut mush_core::Ctx<'_>, event: &mush_core::WorldEvent| {
            let mush_core::WorldEvent::Moved { who, to, .. } = event else {
                return;
            };
            for other in ctx.w.contents_of(*to).to_vec() {
                let sees = ctx.can_perceive(other, *who) || ctx.can_perceive(*who, other);
                seen.lock().expect("lock").push((*who, other, sees));
            }
        };
        reg.subscribe_moved("seen_at_move", 1, std::sync::Arc::new(observer))?;
        Ok(())
    }
}

/// A feed that tells who is in a room reads it when a move is told. The journey is on record by then.
#[test]
fn k3_a_traveler_who_sets_out_is_hidden_from_those_further_on_at_once() {
    let seen = SeenAtMove::default();
    let mut mods = modules(vec![region_pack(), west(), east(), hollow()]);
    mods.insert(0, Box::new(seen.clone()));
    let mut tw = TestWorld::with_modules(mods);
    tw.set_now(T0);
    let _ = tw.fire_due(T0 * 1000);
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let bob = player(&mut tw, "Bob", west_gate);
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = tick_at(&mut tw, T0 + 61);
    let _ = run(&mut tw, bob, "+travel East End");
    assert_eq!(loc(&tw, alice), loc(&tw, bob), "one transit room");
    let seen = seen.0.lock().expect("lock");
    assert!(seen.contains(&(bob, alice, false)), "{seen:?}");
}

#[test]
fn k4_a_disconnect_leaves_the_traveler_where_it_is() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = tick_at(&mut tw, T0 + 61);
    disconnect(&mut tw, alice);
    assert!(journey_of(&tw, alice).is_none(), "the journey ended");
    assert_eq!(
        loc(&tw, alice),
        Some(transit_room(&tw)),
        "on the road, at the milestone"
    );
    let _ = tick_at(&mut tw, T0 + 400);
    assert_eq!(loc(&tw, alice), Some(transit_room(&tw)), "and stays there");
}

/// CRIT-17: a passenger aboard a moving service vehicle MUST NOT be able to
/// `+stakeout` (teleporting off the moving vehicle to a road patch) or list
/// checkpoints while the vehicle is under way.
#[test]
fn crit17_moving_vehicle_passenger_cannot_stakeout() {
    let mut tw = lot();
    let bus = room(&tw, "Studio Tour Bus");
    let stop = room(&tw, "Bus Stop (OOC)");
    let rider = player(&mut tw, "Rider", stop);
    let _ = run(&mut tw, rider, "board");
    assert_eq!(loc(&tw, rider), Some(bus));

    // Advance until the bus departs and is UnderWay.
    let mut departed = false;
    for t in (T0 + 1)..=(T0 + 200) {
        let _ = tick_at(&mut tw, t);
        if journey_of(&tw, bus).is_some_and(|j| j.state == JourneyState::UnderWay) {
            departed = true;
            break;
        }
    }
    assert!(departed, "the bus departed");

    let list = run(&mut tw, rider, "+stakeout");
    assert!(
        list.contains("under way") || list.contains("No road"),
        "moving vehicle passenger must not be offered stakeout checkpoints: {list}"
    );
    let attempt = run(&mut tw, rider, "+stakeout Water Tower");
    assert!(
        attempt.contains("under way"),
        "moving vehicle passenger must be refused +stakeout: {attempt}"
    );
    assert_eq!(
        loc(&tw, rider),
        Some(bus),
        "rider stayed aboard the moving bus"
    );
    assert!(
        !atlas(&tw).travel.watches.contains_key(&rider),
        "no watch was registered"
    );
}

#[derive(Clone, Default)]
struct TravelVetoState {
    blocked_actor: std::sync::Arc<std::sync::Mutex<Option<ObjId>>>,
    blocked_dest: std::sync::Arc<std::sync::Mutex<Option<ObjId>>>,
}

impl mush_core::module::EventHook for TravelVetoState {
    fn move_attempt(
        &self,
        _ctx: &mush_core::module::HookReadContext<'_>,
        actor: ObjId,
        _exit: Option<ObjId>,
        dest: ObjId,
    ) -> Result<(), mush_proto::RichText> {
        if *self.blocked_actor.lock().expect("lock") == Some(actor) {
            return Err(mush_proto::RichText::plain("You are held fast."));
        }
        if *self.blocked_dest.lock().expect("lock") == Some(dest) {
            return Err(mush_proto::RichText::plain("That destination is warded."));
        }
        Ok(())
    }
}

struct TravelVetoModule(TravelVetoState);

impl GameModule for TravelVetoModule {
    fn name(&self) -> &'static str {
        "travel_veto"
    }

    fn register(
        &mut self,
        reg: &mut mush_core::module::Registrar<'_>,
    ) -> Result<(), mush_core::module::ModError> {
        reg.hook(
            mush_core::module::HookPoint::MoveAttempt,
            std::sync::Arc::new(self.0.clone()),
        );
        Ok(())
    }
}

/// CRIT-17: `+travel` departure/arrival and `+stakeout` / `+stakeout/end` MUST
/// consult `MoveAttempt` hooks rather than calling raw `World::move_to`.
#[test]
fn crit17_travel_and_stakeout_relocations_obey_move_attempt_hooks() {
    let veto = TravelVetoState::default();
    let mut mods = modules(vec![region_pack(), west(), east(), hollow()]);
    mods.insert(0, Box::new(TravelVetoModule(veto.clone())));
    let mut tw = TestWorld::with_modules(mods);
    tw.set_now(T0);
    let _ = tw.fire_due(T0 * 1000);

    let west_gate = room(&tw, "West Gate");
    let east_gate = room(&tw, "East Gate");
    let alice = player(&mut tw, "Alice", west_gate);

    // 1. Frozen/vetoed actor cannot escape via +stakeout or +travel.
    let _ = tw.take_module_ops();
    *veto.blocked_actor.lock().expect("lock") = Some(alice);
    let out = run(&mut tw, alice, "+stakeout First Milestone");
    assert!(
        out.contains("held fast"),
        "stakeout blocked by MoveAttempt: {out}"
    );
    assert_eq!(loc(&tw, alice), Some(west_gate));
    assert!(!atlas(&tw).travel.watches.contains_key(&alice));

    let out = run(&mut tw, alice, "+travel East End");
    assert!(
        out.contains("held fast"),
        "travel depart blocked by MoveAttempt: {out}"
    );
    assert_eq!(loc(&tw, alice), Some(west_gate));
    assert!(journey_of(&tw, alice).is_none());
    // The room at the checkpoint is gone again and the one of the road stands, and both are written,
    // though each command was refused.
    let documents = tw.take_module_ops().into_iter().map(|op| match op.op {
        ModuleWrite::JsonSet { key, .. } => (key, true),
        ModuleWrite::Del { key } => (key, false),
        ModuleWrite::StreamAppend { .. } => panic!("the atlas appends nothing"),
    });
    let documents: std::collections::BTreeMap<_, _> = documents.collect();
    let of = |kind: &str| {
        let mut all = documents.iter();
        all.find(|(key, _)| key.starts_with(kind))
            .map(|(_, stands)| *stands)
    };
    assert_eq!((of("patch:"), of("transit:")), (Some(false), Some(true)));

    // 2. Unfreeze actor, start stakeout, then freeze at patch -> +stakeout/end blocked.
    *veto.blocked_actor.lock().expect("lock") = None;
    let _ = run(&mut tw, alice, "+stakeout First Milestone");
    let patch = loc(&tw, alice).expect("in patch");
    assert_ne!(patch, west_gate);
    *veto.blocked_actor.lock().expect("lock") = Some(alice);
    let out = run(&mut tw, alice, "+stakeout/end");
    assert!(
        out.contains("held fast"),
        "stakeout/end blocked by MoveAttempt: {out}"
    );
    assert_eq!(loc(&tw, alice), Some(patch), "watcher stayed in patch");
    assert!(
        atlas(&tw).travel.watches.contains_key(&alice),
        "watch preserved when return move is vetoed"
    );

    // Unfreeze and cleanly end watch.
    *veto.blocked_actor.lock().expect("lock") = None;
    let _ = run(&mut tw, alice, "+stakeout/end");
    assert_eq!(loc(&tw, alice), Some(west_gate));

    // 3. Destination warded BEFORE departure blocks +travel immediately.
    *veto.blocked_dest.lock().expect("lock") = Some(east_gate);
    let out = run(&mut tw, alice, "+travel East End");
    assert!(
        out.contains("warded"),
        "warded destination blocks +travel departure: {out}"
    );
    assert_eq!(loc(&tw, alice), Some(west_gate));
    assert!(journey_of(&tw, alice).is_none());

    // 4. Destination warded WHILE EN ROUTE aborts arrival instead of bypassing hook.
    *veto.blocked_dest.lock().expect("lock") = None;
    let _ = run(&mut tw, alice, "+travel East End");
    assert!(journey_of(&tw, alice).is_some(), "departed normally");
    *veto.blocked_dest.lock().expect("lock") = Some(east_gate);
    let _ = tick_at(&mut tw, T0 + 400);
    assert_ne!(
        loc(&tw, alice),
        Some(east_gate),
        "arrival into newly-warded room must be blocked by MoveAttempt hook"
    );
    assert!(
        journey_of(&tw, alice).is_none(),
        "aborted cleanly when arrival was vetoed"
    );
}

/// HIGH-38: `service.held_by` and `HoldReason::Intercept` holds clear when the
/// holder leaves, disconnects, or is destroyed, expire after
/// `MAX_INTERCEPT_HOLD_REAL_S` without allowing TTL reset, and can be
/// overridden by staff (`@atlas/journey release` and `+intercept/release`).
#[test]
fn high38_service_and_intercept_holds_clear_on_leave_disconnect_destroy_ttl_and_staff_override() {
    // 1. Holder walks away from the stop -> hold clears immediately, bus departs.
    {
        let mut tw = lot();
        let bus = room(&tw, "Studio Tour Bus");
        let stop = room(&tw, "Bus Stop (OOC)");
        let backlot = room(&tw, "Backlot");
        let blocker = player(&mut tw, "Blocker", stop);
        let out = run(&mut tw, blocker, "+intercept bus");
        assert!(out.contains("You hold the Studio Tour Bus here"), "{out}");

        // Move blocker away via real @teleport (emits WorldEvent::Moved).
        let _ = run(
            &mut tw,
            GOD,
            &format!("@teleport #{}=#{}", blocker.0, backlot.0),
        );
        assert!(
            atlas(&tw)
                .travel
                .services
                .values()
                .all(|s| s.held_by.is_none()),
            "leaving the stop must clear service.held_by"
        );
        let _ = tick_at(&mut tw, T0 + 300);
        assert!(
            journey_of(&tw, bus).is_some(),
            "bus departed after holder left the stop"
        );
    }

    // 2. Holder disconnects -> hold clears immediately, bus departs.
    {
        let mut tw = lot();
        let bus = room(&tw, "Studio Tour Bus");
        let stop = room(&tw, "Bus Stop (OOC)");
        let blocker = player(&mut tw, "Blocker", stop);
        let _ = run(&mut tw, blocker, "+intercept bus");
        disconnect(&mut tw, blocker);
        assert!(
            atlas(&tw)
                .travel
                .services
                .values()
                .all(|s| s.held_by.is_none()),
            "disconnecting must clear service.held_by"
        );
        let _ = tick_at(&mut tw, T0 + 300);
        assert!(
            journey_of(&tw, bus).is_some(),
            "bus departed after holder disconnected"
        );
    }

    // 3. Holder is destroyed -> hold clears immediately, bus departs.
    {
        let mut tw = lot();
        let bus = room(&tw, "Studio Tour Bus");
        let stop = room(&tw, "Bus Stop (OOC)");
        let blocker = tw
            .world_mut()
            .create(ObjKind::Npc, "BlockerNpc", GOD, Some(stop))
            .expect("npc");
        let _ = run(&mut tw, blocker, "+intercept bus");
        let _ = run(&mut tw, GOD, &format!("@destroy #{}", blocker.0));
        assert!(
            atlas(&tw)
                .travel
                .services
                .values()
                .all(|s| s.held_by.is_none()),
            "destroying holder must clear service.held_by"
        );
        let _ = tick_at(&mut tw, T0 + 300);
        assert!(
            journey_of(&tw, bus).is_some(),
            "bus departed after holder was destroyed"
        );
    }

    // 4. TTL expiry + cannot reset TTL by re-running `+intercept bus`.
    {
        let mut tw = lot();
        let bus = room(&tw, "Studio Tour Bus");
        let stop = room(&tw, "Bus Stop (OOC)");
        let blocker = player(&mut tw, "Blocker", stop);
        let _ = run(&mut tw, blocker, "+intercept bus");
        // Re-running `+intercept bus` at T0 + 200 must be refused so TTL is not reset.
        let _ = tick_at(&mut tw, T0 + 200);
        let retry = run(&mut tw, blocker, "+intercept bus");
        assert!(retry.contains("already holding"), "{retry}");
        // Still held at T0 + 300.
        let _ = tick_at(&mut tw, T0 + 300);
        assert!(journey_of(&tw, bus).is_none());
        // Released automatically at TTL (T0 + MAX_INTERCEPT_HOLD_REAL_S).
        let _ = tick_at(&mut tw, T0 + mush_atlas::MAX_INTERCEPT_HOLD_REAL_S);
        assert!(
            atlas(&tw)
                .travel
                .services
                .values()
                .all(|s| s.held_by.is_none()),
            "TTL must clear service.held_by"
        );
        assert!(
            journey_of(&tw, bus).is_some(),
            "bus departed once TTL expired"
        );
    }

    // 5. Staff override via `@atlas/journey release bus` (and grace window prevents instant re-hold).
    {
        let mut tw = lot();
        let bus = room(&tw, "Studio Tour Bus");
        let stop = room(&tw, "Bus Stop (OOC)");
        let blocker = player(&mut tw, "Blocker", stop);
        let _ = run(&mut tw, blocker, "+intercept bus");
        // Non-staff bystander cannot release blocker's hold.
        let bystander = player(&mut tw, "Bystander", stop);
        let refused = run(&mut tw, bystander, "+intercept/release bus");
        assert!(refused.contains("not the one holding"), "{refused}");
        // Staff can release standing vehicle via `@atlas/journey release`.
        let released = run(&mut tw, GOD, "@atlas/journey release bus");
        assert!(released.contains("released"), "{released}");
        assert!(
            atlas(&tw)
                .travel
                .services
                .values()
                .all(|s| s.held_by.is_none())
        );
        // Immediate re-intercept by blocker during RESUME_GRACE_S is refused.
        let rehold = run(&mut tw, blocker, "+intercept bus");
        assert!(rehold.contains("try again"), "{rehold}");
        let _ = tick_at(&mut tw, T0 + 300);
        assert!(
            journey_of(&tw, bus).is_some(),
            "bus departed after staff override"
        );
    }

    // 6. En-route `HoldReason::Intercept` clears when interceptor disconnects or TTL expires.
    {
        let mut tw = valley();
        let west_gate = room(&tw, "West Gate");
        let east_gate = room(&tw, "East Gate");
        let alice = player(&mut tw, "Alice", west_gate);
        let carol = player(&mut tw, "Carol", east_gate);
        let _ = run(&mut tw, alice, "+travel East End");
        let _ = run(&mut tw, carol, "+stakeout First Milestone");
        let _ = run(&mut tw, carol, "+intercept Alice");
        let _ = tick_at(&mut tw, T0 + 70);
        assert!(
            matches!(
                journey_of(&tw, alice).map(|j| j.state),
                Some(mush_atlas::JourneyState::Held {
                    by: mush_atlas::HoldReason::Intercept { .. },
                    ..
                })
            ),
            "Alice should be held by Carol's intercept"
        );
        // Carol disconnects -> intercept hold releases automatically!
        disconnect(&mut tw, carol);
        assert!(
            matches!(
                journey_of(&tw, alice).map(|j| j.state),
                Some(mush_atlas::JourneyState::UnderWay)
            ),
            "disconnecting interceptor must release HoldReason::Intercept"
        );
    }
}

#[test]
fn intercept_does_not_act_as_travel_status_or_dark_actor_oracle() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let east_gate = room(&tw, "East Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let _bob = player(&mut tw, "Bob", west_gate);
    let shadow = player(&mut tw, "Shadow", west_gate);
    tw.world_mut()
        .set_flag(shadow, mush_core::Flags::DARK, true)
        .expect("dark");
    let carol = player(&mut tw, "Carol", east_gate);

    // Only Alice is traveling; Bob is sitting still at West Gate.
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = run(&mut tw, shadow, "+travel East End");

    // Carol gets the exact same answer whether the target is traveling or stationary.
    let traveling = run(&mut tw, carol, "+intercept Alice");
    let stationary = run(&mut tw, carol, "+intercept Bob");
    assert_eq!(
        traveling.replace("Alice", "X"),
        stationary.replace("Bob", "X"),
        "+intercept must not distinguish traveling from stationary characters"
    );

    // `+intercept/release` on someone Carol is not waiting for gives the same answer
    // whether Alice is traveling or not (remember Carol's second `+intercept Bob` replaced
    // her pending watch on Alice).
    let rel_traveling = run(&mut tw, carol, "+intercept/release Alice");
    // Cancel Bob's watch first, then test releasing Bob when stationary.
    let _ = run(&mut tw, carol, "+intercept/release Bob");
    let rel_stationary = run(&mut tw, carol, "+intercept/release Bob");
    assert_eq!(
        rel_traveling, rel_stationary,
        "+intercept/release must not distinguish traveling from stationary characters"
    );

    // A DARK traveler is indistinguishable from a nonexistent name.
    let dark = run(&mut tw, carol, "+intercept Shadow");
    let missing = run(&mut tw, carol, "+intercept NobodyAtAll");
    assert_eq!(
        dark, missing,
        "DARK traveler must not be disclosed by +intercept"
    );
}

/// P2-MOD-34:
/// - Another player running `+intercept <target>` (or `+intercept/release <target>`)
///   cannot overwrite or erase a first player's pending intercept on `<target>`.
/// - `+intercept` cannot enumerate NPCs in unmapped/hidden/restricted rooms across
///   the world via substring matching or `#dbref`.
#[test]
fn p2_mod_34_intercept_no_overwrite_griefing_and_no_hidden_npc_enumeration() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let east_gate = room(&tw, "East Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let carol = player(&mut tw, "Carol", east_gate);
    let griefer = player(&mut tw, "Griefer", west_gate);

    // 1. Carol stakes out First Milestone and intercepts Alice; Griefer remotely
    //    runs `+intercept Alice` and `+intercept/release Alice` from West Gate.
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = run(&mut tw, carol, "+stakeout First Milestone");
    let _ = run(&mut tw, carol, "+intercept Alice");
    let _ = run(&mut tw, griefer, "+intercept Alice");
    let _ = run(&mut tw, griefer, "+intercept/release Alice");

    // Carol's intercept must STILL land and hold Alice!
    let _ = tick_at(&mut tw, T0 + 70);
    assert!(
        matches!(
            journey_of(&tw, alice).map(|j| j.state),
            Some(mush_atlas::JourneyState::Held {
                by: mush_atlas::HoldReason::Intercept { by },
                ..
            }) if by == carol
        ),
        "griefer overwrote or erased Carol's pending intercept"
    );

    // 2. Hidden/unmapped room NPC cannot be enumerated by substring, exact name, or #dbref.
    let secret_room = tw
        .world_mut()
        .create(ObjKind::Room, "Secret Lair", GOD, None)
        .unwrap();
    let secret_npc = tw
        .world_mut()
        .create(ObjKind::Npc, "ZoltanTheHiddenBoss", GOD, Some(secret_room))
        .unwrap();

    let missing = run(&mut tw, griefer, "+intercept NoSuchTargetName");
    let by_sub = run(&mut tw, griefer, "+intercept z");
    let by_exact = run(&mut tw, griefer, "+intercept ZoltanTheHiddenBoss");
    let by_dbref = run(&mut tw, griefer, &format!("+intercept #{}", secret_npc.0));
    assert_eq!(
        by_sub, missing,
        "substring probe leaked hidden NPC: {by_sub}"
    );
    assert_eq!(
        by_exact, missing,
        "exact name probe leaked hidden NPC: {by_exact}"
    );
    assert_eq!(
        by_dbref, missing,
        "dbref probe leaked hidden NPC: {by_dbref}"
    );
}

/// **CL.44**: whoever waits for somebody waits until they stop it themselves. That the other set off,
/// arrived, turned back or hid ends nothing, or the order would tell of it. And it still does what it
/// says when they come at last.
#[test]
fn an_order_to_wait_outlives_the_journey_of_whom_one_waits_for() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let east_gate = room(&tw, "East Gate");
    let shed = room(&tw, "Shed");
    let alice = player(&mut tw, "Alice", west_gate);
    let bob = player(&mut tw, "Bob", shed);
    let carol = player(&mut tw, "Carol", shed);
    let waits =
        |tw: &TestWorld, who: ObjId| atlas(tw).travel.intercepts.contains_key(&(alice, who));
    let out = run(&mut tw, bob, "+stakeout Second Milestone");
    assert!(out.contains("You settle in"), "{out}");
    for who in [bob, carol] {
        let out = run(&mut tw, who, "+intercept Alice");
        assert!(out.contains("You wait for the Alice"), "{out}");
    }

    // Alice sets off and turns back, walks to the farm, and walks home.
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = run(&mut tw, alice, "+travel/cancel");
    assert_eq!(loc(&tw, alice), Some(west_gate));
    let mut now = T0;
    for way in ["farm", "gate"] {
        let _ = run(&mut tw, alice, way);
        for _ in 0..2 {
            now += 600;
            let _ = tick_at(&mut tw, now);
        }
        assert!(journey_of(&tw, alice).is_none());
        assert!(waits(&tw, bob) && waits(&tw, carol), "{way}");
    }
    assert_eq!(loc(&tw, alice), Some(west_gate));

    // Then they come by, and Bob has them, by the order and not by the stake-out.
    let _ = run(&mut tw, alice, "+travel East End");
    now += 121;
    let _ = tick_at(&mut tw, now);
    let held = journey_of(&tw, alice).expect("on the road").state;
    assert!(
        matches!(&held, JourneyState::Held { by: mush_atlas::HoldReason::Intercept { by }, .. } if *by == bob),
        "{held:?}"
    );
    assert!(!waits(&tw, bob), "the order is spent");
    let _ = run(&mut tw, bob, "+stakeout/end");
    let _ = tick_at(&mut tw, now + 400);
    assert_eq!(loc(&tw, alice), Some(east_gate));

    // Carol still waits. Alice hides, and Carol can stop waiting all the same.
    assert!(waits(&tw, carol));
    tw.world_mut()
        .set_flag(alice, mush_core::Flags::DARK, true)
        .expect("dark");
    let out = run(&mut tw, carol, &format!("+intercept/release {alice}"));
    assert_eq!(out, "You stop waiting for the Alice.");
    let out = run(&mut tw, carol, "+intercept/release Alice");
    assert_eq!(out, "No such traveler.");
}

/// **CL.44**: a vehicle that somebody waited for and then blocks at its stop is held, and no longer
/// waited for. The order would otherwise be left when it is let go.
#[test]
fn blocking_a_vehicle_spends_the_order_to_wait_for_it() {
    let mut tw = lot();
    let bus = room(&tw, "Studio Tour Bus");
    let forecourt = room(&tw, "Forecourt & Bus Stop");
    let ann = player(&mut tw, "Ann", forecourt);
    let out = run(&mut tw, ann, "+intercept bus");
    assert!(out.contains("You wait for the Studio Tour Bus"), "{out}");
    let mut now = T0;
    while mush_atlas::travel::vehicle_stop(atlas(&tw), tw.world(), bus) != Some(forecourt) {
        now += 1;
        assert!(now < T0 + 600, "the bus never came");
        let _ = tick_at(&mut tw, now);
    }
    assert_eq!(atlas(&tw).travel.intercepts.len(), 1);
    let out = run(&mut tw, ann, "+intercept bus");
    assert!(out.contains("You hold the Studio Tour Bus here"), "{out}");
    assert!(atlas(&tw).travel.intercepts.is_empty());
}

/// **CL.44**: whoever waits for a vehicle that somebody else holds by now can stop waiting. The hold
/// is not theirs and stands, for staff too, whose second word is the one that lifts it.
#[test]
fn an_order_to_wait_ends_though_somebody_else_holds_the_vehicle() {
    let mut tw = lot();
    let bus = room(&tw, "Studio Tour Bus");
    let forecourt = room(&tw, "Forecourt & Bus Stop");
    let zed = online(&mut tw, "Zed", forecourt);
    let ann = player(&mut tw, "Ann", forecourt);
    let _ = run(&mut tw, GOD, &format!("@teleport {GOD}={forecourt}"));
    for who in [zed, GOD] {
        let out = run(&mut tw, who, "+intercept bus");
        assert!(out.contains("You wait for the Studio Tour Bus"), "{out}");
    }
    let _ = tick_until(&mut tw, T0 + 1, |tw| {
        mush_atlas::travel::vehicle_stop(atlas(tw), tw.world(), bus) == Some(forecourt)
    });
    let _ = run(&mut tw, ann, "+intercept bus");
    let holder = |tw: &TestWorld| {
        let services = &atlas(tw).travel.services;
        services.values().find_map(|service| service.held_by)
    };
    assert_eq!(holder(&tw), Some(ann));

    let release = format!("+intercept/release {bus}");
    let waiting_for = |tw: &mut TestWorld| feed(tw, zed)["watch"]["waiting_for"].clone();
    assert_eq!(waiting_for(&mut tw)["id"], bus.to_string());
    for who in [zed, GOD] {
        let out = run(&mut tw, who, &release);
        assert_eq!(out, "You stop waiting for the Studio Tour Bus.");
        assert_eq!(holder(&tw), Some(ann));
    }
    assert_eq!(waiting_for(&mut tw), Value::Null);
    assert!(atlas(&tw).travel.intercepts.is_empty());
    let out = run(&mut tw, zed, &release);
    assert_eq!(out, "You are not the one holding the Studio Tour Bus.");
    let out = run(&mut tw, GOD, &release);
    assert!(out.contains("You release the hold on"), "{out}");
    assert_eq!(holder(&tw), None);
}

/// **CL.44**: a passenger who stepped off at a checkpoint and waits there for the vehicle has it by
/// their order when it comes back, as one who staked the place out would. The order is spent, so one
/// release lets it go.
#[test]
fn an_order_to_wait_lands_at_a_checkpoint_that_one_did_not_stake_out() {
    let Tour {
        mut tw,
        bus,
        rider,
        watcher,
        held_at,
        ..
    } = tour();
    let _ = run(&mut tw, rider, "out");
    assert_eq!(loc(&tw, rider), Some(room(&tw, "Water Tower")));
    let _ = run(&mut tw, watcher, &format!("+intercept/release {bus}"));
    let _ = run(&mut tw, watcher, "+stakeout/end");
    let gone = tick_until(&mut tw, held_at + 1, |tw| !is_held(tw, bus));
    let out = run(&mut tw, rider, "+intercept bus");
    assert!(out.contains("You wait for the Studio Tour Bus"), "{out}");

    let _ = tick_until(&mut tw, gone + 1, |tw| is_held(tw, bus));
    let watch = feed(&mut tw, rider)["watch"].clone();
    assert_eq!(watch["waiting_for"], Value::Null);
    assert_eq!(watch["holding"]["rows"][0]["id"], bus.to_string());
    assert_eq!(watch["holding"]["rows"][0]["by"], "intercept");
    let out = run(&mut tw, rider, &format!("+intercept/release {bus}"));
    assert!(out.contains("You let the Studio Tour Bus go on."), "{out}");
    assert!(!is_held(&tw, bus));
}

/// **CL.44**: whoever watches where a hidden road passes too, and stops its vehicle there, lets it go
/// by its row or by its name. To anybody else it is no traveler.
#[test]
fn a_vehicle_of_a_hidden_road_is_let_go_by_whoever_holds_it() {
    let mut region: Value = serde_json::from_str(starter::REGION_JSON).expect("the region parses");
    // A public road past the same checkpoints as the tour, which is hidden here and has the bus.
    let mut walk = region["entries"]["connection.lot_tour"].clone();
    walk["def"]["name"] = json!("Lot Walk");
    walk["def"]["service"] = Value::Null;
    let last = walk["def"]["legs"]
        .as_array_mut()
        .and_then(|l| l.last_mut());
    last.expect("a leg")["to"] = json!("connection.lot_walk");
    region["entries"]["connection.lot_walk"] = walk;
    region["entries"]["connection.lot_tour"]["def"]["visibility"] = json!("hidden");
    for by_name in [false, true] {
        let rest = [starter::OOC_AREA_JSON, starter::STAFF_LOBBY_JSON].map(str::to_string);
        let packs = [vec![signed(region.clone())], rest.to_vec()].concat();
        let mut tw = TestWorld::with_modules(modules(packs));
        let _ = tick_at(&mut tw, T0);
        let bus = room(&tw, "Studio Tour Bus");
        let forecourt = room(&tw, "Forecourt & Bus Stop");
        let watcher = online(&mut tw, "Watcher", forecourt);
        let zed = player(&mut tw, "Zed", forecourt);
        let out = run(&mut tw, watcher, "+stakeout Water Tower");
        assert!(out.contains("You settle in"), "{out}");
        let _ = tick_until(&mut tw, T0 + 1, |tw| is_held(tw, bus));
        let row = feed(&mut tw, watcher)["watch"]["holding"]["rows"][0].clone();
        assert_eq!(row["id"], bus.to_string());
        let which = if by_name {
            "bus"
        } else {
            row["id"].as_str().expect("an id")
        };
        let release = format!("+intercept/release {which}");
        assert_eq!(run(&mut tw, zed, &release), "No such traveler.");
        let out = run(&mut tw, watcher, &release);
        assert!(out.contains("You let the Studio Tour Bus go on."), "{out}");
        assert!(!is_held(&tw, bus));
    }
}

/// **CL.44**: a thing that travels and is stopped by a stake-out has a row too, and is let go by it.
#[test]
fn a_thing_on_the_road_is_let_go_by_whoever_holds_it() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let parcel = thing(&mut tw, "Parcel", west_gate);
    let bob = online(&mut tw, "Bob", west_gate);
    let _ = run(&mut tw, bob, "+stakeout First Milestone");
    let send = format!("@atlas/journey send {parcel}=East End");
    let _ = run(&mut tw, GOD, &send);
    let _ = tick_until(&mut tw, T0 + 1, |tw| is_held(tw, parcel));
    let row = feed(&mut tw, bob)["watch"]["holding"]["rows"][0].clone();
    assert_eq!(row["id"], parcel.to_string());
    let out = run(&mut tw, bob, &format!("+intercept/release {parcel}"));
    assert!(out.contains("You let the Parcel go on."), "{out}");
    assert!(!is_held(&tw, parcel));
}

/// **CL.44**: `+stakeout` takes the whole name of a checkpoint before a part of another's that the
/// road passes first.
#[test]
fn a_checkpoint_goes_by_its_whole_name_before_a_part_of_anothers() {
    let mut region: Value = serde_json::from_str(&region_pack()).expect("the region parses");
    region["entries"]["checkpoint.mid1"]["def"]["name"] = json!("Old Mill Bridge");
    region["entries"]["checkpoint.mid2"]["def"]["name"] = json!("Old Mill");
    let mut tw = TestWorld::with_modules(modules(vec![signed(region), west(), east(), hollow()]));
    let west_gate = room(&tw, "West Gate");
    let alice = player(&mut tw, "Alice", west_gate);
    let bob = player(&mut tw, "Bob", west_gate);
    let out = run(&mut tw, alice, "+stakeout old mill");
    assert!(out.contains("You settle in at Old Mill."), "{out}");
    let out = run(&mut tw, bob, "+stakeout bridge");
    assert!(out.contains("You settle in at Old Mill Bridge."), "{out}");
}

/// **CL.44**: of a hidden road's vehicle nobody but staff reads, neither by `+travel` nor by
/// `+intercept`, and nobody waits for a vehicle that is stopped where they stand.
#[test]
fn a_vehicle_is_named_to_those_who_may_know_its_road() {
    let mut region: Value = serde_json::from_str(starter::REGION_JSON).expect("the region parses");
    region["entries"]["connection.lot_tour"]["def"]["visibility"] = json!("hidden");
    for hidden in [false, true] {
        let region = if hidden {
            signed(region.clone())
        } else {
            starter::REGION_JSON.to_string()
        };
        let rest = [starter::OOC_AREA_JSON, starter::STAFF_LOBBY_JSON].map(str::to_string);
        let mut tw = TestWorld::with_modules(modules([vec![region], rest.to_vec()].concat()));
        let _ = tick_at(&mut tw, T0);
        let stop = room(&tw, "Bus Stop (OOC)");
        let ann = player(&mut tw, "Ann", stop);
        let out = run(&mut tw, ann, "+travel");
        assert_eq!(
            out.contains("The Studio Tour Bus stands here"),
            !hidden,
            "{out}"
        );
        let out = run(&mut tw, ann, "+intercept bus");
        assert_eq!(out == "No such traveler.", hidden, "{out}");
    }

    let mut tw = lot();
    let bus = room(&tw, "Studio Tour Bus");
    let forecourt = room(&tw, "Forecourt & Bus Stop");
    let watchers = ["Ann", "Ben"].map(|name| player(&mut tw, name, forecourt));
    for who in watchers {
        let _ = run(&mut tw, who, "+stakeout Water Tower");
    }
    for t in (T0 + 1)..=(T0 + 400) {
        let _ = tick_at(&mut tw, t);
    }
    assert!(
        journey_of(&tw, bus).is_some_and(|j| matches!(j.state, JourneyState::Held { .. })),
        "the bus is held at the tower"
    );
    for who in watchers {
        let out = run(&mut tw, who, "+intercept bus");
        assert_eq!(out, "The Studio Tour Bus is already stopped here.");
    }
}

// ---------------------------------------------------------------------------
// The `atlas.travel` feed (doc 53c §3.15, unit CL.44)
// ---------------------------------------------------------------------------

#[path = "../../tacsim/tests/support/port_sample.rs"]
mod port_sample;

/// A player whose client is on, so that the server counts for them.
fn online(tw: &mut TestWorld, name: &str, at: ObjId) -> ObjId {
    let who = player(tw, name, at);
    let _ = tw.connect(who);
    who
}

/// The feed as `who`'s client asks for it with `args`, or nothing when the server refuses.
fn ask(tw: &mut TestWorld, who: ObjId, args: Value) -> Option<Value> {
    let (mut out, mut fx) = (Outbox::new(), Effects::new());
    tw.engine_mut().step(
        Inbound::Query {
            conn: 1,
            actor: who,
            id: 1,
            name: mush_atlas::TRAVEL_FEED.into(),
            args,
        },
        &mut out,
        &mut fx,
    );
    out.events().iter().find_map(|(_, event)| match event {
        OutputEvent::Reply { event, .. } => match event.as_ref() {
            OutputEvent::Panel { data, .. } => Some(data.clone()),
            _ => None,
        },
        _ => None,
    })
}

/// The whole feed as `who` reads it, without the two clocks.
fn feed(tw: &mut TestWorld, who: ObjId) -> Value {
    let args = json!({ "sections": ["journey", "watch"] });
    let mut frame = ask(tw, who, args).expect("the feed answers");
    let header = frame.as_object_mut().expect("an object");
    header.remove("now_ic");
    header.remove("now_utc");
    frame
}

fn list(rows: Value) -> Value {
    let total = rows.as_array().expect("rows").len();
    json!({ "rows": rows, "total": total, "truncated": false })
}

/// Tick second by second, from `from`, until `done` holds. The second at which it does.
fn tick_until(tw: &mut TestWorld, from: i64, done: impl Fn(&TestWorld) -> bool) -> i64 {
    for t in from..from + 900 {
        let _ = tick_at(tw, t);
        if done(tw) {
            return t;
        }
    }
    panic!("it never came");
}

fn is_held(tw: &TestWorld, traveler: ObjId) -> bool {
    journey_of(tw, traveler).is_some_and(|j| matches!(j.state, JourneyState::Held { .. }))
}

/// The tour of the lot, held at the Water Tower: Rider is aboard, Watcher watches there and waits for
/// Ann, Blocker stands at the bus's first stop and Zed at the other.
struct Tour {
    tw: TestWorld,
    bus: ObjId,
    rider: ObjId,
    watcher: ObjId,
    blocker: ObjId,
    zed: ObjId,
    ann: ObjId,
    held_at: i64,
}

fn tour() -> Tour {
    let mut tw = lot();
    let bus = room(&tw, "Studio Tour Bus");
    let stop = room(&tw, "Bus Stop (OOC)");
    let forecourt = room(&tw, "Forecourt & Bus Stop");
    let rider = online(&mut tw, "Rider", stop);
    let watcher = online(&mut tw, "Watcher", forecourt);
    let blocker = online(&mut tw, "Blocker", stop);
    let zed = online(&mut tw, "Zed", forecourt);
    let ann = online(&mut tw, "Ann", forecourt);
    let _ = run(&mut tw, rider, "board");
    let _ = run(&mut tw, watcher, "+stakeout Water Tower");
    let _ = run(&mut tw, watcher, "+intercept Ann");
    let held_at = tick_until(&mut tw, T0 + 1, |tw| is_held(tw, bus));
    Tour {
        tw,
        bus,
        rider,
        watcher,
        blocker,
        zed,
        ann,
        held_at,
    }
}

/// A passenger, a player who watches a checkpoint and holds the bus there, which has no end, a player
/// who blocks the bus at its stop, which has one, and a stranger each read what is theirs.
#[test]
fn the_feed_tells_each_reader_what_is_theirs() {
    let mut t = tour();
    let tw = &mut t.tw;
    let tower = |can_watch: bool, blocked: Value| {
        let row = |name: &str| {
            json!({
                "name": name,
                "ways": ["Studio Tour"],
                "can_watch": can_watch,
                "watch_blocked_text": blocked,
            })
        };
        list(json!([row("Security Gate"), row("Water Tower")]))
    };
    let idle = |vehicle: Value| {
        json!({
            "watching": null,
            "checkpoints": tower(true, Value::Null),
            "waiting_for": null,
            "holding": list(json!([])),
            "vehicle_here": vehicle,
        })
    };
    let bus = json!({ "id": t.bus.to_string(), "name": "Studio Tour Bus" });
    let j = journey_of(tw, t.bus).expect("on the road");

    let rider = feed(tw, t.rider);
    let held = json!({
        "kind": "vehicle",
        "vehicle": "Studio Tour Bus",
        "way": "Studio Tour",
        "at": "Water Tower",
        "next": { "name": "Forecourt & Bus Stop", "due_ic": null },
        "arrival_ic": null,
        "held": { "by_name": "Watcher", "since_ic": j.advanced_at.at },
        // The bus goes there, and not the passenger.
        "destination": null,
        "can_cancel": false,
        "cancel_blocked_text": "You are not traveling.",
        "turns_back": false,
    });
    assert_eq!(rider["journey"], held);
    let aboard = json!({
        "watching": null,
        "checkpoints": list(json!([])),
        "waiting_for": null,
        "holding": list(json!([])),
        "vehicle_here": null,
    });
    assert_eq!(rider["watch"], aboard);

    let watcher = feed(tw, t.watcher);
    assert_eq!(watcher["journey"], Value::Null);
    let already = "You are already staking a checkpoint out (+stakeout/end first).";
    let stopped = "The Studio Tour Bus is already stopped here.";
    let watch = json!({
        "watching": { "checkpoint": "Water Tower", "ways": ["Studio Tour"] },
        "checkpoints": tower(false, json!(already)),
        "waiting_for": { "id": t.ann.to_string(), "name": "Ann" },
        "holding": list(json!([{
            "id": bus["id"],
            "name": "Studio Tour Bus",
            "at": "Water Tower",
            "by": "stakeout",
            "ends_utc": null,
        }])),
        "vehicle_here": {
            "id": bus["id"],
            "name": "Studio Tour Bus",
            "can_hold": false,
            "hold_blocked_text": stopped,
        },
    });
    assert_eq!(watcher["watch"], watch);

    for who in [t.blocker, t.zed] {
        let frame = feed(tw, who);
        assert_eq!(frame["journey"], Value::Null);
        assert_eq!(frame["watch"], idle(Value::Null));
    }

    // It is let go, and Rider reads when it comes. At the forecourt it goes no further.
    let _ = run(tw, t.watcher, "+intercept/release bus");
    let j = journey_of(tw, t.bus).expect("on the road");
    let running = feed(tw, t.rider)["journey"].clone();
    assert_eq!(running["held"], Value::Null);
    assert_eq!(running["next"]["due_ic"], json!(j.next_due()));
    assert_eq!(running["arrival_ic"], json!(j.arrival_at()));
    let bus_id = t.bus;
    let now = tick_until(tw, t.held_at + 1, |tw| journey_of(tw, bus_id).is_none());
    assert_eq!(feed(tw, t.rider)["journey"], Value::Null);
    let standing = json!({
        "id": bus["id"],
        "name": "Studio Tour Bus",
        "can_hold": true,
        "hold_blocked_text": null,
    });
    assert_eq!(feed(tw, t.zed)["watch"], idle(standing));

    // Zed blocks it there. The hold says when it ends, and ends then.
    let _ = run(tw, t.zed, "+intercept bus");
    let ends = now + mush_atlas::MAX_INTERCEPT_HOLD_REAL_S;
    let holding = list(json!([{
        "id": bus["id"],
        "name": "Studio Tour Bus",
        "at": "Forecourt & Bus Stop",
        "by": "intercept",
        "ends_utc": ends,
    }]));
    assert_eq!(feed(tw, t.zed)["watch"]["holding"], holding);
    let ann = feed(tw, t.ann)["watch"].clone();
    assert_eq!(ann["holding"], list(json!([])), "what is Zed's");
    let someone = "Someone is already holding the Studio Tour Bus.";
    assert_eq!(ann["vehicle_here"]["hold_blocked_text"], someone);
    let _ = tick_at(tw, ends - 1);
    assert_eq!(feed(tw, t.zed)["watch"]["holding"], holding);
    let _ = tick_at(tw, ends);
    assert_eq!(feed(tw, t.zed)["watch"]["holding"], list(json!([])));
}

/// **Whoever steps off a held bus watches there, and cannot go and watch from there.** The feed said
/// both, and the first `+stakeout/end` after a `+stakeout` left them standing at the checkpoint.
#[test]
fn a_passenger_at_a_checkpoint_already_watches_it() {
    let mut t = tour();
    let tw = &mut t.tw;
    let _ = run(tw, t.rider, "out");
    let watch = feed(tw, t.rider)["watch"].clone();
    assert_eq!(watch["watching"]["checkpoint"], "Water Tower");
    let already = "You are already staking a checkpoint out (+stakeout/end first).";
    for row in watch["checkpoints"]["rows"].as_array().expect("a list") {
        assert_eq!(row["can_watch"], false);
        assert_eq!(row["watch_blocked_text"], already);
        let name = row["name"].as_str().expect("a name");
        assert_eq!(run(tw, t.rider, &format!("+stakeout {name}")), already);
    }
    let _ = run(tw, t.rider, "+stakeout/end");
    assert_eq!(feed(tw, t.rider)["watch"]["watching"], Value::Null);
}

/// One's own journey on foot: where it goes, whether stopping turns back, a hold with its end, and
/// where one is stranded.
#[test]
fn the_feed_tells_a_traveler_of_their_own_road() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = online(&mut tw, "Alice", west_gate);
    let bob = online(&mut tw, "Bob", west_gate);
    let _ = run(&mut tw, bob, "+stakeout Second Milestone");
    let _ = run(&mut tw, bob, "+intercept Alice");
    let _ = run(&mut tw, alice, "+travel East End");
    let road = |at: &str, next: &str, due: Value, held: Value| {
        json!({
            "kind": "road",
            "vehicle": null,
            "way": "Valley Road",
            "at": at,
            "next": { "name": next, "due_ic": due },
            "arrival_ic": if held.is_null() { json!(T0 + 180) } else { Value::Null },
            "held": held,
            "destination": "East Gate",
            "can_cancel": true,
            "cancel_blocked_text": null,
            "turns_back": at == "West Gate",
        })
    };
    let none = Value::Null;
    let at_gate = road("West Gate", "First Milestone", json!(T0 + 60), none.clone());
    assert_eq!(feed(&mut tw, alice)["journey"], at_gate);
    let _ = tick_at(&mut tw, T0 + 61);
    let past_one = road("First Milestone", "Second Milestone", json!(T0 + 120), none);
    assert_eq!(feed(&mut tw, alice)["journey"], past_one);

    let _ = tick_at(&mut tw, T0 + 120);
    let held = json!({ "by_name": "Bob", "since_ic": T0 + 120 });
    let stopped = road("Second Milestone", "East Gate", Value::Null, held);
    assert_eq!(feed(&mut tw, alice)["journey"], stopped);
    let ends = T0 + 120 + mush_atlas::MAX_INTERCEPT_HOLD_REAL_S;
    let watch = feed(&mut tw, bob)["watch"].clone();
    assert_eq!(watch["waiting_for"], Value::Null, "the order is spent");
    let row = json!({
        "id": alice.to_string(),
        "name": "Alice",
        "at": "Second Milestone",
        "by": "intercept",
        "ends_utc": ends,
    });
    assert_eq!(watch["holding"], list(json!([row])));
    // Alice stands with Bob and may not go and watch: they are still on their way.
    let row = feed(&mut tw, alice)["watch"].clone();
    assert_eq!(row["watching"], Value::Null);
    assert_eq!(row["checkpoints"]["rows"][0]["can_watch"], false);
    let _ = tick_at(&mut tw, ends - 1);
    assert!(is_held(&tw, alice));
    let _ = tick_at(&mut tw, ends);
    assert!(!is_held(&tw, alice), "the hold ended when it said");

    let _ = run(&mut tw, alice, "+travel/cancel");
    let stranded = json!({
        "kind": "stranded",
        "vehicle": null,
        "way": "Valley Road",
        "at": "Second Milestone",
        "next": null,
        "arrival_ic": null,
        "held": null,
        "destination": null,
        "can_cancel": false,
        "cancel_blocked_text": "You are not traveling.",
        "turns_back": false,
    });
    assert_eq!(feed(&mut tw, alice)["journey"], stranded);
}

/// **The first and the third secret.** Bob waits for Alice, and Zed stands by. Alice sets out, passes
/// a checkpoint, arrives, sets out again, turns back, and leaves the game on the road. Neither frame
/// changes in anything, and neither does its number. Nor does it tell whether Alice is under way.
#[test]
fn an_order_to_wait_tells_nothing_of_whom_one_waits_for() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let shed = room(&tw, "Shed");
    let hollow = room(&tw, "The Hollow");
    let alice = online(&mut tw, "Alice", west_gate);
    let still = online(&mut tw, "Still", west_gate);
    let bob = online(&mut tw, "Bob", shed);
    let carol = online(&mut tw, "Carol", shed);
    let zed = online(&mut tw, "Zed", hollow);
    let _ = run(&mut tw, bob, "+intercept Alice");
    let _ = run(&mut tw, carol, "+intercept Still");
    let readers = [bob, carol, zed];
    let before = readers.map(|who| feed(&mut tw, who));
    let waits = &before[0]["watch"]["waiting_for"];
    let whom = json!({ "id": alice.to_string(), "name": "Alice" });
    assert_eq!(waits, &whom, "the order, and nothing else");

    let hidden = |tw: &mut TestWorld| {
        tw.world_mut()
            .set_flag(alice, mush_core::Flags::DARK, true)
            .expect("dark");
    };
    let line = |line: &'static str| {
        move |tw: &mut TestWorld| {
            let _ = run(tw, alice, line);
        }
    };
    let at = |t: i64| {
        move |tw: &mut TestWorld| {
            let _ = tick_at(tw, t);
        }
    };
    type Act<'a> = &'a dyn Fn(&mut TestWorld);
    let story: [(&str, Act<'_>); 10] = [
        ("sets out", &line("+travel East End")),
        ("passes a checkpoint", &at(T0 + 61)),
        ("arrives", &at(T0 + 181)),
        ("sets out again", &line("+travel West End")),
        ("turns back", &line("+travel/cancel")),
        ("sets out a third time", &line("+travel West End")),
        ("passes again", &at(T0 + 242)),
        ("hides", &hidden),
        ("leaves the game", &|tw| disconnect(tw, alice)),
        ("is forgotten", &at(T0 + 900)),
    ];
    for (what, act) in story {
        act(&mut tw);
        let after = readers.map(|who| feed(&mut tw, who));
        assert_eq!(after, before, "Alice {what}");
    }
    assert_eq!(journey_of(&tw, alice), None);

    // One's order reads the same whether the other travels or not.
    let same = |frame: &Value, name: &str, id: ObjId| {
        let text = frame["watch"].to_string();
        text.replace(name, "X").replace(&id.to_string(), "#0")
    };
    assert_eq!(
        same(&before[0], "Alice", alice),
        same(&before[1], "Still", still)
    );
}

/// **The second secret.** Whoever does not know an end of a hidden road reads nothing of it, also when
/// somebody goes along it, watches it, or both roads pass one checkpoint. Whoever knows it reads it.
#[test]
fn the_feed_does_not_tell_that_a_hidden_road_exists() {
    let mut region: Value = serde_json::from_str(&region_pack()).expect("the region parses");
    // The hidden road passes the first milestone of the public one too.
    let legs = &mut region["entries"]["connection.secret"]["def"];
    legs["legs"] = json!([
        { "to": "checkpoint.mid1", "base_s": 40 },
        { "to": "checkpoint.ford", "base_s": 40 },
        { "to": "connection.secret", "base_s": 40 },
    ]);
    legs["corridor"] = json!([[30, 30, 0], [100, 100, 0], [60, 300, 0], [60, 340, 0]]);
    let mut tw = TestWorld::with_modules(modules(vec![signed(region), west(), east(), hollow()]));
    tw.set_now(T0);
    let _ = tick_at(&mut tw, T0);
    let west_gate = room(&tw, "West Gate");
    let hollow = room(&tw, "The Hollow");
    let zed = online(&mut tw, "Zed", west_gate);
    let bob = online(&mut tw, "Bob", west_gate);
    let guide = online(&mut tw, "Guide", hollow);
    let scout = online(&mut tw, "Scout", hollow);
    let _ = run(&mut tw, bob, "+stakeout First Milestone");
    for who in [guide, scout] {
        // By the engine's own move, so that they learn the place where they stand.
        for to in [west_gate, hollow] {
            let _ = run(&mut tw, GOD, &format!("@teleport {who}={to}"));
        }
    }
    let names = |frame: &Value| {
        let text = frame.to_string();
        ["Smugglers", "Ford"].map(|name| text.contains(name))
    };
    let before = [zed, bob].map(|who| feed(&mut tw, who));
    for frame in &before {
        assert_eq!(names(frame), [false, false], "{frame}");
        assert_eq!(frame["watch"]["checkpoints"]["total"], 2);
    }
    assert_eq!(
        before[1]["watch"]["watching"]["ways"],
        json!(["Long Drive", "Valley Road"])
    );
    assert_eq!(names(&feed(&mut tw, guide)), [true, true]);

    let _ = run(&mut tw, scout, "+stakeout The Ford");
    let _ = run(&mut tw, guide, "+travel West End");
    let _ = tick_at(&mut tw, T0 + 30);
    let at_ford = feed(&mut tw, scout);
    assert_eq!(names(&at_ford), [true, true]);
    assert_eq!([zed, bob].map(|who| feed(&mut tw, who)), before);

    // Guide comes by where Bob stands. Bob reads who it is and where they are, and not by which road.
    let _ = tick_at(&mut tw, T0 + 41);
    let _ = run(&mut tw, scout, "+stakeout/end");
    let _ = tick_at(&mut tw, T0 + 85);
    assert!(is_held(&tw, guide));
    let holds = feed(&mut tw, bob);
    assert_eq!(holds["watch"]["holding"]["rows"][0]["name"], "Guide");
    assert_eq!(names(&holds), [false, false], "{holds}");
    assert_eq!(feed(&mut tw, zed), before[0]);
}

/// Bob's hold goes on when Bob leaves the checkpoint and Carol stays there, and is Carol's from then
/// on: she reads it and can end it. Bob reads nothing of it, does not learn when it ends, and cannot
/// ask by letting go of what he does not hold.
#[test]
fn a_holder_who_has_left_does_not_learn_when_the_hold_ends() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = online(&mut tw, "Alice", west_gate);
    let bob = online(&mut tw, "Bob", west_gate);
    let carol = online(&mut tw, "Carol", west_gate);
    for who in [bob, carol] {
        let _ = run(&mut tw, who, "+stakeout First Milestone");
    }
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = tick_at(&mut tw, T0 + 60);
    assert_eq!(feed(&mut tw, bob)["watch"]["holding"]["total"], 1);
    assert_eq!(feed(&mut tw, carol)["watch"]["holding"]["total"], 0);
    let _ = run(&mut tw, bob, "+stakeout/end");
    let _ = tick_at(&mut tw, T0 + 62);
    assert!(is_held(&tw, alice), "Carol stands there");
    let before = feed(&mut tw, bob);
    assert_eq!(before["watch"]["holding"]["total"], 0);
    let hers = feed(&mut tw, carol)["watch"]["holding"]["rows"][0].clone();
    assert_eq!(
        (&hers["name"], &hers["by"]),
        (&json!("Alice"), &json!("stakeout"))
    );
    let held = feed(&mut tw, alice)["journey"]["held"].clone();
    assert_eq!(held["by_name"], "Carol");
    let release = format!("+intercept/release {alice}");
    let not_his = "You are not holding or waiting for that traveler.";
    assert_eq!(run(&mut tw, bob, &release), not_his);
    assert!(is_held(&tw, alice));

    // An order to wait is all that they read of Alice, so that is what they end.
    let _ = run(&mut tw, bob, "+intercept Alice");
    assert_eq!(feed(&mut tw, bob)["watch"]["waiting_for"]["name"], "Alice");
    let out = run(&mut tw, bob, &release);
    assert_eq!(out, "You stop waiting for the Alice.");
    assert!(is_held(&tw, alice));
    let before = feed(&mut tw, bob);
    assert_eq!(before["watch"]["waiting_for"], Value::Null);

    let out = run(&mut tw, carol, &release);
    assert!(out.ends_with("You let the Alice go on."), "{out}");
    assert!(!is_held(&tw, alice));
    assert_eq!(feed(&mut tw, bob), before);
}

/// A hold ends for its maker when they walk away, and not only with their stake-out: a passenger who
/// stood at the checkpoint has none. Until the sweep hands the hold on, its name alone opens nothing.
#[test]
fn whoever_walked_away_from_a_hold_has_none() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let alice = online(&mut tw, "Alice", west_gate);
    let bob = online(&mut tw, "Bob", west_gate);
    let carol = online(&mut tw, "Carol", west_gate);
    for who in [bob, carol] {
        let _ = run(&mut tw, who, "+stakeout First Milestone");
    }
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = tick_at(&mut tw, T0 + 60);
    // Alice is hidden, so that only a hold would let Bob name them.
    let world = tw.world_mut();
    world
        .set_flag(alice, mush_core::Flags::DARK, true)
        .expect("it");
    world.move_to(bob, west_gate).expect("moves");
    let release = format!("+intercept/release {alice}");
    assert_eq!(run(&mut tw, bob, &release), "No such traveler.");
    assert!(is_held(&tw, alice));
    let _ = tick_at(&mut tw, T0 + 62);
    assert_eq!(feed(&mut tw, carol)["watch"]["holding"]["total"], 1);
    let out = run(&mut tw, carol, &release);
    assert!(out.ends_with("You let the Alice go on."), "{out}");
}

/// **A hidden person who only stands at a checkpoint is not named by a hold.** Bob made the hold and
/// leaves. It goes over to somebody who is seen, also when the hidden one came first. When only the
/// hidden one stays, it goes on and names nobody, and staff read who it is. A hold that begins with
/// them names nobody either.
#[test]
fn a_hold_does_not_name_a_hidden_person() {
    let mut tw = valley();
    let west_gate = room(&tw, "West Gate");
    let [alice, bob, ghost, carol] =
        ["Alice", "Bob", "Ghost", "Carol"].map(|name| online(&mut tw, name, west_gate));
    let hide = |tw: &mut TestWorld, who: ObjId| {
        let dark = mush_core::Flags::DARK;
        tw.world_mut().set_flag(who, dark, true).expect("dark");
    };
    for who in [bob, ghost, carol] {
        let _ = run(&mut tw, who, "+stakeout First Milestone");
    }
    hide(&mut tw, ghost);
    let _ = run(&mut tw, alice, "+travel East End");
    let _ = tick_at(&mut tw, T0 + 60);
    let read = |tw: &mut TestWorld| {
        let by = feed(tw, alice)["journey"]["held"]["by_name"].clone();
        (by, run(tw, alice, "+travel/status"))
    };
    let by = |name: &str| {
        let line = format!("Alice is stopped at First Milestone by {name}.");
        (json!(name), line)
    };
    assert_eq!(read(&mut tw), by("Bob"));

    let _ = run(&mut tw, bob, "+stakeout/end");
    assert_eq!(read(&mut tw), by("Carol"));
    assert_eq!(feed(&mut tw, carol)["watch"]["holding"]["total"], 1);

    let _ = run(&mut tw, carol, "+stakeout/end");
    assert_eq!(read(&mut tw), by("Someone"));
    assert_eq!(feed(&mut tw, ghost)["watch"]["holding"]["total"], 1);
    let staff = run(&mut tw, GOD, "@atlas/journey list");
    assert!(staff.contains("by Ghost."), "{staff}");
    let out = tw.run(ghost, &format!("+intercept/release {alice}"));
    let told = seen(&tw, &out, alice);
    assert!(told.contains("Someone lets you go on"), "{told}");
    assert!(!told.contains("Ghost"), "{told}");

    let _ = run(&mut tw, bob, "+travel East End");
    let mut told = String::new();
    for t in 63..=125 {
        let out = tick_at(&mut tw, T0 + t);
        told += &seen(&tw, &out, bob);
    }
    assert!(is_held(&tw, bob));
    assert!(told.contains("Someone stops you at"), "{told}");
    assert!(told.contains("Someone stops Bob"), "{told}");
    assert!(!told.contains("Ghost"), "{told}");
}

fn has_error(events: &[(Audience, OutputEvent)]) -> bool {
    events.iter().any(|(_, e)| {
        matches!(e, OutputEvent::Sys(rt) if rt.spans().iter().any(|sp| sp.tag.as_deref() == Some("error")))
    })
}

/// Each flag of the feed is what its command does then, and the text beside a false one is the line
/// that the command refuses with.
#[test]
fn every_gate_answers_as_its_command_does() {
    type Rig = fn() -> (TestWorld, ObjId);
    /// Where the flag stands, its act, and the command.
    type Gate = (&'static str, &'static str, &'static str);
    const CANCEL: Gate = ("/journey", "cancel", "+travel/cancel");
    const WATCH: Gate = (
        "/watch/checkpoints/rows/0",
        "watch",
        "+stakeout First Milestone",
    );
    const TOWER: Gate = (
        "/watch/checkpoints/rows/1",
        "watch",
        "+stakeout Water Tower",
    );
    const HOLD: Gate = ("/watch/vehicle_here", "hold", "+intercept bus");
    fn traveler(events: &[&str]) -> (TestWorld, ObjId) {
        let mut tw = valley();
        let west_gate = room(&tw, "West Gate");
        let alice = online(&mut tw, "Alice", west_gate);
        let bob = online(&mut tw, "Bob", west_gate);
        let _ = run(&mut tw, bob, "+stakeout Second Milestone");
        for line in events {
            let _ = run(&mut tw, alice, line);
        }
        let _ = tick_at(&mut tw, T0 + 121);
        (tw, alice)
    }
    fn at_the_stop(blocker: &[&str], own: &[&str]) -> (TestWorld, ObjId) {
        let mut tw = lot();
        let stop = room(&tw, "Bus Stop (OOC)");
        let ann = online(&mut tw, "Ann", stop);
        let ben = online(&mut tw, "Ben", stop);
        for line in blocker {
            let _ = run(&mut tw, ben, line);
        }
        for line in own {
            let _ = run(&mut tw, ann, line);
        }
        (tw, ann)
    }
    let table: [(&str, Gate, Rig, bool); 12] = [
        (
            "on the road",
            CANCEL,
            || traveler(&["+travel East End"]),
            true,
        ),
        (
            "aboard",
            CANCEL,
            || {
                let t = tour();
                (t.tw, t.rider)
            },
            false,
        ),
        ("free", WATCH, || traveler(&[]), true),
        (
            "watching",
            WATCH,
            || traveler(&["+stakeout Second Milestone"]),
            false,
        ),
        (
            "held on the road",
            WATCH,
            || traveler(&["+travel East End"]),
            false,
        ),
        ("at the bus stop", TOWER, || at_the_stop(&[], &[]), true),
        (
            "aboard at the stop",
            TOWER,
            || at_the_stop(&[], &["board"]),
            true,
        ),
        ("the bus stands there", HOLD, || at_the_stop(&[], &[]), true),
        (
            "one's own hold",
            HOLD,
            || at_the_stop(&[], &["+intercept bus"]),
            false,
        ),
        (
            "another's hold",
            HOLD,
            || at_the_stop(&["+intercept bus"], &[]),
            false,
        ),
        (
            "just let go",
            HOLD,
            || at_the_stop(&["+intercept bus", "+intercept/release bus"], &[]),
            false,
        ),
        (
            "stopped on the road",
            HOLD,
            || {
                let t = tour();
                (t.tw, t.watcher)
            },
            false,
        ),
    ];
    for (what, (at, act, line), rig, can) in table {
        let (mut tw, who) = rig();
        let frame = feed(&mut tw, who);
        let row = frame
            .pointer(at)
            .unwrap_or_else(|| panic!("{what}: {frame}"));
        assert_eq!(row[format!("can_{act}")], can, "{what}: {row}");
        let text = row[format!("{act}_blocked_text")]
            .as_str()
            .map(str::to_owned);
        let events = tw.run(who, line);
        let refused = has_error(&events);
        assert_eq!(refused, !can, "{what}: {events:?}");
        match text {
            Some(text) => assert_eq!(seen(&tw, &events, who), text, "{what}"),
            None => assert!(can, "{what}: no reason"),
        }
    }

    let mut shown = Vec::new();
    for (_, frame) in samples() {
        for (section, at) in [
            ("journey", ""),
            ("watch", "/checkpoints/rows/0"),
            ("watch", "/vehicle_here"),
        ] {
            let row = frame
                .pointer(&format!("/{section}{at}"))
                .and_then(Value::as_object);
            let gates = row.into_iter().flat_map(|row| row.keys());
            shown.extend(gates.filter(|k| k.starts_with("can_")).cloned());
        }
        let gates = frame.to_string().matches("\"can_").count();
        assert!(gates > 0);
    }
    shown.sort();
    shown.dedup();
    assert_eq!(
        shown,
        ["can_cancel", "can_hold", "can_watch"],
        "the table has them all"
    );
}

/// `panel.changed` counts a section for whoever has a new answer in it by a write, and for nobody else.
#[test]
fn a_write_is_told_to_whom_it_is_about() {
    let mut t = tour();
    let people = [
        ("Rider", t.rider),
        ("Watcher", t.watcher),
        ("Blocker", t.blocker),
        ("Zed", t.zed),
        ("Ann", t.ann),
    ];
    let bus = t.bus;
    let far = |tw: &mut TestWorld, stop: &str| {
        let stop = room(tw, stop);
        let now = tw.world().now();
        tick_until(tw, now + 1, |tw| {
            mush_atlas::travel::vehicle_stop(atlas(tw), tw.world(), bus) == Some(stop)
        });
    };
    let say = |who: ObjId, line: &'static str| {
        move |tw: &mut TestWorld| {
            let _ = run(tw, who, line);
        }
    };
    let expire = |tw: &mut TestWorld| {
        let now = tw.world().now();
        let _ = tick_at(tw, now + mush_atlas::MAX_INTERCEPT_HOLD_REAL_S);
    };
    let away = |tw: &mut TestWorld| {
        let to = room(tw, "Backlot");
        let _ = run(tw, GOD, &format!("@teleport {}={to}", t.zed));
    };
    type Act<'a> = &'a dyn Fn(&mut TestWorld);
    // What happens, who is told of `journey`, and who of `watch`.
    let story: [(&str, Act<'_>, &str, &str); 13] = [
        (
            "Zed waits for Rider",
            &say(t.zed, "+intercept Rider"),
            "",
            "Zed",
        ),
        (
            "Zed waits for Ann too",
            &say(t.zed, "+intercept Ann"),
            "",
            "Zed",
        ),
        (
            "Ann tries to hold a stranger",
            &say(t.ann, "+intercept Nobody"),
            "",
            "",
        ),
        (
            "Watcher lets the bus go",
            &say(t.watcher, "+intercept/release bus"),
            "Rider",
            "Rider Watcher",
        ),
        (
            "Watcher waits no longer",
            &say(t.watcher, "+intercept/release Ann"),
            "",
            "Watcher",
        ),
        (
            "the bus comes to the forecourt",
            &|tw| {
                far(tw, "Forecourt & Bus Stop");
            },
            "Rider",
            "Rider",
        ),
        (
            "Watcher comes back",
            &say(t.watcher, "+stakeout/end"),
            "",
            "Watcher",
        ),
        (
            "Zed blocks the bus",
            &say(t.zed, "+intercept bus"),
            "",
            "Zed",
        ),
        ("Rider steps off", &say(t.rider, "lot"), "", "Rider"),
        (
            "the hold ends, and the bus leaves empty",
            &expire,
            "",
            "Zed",
        ),
        (
            "Zed waits for Ann again",
            &say(t.zed, "+intercept Ann"),
            "",
            "",
        ),
        ("Zed is moved away", &away, "", "Zed"),
        (
            "the bus comes to the other stop",
            &|tw| {
                far(tw, "Bus Stop (OOC)");
            },
            "",
            "",
        ),
    ];
    let all = |tw: &mut TestWorld| people.map(|(_, who)| feed(tw, who));
    for (what, act, journey, watch) in story {
        let before = all(&mut t.tw);
        act(&mut t.tw);
        let after = all(&mut t.tw);
        for (section, told) in [("journey", journey), ("watch", watch)] {
            let key = format!("atlas.travel/{section}");
            for (((name, _), old), new) in people.iter().zip(&before).zip(&after) {
                let counted = old["revisions"][key.as_str()] != new["revisions"][key.as_str()];
                let expected = told.split_whitespace().any(|who| who == *name);
                assert_eq!(counted, expected, "{what}: {section} of {name}");
                // Nobody keeps an old answer without a word, but for the vehicle that comes and goes.
                let mut rows = [old[section].clone(), new[section].clone()];
                for row in &mut rows {
                    if let Some(row) = row.as_object_mut() {
                        row.remove("vehicle_here");
                    }
                }
                assert!(counted || rows[0] == rows[1], "{what}: {section} of {name}");
            }
        }
    }
}

/// The clients' samples: the tour of the lot to the player who holds the bus at a checkpoint, and to a
/// passenger.
fn samples() -> [(&'static str, Value); 2] {
    let mut t = tour();
    let mut whole = |who| {
        let args = json!({ "sections": ["journey", "watch"] });
        ask(&mut t.tw, who, args).expect("the feed answers")
    };
    [
        ("atlas_travel.json", whole(t.watcher)),
        ("atlas_travel_passenger.json", whole(t.rider)),
    ]
}

#[test]
fn the_clients_samples_match_the_live_frames() {
    let shown: [&[&str]; 2] = [
        &[
            "/watch/watching/checkpoint",
            "/watch/checkpoints/rows/1/name",
            "/watch/waiting_for/name",
            "/watch/holding/rows/0/at",
            "/watch/vehicle_here/name",
        ],
        &["/journey/next/name", "/journey/held/by_name"],
    ];
    for ((name, frame), shown) in samples().into_iter().zip(shown) {
        port_sample::hold_sample(name, &frame, shown).expect("the sample");
    }
}

/// What a client may ask for. The rules for a request are `mush_core::panel_wire`'s, and have their
/// test there.
#[test]
fn a_client_asks_for_sections_by_name() {
    let mut tw = lot();
    let stop = room(&tw, "Bus Stop (OOC)");
    let ann = online(&mut tw, "Ann", stop);
    let mut has = |args: Value| -> Option<[bool; 2]> {
        let frame = ask(&mut tw, ann, args)?;
        Some(["journey", "watch"].map(|section| frame.get(section).is_some()))
    };
    assert_eq!(has(json!({})), Some([false, false]));
    assert_eq!(has(json!({ "sections": ["journey"] })), Some([true, false]));
    assert_eq!(has(json!({ "sections": ["watch"] })), Some([false, true]));
    assert_eq!(has(json!({ "sections": ["routes"] })), None);
    assert_eq!(has(json!({ "who": "#1" })), None);
}

// ---------------------------------------------------------------------------
// The next room
// ---------------------------------------------------------------------------

/// Whom each exit of the room of `viewer` lets them see: the room and the entry behind it.
fn next_rooms(tw: &mut TestWorld, viewer: ObjId) -> Vec<(ObjId, String)> {
    let mut out = Outbox::new();
    let engine = tw.engine_mut();
    let ctx = mush_core::Ctx {
        w: &mut engine.world,
        actor: viewer,
        switches: mush_core::SwitchSet::default(),
        args: mush_core::ParsedArgs::default(),
        out: &mut out,
        reg: &engine.registry,
        module: None,
        typed_state: mush_core::ModuleActionState::unavailable(),
    };
    let here = ctx.w.get(viewer).unwrap().location.unwrap();
    let exits = ctx.w.exits_of(here).iter();
    exits
        .filter_map(|&exit| mush_atlas::next_through(&ctx, viewer, exit))
        .map(|(room, key)| (room, key.entry.to_string()))
        .collect()
}

/// The west alone, after `change` to the entries of its pack.
fn changed_west(change: impl Fn(&mut Value)) -> Vec<String> {
    let mut pack: Value = serde_json::from_str(&west()).unwrap();
    change(&mut pack["entries"]);
    vec![region_pack(), signed(pack), east(), hollow()]
}

/// **To look along a timed road is not to set off on it.** The hook of the travel system queues a
/// departure for whoever asks it about one, so the time is looked at first. A door between the same two
/// rooms still counts.
#[test]
fn a_timed_way_shows_nobody_and_starts_no_journey() {
    let road_and_door = changed_west(|entries| {
        entries["exit.farm_tunnel"] = json!({ "kind": "exit", "def": {
            "from": "room.gate", "to": "room.farm",
            "names": ["Tunnel <TUN>;tunnel", "Tunnel <TUN>;tunnel"],
            "portal": { "at": [[30, 50, 0], [30, 80, 0]] } } });
    });
    let shed = "room.shed".to_string();
    let farm = "room.farm".to_string();
    for (packs, expected) in [
        (changed_west(|_| {}), vec![shed.clone()]),
        (road_and_door, vec![shed, farm]),
    ] {
        let mut tw = TestWorld::with_modules(modules(packs));
        tw.set_now(T0);
        let _ = tw.fire_due(T0 * 1000);
        let gate = room(&tw, "West Gate");
        let ann = player(&mut tw, "Ann", gate);
        let next = next_rooms(&mut tw, ann);
        let entries: std::collections::BTreeSet<_> = next.iter().map(|(_, e)| e.clone()).collect();
        assert_eq!(entries, expected.into_iter().collect());
        for t in 1..5 {
            let _ = tick_at(&mut tw, T0 + t);
        }
        assert!(journey_of(&tw, ann).is_none(), "they stay");
        assert_eq!(loc(&tw, ann), Some(gate));
    }
}

/// **A stair, a ladder and a way that is not public show nobody**, on one floor too. A hatch is a door.
#[test]
fn a_climb_and_a_hidden_way_show_nobody() {
    for (portal, expected) in [
        (json!({ "mode": "hatch" }), vec!["room.shed".to_string()]),
        (json!({ "mode": "stair" }), vec![]),
        (json!({ "mode": "ladder" }), vec![]),
        (json!({ "mode": "door", "visibility": "hidden" }), vec![]),
    ] {
        let mut tw = TestWorld::with_modules(modules(changed_west(|entries| {
            entries["exit.gate_shed"]["def"]["portal"] = portal.clone();
        })));
        let gate = room(&tw, "West Gate");
        let ann = player(&mut tw, "Ann", gate);
        let next: Vec<_> = next_rooms(&mut tw, ann).into_iter().map(|n| n.1).collect();
        assert_eq!(next, expected, "{portal}");
    }
}

/// **Another floor is no next room**, by a ramp either.
#[test]
fn a_ramp_to_another_floor_shows_nobody() {
    let mut tw = TestWorld::with_modules(modules(changed_west(|entries| {
        let ground = json!([[10, 10], [70, 10], [70, 50], [10, 50]]);
        entries["site.mill"] = json!({ "kind": "site", "def": { "name": "Mill", "site_kind": "mill", "footprint": ground } });
        entries["structure.mill"] = json!({ "kind": "structure", "def": {
            "site": "site.mill", "footprint": ground,
            "floors": [{ "index": 0 }, { "index": 1, "z_offset_m": 4 }] } });
        for (room, floor) in [("room.gate", 0), ("room.shed", 1)] {
            entries[room]["def"]["surface"] = json!({ "floor": ["structure.mill", floor] });
        }
        entries["exit.farm_road"]["def"]["portal"] =
            json!({ "at": [[30, 50, 0], [30, 80, 0]], "timed": ["foot"] });
        entries["exit.gate_shed"]["def"]["portal"] =
            json!({ "mode": "ramp", "at": [[50, 30, 0], [50, 30, 4]], "dz_m": 4 });
    })));
    let gate = room(&tw, "West Gate");
    let ann = player(&mut tw, "Ann", gate);
    assert_eq!(tw.world().exits_of(gate).len(), 2, "the ramp is there");
    assert_eq!(next_rooms(&mut tw, ann), []);
}

/// **Whoever may not go there does not see into it**: a hook of another module (a home, a scene,
/// custody) and a room that is not open are asked about as for the step.
#[test]
fn a_room_that_the_viewer_may_not_enter_is_not_next() {
    let veto = TravelVetoState::default();
    let packs = changed_west(|entries| {
        entries["room.shed"]["def"]["access"] = json!("restricted");
        entries["room.yard"] = json!({ "kind": "room", "def": { "name": "Yard", "surface": "ground",
            "footprint": { "rect": [[0, 10], [10, 50]] } } });
        entries["exit.gate_yard"] = json!({ "kind": "exit", "def": {
            "from": "room.gate", "to": "room.yard",
            "names": ["Yard <YARD>;yard", "Gate <GATE>;gate"] } });
    });
    let mut mods = modules(packs);
    mods.insert(0, Box::new(TravelVetoModule(veto.clone())));
    let mut tw = TestWorld::with_modules(mods);
    tw.set_now(T0);
    let _ = tw.fire_due(T0 * 1000);
    let gate = room(&tw, "West Gate");
    let [ann, bob] = ["Ann", "Bob"].map(|name| player(&mut tw, name, gate));
    let staff = tw.world_mut().get_mut(bob).unwrap();
    staff.powers.insert(mush_core::Powers::SIM_ADMIN);
    let mut entries = |who: ObjId| -> Vec<String> {
        let mut all: Vec<_> = next_rooms(&mut tw, who).into_iter().map(|n| n.1).collect();
        all.sort();
        all
    };
    // The shed is not open: staff see into it.
    assert_eq!(entries(ann), ["room.yard"]);
    assert_eq!(entries(bob), ["room.shed", "room.yard"]);
    *veto.blocked_actor.lock().expect("lock") = Some(ann);
    assert_eq!(entries(ann), [""; 0]);
    assert_eq!(entries(bob), ["room.shed", "room.yard"]);
}
