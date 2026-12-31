//! The shops of `port.trade`, which come with its `listings`: who deals in what, and where.

use mush_core::{ObjId, World};
use serde_json::{Value, json};

use crate::port::coop::name_of;
use crate::port::def::{PortDef, room_key};
use crate::port::map::PortMap;
use crate::port::shops::{keeper_of, rooms_of, shops_of};

/// The shops of the port where the reader stands, in `here`: none aboard, on a pad and away from
/// every port.
pub(super) fn build_shops_json(
    w: &World,
    port: Option<(&PortDef, Option<&PortMap>)>,
    here: Option<ObjId>,
) -> Vec<Value> {
    let Some((def, map)) = port else {
        return Vec::new();
    };
    shops_of(def)
        .iter()
        .map(|shop| {
            let keeper = keeper_of(w, def, shop);
            let rooms: Vec<Value> = rooms_of(map, shop)
                .map(|(role, room)| {
                    let entry = def
                        .rooms
                        .get(role)
                        .and_then(|reference| room_key(&def.area, reference).ok())
                        .map(|key| key.entry);
                    json!({
                        "room_id": room.to_string(),
                        "room_entry": entry,
                        "room_name": name_of(w, room),
                    })
                })
                .collect();
            json!({
                "id": shop.id,
                "name": shop.name,
                "keeper_id": keeper.map(|keeper| keeper.to_string()),
                "keeper_name": keeper.map(|keeper| name_of(w, keeper)),
                "rooms": rooms,
                "own_list": shop.own_list,
                "is_here": rooms_of(map, shop).any(|(_, room)| Some(room) == here),
            })
        })
        .collect()
}
