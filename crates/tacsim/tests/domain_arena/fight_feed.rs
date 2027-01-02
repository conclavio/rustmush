//! What `arena.cockpit` says for the screen of a fight beside the arena's own frame: who leads, whom
//! the pilot may order, how long a square has to be held, and who else sits in the bay of a ship.
//! Every place that hands a pilot a frame says it.
//!
//! The samples `cockpit_hold.json`, `cockpit_detachment.json` and `arena_map_ground.json` come from
//! these stories (`TACSIM_BLESS=1` writes them).

use mush_core::{GOD, ObjId};
use serde_json::{Value, json};
use tacsim::arena::state::PartyId;
use tacsim::match_;

use crate::cockpit::{O1_SET_HOLD, Rig, dt_live_rig, fixture, y1_config};

impl Rig {
    fn feed(&self, n: usize) -> Value {
        self.query(self.pilot(n), tacsim::arena_bridge::FRAME_FEED)
    }

    /// The pilot's own machine is a wreck from the next frame on.
    fn wrecked(&mut self, n: usize) {
        let mut frame = self.held_frame(n);
        frame.wreck = true;
        frame.weapons.clear();
        self.push_frame(n, frame);
    }

    async fn all_heard(&mut self, pilots: usize) {
        for n in 0..pilots {
            assert!(self.frame_for(n).await, "pilot {n} gets a frame");
        }
    }
}

/// The keys of an object of the feed, in order.
fn keys(v: &Value) -> Vec<String> {
    let mut keys: Vec<String> = v
        .as_object()
        .map(|object| object.keys().cloned().collect())
        .unwrap_or_default();
    keys.sort();
    keys
}

/// Hold `web/src/lib/fixtures/cockpit/{name}` to a live frame, or write it under `TACSIM_BLESS=1`.
/// A live match is never the same twice, so the keys are held and not the figures.
fn hold_sample(name: &str, live: &Value, objects: &[&str]) {
    let path = fixture::dir().join(name);
    if std::env::var(fixture::BLESS).is_ok() {
        std::fs::write(&path, fixture::text(live)).expect("the sample is written");
    }
    let sample: Value =
        serde_json::from_str(&std::fs::read_to_string(&path).expect(name)).expect(name);
    assert_eq!(keys(&sample), keys(live), "{name}: the keys of the frame");
    for at in objects {
        let (held, now) = (sample.pointer(at), live.pointer(at));
        assert_eq!(
            held.map(keys),
            now.map(keys),
            "{name}: the keys at {at}; write it again with TACSIM_BLESS=1 and look at the clients"
        );
        assert!(
            held.is_some_and(|v| !v.is_null()),
            "{name} shows nothing at {at}"
        );
    }
}

/// A lead is told of the machines of their side and of no other, a pilot with a machine in the pod
/// beside theirs of that one, and who sits beside a person of none.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_pilot_is_told_whom_they_may_order() {
    let mut rig = Rig::boot_with(4, y1_config());
    rig.fly_with_ai(3, 1, 4).await;
    rig.all_heard(4).await;
    let red: Vec<String> = (1..=4)
        .map(|slot| rig.slot_callsign(PartyId::RED, slot))
        .collect();
    let blue: Vec<String> = (1..=4)
        .map(|slot| rig.slot_callsign(PartyId::BLUE, slot))
        .collect();

    let lead = rig.feed(0);
    assert_eq!(lead["leads"], json!(true));
    assert_eq!(
        lead["command"],
        json!({ "squads": [{ "id": "red-1", "units": [red[3]] }], "wingman": null })
    );
    // Slot 2 sits beside slot 1, which a person flies.
    let beside_a_person = rig.feed(1);
    assert_eq!(beside_a_person["leads"], json!(false));
    assert_eq!(beside_a_person.get("command"), None);
    assert!(rig.say(1, "order all hold").contains("no squad to order"));
    // Slot 3 sits beside slot 4, which a machine flies.
    let pair = rig.feed(2);
    assert_eq!(pair["leads"], json!(false));
    assert_eq!(pair["command"], json!({ "squads": [], "wingman": red[3] }));
    let other = rig.feed(3);
    assert_eq!(other["leads"], json!(true));
    let text = other["command"].to_string();
    for word in &red {
        assert!(!text.contains(word), "no red machine in blue's: {text}");
    }
    for word in &blue[1..] {
        assert!(text.contains(word), "{word} in {text}");
    }

    // A wreck orders nobody, and may still give the match up.
    rig.wrecked(0);
    let wreck = rig.feed(0);
    assert_eq!(wreck["wreck"], json!(true));
    assert_eq!(wreck["leads"], json!(true));
    assert_eq!(wreck.get("command"), None);
}

