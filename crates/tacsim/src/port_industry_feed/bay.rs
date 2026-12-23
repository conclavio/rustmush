//! The `bay` section of `port.industry`: ships and rigs under repair.

use mush_core::{CanonicalId, Flags, HookReadContext, ObjId, World};
use mush_economy::Amount;
use mush_market::MarketId;
use serde_json::{Value, json};

use crate::port::bay_work::{self, BayHull, BayHullState, BayJob, BayQuote, OrderStatus, Right};
use crate::port::board::money;
use crate::port::coop::name_of;
use crate::port::ship::{Berth, Sails, berth_of, hull_view};
use crate::port_feed_wire::{Reader, Share, capped, merged, port_of_entry};
use crate::store::TacsimStore;

/// Maximum hulls in the bay section of one frame.
const MAX_BAY_HULLS: usize = 16;

/// A bay job as its record has it, with the feed's names for its kind and its lot.
fn build_bay_job_json(job: &BayJob) -> Value {
    let mut fields = json!(job);
    if let Some(fields) = fields.as_object_mut() {
        for (stored, sent) in [("job", "kind"), ("lot", "lot_id")] {
            if let Some(value) = fields.remove(stored) {
                fields.insert(sent.to_owned(), value);
            }
        }
    }
    fields
}

/// What the bays have ever done to a hull, and whether they still owe her an inventory act. A hull with
/// no record has had nothing done; of one whose record does not read nobody knows, so 0 or false would
/// be a false answer.
fn bay_totals(state: Option<&BayHullState>) -> Value {
    let record = match state {
        Some(BayHullState::Unreadable) => {
            return json!({
                "record_unreadable": true,
                "orders_total": null,
                "repaired_kg": null,
                "scrapped_kg": null,
                "loaded_kg": null,
                "settling": null,
            });
        }
        Some(BayHullState::Present(rec)) => Some(rec),
        None => None,
    };
    json!({
        "record_unreadable": false,
        "orders_total": record.map_or(0, |rec| rec.orders),
        "repaired_kg": record.map_or(0, |rec| rec.repaired_kg),
        "scrapped_kg": record.map_or(0, |rec| rec.scrapped_kg),
        "loaded_kg": record.map_or(0, |rec| rec.loaded_kg),
        "settling": record.is_some_and(|rec| rec.owed.is_some()),
    })
}

/// The loose material a port's workshop keeps. A port with no record has kept none; one whose
/// record does not read may have some.
fn build_shop_bale_json(w: &World, store: &TacsimStore, port: &CanonicalId) -> Value {
    let bale = store.shop_bale(port);
    let kept = json!({
        "record_unreadable": bale.is_none(),
        "alloys_kg": bale.as_ref().map(|shop| shop.kg.alloys_kg),
        "fittings_kg": bale.as_ref().map(|shop| shop.kg.fittings_kg),
        "pending": bale.as_ref().map(|shop| shop.pending.is_some()),
    });
    merged(kept, port_of_entry(w, Some(port)))
}

/// A hull's open or last order in the bays.
fn build_bay_order_json(w: &World, rec: &BayHull, now_ic: i64) -> Option<Value> {
    let ord = rec.order.as_ref()?;
    let remaining_ic_secs = if ord.status == OrderStatus::Open {
        Some(
            ord.paused
                .unwrap_or_else(|| ord.due_ic.saturating_sub(now_ic).max(0)),
        )
    } else {
        Some(0)
    };
    let jobs: Vec<Value> = ord
        .jobs
        .iter()
        .map(|j| {
            json!({
                "job": build_bay_job_json(&j.job),
                "needs_facility": j.job.needs().word(),
                // An order that files no fee charges for no line of it.
                "cost_minor": ord.contract.map(|_| j.cost_minor),
                "part_minor": ord.contract.map(|_| j.part_minor),
                "duration_ic_secs": BayQuote::secs(std::slice::from_ref(j), ord.class),
                "points": j.points,
            })
        })
        .collect();
    Some(json!({
        "seq": ord.seq,
        "status": ord.status,
        "right": ord.right,
        "facility_id": ord.facility.to_string(),
        "facility_class": ord.class.word(),
        "fee_minor": ord.fee_minor,
        "fee_text": money(w, Amount::from_minor(ord.fee_minor)),
        "started_ic": ord.started_ic,
        "due_ic": ord.due_ic,
        "remaining_ic_secs": remaining_ic_secs,
        "paused_remaining_ic_secs": ord.paused,
        "closed_ic": ord.closed_ic,
        "note": ord.note,
        "job_count": ord.jobs.len(),
        "jobs": jobs,
        "settling": ord.draw_act.is_some() && rec.owed.is_some(),
    }))
}

