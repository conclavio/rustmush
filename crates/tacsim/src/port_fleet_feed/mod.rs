//! **Structured port fleet, voyage, sailing orders, passengers, crew condition & unit grants feed**
//! (`port.fleet`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render all authorized hulls, live voyage/clearance status, queued autonomous
//! sailing orders and log trails, berth arrears, passenger bookings, and the
//! actor's own crew/medical/custody status without regex-scraping `+ship`,
//! `+ship/orders`, `+passage`, `+berth`, or `+crew`.
//!
//! A reader who may see a hull does not thereby see her captain's business. A sailing plan goes
//! only to its author and a passenger booking only to its captain, as `+ship/orders` and
//! `+passage` have it. Nor do they learn who is held aboard her: a captive is listed to the captor
//! and to the captain of the hull that carries them, as `+ship/captives` has it, and a person's
//! condition is their own to read. A unit grant is told to its two sides, as `@unitgrant/list` does.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.fleet`.

mod captives;
mod crew_status;
pub(crate) mod hulls;
mod passengers;
mod unit_grants;

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{HookReadContext, ObjId, PanelSectionHandle, QueryHandler, World};
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use self::captives::build_captives_section;
use self::crew_status::build_crew_status_section;
use self::hulls::{ForecastLimiter, build_hulls_section, hulls_in_view};
pub(crate) use self::passengers::FareObserver;
use self::passengers::build_passengers_json;
use self::unit_grants::build_unit_grants_section;
use crate::field::crew::CrewRecord;
use crate::port::owned;
use crate::port::ship::{Sails, no_charter};
use crate::port_feed_wire::{
    Sections, decode_closed_params, disabled_frame, enabled_store, object_id, open_port_frame,
    panel_reply,
};

/// Pulled panel feed returning live authorized hulls, voyage/clearance status,
/// queued sailing orders, berth arrears, passenger bookings, captives, crew status, and unit grants.
pub const PORT_FLEET_FEED: &str = "port.fleet";

/// Schema version for `port.fleet`.
pub const PORT_FLEET_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
pub(crate) const SECTIONS: [&str; 5] = [
    "hulls",
    "passengers",
    "captives",
    "crew_status",
    "unit_grants",
];
/// Why there is no row for the hull a client asked for. One line, whether there is no such ship or
/// the reader may not see her, so that a guess at a number learns nothing.
const NO_SUCH_HULL: &str = "No ship of that number is yours to see.";

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortFleetParams {
    #[serde(default, deserialize_with = "object_id")]
    hull_id: Option<ObjId>,
    #[serde(default)]
    include_completed_orders: Option<bool>,
    #[serde(default)]
    include_completed_passengers: Option<bool>,
    #[serde(default)]
    sections: Sections,
}

/// The sections that `panel.changed` counts here.
#[derive(Clone)]
struct Counted {
    passengers: PanelSectionHandle,
    captives: PanelSectionHandle,
    crew_status: PanelSectionHandle,
}

impl Counted {
    /// Count a change of one section for each of `readers`.
    fn mark(
        w: &mut World,
        section: fn(&Counted) -> &PanelSectionHandle,
        readers: impl IntoIterator<Item = ObjId>,
    ) {
        let Some(counted) = w.module_state::<Counted>().cloned() else {
            return;
        };
        for reader in readers {
            section(&counted).mark(w, reader);
        }
    }
}

/// The crew record `after` was written, in the place of `before`. With `all_read` it replaced the last
/// one that could not be read.
pub(crate) fn crew_changed(
    w: &mut World,
    before: Option<&CrewRecord>,
    after: &CrewRecord,
    all_read: bool,
) {
    let captors = captives::readers_of_change(w, before, after, all_read);
    Counted::mark(w, |counted| &counted.captives, captors);
    Counted::mark(w, |counted| &counted.crew_status, [after.character]);
}

/// Register the `port.fleet` pulled panel feed, its query handler and its counted sections.
///
/// # Errors
///
/// [`ModError`] if a name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let counted = Counted {
        passengers: reg.panel_section("port.fleet/passengers")?,
        captives: reg.panel_section("port.fleet/captives")?,
        crew_status: reg.panel_section("port.fleet/crew_status")?,
    };
    reg.state(counted);
    passengers::register(reg);
    drop(reg.panel_feed(PORT_FLEET_FEED)?);
    reg.state(ForecastLimiter::default());
    reg.query_handler(PORT_FLEET_FEED, Arc::new(PortFleetQuery))?;
    Ok(())
}

