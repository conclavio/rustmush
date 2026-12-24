//! Real passenger agreements, occupancy, voyages and durable settlement.
//! The parent supplies the production roster and authoritative commit fixture.

use super::*;
use mush_core::ObjKind;
use serde_json::{Value, json};

const PASSENGER_PACK: &str = "tacsim.passengers.stickney";
const PASSENGER_ENTRY: &str = "npc.leila_mensah_kovacs";

pub(super) fn leila(tw: &TestWorld) -> ObjId {
    mush_atlas::travel::latched_object(
        tw.world(),
        &mush_atlas::RecordKey::new(cid(PASSENGER_PACK), cid(PASSENGER_ENTRY)),
    )
    .expect("the authored traveler is latched")
}

pub(super) fn booking(rig: &mut Rig, contract: u64) -> Value {
    let h = handles(&rig.tw);
    let key = serde_json::from_value(json!(contract)).expect("booking key");
    let row = typed(&mut rig.tw, &h.families.passengers, &key).expect("durable passenger booking");
    serde_json::to_value(row).expect("booking projection")
}

fn next_contract(tw: &TestWorld) -> u64 {
    tw.world()
        .module_state::<mush_economy::EconomyStore>()
        .unwrap()
        .peek_next_contract()
}

pub(super) fn pump(rig: &mut Rig, count: usize) {
    for _ in 0..count {
        let (_, queued) = fire(rig);
        for submit in queued {
            if submit.action.key().id.as_str() == "tacsim_passenger" {
                land(rig, &submit).expect("passenger transition commits");
            } else {
                // An unrelated stock/market attempt may have become redundant
                // while the coarse clock advanced through the voyage.
                let _ = land(rig, &submit);
            }
        }
    }
}

pub(super) fn charter(rig: &mut Rig, name: &str, seed: i64, ship: &str) -> (ObjId, HullRow) {
    let captain = pilot(rig, name, seed);
    let out = run(&mut rig.tw, captain, &format!("+coop/enroll {ship}"));
    assert!(out.contains(&format!("now the {ship}")), "{out}");
    let hull = tacsim::port::live_charter(rig.tw.world(), captain)
        .expect("charter")
        .hull;
    let row = port_map(&rig.tw, "ceres_port")
        .hulls
        .into_iter()
        .find(|row| row.hull == hull.0)
        .unwrap();
    (captain, row)
}

pub(super) fn arrive(rig: &mut Rig, ticket: &Ticket, expected: &str) {
    let _ = to_ic(rig, ticket.plan.depart_ic + ticket.plan.total_s);
    pump(rig, 3);
    assert!(
        matches!(tacsim::port::ship::berth_of(rig.tw.world(), ticket.hull),
        tacsim::port::ship::Berth::Docked { map, .. } if map.entry.as_str() == expected)
    );
}

pub(super) fn at_stickney() -> (Rig, ObjId, HullRow, ObjId) {
    at_stickney_from(stocked())
}

fn at_stickney_from(mut rig: Rig) -> (Rig, ObjId, HullRow, ObjId) {
    let (captain, row) = charter(&mut rig, "Captain", 201, "Passenger Moth");
    load(&mut rig, &row, 150, 200, 90_000);
    board(&mut rig, captain);
    let outbound = file_and_launch(&mut rig, captain, ObjId(row.hull), "+ship/undock stickney");
    arrive(&mut rig, &outbound, "stickney_port");
    let out = run(&mut rig.tw, captain, "+ship/leave");
    assert!(out.contains("You cycle the lock out into"), "{out}");
    let npc = leila(&rig.tw);
    let bar = station_room(&rig.tw, "stickney_port", "room.p10_shift_board");
    assert_eq!(rig.tw.world().get(npc).unwrap().location, Some(bar));
    teleport(&mut rig.tw, captain, bar);
    pump(&mut rig, 2);
    (rig, captain, row, npc)
}

pub(super) fn acceptance(quote: &str) -> String {
    let token = quote
        .split("+passage/accept ")
        .nth(1)
        .and_then(|tail| tail.split_whitespace().next())
        .unwrap_or_else(|| panic!("quote carries exact acceptance command: {quote}"))
        .trim_end_matches('.');
    format!("+passage/accept {token}")
}

pub(super) fn book(rig: &mut Rig, captain: ObjId, npc: ObjId, fare: &str) -> (u64, Value) {
    let before = next_contract(&rig.tw);
    let (quote, queued) = command(rig, captain, &format!("+passage/offer #{}={fare}", npc.0));
    assert!(
        queued.is_empty(),
        "quoting has no authoritative effects: {quote}"
    );
    assert_eq!(next_contract(&rig.tw), before, "a quote is not a contract");
    // Both answers mark the next command as the server's own offer, which is all a client may
    // make a button of.
    let events = rig
        .tw
        .run(captain, &format!("+passage/offer #{}={fare}", npc.0));
    let offered = mush_testkit::offered(&events);
    assert!(
        matches!(&offered[..], [one] if one.starts_with(&format!("+passage/accept #{}=", npc.0))),
        "{offered:?}"
    );
    let events = rig.tw.run(captain, &acceptance(&quote));
    assert_eq!(
        mush_testkit::offered(&events),
        [format!("+passage/board #{}", npc.0)]
    );
    let out = rig.tw.seen_by(&events, captain).join("\n");
    let queued = drain(&mut rig.tw);
    assert!(out.contains("Passage agreement filed"), "{out}");
    assert_eq!(queued.len(), 1, "one accepted booking: {out}");
    land_all(rig, &queued);
    assert_eq!(booking(rig, before)["phase"], "Booked");
    assert_eq!(
        survey_contract(&rig.tw, before),
        mush_economy::ContractState::Offered
    );
    pump(rig, 4);
    assert_eq!(
        survey_contract(&rig.tw, before),
        mush_economy::ContractState::Active
    );
    let row = booking(rig, before);
    assert_eq!(
        survey_money(&rig.tw, row["purse"].as_u64().unwrap()).1,
        row["fare_minor"].as_i64().unwrap()
    );
    (before, row)
}

pub(super) fn invite(rig: &mut Rig, captain: ObjId, npc: ObjId, contract: u64) {
    let (out, queued) = command(rig, captain, &format!("+passage/board #{}", npc.0));
    assert_eq!(queued.len(), 1, "boarding queues its durable phase: {out}");
    land_all(rig, &queued);
    pump(rig, 2);
    assert_eq!(booking(rig, contract)["phase"], "Aboard", "{out}");
    assert!(matches!(
        parent(&rig.tw, npc),
        SpatialParent::Interior { .. }
    ));
}

pub(super) fn captain_boards_at_stickney(rig: &mut Rig, captain: ObjId) {
    let gallery = station_room(&rig.tw, "stickney_port", "room.p01_berth_gallery");
    teleport(&mut rig.tw, captain, gallery);
    let out = run(&mut rig.tw, captain, "+ship/board");
    assert!(out.contains("You cycle the lock into"), "{out}");
}

fn conversation_status(rig: &mut Rig, npc: ObjId, asker: ObjId) -> String {
    let provider = rig
        .tw
        .engine()
        .registry
        .interface_provider("passenger")
        .unwrap();
    let reply = support::with_ctx(&mut rig.tw, |ctx| {
        ctx.actor = asker;
        provider.invoke(
            ctx,
            mush_core::AbilityCall { npc, asker },
            "passenger.status",
            &json!({}),
        )
    })
    .expect("present player can ask about the traveler's status");
    assert_eq!(reply.audience, mush_core::ReplyAudience::Asker);
    reply.text
}

