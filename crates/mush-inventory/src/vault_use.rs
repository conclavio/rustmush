//! **The goods in a vault keep it open** (doc 53c §3.19): what this crate answers when a vault is
//! to be closed.
//!
//! `mush-economy` sees the world objects in a vault, and goods are not objects: they are the pools
//! and lots of this crate. So `@vault/close` took a full locker for an empty one.

use mush_core::HookReadContext;
use mush_economy::Vault;

use crate::module::InventoryHandles;
use crate::places::pools_at;
use crate::record::{EndpointRef, NS};
use crate::store::InventoryStore;

/// The refusal to close a vault with goods in it: `{vault}`.
pub const VAULT_HOLDS_GOODS: &str = "Goods still lie in that vault. Move or sell them first: @inv/show {vault} and @inv/lots {vault} list them.";
/// The refusal when what a vault holds does not read.
pub const VAULT_GOODS_UNREAD: &str =
    "What lies in that vault cannot be read right now. Try again later, or ask staff.";

/// The answer, wired by the composition root (`EconomyModule::with_vault_uses`).
#[derive(Clone, Copy, Debug, Default)]
pub struct GoodsInVault;

impl mush_economy::VaultUse for GoodsInVault {
    fn module(&self) -> &'static str {
        NS
    }

    fn in_use(&self, read: &HookReadContext<'_>, vault: &Vault, _staff: bool) -> Option<String> {
        match holds_goods(read, EndpointRef(vault.id)) {
            Some(false) => None,
            Some(true) => Some(VAULT_HOLDS_GOODS.replace("{vault}", &vault.id.to_string())),
            None => Some(VAULT_GOODS_UNREAD.to_owned()),
        }
    }
}

/// **Whether any goods lie at `at`**: a lot, or a pool of any commodity that is not at zero. A
/// reserved unit is still in its pool, so it counts. `None` when a record does not read.
#[must_use]
pub fn holds_goods(read: &HookReadContext<'_>, at: EndpointRef) -> Option<bool> {
    let world = read.world();
    let families = &world.module_state::<InventoryHandles>()?.0;
    if world.module_state::<InventoryStore>()?.is_quarantined(at) {
        return None;
    }
    let lots = read.action_state(&families.lot_census, &at).ok()?;
    if lots.is_some_and(|census| census.get() > 0) {
        return Some(true);
    }
    for key in pools_at(read, families, at).ok()? {
        let pool = read.action_state(&families.pools, &key).ok()??;
        if pool.current() > 0 {
            return Some(true);
        }
    }
    Some(false)
}