struct PortFleetQuery;

fn answer(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &Value,
) -> Result<OutputEvent, RichText> {
    const BAD_QUERY: &str = "Invalid port fleet query.";
    let parsed: PortFleetParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
    parsed.sections.check(&SECTIONS, BAD_QUERY)?;
    let data = build_port_fleet_frame(ctx, w, actor, &parsed);
    panel_reply(
        PORT_FLEET_FEED,
        params,
        data,
        "Port fleet payload too large.",
    )
}

impl QueryHandler for PortFleetQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        answer(None, w, actor, params)
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        params: &Value,
    ) -> Result<OutputEvent, RichText> {
        answer(Some(context), context.world(), actor, params)
    }
}

/// Build the structured `port.fleet` keyframe JSON for `actor`.
#[must_use]
fn build_port_fleet_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &PortFleetParams,
) -> Value {
    let Some(store) = enabled_store(w) else {
        return disabled_frame(PORT_FLEET_FEED, PORT_FLEET_SCHEMA_VERSION);
    };
    let (mut frame, venue) = open_port_frame(
        w,
        actor,
        PORT_FLEET_FEED,
        PORT_FLEET_SCHEMA_VERSION,
        &params.sections,
    );
    let now_ic = w.world_ic_now().at;
    let actor_room = w.get(actor).and_then(|o| o.location);
    // Once for the whole frame: a list of 16 hulls asks for it many times over (B-555).
    let sails = Sails::of(w, actor);
    let commanded = sails.helm.map(|helm| helm.hull);
    // Aboard a ship they may not see, a captor's or a friend's, the reader's own is the active one.
    let active = sails
        .active(w, actor_room, venue.as_ref())
        .map(|resolved| resolved.hull)
        .filter(|hull| sails.may_see(w, *hull))
        .or(commanded);
    frame.put("active_hull_id", json!(active.map(|h| h.to_string())));
    frame.put("commanded_hull_id", json!(commanded.map(|h| h.to_string())));
    // One whose record does not read is marked in `hulls` for whoever would have her there.
    let refused = params.hull_id.is_some_and(|hull| {
        hulls_in_view(w, &sails, active, Some(hull)).is_empty()
            && !owned::dark_hulls_of(w, actor).contains(&hull)
    });
    frame.put("hull_refused_text", json!(refused.then_some(NO_SUCH_HULL)));
    // Nobody who commands a ship has none, so only the others look for one.
    let shipless = commanded.is_none()
        && hulls_in_view(w, &sails, active, None).is_empty()
        && owned::dark_hulls_of(w, actor).is_empty();
    let no_ship = shipless.then(|| no_charter(w, actor).to_string());
    frame.put("no_ship_text", json!(no_ship));

    frame.section("hulls", || {
        let completed = params.include_completed_orders.unwrap_or(false);
        build_hulls_section(ctx, w, store, &sails, active, params.hull_id, completed)
    });
    frame.section("passengers", || {
        let completed = params.include_completed_passengers.unwrap_or(false);
        build_passengers_json(ctx, w, actor, now_ic, params.hull_id, completed)
    });
    frame.section("captives", || build_captives_section(w, &sails, now_ic));
    frame.section("crew_status", || {
        build_crew_status_section(w, actor, now_ic)
    });
    frame.section("unit_grants", || build_unit_grants_section(ctx, w, actor));
    frame.finish()
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::{CanonicalId, Flags, ObjKind};
    use mush_org::PrincipalId;
    use mush_proto::PanelFrameKind;
    use smol_str::SmolStr;

    use crate::field::crew::{
        self, CREW_FORMAT, CrewBook, CrewCondition, CrewLocation, CrewRecord, Treatment,
    };
    use crate::port::orders::{
        self, HoldNote, LogLine, OnShort, Order, OrderState, Orders, PlanState, What,
    };
    use crate::port::passenger;
    use crate::port::passenger::store::{Booking, BookingKey, Phase as PassengerPhase};
    use crate::port::when::NotBefore;
    use crate::port_feed_wire::test_rig::{
        self, handles_mut, name_faults, port_map_at_ceres, rows, wired_world, yard_ship,
    };
    use crate::port_fleet_feed::crew_status::tests::crew_record;
    use crate::port_fleet_feed::hulls::tests::{owe_berth, seat_aboard};
    use crate::store::TacsimStore;

    pub(crate) type TestResult = Result<(), Box<dyn std::error::Error>>;

    pub(crate) fn enabled_world() -> mush_testkit::TestWorld {
        let cfg = crate::config::TacsimConfig {
            enabled: true,
            ..Default::default()
        };
        mush_testkit::TestWorld::with_modules(vec![Box::new(crate::TacsimRuleset::with_config(
            cfg,
        ))])
    }

    #[test]
    fn disabled_world_returns_enabled_false_schema_v1() -> TestResult {
        let mut tw = mush_testkit::TestWorld::new();
        let alice = tw.spawn_player("Alice");
        let w = &tw.engine().world;
        let handler = PortFleetQuery;
        let Ok(OutputEvent::Panel { feed, kind, data }) = handler.query(w, alice, &json!({}))
        else {
            return crate::test_checks::failed("expected Panel output event");
        };
        check_eq!(feed.as_str(), PORT_FLEET_FEED);
        check_eq!(kind, PanelFrameKind::Keyframe);
        check_eq!(data["schema"]["id"], json!(PORT_FLEET_FEED));
        check_eq!(data["schema"]["version"], json!(PORT_FLEET_SCHEMA_VERSION));
        check_eq!(data["enabled"], json!(false));
        Ok(())
    }

    #[test]
    fn rejects_unknown_params_and_non_player_actors() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let thing = tw
            .world_mut()
            .create(ObjKind::Thing, "Helm", ObjId(1), None)?;
        let going_player = tw.spawn_player("GoingPlayer");
        if let Some(obj) = tw.world_mut().get_mut(going_player) {
            obj.flags.insert(Flags::GOING);
        }
        let w = &tw.engine().world;
        let handler = PortFleetQuery;

        check!(
            handler
                .query(w, alice, &json!({ "bogus_key": true }))
                .is_err()
        );
        check!(handler.query(w, thing, &json!({})).is_err());
        check!(handler.query(w, going_player, &json!({})).is_err());
        check!(handler.query(w, alice, &Value::Null).is_ok());
        check!(
            handler
                .query(
                    w,
                    alice,
                    &json!({
                        "hull_id": 42,
                        "include_completed_orders": true,
                        "include_completed_passengers": true
                    })
                )
                .is_ok()
        );
        Ok(())
    }

    /// What `line` answers `who`.
    pub(crate) fn said(tw: &mut mush_testkit::TestWorld, who: ObjId, line: &str) -> String {
        tw.run(who, line)
            .iter()
            .map(|(_, event)| format!("{event:?}\n"))
            .collect()
    }

    /// **A change of the mind aboard is told to the one whom `+ship/mind` answers**, and not to staff,
    /// who may see her. While her captain is somebody's captive the command refuses them, and they are
    /// told nothing.
    #[test]
    fn the_mind_aboard_is_told_to_whoever_the_command_answers() -> TestResult {
        let mut tw = wired_world();
        let people = ["Captain", "Captor", "Clerk"].map(|name| tw.spawn_player(name));
        let [captain, captor, clerk] = people;
        let staff = tw.world_mut().get_mut(clerk).ok_or("a player")?;
        staff.powers.insert(mush_core::Powers::SIM_ADMIN);
        let hull = yard_ship(&mut tw, 1, "Quiet Finch", PrincipalId::Object(captain))?;
        let captors = yard_ship(&mut tw, 2, "Grey Tern", PrincipalId::Object(captor))?;
        // Her epoch record, where the claim that was asked for stands, is written.
        let epochs = handles_mut(&mut tw)?.families.epochs.clone();
        let event = mush_core::WorldEvent::ActionStateChanged {
            owner: epochs.owner().clone(),
            family: epochs.descriptor().id().clone(),
            keys: vec![crate::port::epoch::EpochKey(hull).key_text().into()],
        };
        let numbers_after = |tw: &mut mush_testkit::TestWorld| {
            let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
            tw.engine_mut().emit_world_event(&event, &mut out, &mut fx);
            let number =
                |who| mush_core::panel_changes::revision(tw.world(), who, "port.fleet/hulls");
            people.map(number)
        };
        check_eq!(numbers_after(&mut tw), [1, 0, 0]);
        let taken = CrewLocation::Captured {
            carrier: captors,
            captor,
            since_ic: 0,
        };
        crew::hold_for_tests(tw.world_mut(), crew_record(captain, taken));
        check_eq!(numbers_after(&mut tw), [1, 0, 0]);
        Ok(())
    }

    /// **B-504, B-509**: a captive keeps the ships that are theirs and sees nothing of the captor's.
    /// Each `can_*` is false with the line that its command answers, and extraction opens at the
    /// moment the frame names.
    #[test]
    fn a_captive_keeps_their_own_ships_and_is_told_when_they_may_leave() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let (alice, bob) = (tw.spawn_player("Alice"), tw.spawn_player("Bob"));
        let own = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let captors = yard_ship(&mut tw, 2, "Grey Tern", PrincipalId::Object(bob))?;
        seat_aboard(&mut tw, captors, alice)?;
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .orders
            .insert(own, Orders::fresh(own, alice, 1));
        // At her station she sees both, and her commands go to her own.
        let mut pull = |args| test_rig::pull(&mut tw, alice, PORT_FLEET_FEED, args);
        let free = pull(json!({})).ok_or("answers")?;
        let ids = |frame: &Value| -> Result<Vec<Value>, String> {
            let list = rows(&frame["hulls"])?;
            Ok(list.iter().map(|row| row["hull_id"].clone()).collect())
        };
        let (own_id, captors_id) = (json!(own.to_string()), json!(captors.to_string()));
        check_eq!(ids(&free)?, [captors_id.clone(), own_id.clone()]);
        check_eq!(free["active_hull_id"], captors_id);
        check_eq!(free["commanded_hull_id"], own_id);

        let bound = i64::from(crate::field::config(tw.world()).captive_bound_s);
        let now = tw.world().world_ic_now().at;
        let taken = |since_ic| CrewLocation::Captured {
            carrier: captors,
            captor: bob,
            since_ic,
        };
        crew::hold_for_tests(tw.world_mut(), crew_record(alice, taken(now)));
        let mut pull = |args| test_rig::pull(&mut tw, alice, PORT_FLEET_FEED, args);
        let held = pull(json!({})).ok_or("answers")?;
        check_eq!(json!(ids(&held)?), json!([own_id]));
        check_eq!(held["active_hull_id"], own_id);
        let ask = json!({ "hull_id": captors_id });
        check_eq!(ids(&pull(ask).ok_or("answers")?)?, Vec::<Value>::new());
        let row = &held["hulls"]["rows"][0];
        check_eq!(row["orders_plan"]["author_id"], json!(alice.to_string()));
        let status = &held["crew_status"];
        check_eq!(status["location"]["extract_from_ic"], json!(now + bound));
        for (gate, text, line) in [
            (
                &row["can_order"],
                &row["order_blocked_text"],
                "+ship/order stop",
            ),
            (
                &row["can_undock"],
                &row["undock_blocked_text"],
                "+ship/undock stickney",
            ),
            (&row["can_board"], &row["board_blocked_text"], "+ship/board"),
            (&row["can_leave"], &row["leave_blocked_text"], "+ship/leave"),
            (
                &row["may_set_posture"],
                &row["set_posture_blocked_text"],
                "+ship/posture hold",
            ),
            (
                &row["orders_plan"]["can_pause"],
                &row["orders_plan"]["pause_blocked_text"],
                "+ship/order pause",
            ),
            (
                &row["orders_plan"]["can_resume"],
                &row["orders_plan"]["resume_blocked_text"],
                "+ship/order resume",
            ),
            (
                &row["can_seal"],
                &row["seal_blocked_text"],
                "+ship/mind filed:1 go",
            ),
            (
                &row["can_unseal"],
                &row["unseal_blocked_text"],
                "+ship/mind off go",
            ),
            (
                &status["can_extract"],
                &status["extract_blocked_text"],
                "+sortie/extract",
            ),
        ] {
            check_eq!((line, gate), (line, &json!(false)));
            let text = text.as_str().ok_or("a reason")?;
            let answer = said(&mut tw, alice, line);
            check!(answer.contains(text), "{line}: {answer}, not {text}");
        }
        check!(said(&mut tw, alice, "+ship").contains("Salt Moth"));
        // Nor does a captive read of the mind aboard, as the command has it.
        check!(free["hulls"]["rows"][1]["mind"].is_object());
        check_eq!(row["mind"], Value::Null);

        // Past the bound it opens, and once asked for it is on its way.
        crew::hold_for_tests(tw.world_mut(), crew_record(alice, taken(now - bound)));
        let extract = |tw: &mut mush_testkit::TestWorld| -> Result<Value, &'static str> {
            let frame = test_rig::pull(tw, alice, PORT_FLEET_FEED, json!({})).ok_or("answers")?;
            let status = &frame["crew_status"];
            Ok(json!([
                status["can_extract"],
                status["extract_blocked_text"]
            ]))
        };
        check_eq!(extract(&mut tw)?, json!([true, null]));
        check!(said(&mut tw, alice, "+sortie/extract").contains("Extraction requested"));
        let coming = extract(&mut tw)?;
        check_eq!(coming[0], json!(false));
        let text = coming[1].as_str().ok_or("a reason")?;
        check!(text.contains("already on its way"), "{text}");
        check!(said(&mut tw, alice, "+sortie/extract").contains(text));

        // A passenger set free aboard a ship that is not theirs may ask, and nobody at a port.
        let released = CrewLocation::Carrier { hull: captors };
        crew::hold_for_tests(tw.world_mut(), crew_record(alice, released));
        tw.world_mut().move_to(alice, captors)?;
        check_eq!(extract(&mut tw)?, json!([true, null]));
        let ashore = CrewLocation::Port {
            port: SmolStr::new("ceres"),
        };
        crew::hold_for_tests(tw.world_mut(), crew_record(alice, ashore));
        check_eq!(extract(&mut tw)?, json!([false, crew::NOT_STRANDED]));
        Ok(())
    }

    /// **B-557**: the sample of what the other two fleet samples have no example of: a plan that is
    /// held, with a step of each kind, a crew member who is not at liberty, and a mind on its way aboard.
    #[test]
    fn the_held_sample_matches_the_live_frame() -> TestResult {
        use crate::field::crew::Extraction;
        use crate::port::epoch::{EpochKey, ShipEpochRecord};
        use crate::surface::excursion::ClaimCursor;

        let mut tw = wired_world();
        test_rig::mint_credit(&mut tw);
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let hull = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let mut plan = Orders::fresh(hull, alice, 1);
        plan.state = PlanState::Held;
        plan.cursor = Some(1);
        plan.hold = Some(HoldNote {
            order: 1,
            reason: "The hold is full.".to_owned(),
            since: 100,
            retry: false,
        });
        plan.log.push(LogLine {
            utc: 100,
            ic: 2_400,
            order: 1,
            text: "The hold is full.".to_owned(),
        });
        let metals = CanonicalId::new("metals")?;
        let depart = |not_before, not_after_s, via| -> Result<What, Box<dyn std::error::Error>> {
            Ok(What::Depart {
                to: CanonicalId::new("stickney")?,
                not_before,
                not_after_s,
                on_fail: OnShort::Skip,
                crew: vec![ObjId(12)],
                throttle_permille: Some(800),
                via,
                arrive: None,
                fuel_t: None,
            })
        };
        let steps = [
            What::Buy {
                good: metals.clone(),
                qty: orders::Qty::Units(10),
                max_major: Some(40),
                on_short: OnShort::Partial,
            },
            What::Buy {
                good: CanonicalId::new("volatiles")?,
                qty: orders::Qty::Fill,
                max_major: None,
                on_short: OnShort::Hold,
            },
            What::Sell {
                good: metals,
                qty: orders::Qty::All,
                min_major: Some(30),
                on_short: OnShort::Skip,
            },
            depart(NotBefore::Utc(900), None, None)?,
            depart(
                NotBefore::UtcDaily("19:30".to_owned()),
                Some(3_600),
                Some(CanonicalId::new("luna")?),
            )?,
            What::AwaitTv {
                slot: Some(1),
                until_ic_h: 2,
            },
            What::Stop,
        ];
        for (id, what) in (1..).zip(steps) {
            let held = id == 1;
            plan.orders.push(Order {
                id,
                state: if held {
                    OrderState::Held
                } else {
                    OrderState::Pending
                },
                attempt: u32::from(held),
                refusals: u8::from(held),
                retry_at: held.then_some(160),
                announced: false,
                reached: None,
                what,
                awaited: None,
            });
        }
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .orders
            .insert(hull, plan);
        owe_berth(
            &mut tw,
            &PrincipalId::Object(alice),
            "ceres_port",
            hull,
            1_500,
        )?;
        let ceres = SmolStr::new_static("ceres");
        let record = CrewRecord {
            format: CREW_FORMAT,
            character: alice,
            location: CrewLocation::Processing {
                port: ceres.clone(),
                release_due_ic: 90_000,
                charge: Some(mush_economy::ObligationId(4)),
            },
            condition: CrewCondition::Injured,
            at_ic: 500,
            organizer: None,
            extraction: Some(Extraction {
                port: ceres.clone(),
                requested_ic: 400,
                due_ic: 80_000,
                abandoned: false,
                forced: true,
                capture: None,
            }),
            treatment: Some(Treatment {
                port: ceres,
                started_ic: 500,
                due_ic: 85_000,
                medical: true,
            }),
            resolve_permille: None,
        };
        if let Some(book) = tw.world_mut().module_state_mut::<CrewBook>() {
            book.insert_for_test(record);
        }
        let npc = tw
            .world_mut()
            .create(ObjKind::Npc, "Leila", ObjId(1), None)?;
        let booking = Booking {
            schema: 1,
            id: 12,
            revision: 2,
            npc,
            captain: alice,
            hull,
            traveller_key: "leila".to_owned(),
            origin: "ceres".to_owned(),
            destination: "stickney".to_owned(),
            purse: 1,
            payee: 2,
            fare_minor: 35_000,
            accepted_ic: 100,
            deadline_ic: 90_000,
            contract: 12,
            phase: PassengerPhase::Delivered,
            journey: Some(passenger::store::JourneyProof {
                route: "stickney_ceres_direct".to_owned(),
                departed_ic: 200,
                arrival_ic: 2_000,
            }),
            delivered: Some(passenger::store::OutcomeStamp {
                at_ic: 2_100,
                at_utc: 2_100,
            }),
            cancelled: None,
        };
        let families = handles_mut(&mut tw)?.families.clone();
        test_rig::commit(&mut tw, &families.passengers, &BookingKey(12), booking)?;
        let mut index = passenger::store::BookingIndex::default();
        index.current.insert(npc.0, 12);
        test_rig::commit(&mut tw, &families.passenger_index, &0, index)?;
        let mut epochs = ShipEpochRecord::fresh(hull);
        epochs.claim = Some(Box::new(ClaimCursor::Opening {
            operator: alice,
            licence: 7,
            org: None,
            launch_ic: 400,
            tries: 0,
        }));
        test_rig::commit(&mut tw, &families.epochs, &EpochKey(hull), epochs)?;
        let args = json!({ "include_completed_passengers": true });
        let frame = test_rig::pull(&mut tw, alice, PORT_FLEET_FEED, args).ok_or("answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        check_eq!(
            rows(&frame["hulls"]["rows"][0]["orders_plan"]["steps"])?.len(),
            7
        );
        crate::port_feed_wire::port_sample::hold_sample(
            "port_fleet_held.json",
            &frame,
            &[
                "/hulls/rows/0/berth_arrears/debts",
                "/hulls/rows/0/mind/license_id",
                "/hulls/rows/0/orders_plan/hold",
                "/hulls/rows/0/orders_plan/recent_log/rows",
                "/crew_status/location",
                "/crew_status/hold",
                "/crew_status/treatment",
                "/crew_status/extraction",
                "/passengers/rows/0/journey",
            ],
        )?;
        Ok(())
    }

    /// **B-511**: an object id is taken as a frame writes it, or as a bare number.
    #[test]
    fn a_hull_is_asked_for_by_the_id_a_frame_sends() -> TestResult {
        for asked in [json!("#901"), json!(901)] {
            let params: PortFleetParams = serde_json::from_value(json!({ "hull_id": asked }))?;
            check_eq!(params.hull_id, Some(ObjId(901)));
        }
        for bad in [json!("901"), json!("#x"), json!(-1), json!([901])] {
            let refused = serde_json::from_value::<PortFleetParams>(json!({ "hull_id": bad }));
            check!(refused.is_err(), "{refused:?}");
        }
        let none: PortFleetParams = serde_json::from_value(json!({ "hull_id": null }))?;
        check_eq!(none.hull_id, None);
        Ok(())
    }
}