/// **What `+bay <hull>` tells anybody it answers**, of a block's fields: one who stands by her, or
/// who holds a right that is less than her title. The rest is for her crew and her title holder.
const TOLD_TO_ANYBODY: [&str; 12] = [
    "hull_id",
    "hull_name",
    "docked",
    "port",
    "venue",
    "port_name",
    "standing",
    "damage_summary",
    "berthed",
    "active_order",
    "settling",
    "record_unreadable",
];
/// The same of her berth.
const BERTH_TOLD: [&str; 2] = ["workshop_id", "workshop_name"];
/// The same of her open or last order, which the one who booked it reads whole.
const ORDER_TOLD: [&str; 9] = [
    "seq",
    "status",
    "facility_class",
    "fee_minor",
    "fee_text",
    "due_ic",
    "remaining_ic_secs",
    "paused_remaining_ic_secs",
    "note",
];

/// Null every field of `block` that is not in `told`.
fn withhold(block: &mut Value, told: &[&str]) {
    for (_, value) in block
        .as_object_mut()
        .into_iter()
        .flatten()
        .filter(|(name, _)| !told.contains(&name.as_str()))
    {
        *value = Value::Null;
    }
}

/// The record of a hull's bay work, when there is one and it reads.
const fn present(state: Option<&BayHullState>) -> Option<&BayHull> {
    match state {
        Some(BayHullState::Present(record)) => Some(record),
        Some(BayHullState::Unreadable) | None => None,
    }
}

/// Whether `actor` booked the hull's open or last order.
fn booked_by(record: &BayHull, actor: ObjId) -> bool {
    record
        .order
        .as_ref()
        .is_some_and(|order| order.requester == actor)
}

/// **The hulls whose bay block a frame carries.** The one the client named, when `+bay` would tell
/// the reader of her. Else the ship they act from, then the rigs in a bay or a workshop that they
/// hold a right over, then the other rigs that stand in the room.
fn bay_hulls(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    reader: Reader,
    room: Option<ObjId>,
    ship: Option<ObjId>,
    named: Option<ObjId>,
) -> Vec<ObjId> {
    let actor = reader.actor;
    let Some(hook) = ctx else {
        return Vec::new();
    };
    if let Some(hull) = named {
        let known =
            hull_view(w, hull).is_some() || mush_tactics::module::unit_of(w, hull).is_some();
        let told = known && bay_work::command::may_inspect(hook, actor, hull);
        return told.then_some(hull).into_iter().collect();
    }
    let is_staff = crate::commands::is_staff(w, actor);
    let worked_on = |hull: ObjId| {
        present(store.bay_hull(hull)).is_some_and(|record| {
            booked_by(record, actor) || record.berth.as_ref().is_some_and(|at| at.by == actor)
        })
    };
    let mut theirs: Vec<(Share, ObjId)> = bay_work::rigs_in_bays(w)
        .into_iter()
        .filter_map(|hull| {
            let share = match bay_work::own_right_in(hook, actor, hull) {
                // One grant may be over every rig of an organization: those come after the
                // reader's own.
                Some(Right::Grant) => Share::Organization,
                Some(_) => Share::Own,
                // Staff may do more. That is their business where they did it, or when they ask.
                None if is_staff && bay_work::right_in(hook, actor, hull).is_some() => {
                    reader.of_organization(|| worked_on(hull))?
                }
                None => return None,
            };
            Some((share, hull))
        })
        .collect();
    theirs.sort_unstable();
    let theirs: Vec<ObjId> = theirs.into_iter().map(|(_, hull)| hull).collect();
    let beside = room
        .map_or(&[][..], |room| w.contents_of(room))
        .iter()
        .copied()
        .filter(|hull| !theirs.contains(hull) && bay_work::is_rig(w, *hull))
        .filter(|hull| {
            let dark = w.get(*hull).is_none_or(|o| o.flags.contains(Flags::DARK));
            is_staff || (!dark && hook.can_perceive(actor, *hull))
        });
    ship.into_iter()
        .chain(theirs.iter().copied())
        .chain(beside)
        .collect()
}

