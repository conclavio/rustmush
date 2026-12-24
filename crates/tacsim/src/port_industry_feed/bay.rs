//! The `bay` section of `port.industry`: ships and rigs under repair.

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, Ctx, Flags, HookReadContext, ObjId, PanelSectionHandle, World};
use mush_economy::Amount;
use mush_market::MarketId;
use serde_json::{Value, json};

use super::bay_desk::{BayDesk, DESK, amount, build_components_json, build_magazines_json};
use crate::port::bay_work::command::{doll, may_inspect, right_words, stands_by};
use crate::port::bay_work::{
    self, BayHull, BayHullState, BayJob, BayQuote, FacilityClass, OrderStatus, QuotedJob, Right,
};
use crate::port::board::money;
use crate::port::coop::name_of;
use crate::port::ship::{Berth, Sails, berth_of, hull_view, is_crew_of};
use crate::port_feed_wire::{Reader, Share, capped, merged, port_of_entry, principal_json};
use crate::store::TacsimStore;

/// Maximum hulls in the bay section of one frame.
const MAX_BAY_HULLS: usize = 16;

/// The section, as `panel.changed` counts it.
#[derive(Clone)]
struct BaySection(PanelSectionHandle);

/// Register the count of the section's changes.
pub(super) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let section = reg.panel_section("port.industry/bay")?;
    reg.state(BaySection(section));
    Ok(())
}

/// **`record` was written in place of `before`**: count the change for everybody who is on and
/// reads her row. Those are her crew, whoever holds a right over her and the one she is held for;
/// and, when what `+bay` tells anybody is new, those who stand by her. When the bay has moved her out
/// of the room `left`, those who stand there had her row until now. Org's registry answers for
/// nobody but its caller, so one who works on her by a grant over this one hull is told of the order
/// that they booked, and of nothing else.
pub(crate) fn bay_changed(
    ctx: &mut Ctx<'_>,
    before: Option<&BayHullState>,
    record: &BayHull,
    left: Option<ObjId>,
) {
    let Some(BaySection(section)) = ctx.w.module_state::<BaySection>().cloned() else {
        return;
    };
    let hull = record.hull;
    let blank = BayHull::new(hull);
    let before = match before {
        Some(BayHullState::Unreadable) => None,
        Some(BayHullState::Present(before)) => Some(before),
        None => Some(&blank),
    };
    let told = left.is_some()
        || before.is_none_or(|before| told_of_record(before) != told_of_record(record));
    let worked = before.is_none_or(|before| told_of_order(before) != told_of_order(record));
    let news = |ctx: &Ctx<'_>, reader: ObjId| {
        let w = &*ctx.w;
        is_crew_of(w, reader, hull)
            || held_for(w, record, reader)
            || bay_work::right_of_other(ctx, reader, hull).is_some()
            || (worked && booked_by(record, reader))
            || (told
                && (stands_by(w, reader, hull)
                    || left.is_some_and(|room| w.contents_of(room).contains(&reader)))
                && !is_dark(w, hull)
                && ctx.can_perceive(reader, hull))
    };
    let readers: Vec<ObjId> = ctx.w.connected().collect();
    for reader in readers {
        if news(ctx, reader) {
            section.mark(ctx.w, reader);
        }
    }
}

/// What a record tells anybody whom `+bay` answers. A change of the rest is no news to them.
fn told_of_record(record: &BayHull) -> impl PartialEq + '_ {
    let BayHull {
        berth,
        order,
        owed,
        scrapped_ic,
        ..
    } = record;
    (berth, order, owed.is_some(), scrapped_ic)
}

/// What a record tells the one who booked the last order in it, of that order.
fn told_of_order(record: &BayHull) -> impl PartialEq + '_ {
    (&record.order, record.owed.is_some())
}

/// Whether `reader` answers for the one whom a vacated hull is held for.
fn held_for(w: &World, record: &BayHull, reader: ObjId) -> bool {
    let owner = record.held_for.as_ref();
    owner.is_some_and(|owner| bay_work::answers_for(w, reader, owner))
}

/// Whether `hull` is out of the sight of those in her room.
fn is_dark(w: &World, hull: ObjId) -> bool {
    w.get(hull).is_none_or(|o| o.flags.contains(Flags::DARK))
}

