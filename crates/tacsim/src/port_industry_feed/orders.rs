//! The `orders` section of `port.industry`: the work orders the reader follows.

use std::cell::RefCell;
use std::cmp::Reverse;
use std::collections::BTreeMap;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, HookReadContext, ObjId, PanelSectionHandle, World};
use mush_industry::{WorkOrder, WorkOrderState};
use mush_inventory::record::EndpointRef;
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::{Desks, good_label, money_opt};
use crate::port::commission::Step;
use crate::port::coop::name_of;
use crate::port::market::facility_venue;
use crate::port::owned::Held;
use crate::port::pools::{self, Purchase, Source};
use crate::port::works::{
    self, DAY_SECS, DarkContract, Desk, EscrowLots, Goods, LotLines, ORDER_DARK, Phase,
    STORAGE_GRACE_SECS, WorksContract,
};
use crate::port_feed_wire::{
    Reader, Share, capped, marked, merged, port_of_venue_word, principal_json,
};
use crate::store::TacsimStore;

/// Maximum contracts included in one frame.
const MAX_ORDERS: usize = 64;

/// The section, as `panel.changed` counts it, and where each open order stood when the works last
/// looked at it: its phase, and what it was short of.
#[derive(Clone)]
struct OrdersSection {
    section: PanelSectionHandle,
    stood: BTreeMap<u64, (&'static str, Vec<Goods>)>,
}

/// Register the count of the section's changes.
pub(super) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let section = reg.panel_section("port.industry/orders")?;
    reg.state(OrdersSection {
        section,
        stood: BTreeMap::new(),
    });
    Ok(())
}

/// **`c`, or the record of its hull, was written**: count the change for everybody who is on and reads its row.
pub(crate) fn order_changed(w: &mut World, c: &WorksContract) {
    let Some(orders) = w.module_state_mut::<OrdersSection>() else {
        return;
    };
    if c.closed.is_some() {
        orders.stood.remove(&c.id);
    }
    let section = orders.section.clone();
    let readers: Vec<ObjId> = w
        .connected()
        .filter(|reader| {
            let reader = Reader::own(*reader);
            share_in_order(w, reader, Some(c.requester), Some(&c.beneficiary)).is_some()
        })
        .collect();
    for reader in readers {
        section.mark(w, reader);
    }
}

/// **The works found `c` in `phase`**: count a change that no write of the contract tells, the work
/// begun or done, or goods that came into the escrow. Work that goes on is no change.
pub(crate) fn order_stands(w: &mut World, c: &WorksContract, phase: &Phase) {
    let short = match phase {
        Phase::Booked(short) => short.clone(),
        _ => Vec::new(),
    };
    let Some(orders) = w.module_state_mut::<OrdersSection>() else {
        return;
    };
    let stands = (phase.word(), short);
    let stood = orders.stood.insert(c.id, stands.clone());
    if stood.is_some_and(|stood| stood != stands) {
        order_changed(w, c);
    }
}

/// The work order `c` is bound to, none before its draft lands. `Err` when it does not read, which
/// is not the same: such an order may be running, or delivered.
fn bound_order_in(
    ctx: Option<&HookReadContext<'_>>,
    c: &WorksContract,
) -> Result<Option<WorkOrder>, ()> {
    match ctx {
        Some(hook) => works::bound_order(hook, c).map_err(drop),
        None if c.order.is_none() => Ok(None),
        None => Err(()),
    }
}

/// Whether `c` is over and its escrow waits to be collected, as far as its records say.
fn to_collect(c: &WorksContract, work_order: Result<Option<&WorkOrder>, ()>) -> bool {
    c.closed.is_none()
        && match work_order {
            Ok(Some(order)) => matches!(
                order.state(),
                WorkOrderState::Completed { .. }
                    | WorkOrderState::Cancelled
                    | WorkOrderState::Failed
            ),
            Ok(None) | Err(()) => c.delivered_ic.is_some(),
        }
}

/// What is known of the materials of an order.
#[derive(Clone, Copy, PartialEq, Eq)]
enum Materials {
    /// The escrow holds what was delivered: the work has not begun, or never will.
    InEscrow,
    /// The whole bill was delivered. The work takes it out of the escrow.
    AllDelivered,
    /// Nothing: the order is closed, or it cannot be told how far it is.
    Unknown,
}

