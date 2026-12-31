//! **The shops of a port**: a view over the goods that are traded there.
//!
//! `crates/tacsim/content/market/shops.json` gives each port its shops. A shop has a name, a
//! keeper, the rooms with its counter, and the goods it deals in. It owns nothing: the houses, their
//! stock, their listings and their bids are the lane pack's (`crate::port::vendor`), and this module
//! writes nothing. A shop refuses no trade either, so whoever stands in any room of the port may
//! trade in every good of it ([`crate::port::market::PortVenueGate`]).
//!
//! The shape of the file is checked when it is parsed. That it covers every good, and names rooms and
//! people that exist, is a test's to hold (`tests/domain_economy/shops.rs`), because a world may run an
//! older lane or cast than the one this server ships. What such a world lacks is left out: a room that
//! is not there, a keeper who has not come yet, a good that no shop deals in.

use std::collections::{BTreeMap, BTreeSet};
use std::sync::LazyLock;

use mush_core::{CanonicalId, ObjId, World};
use serde::Deserialize;

use crate::definitions::DefinitionError;
use crate::definitions::goods::PART_PREFIX;
use crate::port::coop::name_of;
use crate::port::def::PortDef;
use crate::port::map::PortMap;
use crate::port::relationships::cast_member;

/// `crates/tacsim/content/market/shops.json`.
pub const SHOPS_JSON: &str = include_str!("../../content/market/shops.json");

/// The version of the file's shape that this server reads.
const SHOPS_VERSION: u32 = 1;

/// How `+market/list` names the shops of the port: `{shops}` each of them, with the room of its
/// keeper, and `{shop}` one of them.
const SHOPS_LINE: &str = "Shops here: {shops}. One shop: +market/list shop={shop}";
/// The sentence after it for a shop with a list of its own: `{name}`, and `{shop}` its id.
const OWN_LIST_LINE: &str = " {name} are not on this list: +market/list shop={shop}";

/// **One shop of a port.**
#[derive(Clone, Debug, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Shop {
    /// The word that `shop=<id>` takes.
    pub id: CanonicalId,
    /// The name, for people.
    pub name: String,
    /// The keeper: an `npc` entry of the station's cast.
    pub keeper: CanonicalId,
    /// The rooms with its counter, as role words of the port's `rooms`. The keeper's is the first.
    pub rooms: Vec<CanonicalId>,
    /// The goods it deals in.
    pub goods: Vec<CanonicalId>,
    /// Whether it deals in every part too.
    #[serde(default)]
    pub parts: bool,
    /// Whether the whole `+market/list` leaves its goods out: only `shop=<id>` prints them.
    #[serde(default)]
    pub own_list: bool,
}

impl Shop {
    /// Whether the shop deals in `good`.
    #[must_use]
    pub fn takes(&self, good: &str) -> bool {
        self.goods.iter().any(|own| own.as_str() == good)
            || (self.parts && good.starts_with(PART_PREFIX))
    }
}

/// **The shops of every port**, by its venue.
#[derive(Clone, Debug, Default, PartialEq, Eq, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct ShopTable {
    version: u32,
    ports: BTreeMap<CanonicalId, Vec<Shop>>,
}

impl ShopTable {
    /// Decode a table and check its shape.
    ///
    /// # Errors
    ///
    /// [`DefinitionError`] naming the document and what is wrong.
    pub fn load(name: &str, bytes: &str) -> Result<ShopTable, DefinitionError> {
        let table: ShopTable = serde_json::from_str(bytes)
            .map_err(|error| DefinitionError::value(name, error.to_string()))?;
        if table.version != SHOPS_VERSION {
            return Err(DefinitionError::value(
                name,
                format!("version {} is not {SHOPS_VERSION}", table.version),
            ));
        }
        for (venue, shops) in &table.ports {
            check_port(shops)
                .map_err(|detail| DefinitionError::value(name, format!("{venue}: {detail}")))?;
        }
        Ok(table)
    }

    /// The shops of the port whose market is `venue`, in the order of the file.
    #[must_use]
    pub fn at(&self, venue: &str) -> &[Shop] {
        self.ports
            .iter()
            .find(|(port, _)| port.as_str() == venue)
            .map_or(&[], |(_, shops)| shops)
    }
}

/// The rules of one port's shops: each id is its own, each shop has a room, and no good is dealt in
/// by two.
fn check_port(shops: &[Shop]) -> Result<(), String> {
    let mut ids = BTreeSet::new();
    let mut goods = BTreeSet::new();
    for shop in shops {
        let id = &shop.id;
        if !ids.insert(id) {
            return Err(format!("two shops are `{id}`"));
        }
        if shop.name.trim().is_empty() {
            return Err(format!("the shop `{id}` has no name"));
        }
        if shop.rooms.is_empty() {
            return Err(format!("the shop `{id}` has no room"));
        }
        for good in &shop.goods {
            if crate::port_tick::is_part(good) {
                return Err(format!("the shop `{id}` names {good}: `parts` covers it"));
            }
            if !goods.insert(good) {
                return Err(format!("{good} is in two shops"));
            }
        }
    }
    if shops.iter().filter(|shop| shop.parts).count() > 1 {
        return Err("two shops have `parts`".to_owned());
    }
    Ok(())
}

static TABLE: LazyLock<ShopTable> = LazyLock::new(|| {
    ShopTable::load("shops.json", SHOPS_JSON).unwrap_or_else(|error| {
        tracing::error!(%error, "tacsim: the shops do not load, so no port has any");
        ShopTable::default()
    })
});

/// The shops of `def`'s port, in the order of the table.
#[must_use]
pub fn shops_of(def: &PortDef) -> &'static [Shop] {
    TABLE.at(def.venue.as_str())
}