/// A bay job as its record has it, with the feed's name for its kind, and its lot in the form that
/// the commands take.
fn build_bay_job_json(job: &BayJob) -> Value {
    let mut fields = json!(job);
    if let Some(fields) = fields.as_object_mut() {
        if let Some(kind) = fields.remove("job") {
            fields.insert("kind".to_owned(), kind);
        }
        if let BayJob::Replace { lot: Some(lot), .. } = job {
            fields.insert("lot".to_owned(), json!(lot.to_string()));
        }
    }
    fields
}

/// One job with its price and its time in a place of `class`. Where nobody is `charged`, no line
/// has a price.
pub(super) fn build_job_line_json(
    w: &World,
    job: &QuotedJob,
    class: FacilityClass,
    charged: bool,
) -> Value {
    let line = json!({
        "job": build_bay_job_json(&job.job),
        "text": job.job.describe(),
        "needs_facility": job.job.needs().word(),
        "duration_ic_secs": BayQuote::secs(std::slice::from_ref(job), class),
        "points": job.points,
    });
    let line = merged(line, amount(w, "cost", charged.then_some(job.cost_minor)));
    merged(line, amount(w, "part", charged.then_some(job.part_minor)))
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

/// The word for where an order stands.
const fn status_word(status: OrderStatus) -> &'static str {
    match status {
        OrderStatus::Open => "open",
        OrderStatus::Done => "done",
        OrderStatus::Cancelled => "canceled",
    }
}

