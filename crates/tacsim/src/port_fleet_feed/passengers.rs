//! The `passengers` section of `port.fleet`: the captain's own agreements.

use std::cmp::Reverse;
use std::sync::Arc;

use mush_core::{Ctx, HookReadContext, ObjId, Registrar, World, WorldEvent, WorldEventKind};
use mush_economy::{Amount, EconomicEvent, EconomyObserver, EconomyStore};
use serde_json::{Value, json};

use crate::port::board::money;
use crate::port::coop::name_of;
use crate::port::families::PortHandles;
use crate::port::passenger::store::{Booking, BookingKey, Phase as PassengerPhase};
use crate::port::passenger::{
    boarding_open, cancellation_open, economy as fare, store as passenger_store,
};
use crate::port_feed_wire::{capped, marked, port_of_venue_word};
use crate::port_fleet_feed::Counted;

/// Maximum passenger bookings returned in one frame.
const MAX_PASSENGER_BOOKINGS: usize = 32;

fn passenger_phase_label(phase: PassengerPhase) -> &'static str {
    match phase {
        PassengerPhase::Booked => "booked",
        PassengerPhase::Aboard => "aboard",
        PassengerPhase::Delivered => "delivered",
        PassengerPhase::Cancelled => "canceled",
    }
}

/// One of the captain's agreements, with what `+passage` says of its fare and whether
/// `+passage/board` and `+passage/cancel` are open (B-538).
fn build_passenger_json(w: &World, now_ic: i64, b: &Booking) -> Value {
    let remaining_deadline_ic_secs = b.deadline_ic.saturating_sub(now_ic).max(0);
    let journey_json = b.journey.as_ref().map(|j| {
        json!({
            "route": j.route.as_str(),
            "departed_ic": j.departed_ic,
            "arrival_ic": j.arrival_ic,
        })
    });
    let board_blocked = boarding_open(w, b).err();
    let cancel_blocked = cancellation_open(w, b).err();
    json!({
        "id": b.id,
        "npc_id": b.npc.to_string(),
        "npc_name": name_of(w, b.npc),
        "captain_id": b.captain.to_string(),
        "hull_id": b.hull.to_string(),
        "hull_name": name_of(w, b.hull),
        "from": port_of_venue_word(w, Some(b.origin.as_str())),
        "to": port_of_venue_word(w, Some(b.destination.as_str())),
        "fare_minor": b.fare_minor,
        "fare_text": money(w, Amount::from_minor(b.fare_minor)),
        "phase": passenger_phase_label(b.phase),
        "fare_reserved": fare::active(w, b),
        // The contract of a canceled passage settles too, with the fare back to the traveler.
        "paid": b.phase == PassengerPhase::Delivered && fare::settled(w, b),
        "can_board": board_blocked.is_none(),
        "board_blocked_text": board_blocked,
        "can_cancel": cancel_blocked.is_none(),
        "cancel_blocked_text": cancel_blocked,
        "accepted_ic": b.accepted_ic,
        "deadline_ic": b.deadline_ic,
        "remaining_deadline_ic_secs": remaining_deadline_ic_secs,
        "contract_id": b.contract,
        "journey": journey_json,
        "delivered_at_ic": b.delivered.as_ref().map(|s| s.at_ic),
        "canceled_at_ic": b.cancelled.as_ref().map(|s| s.at_ic),
    })
}

/// The captain's own agreements, as `+passage` lists them: crew aboard and her next captain do not
/// read the fares (B-507). Those on the hull asked for alone, when the reader named one. Live before
/// finished, the newest first.
pub(super) fn build_passengers_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    now_ic: i64,
    requested: Option<ObjId>,
    include_completed: bool,
) -> Value {
    let live = |b: &Booking| matches!(b.phase, PassengerPhase::Booked | PassengerPhase::Aboard);
    // One bad receipt fails the whole book, as it does for `+passage`, so every reader is told the
    // same and nobody learns whose it is.
    let book = ctx.and_then(|hook| {
        passenger_store::list_in(hook)
            .inspect_err(|error| {
                tracing::warn!(%error, "tacsim: the passenger book cannot be read");
            })
            .ok()
    });
    let unreadable = book.is_none();
    let mut seen: Vec<Booking> = book
        .into_iter()
        .flatten()
        .filter(|b| b.captain == actor && requested.is_none_or(|hull| b.hull == hull))
        .filter(|b| include_completed || live(b))
        .collect();
    seen.sort_by_key(|b| (!live(b), Reverse(b.id)));
    let list = capped(seen, MAX_PASSENGER_BOOKINGS, |b| {
        build_passenger_json(w, now_ic, &b)
    });
    marked(list, unreadable)
}

/// Hear of the bookings, which are typed records: each is its captain's.
pub(super) fn register(reg: &mut Registrar<'_>) {
    reg.subscribe(
        WorldEventKind::ActionStateChanged,
        Arc::new(|ctx: &mut Ctx<'_>, event: &WorldEvent| {
            let WorldEvent::ActionStateChanged {
                owner,
                family,
                keys,
            } = event
            else {
                return;
            };
            let Some(handles) = ctx.w.module_state::<PortHandles>() else {
                return;
            };
            let bookings = handles.families.passengers.clone();
            if owner != bookings.owner() || family != bookings.descriptor().id() {
                return;
            }
            let captains: Vec<ObjId> = keys
                .iter()
                .filter_map(|key| key.parse().ok().map(BookingKey))
                .filter_map(|key| ctx.action_state(&bookings, &key).ok().flatten())
                .map(|booking| booking.captain)
                .collect();
            Counted::mark(ctx.w, |counted| &counted.passengers, captains);
        }),
    );
}

