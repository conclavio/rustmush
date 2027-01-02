//! The wait beside a disabled ship (owner, 2026-12-31): a voyage waits 30 real seconds after a won
//! encounter, and `+helm/resume` ends that.

use serde_json::{Value, json};

use super::*;
use tacsim::space::wreck_wait::WRECK_WAIT_WALL_S;

const WAITS: &str = "[SPACE] A disabled ship is in sight, so the voyage waits";
const WHOLE: &str = "[SPACE] A disabled ship is in sight, so the voyage waits 30 seconds";
const CLOSED: &str =
    "[SPACE] Interdiction contact cleared; local bubble closed and transit burn resumed.";
const RESUMED: &str = "The ship no longer waits. The voyage goes on once the encounter is over.";
const NOTHING: &str =
    "Nothing waits here. The voyage goes on by itself once the encounter is over.";

fn frame(rig: &mut Rig, who: ObjId) -> Value {
    query_space_panel(&mut rig.tw, who, tacsim::space::SPACE_COCKPIT_FEED)
}

/// The row of `+helm/resume`: whether it can be given, and the line that refuses it.
fn row(frame: &Value) -> Option<(bool, Option<String>)> {
    let rows = frame["orders"].as_array().expect("the orders");
    let row = rows.iter().find(|row| row["order"] == "+helm/resume")?;
    let line = row["refusal"].as_u64().map(|place| {
        let line = &frame["order_refusals"][usize::try_from(place).expect("a place")];
        line.as_str().expect("a line").to_owned()
    });
    Some((row["can_give"] == true, line))
}

/// One second on, landed: what `who` heard.
fn second(rig: &mut Rig, who: ObjId) -> String {
    let (heard, submits) = one_second(rig, who);
    land_quietly(rig, &submits);
    heard
}

fn cruises(rig: &Rig, hull: ObjId) -> bool {
    let state = journey(&rig.tw, hull).map(|journey| journey.state().clone());
    matches!(state, Some(mush_sim::JourneyState::Cruising))
}

/// What a crew can read of the wait: the two keys and the row.
fn told(rig: &mut Rig, who: ObjId) -> (Value, Value, Option<(bool, Option<String>)>) {
    let frame = frame(rig, who);
    let row = row(&frame);
    (frame["goes_on_in_s"].clone(), frame["hold"].clone(), row)
}

/// A ship at Kirkwood whose customs are done, in the second in which the wait begins: the corvette
/// has disabled the raider and nothing flies any more. Answers what the pilot heard in it.
fn at_the_wreck() -> (Rig, ObjId, ObjId, String) {
    let (mut rig, pilot, hull, _) = hove_to_at_the_picket("Waiter", 0);
    let ruling = customs_ruling(&mut rig, pilot, "+helm/submit");
    assert!(ruling.contains("customs clearance granted"), "{ruling}");
    let _ = run(&mut rig.tw, pilot, "+tac/pdc auto");
    let _ = run(&mut rig.tw, pilot, "+helm/heading 180 0");
    let heard = until_it_waits(&mut rig, pilot, hull);
    (rig, pilot, hull, heard)
}

fn until_it_waits(rig: &mut Rig, pilot: ObjId, hull: ObjId) -> String {
    for _ in 0..180 {
        let heard = second(rig, pilot);
        if wait_left(rig, hull).is_some() {
            return heard;
        }
        assert!(!heard.contains(WAITS) && !cruises(rig, hull), "{heard}");
    }
    panic!("the voyage never waited");
}

