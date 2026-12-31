//! **`port.jobs`, held to its commands** (doc 53 unit CL.24): every gate of the feed at the turns of a
//! haul, an escort, a survey, a retrieval, a fare and a hire, who reads which job, and whom a change is
//! told to.
//!
//! **Seeds**: money by `@econ/mint`, a poster's rig by `@asset/transfer`, and stock by staff, as the
//! stories of EX.5 to EX.7b have them; the seat of a hire in a rig; the custody of a hire.

use std::collections::BTreeMap;

use mush_core::{Audience, ObjId, StateFamilyHandle, WorldEvent};
use mush_proto::OutputEvent;
use serde_json::{Value, json};
use tacsim::port_jobs_feed::PORT_JOBS_FEED;
use tacsim::services::escort;

use crate::driving_rig::{
    Rig, command, drain, file_and_launch, fire, handles, land_all, land_composed, load, pilot,
    port_map, prospector, run, seed_hold, set_rate, staff_hand, station_room, stocked,
    stocked_tuned, sweep, teleport, to_ic,
};
use crate::ex6_haul::{account, mint};
use crate::ex7_wages::{MENDES, OKONKWO, day, npc};

use crate::gate_names::{at, gates_in};
use crate::support::{NO_ERRAND, mark_over, said_of_work};

/// Every gate of the feed: its section, the kind of its row (none where all rows are of one), where in
/// the row it stands, its act, and the command that asks the same. A name in braces is a field beside
/// the gate or of the row.
pub(crate) const GATES: [(&str, &str, &str, &str, &str); 14] = [
    ("board", "haul", "", "take", "+haul/accept {job} go"),
    (
        "board",
        "escort",
        "",
        "take",
        "+escort/accept {job} with={hull} go",
    ),
    (
        "board",
        "escort",
        "/escort/with/*",
        "take",
        "+escort/accept {job} with={hull_id} go",
    ),
    ("board", "survey", "", "take", "+survey/accept {job} go"),
    ("board", "retrieval", "", "take", "+salvage/accept {job} go"),
    ("board", "passage", "", "take", "+passage/offer {job}"),
    ("work", "haul", "", "deliver", "+haul/deliver {job} go"),
    ("work", "haul", "", "withdraw", "+haul/withdraw {job} go"),
    (
        "work",
        "escort",
        "",
        "withdraw",
        "+escort/withdraw {job} go",
    ),
    ("work", "survey", "", "withdraw", "+survey/cancel {job} go"),
    (
        "crew_for_hire",
        "",
        "",
        "hire",
        "+sortie/hire {person}={terms_hash}",
    ),
    ("crew", "", "", "board", "+sortie/board {person}"),
    ("crew", "", "", "unseat", "+sortie/unseat {person}"),
    ("crew", "", "", "discharge", "+sortie/discharge {person}"),
];

const SECTIONS: [&str; 4] = ["board", "work", "crew_for_hire", "crew"];

/// One act that the feed speaks of.
#[derive(Debug)]
struct Offer {
    command: String,
    /// The line with which it would be refused, none when it would be taken.
    blocked: Option<String>,
}

fn rows<'a>(frame: &'a Value, section: &str) -> &'a [Value] {
    let rows = frame[section]["rows"].as_array();
    rows.unwrap_or_else(|| panic!("no {section}: {frame}"))
}

/// The acts that `row` of `section` speaks of. A gate that is in no row of [`GATES`] fails here.
fn offers_of(section: &str, row: &Value) -> Vec<Offer> {
    let mut offers = Vec::new();
    for (of, kind, path, act, command) in GATES {
        if of != section || (!kind.is_empty() && row["kind"] != kind) {
            continue;
        }
        // Of an escort as a whole, the hull that is asked about is the player's first, and one that
        // is not theirs when they have none.
        let hull = row["escort"]["with"][0]["hull_id"].as_str().unwrap_or("#1");
        for gate in at(row, path) {
            let Some(can) = gate[format!("can_{act}")].as_bool() else {
                continue;
            };
            let blocked = gate[format!("{act}_blocked_text")].as_str();
            assert_eq!(can, blocked.is_none(), "{section} {act}: {gate}");
            let word = |v: &Value| v.as_str().unwrap_or("?").to_owned();
            let command = command
                .replace("{hull}", hull)
                .replace("{hull_id}", &word(&gate["hull_id"]))
                .replace("{job}", &word(&row["job"]))
                .replace("{person}", &word(&row["person"]["id"]))
                .replace("{terms_hash}", &word(&row["terms_hash"]));
            offers.push(Offer {
                command,
                blocked: blocked.map(str::to_owned),
            });
        }
    }
    assert_eq!(
        offers.len(),
        gates_in(row),
        "a gate is in no row of the table: {row}"
    );
    offers
}

fn offers(frame: &Value) -> Vec<Offer> {
    let sections = SECTIONS.into_iter();
    sections
        .flat_map(|section| {
            let rows = rows(frame, section).iter();
            rows.flat_map(move |row| offers_of(section, row))
                .collect::<Vec<_>>()
        })
        .collect()
}

/// Everything that `who` reads of the feed, with the board of `venue`.
fn jobs(rig: &mut Rig, who: ObjId, venue: &str) -> Value {
    let asked = json!({ "sections": SECTIONS, "venue": venue });
    crate::support::pull_feed(&mut rig.tw, who, PORT_JOBS_FEED, asked)
}