fn materials_of(c: &WorksContract, work_order: Result<Option<&WorkOrder>, ()>) -> Materials {
    if c.closed.is_some() {
        return Materials::Unknown;
    }
    match work_order {
        Ok(Some(order)) => match order.state() {
            WorkOrderState::Draft | WorkOrderState::Cancelled | WorkOrderState::Failed => {
                Materials::InEscrow
            }
            _ => Materials::AllDelivered,
        },
        Ok(None) | Err(()) if c.delivered_ic.is_some() => Materials::AllDelivered,
        Ok(None) => Materials::InEscrow,
        Err(()) => Materials::Unknown,
    }
}

/// What a frame has read of lots and ports, so that no place is read twice.
#[derive(Default)]
struct FrameLots {
    /// Those in the escrows of the orders that wait to be collected.
    escrows: EscrowLots,
    /// Those where goods are delivered from: a hold, or a facility's stores.
    sources: RefCell<BTreeMap<EndpointRef, Result<LotLines, String>>>,
    /// What the reader's next purchase of a part would be. It is one part, whichever order wants it.
    parts: RefCell<BTreeMap<CanonicalId, Result<Purchase, String>>>,
    /// The port of each facility, by the three keys that name one.
    ports: RefCell<BTreeMap<ObjId, Value>>,
}

impl FrameLots {
    /// The port where `facility` stands, whether the reader is there or not. All null for none.
    fn port_of(&self, w: &World, facility: ObjId) -> Value {
        let mut ports = self.ports.borrow_mut();
        let read = || port_of_venue_word(w, facility_venue(w, facility).as_deref());
        ports.entry(facility).or_insert_with(read).clone()
    }

    /// The lots at `source`, by `read` when nobody has asked for them yet.
    fn at(
        &self,
        source: EndpointRef,
        read: impl FnOnce() -> Result<LotLines, String>,
    ) -> Result<LotLines, String> {
        let mut sources = self.sources.borrow_mut();
        sources.entry(source).or_insert_with(read).clone()
    }

    /// What `actor` would buy of the `want` of `good` that an order at the port `entry` is short of.
    fn next_buy(
        &self,
        hook: &HookReadContext<'_>,
        actor: ObjId,
        entry: &CanonicalId,
        good: &CanonicalId,
        want: u64,
    ) -> Result<Purchase, String> {
        let read = || {
            pools::next_buy(hook, actor, entry, (good, want))
                .map_err(|error| works::why_not_bought(hook.world(), good, &error))
        };
        if !crate::port_tick::is_part(good) {
            return read();
        }
        let mut parts = self.parts.borrow_mut();
        parts.entry(good.clone()).or_insert_with(read).clone()
    }
}

/// What the next purchase for a line of a bill takes, and from whom.
fn purchase_json(w: &World, purchase: &Purchase) -> Value {
    let (unit_minor, unit_text) = money_opt(w, Some(purchase.price));
    let (total_minor, total_text) = money_opt(w, purchase.price.checked_mul(purchase.quantity));
    let (offer, offer_expires_utc) = match purchase.source {
        Source::Open(_) => ("open", None),
        Source::Private(_, until) => ("private", Some(until)),
        Source::Unlisted(..) => ("unlisted", None),
    };
    json!({
        "seller_name": purchase.seller,
        "quantity": purchase.quantity,
        "unit_minor": unit_minor,
        "unit_text": unit_text,
        "total_minor": total_minor,
        "total_text": total_text,
        "offer": offer,
        "offer_expires_utc": offer_expires_utc,
    })
}

/// **The hull that the yard hands over for `c`**, none before her commission. Her object is told
/// only while she is titled to the one she was built for: not before the yard has made her, and
/// not after she was sold.
fn commission_json(w: &World, store: &TacsimStore, c: &WorksContract) -> Value {
    let record = match store.yard.commissions.get(&c.id) {
        None => return Value::Null,
        Some(Held::Unreadable) => return json!({ "record_unreadable": true }),
        Some(Held::Present(record)) => record,
    };
    let hull = record.object().filter(|hull| {
        w.module_state::<mush_economy::EconomyStore>()
            .and_then(|economy| economy.snapshot().asset(*hull))
            .is_some_and(|title| title.title_owner == record.beneficiary)
    });
    json!({
        "record_unreadable": false,
        "mark": record.mark,
        "is_ship": record.ship,
        "is_done": record.step == Step::Done,
        "hull_id": hull.map(|hull| hull.to_string()),
        "hull_name": hull.map(|hull| name_of(w, hull)),
    })
}