/// `hull`'s bay block. `standing` is the reader's word for the ship they act from.
fn build_bay_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    sails: &Sails,
    hull: ObjId,
    standing: Option<&'static str>,
    port_id: Option<&CanonicalId>,
) -> Value {
    let actor = sails.actor;
    let now_ic = w.world_ic_now().at;
    let view = hull_view(w, hull);
    let rig_mark = || {
        crate::port::owned::rig_row(w, hull)
            .map(|rig| rig.mark.clone())
            .or_else(|| crate::port::yard::rig_lease(w, hull).map(|lease| lease.mark))
    };
    let right = ctx.and_then(|hook| bay_work::right_in(hook, actor, hull));
    let crew = view.is_some() && sails.may_view_stowage(w, hull);
    // Same P2-TSW-45 authorization gate as `port.trade`: never expose bay/repair internals
    // to passengers, visitors, stowaways, or captives.
    let free = crate::field::crew::held(w, actor).is_none();
    let full = crew || crate::commands::is_staff(w, actor) || (right == Some(Right::Title) && free);
    let standing = match standing {
        None if crew => json!(sails.standing(hull).standing_word),
        None => json!(right),
        Some(word) => json!(word),
    };
    let (docked, docked_port) = match berth_of(w, hull) {
        Berth::Docked { map, .. } => (true, Some(map.entry.clone())),
        // A rig is where the port's workshop, or her carrier there, has her.
        Berth::UnderWay | Berth::Elsewhere => {
            let facility = bay_work::facility_of(w, hull).ok();
            (false, facility.and_then(|at| at.port))
        }
    };
    let under_sale = bay_work::under_sale(w, hull);
    let damage_summary = crate::port::ship::damage_line(w, hull);

    let bay_state = store.bay_hull(hull);
    let bay_record = present(bay_state);

    let mut berthed_json = bay_record.and_then(|rec| {
        rec.berth.as_ref().map(|b| {
            json!({
                "workshop_id": b.workshop.to_string(),
                "workshop_name": name_of(w, b.workshop),
                "carrier_id": b.carrier.map(|id| id.to_string()),
                "bay_room_id": b.bay_room.map(|id| id.to_string()),
                "at_ic": b.at_ic,
            })
        })
    });

    let mut active_order_json = bay_record.and_then(|rec| build_bay_order_json(w, rec, now_ic));

    let booked = free && bay_record.is_some_and(|rec| booked_by(rec, actor));
    for (block, told, whole) in [
        (&mut berthed_json, &BERTH_TOLD[..], full),
        (&mut active_order_json, &ORDER_TOLD, full || booked),
    ] {
        if let Some(block) = block.as_mut().filter(|_| !whole) {
            withhold(block, told);
        }
    }

    let bale_json = bay_record.and_then(|rec| {
        rec.bale.map(|b| {
            json!({
                "alloys_kg": b.alloys_kg,
                "fittings_kg": b.fittings_kg,
            })
        })
    });

    let shop_bale_json = port_id.map(|pid| build_shop_bale_json(w, store, pid));

    let unit = view.as_ref().map(|view| view.unit.clone());
    let unit = unit.or_else(|| crate::port::hull::live_unit_id(w, hull));
    let mut bay = json!({
        "hull_id": hull.to_string(),
        "hull_name": name_of(w, hull),
        "mark": view.as_ref().map_or_else(rig_mark, |view| Some(view.row.mark.clone())),
        "unit": unit.map(|unit| unit.to_string()),
        "class": view.as_ref().map_or("rig", |view| view.class_word()),
        "docked": docked,
        "standing": standing,
        "under_sale": under_sale,
        "damage_summary": damage_summary,
        "scrapped_ic": bay_record.and_then(|r| r.scrapped_ic),
        "bale": bale_json,
        "berthed": berthed_json,
        "active_order": active_order_json,
        "shop_bale": shop_bale_json,
    });
    bay = merged(bay, bay_totals(bay_state));
    bay = merged(bay, port_of_entry(w, docked_port.as_ref()));
    if !full {
        withhold(&mut bay, &TOLD_TO_ANYBODY);
    }
    bay
}

