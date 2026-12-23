//! The `berth` section of `port.trade`.

use mush_core::{ObjId, World};
use serde_json::{Value, json};

use crate::port::ship::berth_gallery_json;
use crate::store::TacsimStore;

/// The `berth` section: the ships at the berths, for a reader in the port's gallery.
pub(super) fn build_berth_section(
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    actor_room: Option<ObjId>,
) -> Value {
    json!(actor_room.and_then(|room| berth_gallery_json(w, store, actor, room)))
}