/// **What the economy does with a fare, told to the captain**: it is held, or paid, or goes back. The
/// booking does not change then.
#[derive(Debug)]
pub(crate) struct FareObserver;

impl EconomyObserver for FareObserver {
    fn on_economic_event(&self, ctx: &mut Ctx<'_>, event: &EconomicEvent) {
        let EconomicEvent::ContractChanged { id, .. } = event else {
            return;
        };
        let economy = ctx.w.module_state::<EconomyStore>();
        let contract = economy.and_then(|economy| economy.snapshot().contract(*id));
        let captain = contract.and_then(fare::captain_of);
        Counted::mark(ctx.w, |counted| &counted.passengers, captain);
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port::passenger;
    use crate::port_feed_wire::test_rig::{self, name_faults, rows, stage_lane, wired_world};
    use crate::port_fleet_feed::PORT_FLEET_FEED;
    use crate::port_fleet_feed::tests::TestResult;

    /// **B-553**: past the cap a finished booking goes before a live one, and an old one before a new
    /// one. Another captain's are in no count.
    #[test]
    fn a_cut_passenger_list_keeps_the_live_bookings() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let families = tw
            .world()
            .module_state::<PortHandles>()
            .ok_or("port handles")?
            .families
            .clone();
        let mut index = passenger::store::BookingIndex::default();
        for id in 1..=41_u64 {
            let npc = 9_000 + u32::try_from(id)?;
            let done = id > 30 && id <= 40;
            index.current.insert(npc, id);
            let booking = Booking {
                schema: 1,
                id,
                revision: 1,
                npc: ObjId(npc),
                captain: if id == 41 { bob } else { alice },
                hull: ObjId(901),
                traveller_key: "leila".to_owned(),
                origin: "ceres".to_owned(),
                destination: "stickney".to_owned(),
                purse: 1,
                payee: 2,
                fare_minor: 100,
                accepted_ic: 10,
                deadline_ic: 5_000,
                contract: id,
                phase: if done {
                    PassengerPhase::Delivered
                } else {
                    PassengerPhase::Booked
                },
                journey: done.then(|| passenger::store::JourneyProof {
                    route: "ceres_stickney".to_owned(),
                    departed_ic: 11,
                    arrival_ic: 19,
                }),
                delivered: done.then_some(passenger::store::OutcomeStamp {
                    at_ic: 20,
                    at_utc: 20,
                }),
                cancelled: None,
            };
            test_rig::commit(&mut tw, &families.passengers, &BookingKey(id), booking)?;
        }
        test_rig::commit(&mut tw, &families.passenger_index, &0, index)?;

        let mut pull = |args| test_rig::pull(&mut tw, alice, PORT_FLEET_FEED, args);
        let live = pull(json!({})).ok_or("the feed answers")?;
        check_eq!(live["passengers"]["total"], json!(30));
        check_eq!(live["passengers"]["truncated"], json!(false));
        check_eq!(
            live["passengers"]["rows"][0]["from"]["port"],
            json!("ceres_port")
        );
        check_eq!(name_faults(&live), Vec::<String>::new());
        let all = pull(json!({ "include_completed_passengers": true })).ok_or("answers")?;
        let list = &all["passengers"];
        let ids: Vec<u64> = rows(list)?
            .iter()
            .filter_map(|r| r["id"].as_u64())
            .collect();
        let want: Vec<u64> = (1..=30).rev().chain([40, 39]).collect();
        check_eq!(ids, want);
        check_eq!(list["total"], json!(40));
        check_eq!(list["truncated"], json!(true));
        // A booking that landed is told to its captain, and to nobody else.
        let told = |tw: &mush_testkit::TestWorld| -> Result<[u64; 3], &'static str> {
            let w = tw.world();
            let counted = w.module_state::<Counted>().ok_or("the counts")?;
            Ok([alice, bob, ObjId(1)].map(|who| counted.passengers.revision(w, who)))
        };
        check_eq!(told(&tw)?, [0, 0, 0]);
        for (id, now) in [(7_u64, [1, 0, 0]), (41, [1, 1, 0])] {
            let event = WorldEvent::ActionStateChanged {
                owner: families.passengers.owner().clone(),
                family: families.passengers.descriptor().id().clone(),
                keys: vec![id.to_string().into()],
            };
            let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
            tw.engine_mut().emit_world_event(&event, &mut out, &mut fx);
            check_eq!((id, told(&tw)?), (id, now));
        }
        let mut pull = |args| test_rig::pull(&mut tw, alice, PORT_FLEET_FEED, args);
        // B-542: a client that asks for one ship gets the bookings on her alone.
        for (hull, total) in [("#901", 30), ("#902", 0)] {
            let asked = pull(json!({ "hull_id": hull })).ok_or("answers")?;
            check_eq!((hull, &asked["passengers"]["total"]), (hull, &json!(total)));
        }

        // B-552: one receipt that is gone fails the book, as it does for `+passage`. Every captain
        // is told so, and none is told whose it is or shown a shorter list as the whole.
        let mut index = passenger::store::BookingIndex::default();
        for id in 1..=42 {
            index.current.insert(9_000 + u32::try_from(id)?, id);
        }
        test_rig::commit(&mut tw, &families.passenger_index, &0, index)?;
        for reader in [alice, bob] {
            let frame =
                test_rig::pull(&mut tw, reader, PORT_FLEET_FEED, json!({})).ok_or("answers")?;
            check_eq!(
                frame["passengers"],
                json!({
                    "rows": [], "total": null, "truncated": false, "record_unreadable": true,
                })
            );
        }
        Ok(())
    }
}
