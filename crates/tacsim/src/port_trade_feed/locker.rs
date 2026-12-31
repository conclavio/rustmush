//! The `locker` section of `port.trade`.

use mush_core::{HookReadContext, ObjId, World};
use serde_json::{Value, json};

use crate::port::ship::locker_stowage_json;
use crate::store::TacsimStore;

/// The `locker` section: the reader's locker at the port they stand in.
pub(super) fn build_locker_section(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    venue: Option<&mush_market::MarketId>,
) -> Value {
    json!(
        ctx.zip(venue)
            .and_then(|(c, v)| locker_stowage_json(c, w, store, actor, v))
    )
}