/// **The wait runs for thirty seconds, each of them in the frame, and then the voyage goes on by
/// itself.** The crew is told once, with both orders.
#[test]
fn a_won_encounter_waits_thirty_seconds_beside_the_wreck() {
    let (mut rig, pilot, hull, heard) = at_the_wreck();
    assert_eq!(heard.matches(WHOLE).count(), 1, "{heard}");
    for order in ["`+helm/approach derelict`", "`+helm/resume`"] {
        assert!(heard.contains(order), "{heard}");
    }
    let began = rig.tw.world().now();
    for left in (1..=WRECK_WAIT_WALL_S).rev() {
        let frame = frame(&mut rig, pilot);
        assert_eq!(frame["goes_on_in_s"], json!(left));
        assert_eq!(frame["hold"], Value::Null);
        assert_eq!(frame["mode"], "bubble");
        assert_eq!(row(&frame), Some((true, None)));
        if left == 24 {
            verify_or_bless_space_fixture("space_cockpit_waiting.json", &frame);
        }
        assert!(!cruises(&rig, hull));
        let heard = second(&mut rig, pilot);
        assert!(!heard.contains(WAITS), "told once: {heard}");
        assert_eq!(heard.contains(CLOSED), left == 1, "{left}: {heard}");
    }
    assert_eq!(rig.tw.world().now() - began, WRECK_WAIT_WALL_S);
    assert!(cruises(&rig, hull));
    let frame = frame(&mut rig, pilot);
    assert_eq!(frame["mode"], "passage");
    for key in ["goes_on_in_s", "hold", "interdictor"] {
        assert_eq!(frame.get(key), Some(&Value::Null), "{key}");
    }
    assert_eq!(row(&frame), None);
}

/// **`+helm/resume` goes on within a second**, and the ship comes as much earlier as she did not
/// wait. It is refused when nothing waits, and to a station that does not steer.
#[test]
fn going_on_ends_the_wait_and_the_ship_comes_earlier() {
    let (mut rig, pilot, hull, _) = at_the_wreck();
    let arrival = |rig: &Rig| {
        let journey = journey(&rig.tw, hull).expect("her journey");
        journey.arrival_at().expect("an hour of arrival")
    };
    while !cruises(&rig, hull) {
        let _ = second(&mut rig, pilot);
    }
    let waited = arrival(&rig);
    let refused = run(&mut rig.tw, pilot, "+helm/resume");
    assert!(refused.contains(NOTHING), "{refused}");

    let (mut rig, pilot, hull, _) = at_the_wreck();
    let gunner = orders::aboard(&mut rig, hull, "Gunner");
    let _ = run(&mut rig.tw, pilot, "+helm/station tactical=Gunner");
    let no = "Your bridge station (tactical) does not control the movement channel.".to_owned();
    let theirs = frame(&mut rig, gunner);
    assert_eq!(row(&theirs), Some((false, Some(no.clone()))));
    assert!(run(&mut rig.tw, gunner, "+helm/resume").contains(&no));
    assert_eq!(wait_left(&rig, hull), Some(WRECK_WAIT_WALL_S));

    // The corvette's last rounds are still on their way, and the encounter outlasts them.
    for _ in 0..10 {
        let _ = second(&mut rig, pilot);
    }
    let heard = run(&mut rig.tw, pilot, "+helm/resume");
    assert!(heard.contains(RESUMED), "{heard}");
    let told = frame(&mut rig, gunner);
    assert_eq!(told["goes_on_in_s"], Value::Null);
    assert_eq!(row(&told), None);
    let refused = run(&mut rig.tw, pilot, "+helm/resume");
    assert!(refused.contains(NOTHING), "{refused}");
    let heard = second(&mut rig, pilot);
    assert!(heard.contains(CLOSED), "{heard}");
    assert!(cruises(&rig, hull));
    // Nineteen seconds less, at 3,600 seconds of the game each.
    assert_eq!(waited - arrival(&rig), 19 * 3_600);
}

