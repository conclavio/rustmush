//! The `lots` section of `port.finance`: the goods that lie as lots of their own in the vaults of the
//! reader's.

use std::collections::BTreeMap;

use mush_core::{CanonicalId, HookReadContext, ObjId, World};
use mush_economy::{EconomyStore, Vault, VaultId};
use mush_inventory::salvage::{NO_SUCH_WRECK, check_recovery, check_stranded_lot, sites};
use mush_inventory::{
    EndpointRef, Grade, InventoryError, InventoryFamilies, Lot, LotAct, LotHold,
    MAX_ENDPOINT_CHOICES, check_lot_act, endpoint_status, live_endpoints, may_take,
};
use serde_json::{Value, json};

use super::vaults::{lost_ship_of, vaults_in_view};
use super::{good_label, known_whose_json};
use crate::composition::salvage_source::SimSalvageSource;
use crate::port::bay_work::scrap::is_scrap_vault;
use crate::port::families::PortHandles;
use crate::port::market::{PortMovePolicy, check_charter_cargo};
use crate::port::works::is_works_escrow;
use crate::port_feed_wire::{Reader, Share, capped, gate_json, marked, merged};
use crate::port_tick::Reads;
use crate::store::TacsimStore;

/// Maximum lots included in one frame.
const MAX_LOTS: usize = 192;

/// One lot, and the vault that it lies in.
#[derive(Clone, Copy)]
struct LotInView<'a> {
    share: Share,
    vault: &'a Vault,
    lot: &'a Lot,
}

/// The lots at `endpoint`, by the index of what lies where. `None` when the index is behind or a record
/// does not read: a feed never walks the lots of the whole game.
fn lots_lying<'a>(
    ctx: &'a impl Reads,
    inventory: &InventoryFamilies,
    endpoint: EndpointRef,
) -> Option<Vec<&'a Lot>> {
    let count = ctx.record(&inventory.lot_census, &endpoint).ok()?;
    let count = count.map_or(0, |count| count.get());
    let get = |lot| ctx.record(&inventory.lots, &lot);
    mush_inventory::indexed_lots_at(ctx.world(), endpoint, count, get).ok()?
}

/// **Those of `vaults` that a command on a lot can name for the reader**, as [`live_endpoints`] has them.
/// It goes over every vault in the game, so it is asked only where its cap can matter: for staff, whom
/// it stops early for, and for somebody who has more vaults than it gives.
fn live_among(w: &World, reader: Reader, vaults: &[(Share, &Vault)]) -> Vec<VaultId> {
    let is_live = |id: &VaultId| {
        let endpoint = EndpointRef(*id);
        may_take(w, reader.actor, endpoint) && endpoint_status(w, endpoint).is_live()
    };
    let ids = vaults.iter().map(|(_, vault)| vault.id);
    let live: Vec<VaultId> = ids.filter(is_live).collect();
    if live.len() > MAX_ENDPOINT_CHOICES || crate::commands::is_staff(w, reader.actor) {
        return live_endpoints(w, reader.actor);
    }
    live
}

/// Why nothing of a lost ship comes in for somebody with no other vault.
const RECOVER_NO_VAULT: &str =
    "You have no hold or locker that it could go into. +locker/open gives you one at a market.";

/// A lost ship, and where `@salvage/recover` brings her cargo to for the reader now.
struct Lost<'a> {
    ship: ObjId,
    /// All that the command lets them recover from.
    sites: &'a [(ObjId, EndpointRef)],
    into: Result<Vec<&'a Vault>, String>,
}

/// Whether `vault` is one that a player could bring cargo into: no order's escrow, no scrap, and not
/// aboard a lost ship.
fn takes_cargo(w: &World, vault: &Vault) -> bool {
    !(is_works_escrow(w, vault.id)
        || is_scrap_vault(w, vault.id)
        || lost_ship_of(w, vault).is_some())
}

/// Where what lies at `from` can be brought: those of `vaults` that the command takes. The reason when
/// it takes none, which is what it says of the first of them that cargo can ever come into.
fn recover_into<'a>(
    w: &World,
    reader: Reader,
    vaults: &[(Share, &'a Vault)],
    from: EndpointRef,
) -> Result<Vec<&'a Vault>, String> {
    let (mut into, mut why) = (Vec::new(), None);
    for (_, vault) in vaults {
        match check_recovery(
            w,
            reader.actor,
            Some(&PortMovePolicy),
            from,
            EndpointRef(vault.id),
        ) {
            Ok(()) => into.push(*vault),
            Err(line) if line != NO_SUCH_WRECK && takes_cargo(w, vault) => {
                why = why.or(Some(line));
            }
            Err(_) => {}
        }
    }
    if into.is_empty() {
        let charter = || check_charter_cargo(w, from).err();
        let why = why.or_else(charter);
        return Err(why.unwrap_or_else(|| RECOVER_NO_VAULT.to_owned()));
    }
    Ok(into)
}