/// A real, paid passenger delivery for follow-up features. Keep the original
/// passenger journey's detailed assertions in its own regression below.
pub(super) fn delivered_arrival_at_ceres() -> (Rig, ObjId, ObjId, u64) {
    delivered_arrival_at_ceres_from(stocked())
}

fn delivered_arrival_at_ceres_from(rig: Rig) -> (Rig, ObjId, ObjId, u64) {
    let (mut rig, captain, hull, npc) = at_stickney_from(rig);
    let (contract, _) = book(&mut rig, captain, npc, "350");
    invite(&mut rig, captain, npc, contract);
    captain_boards_at_stickney(&mut rig, captain);
    let ticket = file_and_launch(&mut rig, captain, ObjId(hull.hull), "+ship/undock ceres");
    arrive(&mut rig, &ticket, "ceres_port");
    assert_eq!(booking(&mut rig, contract)["phase"], "Delivered");
    let out = run(&mut rig.tw, captain, "+ship/leave");
    assert!(out.contains("You cycle the lock out into"), "{out}");
    let room = rig.tw.world().get(npc).unwrap().location.unwrap();
    teleport(&mut rig.tw, captain, room);
    (rig, captain, npc, contract)
}

pub(super) fn paid_arrival_at_ceres() -> (Rig, ObjId, ObjId, u64) {
    paid_arrival_at_ceres_from(stocked())
}

pub(super) fn paid_arrival_at_ceres_from(rig: Rig) -> (Rig, ObjId, ObjId, u64) {
    let (mut rig, captain, npc, contract) = delivered_arrival_at_ceres_from(rig);
    for _ in 0..8 {
        survey_sweep(&mut rig);
        if matches!(
            survey_contract(&rig.tw, contract),
            mush_economy::ContractState::Settled { .. }
        ) {
            break;
        }
    }
    pump(&mut rig, 3);
    assert_eq!(booking(&mut rig, contract)["phase"], "Delivered");
    assert!(matches!(
        survey_contract(&rig.tw, contract),
        mush_economy::ContractState::Settled { .. }
    ));
    (rig, captain, npc, contract)
}

#[test]
fn passenger_negotiation_requires_exact_unexpired_captain_acceptance() {
    let (mut rig, captain, _row, npc) = at_stickney();
    let contract = next_contract(&rig.tw);
    let provider = rig
        .tw
        .engine()
        .registry
        .interface_provider("passenger")
        .expect("passenger conversation service");
    let reply = support::with_ctx(&mut rig.tw, |ctx| {
        ctx.actor = captain;
        provider.invoke(
            ctx,
            mush_core::AbilityCall {
                npc,
                asker: captain,
            },
            "passenger.offer",
            &json!({"fare_minor": 99_900}),
        )
    })
    .expect("the NPC can quote the current captain's proposed fare");
    assert_eq!(reply.audience, mush_core::ReplyAudience::Room);
    assert!(acceptance(&reply.text).contains("=50000."));
    let refused = support::with_ctx(&mut rig.tw, |ctx| {
        ctx.actor = captain;
        provider.invoke(
            ctx,
            mush_core::AbilityCall {
                npc,
                asker: captain,
            },
            "passenger.offer",
            &json!({"fare_minor": 30_000, "actor": GOD}),
        )
    });
    assert!(
        refused.is_err(),
        "the model cannot override the actual asker"
    );
    assert_eq!(
        next_contract(&rig.tw),
        contract,
        "the conversational offer spends nothing"
    );
    let (quote, queued) = command(
        &mut rig,
        captain,
        &format!("+passage/offer #{}=999.00", npc.0),
    );
    assert!(quote.contains("That's beyond me"), "{quote}");
    assert!(
        acceptance(&quote).contains("=50000."),
        "bounded counteroffer: {quote}"
    );
    assert!(queued.is_empty());
    assert_eq!(next_contract(&rig.tw), contract);
    let forged = acceptance(&quote).replace("=50000.", "=1.");
    let (out, queued) = command(&mut rig, captain, &forged);
    assert!(out.contains("stale") || out.contains("changed"), "{out}");
    assert!(queued.is_empty());
    assert_eq!(next_contract(&rig.tw), contract);
    let now = rig.tw.world().now();
    rig.tw.set_now(now + 601);
    let (out, queued) = command(&mut rig, captain, &acceptance(&quote));
    assert!(out.contains("stale"), "{out}");
    assert!(queued.is_empty());
    assert_eq!(next_contract(&rig.tw), contract);
    let (contract, booked) = book(&mut rig, captain, npc, "350.00");
    assert_eq!(booked["fare_minor"], 35_000);
    let other = pilot(&mut rig, "OtherCaptain", 202);
    let bar = rig.tw.world().get(npc).unwrap().location.unwrap();
    teleport(&mut rig.tw, other, bar);
    let (out, queued) = command(&mut rig, other, &format!("+passage/offer #{}=400", npc.0));
    assert!(out.contains("already") || out.contains("second"), "{out}");
    assert!(queued.is_empty());
    assert_eq!(booking(&mut rig, contract), booked);
    no_refused_writes(&rig.tw);
}

/// **The `$` is `+passage/offer`'s own answer** (doc 53 unit CL.14b): the commit of one captain's
/// booking takes it from the other captains in the room, and it stays away after a restart.
#[test]
fn a_booked_traveler_has_no_mark_for_anybody_also_after_a_restart() {
    let mut rig = stocked();
    let (captain, _) = charter(&mut rig, "Captain", 201, "Passenger Moth");
    let (other, _) = charter(&mut rig, "OtherCaptain", 202, "Second Moth");
    let npc = mush_atlas::travel::latched_object(
        rig.tw.world(),
        &mush_atlas::RecordKey::new(cid("tacsim.passengers.ceres"), cid("npc.nadia_okafor_sato")),
    )
    .unwrap();
    for reader in [other, captain] {
        super::onboarding_quests::visit(&mut rig, reader, npc);
        let mark = support::mark_over(&mut rig.tw, reader, npc).expect("she wants passage");
        assert_eq!(mark["marker"], "passenger", "{mark}");
        let (quote, _) = command(&mut rig, reader, mark["command"].as_str().unwrap());
        assert!(quote.contains("I can pay"), "{quote}");
    }

    let (quote, _) = command(&mut rig, captain, &format!("+passage/offer #{}", npc.0));
    let (out, queued) = command(&mut rig, captain, &acceptance(&quote));
    assert_eq!(queued.len(), 1, "one accepted booking: {out}");
    let events = land_announcing(&mut rig, &queued[0]).expect("the booking commits");
    for reader in [captain, other] {
        let frames = super::marks::pushed(&events, reader);
        let frame = frames.last().expect("the commit sends the marks");
        let mut marks = frame["marks"].as_array().unwrap().iter();
        assert!(
            !marks.any(|mark| mark["npc_id"] == npc.to_string()),
            "{frame}"
        );
    }
    for restarted in [false, true] {
        if restarted {
            rig = reboot(rig, &[captain, other]);
        }
        for reader in [captain, other] {
            assert_eq!(support::mark_over(&mut rig.tw, reader, npc), None);
            let (said, _) = command(&mut rig, reader, &format!("+passage/offer #{}", npc.0));
            assert!(said.contains("already have a passage"), "{said}");
        }
    }
}