/// **Another ship that comes during the wait changes nothing for the one that waits.** The second has
/// customs of its own to settle, and then a wait of its own.
#[test]
fn a_ship_that_comes_during_the_wait_has_its_own() {
    let (mut rig, pilot, hull, _) = at_the_wreck();
    let other = self::pilot(&mut rig, "Second", 2);
    let _ = run(&mut rig.tw, other, "+coop/enroll Second Tug");
    let charter = tacsim::port::live_charter(rig.tw.world(), other).expect("a charter");
    let row = port_map(&rig.tw, "ceres_port")
        .hulls
        .into_iter()
        .find(|row| row.hull == charter.hull.0)
        .expect("her row");
    load(&mut rig, &row, 55, 25);
    board_as(&mut rig, other, "Second Tug");
    let left = wait_left(&rig, hull).expect("the first one waits");
    let _ = undock_and_burn(&mut rig, other, charter.hull);
    let mut came = None;
    for left in (0..left).rev() {
        let _ = second(&mut rig, pilot);
        if came.is_none() && picket_status(&rig.tw, charter.hull).is_some() {
            came = Some(left);
        }
        let waits = (left > 0).then_some(left);
        assert_eq!(wait_left(&rig, hull), waits, "the first one's seconds");
        assert_eq!(wait_left(&rig, charter.hull), None);
    }
    assert!(
        came.is_some_and(|left| left > 0),
        "it came in time: {came:?}"
    );
    assert!(cruises(&rig, hull) && !cruises(&rig, charter.hull));

    // The second heaves to and is cleared, and then it waits beside the same wreck.
    let _ = run(&mut rig.tw, other, "+helm/thrust 200 -1000 0 0");
    for _ in 0..6 {
        let _ = second(&mut rig, other);
    }
    let _ = run(&mut rig.tw, other, "+helm/thrust 0");
    let brake = drain_space_and_industry(&mut rig.tw);
    land_quietly(&mut rig, &brake);
    let ruling = customs_ruling(&mut rig, other, "+helm/submit");
    assert!(ruling.contains("customs clearance granted"), "{ruling}");
    if wait_left(&rig, charter.hull).is_none() {
        let _ = until_it_waits(&mut rig, other, charter.hull);
    }
    assert!(!cruises(&rig, charter.hull));
}

/// **A restart in the middle of the wait takes at most two seconds of it away**, however long the
/// server was down.
#[test]
fn a_restart_in_the_middle_of_the_wait_goes_on_with_it() {
    let (mut rig, pilot, hull, _) = at_the_wreck();
    for _ in 0..12 {
        let _ = second(&mut rig, pilot);
    }
    assert_eq!(wait_left(&rig, hull), Some(18));
    let mut rig = reboot_with(rig, Roster::default());
    assert_eq!(wait_left(&rig, hull), Some(18));
    let _ = rig.tw.connect(pilot);
    let down = rig.tw.world().now() + 90;
    fire_at(&mut rig, down);
    let left = wait_left(&rig, hull).expect("it still waits");
    assert!((16..=18).contains(&left), "{left}");
    assert_eq!(frame(&mut rig, pilot)["goes_on_in_s"], json!(left));
    for _ in 1..left {
        let _ = second(&mut rig, pilot);
        assert!(!cruises(&rig, hull));
    }
    let _ = second(&mut rig, pilot);
    assert!(cruises(&rig, hull));
}

/// **With nobody connected the wait is as long, and it ends by itself.**
#[test]
fn the_wait_runs_out_while_nobody_is_connected() {
    let (mut rig, pilot, hull, _) = at_the_wreck();
    let conns: Vec<u64> = (1..=64)
        .filter(|conn| rig.tw.engine().actor_of(*conn) == Some(pilot))
        .collect();
    for conn in conns {
        let down = mush_core::Inbound::ConnDown {
            conn,
            actor: pilot,
            reason: mush_core::DisconnectKind::Quit,
        };
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        rig.tw.engine_mut().step(down, &mut out, &mut fx);
    }
    end_session(&mut rig, pilot);
    assert!(!rig.tw.world().is_connected(pilot));
    for second in 1..=WRECK_WAIT_WALL_S {
        assert!(!cruises(&rig, hull), "after {second} seconds");
        let next = rig.tw.world().now() + 1;
        fire_at(&mut rig, next);
    }
    assert!(cruises(&rig, hull));
}