/// The lots that `@inv/lots` lists of the reader's own vaults and of those of their organizations, by
/// [`Share`] and vault. Two that can be merged stand together.
pub(super) fn build_lots_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    reader: Reader,
) -> Value {
    let inventory = w.module_state::<PortHandles>();
    let inventory = inventory.and_then(|handles| handles.inventory.as_ref());
    let (Some(ctx), Some(inventory), Some(economy)) =
        (ctx, inventory, w.module_state::<EconomyStore>())
    else {
        return marked(capped(Vec::new(), MAX_LOTS, |(): ()| Value::Null), true);
    };
    let vaults = vaults_in_view(w, economy.snapshot(), reader);
    let (mut seen, mut dark) = (Vec::new(), false);
    for (share, vault) in &vaults {
        let Some(lots) = lots_lying(ctx, inventory, EndpointRef(vault.id)) else {
            dark = true;
            continue;
        };
        seen.extend(lots.into_iter().map(|lot| LotInView {
            share: *share,
            vault,
            lot,
        }));
    }
    seen.sort_by_key(|row| (row.share, row.vault.id, kind_of(row.lot), row.lot.id()));

    let live = if seen.is_empty() {
        Vec::new()
    } else {
        live_among(w, reader, &vaults)
    };
    let hold_on = |lot: &Lot| {
        let hold = ctx.record(&inventory.lot_holds, &lot.id());
        hold.map_err(|_| InventoryError::State)
    };
    let takes = |lot: &Lot, hold: &Result<Option<&LotHold>, InventoryError>, act| {
        let held = hold.clone().map(|hold| hold.is_some());
        check_lot_act(inventory, &live, lot, held, act)
    };
    let aboard = |id: VaultId| seen.iter().any(|row| row.vault.id == id);
    let ships: BTreeMap<VaultId, ObjId> = vaults
        .iter()
        .filter_map(|(_, vault)| Some((vault.id, lost_ship_of(w, vault)?)))
        .filter(|(vault, _)| aboard(*vault))
        .collect();
    // The command goes over every journey in the game, so it is asked only for somebody who lost one.
    let theirs = if ships.is_empty() {
        Vec::new()
    } else {
        sites(w, &SimSalvageSource, reader.actor).0
    };
    let lost: BTreeMap<VaultId, Lost<'_>> = ships
        .into_iter()
        .map(|(vault, ship)| {
            let into = recover_into(w, reader, &vaults, EndpointRef(vault));
            let sites = &theirs[..];
            (vault, Lost { ship, sites, into })
        })
        .collect();
    // A merge takes two, so there is none for a lot that lies alone.
    let mut can_merge: BTreeMap<(VaultId, _), usize> = BTreeMap::new();
    for row in seen.iter().take(MAX_LOTS) {
        if takes(row.lot, &hold_on(row.lot), LotAct::Merge).is_ok() {
            *can_merge
                .entry((row.vault.id, kind_of(row.lot)))
                .or_default() += 1;
        }
    }
    let list = capped(seen, MAX_LOTS, |row| {
        let LotInView { vault, lot, .. } = row;
        let hold = hold_on(lot);
        let mates = can_merge.get(&(vault.id, kind_of(lot)));
        let merge = takes(lot, &hold, LotAct::Merge);
        let merge = Some(merge).filter(|m| m.is_err() || mates.is_some_and(|n| *n > 1));
        let good = lot.commodity().as_str();
        let lost = lost.get(&vault.id);
        let recover = lost.map(|lost| {
            let site = (lost.ship, EndpointRef(vault.id));
            let held = hold.clone().map(|hold| hold.is_some());
            check_stranded_lot(w, reader.actor, lost.sites, site, Some(lot), held)?;
            lost.into.as_ref().map_err(Clone::clone)
        });
        let into = recover.as_ref().map(|answer| {
            let vaults = answer.as_ref().map_or(&[][..], |vaults| &vaults[..]);
            let row = |v: &&Vault| json!({ "vault_id": v.id.0, "vault_name": v.name.as_str() });
            vaults.iter().map(row).collect::<Vec<_>>()
        });
        let json = json!({
            "lot": lot.id().to_string(),
            "good": good,
            "good_label": good_label(store, good),
            "quantity": lot.quantity(),
            "grade": lot.grade().get(),
            "vault_id": vault.id.0,
            "vault_name": vault.name.as_str(),
            "lost_ship_id": lost.map(|lost| lost.ship.to_string()),
            "recover_into": into,
            "is_listed": hold.as_ref().ok().map(|hold| hold.is_some_and(mush_market::is_listing_hold)),
        });
        [
            // One unit is the least that can be split off.
            gate_json("split", Some(takes(lot, &hold, LotAct::Split(1)))),
            gate_json("merge", merge),
            gate_json("dissolve", Some(takes(lot, &hold, LotAct::Dissolve))),
            gate_json("recover", recover.map(|answer| answer.map(drop))),
            known_whose_json(w, reader.actor, &vault.owner),
        ]
        .into_iter()
        .fold(json, merged)
    });
    marked(list, dark)
}

/// What two lots must have in common to be merged, beside the vault.
fn kind_of(lot: &Lot) -> (&CanonicalId, Grade) {
    (lot.commodity(), lot.grade())
}