/// **Every act that the feed says no to is refused with the text beside it**, and none of the refusals
/// changes the feed.
fn agree(rig: &mut Rig, who: ObjId, venue: &str) -> Value {
    let shown = jobs(rig, who, venue);
    for Offer { command, blocked } in offers(&shown) {
        let Some(blocked) = blocked else {
            continue;
        };
        let events = rig.tw.run(who, &command);
        let said = rig.tw.seen_by(&events, who).join("\n");
        assert_eq!(said.trim(), blocked.trim(), "{command}");
    }
    assert_eq!(jobs(rig, who, venue), shown, "a refusal changed something");
    shown
}

/// The one row of `section` that `is_it` finds.
fn row<'a>(frame: &'a Value, section: &str, is_it: impl Fn(&Value) -> bool) -> &'a Value {
    let mut found = rows(frame, section).iter().filter(|row| is_it(row));
    let first = found.next();
    assert!(found.next().is_none(), "two rows of {section}: {frame}");
    first.unwrap_or_else(|| panic!("no such row of {section}: {frame}"))
}

fn of_kind(kind: &'static str) -> impl Fn(&Value) -> bool {
    move |row| row["kind"] == kind
}

/// The first command that starts with `words`, which the feed must say would be taken.
fn offered(frame: &Value, words: &str) -> String {
    let offers = offers(frame);
    let offer = offers.iter().find(|offer| offer.command.starts_with(words));
    let offer = offer.unwrap_or_else(|| panic!("no {words}: {offers:?}"));
    assert_eq!(offer.blocked, None, "{}", offer.command);
    offer.command.clone()
}

/// The numbers that `panel.changed` last gave each player for their jobs and their crew.
#[derive(Default)]
struct Heard(BTreeMap<ObjId, [u64; 2]>);

/// Who is told of what since the last time.
struct News {
    work: Vec<ObjId>,
    crew: Vec<ObjId>,
}

impl Heard {
    fn news(&mut self, rig: &mut Rig) -> News {
        let now = rig.tw.world().now().saturating_add(2);
        rig.tw.set_now(now);
        let mut out = mush_core::Outbox::new();
        let engine = rig.tw.engine_mut();
        mush_core::panel_changes::send_due(&mut engine.world, &engine.registry, &mut out);
        let mut told: [Vec<ObjId>; 2] = Default::default();
        for (audience, event) in out.events() {
            let (Audience::Actor(who), OutputEvent::Panel { feed, data, .. }) = (audience, event)
            else {
                continue;
            };
            if feed.as_str() != "panel.changed" {
                continue;
            }
            let count = |section: &str| data["revisions"][section].as_u64().unwrap_or(0);
            let new = [count("port.jobs/work"), count("port.jobs/crew")];
            let old = self.0.insert(*who, new).unwrap_or_default();
            for (section, told) in told.iter_mut().enumerate() {
                if new[section] != old[section] {
                    told.push(*who);
                }
            }
        }
        let [mut work, mut crew] = told;
        work.sort();
        crew.sort();
        News { work, crew }
    }
}

/// Tell the world that one typed record landed, as the world task does. The rigs install without it.
fn announce<K: 'static, V: 'static>(rig: &mut Rig, family: &StateFamilyHandle<K, V>, key: &str) {
    let event = WorldEvent::ActionStateChanged {
        owner: family.owner().clone(),
        family: family.descriptor().id().clone(),
        keys: vec![key.into()],
    };
    let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
    let engine = rig.tw.engine_mut();
    engine.emit_world_event(&event, &mut out, &mut fx);
}

/// Staff take all that `who` could spend.
fn emptied(rig: &mut Rig, who: ObjId) {
    let wallet = account(rig, who);
    let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
    let left = economy
        .and_then(|economy| economy.snapshot().account(wallet)?.available())
        .map_or(0, mush_economy::Amount::minor);
    let treasury = port_map(&rig.tw, "ceres_port").treasury;
    let treasury = treasury.expect("a treasury");
    let line = format!("@econ/pay {}={treasury} {left}", wallet.0);
    let out = run(&mut rig.tw, mush_core::GOD, &line);
    assert!(!out.contains("Usage"), "{out}");
}

fn ashore(rig: &mut Rig, who: ObjId) {
    let out = run(&mut rig.tw, who, "+ship/leave");
    assert!(out.contains("You cycle the lock out into"), "{out}");
}

fn fund(rig: &mut Rig, who: ObjId) {
    let wallet = account(rig, who);
    mint(rig, wallet, 5_000_000);
}