/// **An order of thrust ends the flight of an approach and not its hold**, and the bridge is told.
/// The hold counts from the press, and the seconds of the wait are not sent beside it.
#[test]
fn a_burn_of_the_pilot_ends_the_flight_and_the_hold_runs_on() {
    let (mut rig, pilot, hull, _) = at_the_wreck();
    let wreck = {
        let book = rig
            .tw
            .world()
            .module_state::<tacsim::space::SpaceBubbleBook>();
        let active = book.expect("the book").active_for_hull(hull);
        let picket = active.and_then(|active| active.picket.as_ref());
        picket.expect("a picket").raider_ship_id.clone()
    };
    let approach = run(&mut rig.tw, pilot, &format!("+helm/approach {wreck}"));
    assert!(approach.contains("Braking approach ordered"), "{approach}");
    let approaching = frame(&mut rig, pilot);
    let hold = |flies: bool, left: i64| json!({ "id": wreck, "flies": flies, "left_s": left });
    assert_eq!(approaching["hold"], hold(true, 60));
    assert_eq!(approaching["goes_on_in_s"], Value::Null);
    assert_eq!(row(&approaching), Some((true, None)));
    verify_or_bless_space_fixture("space_cockpit_approach.json", &approaching);

    let cut = run(&mut rig.tw, pilot, "+helm/thrust 0");
    assert!(
        cut.contains("[HELM] The approach has ended: the pilot has the helm."),
        "{cut}"
    );
    assert_eq!(frame(&mut rig, pilot)["hold"], hold(false, 60));
    let burn = run(&mut rig.tw, pilot, "+helm/thrust 300");
    assert!(!burn.contains("approach has ended"), "once: {burn}");
    for left in (1..60).rev() {
        let _ = second(&mut rig, pilot);
        let frame = frame(&mut rig, pilot);
        assert_eq!(frame["hold"]["left_s"], json!(left));
        assert_eq!(frame["hold"]["flies"], false);
        assert_ne!(
            frame["thrust_permille"],
            json!(0),
            "it burns as it was told"
        );
    }
    let _ = second(&mut rig, pilot);
    assert!(cruises(&rig, hull), "the wait has run out beside the hold");
}

/// **Two crews beside one wreck**: each waits on its own, and one goes on while the other docks,
/// takes the wreck into the collar and tows it. What holds a ship is refused by its own words.
#[test]
fn two_crews_go_on_each_by_their_own_order() {
    let SalvageScene {
        mut rig,
        pilot_a,
        pilot_b,
        hull_a,
        raider_hull,
        ..
    } = salvage_scene();
    let hull_b = tacsim::port::live_charter(rig.tw.world(), pilot_b)
        .expect("her charter")
        .hull;
    let refusal = |rig: &mut Rig, who: ObjId| {
        let read = frame(rig, who);
        let (may, line) = row(&read).expect("something holds the ship");
        assert!(!may);
        let line = line.expect("a line");
        let heard = run(&mut rig.tw, who, "+helm/resume");
        assert!(heard.contains(&line), "the row says it too: {heard}");
        line
    };

    let dock = run(&mut rig.tw, pilot_a, "+helm/dock derelict");
    assert!(dock.contains("Initiated 60 fps"), "{dock}");
    assert!(refusal(&mut rig, pilot_a).contains("`+helm/dock abort`"));
    let _ = run(&mut rig.tw, pilot_a, "+helm/dock abort");

    // The other goes on, out of an approach whose minute has not run out.
    let heard = run(&mut rig.tw, pilot_b, "+helm/resume");
    assert!(heard.contains(RESUMED), "{heard}");
    for _ in 0..10 {
        let _ = second(&mut rig, pilot_a);
        if cruises(&rig, hull_b) {
            break;
        }
    }
    assert!(cruises(&rig, hull_b));
    assert!(!cruises(&rig, hull_a), "the first one stays");

    let _ = run(&mut rig.tw, pilot_a, "+helm/approach derelict");
    for _ in 0..3 {
        let _ = second(&mut rig, pilot_a);
    }
    let clamp = clamp_derelict(&mut rig, pilot_a, hull_a, "derelict");
    assert!(clamp.contains("Hard dock"), "{clamp}");
    let name = mush_core::output::display_name(rig.tw.world(), raider_hull);
    let collar = format!("{name} is in the collar. Tow it or let it go first.");
    assert_eq!(refusal(&mut rig, pilot_a), collar);
    let held = frame(&mut rig, pilot_a);
    assert_eq!(held["hold"]["id"], held["clamp"]["contact_id"]);
    assert_eq!(held["hold"]["left_s"], json!(60));
    for _ in 0..5 {
        let _ = second(&mut rig, pilot_a);
        assert_eq!(frame(&mut rig, pilot_a)["goes_on_in_s"], Value::Null);
    }

    let towed = run(&mut rig.tw, pilot_a, "+helm/tow");
    assert!(towed.contains("Tow line locked"), "{towed}");
    let submits = drain_space_and_industry(&mut rig.tw);
    land_quietly(&mut rig, &submits);
    assert_eq!(told(&mut rig, pilot_a), (Value::Null, Value::Null, None));
    let heard = second(&mut rig, pilot_a);
    assert!(heard.contains(CLOSED), "the line ends the wait: {heard}");
}