/// Five machines are two squads, each with its own.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_side_of_five_machines_has_two_squads() {
    let mut rig = Rig::boot_with(2, y1_config());
    rig.fly_with_ai(1, 1, 6).await;
    rig.all_heard(2).await;
    let command = rig.feed(0)["command"].clone();
    let squads = command["squads"].as_array().expect("squads").clone();
    let said: Vec<(String, usize)> = squads
        .iter()
        .map(|squad| {
            (
                squad["id"].as_str().expect("an id").to_owned(),
                squad["units"].as_array().map_or(0, Vec::len),
            )
        })
        .collect();
    assert_eq!(said, [("red-1".to_owned(), 3), ("red-2".to_owned(), 2)]);
    assert!(rig.say(0, "order red-2 hold").starts_with("Ordered red-2"));
}

/// A side of people alone has a lead, and nobody to order.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_lead_without_machines_leads_and_orders_nobody() {
    let mut rig = Rig::boot(2);
    rig.fly().await;
    rig.all_heard(2).await;
    for n in 0..2 {
        let frame = rig.feed(n);
        assert_eq!(frame["leads"], json!(true));
        assert_eq!(frame.get("command"), None, "{frame}");
    }
}

/// In a detachment its own prefills say who is ordered. Who leads the side stays said, and the
/// leader of the detachment can be another.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_detachment_takes_the_place_of_the_squad_and_not_of_the_lead() {
    let mut rig = dt_live_rig().await;
    assert!(rig.feed(0).get("command").is_some());
    let pushed = Rig::panel(&rig.events(0, "+sortie/practice")).expect("a frame");
    assert!(pushed.get("detachment").is_some());
    assert_eq!(pushed["leads"], json!(true));
    assert_eq!(pushed.get("command"), None);
    assert_eq!(rig.feed(1)["leads"], json!(false));

    let machine = rig.feed(0)["detachment"]["slots"][1]["order_prefill"]
        .as_str()
        .expect("a prefill")
        .to_owned();
    rig.say(0, &format!("{machine}ADVANCE A"));
    hold_sample(
        "cockpit_detachment.json",
        &rig.feed(1),
        &["/detachment", "/detachment/slots/0", "/detachment/my_order"],
    );

    // The first pilot is out of the fight: the detachment has another leader, the side has not.
    rig.wrecked(0);
    rig.say(1, "+sortie/roster");
    let second = rig.feed(1);
    assert_eq!(second["detachment"]["leader_slot"], json!(2));
    assert_eq!(second["leads"], json!(false));
    assert_eq!(rig.feed(0)["leads"], json!(true));
}

/// A hold names its square and the seconds to hold it; a skirmish has neither. All the ways by which
/// a frame comes say so.
#[tokio::test(flavor = "current_thread", start_paused = true)]
async fn a_hold_says_how_long_the_square_has_to_be_held() {
    let mut rig = Rig::boot_with(2, y1_config());
    rig.say(0, "sim team red");
    rig.say(1, "sim team blue");
    assert_eq!(rig.say(0, "sim mode hold"), O1_SET_HOLD);
    rig.say(0, "sim ai 6");
    for line in [
        "RA=124 97 90",
        "RB=122 92 90",
        "BA=150 99 270",
        "BB=152 104 270",
        "BC=148 92 270",
    ] {
        let said = rig.staff(&format!("@arena/pose {line}"));
        assert!(said.contains("opens at cell"), "{said}");
    }
    rig.say(0, "sim start");
    rig.walk_to(0, match_::RED_ROOM_ENTRY);
    rig.walk_to(1, match_::BLUE_ROOM_ENTRY);
    rig.say(0, "board");
    rig.say(1, "board");
    rig.all_heard(2).await;
    rig.say(0, "startup");
    rig.say(1, "startup");
    assert!(rig.powered(0).await && rig.powered(1).await);
    let seen = |frame: &Value| {
        frame["contacts"].as_array().is_some_and(|rows| {
            rows.len() > 3 && rows.iter().any(|row| row["relation"] == json!("hostile"))
        })
    };
    for _ in 0..3_000 {
        if seen(&rig.feed(0)) {
            break;
        }
        rig.pump();
        tokio::time::sleep(std::time::Duration::from_millis(10)).await;
    }
    let frame = rig.feed(0);
    assert!(seen(&frame), "the sides see each other: {frame}");
    assert_eq!(frame["objective"]["hold_s"], json!(120));
    assert_eq!(frame["objective"]["letter"], json!("B"));
    let hostile = frame["contacts"]
        .as_array()
        .and_then(|rows| {
            rows.iter()
                .find(|row| row["relation"] == json!("hostile"))
                .and_then(|row| row["designator"].as_str())
        })
        .expect("a hostile")
        .to_owned();
    rig.say(0, &format!("lock {hostile}"));
    rig.say(0, "fire all when odds >= 60 and target = best_hostile");
    for _ in 0..3_000 {
        let now = rig.feed(0);
        if !now["lock"].is_null() && now["rules"].as_array().is_some_and(|all| !all.is_empty()) {
            break;
        }
        rig.pump();
        tokio::time::sleep(std::time::Duration::from_millis(10)).await;
    }
    let frame = rig.feed(0);
    assert!(!frame["lock"].is_null(), "{frame}");
    hold_sample(
        "cockpit_hold.json",
        &frame,
        &[
            "/objective",
            "/command",
            "/command/squads/0",
            "/weapons/0",
            "/rules/0",
            "/mind",
        ],
    );
    for line in ["status", "view", "contacts"] {
        let pushed = Rig::panel(&rig.events(0, line)).expect(line);
        assert_eq!(pushed["objective"]["hold_s"], json!(120), "{line}");
        assert_eq!(pushed["leads"], json!(true), "{line}");
        assert!(pushed.get("command").is_some(), "{line}");
    }

    let map = rig.query(rig.pilot(0), "arena.map");
    assert_eq!((&map["width"], &map["height"]), (&json!(256), &json!(256)));
    fixture::pinned(
        "arena_map_ground.json",
        &std::fs::read_to_string(fixture::dir().join("arena_map_ground.json")).unwrap_or_default(),
        // On one line: nobody reads 65,536 cells, and it is a third smaller.
        &format!("{map}\n"),
    );
}