/// **Every gate of the board and of the reader's own jobs is the answer of its command** (doc 53c §3),
/// from the post to the delivery. A haul's Deliver is the pilot's alone (B-251), the board ranks what the
/// reader can take first, and nobody reads of another's job but on the board.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)] // one story, in order
async fn port_feed_gates_match_the_commands() {
    let mut rig = stocked_tuned(crate::field_host_rig::tune);
    let shipper = crate::ex6_haul::shipper(&mut rig);
    let haul = crate::ex6_haul::post(&mut rig, shipper);
    let line = format!("+escort/post haul={} fee=300 go", haul.contract);
    let out = run(&mut rig.tw, shipper, &line);
    assert!(out.contains("posted"), "{out}");
    let (poster, wreck) = crate::ex5_jobs::posted_job(&mut rig, "Poster", 81, 0);
    let mut heard = Heard::default();
    let hand = pilot(&mut rig, "Hand", 3);
    let out = run(&mut rig.tw, hand, "+sortie/available technician,mining");
    assert!(out.contains("Listed for crew hire"), "{out}");

    // ---- (1) The board, to one with no ship and no account ----
    let walker = pilot(&mut rig, "Walker", 63);
    let seen = agree(&mut rig, walker, "ceres");
    assert_eq!(seen["board"]["port"], "ceres_port");
    assert_eq!(seen["board"]["more_posted"], false);
    for list in ["work", "crew_for_hire", "crew"] {
        assert_eq!(rows(&seen, list), &[] as &[Value], "{list}");
    }
    let job = row(&seen, "board", of_kind("haul"));
    assert_eq!(job["job"], haul.contract.to_string());
    assert_eq!(job["side"], "wanted");
    assert_eq!(job["poster"]["name"], "Shipper");
    assert_eq!(job["pay_minor"], 50_000);
    assert_eq!(job["bond_minor"], haul.bond_minor);
    assert_eq!(job["term"]["term_ic_secs"], 28 * 86_400);
    let goods = &job["haul"];
    assert_eq!(
        (&goods["good"], &goods["qty"]),
        (&json!("metals"), &json!(6))
    );
    assert_eq!(goods["mass_kg"], 6_000);
    assert!(goods["volume_l"].as_u64() > Some(0), "{goods}");
    assert_eq!(goods["pay_per_tonne_minor"], 50_000 / 6);
    assert_eq!(goods["from"]["port"], "ceres_port");
    assert_eq!(goods["to"]["port"], "stickney_port");
    let guard_job = row(&seen, "board", of_kind("escort"));
    assert_eq!(
        guard_job["escort"]["hull_name"],
        Value::Null,
        "nobody knows"
    );
    assert_eq!(guard_job["escort"]["with"], json!([]));
    assert_eq!(guard_job["take_blocked_text"], escort::NOT_YOURS);
    let lost = row(&seen, "board", of_kind("retrieval"));
    assert_eq!(lost["job"], wreck.to_string());
    assert_eq!(lost["retrieval"]["to"]["port"], "ceres_port");
    let surveys = rows(&seen, "board").iter();
    let surveys: Vec<&Value> = surveys.filter(|row| row["kind"] == "survey").collect();
    assert!(!surveys.is_empty());
    assert!(
        surveys
            .iter()
            .all(|row| row["survey"]["pocket_count"] == 256)
    );
    let person = row(&seen, "board", of_kind("crew"));
    assert_eq!(person["can_take"], Value::Null, "one asks a person");
    assert_eq!(person["crew"]["duties"], json!(["mining", "technician"]));
    assert_eq!(person["poster"]["name"], "Hand");

    // The board is the one that `+market/jobs` prints, job for job.
    let told_by_command = run(&mut rig.tw, walker, "+market/jobs market=ceres");
    for row in rows(&seen, "board") {
        let subject = row["subject"].as_str().expect("a subject");
        assert!(told_by_command.contains(subject), "{subject}");
    }
    let heads = told_by_command.matches("Take it: ").count();
    assert_eq!(heads, rows(&seen, "board").len());

    // A kind narrows it, and away from a named venue it is the board where the reader stands.
    let only = json!({ "sections": ["board"], "kind": "haul", "venue": "ceres" });
    let only = crate::support::pull_feed(&mut rig.tw, walker, PORT_JOBS_FEED, only);
    assert_eq!(rows(&only, "board").len(), 1);
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    teleport(&mut rig.tw, walker, exchange);
    let here = json!({ "sections": ["board"] });
    let here = crate::support::pull_feed(&mut rig.tw, walker, PORT_JOBS_FEED, here);
    assert_eq!(here["board"], seen["board"]);

    // ---- (2) Those who posted read their own, and take none of it ----
    let seen = agree(&mut rig, shipper, "ceres");
    let mine = row(&seen, "work", of_kind("haul"));
    assert_eq!(mine["roles"], json!(["poster"]));
    assert_eq!(mine["stage"], "posted");
    assert_eq!(mine["taker"], Value::Null);
    assert_eq!(mine["deadline_ic"], haul.accept_by_ic);
    assert_eq!(
        (&mine["can_deliver"], &mine["can_withdraw"]),
        (&json!(false), &json!(true))
    );
    let _ = row(&seen, "work", of_kind("escort"));
    let seen = agree(&mut rig, poster, "ceres");
    let mine = row(&seen, "work", of_kind("retrieval"));
    assert_eq!(mine["roles"], json!(["poster"]));
    for no_command in ["can_deliver", "can_withdraw"] {
        assert_eq!(mine[no_command], Value::Null, "{no_command}");
    }

    // ---- (3) A captain with no money, one with no room, and one who can ----
    let (hauler, ship) = prospector(&mut rig, "Hauler", 62, "Wren");
    emptied(&mut rig, hauler);
    let seen = agree(&mut rig, hauler, "ceres");
    for (kind, refused) in [
        ("haul", "The haul could not be taken: "),
        ("retrieval", "The job could not be accepted: "),
    ] {
        let why = row(&seen, "board", of_kind(kind))["take_blocked_text"].as_str();
        let why = why.unwrap_or_else(|| panic!("{kind}: the bond is more than they have: {seen}"));
        assert!(why.starts_with(refused), "{why}");
    }
    let first = &rows(&seen, "board")[0];
    assert_eq!(
        first["can_take"], true,
        "what can be taken comes first: {seen}"
    );
    fund(&mut rig, hauler);
    let (full, laden) = prospector(&mut rig, "Laden", 65, "Stint");
    fund(&mut rig, full);
    seed_hold(&mut rig, &laden, "metals", 84, 0xe6c0);
    let seen = agree(&mut rig, full, "ceres");
    let why = row(&seen, "board", of_kind("haul"));
    assert_eq!(
        why["take_blocked_text"],
        tacsim::services::haul::NO_ROOM,
        "{why}"
    );
    let seen = agree(&mut rig, hauler, "ceres");
    // The escort and the haul have one term, so they go by their kind, and not by their pay. The person
    // has no time, and is the last of what is not refused.
    let open = rows(&seen, "board").iter();
    let open: Vec<&str> = open
        .take_while(|row| row["can_take"] != false)
        .filter_map(|row| row["kind"].as_str())
        .collect();
    assert_eq!(open[..2], ["escort", "haul"], "{seen}");
    assert_eq!(open.last(), Some(&"crew"), "{seen}");

    // ---- (4) Taken: both are told, and nobody else ----
    let _ = heard.news(&mut rig);
    let _ = drain(&mut rig.tw);
    let (out, queued) = command(&mut rig, hauler, &offered(&seen, "+haul/accept"));
    assert!(out.contains("You take haul"), "{out}");
    assert_eq!(heard.news(&mut rig).work, sorted([shipper, hauler]));
    let seen = agree(&mut rig, hauler, "ceres");
    let mine = row(&seen, "work", of_kind("haul"));
    assert_eq!(
        (&mine["stage"], &mine["roles"]),
        (&json!("taken"), &json!(["taker"]))
    );
    land_all(&mut rig, &queued);
    let _ = fire(&mut rig);
    let seen = agree(&mut rig, hauler, "ceres");
    let mine = row(&seen, "work", of_kind("haul"));
    assert_eq!(mine["stage"], "aboard");
    assert_eq!(mine["taker"]["name"], "Hauler");
    let why = mine["deliver_blocked_text"].as_str().expect("a refusal");
    assert!(why.contains("not docked at"), "{why}");
    let seen = agree(&mut rig, shipper, "ceres");
    let theirs = row(&seen, "work", of_kind("haul"));
    assert_eq!(theirs["can_deliver"], false, "the pilot's alone: {theirs}");
    assert_eq!(theirs["can_withdraw"], false, "it is taken: {theirs}");
    let seen = agree(&mut rig, walker, "ceres");
    assert_eq!(rows(&seen, "work"), &[] as &[Value]);

    // ---- (5) An escort, with a ship that fits and a rig that does not ----
    let (guard, sentry) = prospector(&mut rig, "Guard", 92, "Sentry");
    crate::driving_rig::lease_one(&mut rig, guard);
    let seen = agree(&mut rig, guard, "ceres");
    let job = row(&seen, "board", of_kind("escort"));
    assert_eq!(job["can_take"], true, "one of the two will do: {job}");
    let with = job["escort"]["with"].as_array().expect("the hulls");
    let [fits, misfits] = [true, false].map(|can| {
        let mut found = with.iter().filter(|row| row["can_take"] == can);
        let first = found.next().unwrap_or_else(|| panic!("{can}: {job}"));
        assert!(found.next().is_none(), "{can}: {job}");
        first
    });
    assert_eq!(fits["hull_id"], format!("#{}", sentry.hull));
    let why = misfits["take_blocked_text"].as_str().expect("a refusal");
    assert!(why.contains("a passage escort takes a ship hull"), "{why}");
    let _ = heard.news(&mut rig);
    let job = job["job"].as_str().expect("a number");
    let line = offered(
        &seen,
        &format!("+escort/accept {job} with=#{} ", sentry.hull),
    );
    let out = run(&mut rig.tw, guard, &line);
    assert!(out.contains("You take escort"), "{out}");
    assert_eq!(heard.news(&mut rig).work, sorted([shipper, guard]));
    // The next fire binds it to the hauler's ship, and her name is news to both.
    let _ = fire(&mut rig);
    assert_eq!(heard.news(&mut rig).work, sorted([shipper, guard]));
    let seen = agree(&mut rig, guard, "ceres");
    let mine = row(&seen, "work", of_kind("escort"));
    assert_eq!(mine["escort"]["hull_name"], "Wren");
    assert_eq!(mine["roles"], json!(["taker"]));

    // ---- (6) A survey, taken and given back ----
    let _ = drain(&mut rig.tw);
    let seen = agree(&mut rig, guard, "ceres");
    let line = offered(&seen, "+survey/accept");
    let offer = line.split_whitespace().nth(1).expect("an offer").to_owned();
    let (out, queued) = command(&mut rig, guard, &line);
    assert!(out.contains("filed as contract"), "{out}");
    land_all(&mut rig, &queued);
    let _ = heard.news(&mut rig);
    let surveys = handles(&rig.tw).families.surveys;
    announce(&mut rig, &surveys, &offer);
    assert_eq!(heard.news(&mut rig).work, vec![guard]);
    let seen = agree(&mut rig, guard, "ceres");
    let mine = row(&seen, "work", of_kind("survey"));
    assert_eq!(mine["stage"], "awaiting_funds", "{mine}");
    assert_eq!(mine["survey"]["pockets_done"], 0);
    // One at a time.
    let others = rows(&seen, "board").iter();
    let others: Vec<&Value> = others.filter(|row| row["kind"] == "survey").collect();
    assert!(others.iter().all(|row| row["can_take"] == false));
    let _ = fire(&mut rig);
    let seen = agree(&mut rig, guard, "ceres");
    let mine = row(&seen, "work", of_kind("survey"));
    assert_eq!(mine["stage"], "funded", "{mine}");
    assert!(heard.news(&mut rig).work.contains(&guard), "its contract");

    // ---- (7) A retrieval, taken; and one job of each kind for the clients' sample ----
    fund(&mut rig, guard);
    let seen = agree(&mut rig, guard, "ceres");
    let _ = heard.news(&mut rig);
    let out = run(&mut rig.tw, guard, &offered(&seen, "+salvage/accept"));
    assert!(out.contains("You accept job"), "{out}");
    assert_eq!(heard.news(&mut rig).work, sorted([poster, guard]));
    let seen = agree(&mut rig, poster, "ceres");
    let mine = row(&seen, "work", of_kind("retrieval"));
    assert_eq!(mine["stage"], "accepted");
    assert_eq!(mine["taker"]["name"], "Guard");

    let rigs = port_map(&rig.tw, "ceres_port").vehicles.expect("the rigs");
    let _ = crate::ex5_jobs::posted_job(&mut rig, "Second", 82, rigs.rigs.len() - 1);
    let own = tacsim::port::live_charter(rig.tw.world(), poster).expect("a charter");
    let line = format!("+escort/post {} field=ahuna fee=100 go", own.hull);
    let out = run(&mut rig.tw, poster, &line);
    assert!(out.contains("posted"), "{out}");
    let small = [(); 2].map(|()| {
        let line = "+haul/post 3 metals to=stickney fee=200 go";
        let out = run(&mut rig.tw, shipper, line);
        assert!(out.contains("posted: 3 "), "{out}");
        crate::ex6_haul::newest(&rig, shipper).contract
    });
    let line = format!("+escort/post haul={} fee=300 go", small[1]);
    let out = run(&mut rig.tw, shipper, &line);
    assert!(out.contains("posted"), "{out}");
    let seen = agree(&mut rig, guard, "ceres");
    let _ = drain(&mut rig.tw);
    let line = offered(&seen, &format!("+haul/accept {} ", small[0]));
    let (out, queued) = command(&mut rig, guard, &line);
    assert!(out.contains("You take haul"), "{out}");
    land_all(&mut rig, &queued);
    let _ = fire(&mut rig);
    let seen = agree(&mut rig, guard, "ceres");
    for (section, kinds) in [
        (
            "board",
            &["haul", "escort", "survey", "retrieval", "crew"][..],
        ),
        ("work", &["haul", "escort", "survey", "retrieval"]),
    ] {
        for kind in kinds {
            let shown = rows(&seen, section).iter().any(|row| row["kind"] == *kind);
            assert!(shown, "{kind} in {section}: {seen}");
        }
    }
    let sortie = row(&seen, "board", |row| {
        row["escort"]["journey"]["kind"] == "field"
    });
    assert_eq!(
        sortie["escort"]["journey"]["site"], "ahuna_port",
        "{sortie}"
    );
    assert_eq!(sortie["escort"]["hull_name"], "Poster Moth");
    assert_eq!(
        sortie["subject"],
        "escort Poster Moth on a sortie in Ahuna Flank"
    );
    crate::port_sample::hold_sample("port_jobs.json", &seen, &[]).expect("the sample");
    let _ = drain(&mut rig.tw);
    let (out, _) = command(&mut rig, guard, &offered(&seen, "+survey/cancel"));
    assert!(out.contains("Cancellation of"), "{out}");

    // ---- (8) A fare, from afar and beside the traveler; and the delivery ----
    let seen = agree(&mut rig, hauler, "stickney");
    let fare = row(&seen, "board", of_kind("passage"));
    assert_eq!(fare["is_negotiable"], true);
    assert_eq!(fare["can_take"], false, "the traveler is not here: {fare}");
    let traveler: ObjId = fare["job"]
        .as_str()
        .expect("a number")
        .parse()
        .expect("one");
    crate::port_sample::hold_sample(
        "port_jobs_passage.json",
        &seen,
        &["/board/rows/0/passage/to"],
    )
    .expect("the sample");

    load(&mut rig, &ship, 60, 40, 0xe6b0);
    crate::driving_rig::board(&mut rig, hauler);
    let _ = drain(&mut rig.tw);
    let ticket = file_and_launch(&mut rig, hauler, ObjId(ship.hull), "+ship/undock stickney");
    let arrival = ticket.plan.depart_ic + ticket.plan.total_s;
    let _ = heard.news(&mut rig);
    let _ = to_ic(&mut rig, arrival);
    let _ = to_ic(&mut rig, arrival + 3_600);
    assert!(heard.news(&mut rig).work.contains(&hauler), "she docked");
    let seen = agree(&mut rig, hauler, "stickney");
    let mine = row(&seen, "work", of_kind("haul"));
    assert_eq!(mine["can_deliver"], true, "{mine}");
    ashore(&mut rig, hauler);
    let beside = rig.tw.world().get(traveler).and_then(|o| o.location);
    teleport(
        &mut rig.tw,
        hauler,
        beside.expect("the traveler stands somewhere"),
    );
    let seen = agree(&mut rig, hauler, "stickney");
    let out = run(&mut rig.tw, hauler, &offered(&seen, "+passage/offer"));
    assert!(out.contains("I can pay"), "{out}");
    let _ = drain(&mut rig.tw);
    let (out, queued) = command(&mut rig, hauler, &offered(&seen, "+haul/deliver"));
    assert!(out.contains("are handed over"), "{out}");
    land_all(&mut rig, &queued);
    let _ = heard.news(&mut rig);
    let _ = fire(&mut rig);
    assert_eq!(heard.news(&mut rig).work, sorted([shipper, hauler]));
    let seen = agree(&mut rig, hauler, "stickney");
    let mine = row(&seen, "work", of_kind("haul"));
    assert_eq!(mine["stage"], "delivered");

    // ---- (9) Withdrawn: the one who posted it is told, and it is gone ----
    let seen = agree(&mut rig, shipper, "ceres");
    let line = offered(&seen, &format!("+haul/withdraw {} ", small[1]));
    let out = run(&mut rig.tw, shipper, &line);
    assert!(out.contains("is withdrawn"), "{out}");
    assert_eq!(heard.news(&mut rig).work, vec![shipper]);
    let seen = agree(&mut rig, shipper, "ceres");
    let gone = small[1].to_string();
    let mut left = rows(&seen, "work").iter();
    assert!(left.all(|row| row["job"] != gone), "{seen}");
}