/// **No `$` where `+passage/offer` refuses** (doc 53 unit CL.14b): for a player without a ship, for a
/// captain whose ship is at another port, and for everybody when staff have disabled the traveler.
#[test]
fn a_traveler_has_no_mark_for_a_reader_whom_the_command_refuses() {
    let (mut rig, captain, _, npc) = at_stickney();
    let walker = pilot(&mut rig, "Walker", 202);
    let (away, _) = charter(&mut rig, "AwayCaptain", 203, "Distant Moth");
    let bar = rig.tw.world().get(npc).unwrap().location.unwrap();
    let asked = |rig: &mut Rig, reader| {
        let mark = support::mark_over(&mut rig.tw, reader, npc);
        let (said, _) = command(rig, reader, &format!("+passage/offer #{}", npc.0));
        (mark.is_some(), said)
    };
    for (reader, answer) in [
        (walker, "commands a ship"),
        (away, "must be alongside here"),
    ] {
        teleport(&mut rig.tw, reader, bar);
        let (marked, said) = asked(&mut rig, reader);
        assert!(!marked && said.contains(answer), "{marked}: {said}");
    }
    for (switch, open) in [("disable", false), ("enable", true)] {
        let _ = run(&mut rig.tw, GOD, &format!("@agent/{switch} #{}", npc.0));
        let (marked, said) = asked(&mut rig, captain);
        assert_eq!((marked, said.contains("I can pay")), (open, open), "{said}");
    }
}

#[test]
fn passenger_real_voyage_survives_restart_and_pays_and_remembers_once() {
    let (mut rig, captain, hull, npc) = at_stickney();
    let (contract, booked) = book(&mut rig, captain, npc, "350.00");
    let purse = booked["purse"].as_u64().unwrap();
    let payee = booked["payee"].as_u64().unwrap();
    let before_purse = survey_money(&rig.tw, purse);
    let before_payee = survey_money(&rig.tw, payee);
    invite(&mut rig, captain, npc, contract);
    captain_boards_at_stickney(&mut rig, captain);
    let interior = parent(&rig.tw, npc);
    assert_eq!(
        parent(&rig.tw, captain),
        interior,
        "both souls occupy the real berth space"
    );
    rig = reboot(rig, &[captain]);
    pump(&mut rig, 2);
    assert_eq!(parent(&rig.tw, npc), interior);
    assert_eq!(booking(&mut rig, contract)["phase"], "Aboard");
    assert_eq!(
        survey_money(&rig.tw, payee),
        before_payee,
        "boarding and reboot do not pay"
    );

    let ticket = file_and_launch(&mut rig, captain, ObjId(hull.hull), "+ship/undock ceres");
    assert_eq!(
        ticket.manifest.occupants, 2,
        "the NPC is a real manifest occupant"
    );
    arrive(&mut rig, &ticket, "ceres_port");
    for _ in 0..8 {
        survey_sweep(&mut rig);
        if matches!(
            survey_contract(&rig.tw, contract),
            mush_economy::ContractState::Settled { .. }
        ) {
            break;
        }
    }
    pump(&mut rig, 3);
    assert_eq!(booking(&mut rig, contract)["phase"], "Delivered");
    assert!(matches!(
        survey_contract(&rig.tw, contract),
        mush_economy::ContractState::Settled { .. }
    ));
    assert_eq!(survey_money(&rig.tw, purse), (before_purse.0 - 35_000, 0));
    assert_eq!(survey_money(&rig.tw, payee).0, before_payee.0 + 35_000);
    assert!(
        !matches!(parent(&rig.tw, npc), SpatialParent::Interior { .. }),
        "passenger leaves the ship"
    );
    let visitor = rig.tw.spawn_player("ArrivalVisitor");
    let room = rig.tw.world().get(npc).unwrap().location.unwrap();
    teleport(&mut rig.tw, visitor, room);
    let (status, queued) = command(&mut rig, visitor, "+passage Leila");
    assert!(queued.is_empty());
    let reply = conversation_status(&mut rig, npc, visitor);
    for text in [&status, &reply] {
        assert!(text.contains("reached my destination"), "{text}");
        assert!(
            !text.contains("Passenger Moth")
                && !text.contains("agreed fare")
                && !text.contains("Captain"),
            "private agreement is absent: {text}"
        );
    }
    let (status, queued) = command(&mut rig, captain, "+passage Leila");
    assert!(queued.is_empty());
    assert!(
        status.contains("arrived and paid")
            && status.contains("Passenger Moth")
            && status.contains("agreed fare"),
        "captain keeps agreement details: {status}"
    );
    let host = rig
        .tw
        .world()
        .module_state::<mush_npc::NpcHostState>()
        .unwrap();
    let memories = host
        .personal_memory
        .record_for(npc)
        .expect("actual journey memory")
        .clone();
    let outcomes: Vec<_> = memories
        .experiences
        .iter()
        .filter(|event| {
            event.kind == mush_npc::ExperienceKind::Outcome && event.speaker == Some(captain)
        })
        .collect();
    assert_eq!(outcomes.len(), 1);
    assert!(outcomes[0].text.to_lowercase().contains("ceres"));
    assert_eq!(host.relationships.personal(npc, captain).trust, 10);
    assert_eq!(host.relationships.personal(npc, captain).disposition, 5);
    let paid = survey_money(&rig.tw, payee);
    let renamed = run(
        &mut rig.tw,
        GOD,
        &format!("@name #{}=Captain Renamed", captain.0),
    );
    assert_eq!(
        rig.tw.world().get(captain).unwrap().name.as_str(),
        "Captain Renamed",
        "{renamed}"
    );
    rig = reboot(rig, &[captain]);
    let capture = Capture::default();
    tracing::dispatcher::with_default(&capture_dispatch(capture.clone()), || {
        pump(&mut rig, 3);
        survey_sweep(&mut rig);
    });
    assert_eq!(
        capture.count("passenger memory awaiting reconciliation"),
        0,
        "immutable completion text survives a captain rename: {}",
        capture.text()
    );
    assert_eq!(survey_money(&rig.tw, payee), paid);
    let host = rig
        .tw
        .world()
        .module_state::<mush_npc::NpcHostState>()
        .unwrap();
    assert_eq!(host.personal_memory.record_for(npc), Some(&memories));
    assert_eq!(host.relationships.personal(npc, captain).trust, 10);
    no_refused_writes(&rig.tw);
}

#[test]
fn passenger_predeparture_cancellation_refunds_without_work_credit() {
    let (mut rig, captain, _hull, npc) = at_stickney();
    let (contract, booked) = book(&mut rig, captain, npc, "300");
    let purse = booked["purse"].as_u64().unwrap();
    let payee = booked["payee"].as_u64().unwrap();
    let before = (survey_money(&rig.tw, purse), survey_money(&rig.tw, payee));
    let (out, queued) = command(&mut rig, captain, &format!("+passage/cancel #{}", npc.0));
    assert_eq!(
        queued.len(),
        1,
        "cancellation is a committed receipt: {out}"
    );
    land_all(&mut rig, &queued);
    for _ in 0..8 {
        survey_sweep(&mut rig);
    }
    pump(&mut rig, 2);
    assert_eq!(booking(&mut rig, contract)["phase"], "Cancelled");
    assert_eq!(survey_money(&rig.tw, purse), (before.0.0, 0));
    assert_eq!(survey_money(&rig.tw, payee), before.1);
    let host = rig
        .tw
        .world()
        .module_state::<mush_npc::NpcHostState>()
        .unwrap();
    assert_eq!(host.relationships.personal(npc, captain).trust, 0);
    assert_eq!(host.personal_memory.experience_count(npc), 0);
    rig = reboot(rig, &[captain]);
    pump(&mut rig, 2);
    assert_eq!(
        survey_money(&rig.tw, purse),
        (before.0.0, 0),
        "no fresh purse after restart"
    );
}