/// **A docking that ends without a clamp begins the wait anew**, also one that opens and ends
/// between two ticks, and so does a collar whose minute runs out with no line on the wreck.
#[test]
fn a_docking_without_a_clamp_begins_the_wait_anew() {
    let SalvageScene {
        mut rig,
        pilot_a,
        pilot_b,
        hull_a,
        ..
    } = salvage_scene();
    let _ = run(&mut rig.tw, pilot_b, "+helm/resume");
    // The approach's minute runs out, and the wait beside it has long done so.
    let over = |rig: &Rig| {
        let hold = told_hold(rig, hull_a);
        hold.is_none()
    };
    let ends = ["abort", "DOCK ABORT", "tape", "a minute"];
    for how in ends {
        let _ = run(&mut rig.tw, pilot_a, "+helm/approach derelict");
        for _ in 0..3 {
            let _ = second(&mut rig, pilot_a);
        }
        let dock = run(&mut rig.tw, pilot_a, "+helm/dock derelict");
        assert!(dock.contains("Initiated 60 fps"), "{how}: {dock}");
        match how {
            "a minute" => {
                for _ in 0..70 {
                    let _ = second(&mut rig, pilot_a);
                    if wait_left(&rig, hull_a).is_some() {
                        break;
                    }
                }
            }
            "tape" => {
                let session = {
                    let book = rig
                        .tw
                        .world()
                        .module_state::<tacsim::space::SpaceBubbleBook>();
                    let sessions = &book.expect("the book").docking_sessions;
                    sessions[&hull_a].challenge.session_id.clone()
                };
                let line = format!("+helm/dock tape {session} 00*10");
                let heard = run(&mut rig.tw, pilot_a, &line);
                assert!(heard.contains("not aligned"), "{heard}");
            }
            line => {
                let heard = run(&mut rig.tw, pilot_a, &format!("+helm/dock {line}"));
                assert!(heard.contains("aborted"), "{heard}");
            }
        }
        if how != "a minute" {
            assert_eq!(wait_left(&rig, hull_a), None, "{how}");
            let heard = second(&mut rig, pilot_a);
            // The approach still holds the ship, for longer than the wait that begins. The line
            // says the same seconds as the cockpit.
            let hold = frame(&mut rig, pilot_a)["hold"].clone();
            assert_eq!(hold["left_s"], json!(56), "{how}");
            assert_eq!(heard.matches(WAITS).count(), 1, "{how}: {heard}");
            assert!(heard.contains("waits 56 seconds"), "{how}: {heard}");
        }
        assert_eq!(
            wait_left(&rig, hull_a),
            Some(WRECK_WAIT_WALL_S),
            "{how}: the wait is whole again"
        );
    }

    let _ = run(&mut rig.tw, pilot_a, "+helm/approach derelict");
    for _ in 0..3 {
        let _ = second(&mut rig, pilot_a);
    }
    let clamp = clamp_derelict(&mut rig, pilot_a, hull_a, "derelict");
    assert!(clamp.contains("Hard dock"), "{clamp}");
    for _ in 0..59 {
        let _ = second(&mut rig, pilot_a);
        assert_eq!(wait_left(&rig, hull_a), None);
    }
    let heard = second(&mut rig, pilot_a);
    assert!(heard.contains("the collar lets go"), "{heard}");
    assert!(heard.contains(WHOLE), "{heard}");
    assert!(over(&rig));
    assert_eq!(wait_left(&rig, hull_a), Some(WRECK_WAIT_WALL_S));
}