/// A commission is a contract that the pilot files, so one who has as many open as anybody may is told
/// so before they press (R1-02-08).
#[test]
fn a_survey_is_not_offered_to_a_pilot_with_no_room_for_a_contract() {
    let mut rig = stocked();
    // Without a ship: a charter is among the contracts that count for its pilot's drafts.
    let who = crate::ex6_haul::shipper(&mut rig);
    let survey = |seen: &Value| {
        let mut board = rows(seen, "board").iter();
        board.find(|row| row["kind"] == "survey").cloned()
    };
    let seen = agree(&mut rig, who, "ceres");
    assert_eq!(survey(&seen).expect("a survey")["can_take"], true);
    for n in 0..mush_economy::MAX_OPEN_CONTRACTS_PER_ISSUER {
        let said = run(&mut rig.tw, who, &format!("@contract/draft Deal {n}"));
        assert!(said.contains(&format!("Deal {n}")), "{said}");
    }
    // The command says the same: `agree` asks it.
    let seen = agree(&mut rig, who, "ceres");
    let why = survey(&seen).expect("a survey")["take_blocked_text"].clone();
    let why = why.as_str().expect("a refusal");
    assert!(why.contains("the most open contracts allowed"), "{why}");
}

/// `who` docks their ship at `port` by hand, out of free flight, with the tape of a client.
fn dock_by_hand(rig: &mut Rig, who: ObjId, port: &str) {
    let out = run(&mut rig.tw, who, "+helm/decouple");
    assert!(out.contains("Decoupled from corridor leg"), "{out}");
    let events = rig.tw.run(who, &format!("+helm/dock {port}"));
    let frame = events.iter().rev().find_map(|event| match event {
        (Audience::Actor(to), OutputEvent::Panel { feed, data, .. })
            if *to == who && feed.as_str() == tacsim::space::SPACE_DOCKING_FEED =>
        {
            Some(data)
        }
        _ => None,
    });
    let frame = frame.unwrap_or_else(|| panic!("{}", rig.tw.seen_by(&events, who).join("\n")));
    let mut session = mush_pixel::docking::DockingClientSession::from_feed(frame);
    session.play_to_clamp();
    let id = frame["session_id"].as_str().expect("a session");
    let line = format!("+helm/dock tape {id} {}", session.encode_rle());
    let out = run(&mut rig.tw, who, &line);
    assert!(out.contains("Hard dock and magnetic collar seal"), "{out}");
}