/// **What `check` says of an act on `c`**, which every act on an order is asked for at its own desk.
/// Nothing is offered on an order whose records do not read, whatever else is known of it.
fn at_its_desk<T>(
    ctx: Option<&HookReadContext<'_>>,
    record_unreadable: bool,
    desk: &Result<Desk, String>,
    c: &WorksContract,
    check: impl FnOnce(&HookReadContext<'_>, &Desk) -> Result<T, String>,
) -> Result<T, String> {
    let hook = ctx.filter(|_| !record_unreadable).ok_or(ORDER_DARK)?;
    let desk = desk.as_ref().map_err(Clone::clone)?;
    if !works::served_at(desk, c) {
        return Err(works::NO_ORDER.to_owned());
    }
    check(hook, desk)
}

/// One order's row.
fn build_order_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    desks: &Desks,
    lots: &FrameLots,
    c: &WorksContract,
) -> Value {
    let bound = bound_order_in(ctx, c);
    let work_order = bound.as_ref().map(Option::as_ref).or(Err(()));

    let materials = materials_of(c, work_order);
    let delivered: Vec<Option<u64>> = c
        .bill
        .iter()
        .map(|line| match materials {
            Materials::InEscrow => {
                ctx.and_then(|hook| works::escrow_units(hook, c, &line.good).ok())
            }
            Materials::AllDelivered => Some(line.units),
            Materials::Unknown => None,
        })
        .collect();
    // What the bill still lacks, none when one of its lines does not read.
    let short: Option<Vec<Goods>> = c
        .bill
        .iter()
        .zip(&delivered)
        .map(|(line, held)| {
            Some(Goods {
                good: line.good.clone(),
                units: line.units.saturating_sub((*held)?),
            })
        })
        .filter(|line| line.as_ref().is_none_or(|line| line.units > 0))
        .collect();
    let covered = short.is_some();
    let phase = Phase::of(c, work_order, || short.ok_or(())).ok();
    let progress = phase
        .as_ref()
        .and_then(|phase| phase.progress(c, work_order));
    // `+works/collect` takes the escrow's lots too, and refuses while they do not read.
    let output = lots.escrows.get(&c.escrow());
    let record_unreadable = work_order.is_err()
        || (materials == Materials::InEscrow && !covered)
        || (to_collect(c, work_order) && output.is_none());

    // Storage runs while the goods lie there, and the house's own pays none (B-526).
    let grace_ends_ic = c
        .delivered_ic
        .filter(|_| c.closed.is_none() && !c.house)
        .map(|delivered| delivered.saturating_add(STORAGE_GRACE_SECS));
    // The fee counts until the work is submitted, and is settled then (B-525).
    let waits = work_order.is_ok_and(|order| works::awaits_submit(c, order));
    let facility = works::facility_record(w, c.facility).filter(|_| waits);
    let fee_risen = facility
        .as_ref()
        .map(|facility| works::fee_risen(facility, c));
    let live_fee = facility.and_then(|facility| facility.fee_minor(c.work_units));
    let (live_fee_minor, live_fee_text) = money_opt(w, live_fee);
    let desk = desks.of(c.front);
    let at_current_port = desk
        .as_ref()
        .is_ok_and(|(_, facility)| facility.object() == c.facility);
    let settling = c.owed.is_some()
        || ctx
            .zip(output)
            .is_some_and(|(hook, lots)| works::output_settling(hook, lots));
    // Each act's own check says whether it would be taken, and why not.
    let nothing = Vec::new();
    let deliver = at_its_desk(ctx, record_unreadable, desk, c, |hook, desk| {
        works::check_deliver(hook, actor, desk, c, |from| {
            lots.at(from, || works::all_lots(hook, from))
        })
    });
    let collect = at_its_desk(ctx, record_unreadable, desk, c, |hook, desk| {
        works::check_collect(hook, actor, desk, c, output.unwrap_or(&nothing))
    });
    let cancel = at_its_desk(ctx, record_unreadable, desk, c, |hook, _| {
        works::cancelable(hook, actor, c)
    });
    let buy = |only: Option<&CanonicalId>| {
        at_its_desk(ctx, record_unreadable, desk, c, |hook, (entry, _)| {
            works::check_buy(hook, actor, c, only, |good, want| {
                lots.next_buy(hook, actor, entry, good, want)
            })
        })
    };
    let forfeit = cancel
        .as_ref()
        .ok()
        .map(|order| works::cancel_forfeit(w, order));
    let (cancel_forfeit_minor, cancel_forfeit_text) = money_opt(w, forfeit);
    let bill: Vec<Value> = c
        .bill
        .iter()
        .zip(&delivered)
        .map(|(line, held)| {
            let brings = deliver.as_ref().ok().map(|moved| {
                let of_it = moved.iter().find(|(good, _)| *good == line.good);
                of_it.map_or(0, |(_, units)| *units)
            });
            let next = buy(Some(&line.good));
            json!({
                "good": line.good.as_str(),
                "good_label": good_label(store, &line.good),
                "required": line.units,
                "delivered": held,
                "shortfall": held.map(|held| line.units.saturating_sub(held)),
                "deliverable_units": brings,
                "next_purchase": next.as_ref().ok().map(|purchase| purchase_json(w, purchase)),
                "can_buy": next.is_ok(),
                "buy_blocked_text": next.err(),
            })
        })
        .collect();
    let buy = buy(None);
    // The commands do not tell an officer which colleague booked an order. Staff are told.
    let is_requester = c.requester == actor;
    let requester = (is_requester || crate::commands::is_staff(w, actor))
        .then(|| principal_json(w, &PrincipalId::Object(c.requester)));

    let (booking_minor, booking_text) = money_opt(w, Some(c.booking_minor));
    let (pinned_fee_minor, pinned_fee_text) = money_opt(w, c.fee_minor);

    let record = json!({
        "id": c.id,
        "front": c.front.word(),
        "facility_id": c.facility.to_string(),
        "facility_name": name_of(w, c.facility),
        "at_current_port": at_current_port,
        "is_requester": is_requester,
        "requester": requester,
        "beneficiary": principal_json(w, &c.beneficiary),
        "is_house": c.house,
        "recipe": c.recipe.as_str(),
        "pack": c.pack.as_str(),
        "version": c.version,
        "quantity": c.quantity,
        "work_units": c.work_units,
        "ic_days": works::days_of(c.work_units),
        "booked_ic": c.booked_ic,
        "booking_minor": booking_minor,
        "booking_text": booking_text,
        "pinned_fee_minor": pinned_fee_minor,
        "pinned_fee_text": pinned_fee_text,
        "live_fee_minor": live_fee_minor,
        "live_fee_text": live_fee_text,
        "fee_risen": fee_risen,
        "stale": c.stale,
        "closed": phase.as_ref().filter(|_| c.closed.is_some()).map(Phase::word),
        "record_unreadable": record_unreadable,
        "phase": phase.as_ref().map(Phase::word),
        "phase_text": phase.as_ref().map(|phase| phase.text(w)),
        "progress_units": progress.map(|(done, _)| done),
        "total_units": progress.map(|(_, total)| total),
        "delivered_ic": c.delivered_ic,
        "storage_charged_ic_days": c.storage_days,
        "storage_grace_remaining_ic_secs": grace_ends_ic.map(|ends| ends.saturating_sub(w.world_ic_now().at).max(0)),
        // Storage is charged by the whole day, so the first charge falls a day after the grace.
        "first_storage_charge_ic": grace_ends_ic.map(|ends| ends.saturating_add(DAY_SECS)),
        "settling": settling,
        "commission": commission_json(w, store, c),
        "bill": bill,
    });
    let acts = json!({
        "can_deliver": deliver.is_ok(),
        "deliver_blocked_text": deliver.err(),
        "can_buy": buy.is_ok(),
        "buy_blocked_text": buy.err(),
        "can_collect": collect.is_ok(),
        "collect_blocked_text": collect.err(),
        "can_cancel": cancel.is_ok(),
        "cancel_blocked_text": cancel.err(),
        "cancel_forfeit_minor": cancel_forfeit_minor,
        "cancel_forfeit_text": cancel_forfeit_text,
    });
    merged(merged(record, lots.port_of(w, c.facility)), acts)
}