#[test]
fn passenger_boarding_obeys_real_berth_capacity_and_holds_departure_until_aboard() {
    let (mut rig, captain, hull, npc) = at_stickney();
    let (contract, booked) = book(&mut rig, captain, npc, "300");
    captain_boards_at_stickney(&mut rig, captain);
    let SpatialParent::Interior { space, slot } = parent(&rig.tw, captain) else {
        panic!("captain aboard")
    };
    assert!(slot.is_some(), "the ship uses its actual berth compartment");
    let extra = rig
        .tw
        .world_mut()
        .create(ObjKind::Npc, "Existing guest", GOD, Some(space))
        .unwrap();
    support::with_ctx(&mut rig.tw, |ctx| {
        mush_sim::place_interior(ctx, extra, space, slot)
    })
    .expect("second berth occupied");
    let (out, queued) = command(&mut rig, captain, &format!("+passage/board #{}", npc.0));
    assert!(
        queued.is_empty(),
        "full berths cannot book an aboard phase: {out}"
    );
    assert_eq!(booking(&mut rig, contract)["phase"], "Booked");
    assert!(!matches!(
        parent(&rig.tw, npc),
        SpatialParent::Interior { .. }
    ));
    assert_eq!(
        survey_money(&rig.tw, booked["purse"].as_u64().unwrap()).1,
        30_000
    );
    support::with_ctx(&mut rig.tw, |ctx| {
        mush_sim::unplace(ctx, extra, "fixture guest leaves")
    })
    .unwrap();
    let gallery = station_room(&rig.tw, "stickney_port", "room.p01_berth_gallery");
    teleport(&mut rig.tw, extra, gallery);

    // A funded agreement cannot be abandoned by filing departure with its
    // passenger still ashore, even after a berth becomes available.
    let (out, burn) = command(&mut rig, captain, "+ship/undock ceres");
    assert!(
        out.contains("Board your booked passenger or cancel"),
        "{out}"
    );
    assert!(
        burn.is_empty(),
        "no departure burn before the passenger boards"
    );
    assert_eq!(booking(&mut rig, contract), booked);
    assert!(!matches!(
        parent(&rig.tw, npc),
        SpatialParent::Interior { .. }
    ));
    assert_eq!(
        survey_money(&rig.tw, booked["purse"].as_u64().unwrap()).1,
        30_000
    );
    invite(&mut rig, captain, npc, contract);
    assert_eq!(booking(&mut rig, contract)["phase"], "Aboard");
    let ticket = file_and_launch(&mut rig, captain, ObjId(hull.hull), "+ship/undock ceres");
    assert_eq!(ticket.manifest.occupants, 2);
}

#[test]
fn passenger_held_quote_cannot_book_after_departure_clearance_is_filed() {
    let (mut rig, captain, hull, npc) = at_stickney();
    let contract = next_contract(&rig.tw);
    let (quote, quoted) = command(&mut rig, captain, &format!("+passage/offer #{}=300", npc.0));
    assert!(quoted.is_empty());
    let acceptance = acceptance(&quote);
    captain_boards_at_stickney(&mut rig, captain);
    let (out, burn) = command(&mut rig, captain, "+ship/undock ceres");
    assert!(out.contains("Clearance filed for"), "{out}");
    assert_eq!(burn.len(), 1);
    let before = rig
        .tw
        .world()
        .module_state::<mush_economy::EconomyStore>()
        .unwrap()
        .snapshot()
        .clone();
    let (out, accepted) = command(&mut rig, captain, &acceptance);
    assert!(
        accepted.is_empty(),
        "a quote cannot change the filed manifest: {out}"
    );
    assert!(!out.contains("Passage agreement filed"), "{out}");
    assert_eq!(next_contract(&rig.tw), contract);
    assert_eq!(
        rig.tw
            .world()
            .module_state::<mush_economy::EconomyStore>()
            .unwrap()
            .snapshot(),
        &before
    );
    assert!(!matches!(
        parent(&rig.tw, npc),
        SpatialParent::Interior { .. }
    ));
    assert!(tacsim::port::voyage::pending_of(rig.tw.world(), ObjId(hull.hull)).is_some());
    no_refused_writes(&rig.tw);
}

#[test]
fn passenger_wrong_destination_keeps_escrow_and_grants_no_completion() {
    let (mut rig, captain, hull, npc) = at_stickney();
    // Exercise the reusable role with a different authored destination. The
    // real Stickney->Ceres passage below is only an intermediate stop for it.
    let mut attr = rig
        .tw
        .world()
        .attr(npc, tacsim::port::passenger::TRAVELLER_ATTR)
        .unwrap()
        .clone();
    let mut def = attr.as_json().unwrap().clone();
    def["destination"] = json!("luna");
    attr.value = mush_core::Attr::json(def, GOD).value;
    rig.tw
        .world_mut()
        .set_attr(npc, tacsim::port::passenger::TRAVELLER_ATTR, attr)
        .unwrap();
    let (contract, booked) = book(&mut rig, captain, npc, "300");
    let purse = booked["purse"].as_u64().unwrap();
    let payee = booked["payee"].as_u64().unwrap();
    let before = (survey_money(&rig.tw, purse), survey_money(&rig.tw, payee));
    invite(&mut rig, captain, npc, contract);
    captain_boards_at_stickney(&mut rig, captain);
    let ticket = file_and_launch(&mut rig, captain, ObjId(hull.hull), "+ship/undock ceres");
    arrive(&mut rig, &ticket, "ceres_port");
    survey_sweep(&mut rig);
    pump(&mut rig, 2);
    assert_eq!(booking(&mut rig, contract)["phase"], "Aboard");
    assert_eq!(
        survey_contract(&rig.tw, contract),
        mush_economy::ContractState::Active
    );
    assert_eq!(survey_money(&rig.tw, purse), before.0);
    assert_eq!(survey_money(&rig.tw, payee), before.1);
    assert!(matches!(
        parent(&rig.tw, npc),
        SpatialParent::Interior { .. }
    ));
    let host = rig
        .tw
        .world()
        .module_state::<mush_npc::NpcHostState>()
        .unwrap();
    assert_eq!(host.relationships.personal(npc, captain).trust, 0);
    assert_eq!(host.personal_memory.experience_count(npc), 0);
    no_refused_writes(&rig.tw);
}

