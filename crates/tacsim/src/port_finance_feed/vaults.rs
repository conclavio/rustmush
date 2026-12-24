//! The `vaults` section of `port.finance`: the reader's vaults, what each one is, and where a lost ship
//! was last seen.

use mush_core::output::display_name;
use mush_core::{HookReadContext, ObjId, World};
use mush_economy::{EconomySnapshot, EconomyStore, Vault, VaultStatus};
use mush_inventory::{EndpointRef, SalvageSource};
use mush_org::PrincipalId;
use mush_sim::{JourneyBook, SpatialState};
use serde_json::{Value, json};

use super::known_whose_json;
use crate::composition::salvage_source::SimSalvageSource;
use crate::port::coop::{name_of, port_name};
use crate::port::ship::Sails;
use crate::port_feed_wire::{Reader, Share, capped, gate_json, marked, merged, site_fields};

/// Maximum vaults included in one frame.
const MAX_VAULTS: usize = 48;
/// Maximum things included of one vault.
const MAX_OBJECTS: usize = 24;

/// Whose vault it is to the reader, `None` when what lies in it is not theirs to follow. The commands
/// ask the same function (`mush_economy::may_view_vault`), and let staff read every vault beside.
fn share_of_vault(w: &World, reader: Reader, vault: &Vault) -> Option<Share> {
    match &vault.owner {
        PrincipalId::Organization(_) => reader
            .of_organization(|| mush_economy::may_view_vault_by_right(w, reader.actor, vault.id)),
        owner => reader.share(w, owner),
    }
}

/// The vaults that the reader may look into and that are not closed.
pub(super) fn vaults_in_view<'a>(
    w: &World,
    economy: &'a EconomySnapshot,
    reader: Reader,
) -> Vec<(Share, &'a Vault)> {
    let vaults: Vec<&Vault> = match reader.parties(w) {
        Some(parties) => {
            let of = |party| economy.vaults_of(party);
            parties.iter().flat_map(of).collect()
        }
        None => economy.vaults().collect(),
    };
    let open = vaults
        .into_iter()
        .filter(|v| v.status != VaultStatus::Closed);
    open.filter_map(|vault| Some((share_of_vault(w, reader, vault)?, vault)))
        .collect()
}

/// **The lost ship that `vault` is aboard**, as `@salvage/status` knows her.
pub(super) fn lost_ship_of(w: &World, vault: &Vault) -> Option<ObjId> {
    let place = vault.backing.object()?;
    let above = mush_sim::graph::ancestors(w.module_state::<SpatialState>()?, place).ok()?;
    let mut ships = std::iter::once(place).chain(above);
    ships.find(|ship| {
        let wreck = SimSalvageSource.wreck(w, *ship);
        wreck.is_some_and(|wreck| wreck.endpoints().contains(&EndpointRef(vault.id)))
    })
}

/// What `vault` is, in one word, and the ship that it is part of.
fn kind_of(w: &World, vault: &Vault) -> (&'static str, Option<ObjId>) {
    let at = EndpointRef(vault.id);
    if let Some(ship) = lost_ship_of(w, vault) {
        return ("lost_ship", Some(ship));
    }
    if let Some(view) = crate::port::market::governed_hold(w, at) {
        return ("hold", Some(view.hull()));
    }
    let word = if crate::port::locker::is_locker(w, at) {
        "locker"
    } else if crate::port::bay_work::scrap::is_scrap_vault(w, vault.id) {
        "scrap"
    } else if crate::port::works::is_works_escrow(w, vault.id) {
        "order_escrow"
    } else {
        "other"
    };
    (word, None)
}

/// Where the lost `ship` was last seen: on the ground of a site, else the last point of her route that
/// she reached. The game keeps her in a room of its own, which is no place to look for her.
fn last_seen_json(w: &World, ship: ObjId) -> Option<Value> {
    if let Some((site, _)) = crate::surface::tow::ground_pose(w, ship) {
        let site = site_fields(w, Some(&site));
        return Some(json!({ "site": site["site"], "place_name": site["port_name"] }));
    }
    let journey = w.module_state::<JourneyBook>()?.get(ship)?;
    let route = journey.route();
    let reached = usize::try_from(journey.cursor()).ok()?.checked_sub(1);
    let point = match reached {
        Some(leg) => route.legs().get(leg)?.to(),
        None => route.endpoints().0,
    };
    let ports = crate::port::voyage::lane_ports(w);
    let port = ports
        .into_iter()
        .find(|(_, map)| map.is_some_and(|map| map.host == Some(point.0)));
    let name = port.map_or_else(|| name_of(w, point), |(def, _)| port_name(def));
    Some(json!({ "site": Value::Null, "place_name": name }))
}

/// The things in `vault` that are not people, and whether `@vault/withdraw` hands each to the reader.
/// Null when nobody can say.
fn objects_json(ctx: &HookReadContext<'_>, reader: Reader, vault: &Vault) -> Value {
    let w = ctx.world();
    let person = |id: &ObjId| w.get(*id).is_none_or(|object| object.kind.is_actor());
    let Some(mut things) = mush_economy::vault_contents(w, vault) else {
        return Value::Null;
    };
    things.retain(|id| !person(id));
    capped(things, MAX_OBJECTS, |id| {
        let withdraw = mush_economy::may_withdraw(ctx, reader.actor, id, vault.id);
        let thing = json!({ "object_id": id.to_string(), "object_name": display_name(w, id) });
        merged(thing, gate_json("withdraw", Some(withdraw)))
    })
}

/// The reader's own vaults and those of their organizations that they may look into, as `@vault/list`
/// has them, without the closed ones.
pub(super) fn build_vaults_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    reader: Reader,
) -> Value {
    let (Some(ctx), Some(economy)) = (ctx, w.module_state::<EconomyStore>()) else {
        return marked(capped(Vec::new(), MAX_VAULTS, |(): ()| Value::Null), true);
    };
    let mut vaults = vaults_in_view(w, economy.snapshot(), reader);
    vaults.sort_by_key(|(share, vault)| (*share, vault.id));
    let mut sails = None;
    let list = capped(vaults, MAX_VAULTS, |(_, vault)| {
        let (kind, hull) = kind_of(w, vault);
        // Who may look into the vault knows that she is lost, and not yet where.
        let lost = hull.filter(|_| kind == "lost_ship");
        let last_seen = lost.and_then(|ship| {
            let sails = sails.get_or_insert_with(|| Sails::of(w, reader.actor));
            sails.may_see(w, ship).then(|| last_seen_json(w, ship))?
        });
        let row = json!({
            "vault_id": vault.id.0,
            "vault_name": vault.name.as_str(),
            "kind": kind,
            "hull_id": hull.map(|hull| hull.to_string()),
            "hull_name": hull.map(|hull| name_of(w, hull)),
            "last_seen": last_seen,
            "status": match vault.status {
                VaultStatus::Active => "active",
                VaultStatus::Frozen => "frozen",
                VaultStatus::Closed => "closed",
            },
            "has_goods": mush_inventory::holds_goods(ctx, EndpointRef(vault.id)),
            "objects": objects_json(ctx, reader, vault),
        });
        let close = mush_economy::may_close_vault(ctx, reader.actor, vault.id);
        [
            gate_json("close", Some(close)),
            known_whose_json(w, reader.actor, &vault.owner),
        ]
        .into_iter()
        .fold(row, merged)
    });
    marked(list, false)
}