/// **A wreck that the crew lets go takes the collar's hold with it**: no approach holds the ship
/// then, so a whole wait begins, and the frame counts it.
#[test]
fn a_wreck_let_go_by_hand_begins_the_wait_anew() {
    let SalvageScene {
        mut rig,
        pilot_a,
        pilot_b,
        hull_a,
        ..
    } = salvage_scene();
    let _ = run(&mut rig.tw, pilot_b, "+helm/resume");
    let _ = run(&mut rig.tw, pilot_a, "+helm/approach derelict");
    for _ in 0..3 {
        let _ = second(&mut rig, pilot_a);
    }
    let clamp = clamp_derelict(&mut rig, pilot_a, hull_a, "derelict");
    assert!(clamp.contains("Hard dock"), "{clamp}");
    let _ = second(&mut rig, pilot_a);
    let held = frame(&mut rig, pilot_a);
    assert_eq!(held["hold"]["left_s"], json!(59));
    assert_eq!(held["hold"]["flies"], false);

    let heard = run(&mut rig.tw, pilot_a, "+helm/tow release");
    assert!(heard.contains("released from derelict"), "{heard}");
    let heard = second(&mut rig, pilot_a);
    assert!(heard.contains(WHOLE), "{heard}");
    for left in (1..=WRECK_WAIT_WALL_S).rev() {
        let goes_on = Some((true, None));
        assert_eq!(told(&mut rig, pilot_a), (json!(left), Value::Null, goes_on));
        assert!(!cruises(&rig, hull_a));
        let _ = second(&mut rig, pilot_a);
    }
    assert!(cruises(&rig, hull_a));
}

/// What holds `hull` beside a wreck, by the record: the second in which it ends.
fn told_hold(rig: &Rig, hull: ObjId) -> Option<i64> {
    let book = rig
        .tw
        .world()
        .module_state::<tacsim::space::SpaceBubbleBook>()?;
    let entry = book.active_for_hull(hull)?.carriers.get(&hull)?;
    entry.holding_for_salvage_until_wall_s
}

/// **The hail of customs as a client reads it**: who hails, the speed and the distance. A recorded
/// frame for the three clients.
#[test]
fn the_hail_of_customs_names_the_corvette_and_its_bounds() {
    let (mut rig, pilot, _, _) = hove_to_at_the_picket("Payer", 2);
    let hailed = frame(&mut rig, pilot);
    let by = hailed["picket"]["by"].as_str().expect("in sight");
    let contacts = hailed["contacts"].as_array().expect("the contacts");
    let corvette = contacts.iter().find(|contact| contact["id"] == by);
    assert_eq!(corvette.expect("among them")["relation"], "neutral");
    assert_eq!(
        hailed["interdictor"],
        Value::Null,
        "customs hails, no other"
    );
    verify_or_bless_space_fixture("space_cockpit_customs.json", &hailed);
}