#[test]
fn passenger_boarding_receipt_blocks_departure_and_recovers_after_restart() {
    let (mut rig, captain, hull, npc) = at_stickney();
    let (contract, _) = book(&mut rig, captain, npc, "300");
    let (out, boarding) = command(&mut rig, captain, &format!("+passage/board #{}", npc.0));
    assert_eq!(boarding.len(), 1, "{out}");
    assert_eq!(booking(&mut rig, contract)["phase"], "Booked");
    assert!(matches!(
        parent(&rig.tw, npc),
        SpatialParent::Interior { .. }
    ));
    captain_boards_at_stickney(&mut rig, captain);
    let (out, departure) = command(&mut rig, captain, "+ship/undock ceres");
    assert!(out.contains("still being confirmed"), "{out}");
    assert!(
        departure.is_empty(),
        "no burn before the manifest commits: {out}"
    );

    // Lose the in-flight receipt while retaining the real berth placement.
    rig = reboot(rig, &[captain]);
    let (out, departure) = command(&mut rig, captain, "+ship/undock ceres");
    assert!(
        departure.is_empty(),
        "unhydrated or unsettled manifest holds: {out}"
    );
    pump(&mut rig, 4);
    assert_eq!(booking(&mut rig, contract)["phase"], "Aboard");
    let ticket = file_and_launch(&mut rig, captain, ObjId(hull.hull), "+ship/undock ceres");
    assert_eq!(ticket.manifest.occupants, 2);
    no_refused_writes(&rig.tw);
}

#[test]
fn passenger_cancellation_receipt_blocks_departure_and_recovers_after_restart() {
    let (mut rig, captain, _hull, npc) = at_stickney();
    let (contract, booked) = book(&mut rig, captain, npc, "300");
    let purse = booked["purse"].as_u64().unwrap();
    let payee = booked["payee"].as_u64().unwrap();
    let before = (survey_money(&rig.tw, purse), survey_money(&rig.tw, payee));
    invite(&mut rig, captain, npc, contract);
    captain_boards_at_stickney(&mut rig, captain);
    let (out, cancellation) = command(&mut rig, captain, &format!("+passage/cancel #{}", npc.0));
    assert_eq!(cancellation.len(), 1, "{out}");
    assert_eq!(booking(&mut rig, contract)["phase"], "Aboard");
    assert!(!matches!(
        parent(&rig.tw, npc),
        SpatialParent::Interior { .. }
    ));
    let (out, departure) = command(&mut rig, captain, "+ship/undock ceres");
    assert!(out.contains("still being confirmed"), "{out}");
    assert!(
        departure.is_empty(),
        "no burn before cancellation commits: {out}"
    );

    rig = reboot(rig, &[captain]);
    pump(&mut rig, 4);
    for _ in 0..8 {
        survey_sweep(&mut rig);
    }
    assert_eq!(booking(&mut rig, contract)["phase"], "Cancelled");
    assert_eq!(survey_money(&rig.tw, purse), (before.0.0, 0));
    assert_eq!(survey_money(&rig.tw, payee), before.1);
    let (out, departure) = command(&mut rig, captain, "+ship/undock ceres");
    assert!(
        out.contains("Clearance filed for"),
        "the recovered cancellation releases departure: {out}"
    );
    assert_eq!(departure.len(), 1);
    no_refused_writes(&rig.tw);
}

#[test]
fn passenger_expired_untravelled_booking_refunds_and_releases_the_role() {
    let (mut rig, captain, _hull, npc) = at_stickney();
    let (contract, booked) = book(&mut rig, captain, npc, "300");
    let purse = booked["purse"].as_u64().unwrap();
    let payee = booked["payee"].as_u64().unwrap();
    let before = (survey_money(&rig.tw, purse), survey_money(&rig.tw, payee));
    let terminal = booked["deadline_ic"].as_i64().unwrap() + 86_400 + 61;
    let _ = to_ic(&mut rig, terminal);
    for _ in 0..8 {
        survey_sweep(&mut rig);
        pump(&mut rig, 2);
    }
    assert_eq!(booking(&mut rig, contract)["phase"], "Cancelled");
    assert_eq!(survey_money(&rig.tw, purse), (before.0.0, 0));
    // Other account activity during a full IC year is unrelated; the passenger
    // contract must not contain a payment to this captain.
    assert!(!matches!(
        survey_contract(&rig.tw, contract),
        mush_economy::ContractState::Settled { .. }
    ));
    let host = rig
        .tw
        .world()
        .module_state::<mush_npc::NpcHostState>()
        .unwrap();
    assert_eq!(host.relationships.personal(npc, captain).trust, 0);
    assert_eq!(host.personal_memory.experience_count(npc), 0);
    rig = reboot(rig, &[captain]);
    pump(&mut rig, 2);
    assert_eq!(booking(&mut rig, contract)["phase"], "Cancelled");
    assert_eq!(survey_money(&rig.tw, purse), (before.0.0, 0));

    // A fresh captain avoids coupling role reuse to an old charter's annual
    // loan/recall consequences. This is another real Ceres->Stickney journey.
    let (next, hull) = charter(&mut rig, "NextCaptain", 203, "Second Passage");
    load(&mut rig, &hull, 150, 200, 91_000);
    board(&mut rig, next);
    let ticket = file_and_launch(&mut rig, next, ObjId(hull.hull), "+ship/undock stickney");
    arrive(&mut rig, &ticket, "stickney_port");
    let out = run(&mut rig.tw, next, "+ship/leave");
    assert!(out.contains("You cycle the lock out into"), "{out}");
    let room = rig.tw.world().get(npc).unwrap().location.unwrap();
    teleport(&mut rig.tw, next, room);
    let (status, queued) = command(&mut rig, next, "+passage Leila");
    assert!(queued.is_empty());
    let reply = conversation_status(&mut rig, npc, next);
    for text in [&status, &reply] {
        assert!(
            text.contains("looking for passage to ceres") && text.contains("+passage/offer"),
            "released cancellation is available again: {text}"
        );
        assert!(
            !text.contains("Passenger Moth")
                && !text.contains("agreed fare")
                && !text.contains("Captain"),
            "old agreement stays private: {text}"
        );
    }
    let (status, queued) = command(&mut rig, captain, "+passage Leila");
    assert!(queued.is_empty());
    assert!(
        status.contains("canceled")
            && status.contains("Passenger Moth")
            && status.contains("agreed fare"),
        "old captain keeps agreement details: {status}"
    );
    let (new_contract, new_booking) = book(&mut rig, next, npc, "300");
    assert_ne!(new_contract, contract);
    assert_eq!(new_booking["captain"], json!(next));
    assert_eq!(survey_money(&rig.tw, purse), (before.0.0, 30_000));
    no_refused_writes(&rig.tw);
}

#[test]
fn passenger_boarding_fails_closed_when_the_saved_clearance_is_unreadable() {
    let (mut rig, captain, hull, npc) = at_stickney();
    let (contract, booked) = book(&mut rig, captain, npc, "300");
    let key = tacsim::port::voyage::voyage_key(ObjId(hull.hull));
    rig = reboot_editing(rig, key.as_str(), &[captain], |doc| {
        doc["schema"] = json!(999);
    });
    pump(&mut rig, 2);
    let before = parent(&rig.tw, npc);
    let (out, queued) = command(&mut rig, captain, &format!("+passage/board #{}", npc.0));
    assert!(
        queued.is_empty(),
        "an unreadable clearance cannot be treated as absent: {out}"
    );
    assert_eq!(parent(&rig.tw, npc), before);
    assert_eq!(booking(&mut rig, contract), booked);
    assert_eq!(
        survey_money(&rig.tw, booked["purse"].as_u64().unwrap()).1,
        30_000
    );
    no_refused_writes(&rig.tw);
}