/// Whose an order is to the reader: the one who booked it, and one who acts for the organization
/// it is for.
pub(super) fn share_in_order(
    w: &World,
    reader: Reader,
    requester: Option<ObjId>,
    beneficiary: Option<&PrincipalId>,
) -> Option<Share> {
    if requester == Some(reader.actor) {
        return Some(Share::Own);
    }
    let organization = beneficiary.filter(|who| matches!(who, PrincipalId::Organization(_)))?;
    reader.share(w, organization)
}

/// The orders that are the reader's to follow: open before closed, by [`Share`], the newest first.
fn orders_in_view<'a>(
    w: &World,
    reader: Reader,
    store: &'a TacsimStore,
    include_closed: bool,
) -> Vec<&'a WorksContract> {
    let orders: Vec<&WorksContract> = match reader.parties(w) {
        Some(parties) => parties
            .iter()
            .flat_map(|party| store.works.of(party, include_closed))
            .collect(),
        None if include_closed => store.works.all().collect(),
        None => store.works.open().collect(),
    };
    let mut seen: Vec<(Share, &WorksContract)> = orders
        .into_iter()
        .filter_map(|c| {
            let share = share_in_order(w, reader, Some(c.requester), Some(&c.beneficiary))?;
            Some((share, c))
        })
        .collect();
    seen.sort_by_key(|(share, c)| (c.closed.is_some(), *share, Reverse((c.booked_ic, c.id))));
    // One that the reader booked for an organization of theirs came from both.
    seen.dedup_by_key(|(_, c)| c.id);
    seen.into_iter().map(|(_, c)| c).collect()
}