/// The shop of `def`'s port that deals in `good`.
#[must_use]
pub fn shop_of(def: &PortDef, good: &str) -> Option<&'static Shop> {
    shops_of(def).iter().find(|shop| shop.takes(good))
}

/// The rooms of `shop` that stand in this world, each with its role. The port's map records the room
/// of every role that a board is in.
pub(crate) fn rooms_of<'a>(
    map: Option<&'a PortMap>,
    shop: &'a Shop,
) -> impl Iterator<Item = (&'a CanonicalId, ObjId)> {
    let boards = map.map(|map| &map.boards);
    shop.rooms
        .iter()
        .filter_map(move |role| Some((role, ObjId(*boards?.get(role)?))))
}

/// The keeper of `shop`, once the cast of this world has them.
pub(crate) fn keeper_of(w: &World, def: &PortDef, shop: &Shop) -> Option<ObjId> {
    cast_member(w, &def.area, &shop.keeper)
}

/// **Who signs for the house `org` in a trade of `good`**: nobody for one that has no vendor row, such
/// as the authority that sells what it seized. The keeper of the good's shop signs when they are here
/// and sign for no house of their own at this port. Else the house's own signatory does.
pub(crate) fn signatory_of(
    w: &World,
    def: &PortDef,
    map: &PortMap,
    org: &CanonicalId,
    good: &str,
) -> Option<ObjId> {
    let row = map.vendors.get(org)?;
    let keeper = shop_of(def, good)
        .filter(|shop| {
            let keeper = format!("{}.{}", def.area, shop.keeper);
            def.vendors.iter().all(|vendor| vendor.signatory != keeper)
        })
        .and_then(|shop| keeper_of(w, def, shop));
    Some(keeper.unwrap_or(ObjId(row.signatory)))
}

/// The line that ends `+market/list` in a port with shops. Shops whose keepers share a room are named
/// together.
pub(crate) fn shops_line(w: &World, def: &PortDef, map: Option<&PortMap>) -> Option<String> {
    let mut groups: Vec<(Option<ObjId>, Vec<&str>)> = Vec::new();
    for shop in shops_of(def) {
        let room = rooms_of(map, shop).next().map(|(_, room)| room);
        match groups.last_mut() {
            Some((there, ids)) if *there == room => ids.push(shop.id.as_str()),
            _ => groups.push((room, vec![shop.id.as_str()])),
        }
    }
    let (own, whole): (Vec<&Shop>, Vec<&Shop>) =
        shops_of(def).iter().partition(|shop| shop.own_list);
    let example = whole.last().or(own.last())?.id.as_str();
    let shops: Vec<String> = groups
        .iter()
        .map(|(room, ids)| match room {
            Some(room) => format!("{} ({})", ids.join(", "), name_of(w, *room)),
            None => ids.join(", "),
        })
        .collect();
    let mut line = SHOPS_LINE
        .replace("{shops}", &shops.join(", "))
        .replace("{shop}", example);
    // A world whose lane has no counter for it buys none of its goods.
    for shop in own
        .into_iter()
        .filter(|shop| rooms_of(map, shop).next().is_some())
    {
        line.push('.');
        line.push_str(
            &OWN_LIST_LINE
                .replace("{name}", &shop.name)
                .replace("{shop}", shop.id.as_str()),
        );
    }
    Some(line)
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::{Value, json};

    /// What is wrong with the shipped table after `change` to the shops of Ceres.
    fn refusal(change: impl FnOnce(&mut Value)) -> String {
        let mut table: Value = serde_json::from_str(SHOPS_JSON).expect("JSON");
        change(&mut table);
        ShopTable::load("shops.json", &table.to_string())
            .expect_err("refused")
            .to_string()
    }

    #[test]
    fn the_shipped_shops_load_and_each_rule_refuses_a_bad_table() {
        let table = ShopTable::load("shops.json", SHOPS_JSON).expect("the shipped shops load");
        assert_eq!(table.at("ceres").len(), 5);
        assert!(table.at("nowhere").is_empty());
        for (want, wrong) in [
            (
                "unknown field `god`",
                refusal(|t| t["ports"]["ceres"][0]["god"] = json!([])),
            ),
            ("version 2 is not 1", refusal(|t| t["version"] = json!(2))),
            (
                "two shops are `metals`",
                refusal(|t| t["ports"]["ceres"][1]["id"] = json!("metals")),
            ),
            (
                "the shop `ice` has no name",
                refusal(|t| t["ports"]["ceres"][1]["name"] = json!(" ")),
            ),
            (
                "the shop `ice` has no room",
                refusal(|t| t["ports"]["ceres"][1]["rooms"] = json!([])),
            ),
            (
                "volatiles is in two shops",
                refusal(|t| t["ports"]["ceres"][3]["goods"] = json!(["volatiles"])),
            ),
            (
                "`parts` covers it",
                refusal(|t| {
                    t["ports"]["ceres"][3]["goods"] = json!(["tacsim.part.plant.light_mk1"])
                }),
            ),
            (
                "two shops have `parts`",
                refusal(|t| t["ports"]["ceres"][0]["parts"] = json!(true)),
            ),
        ] {
            assert!(wrong.contains(want), "{want}: {wrong}");
        }
    }

    #[test]
    fn a_part_is_the_shop_of_parts_and_no_other() {
        let table = ShopTable::load("shops.json", SHOPS_JSON).expect("the shipped shops load");
        let takers = |good: &str| -> Vec<&str> {
            let shops = table.at("ceres").iter().filter(|shop| shop.takes(good));
            shops.map(|shop| shop.id.as_str()).collect()
        };
        assert_eq!(takers("tacsim.part.plant.light_mk1"), ["arms"]);
        assert_eq!(takers("propellant"), ["ice"]);
        assert!(takers("torpedo").is_empty());
    }
}