#[test]
fn passenger_conversation_quote_cannot_override_a_newly_committed_booking() {
    let (mut rig, captain, _hull, npc) = at_stickney();
    let contract = next_contract(&rig.tw);
    let (quote, _) = command(&mut rig, captain, &format!("+passage/offer #{}=300", npc.0));
    let (out, queued) = command(&mut rig, captain, &acceptance(&quote));
    assert_eq!(queued.len(), 1, "{out}");
    land_all(&mut rig, &queued);
    let booked = booking(&mut rig, contract);
    assert_eq!(booked["phase"], "Booked");

    // No port tick has refreshed the conversation projection since the typed
    // booking landed. A read-only NPC quote may therefore be out of date.
    let provider = rig
        .tw
        .engine()
        .registry
        .interface_provider("passenger")
        .unwrap();
    let reply = support::with_ctx(&mut rig.tw, |ctx| {
        ctx.actor = captain;
        provider.invoke(
            ctx,
            mush_core::AbilityCall {
                npc,
                asker: captain,
            },
            "passenger.offer",
            &json!({"fare_minor": 35_000}),
        )
    })
    .expect("the stale read-only projection can only quote, never book");
    let next = next_contract(&rig.tw);
    let (out, queued) = command(&mut rig, captain, &acceptance(&reply.text));
    assert!(
        out.contains("already") || out.contains("second"),
        "live acceptance rejects stale conversation: {out}"
    );
    assert!(queued.is_empty());
    assert_eq!(next_contract(&rig.tw), next);
    assert_eq!(booking(&mut rig, contract), booked);
    no_refused_writes(&rig.tw);
}

#[test]
fn short_passage_accept_uses_last_shown_quote_and_still_rejects_missing_or_expired() {
    let (mut rig, captain, _row, npc) = at_stickney();
    let contract = next_contract(&rig.tw);

    // 1. Short +passage/accept before any quote was shown is refused.
    let (out, queued) = command(&mut rig, captain, &format!("+passage/accept #{}", npc.0));
    assert!(out.contains("Ask for a passage offer first"), "{out}");
    assert!(queued.is_empty());
    assert_eq!(next_contract(&rig.tw), contract);

    // 2. Conversational passenger.offer records the shown quote so short +passage/accept works.
    let provider = rig
        .tw
        .engine()
        .registry
        .interface_provider("passenger")
        .expect("passenger interface");
    let reply = support::with_ctx(&mut rig.tw, |ctx| {
        ctx.actor = captain;
        provider.invoke(
            ctx,
            mush_core::AbilityCall {
                npc,
                asker: captain,
            },
            "passenger.offer",
            &json!({"fare_minor": 30_000}),
        )
    })
    .expect("conversational quote succeeds");
    assert!(reply.text.contains(&format!("+passage/accept #{}", npc.0)));

    // 3. Expired shown quote is still refused by short +passage/accept.
    let now = rig.tw.world().now();
    rig.tw.set_now(now + 601);
    let (out, queued) = command(&mut rig, captain, &format!("+passage/accept #{}", npc.0));
    assert!(out.contains("stale"), "{out}");
    assert!(queued.is_empty());
    assert_eq!(next_contract(&rig.tw), contract);

    // 4. Fresh quote accepts cleanly via short +passage/accept #<id> without typing the hash.
    let (quote, queued) = command(&mut rig, captain, &format!("+passage/offer #{}=320", npc.0));
    assert!(queued.is_empty());
    assert!(quote.contains(&format!("+passage/accept #{}", npc.0)));
    let (out, queued) = command(&mut rig, captain, &format!("+passage/accept #{}", npc.0));
    assert!(out.contains("Passage agreement filed"), "{out}");
    assert_eq!(queued.len(), 1);
    land_all(&mut rig, &queued);
    assert_eq!(booking(&mut rig, contract)["phase"], "Booked");
    assert_eq!(booking(&mut rig, contract)["fare_minor"], 32_000);
    no_refused_writes(&rig.tw);
}

/// The `port.fleet` row of `hull` as `reader` pulls it, and the whole frame.
fn fleet_row(rig: &mut Rig, reader: ObjId, hull: ObjId) -> (Value, Value) {
    let frame = support::pull_feed(
        &mut rig.tw,
        reader,
        tacsim::port_fleet_feed::PORT_FLEET_FEED,
        // As a frame writes the id (B-511).
        json!({
            "sections": ["hulls", "passengers"],
            "hull_id": hull.to_string(),
            "include_completed_passengers": true,
        }),
    );
    let rows = frame["hulls"]["rows"].as_array().expect("hull rows");
    assert_eq!(rows.len(), 1, "the reader may see the hull: {frame}");
    (rows[0].clone(), frame)
}

/// **B-503, B-507, B-543: seeing a hull is not reading her captain's business.** A mate at a
/// station of the ship sees her row in `port.fleet`. The sailing plan stays its author's and the
/// passenger's fare its captain's, as `+ship/orders` and `+passage` have it. The passage a ship last
/// left under shows while she flies it and never once she is docked.
#[test]
fn a_mate_reads_neither_the_captains_plan_nor_the_fares_nor_an_ended_passage() {
    let (mut rig, captain, row, npc) = at_stickney();
    let hull = ObjId(row.hull);
    let mate = pilot(&mut rig, "Mate", 202);
    support::with_ctx(&mut rig.tw, |ctx| {
        let station = mush_sim::StationId::new("mate").expect("a station id");
        let channels = [mush_core::ChannelId::new("comms").expect("a channel id")].into();
        mush_sim::declare_station(ctx, hull, &station, "mate", &channels, None, 1)
            .expect("the station");
        mush_sim::commands::assign_station(ctx, hull, &station, mate).expect("the seat");
    });

    let (contract, _) = book(&mut rig, captain, npc, "350");
    captain_boards_at_stickney(&mut rig, captain);
    let out = run(&mut rig.tw, captain, "+ship/order sell metals all min=40");
    assert!(out.contains("filed"), "{out}");

    // Docked at Stickney after a flight from Ceres.
    let (own, frame) = fleet_row(&mut rig, captain, hull);
    assert_eq!(own["berth_state"], "docked");
    assert_eq!(own["voyage"]["departed"], Value::Null, "she has arrived");
    assert_eq!(own["orders_plan"]["author_id"], json!(captain.to_string()));
    assert_eq!(own["posture"], "return");
    assert_eq!(
        own["orders_plan"]["steps"]["rows"].as_array().map(Vec::len),
        Some(1)
    );
    let fare = &frame["passengers"]["rows"][0];
    assert_eq!(fare["contract_id"], json!(contract));
    // A port has the same three names wherever the feed sends one.
    let stickney = json!([own["port"], own["venue"], own["port_name"]]);
    assert_eq!(stickney[0], "stickney_port", "{own}");
    let from = &fare["from"];
    assert_eq!(
        json!([from["port"], from["venue"], from["port_name"]]),
        stickney
    );
    let deadline = &fare["deadline_ic"];
    assert!(deadline.is_i64(), "{fare}");

    let (seen, frame) = fleet_row(&mut rig, mate, hull);
    assert_eq!(seen["voyage"]["departed"], Value::Null, "nor for the mate");
    assert_eq!(seen["orders_plan"], Value::Null, "the plan is its author's");
    // `+ship/posture` tells it of the ship that it sets, and the mate sets none.
    assert_eq!(seen["posture"], Value::Null);
    assert_eq!(seen["may_set_posture"], false);
    assert_eq!(
        frame["passengers"],
        json!({ "rows": [], "total": 0, "truncated": false, "record_unreadable": false }),
        "the fares are the captain's"
    );

    // A planned departure: that the plan filed the clearance, and at which step, is the plan's.
    let out = run(&mut rig.tw, captain, "+ship/order clear");
    assert!(!out.contains("No sailing plan"), "{out}");
    let (out, queued) = command(&mut rig, captain, &format!("+passage/cancel #{}", npc.0));
    assert_eq!(queued.len(), 1, "{out}");
    land_all(&mut rig, &queued);
    let out = run(&mut rig.tw, captain, "+ship/order depart ceres");
    assert!(out.contains("filed"), "{out}");
    let mut burn = Vec::new();
    for _ in 0..10 {
        burn = fire(&mut rig).1;
        if fleet_row(&mut rig, captain, hull).0["voyage"]["pending"].is_object() {
            break;
        }
        land_quietly(&mut rig, &burn);
    }
    let (own, _) = fleet_row(&mut rig, captain, hull);
    let filed = &own["voyage"]["pending"];
    assert_eq!(
        filed["step_id"],
        own["orders_plan"]["steps"]["rows"][0]["id"]
    );
    assert!(filed["step_id"].is_u64(), "the plan filed it: {filed}");
    assert_eq!(filed["attempt"], json!(1));
    let (seen, _) = fleet_row(&mut rig, mate, hull);
    let shown = &seen["voyage"]["pending"];
    assert_eq!(shown["filed_ic"], filed["filed_ic"], "the clearance shows");
    assert_eq!(shown["step_id"], Value::Null, "nothing says a plan did it");
    assert_eq!(shown["attempt"], Value::Null);

    // Under way, the passage is a live fact and both read it.
    let seq = u32::try_from(filed["seq"].as_u64().expect("a burn sequence")).expect("a u32");
    land_quietly(&mut rig, &burn);
    let ticket = ticket(&mut rig.tw, hull, seq).expect("the ticket");
    let (_, queued) = fire(&mut rig);
    land_quietly(&mut rig, &queued);
    for reader in [captain, mate] {
        let (row, _) = fleet_row(&mut rig, reader, hull);
        assert_eq!(row["berth_state"], "under_way");
        let departed = &row["voyage"]["departed"];
        assert_eq!(departed["pilot_id"], json!(captain.to_string()));
        assert_eq!(departed["depart_ic"], json!(ticket.plan.depart_ic));
        assert_eq!(departed["from"]["port"], "stickney_port", "{departed}");
        assert_eq!(departed["to"]["port"], "ceres_port", "{departed}");
        let passage = &row["voyage"]["passage"];
        assert!(passage["remaining_utc_secs"].is_u64(), "{passage}");
        assert_eq!(passage["from_port_name"], departed["from"]["port_name"]);
    }
}