/// The `orders` section. `dark` are the reader's orders whose own contract does not read.
pub(super) fn build_orders_section(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    reader: Reader,
    desks: &Desks,
    dark: &[&DarkContract],
    include_closed: bool,
) -> Value {
    let open_dark = dark.iter().any(|body| !body.closed);
    let seen = orders_in_view(w, reader, store, include_closed);
    // Read together for every order that waits to be collected.
    let waiting = seen.iter().take(MAX_ORDERS).filter(|c| {
        let bound = bound_order_in(ctx, c);
        to_collect(c, bound.as_ref().map(Option::as_ref).or(Err(())))
    });
    let lots = FrameLots {
        escrows: ctx.map_or_else(EscrowLots::new, |hook| {
            works::lots_of(hook, waiting.map(|c| c.escrow()))
        }),
        ..FrameLots::default()
    };
    let list = capped(seen, MAX_ORDERS, |c| {
        build_order_json(ctx, w, store, reader.actor, desks, &lots, c)
    });
    marked(list, open_dark || (include_closed && !dark.is_empty()))
}

#[cfg(test)]
pub(super) mod tests {
    use super::*;
    use mush_core::{CanonicalId, QueryHandler};
    use mush_proto::OutputEvent;

    use crate::port::works::{Close, Front, Goods, WorksState};
    use crate::port_feed_wire::test_rig::{pull, rows, wired_world};
    use crate::port_industry_feed::tests::{TestResult, enabled_world};
    use crate::port_industry_feed::{PORT_INDUSTRY_FEED, PortIndustryQuery};

    pub(crate) fn sample_contract(
        id: u64,
        requester: ObjId,
        facility: ObjId,
        closed: Option<Close>,
    ) -> Result<WorksContract, Box<dyn std::error::Error>> {
        Ok(WorksContract {
            id,
            front: Front::Works,
            facility,
            escrow_crate: ObjId(500),
            requester,
            payer: PrincipalId::Object(requester),
            beneficiary: PrincipalId::Object(requester),
            account: 7,
            house: false,
            pack: CanonicalId::new("tacsim.recipes")?,
            version: 1,
            recipe: CanonicalId::new("industrial_parts")?,
            quantity: 2,
            bill: vec![Goods {
                good: CanonicalId::new("metals")?,
                units: 6,
            }],
            work_units: 48,
            booked_ic: 10_000,
            booking_minor: 5_000,
            order: Some(99),
            unbound: 0,
            delivered_ic: None,
            storage_days: 0,
            acts: 0,
            owed: None,
            closed,
            stale: false,
            fee_minor: Some(12_000),
        })
    }

    #[test]
    fn isolates_works_contracts_by_actor_and_filters_closed_contracts() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let room = tw
            .world()
            .get(alice)
            .and_then(|o| o.location)
            .unwrap_or(ObjId(0));

