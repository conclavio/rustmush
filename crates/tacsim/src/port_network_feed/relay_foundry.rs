//! The `relay_foundry` section of `port.network`: the lunar foundry, the reader's own pairs, and the installed
//! halves that they can see. `panel.changed` counts it.
//!
//! **How many private pairs there are is a secret, and whose a half is, and where the other half of a pair stands.**
//! So the counts go to an official of the foundry who stands there, as with `+relaypair`. A pair is listed only to
//! whoever has it to collect or holds the title of a half of it, and only with the halves that are theirs.

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{
    Ctx, HookReadContext, ObjId, PanelSectionHandle, World, WorldEvent, WorldEventKind,
};
use mush_economy::{AssetLifecycle, EconomyStore};
use mush_industry::WorkOrderId;
use mush_org::PrincipalId;
use serde_json::{Value, json};

use crate::port::coop::name_of;
use crate::port::families::PortHandles;
use crate::port::ship::hull_of_room;
use crate::port_feed_wire::{NO_CAP, Reader, capped, marked, principal_json};
use crate::relay_foundry::{
    self as foundry, Counts, Fabrications, Foundry, Machines, Receipt, authorized, book, current,
    working,
};

#[derive(Clone)]
struct Counted(PanelSectionHandle);

pub(super) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let section = reg.panel_section("port.network/relay_foundry")?;
    reg.state(Counted(section));
    reg.subscribe(WorldEventKind::ActionStateChanged, Arc::new(book_changed));
    Ok(())
}

/// The part of one pair that is somebody's own.
#[derive(PartialEq, Eq)]
struct OwnPair {
    order: u64,
    /// The pair is made, and waits for them at the foundry.
    to_collect: bool,
    /// Each half with the mount that it is installed at.
    halves: Vec<(ObjId, Option<ObjId>)>,
}

/// Whose business `who`'s is. Staff may act for everybody, and that does not make it theirs.
fn is_own(w: &World, reader: ObjId, who: &PrincipalId) -> bool {
    Reader::own(reader).share(w, who).is_some()
}

/// The halves of `machines` that `reader` holds the title of, while they last.
pub(super) fn own_halves(
    w: &World,
    reader: ObjId,
    machines: &Machines,
) -> Vec<(ObjId, Option<ObjId>)> {
    let economy = w.module_state::<EconomyStore>();
    let halves = machines.halves.into_iter().zip(machines.installed);
    halves
        .zip(machines.titled)
        .filter(|((half, _), titled)| {
            let title = economy.and_then(|economy| economy.snapshot().asset(*half));
            *titled
                && title.is_some_and(|asset| {
                    asset.lifecycle == AssetLifecycle::Active
                        && is_own(w, reader, &asset.title_owner)
                })
        })
        .map(|(half, _)| half)
        .collect()
}

fn own_pair(
    w: &World,
    reader: ObjId,
    receipt: &Receipt,
    machines: Option<&Machines>,
) -> Option<OwnPair> {
    let to_collect =
        machines.is_none_or(|m| m.titled != [true; 2]) && is_own(w, reader, &receipt.owner);
    let halves = machines.map_or_else(Vec::new, |m| own_halves(w, reader, m));
    (to_collect || !halves.is_empty()).then_some(OwnPair {
        order: receipt.order,
        to_collect,
        halves,
    })
}

/// Tell each player who is on and whose own pair reads differently, now that the foundry's record was written in the
/// place of `before`. A discovery changes no row, so the owner does not learn that somebody inspected their half.
pub(crate) fn machines_changed(ctx: &mut Ctx<'_>, before: Option<&Foundry>) {
    let Some(f) = current(ctx.w) else {
        return;
    };
    let Ok(Some(book)) = book(ctx, f) else {
        return;
    };
    let w = &*ctx.w;
    let differs = |who: &ObjId| {
        f.machines.iter().any(|(order, now)| {
            let was = before.and_then(|f| f.machines.get(order));
            book.receipts.get(order).is_some_and(|receipt| {
                own_pair(w, *who, receipt, was) != own_pair(w, *who, receipt, Some(now))
            })
        })
    };
    let readers: Vec<ObjId> = w.connected().filter(differs).collect();
    mark(ctx.w, &readers);
}