/// The `bay` section: a block for each of [`bay_hulls`]. `venue` and `entry` are of the port the
/// reader stands in, and `named` is the hull the client asked for.
pub(super) fn build_bay_section(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    reader: Reader,
    venue: Option<&MarketId>,
    entry: Option<&CanonicalId>,
    named: Option<ObjId>,
) -> Value {
    let actor = reader.actor;
    let actor_room = w.get(actor).and_then(|o| o.location);
    // Once for the whole section (B-555).
    let sails = Sails::of(w, actor);
    let ship = sails
        .active(w, actor_room, venue)
        .filter(|ship| sails.may_view_stowage(w, ship.hull));
    let hulls = bay_hulls(
        ctx,
        w,
        store,
        reader,
        actor_room,
        ship.map(|ship| ship.hull),
        named,
    );
    capped(hulls, MAX_BAY_HULLS, |hull| {
        let standing = ship
            .filter(|ship| ship.hull == hull)
            .map(|ship| ship.standing_word);
        build_bay_json(ctx, w, store, &sails, hull, standing, entry)
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::ObjKind;
    use mush_org::PrincipalId;
    use mush_tactics::unit::SectionId;

    use crate::port::bay_work::{Bale, BayOrder, FacilityClass, QuotedJob};
    use crate::port::works::WorksState;
    use crate::port_feed_wire::enabled_store;
    use crate::port_feed_wire::test_rig::{name_faults, pull};
    use crate::port_industry_feed::PORT_INDUSTRY_FEED;
    use crate::port_industry_feed::orders::tests::sample_contract;
    use crate::port_industry_feed::tests::{TestResult, enabled_world};

    /// **B-557**: the sample of what `port_industry.json` has no example of: a ship in the bay with
    /// work under way and an opened bale, and an order that waits to be collected.
    #[test]
    fn the_bay_sample_matches_the_live_frame() -> TestResult {
        use crate::port_feed_wire::port_sample::hold_sample;
        use crate::port_feed_wire::test_rig::{port_map_at_ceres, wired_world, yard_ship};

        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let hull = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let shop = tw
            .world_mut()
            .create(ObjKind::Room, "Refit Hall", ObjId(1), None)?;
        let now = tw.world().world_ic_now().at;

        let mut record = BayHull::new(hull);
        record.orders = 1;
        record.repaired_kg = 200;
        record.bale = Some(Bale {
            alloys_kg: 450,
            fittings_kg: 220,
        });
        record.berth = Some(crate::port::bay_work::BerthRow {
            workshop: shop,
            carrier: None,
            bay_room: None,
            slot: None,
            by: alice,
            at_ic: now - 200,
        });
        let quoted = |job, part_minor| QuotedJob {
            job,
            cost_minor: 2_500,
            secs: 3_600,
            points: 10,
            part_minor,
        };
        record.order = Some(BayOrder {
            seq: 1,
            requester: alice,
            right: Right::Title,
            facility: shop,
            class: FacilityClass::Workshop,
            jobs: vec![
                quoted(
                    BayJob::Armor {
                        section: SectionId::new("bow")?,
                    },
                    0,
                ),
                quoted(
                    BayJob::Replace {
                        component: mush_tactics::unit::ComponentId::new("drive")?,
                        lot: Some(mush_inventory::LotId(9)),
                    },
                    90_000,
                ),
            ],
            fee_minor: 95_000,
            contract: Some(77),
            munitions_vault: None,
            part_vault: None,
            goods: Vec::new(),
            store_goods: Vec::new(),
            store_vault: None,
            draw_act: None,
            bale_after: None,
            unit_revision: 1,
            started_ic: now - 100,
            due_ic: now + 7_100,
            status: OrderStatus::Open,
            closed_ic: None,
            note: None,
            paused: None,
            fee_terms: None,
        });
        let mut delivered = sample_contract(301, alice, shop, None)?;
        delivered.delivered_ic = Some(now - 100);
        let store = tw
            .world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?;
        store.bay_hulls.insert(hull, BayHullState::Present(record));
        store
            .works
            .insert(301, WorksState::Present(Box::new(delivered)));
        let args = json!({ "sections": ["bay", "orders"] });
        let frame = pull(&mut tw, alice, PORT_INDUSTRY_FEED, args).ok_or("answers")?;
        check_eq!(frame["orders"]["rows"][0]["phase"], json!("delivered"));
        check_eq!(name_faults(&frame), Vec::<String>::new());
        hold_sample(
            "port_industry_bay.json",
            &frame,
            &[
                "/bay/rows/0/active_order",
                "/bay/rows/0/bale",
                "/bay/rows/0/berthed",
            ],
        )?;
        Ok(())
    }

    /// **B-557**: every kind of bay job is in the bay sample or in the rules page's table of the
    /// kinds that are in none, so that a client author has met each of them.
    #[test]
    fn every_kind_of_bay_job_has_an_example_or_a_row() -> TestResult {
        // Serde names every kind there is when it refuses one that is not.
        let refused = serde_json::from_value::<BayJob>(json!({ "job": "no_such_job" }))
            .err()
            .ok_or("no such job")?
            .to_string();
        let (_, known) = refused.split_once("expected one of ").ok_or("the kinds")?;
        let kinds: Vec<&str> = known.split('`').skip(1).step_by(2).collect();
        check!(kinds.contains(&"armor") && kinds.len() > 7, "{refused}");

        let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("../..");
        let sample = root.join("web/src/lib/fixtures/port/port_industry_bay.json");
        let sample: Value = serde_json::from_str(&std::fs::read_to_string(sample)?)?;
        let page = std::fs::read_to_string(root.join("docs/interface/08-panel-feeds.md"))?;
        let rows: Vec<&str> = page
            .lines()
            .skip_while(|line| !line.starts_with("| A `job` in the bay |"))
            .take_while(|line| line.starts_with('|'))
            .filter_map(|line| line.split('|').nth(2))
            .collect();
        for kind in kinds {
            let shown = sample["bay"]["rows"][0]["active_order"]["jobs"]
                .as_array()
                .ok_or("the jobs")?
                .iter()
                .any(|job| job["job"]["kind"] == json!(kind));
            let row = rows
                .iter()
                .any(|kinds| kinds.contains(&format!("`{kind}`")));
            check!(shown || row, "{kind} is in no sample and not on the page");
        }
        Ok(())
    }

    /// **B-552**: a workshop's material is null when its record does not read, and 0 when there is
    /// no record.
    #[test]
    fn a_shop_bale_that_does_not_read_is_not_an_empty_one() -> TestResult {
        let mut tw = enabled_world();
        let port = CanonicalId::new("ceres_port")?;
        for (dark, kept, pending) in [
            (false, json!(0), json!(false)),
            (true, Value::Null, Value::Null),
        ] {
            if dark {
                let store = tw
                    .world_mut()
                    .module_state_mut::<TacsimStore>()
                    .ok_or("the store")?;
                store.shop_bales.insert(port.clone(), None);
            }
            let store = enabled_store(tw.world()).ok_or("the store")?;
            let row = build_shop_bale_json(tw.world(), store, &port);
            check_eq!(row["record_unreadable"], json!(dark));
            check_eq!(row["alloys_kg"], kept);
            check_eq!(row["fittings_kg"], kept);
            check_eq!(row["pending"], pending);
        }
        Ok(())
    }

    /// **B-489**: work in a carrier's bay takes twice as long, and away from port nobody is charged.
    #[test]
    fn a_job_in_a_carriers_bay_has_its_own_time_and_no_price() -> TestResult {
        let tw = enabled_world();
        let mut rec = BayHull::new(ObjId(777));
        let mut order: BayOrder = serde_json::from_value(json!({
            "seq": 1, "requester": 5, "right": "title", "facility": 6, "class": "workshop",
            "jobs": [{ "job": { "job": "armor", "section": "bow" },
                       "cost_minor": 2_500, "secs": 3_600, "points": 10 }],
            "fee_minor": 2_500, "contract": 9, "munitions_vault": null, "unit_revision": 1,
            "started_ic": 0, "due_ic": 3_600, "status": "open", "closed_ic": null, "note": null,
        }))?;
        let mut line = |order: &BayOrder| {
            rec.order = Some(order.clone());
            let sent = build_bay_order_json(tw.world(), &rec, 0).unwrap_or_default();
            sent["jobs"][0].clone()
        };
        let docked = line(&order);
        check_eq!(docked["duration_ic_secs"], json!(3_600));
        check_eq!(docked["cost_minor"], json!(2_500));
        order.class = FacilityClass::CarrierBay;
        order.contract = None;
        let away = line(&order);
        check_eq!(away["duration_ic_secs"], json!(7_200));
        check_eq!(away["cost_minor"], Value::Null);
        Ok(())
    }

    #[test]
    fn a_bay_record_that_does_not_read_has_no_totals() -> TestResult {
        let mut record = BayHull::new(ObjId(777));
        record.orders = 3;
        for (state, unreadable, total, repaired, settling) in [
            (None, false, json!(0), json!(0), json!(false)),
            (
                Some(BayHullState::Present(record)),
                false,
                json!(3),
                json!(0),
                json!(false),
            ),
            (
                Some(BayHullState::Unreadable),
                true,
                Value::Null,
                Value::Null,
                Value::Null,
            ),
        ] {
            let totals = bay_totals(state.as_ref());
            check_eq!(totals["record_unreadable"], json!(unreadable));
            check_eq!(totals["orders_total"], total);
            check_eq!(totals["repaired_kg"], repaired);
            check_eq!(totals["settling"], settling);
        }
        Ok(())
    }

    #[test]
    fn a_bay_job_names_its_kind_and_its_lot() -> TestResult {
        let part = BayJob::Replace {
            component: mush_tactics::unit::ComponentId::new("drive")?,
            lot: Some(mush_inventory::LotId(9)),
        };
        check_eq!(
            build_bay_job_json(&part),
            json!({ "kind": "replace", "component": "drive", "lot_id": 9 })
        );
        Ok(())
    }
}