        let alice_open = sample_contract(101, alice, room, None)?;
        let alice_closed = sample_contract(102, alice, room, Some(Close::Collected))?;
        let bob_open = sample_contract(201, bob, room, None)?;

        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store
                .works
                .insert(101, WorksState::Present(Box::new(alice_open)));
            store
                .works
                .insert(102, WorksState::Present(Box::new(alice_closed)));
            store
                .works
                .insert(201, WorksState::Present(Box::new(bob_open)));
        }

        let w = &tw.engine().world;
        let handler = PortIndustryQuery;

        let Ok(OutputEvent::Panel {
            data: alice_default,
            ..
        }) = handler.query(w, alice, &json!({ "sections": ["orders"] }))
        else {
            return crate::test_checks::failed("expected alice default panel");
        };
        check_eq!(alice_default["enabled"], json!(true));
        check_eq!(alice_default["open_contract_count"], json!(1));
        let Some(orders) = alice_default["orders"]["rows"].as_array() else {
            return crate::test_checks::failed("missing orders array");
        };
        check_eq!(orders.len(), 1);
        check_eq!(orders.first().map(|v| &v["id"]), Some(&json!(101)));
        check_eq!(
            orders.first().map(|v| &v["recipe"]),
            Some(&json!("industrial_parts"))
        );
        check_eq!(orders.first().map(|v| &v["quantity"]), Some(&json!(2)));
        check_eq!(orders.first().map(|v| &v["ic_days"]), Some(&json!(2)));
        check_eq!(
            orders.first().map(|v| &v["bill"][0]["good"]),
            Some(&json!("metals"))
        );
        check_eq!(
            orders.first().map(|v| &v["bill"][0]["required"]),
            Some(&json!(6))
        );

        let closed_too = json!({ "sections": ["orders"], "include_closed": true });
        let Ok(OutputEvent::Panel {
            data: alice_all, ..
        }) = handler.query(w, alice, &closed_too)
        else {
            return crate::test_checks::failed("expected alice include_closed panel");
        };
        let Some(all_orders) = alice_all["orders"]["rows"].as_array() else {
            return crate::test_checks::failed("missing all_orders array");
        };
        check_eq!(all_orders.len(), 2);
        check_eq!(all_orders.first().map(|v| &v["id"]), Some(&json!(101)));
        check_eq!(all_orders.get(1).map(|v| &v["id"]), Some(&json!(102)));
        check_eq!(
            all_orders.get(1).map(|v| &v["closed"]),
            Some(&json!("collected"))
        );

        let Ok(OutputEvent::Panel { data: bob_data, .. }) = handler.query(w, bob, &closed_too)
        else {
            return crate::test_checks::failed("expected bob panel");
        };
        let Some(bob_orders) = bob_data["orders"]["rows"].as_array() else {
            return crate::test_checks::failed("missing bob_orders array");
        };
        check_eq!(bob_orders.len(), 1);
        check_eq!(bob_orders.first().map(|v| &v["id"]), Some(&json!(201)));
        Ok(())
    }

    /// **B-553**: past the cap the oldest open order goes, never a new one, an open one before a
    /// closed one, or the reader's own before an organization's. The frame says how many there are.
    #[test]
    fn a_cut_order_list_keeps_the_readers_newest_open_orders() -> TestResult {
        let mut tw = enabled_world();
        let (staff, bob) = (ObjId(1), tw.spawn_player("Bob"));
        let mut book = |id: u64, requester, closed| -> TestResult {
            let mut order = sample_contract(id, requester, ObjId(0), closed)?;
            order.booked_ic = i64::try_from(id)?;
            // Staff act for every organization, so they may ask for an order of one.
            order.beneficiary = PrincipalId::Organization(mush_org::OrgId(7));
            let store = tw
                .world_mut()
                .module_state_mut::<TacsimStore>()
                .ok_or("the store")?;
            store.works.insert(id, WorksState::Present(Box::new(order)));
            Ok(())
        };
        for id in 1..=60 {
            book(id, staff, None)?;
        }
        for id in 61..=70 {
            book(id, bob, None)?;
        }
        book(71, staff, Some(Close::Collected))?;
        let all = json!({ "include_closed": true });
        let every = json!({ "include_closed": true, "include_every_organization": true });
        let frame = pull(&mut tw, staff, PORT_INDUSTRY_FEED, every).ok_or("the feed answers")?;
        let list = &frame["orders"];
        let ids: Vec<u64> = rows(list)?
            .iter()
            .filter_map(|r| r["id"].as_u64())
            .collect();
        let want: Vec<u64> = (1..=60).rev().chain((67..=70).rev()).collect();
        check_eq!(ids, want);
        check_eq!(list["total"], json!(71));
        check_eq!(list["truncated"], json!(true));
        // The count is what the limit is of, however many more they are shown (B-487).
        check_eq!(frame["open_contract_count"], json!(60));

        // Staff who do not ask read their own business (B-501).
        let frame =
            pull(&mut tw, staff, PORT_INDUSTRY_FEED, all.clone()).ok_or("the feed answers")?;
        check_eq!(frame["orders"]["total"], json!(61));
        check_eq!(frame["open_contract_count"], json!(60));

        // Somebody else's orders are in no count.
        let frame = pull(&mut tw, bob, PORT_INDUSTRY_FEED, all).ok_or("the feed answers")?;
        check_eq!(frame["orders"]["total"], json!(10));
        check_eq!(frame["orders"]["truncated"], json!(false));
        Ok(())
    }

    /// An officer finds what anybody booked for their organization, and what they booked for it
    /// themselves is there once.
    #[test]
    fn an_order_for_ones_organization_is_there_once() -> TestResult {
        let mut tw = wired_world();
        let [officer, clerk] = ["Officer", "Clerk"].map(|name| tw.spawn_player(name));
        drop(tw.run(ObjId(1), "@org/create Guild"));
        let grant = format!("@org/grant #{}=Guild economy.account.post", officer.0);
        drop(tw.run(ObjId(1), &grant));
        let guild = tw
            .world()
            .module_state::<mush_org::OrgStore>()
            .and_then(|orgs| orgs.state().orgs().find(|org| org.name == "Guild"))
            .map(|org| PrincipalId::Organization(org.id))
            .ok_or("the guild")?;
        for (id, requester) in [(1, officer), (2, clerk)] {
            let mut order = sample_contract(id, requester, ObjId(0), None)?;
            order.beneficiary = guild.clone();
            tw.world_mut()
                .module_state_mut::<TacsimStore>()
                .ok_or("the store")?
                .works
                .insert(id, WorksState::Present(Box::new(order)));
        }
        for (who, told) in [(officer, &[1, 2][..]), (clerk, &[2])] {
            let args = json!({ "sections": ["orders"] });
            let frame = pull(&mut tw, who, PORT_INDUSTRY_FEED, args).ok_or("answers")?;
            let ids: Vec<u64> = rows(&frame["orders"])?
                .iter()
                .filter_map(|row| row["id"].as_u64())
                .collect();
            check_eq!((who, &ids[..]), (who, told));
        }
        Ok(())
    }

    /// **B-552**: an order whose own contract does not read has no row, so the list says that it is
    /// not whole, and nobody counts the open ones. Only those who are shown the order are told, and
    /// one that says it closed only when they ask for closed ones.
    #[test]
    fn an_order_whose_contract_does_not_read_is_told_to_those_who_see_it() -> TestResult {
        use crate::port::works::DarkContract;

        let mut tw = enabled_world();
        let (staff, alice) = (ObjId(1), tw.spawn_player("Alice"));
        let bob = tw.spawn_player("Bob");
        let mut open = sample_contract(1, alice, ObjId(0), None)?;
        // Staff act for every organization, so they may ask for an order of one.
        open.beneficiary = PrincipalId::Organization(mush_org::OrgId(7));
        let closed = sample_contract(2, bob, ObjId(0), Some(Close::Seized))?;
        let mut torn = Vec::new();
        for contract in [open, closed] {
            let mut body = serde_json::to_value(&contract)?;
            body["quantity"] = json!("many");
            torn.push((contract.id, DarkContract::of(&body)));
        }
        // One that names nobody is nobody's to be told of.
        torn.push((3, DarkContract::of(&json!({ "requester": "somebody" }))));
        let readable = sample_contract(4, bob, ObjId(0), None)?;
        let store = tw
            .world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?;
        for (id, dark) in torn {
            store.works.insert(id, WorksState::Unreadable(dark));
        }
        store
            .works
            .insert(4, WorksState::Present(Box::new(readable)));
        for (reader, ask, unreadable, rows, open) in [
            (alice, None, true, 0, Value::Null),
            (staff, None, false, 0, json!(0)),
            // It is Alice's, so it counts against no limit of theirs.
            (staff, Some("include_every_organization"), true, 0, json!(0)),
            (bob, None, false, 1, json!(1)),
            (bob, Some("include_closed"), true, 1, json!(1)),
        ] {
            let args: Value = ask
                .map(|name| (name.to_owned(), json!(true)))
                .into_iter()
                .collect();
            let frame = pull(&mut tw, reader, PORT_INDUSTRY_FEED, args).ok_or("answers")?;
            let list = &frame["orders"];
            check_eq!(list["record_unreadable"], json!(unreadable));
            check_eq!(list["total"].is_null(), unreadable);
            check_eq!(self::rows(list)?.len(), rows);
            check_eq!(frame["open_contract_count"], open);
        }
        Ok(())
    }

    /// **B-552**: what is known of an order when its work order, or its escrow, does not read. The
    /// contract's own word still stands: that it is closed, or that it was delivered.
    #[test]
    fn an_order_is_given_no_phase_its_records_do_not_show() -> TestResult {
        let open = sample_contract(1, ObjId(7), ObjId(8), None)?;
        let mut delivered = open.clone();
        delivered.delivered_ic = Some(5);
        let closed = sample_contract(1, ObjId(7), ObjId(8), Some(Close::Collected))?;
        let phase = |c: &WorksContract, order| Phase::of(c, order, || Ok(Vec::new()));
        let word = |c: &WorksContract, order| phase(c, order).map(|phase| phase.word());
        check_eq!(word(&open, Err(())), Err(()));
        check_eq!(word(&open, Ok(None)), Ok("booked"));
        check_eq!(word(&delivered, Err(())), Ok("delivered"));
        check_eq!(word(&closed, Err(())), Ok("collected"));
        Ok(())
    }

    /// **B-526**: only an order that was finished has all its work done. One that was canceled or
    /// failed has done what its work order says, and with that lost nobody knows how much.
    #[test]
    fn only_a_finished_order_has_all_its_work_done() -> TestResult {
        for (how, lost, never_ran) in [
            (Close::Collected, Some((48, 48)), Some((48, 48))),
            (Close::Seized, Some((48, 48)), Some((48, 48))),
            (Close::Cancelled, None, Some((0, 48))),
            (Close::Failed, None, Some((0, 48))),
        ] {
            let c = sample_contract(1, ObjId(7), ObjId(8), Some(how))?;
            let phase = Phase::of(&c, Err(()), || Err(())).map_err(|()| "a phase")?;
            check_eq!(phase.progress(&c, Err(())), lost);
            check_eq!(phase.progress(&c, Ok(None)), never_ran);
        }
        Ok(())
    }

    /// **B-526**: storage counts down only for what lies there and pays it: not once the order is
    /// closed, and not for the house's own.
    #[test]
    fn storage_is_told_only_of_an_open_order_of_a_customer() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        for (id, house, closed) in [
            (1, false, None),
            (2, true, None),
            (3, false, Some(Close::Collected)),
        ] {
            let mut order = sample_contract(id, alice, ObjId(0), closed)?;
            (order.house, order.delivered_ic) = (house, Some(1_000));
            let store = tw.world_mut().module_state_mut::<TacsimStore>();
            let works = &mut store.ok_or("the store")?.works;
            works.insert(id, WorksState::Present(Box::new(order)));
        }
        let args = json!({ "include_closed": true });
        let frame = pull(&mut tw, alice, PORT_INDUSTRY_FEED, args).ok_or("the feed answers")?;
        let list = rows(&frame["orders"])?;
        check_eq!(list.len(), 3);
        for row in list {
            let pays = row["id"] == json!(1);
            check_eq!(row["storage_grace_remaining_ic_secs"].is_i64(), pays);
            check_eq!(row["first_storage_charge_ic"].is_i64(), pays);
        }
        Ok(())
    }

    /// **B-490**: the materials are counted in the escrow only while they are there. The work takes
    /// them out, so an order that runs or is done was given its whole bill; and of one that is
    /// closed, or whose work order does not read, nobody can say.
    #[test]
    fn a_bill_is_not_short_once_the_work_has_its_materials() -> TestResult {
        let mut c = sample_contract(1, ObjId(7), ObjId(8), None)?;
        check!(materials_of(&c, Ok(None)) == Materials::InEscrow);
        check!(materials_of(&c, Err(())) == Materials::Unknown);
        c.delivered_ic = Some(5);
        check!(materials_of(&c, Ok(None)) == Materials::AllDelivered);
        check!(materials_of(&c, Err(())) == Materials::AllDelivered);
        c.closed = Some(Close::Collected);
        check!(materials_of(&c, Ok(None)) == Materials::Unknown);
        Ok(())
    }

    /// **A frame's cost** (B-485): each order that is short of parts asks what the same hold carries,
    /// and one reading, good or bad, answers them all.
    #[test]
    fn the_lots_of_a_hold_are_read_once_for_every_order() {
        let lots = FrameLots::default();
        let read = std::cell::Cell::new(0);
        for (vault, found) in [(1, Ok(Vec::new())), (2, Err("dark".to_owned()))] {
            for _ in 0..3 {
                let told = lots.at(EndpointRef(mush_economy::VaultId(vault)), || {
                    read.set(read.get() + 1);
                    found.clone()
                });
                assert_eq!(told, found);
            }
        }
        assert_eq!(read.get(), 2);
    }
}
