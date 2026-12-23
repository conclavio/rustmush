//! The `simulator` section of `port.trade`.

use mush_core::{ObjId, World};
use serde_json::{Value, json};

use crate::port::ship::simulator_lobby_json;

/// The `simulator` section: the match, for a reader in the simulator center or a ship's own bay.
pub(super) fn build_simulator_section(w: &World, actor: ObjId, actor_room: Option<ObjId>) -> Value {
    json!(actor_room.and_then(|room| simulator_lobby_json(w, actor, room)))
}