/// A hull's open or last order in the bays. The place is for a reader `shown_where`: it can be the
/// bay of a former holder's carrier.
fn build_bay_order_json(w: &World, rec: &BayHull, now_ic: i64, shown_where: bool) -> Option<Value> {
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
        // An order that files no fee charges for no line of it.
        .map(|job| build_job_line_json(w, job, ord.class, ord.contract.is_some()))
        .collect();
    Some(json!({
        "seq": ord.seq,
        "status": status_word(ord.status),
        "right": ord.right,
        "facility_id": shown_where.then(|| ord.facility.to_string()),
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
const TOLD_TO_ANYBODY: [&str; 18] = [
    "hull_id",
    "hull_name",
    "docked",
    "port",
    "venue",
    "port_name",
    "standing",
    "right",
    "condition",
    "needs_repair",
    "structure_damage",
    "sections",
    "components",
    "scrapped_ic",
    "berthed",
    "last_order",
    "settling",
    "record_unreadable",
];
/// The same to one whose business her work is, beside what `+bay` tells anybody and the fields of
/// [`DESK`]: where she is worked on, what her magazines hold and whom she is held for.
const TOLD_TO_A_HOLDER: [&str; 4] = ["facility", "facility_blocked_text", "magazines", "held_for"];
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

/// Null every field of `block` that is in none of the lists `told`.
fn withhold(block: &mut Value, told: &[&[&str]]) {
    for (_, value) in block
        .as_object_mut()
        .into_iter()
        .flatten()
        .filter(|(name, _)| !told.iter().any(|names| names.contains(&name.as_str())))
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
    hook: &HookReadContext<'_>,
    store: &TacsimStore,
    reader: Reader,
    room: Option<ObjId>,
    ship: Option<ObjId>,
    named: Option<ObjId>,
) -> Vec<ObjId> {
    let actor = reader.actor;
    let w = hook.world();
    if let Some(hull) = named {
        let known =
            hull_view(w, hull).is_some() || mush_tactics::module::unit_of(w, hull).is_some();
        let told = known && may_inspect(hook, actor, hull);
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
        .filter(|hull| is_staff || (!is_dark(w, *hull) && hook.can_perceive(actor, *hull)));
    ship.into_iter()
        .chain(theirs.iter().copied())
        .chain(beside)
        .collect()
}

/// The hull of one row, and how it is told of.
struct Row {
    hull: ObjId,
    /// The reader's word for the ship they act from.
    standing: Option<&'static str>,
    /// Whether the row has the parts that run the workshop's engine.
    whole: bool,
}

/// `row`'s bay block. `port_id` is the port the reader stands in.
fn build_bay_json(
    hook: &HookReadContext<'_>,
    store: &TacsimStore,
    sails: &Sails,
    Row {
        hull,
        standing,
        whole,
    }: Row,
    port_id: Option<&CanonicalId>,
) -> Value {
    let actor = sails.actor;
    let w = hook.world();
    let now_ic = w.world_ic_now().at;
    let view = hull_view(w, hull);
    let rig_mark = || {
        crate::port::owned::rig_row(w, hull)
            .map(|rig| rig.mark.clone())
            .or_else(|| crate::port::yard::rig_lease(w, hull).map(|lease| lease.mark))
    };
    let right = bay_work::right_in(hook, actor, hull);
    let crew = view.is_some() && sails.may_view_stowage(w, hull);
    // Same P2-TSW-45 authorization gate as `port.trade`: never expose bay/repair internals
    // to passengers, visitors, stowaways, or captives.
    let free = crate::field::crew::held(w, actor).is_none();
    let insider = crew || crate::commands::is_staff(w, actor);
    let full = insider || (right == Some(Right::Title) && free);
    let standing = match standing {
        None if crew => json!(sails.standing(hull).standing_word),
        None => json!(right),
        Some(word) => json!(word),
    };
    let facility = bay_work::facility_of(w, hull);
    let (docked, docked_port) = match berth_of(w, hull) {
        Berth::Docked { map, .. } => (true, Some(map.entry.clone())),
        // A rig is where the port's workshop, or her carrier there, has her.
        Berth::UnderWay | Berth::Elsewhere => {
            (false, facility.as_ref().ok().and_then(|at| at.port.clone()))
        }
    };
    let under_sale = bay_work::under_sale(w, hull);

    let bay_state = store.bay_hull(hull);
    let bay_record = present(bay_state);
    let booked = free && bay_record.is_some_and(|rec| booked_by(rec, actor));
    // Whose business her work is. One who booked her last order and has no right over her now is told
    // of that order alone.
    let holder = full
        || (free && (right.is_some() || bay_record.is_some_and(|rec| held_for(w, rec, actor))));

    let mut berthed_json = bay_record.and_then(|rec| {
        // A new title holder is not told which carrier she came off, when that one does not serve them.
        let served = insider || bay_work::berth_stands(hook, actor, rec).is_ok();
        rec.berth.as_ref().map(|b| {
            json!({
                "workshop_id": b.workshop.to_string(),
                "workshop_name": name_of(w, b.workshop),
                "carrier_id": b.carrier.filter(|_| served).map(|id| id.to_string()),
                "bay_room_id": b.bay_room.filter(|_| served).map(|id| id.to_string()),
                "at_ic": b.at_ic,
            })
        })
    });

    let mut last_order_json =
        bay_record.and_then(|rec| build_bay_order_json(w, rec, now_ic, insider || booked));

    for (block, told, whole) in [
        (&mut berthed_json, &BERTH_TOLD[..], full),
        (&mut last_order_json, &ORDER_TOLD, full || booked),
    ] {
        if let Some(block) = block.as_mut().filter(|_| !whole) {
            withhold(block, &[told]);
        }
    }

    let desk = (whole && (holder || booked)).then(|| BayDesk::new(hook, store, actor, hull));
    let doll = doll(w, hull);
    let shown = doll.as_ref().filter(|_| whole);
    let sections = shown.map(|doll| {
        let row = |section: &bay_work::command::DollSection| {
            let (points, most) = section.points;
            json!({
                "section": section.section.as_str(),
                "condition": section.condition.as_str(),
                "points": points,
                "points_max": most,
            })
        };
        doll.sections.iter().map(row).collect::<Vec<_>>()
    });
    let components =
        shown.map(|doll| build_components_json(w, hull, doll, desk.as_ref().filter(|_| holder)));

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
        "right": right.map(|right| json!({ "kind": right, "text": right_words(right) })),
        "facility": facility.as_ref().ok().map(|at| {
            json!({
                "facility_id": at.room.to_string(),
                "class": at.class.word(),
                "away": at.away(),
                "multiplier_permille": at.multiplier_permille,
            })
        }),
        "facility_blocked_text": facility.as_ref().err(),
        "condition": doll.as_ref().map(|doll| doll.state.as_str()),
        "needs_repair": bay_work::needs_repair_here(w, hull).ok(),
        "structure_damage": crate::port::ship::damage_line(w, hull),
        "sections": sections,
        "components": components,
        "magazines": whole.then(|| build_magazines_json(w, store, hull)),
        "held_for": bay_record
            .and_then(|rec| rec.held_for.as_ref())
            .map(|owner| principal_json(w, owner)),
        "under_sale": under_sale,
        "scrapped_ic": bay_record.and_then(|r| r.scrapped_ic),
        "bale": bale_json,
        "berthed": berthed_json,
        "last_order": last_order_json,
        "shop_bale": shop_bale_json,
    });
    let bale = match bay_state {
        Some(BayHullState::Unreadable) => Err(()),
        _ => Ok(bay_record.and_then(|rec| rec.bale)),
    };
    let none = DESK.map(|name| (name.to_owned(), Value::Null));
    bay = merged(bay, none.into_iter().collect());
    if let Some(desk) = desk {
        let told = if holder {
            desk.build(bale)
        } else {
            desk.build_cancel_json()
        };
        bay = merged(bay, told);
    }
    bay = merged(bay, bay_totals(bay_state));
    bay = merged(bay, port_of_entry(w, docked_port.as_ref()));
    if !full {
        // What a desk's fields say was made for this reader.
        let told: [&[&str]; 3] = [&TOLD_TO_ANYBODY, &DESK, &TOLD_TO_A_HOLDER];
        withhold(&mut bay, if holder { &told[..] } else { &told[..2] });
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
    let Some(hook) = ctx else {
        return capped(Vec::<ObjId>::new(), MAX_BAY_HULLS, |_| Value::Null);
    };
    let actor_room = w.get(actor).and_then(|o| o.location);
    // Once for the whole section (B-555).
    let sails = Sails::of(w, actor);
    let ship = sails
        .active(w, actor_room, venue)
        .filter(|ship| sails.may_view_stowage(w, ship.hull));
    let hulls = bay_hulls(
        hook,
        store,
        reader,
        actor_room,
        ship.map(|ship| ship.hull),
        named,
    );
    let first = hulls.first().copied();
    capped(hulls, MAX_BAY_HULLS, |hull| {
        let standing = ship
            .filter(|ship| ship.hull == hull)
            .map(|ship| ship.standing_word);
        let row = Row {
            hull,
            standing,
            whole: Some(hull) == first,
        };
        build_bay_json(hook, store, &sails, row, entry)
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::ObjKind;
    use mush_org::PrincipalId;
    use mush_tactics::unit::SectionId;

    use crate::port::bay_work::{Bale, BayOrder};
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
                "/bay/rows/0/last_order",
                "/bay/rows/0/bale",
                "/bay/rows/0/berthed",
            ],
        )?;
        Ok(())
    }

    /// What stands in the way of every act of the bay is said of each of them. One who waits for the
    /// pickup after an ejection works nothing, and `+bay` refuses them before it looks at her.
    #[test]
    fn who_may_work_nothing_is_offered_nothing() -> TestResult {
        use crate::field::crew::{CrewBook, CrewRecord, PICKUP};
        use crate::port_feed_wire::test_rig::{port_map_at_ceres, wired_world, yard_ship};

        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let hull = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        for waits in [false, true] {
            if waits {
                let record: CrewRecord = serde_json::from_value(json!({
                    "format": 1, "character": alice.0, "condition": "injured", "at_ic": 0,
                    "location": { "at": "port", "port": "ceres" },
                    "extraction": {
                        "port": "ceres", "requested_ic": 0, "due_ic": 100,
                        "abandoned": false, "forced": true,
                    },
                }))?;
                tw.world_mut()
                    .module_state_mut::<CrewBook>()
                    .ok_or("the crew's book")?
                    .insert_for_test(record);
            }
            let args = json!({ "sections": ["bay"], "hull_id": hull.to_string() });
            let frame = pull(&mut tw, alice, PORT_INDUSTRY_FEED, args).ok_or("answers")?;
            let row = &frame["bay"]["rows"][0];
            for line in [
                &row["order_blocked_text"],
                &row["cancel_blocked_text"],
                &row["berth_blocked_text"],
                &row["scrap"]["scrap_blocked_text"],
                &row["bale_return"]["return_blocked_text"],
            ] {
                check!(line.is_string(), "{row}");
                check_eq!(line == PICKUP, waits, "{row}");
            }
        }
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
            let shown = sample["bay"]["rows"][0]["last_order"]["jobs"]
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
            let sent = build_bay_order_json(tw.world(), &rec, 0, true).unwrap_or_default();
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
            json!({ "kind": "replace", "component": "drive", "lot": "lot#0000000000000009" })
        );
        Ok(())
    }
}