/// The foundry's book was written: its officials read other counts, and the owner of a pair that was just claimed
/// can collect it.
fn book_changed(ctx: &mut Ctx<'_>, event: &WorldEvent) {
    let WorldEvent::ActionStateChanged { owner, family, .. } = event else {
        return;
    };
    let Some(handles) = ctx.w.module_state::<PortHandles>() else {
        return;
    };
    let books = &handles.families.relay_fabrications;
    if owner != books.owner() || family != books.descriptor().id() {
        return;
    }
    let Some(f) = current(ctx.w).cloned() else {
        return;
    };
    let Ok(Some(book)) = book(ctx, &f) else {
        return;
    };
    let claimed = foundry::landed_claims(ctx.w, &book);
    let w = &*ctx.w;
    let reads = |who: &ObjId| {
        authorized(w, *who, &f)
            || claimed.iter().any(|order| {
                let receipt = book.receipts.get(order);
                receipt.is_some_and(|receipt| is_own(w, *who, &receipt.owner))
            })
    };
    let readers: Vec<ObjId> = w.connected().filter(reads).collect();
    mark(ctx.w, &readers);
}

fn mark(w: &mut World, readers: &[ObjId]) {
    if let Some(Counted(section)) = w.module_state::<Counted>().cloned() {
        for reader in readers {
            section.mark(w, *reader);
        }
    }
}

/// One of the reader's halves. Where it stands goes to them because it is theirs.
fn half_json(w: &World, actor: ObjId, half: ObjId, mount: Option<ObjId>) -> Value {
    let place = w.get(mount.unwrap_or(half)).and_then(|o| o.location);
    let aboard = place.and_then(|room| hull_of_room(w, room));
    let name = match &aboard {
        Some((ship, _)) => Some(name_of(w, ship.hull())),
        None => place.map(|room| name_of(w, room)),
    };
    let moves = |load| {
        let open = working(w).and_then(|_| foundry::may_move(w, actor, half, load));
        open.err()
    };
    let (load_blocked, unload_blocked) = (moves(true), moves(false));
    json!({
        "id": half.to_string(),
        "place_name": name,
        "is_aboard": aboard.is_some(),
        "is_installed": mount.is_some(),
        "can_load": load_blocked.is_none(),
        "load_blocked_text": load_blocked,
        "can_unload": unload_blocked.is_none(),
        "unload_blocked_text": unload_blocked,
    })
}

fn pair_json(ctx: &HookReadContext<'_>, actor: ObjId, pair: &OwnPair) -> Value {
    let w = ctx.world();
    let collect_blocked = pair.to_collect.then(|| {
        let open = working(w).and_then(|f| foundry::may_collect(ctx, actor, f, pair.order));
        open.err()
    });
    let halves = pair.halves.iter();
    json!({
        "work_order": WorkOrderId(pair.order).to_string(),
        "state": if pair.to_collect { "to_collect" } else { "collected" },
        "can_collect": collect_blocked.as_ref().map(Option::is_none),
        "collect_blocked_text": collect_blocked.flatten(),
        "halves": halves.map(|(half, mount)| half_json(w, actor, *half, *mount)).collect::<Vec<_>>(),
    })
}

/// The foundry's counts, for an official who stands there.
fn blanks_json(w: &World, f: &Foundry, book: Option<&Fabrications>) -> Value {
    let Counts {
        stocked,
        received,
        issued,
        fabricated,
        limit,
    } = foundry::counts(w, f, book);
    json!({
        "stock_issued": stocked,
        "received": received,
        "issued": issued,
        "limit": limit,
        "fabricated": fabricated,
        "record_unreadable": false,
    })
}