/// **A pilot hears of every docking with goods aboard** (doc 53c §4): at the port of a site too, and out
/// of free flight, where the ship is still under way when the lane tells of her arrival.
#[test]
fn a_docking_at_a_site_or_by_hand_is_told_to_the_pilot_of_a_haul() {
    let mut rig = stocked();
    let shipper = crate::ex6_haul::shipper(&mut rig);
    let _ = crate::driving_rig::open_site(&mut rig, "ahuna_port");
    let mut heard = Heard::default();
    for (port, name, ship, seed) in [
        ("ahuna", "Hopper", "Wren", 62),
        ("stickney", "Flier", "Stint", 65),
    ] {
        let line = format!("+haul/post 3 metals to={port} fee=200 go");
        let out = run(&mut rig.tw, shipper, &line);
        assert!(out.contains("posted: 3 "), "{out}");
        let job = crate::ex6_haul::newest(&rig, shipper).contract;
        let (who, ship) = prospector(&mut rig, name, seed, ship);
        fund(&mut rig, who);
        let _ = drain(&mut rig.tw);
        let (out, queued) = command(&mut rig, who, &format!("+haul/accept {job} go"));
        assert!(out.contains("You take haul"), "{out}");
        land_all(&mut rig, &queued);
        let _ = fire(&mut rig);
        load(&mut rig, &ship, 60, 40, 0xe6b0 + seed.unsigned_abs() * 16);
        crate::driving_rig::board(&mut rig, who);
        let _ = drain(&mut rig.tw);
        let line = format!("+ship/undock {port}");
        let ticket = file_and_launch(&mut rig, who, ObjId(ship.hull), &line);
        let arrival = ticket.plan.depart_ic + ticket.plan.total_s;
        if port == "ahuna" {
            let _ = heard.news(&mut rig);
            let _ = to_ic(&mut rig, arrival);
        } else {
            let _ = to_ic(&mut rig, arrival - 7_200);
            set_rate(&mut rig.tw, 1);
            let _ = to_ic(&mut rig, arrival - 10);
            let _ = heard.news(&mut rig);
            dock_by_hand(&mut rig, who, port);
        }
        assert_eq!(heard.news(&mut rig).work, vec![who], "docked at {port}");
        let seen = agree(&mut rig, who, "ceres");
        assert_eq!(
            row(&seen, "work", of_kind("haul"))["can_deliver"],
            true,
            "{port}: {seen}"
        );
    }
}