/// **B-505: `port.fleet` names the ship that `+ship/order` and `+ship/undock` act on**, which need
/// not be the one the reader is aboard, and says of each row what the two commands would answer. A
/// mate at a station of the captain's ship has a charter of their own, docked at another port.
#[test]
fn the_feed_says_which_ship_the_commands_take_and_why_not() {
    let (mut rig, captain, row, npc) = at_stickney();
    let hull = ObjId(row.hull);
    let (mate, own) = charter(&mut rig, "Mate", 202, "Tally Moth");
    let own = ObjId(own.hull);
    support::with_ctx(&mut rig.tw, |ctx| {
        let station = mush_sim::StationId::new("mate").expect("a station id");
        let channels = [mush_core::ChannelId::new("comms").expect("a channel id")].into();
        mush_sim::declare_station(ctx, hull, &station, "mate", &channels, None, 1)
            .expect("the station");
        mush_sim::commands::assign_station(ctx, hull, &station, mate).expect("the seat");
    });
    let bridge = ObjId(row.rooms[&cid("bridge")]);

    // What each row says, held to what the commands answer.
    let answers = |rig: &mut Rig, who: ObjId, hull: ObjId| {
        let (row, frame) = fleet_row(rig, who, hull);
        for (can, why, line) in [
            ("can_order", "order_blocked_text", "+ship/order pause"),
            ("can_undock", "undock_blocked_text", "+ship/undock nowhere"),
        ] {
            let said = run(&mut rig.tw, who, line);
            match row[why].as_str() {
                Some(why) => assert!(said.contains(why), "{line}: {said}, not {why}"),
                // Taken as far as this ship goes: only what was typed is wrong.
                None => assert!(
                    said.contains("No sailing plan is filed") || said.contains("No passage leaves"),
                    "{line}: {said}"
                ),
            }
            assert_eq!(row[can], row[why].is_null(), "{row}");
        }
        (json!([row["can_order"], row["can_undock"]]), row, frame)
    };

    // The mate stands aboard the captain's ship. Their commands go to their own, at Ceres.
    teleport(&mut rig.tw, mate, bridge);
    let (can, _, frame) = answers(&mut rig, mate, own);
    assert_eq!(can, json!([false, false]));
    assert_eq!(frame["active_hull_id"], json!(hull.to_string()));
    assert_eq!(frame["commanded_hull_id"], json!(own.to_string()));
    let (aboard, _) = fleet_row(&mut rig, mate, hull);
    let is = |row: &Value| json!([row["is_active"], row["is_commanded"], row["standing"]]);
    assert_eq!(is(&aboard), json!([true, false, "crew"]));
    assert_eq!(aboard["aboard"], true);
    assert_eq!(
        json!([aboard["can_order"], aboard["can_undock"]]),
        json!([false, false])
    );
    for why in ["order_blocked_text", "undock_blocked_text"] {
        assert_eq!(aboard[why], "Your +ship commands go to the Tally Moth.");
    }
    let (theirs, _) = fleet_row(&mut rig, mate, own);
    assert_eq!(is(&theirs), json!([false, true, "charter"]));
    // B-539: the line is the one `+ship` prints, and says nothing of being aboard.
    assert_eq!(theirs["aboard"], false);
    let line = theirs["status_line"].as_str().expect("a line");
    assert!(line.starts_with("Tally Moth (Dray): docked"), "{line}");
    let said = run(&mut rig.tw, mate, "+ship");
    assert!(said.contains(line), "{said}, not {line}");

    // In a room of her port the plan can be filed, and she undocks only from aboard.
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    teleport(&mut rig.tw, mate, exchange);
    assert_eq!(answers(&mut rig, mate, own).0, json!([true, false]));
    assert_eq!(fleet_row(&mut rig, mate, own).0["aboard"], false);
    board(&mut rig, mate);
    let (can, row, _) = answers(&mut rig, mate, own);
    assert_eq!(can, json!([true, true]), "{row}");
    assert_eq!(row["aboard"], true);
    assert_eq!(row["status_line"], line, "the same from aboard");

    // A passenger who is not aboard yet holds the captain's departure, and says so.
    let _ = book(&mut rig, captain, npc, "350");
    captain_boards_at_stickney(&mut rig, captain);
    let (can, row, _) = answers(&mut rig, captain, hull);
    assert_eq!(can, json!([true, false]));
    let why = row["undock_blocked_text"].as_str().expect("a reason");
    assert!(why.contains("Board your booked passenger"), "{why}");
}

