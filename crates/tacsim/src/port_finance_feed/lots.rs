//! The `lots` section of `port.finance`: the goods that lie as lots of their own in the vaults of the
//! reader's.

use std::collections::BTreeMap;

use mush_core::{CanonicalId, HookReadContext, World};
use mush_economy::{EconomySnapshot, EconomyStore, Vault, VaultId, VaultStatus};
use mush_inventory::{
    EndpointRef, Grade, InventoryError, InventoryFamilies, Lot, LotAct, LotHold,
    MAX_ENDPOINT_CHOICES, check_lot_act, endpoint_status, live_endpoints, may_take,
};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::{good_label, known_whose_json};
use crate::port::families::PortHandles;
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

/// Whose vault it is to the reader, `None` when what lies in it is not theirs to follow. The commands
/// ask the same function (`mush_inventory::endpoint_visible`), and let staff read every vault beside.
fn share_of_vault(w: &World, reader: Reader, vault: &Vault) -> Option<Share> {
    match &vault.owner {
        PrincipalId::Organization(_) => reader
            .of_organization(|| mush_economy::may_view_vault_by_right(w, reader.actor, vault.id)),
        owner => reader.share(w, owner),
    }
}

/// The vaults that the reader may look into and that are not closed.
fn vaults_in_view<'a>(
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
        let json = json!({
            "lot": lot.id().to_string(),
            "good": good,
            "good_label": good_label(store, good),
            "quantity": lot.quantity(),
            "grade": lot.grade().get(),
            "vault_id": vault.id.0,
            "vault_name": vault.name.as_str(),
            "is_listed": hold.as_ref().ok().map(|hold| hold.is_some_and(mush_market::is_listing_hold)),
        });
        [
            // One unit is the least that can be split off.
            gate_json("split", Some(takes(lot, &hold, LotAct::Split(1)))),
            gate_json("merge", merge),
            gate_json("dissolve", Some(takes(lot, &hold, LotAct::Dissolve))),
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