/// From a bay aboard a ship every frame names the bay, whatever asked for it, and whether another
/// person sits in a pod there. Nobody there leads a side or orders a squad of the center.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn every_frame_from_a_ships_bay_names_the_bay() {
    use crate::driving_rig::{cid, pilot, prospector, run, stocked, teleport};

    let mut rig = stocked();
    let (captain, ship) = prospector(&mut rig, "Captain", 1, "Sparrow");
    let guest = pilot(&mut rig, "Guest", 2);
    let bay = ObjId(ship.rooms[&cid("engineering")]);
    teleport(&mut rig.tw, captain, bay);
    teleport(&mut rig.tw, guest, bay);
    run(&mut rig.tw, captain, "sim team red");
    let claimed = run(&mut rig.tw, guest, "sim team red");
    assert!(claimed.contains("You claim red pod"), "{claimed}");
    run(&mut rig.tw, captain, "sim start");
    let (match_id, unit) = {
        let book = rig
            .tw
            .world()
            .module_state::<match_::MatchBook>()
            .expect("the book");
        let seat = book.ship_sims().seat_of(captain).expect("a seat");
        (seat.match_id, seat.unit)
    };
    let mut frame = fixture::frame();
    frame.unit = unit;
    let tasks = rig
        .tw
        .world()
        .module_state::<tacsim::arena_bridge::ArenaRegistry>()
        .expect("the registry")
        .tasks()
        .clone();
    assert!(tasks.stage(tacsim::arena_task::ArenaOut::Frames {
        match_id,
        frames: vec![(captain, frame)],
        now_ms: 0,
        observer: None,
    }));
    let events = rig.tw.apply(mush_core::WorldCommand::ModuleAsyncDone {
        module: smol_str::SmolStr::new_static(tacsim::arena_bridge::MODULE),
        actor: GOD,
        correlation: 0,
        payload: tacsim::arena_bridge::EGRESS_PAYLOAD.to_owned(),
    });
    let named = |what: &str, frame: &Value, others: bool| {
        assert_eq!(frame["ship_sim"]["hull_name"], json!("Sparrow"), "{what}");
        assert_eq!(frame["ship_sim"]["others"], json!(others), "{what}");
        for key in ["leads", "command", "detachment"] {
            assert_eq!(frame.get(key), None, "{what}: {key}");
        }
    };
    named("the pulse", &Rig::panel(&events).expect("a push"), true);
    for line in ["scan ba", "status", "view", "contacts", "range"] {
        let events = rig.tw.run(captain, line);
        let pushed = Rig::panel(&events);
        named(line, &pushed.expect(line), true);
    }
    run(&mut rig.tw, guest, "exit");
    let events = rig.tw.run(captain, "status");
    named("alone", &Rig::panel(&events).expect("a frame"), false);
}