/// A half that stands installed in the reader's room. That its pair may not be complete is for the command to say, to
/// somebody who tries.
fn mount_json(w: &World, half: ObjId) -> Value {
    let blocked = working(w).err();
    json!({
        "half_id": half.to_string(),
        "name": name_of(w, half),
        "can_discover": blocked.is_none(),
        "discover_blocked_text": blocked,
    })
}

pub(super) fn build_relay_foundry_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
) -> Value {
    let f = current(w);
    // Without the book nobody can tell whose a pair is, so every reader is told the same.
    let book = match (f, ctx) {
        (None, _) => Ok(None),
        (Some(f), Some(ctx)) => book(ctx, f).map_err(|error| {
            tracing::warn!(%error, "tacsim: the book of the relay foundry cannot be read");
        }),
        (Some(_), None) => Err(()),
    };
    let unreadable = book.is_err();
    let book = book.as_ref().ok().and_then(Option::as_ref);
    let receipts = book.map(|book| book.receipts.values());
    let mut pairs: Vec<OwnPair> = receipts
        .into_iter()
        .flatten()
        .filter_map(|receipt| {
            let machines = f.and_then(|f| f.machines.get(&receipt.order));
            own_pair(w, actor, receipt, machines)
        })
        .collect();
    pairs.sort_by_key(|pair| (!pair.to_collect, pair.order));
    let pairs = capped(pairs, NO_CAP, |pair| {
        ctx.map_or(Value::Null, |ctx| pair_json(ctx, actor, &pair))
    });
    let mounts = ctx.map_or_else(Vec::new, |ctx| foundry::halves_here(ctx, actor));

    let official = f.filter(|f| authorized(w, actor, f)).zip(ctx);
    let stock_blocked = official.map(|(f, ctx)| foundry::may_issue_stock(ctx, actor, f).err());
    json!({
        "is_commissioned": f.is_some(),
        "is_ready": working(w).is_ok(),
        "facility_id": f.map(|f| f.facility.to_string()),
        "facility_name": f.map(|f| name_of(w, f.facility)),
        "place_id": f.map(|f| f.place.to_string()),
        "place_name": f.map(|f| name_of(w, f.place)),
        "owner": f.map(|f| principal_json(w, &PrincipalId::Organization(f.owner))),
        "blanks": official.map(|(f, _)| {
            if unreadable {
                return json!({ "record_unreadable": true });
            }
            blanks_json(w, f, book)
        }),
        "can_issue_stock": stock_blocked.as_ref().map(Option::is_none),
        "issue_stock_blocked_text": stock_blocked.flatten(),
        "pairs": marked(pairs, unreadable),
        "mounts_here": capped(mounts, NO_CAP, |(half, _)| mount_json(w, half)),
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeMap;

    use mush_core::{Effects, GOD, ObjKind, Outbox};
    use mush_inventory::LotId;
    use mush_org::OrgId;
    use mush_testkit::TestWorld;

    use crate::port_feed_wire::test_rig::{
        self, foreign_handles, handles_mut, name_faults, rows, wired_world, with_ctx,
    };
    use crate::port_network_feed::PORT_NETWORK_FEED;
    use crate::relay_foundry::{Proposal, RECIPE};
    use crate::store::TacsimStore;

    type TestResult = Result<(), Box<dyn std::error::Error>>;

    /// A world with the record of a foundry in it, and nothing of the foundry itself.
    fn commissioned() -> Result<(TestWorld, Foundry), Box<dyn std::error::Error>> {
        let mut tw = wired_world();
        let w = tw.world_mut();
        let place = w.create(ObjKind::Room, "Aitken Gallery", GOD, None)?;
        let facility = w.create(ObjKind::Thing, "The foundry", GOD, Some(place))?;
        let f = Foundry {
            facility,
            place,
            vault: mush_economy::VaultId(901),
            owner: OrgId(900),
            machines: BTreeMap::new(),
        };
        store(&mut tw)?.relay_foundry = Some(f.clone());
        Ok((tw, f))
    }

    fn store(tw: &mut TestWorld) -> Result<&mut TacsimStore, &'static str> {
        tw.world_mut().module_state_mut().ok_or("the store")
    }

    /// The receipts of `pairs`, each an order and its owner.
    fn write_book(tw: &mut TestWorld, f: &Foundry, pairs: &[(u64, PrincipalId)]) -> TestResult {
        let receipts = pairs.iter().map(|(order, owner)| {
            let receipt = Receipt {
                order: *order,
                lot: LotId(*order + 100),
                owner: owner.clone(),
                actor: GOD,
            };
            (*order, receipt)
        });
        let book = Fabrications {
            facility: f.facility,
            stocked: true,
            receipts: receipts.collect(),
            blanks: BTreeMap::new(),
        };
        let families = handles_mut(tw)?.families.clone();
        test_rig::commit(tw, &families.relay_fabrications, &f.facility, book)
    }

    fn section(tw: &mut TestWorld, who: ObjId) -> Result<Value, &'static str> {
        let args = json!({ "sections": ["relay_foundry"] });
        let frame = test_rig::pull(tw, who, PORT_NETWORK_FEED, args).ok_or("the feed answers")?;
        Ok(frame["relay_foundry"].clone())
    }

    fn told(tw: &TestWorld, who: ObjId) -> Result<u64, &'static str> {
        let Counted(section) = tw.world().module_state().ok_or("the counts")?;
        Ok(section.revision(tw.world(), who))
    }

    /// The orders and the halves that a section lists.
    fn listed(section: &Value) -> Result<Vec<(Value, Vec<Value>)>, String> {
        let pairs = rows(&section["pairs"])?.iter();
        let ids = |pair: &Value| {
            let halves = pair["halves"].as_array().into_iter().flatten();
            halves.map(|half| half["id"].clone()).collect()
        };
        Ok(pairs.map(|p| (p["work_order"].clone(), ids(p))).collect())
    }

    /// **Whose a pair is** (doc 53c §3.18): its owner's until it is collected, and then whoever's each half is. The one
    /// who holds a single half does not read that there is another. An organization's goes to those who act for it by
    /// right, and staff, who may act for everybody, own none.
    #[test]
    fn a_pair_is_listed_to_those_whose_it_is_with_their_own_halves_alone() -> TestResult {
        let (mut tw, mut f) = commissioned()?;
        let [alice, bob, officer, eve] =
            ["Alice", "Bob", "Officer", "Eve"].map(|name| tw.spawn_player(name));
        let _ = tw.run(GOD, "@org/create Night Lines");
        let orgs = tw.world().module_state::<mush_org::OrgStore>();
        let org = orgs.and_then(|orgs| orgs.state().orgs().map(|org| org.id).max());
        let org = org.ok_or("the organization")?;
        let _ = tw.run(
            GOD,
            &format!("@org/grant {officer}={org} economy.account.post"),
        );
        let to_alice = PrincipalId::Object(alice);
        let pairs = [(1, to_alice.clone()), (2, PrincipalId::Organization(org))];
        write_book(&mut tw, &f, &pairs)?;
        let word = |order: u64| json!(format!("wo#{order:016x}"));
        for (who, orders) in [
            (alice, &[1][..]),
            (officer, &[2]),
            (bob, &[]),
            (eve, &[]),
            (GOD, &[]),
        ] {
            let section = section(&mut tw, who)?;
            check_eq!(name_faults(&section), Vec::<String>::new());
            let want: Vec<_> = orders.iter().map(|order| (word(*order), vec![])).collect();
            check_eq!((who, listed(&section)?), (who, want));
            check_eq!(section["blanks"], Value::Null);
        }

        // Alice collected hers, and one half of it is Bob's now.
        let w = tw.world_mut();
        let mut half = |name| w.create(ObjKind::Thing, name, GOD, Some(f.place));
        let halves = [half("One")?, half("Other")?];
        for (half, owner) in halves.into_iter().zip([to_alice, PrincipalId::Object(bob)]) {
            let issuer = mush_industry::industry_title_issuer();
            with_ctx(&mut tw, |ctx| {
                mush_economy::issue_title(ctx, half, owner, None, issuer, None)
            })?;
        }
        let machines = Machines {
            halves,
            titled: [true; 2],
            installed: [None; 2],
            dismounted: None,
            operator: None,
            discovery: None,
        };
        f.machines.insert(1, machines);
        store(&mut tw)?.relay_foundry = Some(f);
        let [first, second] = halves.map(|half| json!(half.to_string()));
        check_eq!(listed(&section(&mut tw, alice)?)?, [(word(1), vec![first])]);
        let bobs = section(&mut tw, bob)?;
        check_eq!(listed(&bobs)?, [(word(1), vec![second])]);
        check_eq!(bobs["pairs"]["rows"][0]["state"], json!("collected"));
        check_eq!(bobs["pairs"]["rows"][0]["can_collect"], Value::Null);
        for who in [eve, GOD] {
            check_eq!(listed(&section(&mut tw, who)?)?, []);
        }
        Ok(())
    }

    /// **A claim is told to the owner of that pair and to nobody else**, once it has landed: the owner of another pair
    /// would learn from a hint that one more was made. A book that does not read is one answer for all.
    #[test]
    fn a_claim_is_told_to_its_own_owner_and_a_lost_book_to_everybody() -> TestResult {
        let (mut tw, f) = commissioned()?;
        let people = ["Alice", "Bob", "Eve"].map(|name| tw.spawn_player(name));
        let [alice, bob, eve] = people;
        let owned = |who| PrincipalId::Object(who);
        let claim = |tw: &mut TestWorld, order: u64, who: ObjId| -> TestResult {
            let proposal = Proposal {
                actor: GOD,
                facility: f.facility,
                vault: f.vault,
                order,
                lot: LotId(order + 100),
                owner: owned(who),
                recipe: RECIPE.to_owned(),
            };
            store(tw)?.relay_proposals.insert(GOD, proposal);
            Ok(())
        };
        let books = handles_mut(&mut tw)?.families.relay_fabrications.clone();
        let event = WorldEvent::ActionStateChanged {
            owner: books.owner().clone(),
            family: books.descriptor().id().clone(),
            keys: vec![f.facility.0.to_string().into()],
        };
        let emit = |tw: &mut TestWorld| {
            let (mut out, mut fx) = (Outbox::new(), Effects::new());
            tw.engine_mut().emit_world_event(&event, &mut out, &mut fx);
        };
        let counts = |tw: &TestWorld| -> Result<Vec<u64>, &'static str> {
            people.iter().map(|who| told(tw, *who)).collect()
        };
        claim(&mut tw, 1, alice)?;
        emit(&mut tw);
        check_eq!(counts(&tw)?, [0, 0, 0]);
        write_book(&mut tw, &f, &[(1, owned(alice))])?;
        emit(&mut tw);
        check_eq!(counts(&tw)?, [1, 0, 0]);
        claim(&mut tw, 2, bob)?;
        write_book(&mut tw, &f, &[(1, owned(alice)), (2, owned(bob))])?;
        emit(&mut tw);
        emit(&mut tw);
        check_eq!(counts(&tw)?, [1, 1, 0]);

        handles_mut(&mut tw)?.families.relay_fabrications =
            foreign_handles()?.families.relay_fabrications;
        for who in [alice, eve] {
            let unread = json!({
                "rows": [], "total": null, "truncated": false, "record_unreadable": true,
            });
            check_eq!(section(&mut tw, who)?["pairs"], unread);
        }
        Ok(())
    }
}