/// **B-538: a booking in `port.fleet` says whether its fare is held and whether it is paid**, as
/// `+passage` does, and whether `+passage/board` and `+passage/cancel` are open, with the line of
/// the command when they are not.
#[test]
fn the_feed_tells_a_fare_that_is_held_from_one_that_is_paid() {
    let (mut rig, captain, row, npc) = at_stickney();
    let hull = ObjId(row.hull);
    let says = |rig: &mut Rig, status: &str| {
        let (_, frame) = fleet_row(rig, captain, hull);
        let row = &frame["passengers"]["rows"][0];
        for (can, why, line) in [
            ("can_board", "board_blocked_text", "+passage/board"),
            ("can_cancel", "cancel_blocked_text", "+passage/cancel"),
        ] {
            assert_eq!(row[can], row[why].is_null(), "{row}");
            if let Some(why) = row[why].as_str() {
                let (said, queued) = command(rig, captain, &format!("{line} #{}", npc.0));
                assert!(said.contains(why), "{line}: {said}, not {why}");
                assert!(queued.is_empty(), "{line}: {said}");
            }
        }
        let said = run(&mut rig.tw, captain, "+passage");
        assert!(said.contains(status), "{said}, not {status}");
        let flags = ["phase", "fare_reserved", "paid", "can_board", "can_cancel"];
        json!(flags.map(|flag| row[flag].clone()))
    };

    // Accepted by the captain, and not yet by the traveler.
    let (quote, _) = command(&mut rig, captain, &format!("+passage/offer #{}=350", npc.0));
    let contract = next_contract(&rig.tw);
    let (_, queued) = command(&mut rig, captain, &acceptance(&quote));
    land_all(&mut rig, &queued);
    assert_eq!(
        says(&mut rig, "awaiting fare reservation"),
        json!(["booked", false, false, false, true])
    );
    // The money can hold a cancellation too: here the contract is for another fare.
    let family = handles(&rig.tw).families.passengers;
    let key = serde_json::from_value(json!(contract)).expect("booking key");
    let booked = typed(&mut rig.tw, &family, &key).expect("the booking");
    let mut other = booked.clone();
    other.fare_minor += 1;
    super::port_feed_samples::put(&mut rig, &family, &key, other);
    assert_eq!(
        says(&mut rig, "awaiting fare reservation"),
        json!(["booked", false, false, false, false])
    );
    super::port_feed_samples::put(&mut rig, &family, &key, booked);
    pump(&mut rig, 4);
    assert_eq!(
        says(&mut rig, "fare reserved; ready to board"),
        json!(["booked", true, false, true, true])
    );

    // Canceled: the contract settles too, and nobody was paid.
    let (out, queued) = command(&mut rig, captain, &format!("+passage/cancel #{}", npc.0));
    assert_eq!(queued.len(), 1, "{out}");
    land_all(&mut rig, &queued);
    for _ in 0..8 {
        survey_sweep(&mut rig);
    }
    pump(&mut rig, 2);
    assert!(matches!(
        survey_contract(&rig.tw, contract),
        mush_economy::ContractState::Settled { .. }
    ));
    assert_eq!(
        says(&mut rig, "canceled"),
        json!(["canceled", false, false, false, false])
    );

    // Aboard, she may still be put ashore until the ship leaves.
    let (contract, _) = book(&mut rig, captain, npc, "350");
    invite(&mut rig, captain, npc, contract);
    assert_eq!(
        says(&mut rig, "aboard"),
        json!(["aboard", true, false, false, true])
    );
    captain_boards_at_stickney(&mut rig, captain);
    let ticket = file_and_launch(&mut rig, captain, hull, "+ship/undock ceres");
    assert_eq!(
        says(&mut rig, "aboard"),
        json!(["aboard", true, false, false, false])
    );
    arrive(&mut rig, &ticket, "ceres_port");
    assert_eq!(
        says(&mut rig, "arrived; payment settling"),
        json!(["delivered", true, false, false, false])
    );
    for _ in 0..8 {
        survey_sweep(&mut rig);
    }
    pump(&mut rig, 3);
    assert_eq!(
        says(&mut rig, "arrived and paid"),
        json!(["delivered", false, true, false, false])
    );
}

/// **B-541: the plan in `port.fleet` says when the next departure is due and where each step
/// runs**, as `+ship/orders` prints them, for a ship under way too.
#[test]
fn the_plan_says_when_the_next_departure_is_due_and_where_each_step_runs() {
    let (mut rig, captain, row, _) = at_stickney();
    let hull = ObjId(row.hull);
    captain_boards_at_stickney(&mut rig, captain);
    let _ = file_and_launch(&mut rig, captain, hull, "+ship/undock ceres");
    for step in ["depart stickney at=daily 14:00", "sell metals all min=40"] {
        let out = run(&mut rig.tw, captain, &format!("+ship/order {step}"));
        assert!(out.contains("filed"), "{out}");
    }
    let plan = |rig: &mut Rig| {
        let (row, _) = fleet_row(rig, captain, hull);
        let plan = row["orders_plan"].clone();
        let steps = plan["steps"]["rows"].as_array().expect("steps").clone();
        let ports = ["port", "venue", "port_name"];
        let ports: Vec<Value> = steps
            .iter()
            .map(|step| json!(ports.map(|key| step[key].clone())))
            .collect();
        let next = &plan["next_due"];
        assert_eq!(next["step_id"], steps[0]["id"], "{next}");
        (next["due_utc"].as_i64(), ports, plan)
    };

    let (due, ports, sent) = plan(&mut rig);
    let due = due.expect("the next departure is due");
    // The hour is ahead, and she leaves no port before she docks.
    assert_eq!(sent["next_due"]["state"], "waiting", "{sent}");
    assert_eq!(sent["next_due"]["waits_for"], "docking", "{sent}");
    let now = rig.tw.world().now();
    assert_eq!(due.rem_euclid(86_400), 14 * 3_600);
    assert!(due > now && due <= now + 86_400, "{due} at {now}");
    assert_eq!(sent["departs_utc"], Value::Null, "she is not docked");
    assert_eq!(
        ports,
        [
            json!(["ceres_port", "ceres", "Ceres Freeport"]),
            json!(["stickney_port", "stickney", "Stickney Yards"]),
        ]
    );
    let out = run(&mut rig.tw, captain, "+ship/orders");
    let line =
        "Next due: order 1 when the Passenger Moth docks at Ceres Freeport, not before 14:00 UTC";
    assert!(out.contains(line), "{out}");
    for at in ["— next, at Ceres Freeport", "— pending, at Stickney Yards"] {
        assert!(out.contains(at), "{out}");
    }

    // Nothing is due while the plan is paused.
    let _ = run(&mut rig.tw, captain, "+ship/order pause");
    assert_eq!(plan(&mut rig).0, None);
    let out = run(&mut rig.tw, captain, "+ship/orders");
    assert!(out.contains("Next due: nothing while"), "{out}");

    // Without the departure the sale is next, and it waits until she docks. So does a departure that
    // has no hour.
    for (edits, step) in [(["del 1", "resume"], 2), (["del 2", "depart stickney"], 3)] {
        for edit in edits {
            let _ = run(&mut rig.tw, captain, &format!("+ship/order {edit}"));
        }
        let (row, _) = fleet_row(&mut rig, captain, hull);
        let next = &row["orders_plan"]["next_due"];
        let text = format!("order {step} when the Passenger Moth docks at Ceres Freeport.");
        assert_eq!(
            *next,
            json!({
                "step_id": step,
                "state": "waiting",
                "due_utc": null,
                "waits_for": "docking",
                "text": text,
            })
        );
        let out = run(&mut rig.tw, captain, "+ship/orders");
        assert!(out.contains(&text), "{out}");
    }
}