fn sorted<const N: usize>(mut who: [ObjId; N]) -> Vec<ObjId> {
    who.sort();
    who.to_vec()
}

/// The room that `who` stands in.
fn room_of(rig: &Rig, who: ObjId) -> ObjId {
    let who = rig.tw.world().get(who).and_then(|o| o.location);
    who.expect("a location")
}

/// **My Crew lists the people a player hired** (doc 53c §1.3), through every turn of a hire: the offer
/// taken by the terms that the feed itself gives, the wage, the ship, the seat of a rig, custody, days
/// unpaid and the discharge. Their employer alone reads it, and is told.
#[test]
#[allow(clippy::too_many_lines)] // one story, in order
fn port_feed_gates_match_the_commands_for_a_hire() {
    let mut rig = stocked();
    let (who, ship) = prospector(&mut rig, "Employer", 1, "Salt Moth");
    fund(&mut rig, who);
    set_rate(&mut rig.tw, 24);
    let (mendes, okonkwo) = (npc(&rig, MENDES), npc(&rig, OKONKWO));
    let is = |who: ObjId| move |row: &Value| row["person"]["id"] == who.to_string();
    let contracts = rig
        .tw
        .world()
        .module_state::<tacsim::detachment::crew::CrewHandles>()
        .expect("the crew contracts")
        .contracts
        .clone();

    // ---- (1) For hire: to somebody with no account, and to a captain who has read no list ----
    let hall = room_of(&rig, mendes);
    let walker = pilot(&mut rig, "Walker", 63);
    assert_eq!(
        rows(&jobs(&mut rig, walker, "ceres"), "crew_for_hire"),
        &[] as &[Value]
    );
    teleport(&mut rig.tw, walker, hall);
    let seen = agree(&mut rig, walker, "ceres");
    let offer = row(&seen, "crew_for_hire", is(mendes));
    assert_eq!(
        offer["hire_blocked_text"],
        tacsim::detachment::crew::wages::HIRE_NO_ACCOUNT
    );
    assert_eq!(offer["rank"], "rating");
    assert_eq!(offer["daily_wage_minor"], 1_000);
    assert_eq!(offer["payee"]["kind"], "organization");
    teleport(&mut rig.tw, who, hall);
    // In a talk they say what their mark says (review 53a B-569).
    let _ = fire(&mut rig);
    for reader in [walker, who] {
        let mark = mark_over(&mut rig.tw, reader, mendes).expect("they are for hire");
        assert_eq!(mark["marker"], "crew_hire", "{mark}");
        assert_eq!(
            said_of_work(&mut rig.tw, reader, mendes),
            "I have no errand for you right now, but I am for hire as crew. Read my terms: \
             +sortie/crew"
        );
    }
    let seen = agree(&mut rig, who, "ceres");
    assert_eq!(rows(&seen, "crew"), &[] as &[Value]);
    let hash = row(&seen, "crew_for_hire", is(mendes))["terms_hash"].clone();
    let line = format!("+sortie/hire {mendes}={}", hash.as_str().expect("a hash"));
    assert!(offers(&seen).iter().any(|offer| offer.command == line));
    let _ = drain(&mut rig.tw);
    let (out, queued) = command(&mut rig, who, &line);
    assert_eq!(queued.len(), 1, "one hire: {out}");
    land_composed(&mut rig, &queued[0]).expect("the hire lands");
    let mut heard = Heard::default();
    let _ = heard.news(&mut rig);
    announce(&mut rig, &contracts, &mendes.0.to_string());
    assert_eq!(heard.news(&mut rig).crew, vec![who]);

    // ---- (2) Hired, in the hall ----
    for reader in [walker, who] {
        assert_eq!(mark_over(&mut rig.tw, reader, mendes), None);
        assert_eq!(said_of_work(&mut rig.tw, reader, mendes), NO_ERRAND);
    }
    let seen = agree(&mut rig, who, "ceres");
    assert!(
        rows(&seen, "crew_for_hire")
            .iter()
            .all(|row| !is(mendes)(row))
    );
    let hire = row(&seen, "crew", is(mendes));
    assert_eq!(hire["person"]["name"], MENDES);
    assert_eq!(hire["location"]["kind"], "port");
    assert_eq!(hire["hired_in"]["port"], "ceres_port");
    assert_eq!(hire["daily_wage_minor"], Value::Null, "no wage runs yet");
    let seen = agree(&mut rig, walker, "ceres");
    assert_eq!(
        rows(&seen, "crew"),
        &[] as &[Value],
        "their employer's alone"
    );
    sweep(&mut rig.tw, 60);
    let seen = agree(&mut rig, who, "ceres");
    let hire = row(&seen, "crew", is(mendes));
    assert_eq!(hire["daily_wage_minor"], 1_000);
    assert_eq!(hire["arrears_minor"], 0);
    let whole = json!({ "sections": SECTIONS, "venue": "ceres" });
    let sample = crate::support::pull_feed(&mut rig.tw, who, PORT_JOBS_FEED, whole);
    let shown = [
        "/crew/rows/0/payee",
        "/crew_for_hire/rows/0/payee",
        "/board/rows/0",
    ];
    crate::port_sample::hold_sample("port_jobs_crew.json", &sample, &shown).expect("the sample");
    // The index of the hires, filled at a boot, finds the same.
    let mut rig = crate::driving_rig::reboot(rig, &[who, walker]);
    let mut heard = Heard::default();
    assert_eq!(
        rows(&jobs(&mut rig, who, "ceres"), "crew").len(),
        1,
        "before a fire"
    );
    sweep(&mut rig.tw, 60);
    assert_eq!(
        rows(&jobs(&mut rig, who, "ceres"), "crew").len(),
        1,
        "after it"
    );

    // ---- (3) Aboard ----
    let _ = drain(&mut rig.tw);
    let seen = agree(&mut rig, who, "ceres");
    let out = run(&mut rig.tw, who, &offered(&seen, "+sortie/board"));
    assert!(out.contains("has come aboard"), "{out}");
    let seen = agree(&mut rig, who, "ceres");
    let hire = row(&seen, "crew", is(mendes));
    assert_eq!(hire["location"]["kind"], "ship");
    assert_eq!(hire["location"]["hull_name"], "Salt Moth");
    assert_eq!(hire["can_board"], false);
    // With the captain and the rating aboard, no bunk is free for the officer.
    let _ = crate::ex7_wages::hire(&mut rig, who, okonkwo);
    announce(&mut rig, &contracts, &okonkwo.0.to_string());
    let seen = agree(&mut rig, who, "ceres");
    assert_eq!(row(&seen, "crew", is(okonkwo))["can_board"], true);
    crate::driving_rig::board(&mut rig, who);
    let seen = agree(&mut rig, who, "ceres");
    let why = row(&seen, "crew", is(okonkwo))["board_blocked_text"].as_str();
    let why = why.unwrap_or_else(|| panic!("her two bunks are taken: {seen}"));
    assert!(why.contains("no available passenger berth"), "{why}");
    ashore(&mut rig, who);

    // ---- (4) In the seat of a rig in the bay ----
    crate::driving_rig::lease_one(&mut rig, who);
    let unit = crate::driving_rig::rigs_of(&rig.tw, who)[0];
    let rigs = port_map(&rig.tw, "ceres_port").vehicles.expect("the rigs");
    let mut rigs = rigs.rigs.into_iter();
    let cab = rigs.find(|row| row.tv == unit.0).expect("the rig's row");
    let cab = ObjId(*cab.rooms.values().next().expect("a room in the rig"));
    staff_hand(&mut rig, |ctx| {
        mush_sim::place_interior(ctx, mendes, cab, None).expect("the rating climbs in");
    });
    crate::field_raiders_rig::seat_npc(&mut rig, unit, mendes);
    let seen = agree(&mut rig, who, "ceres");
    let hire = row(&seen, "crew", is(mendes));
    assert_eq!(hire["location"]["kind"], "unit", "{hire}");
    assert_eq!(hire["location"]["unit_id"], unit.to_string());
    assert_eq!(hire["can_unseat"], false, "from the exchange: {hire}");
    crate::driving_rig::board(&mut rig, who);
    let seen = agree(&mut rig, who, "ceres");
    let out = run(
        &mut rig.tw,
        who,
        &offered(&seen, &format!("+sortie/unseat {mendes}")),
    );
    assert!(out.contains("gives back their unit billet"), "{out}");
    let seen = agree(&mut rig, who, "ceres");
    let hire = row(&seen, "crew", is(mendes));
    assert_eq!(hire["location"]["kind"], "ship", "{hire}");

    // ---- (5) The officer, held by somebody else: nobody says who or where ----
    ashore(&mut rig, who);
    teleport(&mut rig.tw, who, hall);
    staff_hand(&mut rig, |ctx| {
        tacsim::field::crew::hold_for_tests(
            ctx.w,
            tacsim::field::CrewRecord {
                format: tacsim::field::crew::CREW_FORMAT,
                character: okonkwo,
                location: tacsim::field::CrewLocation::Captured {
                    carrier: ObjId(ship.hull),
                    captor: walker,
                    since_ic: 0,
                },
                condition: tacsim::field::CrewCondition::Fit,
                at_ic: 0,
                organizer: None,
                extraction: None,
                treatment: None,
                resolve_permille: None,
            },
        );
    });
    let seen = agree(&mut rig, who, "ceres");
    let hire = row(&seen, "crew", is(okonkwo));
    assert_eq!(hire["location"], json!({ "kind": "captured" }));
    assert_eq!(hire["rank"], "officer");
    let why = hire["discharge_blocked_text"].as_str().expect("a refusal");
    assert!(why.contains("in custody"), "{why}");

    // ---- (6) Days unpaid ----
    emptied(&mut rig, who);
    let _ = heard.news(&mut rig);
    for _ in 0..3 {
        day(&mut rig);
    }
    assert_eq!(heard.news(&mut rig).crew, vec![who], "a wage is missed");
    let _ = drain(&mut rig.tw);
    let seen = agree(&mut rig, who, "ceres");
    let hire = row(&seen, "crew", is(mendes));
    assert!(hire["arrears_minor"].as_i64() > Some(0), "{hire}");

    // ---- (7) Discharged ----
    let line = format!("+sortie/discharge {mendes}");
    let offer = offers(&seen)
        .into_iter()
        .find(|offer| offer.command == line);
    assert_eq!(offer.expect("the act").blocked, None);
    let (out, queued) = command(&mut rig, who, &line);
    assert!(out.contains("is discharged"), "{out}");
    let seen = agree(&mut rig, who, "ceres");
    assert!(rows(&seen, "crew").iter().all(|row| !is(mendes)(row)));
    land_composed(&mut rig, &queued[0]).expect("the roster's half lands");
    let _ = heard.news(&mut rig);
    announce(&mut rig, &contracts, &mendes.0.to_string());
    assert_eq!(heard.news(&mut rig).crew, vec![who], "whose hire it was");
    // Owing a wage, they hire nobody.
    let seen = agree(&mut rig, who, "ceres");
    let offers = rows(&seen, "crew_for_hire");
    assert!(!offers.is_empty(), "{seen}");
    for offer in offers {
        assert_eq!(
            offer["hire_blocked_text"],
            tacsim::detachment::crew::wages::HIRE_UNPAID_WAGES
        );
    }
}

/// The gates in the clients' samples of the feed are all in the table (doc 53c §3).
#[test]
fn every_gate_of_a_jobs_sample_is_in_the_table() {
    let samples =
        std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("../../web/src/lib/fixtures/port");
    for name in [
        "port_jobs.json",
        "port_jobs_passage.json",
        "port_jobs_crew.json",
    ] {
        let text = std::fs::read_to_string(samples.join(name)).expect("the sample");
        let sample: Value = serde_json::from_str(&text).expect("json");
        assert!(!offers(&sample).is_empty(), "{name}");
    }
}
