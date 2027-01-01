//! **The TacSim implementations of the market's seams** (doc 18 cut IC8; doc 18
//! §4.3 "Presence", "The capacity function", "Vendors and buyers"; D-18-12; lead
//! rulings L10–L13).
//!
//! Cut IC7 built three game-neutral seams in `mush-market` and `mush-economy`; this
//! module is the game's answer to each, wired by the composition root only where the
//! TacSim layer composes (`server_modules_with_tacsim`, lead ruling L13):
//!
//! - [`PortVenueGate`] — `mush_market::VenueGate`: which port a room belongs to,
//!   which hold a no-destination accept loads (the charter hull's, wherever it lies:
//!   L10), and the presence refusals in the gate's own words. `Presence::Ship` is
//!   wired here and has no caller until cut IC11;
//! - [`PortCapacity`] — `mush_market::CapacityProvider`: a hull hold's limits as a
//!   bounded plan ([`HoldPlan`], the compartments and the compiled-in goods table's
//!   digest, never goods rows: L12) and the check against it through the one capacity
//!   function, rendered in §4.3's sentences ([`capacity_line`]);
//! - [`PortPartyCaps`] — `mush_economy::PartyCapSource`: the port institutions
//!   (each vendor, the programme org and, since doc 20 cut SM.5, the licence
//!   issuer) accept programmatically. It confers **no
//!   money authority**: the accept still posts escrow under the org account's own
//!   debit authority and still refuses when the account is short.
//!
//! **One predicate both seams answer from** (IC7 R5): [`governed_hold`]. The gate's
//! `governed` and the provider's `plan` are both `governed_hold(..).is_some()`, so
//! `plan(..).is_some() == governed(..)` for every endpoint.

use std::collections::{BTreeMap, BTreeSet};
use std::sync::OnceLock;

use mush_core::{CanonicalId, ObjId, World};
use mush_economy::{CustodyRef, EconomyStore, PartyCap, PartyCapSource};
use mush_inventory::record::EndpointRef;
use mush_market::{
    CapacityPlan, CapacityProvider, CapacityReadError, CapacityRefusal, MarketId, Presence,
    VenueGate, VenueRefusal,
};
use mush_org::{OrgId, PrincipalId};
use serde::{Deserialize, Serialize};

use crate::definitions::GoodsTable;
use crate::definitions::content::LANE_PACK;
use crate::definitions::goods::{GOODS_JSON, goods_digest, goods_table};
use crate::definitions::logistics::{MASS_KG, VOLUME_L};
use crate::port::apply::room_by_key;
use crate::port::capacity::{
    self, Admission, Compartment, Load, compartment_for, format_m3, format_tonnes,
};
use crate::port::coop::{helm_of, name_of, port_name, trade_hulls};
use crate::port::def::{PortDef, room_key};
use crate::port::map::{PortMap, PortMapState};
use crate::port::readiness::report_ports;
use crate::port::ship::{Berth, HullView, berth_of, hold_vault, hull_of_room, hull_view};
use crate::store::TacsimStore;

/// The gate's refusal when the asker is not in the venue's port (`{port}`).
pub const NOT_IN_PORT: &str =
    "That market is {port}'s, and you are not in {port}. Nothing was charged.";
/// The asker is aboard a ship that is docked in the venue's port.
pub const STILL_ABOARD: &str = "You are aboard. Step ashore first (+ship/leave).";
/// The hull is under way (`{name}`, `{port}`).
pub const HOLD_UNDER_WAY: &str =
    "The {name} is under way, so its hold cannot load in {port}. Nothing was charged.";
/// A docked hull with a filed clearance (doc 18 cut IC14 row 23; lead ruling L19; owner
/// voice, cut IC14 O1): `{name}`, `{port}`. [`HOLD_UNDER_WAY`] stays for a hull under
/// way.
pub const HOLD_CLEARED: &str =
    "The {name} is cleared to sail, so its hold cannot load in {port}. Nothing was charged.";
/// A hull whose sailing papers do not read (doc 18 cut IC14 row 11; lead ruling L17;
/// owner voice, cut IC14 O1): treated as filed. `{name}`, `{port}`.
pub const HOLD_PAPERS_DARK: &str = "The {name}'s sailing papers cannot be read right now, so its hold cannot load in {port}. Nothing was charged.";
/// The hull is berthed at another port (`{name}`, `{other}`, `{port}`).
pub const HOLD_ELSEWHERE: &str = "The {name} is berthed at {other}, not {port}, so its hold cannot load here. Nothing was charged.";
/// The hull is at no berth (`{name}`, `{port}`).
pub const HOLD_NOT_HERE: &str =
    "The {name} is not berthed in {port}, so its hold cannot load here. Nothing was charged.";
/// The governed hold is not the asker's charter hull's.
pub const NOT_YOUR_CHARTER: &str =
    "That hold is not on your charter, so it cannot load here. Nothing was charged.";
/// **Doc 48 cut EX.1b**: a locker loads only at its own venue, and only its owner's (`{port}`).
pub const LOCKER_ELSEWHERE: &str =
    "That locker is not yours at {port}, so it cannot load here. Nothing was charged.";
/// A scrap vault trades or unloads only at its own port, for its owner (`{port}`, P2-TSW-2).
pub const SCRAP_ELSEWHERE: &str =
    "That scrap vault is not yours at {port}, so it cannot trade here. Nothing was charged.";
/// A facility's stores vault belongs only to the facility's own port (`{port}`, P2-TSW-2).
pub const STORES_ELSEWHERE: &str = "Those facility stores do not belong to {port}, so they cannot be used here. Nothing was charged.";
/// A container-backed vault does not belong to `{port}` (P2-TSW-2).
pub const CONTAINER_ELSEWHERE: &str =
    "That vault is not at {port}, so it cannot be used here. Nothing was charged.";
/// **Doc 48 cut EX.1b** (Q-48-49, doc 48b G-6): a venue no port authors trades only where it
/// stands, and the asker is not there (`{venue}`).
pub const NOT_AT_VENUE: &str =
    "The {venue} market trades where it stands, and you are not there. Nothing was charged.";
/// A venue no port authors and the game places nowhere (`{venue}`): it cannot trade.
pub const VENUE_UNPLACED: &str =
    "The {venue} market has no place to trade in, so it cannot trade. Nothing was charged.";
/// A port clerk's works/yard private supply ask delivers only into the order's escrow (`P2-TSW-32`).
pub const WORKS_PRIVATE_ASK_ESCROW_ONLY: &str = "A port clerk's works or yard supply listing delivers only into your order's escrow. Nothing was charged.";

/// The plan's schema version.
pub const HOLD_PLAN_VERSION: u8 = 1;

// ---- the one predicate ---------------------------------------------------------

/// **The programme hull whose hold `endpoint` is** (doc 18 cut IC8; IC7 R5): the vault
/// exists, its backing is `CustodyRef::SpatialInterior(space)`, and `space` is the
/// stowage of a programme hull ([`hull_of_room`]). `None` for every other endpoint —
/// a storefront, a player's own container vault, an interior vault on any other room.
#[must_use]
pub fn governed_hold(w: &World, endpoint: EndpointRef) -> Option<HullView<'_>> {
    let vault = w
        .module_state::<EconomyStore>()?
        .snapshot()
        .vault(endpoint.vault())?;
    let CustodyRef::SpatialInterior(space) = vault.backing else {
        return None;
    };
    let (view, _) = hull_of_room(w, space)?;
    (view.stowage() == Some(space)).then_some(view)
}

// ---- port resolution -----------------------------------------------------------

/// The lane's port entries as the readiness report resolves them, each with its map
/// when present.
pub(crate) fn ports(w: &World) -> Vec<(CanonicalId, &PortDef, Option<&PortMap>)> {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return Vec::new();
    };
    let Ok(lane) = CanonicalId::new(LANE_PACK) else {
        return Vec::new();
    };
    let (_, ports) = report_ports(store, w);
    ports
        .into_iter()
        .map(|(entry, def)| {
            let map = match store.port_map(&lane, &entry) {
                PortMapState::Present(map) => Some(map),
                PortMapState::Absent | PortMapState::Unreadable => None,
            };
            (entry, def, map)
        })
        .collect()
}

/// The port entry whose venue is `venue`.
pub(crate) fn port_of_venue<'a>(
    w: &'a World,
    venue: &MarketId,
) -> Option<(&'a PortDef, Option<&'a PortMap>)> {
    ports(w)
        .into_iter()
        .find(|(_, def, _)| def.venue.as_str() == venue.as_str())
        .map(|(_, def, map)| (def, map))
}

/// **The port's named rooms** (lead ruling L11): the gallery, every `rooms` value
/// except the staff `spine`, and the programme office. A hull's interior is not a
/// port room: trading is done at the counters (D-18-12). Doc 18 cut IC11: also the
/// rooms `+ship/order` is filed from when the hull is docked (Q-18-28).
pub(crate) fn port_rooms(w: &World, def: &PortDef) -> BTreeSet<ObjId> {
    let mut refs: Vec<&str> = vec![def.gallery.as_str()];
    refs.extend(
        def.rooms
            .iter()
            .filter(|(role, _)| role.as_str() != "spine")
            .map(|(_, reference)| reference.as_str()),
    );
    if let Some(programme) = &def.programme {
        refs.push(programme.office.as_str());
    }
    refs.into_iter()
        .filter_map(|reference| room_key(&def.area, reference).ok())
        .filter_map(|key| room_by_key(w, &key))
        .collect()
}

/// The hull's hold vault as an endpoint.
fn hold_of(w: &World, hull: ObjId) -> Option<EndpointRef> {
    let view = hull_view(w, hull)?;
    hold_vault(w, &view).map(EndpointRef)
}

fn refusal(line: String) -> VenueRefusal {
    VenueRefusal { line }
}

/// **The hull checks** both presences make on a governed hold (lead ruling L10): the
/// hull is the actor's (its title or live charter, cut IC13's `helm_of`), and it is docked at the port whose venue this
/// is, not cleared to sail, and not listed for sale (P2-TSW-3).
fn hull_admits(w: &World, actor: ObjId, def: &PortDef, hull: ObjId) -> Result<(), VenueRefusal> {
    // Doc 47 cut CO.9: a House's pilot flies her; only its officer trades her hold. Doc 48 cut
    // EX.1b: any hull whose hold they may trade, not only their first.
    if !trade_hulls(w, actor).contains(&hull) {
        return Err(refusal(NOT_YOUR_CHARTER.to_owned()));
    }
    hull_ready_at(w, Some(def.venue.as_str()), &port_name(def), hull)
}

/// **Whether `hull` is eligible to load/unload cargo at `port_venue`** (P2-TSW-3): sailing papers
/// readable, no pending clearance, not listed for sale, and docked at `port_venue` (or refused
/// with her real location when `port_venue` is `None`, i.e., a non-port venue — EXT-P2-10).
fn hull_ready_at(
    w: &World,
    port_venue: Option<&str>,
    place: &str,
    hull: ObjId,
) -> Result<(), VenueRefusal> {
    let name = name_of(w, hull);
    // Doc 18 cut IC9 (lead ruling L13): nothing may load into a hold whose passage is
    // filed — since cut IC14 (row 23) in its own words, `HOLD_CLEARED`; and (row 11)
    // papers that do not read are treated as filed, `HOLD_PAPERS_DARK`.
    if crate::port::voyage::voyage_dark(w, hull) {
        return Err(refusal(
            HOLD_PAPERS_DARK
                .replace("{name}", &name)
                .replace("{port}", place),
        ));
    }
    if crate::port::voyage::pending_of(w, hull).is_some() {
        return Err(refusal(
            HOLD_CLEARED
                .replace("{name}", &name)
                .replace("{port}", place),
        ));
    }
    if mush_market::asset_on_sale(w, hull) {
        return Err(refusal(MOVE_HULL_ON_SALE.replace("{name}", &name)));
    }
    hull_here_at(w, port_venue, place, hull)
}

/// **Whether `hull` is docked at `port_venue`** (or always refused with her real location when
/// `port_venue` is `None`, i.e., a non-port venue — EXT-P2-10).
fn hull_here_at(
    w: &World,
    port_venue: Option<&str>,
    place: &str,
    hull: ObjId,
) -> Result<(), VenueRefusal> {
    let name = name_of(w, hull);
    match berth_of(w, hull) {
        Berth::Docked { def: there, .. } if port_venue == Some(there.venue.as_str()) => Ok(()),
        Berth::Docked { def: there, .. } => Err(refusal(
            HOLD_ELSEWHERE
                .replace("{name}", &name)
                .replace("{other}", &port_name(there))
                .replace("{port}", place),
        )),
        Berth::UnderWay => Err(refusal(
            HOLD_UNDER_WAY
                .replace("{name}", &name)
                .replace("{port}", place),
        )),
        Berth::Elsewhere => Err(refusal(
            HOLD_NOT_HERE
                .replace("{name}", &name)
                .replace("{port}", place),
        )),
    }
}

/// **A lane institution's own agent at its own venue** (doc 48 cut EX.3; Q-48-9): the port's
/// stock clerk at its own port's venue, from the staff spine it stands in; a registered house
/// helm at the venue its floor names for its buys. Nobody else, and nowhere else: a player's
/// presence is unchanged, and the endpoint and capacity checks still apply.
#[must_use]
pub fn agent_admitted(w: &World, actor: ObjId, def: &PortDef) -> bool {
    let own_clerk = ports(w)
        .into_iter()
        .find(|(_, port, _)| port.venue == def.venue)
        .and_then(|(_, _, map)| map?.clerk.as_ref().map(|clerk| ObjId(clerk.thing)))
        == Some(actor);
    own_clerk
        || crate::port::pools::helm_buys_at(w, actor).is_some_and(|at| at == def.venue.as_str())
}

/// Whether `hull` is docked at `def`'s port.
fn docked_at(w: &World, hull: ObjId, def: &PortDef) -> bool {
    matches!(berth_of(w, hull), Berth::Docked { def: there, .. } if there.venue == def.venue)
}

/// **The hull a trade at a port delivers into** (doc 48 cut EX.1b; Q-48-49): among the hulls
/// whose hold the actor may trade (`hulls`, in id order, each with whether it is docked at this
/// port), the first docked here; failing that, the actor's helm hull (`helm`) wherever it lies,
/// so the gate can say why it cannot load.
#[must_use]
pub fn choose_hull(hulls: &[(ObjId, bool)], helm: Option<ObjId>) -> Option<ObjId> {
    hulls
        .iter()
        .find(|(_, docked)| *docked)
        .map(|(hull, _)| *hull)
        .or(helm)
}

/// **Where a venue no port authors stands** (doc 48 cut EX.1b): the launch deployment's
/// counter, its room. A station's or a site's venue gets its row here when one exists.
#[must_use]
pub fn venue_room(w: &World, venue: &MarketId) -> Option<ObjId> {
    let launch = w.module_state::<crate::launch::registration::LaunchService>()?;
    let counter = &launch.0.deployment().venue;
    (&counter.name == venue).then_some(counter.room)
}

/// **The location gate of a venue no port authors** (doc 48 cut EX.1b): admitted only when
/// the asker stands in the venue's room, present in person. A venue the game places nowhere
/// refuses.
fn placed_admit(
    w: &World,
    actor: ObjId,
    venue: &MarketId,
    presence: Presence,
) -> Result<(), VenueRefusal> {
    let Some(room) = venue_room(w, venue) else {
        return Err(refusal(VENUE_UNPLACED.replace("{venue}", venue.as_str())));
    };
    let here = w.get(actor).and_then(|o| o.location);
    if presence != Presence::Here || here != Some(room) {
        return Err(refusal(NOT_AT_VENUE.replace("{venue}", venue.as_str())));
    }
    Ok(())
}

/// Walk `obj`'s location chain (bounded, cycle-safe) to its enclosing [`mush_core::ObjKind::Room`].
fn enclosing_room(w: &World, start: ObjId) -> Option<ObjId> {
    let mut cur = start;
    let mut seen = BTreeSet::new();
    for _ in 0..16 {
        if !seen.insert(cur) {
            return None;
        }
        let obj = w.get(cur)?;
        if obj.kind == mush_core::ObjKind::Room {
            return Some(cur);
        }
        cur = obj.location?;
    }
    None
}

/// The port that owns `room`, covering public port rooms, staff spines, authored facility
/// rooms (`refinery`, `works`, `yard`, `workshop`, `medical`), and neighborhood `RoomGeo`.
pub(crate) fn port_of_room(w: &World, room: ObjId) -> Option<&PortDef> {
    let geo_pack = w
        .module_state::<mush_atlas::AtlasState>()
        .and_then(|atlas| atlas.records.roomgeo.get(&room))
        .map(|geo| geo.neighborhood.pack.as_str());
    for (entry, def, _) in ports(w) {
        if port_rooms(w, def).contains(&room) {
            return Some(def);
        }
        if let Some(spine) = def
            .rooms
            .iter()
            .find(|(role, _)| role.as_str() == "spine")
            .and_then(|(_, r)| room_key(&def.area, r.as_str()).ok())
            .and_then(|k| room_by_key(w, &k))
            && spine == room
        {
            return Some(def);
        }
        for block in ["refinery", "works", "yard"] {
            if crate::port::plant::block_room(w, &entry, def, block)
                .ok()
                .flatten()
                == Some(room)
            {
                return Some(def);
            }
        }
        if crate::port::workshop::room(w, &entry, def).ok().flatten() == Some(room)
            || crate::port::medical::room(w, &entry, def).ok().flatten() == Some(room)
        {
            return Some(def);
        }
        if geo_pack == Some(def.area.as_str()) {
            return Some(def);
        }
    }
    None
}

/// The venue of the port that owns `room` ([`port_of_room`]).
fn room_port_venue(w: &World, room: ObjId) -> Option<String> {
    port_of_room(w, room).map(|def| def.venue.as_str().to_owned())
}

/// The facility object backed by `vault` when `vault` is a facility's stores vault.
pub(crate) fn facility_of_vault(w: &World, vault: mush_economy::VaultId) -> Option<ObjId> {
    let record = w.module_state::<EconomyStore>()?.snapshot().vault(vault)?;
    let CustodyRef::Container(obj) = record.backing else {
        return None;
    };
    w.module_state::<mush_industry::IndustryStore>()?
        .facility(obj)
        .map(|_| obj)
}

/// The port venue where `facility_obj` resides, if any.
pub(crate) fn facility_venue(w: &World, facility_obj: ObjId) -> Option<String> {
    enclosing_room(w, facility_obj).and_then(|room| room_port_venue(w, room))
}

/// The port venue bound to a vendor storefront, seized-goods authority vault, or surface site
/// vault, if `vault` is one.
fn vendor_or_site_vault_venue(w: &World, vault: mush_economy::VaultId) -> Option<String> {
    for (_, def, map) in ports(w) {
        let Some(map) = map else {
            continue;
        };
        if map.vendors.values().any(|row| row.vault == vault.0) {
            return Some(def.venue.as_str().to_owned());
        }
        if map.site.as_ref().is_some_and(|site| {
            site.spoil_vault == Some(vault.0) || site.vaults.values().any(|&v| v == vault.0)
        }) {
            return Some(def.venue.as_str().to_owned());
        }
    }
    w.module_state::<mush_market::MarketStore>()?
        .vendors()
        .find(|v| v.vault == vault)
        .map(|v| v.market.as_str().to_owned())
}

/// **Fail-closed venue locality for every `CustodyRef::Container` vault** (P2-TSW-2, EXT-P2-10):
/// enforced identically in [`PortVenueGate::admit`] (`actor = Some`) and
/// [`PortVenueGate::receives_at`] (`actor = None`), and transitively in [`PortMovePolicy`].
fn check_container_vault(
    w: &World,
    actor: Option<ObjId>,
    venue: &MarketId,
    endpoint: EndpointRef,
    place: &str,
) -> Result<(), VenueRefusal> {
    let vault = endpoint.vault();
    if crate::port::works::is_works_escrow(w, vault) {
        let allowed = match actor {
            Some(who) => crate::port::works::escrow_buy_allowed(w, who, venue, vault),
            None => crate::port::works::escrow_buy_allowed_at_venue(w, venue, vault),
        };
        if !allowed {
            return Err(refusal(MOVE_WORKS_ESCROW.to_owned()));
        }
        return Ok(());
    }
    if crate::port::bay_work::scrap::is_scrap_vault(w, vault) {
        let Some(who) = actor else {
            return Err(refusal(MOVE_INTO_SCRAP.to_owned()));
        };
        if crate::port::bay_work::scrap::scrap_vault_owner(w, vault, venue.as_str()) != Some(who) {
            return Err(refusal(SCRAP_ELSEWHERE.replace("{port}", place)));
        }
        return Ok(());
    }
    if crate::port::locker::is_locker(w, endpoint) {
        let allowed = match actor {
            Some(who) => crate::port::locker::locker_of(w, who, venue)
                .is_some_and(|locker| locker.vault == vault.0),
            None => w.module_state::<TacsimStore>().is_some_and(|store| {
                store
                    .lockers
                    .values()
                    .any(|l| l.vault == vault.0 && l.venue.as_str() == venue.as_str())
            }),
        };
        if !allowed {
            return Err(refusal(LOCKER_ELSEWHERE.replace("{port}", place)));
        }
        return Ok(());
    }
    let Some(record) = w
        .module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().vault(vault))
    else {
        return Ok(());
    };
    let CustodyRef::Container(container) = record.backing else {
        return Ok(());
    };
    if w.module_state::<mush_industry::IndustryStore>()
        .is_some_and(|store| store.facility(container).is_some())
    {
        if facility_venue(w, container).as_deref() != Some(venue.as_str()) {
            return Err(refusal(STORES_ELSEWHERE.replace("{port}", place)));
        }
        if mush_market::asset_on_sale(w, container) {
            return Err(refusal(
                MOVE_FACILITY_ON_SALE.replace("{name}", &name_of(w, container)),
            ));
        }
        return Ok(());
    }
    if let Some(bound_venue) = vendor_or_site_vault_venue(w, vault) {
        if bound_venue.as_str() != venue.as_str() {
            return Err(refusal(CONTAINER_ELSEWHERE.replace("{port}", place)));
        }
        return Ok(());
    }
    let at_venue = enclosing_room(w, container).is_some_and(|room| {
        room_port_venue(w, room).as_deref() == Some(venue.as_str())
            || venue_room(w, venue) == Some(room)
    });
    if !at_venue {
        return Err(refusal(CONTAINER_ELSEWHERE.replace("{port}", place)));
    }
    Ok(())
}

/// Whether `actor` holds an unactivated, unexpired quote at `venue` on a port-vendor private ask
/// (the clerk-posted works/yard supply asks from `crate::port::pools::board::list_for`,
/// `P2-TSW-32`).
fn has_unactivated_works_private_quote(w: &World, actor: ObjId, venue: &MarketId) -> bool {
    let Some(market) = w.module_state::<mush_market::MarketStore>() else {
        return false;
    };
    let now = w.now();
    let buyer = PrincipalId::Object(actor);
    market.quotes_of_buyer(&buyer).any(|q| {
        q.market == *venue
            && !q.activated
            && q.contract.is_none()
            && q.settled.is_none()
            && now < q.expires.at
            && market.listing(q.listing).is_some_and(|l| {
                l.private_to.as_ref() == Some(&buyer)
                    && !l.source.is_wanted()
                    && PortVenueGate.port_seller(w, &l.market, &l.seller)
            })
    })
}

// ---- the venue gate ------------------------------------------------------------

/// **The port presence gate** (doc 18 §4.3 "Presence", D-18-12; lead rulings L10,
/// L11). Total and world-only.
#[derive(Debug)]
pub struct PortVenueGate;

impl VenueGate for PortVenueGate {
    fn venue_of_room(&self, w: &World, room: ObjId) -> Option<MarketId> {
        ports(w)
            .into_iter()
            .find(|(_, def, _)| port_rooms(w, def).contains(&room))
            .and_then(|(_, def, _)| MarketId::new(def.venue.as_str()))
    }

    fn remote_board(
        &self,
        w: &World,
        venue: &MarketId,
        good: Option<&mush_economy::CatalogRef>,
    ) -> Option<Vec<String>> {
        let (def, _) = port_of_venue(w, venue)?;
        Some(crate::port::bulletin::board_lines(
            w,
            def,
            good.map(|good| good.code.as_str()),
        ))
    }

    fn endpoint_for(
        &self,
        w: &World,
        actor: ObjId,
        venue: &MarketId,
        presence: Presence,
    ) -> Option<EndpointRef> {
        let (def, _) = port_of_venue(w, venue)?;
        let hulls = trade_hulls(w, actor);
        match presence {
            // Doc 48 cut EX.1b (Q-48-49): chosen by presence, the hull docked at this port
            // whose hold they may trade; failing that, L10's helm hull wherever it lies, so
            // `admit` says why it may not load, in the gate's own words.
            Presence::Here => {
                let here: Vec<(ObjId, bool)> = hulls
                    .iter()
                    .map(|hull| (*hull, docked_at(w, *hull, def)))
                    .collect();
                let helm = helm_of(w, actor)
                    .map(|helm| helm.hull)
                    .filter(|hull| hulls.contains(hull));
                if let Some(hull) = choose_hull(&here, None) {
                    return hold_of(w, hull);
                }
                // Doc 48 cut EX.1b: no hold of theirs docked here, so their locker at this
                // venue when it is open; else the helm hull, so `admit` says why.
                if let Some(locker) = crate::port::locker::locker_of(w, actor, venue) {
                    return Some(EndpointRef(mush_economy::VaultId(locker.vault)));
                }
                helm.and_then(|hull| hold_of(w, hull))
            }
            Presence::Ship(hull) => hulls.contains(&hull).then(|| hold_of(w, hull)).flatten(),
        }
    }

    fn admit(
        &self,
        w: &World,
        actor: ObjId,
        venue: &MarketId,
        endpoint: Option<EndpointRef>,
        presence: Presence,
    ) -> Result<(), VenueRefusal> {
        let port = port_of_venue(w, venue).map(|(def, _)| def);
        match port {
            Some(def) => {
                if presence == Presence::Here {
                    let room = w.get(actor).and_then(|o| o.location);
                    let here = room.and_then(|room| self.venue_of_room(w, room));
                    // Doc 48 cut EX.3 (the lead's ruling): a scrap vault's owner sells from it at
                    // its venue wherever they stand, offline included.
                    let scrap_owner = endpoint.is_some_and(|endpoint| {
                        crate::port::bay_work::scrap::scrap_vault_owner(
                            w,
                            endpoint.vault(),
                            def.venue.as_str(),
                        ) == Some(actor)
                    });
                    if here.as_ref() != Some(venue)
                        && !agent_admitted(w, actor, def)
                        && !scrap_owner
                    {
                        let aboard = room
                            .and_then(|room| hull_of_room(w, room))
                            .is_some_and(|(view, _)| docked_at(w, view.hull(), def));
                        return Err(refusal(if aboard {
                            STILL_ABOARD.to_owned()
                        } else {
                            NOT_IN_PORT.replace("{port}", &port_name(def))
                        }));
                    }
                }
            }
            None => {
                // Doc 48 cut EX.1b (Q-48-49, doc 48b G-6): a venue no port authors no longer fails
                // open. It trades only where the game places it, under the asker's own presence.
                placed_admit(w, actor, venue, presence)?;
            }
        }
        // P2-TSW-2 / EXT-P2-10: enforce fail-closed locality for every container-backed vault
        // (works escrows, scrap vaults, lockers, facility stores, storefronts, and any other
        // container vault) on both port and placed non-port venues.
        let place_name = port.map_or_else(|| venue.as_str().to_owned(), port_name);
        if let Some(endpoint) = endpoint {
            check_container_vault(w, Some(actor), venue, endpoint, &place_name)?;
            // P2-TSW-32: clerk-posted works/yard private asks may only deliver into a works/yard
            // escrow, never into a hull hold or personal locker for same-port resale.
            if !crate::port::works::is_works_escrow(w, endpoint.vault())
                && has_unactivated_works_private_quote(w, actor, venue)
            {
                return Err(refusal(WORKS_PRIVATE_ASK_ESCROW_ONLY.to_owned()));
            }
        }
        match (endpoint, presence) {
            (Some(endpoint), _) => match governed_hold(w, endpoint) {
                Some(view) => match port {
                    Some(def) => hull_admits(w, actor, def, view.hull()),
                    None => {
                        if !trade_hulls(w, actor).contains(&view.hull()) {
                            return Err(refusal(NOT_YOUR_CHARTER.to_owned()));
                        }
                        hull_ready_at(w, None, venue.as_str(), view.hull())
                    }
                },
                // An ungoverned endpoint that passed container locality is the market's own rules'
                // to judge.
                None => Ok(()),
            },
            (None, Presence::Ship(hull)) => match port {
                Some(def) => hull_admits(w, actor, def, hull),
                None => Err(refusal(NOT_AT_VENUE.replace("{venue}", venue.as_str()))),
            },
            (None, Presence::Here) => Ok(()),
        }
    }

    /// Doc 48e (exchange G11; 48d H-01; P2-TSW-2; P2-TSW-3): a governed hold takes delivery only
    /// while her hull is docked at the venue's port, not cleared to sail, not papers-dark, and not
    /// listed for sale; every container-backed vault (works escrows, scrap vaults, lockers,
    /// facility stores, storefronts, and any other container) enforces fail-closed venue locality.
    fn receives_at(
        &self,
        w: &World,
        venue: &MarketId,
        endpoint: EndpointRef,
    ) -> Result<(), VenueRefusal> {
        let port = port_of_venue(w, venue).map(|(def, _)| def);
        let place = port.map_or_else(|| venue.as_str().to_owned(), port_name);
        check_container_vault(w, None, venue, endpoint, &place)?;
        let Some(view) = governed_hold(w, endpoint) else {
            return Ok(());
        };
        match port {
            Some(def) => hull_ready_at(w, Some(def.venue.as_str()), &place, view.hull()),
            None => hull_ready_at(w, None, venue.as_str(), view.hull()),
        }
    }

    fn governed(&self, w: &World, endpoint: EndpointRef) -> bool {
        governed_hold(w, endpoint).is_some()
    }

    fn port_seller(&self, w: &World, venue: &MarketId, seller: &PrincipalId) -> bool {
        let PrincipalId::Organization(org) = seller else {
            return false;
        };
        port_of_venue(w, venue)
            .and_then(|(_, map)| map)
            .is_some_and(|map| vendor_orgs(map).contains(org))
            // Doc 50 unit LW.5: the enforcing authority sells its seized goods at its port.
            || crate::port::seized::sells_at(w, venue, *org)
    }

    /// Doc 39 cut IN.11: a part sells as its lots (the inventory's `PartGoods`, read here too).
    fn indivisible(&self, commodity: &CanonicalId) -> bool {
        crate::port_tick::is_part(commodity)
    }

    /// **A port house's bid takes no worn part** (doc 48 unit PL.8, Q-48-29 as doc 48b G-9
    /// corrects it): a damaged part goes to scrap. A part lot's grade is its condition where a
    /// strip or a scrap mints it ([`crate::hardware::bay::WORN_GRADE`] for a damaged or jammed
    /// part, `INTACT_GRADE` for an intact one); a made part mints new, at the works' grade. The
    /// market reads no part's provenance, so the grade is what it asks about. A hot part is held
    /// under its claim (`bay_work::act::hot_holder`), and a fitted one is consumed, so neither
    /// is a lot a sale can take.
    fn house_takes(&self, commodity: &CanonicalId, grade: u8) -> bool {
        !(crate::port_tick::is_part(commodity) && grade == crate::hardware::bay::WORN_GRADE)
    }

    /// Doc 18 cut IC14 row 52 (§4.3; Q-18-47): who signs for the vendor whose org is `seller` in
    /// a sale of `good` (`crate::port::shops::signatory_of`), by name.
    fn signatory(
        &self,
        w: &World,
        market: &MarketId,
        seller: &PrincipalId,
        good: &mush_economy::CatalogRef,
    ) -> Option<String> {
        let PrincipalId::Organization(org) = seller else {
            return None;
        };
        let (def, map) = port_of_venue(w, market)?;
        let map = map?;
        let id = map
            .vendors
            .keys()
            .find(|id| map.orgs.get(*id).is_some_and(|o| OrgId(o.org) == *org))?;
        let signs = crate::port::shops::signatory_of(w, def, map, id, good.code.as_str())?;
        w.get(signs).map(|o| o.name.clone())
    }

    fn shop_takes(
        &self,
        w: &World,
        venue: &MarketId,
        shop: &str,
        good: &mush_economy::CatalogRef,
    ) -> bool {
        port_of_venue(w, venue)
            .and_then(|(def, _)| crate::port::shops::shop_of(def, good.code.as_str()))
            .is_some_and(|dealer| dealer.id.as_str() == shop)
    }

    fn own_list(&self, w: &World, venue: &MarketId, good: &mush_economy::CatalogRef) -> bool {
        port_of_venue(w, venue)
            .and_then(|(def, _)| crate::port::shops::shop_of(def, good.code.as_str()))
            .is_some_and(|dealer| dealer.own_list)
    }

    fn shops_line(&self, w: &World, venue: &MarketId) -> Option<String> {
        let (def, map) = port_of_venue(w, venue)?;
        crate::port::shops::shops_line(w, def, map)
    }
}

/// The orgs a port map records as **vendors** (part e).
fn vendor_orgs(map: &PortMap) -> BTreeSet<OrgId> {
    map.vendors
        .keys()
        .filter_map(|id| map.orgs.get(id))
        .map(|row| OrgId(row.org))
        .collect()
}

// ---- the party-cap source ------------------------------------------------------

/// **The port institutions' programmatic acceptance** (doc 18 §4.1/§4.7, Q-18-10;
/// cut IC7's seam; lead ruling L13): `PartyCap::Accept` for an org whose port def row carries
/// the `acceptor` role (doc 48 cut EX.3, Q-48-9: the fixed list of vendors, the programme's
/// Trust, the licence's issuer and the workshop and recovery operators became data), and for
/// nothing else. It confers **no money authority**: the
/// accept still runs `accept_core`, still posts escrow under the org account's own
/// debit authority, and still refuses when the account is short.
#[derive(Debug)]
pub struct PortPartyCaps;

impl PartyCapSource for PortPartyCaps {
    fn has_cap(&self, w: &World, principal: &PrincipalId, cap: PartyCap) -> bool {
        match cap {
            PartyCap::Accept => {}
        }
        if let PrincipalId::Object(npc) = principal {
            return crate::port::passenger::economy::may_accept(w, *npc);
        }
        let PrincipalId::Organization(org) = principal else {
            return false;
        };
        // Doc 48 cut EX.3 (Q-48-9): the acceptors are data, a role row on the port's org.
        ports(w).into_iter().any(|(_, def, map)| {
            map.is_some_and(|map| {
                def.orgs.iter().any(|row| {
                    row.roles.contains(&crate::port::def::OrgRole::Acceptor)
                        && map
                            .orgs
                            .get(&row.id)
                            .is_some_and(|made| OrgId(made.org) == *org)
                })
            })
        })
    }
}

// ---- the capacity provider -----------------------------------------------------

/// **One compartment in a hold plan.**
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PlanCompartment {
    /// The stowage id (`cargo`, `propellant`, `provisions`).
    pub id: CanonicalId,
    /// The stowage tags it accepts.
    pub accepts: BTreeSet<CanonicalId>,
    /// Measure → limit.
    pub limits: BTreeMap<CanonicalId, u64>,
}

/// **A hull hold's capacity plan** (doc 18 cut IC8, lead ruling L12): the hull's
/// `logistics.stowage` as compartments, and the lowercase hex digest of the
/// compiled-in goods table the plan was made against — **no goods rows**. The Draw
/// prepare checks against it with no World (IC7 L3); a plan made by one binary and
/// checked by another whose goods table differs fails closed (`Unreadable`) instead of
/// mis-measuring.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct HoldPlan {
    /// [`HOLD_PLAN_VERSION`].
    pub v: u8,
    /// `goods_digest(GOODS_JSON)`, lowercase hex.
    pub goods: String,
    /// The compartments, in stowage order.
    pub compartments: Vec<PlanCompartment>,
}

/// The compiled-in goods table and its digest, loaded once (a failure is cached as
/// `None`, and every check then reads `Unreadable`).
pub(crate) fn compiled_goods() -> Option<&'static (String, GoodsTable)> {
    static GOODS: OnceLock<Option<(String, GoodsTable)>> = OnceLock::new();
    GOODS
        .get_or_init(|| {
            let table = goods_table().ok()?;
            let digest = goods_digest(GOODS_JSON).ok()?;
            Some((digest.to_hex(), table))
        })
        .as_ref()
}

/// **The hold plan of `view`**, or `None` when the goods table does not load —
/// and, since doc 20 cut SM.3a (reviewer F6), for a hull whose unit record boot
/// held (`HullView::unit_held`): every capacity check then reads `Unreadable`
/// (the existing dark path), never a standard Dray's hold.
#[must_use]
pub fn hold_plan(view: &HullView<'_>) -> Option<HoldPlan> {
    if view.unit_held {
        return None;
    }
    stowage_plan(view.logistics)
}

/// **The plan of any unit's stowage block** (doc 18 cut IC8's `plan_of`, generalised by doc 20
/// cut SM.8 — the brief's lead ruling 4, decision R12): a hull's hold or a rig's hopper alike,
/// so a hopper and a Dray-P hold refuse an overfill identically through [`plan_check`]. **Not
/// the sale predicate**: [`PortCapacity::plan`] still answers only where [`governed_hold`]
/// does, so the market never plans a hopper and a hopper is never a sale source (D-20-10).
/// `None` when the compiled goods table does not load.
#[must_use]
pub(crate) fn stowage_plan(logistics: &crate::definitions::LogisticsDef) -> Option<HoldPlan> {
    let (digest, _) = compiled_goods()?;
    Some(HoldPlan {
        v: HOLD_PLAN_VERSION,
        goods: digest.clone(),
        compartments: logistics
            .stowage
            .iter()
            .map(|(id, def)| PlanCompartment {
                id: id.clone(),
                accepts: def.accepts.clone(),
                limits: def.limits.clone(),
            })
            .collect(),
    })
}

/// **The hull hold capacity provider** (doc 18 §4.3 "The capacity function"; cut
/// IC8). `plan` answers exactly where [`governed_hold`] does.
#[derive(Debug)]
pub struct PortCapacity;

impl CapacityProvider for PortCapacity {
    fn plan(&self, w: &World, endpoint: EndpointRef) -> Option<CapacityPlan> {
        // Doc 48 cut EX.1b (Q-48-49, doc 48b G-6): a venue locker is capacity-bound, never free
        // storage; it is not a governed hold (no hull's checks apply), but it has a plan.
        if crate::port::locker::is_locker(w, endpoint) {
            let value = crate::port::locker::locker_plan()
                .and_then(|plan| serde_json::to_value(plan).ok())
                .unwrap_or(serde_json::Value::Null);
            return Some(CapacityPlan(value));
        }
        let view = governed_hold(w, endpoint)?;
        // A plan that will not form is still a governed endpoint: an unreadable plan
        // refuses at the check (never an ungoverned answer for a hull's hold).
        let value = hold_plan(&view)
            .and_then(|plan| serde_json::to_value(plan).ok())
            .unwrap_or(serde_json::Value::Null);
        Some(CapacityPlan(value))
    }

    fn check(
        &self,
        plan: &CapacityPlan,
        commodity: &CanonicalId,
        quantity: u64,
        read_pool: &mut dyn FnMut(&CanonicalId) -> Result<u64, CapacityReadError>,
    ) -> Result<(), CapacityRefusal> {
        let plan: HoldPlan =
            serde_json::from_value(plan.0.clone()).map_err(|_| CapacityRefusal::Unreadable)?;
        plan_check(&plan, commodity, quantity, read_pool)
    }
}

/// `@inv/move` with nowhere to stand: no venue here.
pub const MOVE_NOT_AT_VENUE: &str =
    "You move goods between your stores only where you stand in a port.";
/// `@inv/move` out of a chartered hold, and `stays_aboard` of `port.trade`.
pub const MOVE_CHARTER_CARGO: &str = "Cargo on a Co-op charter is sold from the ship, so the Co-op gets its share. It cannot go into a locker.";
/// `@salvage/recover` with nowhere to stand: no venue here (Q-53-37).
pub const RECOVER_NOT_AT_VENUE: &str = "The cargo of a lost ship comes in at a port. Go to the one where your hold or your locker is to take it.";
/// `@salvage/recover` out of a chartered hold: `{name}`, the hull (Q-53-37).
pub const RECOVER_CHARTER_CARGO: &str = "{name} flies under a charter of the Co-op, so her cargo stays with her: the Co-op has its share when it is sold from her hold.";
/// `@inv/move` into a hold whose hull is for sale: `{name}`.
pub const MOVE_HULL_ON_SALE: &str = "{name} is for sale, so nothing goes into her hold.";
/// `@inv/move` or market delivery into a facility's stores while the facility is for sale:
/// `{name}` (P2-TSW-2).
pub const MOVE_FACILITY_ON_SALE: &str = "{name} is for sale, so nothing goes into its stores.";
/// `@inv/move` into a scrap vault.
pub const MOVE_INTO_SCRAP: &str = "A scrap vault takes only what the yard scraps.";
/// `@inv/move` or direct market access touching a works/yard escrow vault (CRIT-20).
pub const MOVE_WORKS_ESCROW: &str = "A works or yard order escrow is moved only by the facility.";

/// **The ports' rule for a player's `@inv/move`** (doc 48e, exchange G7; 48d C-03). D-18-37 left a
/// move's locality to P-H while a pilot held one vault; EX.1b's lockers and EX.3's scrap vaults
/// gave players more, so a move between them is now judged here:
///
/// - **Where they stand.** The player stands in a port, and both vaults are admitted there by the
///   venue gate (`PortVenueGate::admit`): a hold docked at that port that they may trade from, or
///   their own locker there. Two lockers at two ports are two places.
/// - **Charter cargo stays aboard.** Nothing leaves a chartered hold for another vault, so a sale
///   of it pays the Co-op's share (Q-48-56).
/// - **A hull for sale takes nothing** into her hold after she was listed.
/// - **A scrap vault takes only the yard's scrap.**
///
/// The destination's room is the inventory's own check, inside the prepare (`PortCapacity`).
#[derive(Clone, Copy, Debug, Default)]
pub struct PortMovePolicy;

impl mush_inventory::MovePolicy for PortMovePolicy {
    fn admit(
        &self,
        w: &World,
        actor: ObjId,
        from: EndpointRef,
        to: EndpointRef,
    ) -> Result<(), String> {
        if from == to {
            return Ok(());
        }
        if crate::port::works::is_works_escrow(w, from.vault())
            || crate::port::works::is_works_escrow(w, to.vault())
        {
            return Err(MOVE_WORKS_ESCROW.to_owned());
        }
        let venue = venue_where(w, actor).ok_or_else(|| MOVE_NOT_AT_VENUE.to_owned())?;
        for endpoint in [from, to] {
            PortVenueGate
                .admit(w, actor, &venue, Some(endpoint), Presence::Here)
                .map_err(|refusal| refusal.line)?;
        }
        if crate::port::proceeds::is_chartered_hold(w, from) {
            return Err(MOVE_CHARTER_CARGO.to_owned());
        }
        takes_goods(w, to)
    }

    /// Doc 53c, Q-53-37: the cargo of a lost ship comes in wherever she drifts, but only into a vault
    /// that a move could fill where the player stands, and never past the Co-op's share.
    fn admit_recovery(
        &self,
        w: &World,
        actor: ObjId,
        from: EndpointRef,
        to: EndpointRef,
    ) -> Result<(), String> {
        check_charter_cargo(w, from)?;
        if crate::port::works::is_works_escrow(w, to.vault()) {
            return Err(MOVE_WORKS_ESCROW.to_owned());
        }
        let venue = venue_where(w, actor).ok_or_else(|| RECOVER_NOT_AT_VENUE.to_owned())?;
        PortVenueGate
            .admit(w, actor, &venue, Some(to), Presence::Here)
            .map_err(|refusal| refusal.line)?;
        takes_goods(w, to)
    }
}

/// The venue where `actor` stands.
fn venue_where(w: &World, actor: ObjId) -> Option<MarketId> {
    PortVenueGate.venue_of_room(w, w.get(actor)?.location?)
}

/// The name of the ship whose hold `from` is, when the Co-op has a share in what lies in it.
fn chartered_ship_of(w: &World, from: EndpointRef) -> Option<String> {
    let hold = governed_hold(w, from).filter(|_| crate::port::proceeds::is_chartered_hold(w, from));
    hold.map(|view| name_of(w, view.hull()))
}

/// That the Co-op has no share in the cargo of a lost ship at `from` (Q-53-37).
pub(crate) fn check_charter_cargo(w: &World, from: EndpointRef) -> Result<(), String> {
    chartered_ship_of(w, from).map_or(Ok(()), |name| {
        Err(RECOVER_CHARTER_CARGO.replace("{name}", &name))
    })
}

/// That a player may put goods into `to`: nothing it belongs to is for sale, and it is no scrap vault.
fn takes_goods(w: &World, to: EndpointRef) -> Result<(), String> {
    if let Some(view) = governed_hold(w, to)
        && mush_market::asset_on_sale(w, view.hull())
    {
        return Err(MOVE_HULL_ON_SALE.replace("{name}", &name_of(w, view.hull())));
    }
    if let Some(facility) = facility_of_vault(w, to.vault())
        && mush_market::asset_on_sale(w, facility)
    {
        return Err(MOVE_FACILITY_ON_SALE.replace("{name}", &name_of(w, facility)));
    }
    if crate::port::bay_work::scrap::is_scrap_vault(w, to.vault()) {
        return Err(MOVE_INTO_SCRAP.to_owned());
    }
    Ok(())
}

/// **The hold's room for a lot dissolving into its pool** (doc 36a P2-4): `@inv/dissolve`
/// consults the rule the market's draw and the bay's mint consult, through the inventory's own
/// seam (`mush-inventory` has no edge to this crate; the composition root wires it).
impl mush_inventory::PoolCapacity for PortCapacity {
    fn plan(&self, w: &World, endpoint: EndpointRef) -> Option<serde_json::Value> {
        CapacityProvider::plan(self, w, endpoint).map(|plan| plan.0)
    }

    fn check(
        &self,
        plan: &serde_json::Value,
        commodity: &CanonicalId,
        quantity: u64,
        read_pool: &mut dyn FnMut(&CanonicalId) -> Result<u64, mush_inventory::PoolReadFailed>,
    ) -> Result<(), String> {
        let plan = CapacityPlan(plan.clone());
        let mut read = |good: &CanonicalId| read_pool(good).map_err(|_| CapacityReadError);
        match CapacityProvider::check(self, &plan, commodity, quantity, &mut read) {
            Ok(()) => Ok(()),
            Err(CapacityRefusal::Refused { line, .. }) => Err(line),
            Err(CapacityRefusal::Unreadable) => Err("The hold's room cannot be read.".to_owned()),
        }
    }
}

/// **A plan's compartments as the capacity function reads them** (doc 20 cut SM.8): the plan's
/// own compartments, in stowage order.
#[must_use]
pub(crate) fn plan_compartments(plan: &HoldPlan) -> Vec<Compartment> {
    plan.compartments
        .iter()
        .map(|c| Compartment {
            id: c.id.clone(),
            accepts: c.accepts.clone(),
            limits: c.limits.clone(),
        })
        .collect()
}

/// **The goods table a plan was made against** (doc 20 cut SM.8; the brief's decision R16): the
/// compiled-in table, `None` when it does not load **or** its digest differs from the plan's —
/// the IC8 fail-closed rule in one place, so a check, the unload's preview, its prepare and its
/// finish all weigh with one table.
#[must_use]
pub(crate) fn plan_goods(plan: &HoldPlan) -> Option<&'static GoodsTable> {
    if plan.v != HOLD_PLAN_VERSION {
        return None;
    }
    let (digest, goods) = compiled_goods()?;
    (*digest == plan.goods).then_some(goods)
}

/// **The capacity check over a plan** (doc 18 cut IC8's `PortCapacity::check` body, factored by
/// doc 20 cut SM.8 so any stowage block's plan — [`stowage_plan`] — is checked by the one rule):
/// the plan's goods table ([`plan_goods`]; `Unreadable` without it), the one compartment the
/// good stows in (else "has no place aboard"), every good that compartment accepts read through
/// `read_pool` (an unreadable pool refuses, never 0), then `capacity::admits` and §4.3's
/// sentence ([`capacity_line`]). The market's answers are byte-unchanged.
///
/// # Errors
///
/// [`CapacityRefusal`], as above.
pub(crate) fn plan_check(
    plan: &HoldPlan,
    commodity: &CanonicalId,
    quantity: u64,
    read_pool: &mut dyn FnMut(&CanonicalId) -> Result<u64, CapacityReadError>,
) -> Result<(), CapacityRefusal> {
    let Some(goods) = plan_goods(plan) else {
        return Err(CapacityRefusal::Unreadable);
    };
    let compartments = plan_compartments(plan);
    let no_place = || CapacityRefusal::Refused {
        fits: 0,
        line: format!("{} has no place aboard.", label_of(goods, commodity)),
    };
    let Some(compartment) = compartment_for(goods, &compartments, commodity) else {
        return Err(no_place());
    };
    // Every good the compartment accepts, read; an unreadable pool refuses, never 0.
    let mut contents: BTreeMap<CanonicalId, u64> = BTreeMap::new();
    for good in goods
        .goods
        .iter()
        .filter(|good| compartment.accepts.contains(&good.stowage))
    {
        let held = read_pool(&good.id).map_err(|CapacityReadError| CapacityRefusal::Unreadable)?;
        if held > 0 {
            contents.insert(good.id.clone(), held);
        }
    }
    match capacity::admits(goods, &compartment, &contents, (commodity, quantity)) {
        Admission::Admitted(_) => Ok(()),
        Admission::Refused(refused) => {
            let mut with = contents;
            let slot = with.entry(commodity.clone()).or_insert(0);
            *slot = slot.saturating_add(quantity);
            let Ok(after) = capacity::load(goods, &compartment, &with) else {
                return Err(no_place());
            };
            Err(CapacityRefusal::Refused {
                fits: refused.fits,
                line: capacity_line(goods, &compartment, commodity, quantity, &refused, &after),
            })
        }
        Admission::Error(_) => Err(no_place()),
    }
}

/// A good's label, else its id.
fn label_of(goods: &GoodsTable, good: &CanonicalId) -> String {
    goods
        .good(good)
        .map_or_else(|| good.to_string(), |row| row.label.clone())
}

/// One measure's figure in a measure map, by the measure's id text.
fn figure(map: &BTreeMap<CanonicalId, u64>, measure: &str) -> Option<u64> {
    map.iter()
        .find(|(id, _)| id.as_str() == measure)
        .map(|(_, value)| *value)
}

/// A limit in whole tonnes.
fn limit_t(compartment: &Compartment) -> String {
    figure(&compartment.limits, MASS_KG).map_or_else(String::new, |kg| (kg / 1_000).to_string())
}

/// A limit in whole cubic metres.
fn limit_m3(compartment: &Compartment) -> String {
    figure(&compartment.limits, VOLUME_L).map_or_else(String::new, |l| (l / 1_000).to_string())
}

/// **The §4.3 capacity sentences** (doc 18 §4.3 "The capacity function"; cut IC8):
/// verbatim where §4.3 writes them, the rest in its voice. `{label}` is the goods row's
/// label; cubic metres are the compartment's load **after** the addition
/// ([`format_m3`], truncated: lead ruling L12 — §4.3's 86 t example is an empty hold,
/// where both readings agree); tonnes are [`format_tonnes`]. Which sentence is decided
/// by the compartment (`propellant` is the tank, `provisions` the stores locker, any
/// other the hold) and by `refusal.bound` and `refusal.fits`.
#[must_use]
pub fn capacity_line(
    goods: &GoodsTable,
    compartment: &Compartment,
    good: &CanonicalId,
    qty: u64,
    refusal: &capacity::CapacityRefusal,
    after: &Load,
) -> String {
    let label = label_of(goods, good);
    let fits = refusal.fits;
    match compartment.id.as_str() {
        "propellant" => {
            if fits == 0 {
                format!("The tank is full: no more {label} fits.")
            } else {
                format!(
                    "{qty} t of {label} weighs past the tank's {} t rating. {fits} t fits.",
                    limit_t(compartment)
                )
            }
        }
        "provisions" => {
            if fits == 0 {
                return format!("The stores locker is full: no more {label} fits.");
            }
            // The IC2 locker rule: the limits agree on the unit count, so any one
            // limit divided by its per-unit figure is the locker's capacity.
            let units = goods
                .good(good)
                .and_then(|row| {
                    compartment.limits.iter().find_map(|(m, limit)| {
                        row.per_unit(m).and_then(|per| limit.checked_div(per))
                    })
                })
                .unwrap_or(0);
            format!(
                "{qty} crew-days of {label} do not fit the stores locker's {units} crew-days. \
                 {fits} fit."
            )
        }
        _ => {
            if fits == 0 {
                let room_t = format_tonnes(figure(&refusal.room, MASS_KG).unwrap_or(0));
                let room_m3 = format_m3(figure(&refusal.room, VOLUME_L).unwrap_or(0));
                return format!(
                    "The hold has {room_t} t of room by mass and {room_m3} m³ by volume: no more \
                     {label} fits."
                );
            }
            let after_m3 = format_m3(figure(after, VOLUME_L).unwrap_or(0));
            let by_mass = refusal.bound.iter().any(|m| m.as_str() == MASS_KG);
            let by_volume = refusal.bound.iter().any(|m| m.as_str() == VOLUME_L);
            match (by_mass, by_volume) {
                (true, true) => format!(
                    "{qty} t of {label} weighs past the hold's {} t rating and packs to {after_m3} \
                     m³; the hold takes {} m³. {fits} t fits.",
                    limit_t(compartment),
                    limit_m3(compartment)
                ),
                (true, false) => format!(
                    "{qty} t of {label} weighs past the hold's {} t rating ({after_m3} m³). {fits} \
                     t fits.",
                    limit_t(compartment)
                ),
                (false, _) => format!(
                    "{qty} t of {label} packs to {after_m3} m³; the hold takes {} m³. {fits} t \
                     fits.",
                    limit_m3(compartment)
                ),
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::definitions::LogisticsDef;

    /// Doc 48 cut EX.1b (Q-48-49): the first hull docked at this port wins, whatever the helm
    /// says; with none docked here, the helm hull, so the gate can say why it cannot load.
    #[test]
    fn ex1b_the_endpoint_is_the_hull_docked_where_the_actor_is() {
        let (a, b, c) = (ObjId(5), ObjId(9), ObjId(12));
        assert_eq!(
            choose_hull(&[(a, false), (b, true), (c, true)], Some(a)),
            Some(b)
        );
        assert_eq!(choose_hull(&[(a, false), (b, false)], Some(a)), Some(a));
        assert_eq!(choose_hull(&[(a, false)], None), None);
        assert_eq!(choose_hull(&[], Some(c)), Some(c));
    }

    /// Doc 48 cut EX.1b (Q-48-49, doc 48b G-6): a venue no port authors and the game places
    /// nowhere refuses, in its own words; it no longer fails open.
    #[test]
    fn ex1b_an_unplaced_venue_refuses() {
        let w = mush_core::World::default();
        let venue = MarketId::new("drifting.bazaar").expect("venue");
        for presence in [Presence::Here, Presence::Ship(ObjId(3))] {
            let refused = PortVenueGate
                .admit(&w, ObjId(7), &venue, None, presence)
                .expect_err("an unplaced venue refuses");
            assert_eq!(
                refused.line,
                VENUE_UNPLACED.replace("{venue}", "drifting.bazaar")
            );
        }
        assert_eq!(venue_room(&w, &venue), None);
    }

    fn cid(text: &str) -> CanonicalId {
        CanonicalId::new(text).expect("id")
    }

    fn goods() -> GoodsTable {
        goods_table().expect("the compiled-in goods table")
    }

    /// The Dray's logistics, from its shipped pack.
    fn dray() -> LogisticsDef {
        let pack = crate::pack::load_pack(crate::definitions::content::DRAY_JSON)
            .expect("the Dray pack loads");
        match pack.entry(&cid(crate::definitions::content::DRAY)) {
            Some(crate::pack::PackEntry::Unit(spec)) => {
                spec.logistics.clone().expect("the Dray's logistics")
            }
            _ => panic!("the Dray unit"),
        }
    }

    fn compartment(id: &str) -> Compartment {
        let logistics = dray();
        let def = logistics.stowage.get(&cid(id)).expect("the compartment");
        Compartment::from_stowage(&cid(id), def)
    }

    fn per(goods: &GoodsTable, good: &str, measure: &str) -> u64 {
        figure(&goods.good(&cid(good)).expect("a good").measures, measure).expect("a figure")
    }

    /// The line the capacity function's refusal renders, for `qty` of `good` on top of
    /// `contents`.
    fn line(comp: &Compartment, contents: &[(&str, u64)], good: &str, qty: u64) -> String {
        let goods = goods();
        let contents: BTreeMap<CanonicalId, u64> =
            contents.iter().map(|(g, q)| (cid(g), *q)).collect();
        let Admission::Refused(refused) =
            capacity::admits(&goods, comp, &contents, (&cid(good), qty))
        else {
            panic!("{qty} of {good} fitted");
        };
        let mut with = contents;
        *with.entry(cid(good)).or_insert(0) += qty;
        let after = capacity::load(&goods, comp, &with).expect("a load");
        capacity_line(&goods, comp, &cid(good), qty, &refused, &after)
    }

    /// **The §4.3 sentences, byte for byte** (doc 18 cut IC8): every load is computed
    /// from the goods measures and the hold's limits, never typed as a vertex.
    #[test]
    fn ic8_the_capacity_lines_read_as_section_4_3_writes_them() {
        let goods = goods();
        let cargo = compartment("cargo");
        assert_eq!(
            line(&cargo, &[], "volatiles", 86),
            "86 t of water ice packs to 120.4 m³; the hold takes 120 m³. 85 t fits."
        );
        assert_eq!(
            line(&cargo, &[], "structural_alloys", 101),
            "101 t of structural alloy stock weighs past the hold's 100 t rating (30.3 m³). \
             100 t fits."
        );
        // One tonne past the metals/ice vertex, solved here from the measures.
        let big_m = figure(&cargo.limits, MASS_KG).expect("mass limit");
        let big_v = figure(&cargo.limits, VOLUME_L).expect("volume limit");
        let (vd, vb) = (
            per(&goods, "metals", VOLUME_L),
            per(&goods, "volatiles", VOLUME_L),
        );
        let unit = per(&goods, "metals", MASS_KG);
        let tonnes = big_m / unit;
        let b = (big_v - tonnes * vd) / (vb - vd);
        let d = tonnes - b;
        assert_eq!(d * vd + b * vb, big_v, "the vertex is integral");
        assert_eq!(
            line(&cargo, &[("metals", d)], "volatiles", b + 1),
            format!(
                "{} t of water ice weighs past the hold's {} t rating and packs to {} m³; the \
                 hold takes {} m³. {b} t fits.",
                b + 1,
                big_m / 1_000,
                format_m3(d * vd + (b + 1) * vb),
                big_v / 1_000
            )
        );
        // A tonne short of the vertex's concentrate, the vertex's ice: no more ice fits.
        assert_eq!(
            line(
                &cargo,
                &[("metals", d - 1), ("volatiles", b)],
                "volatiles",
                1
            ),
            format!(
                "The hold has 1 t of room by mass and {} m³ by volume: no more water ice fits.",
                format_m3(vd)
            )
        );
        let tank = compartment("propellant");
        assert_eq!(
            line(&tank, &[], "propellant", 81),
            "81 t of reaction mass weighs past the tank's 80 t rating. 80 t fits."
        );
        assert_eq!(
            line(&tank, &[("propellant", 80)], "propellant", 1),
            "The tank is full: no more reaction mass fits."
        );
        let locker = compartment("provisions");
        assert_eq!(
            line(&locker, &[], "provisions", 121),
            "121 crew-days of voyage provisions do not fit the stores locker's 120 crew-days. \
             120 fit."
        );
        assert_eq!(
            line(&locker, &[("provisions", 120)], "provisions", 1),
            "The stores locker is full: no more voyage provisions fits."
        );
    }

    /// **The Dray's plan is small** (lead ruling L12): under the market's 2 KiB plan
    /// bound with at least 1 KiB to spare, and it round-trips strictly.
    #[test]
    fn ic8_the_drays_plan_is_bounded() {
        let plan = stowage_plan(&dray()).expect("a plan");
        let bytes = serde_json::to_vec(&plan).expect("encodes");
        assert!(
            bytes.len().saturating_add(1_024) <= mush_market::MAX_CAPACITY_PLAN_BYTES,
            "{} bytes",
            bytes.len()
        );
        let back: HoldPlan = serde_json::from_slice(&bytes).expect("decodes");
        assert_eq!(back, plan);
        assert!(CapacityPlan(serde_json::to_value(&plan).expect("value")).within_bounds());
    }

    /// **The check fails closed**: an unreadable pool, a plan from another goods table
    /// and a malformed plan are `Unreadable`; a good no compartment takes has no place
    /// aboard; an admitted load is `Ok`.
    #[test]
    fn ic8_the_check_fails_closed() {
        let plan = stowage_plan(&dray()).expect("a plan");
        let value = serde_json::to_value(&plan).expect("value");
        let provider = PortCapacity;
        let mut empty = |_: &CanonicalId| Ok(0);
        assert_eq!(
            provider.check(&CapacityPlan(value.clone()), &cid("metals"), 10, &mut empty),
            Ok(())
        );
        let mut broken = |_: &CanonicalId| Err(CapacityReadError);
        assert_eq!(
            provider.check(
                &CapacityPlan(value.clone()),
                &cid("metals"),
                10,
                &mut broken
            ),
            Err(CapacityRefusal::Unreadable)
        );
        let mut other = plan.clone();
        other.goods = "00".repeat(32);
        assert_eq!(
            provider.check(
                &CapacityPlan(serde_json::to_value(&other).expect("value")),
                &cid("metals"),
                10,
                &mut empty
            ),
            Err(CapacityRefusal::Unreadable)
        );
        assert_eq!(
            provider.check(
                &CapacityPlan(serde_json::json!({ "v": 1, "goods": "x" })),
                &cid("metals"),
                10,
                &mut empty
            ),
            Err(CapacityRefusal::Unreadable)
        );
        assert_eq!(
            provider.check(&CapacityPlan(value), &cid("nonesuch"), 1, &mut empty),
            Err(CapacityRefusal::Refused {
                fits: 0,
                line: "nonesuch has no place aboard.".to_owned()
            })
        );
    }

    /// A unit's logistics from its shipped pack (`dray()`'s shape).
    fn logistics_of(json: &str, unit: &str) -> LogisticsDef {
        let pack = crate::pack::load_pack(json).expect("the pack loads");
        match pack.entry(&cid(unit)) {
            Some(crate::pack::PackEntry::Unit(spec)) => {
                spec.logistics.clone().expect("the unit's logistics")
            }
            _ => panic!("the {unit} unit"),
        }
    }

    /// The count `capacity::fits_in` gives `good` in an empty compartment, and every measure
    /// that attains it.
    fn bound_of(goods: &GoodsTable, comp: &Compartment, good: &str) -> (u64, Vec<CanonicalId>) {
        let row = goods.good(&cid(good)).expect("a good");
        let figures: Vec<(CanonicalId, u64)> = comp
            .limits
            .keys()
            .map(|m| (m.clone(), row.per_unit(m).expect("a figure")))
            .collect();
        capacity::fits_in(&comp.limits, &figures)
    }

    /// **A hopper and a Dray-P hold refuse an overfill identically** (doc 20 cut SM.8, lead ruling
    /// 4, decision R12): [`stowage_plan`] of the prospector's logistics and of the Dray-P's, each
    /// checked through [`plan_check`] with empty pools — metal ore one tonne past the mass limit
    /// refused with the count that fits (12 and 86), bound by mass, and the limit itself admitted;
    /// carbon ore (its packed volume read from the goods table) fits 11 in the hopper bound by
    /// volume alone and 86 in the Dray-P hold bound by both measures. The hopper's plan has one
    /// compartment, `hopper`, accepting `stow.ore`.
    #[test]
    fn sm8_a_hopper_and_a_dray_p_hold_refuse_an_overfill_identically() {
        let goods = goods();
        let hopper = stowage_plan(&logistics_of(
            crate::definitions::content::TV_PROSPECTOR_JSON,
            crate::definitions::content::TV_PROSPECTOR,
        ))
        .expect("the hopper's plan");
        let hold = stowage_plan(&logistics_of(
            crate::definitions::content::DRAY_P_JSON,
            crate::definitions::content::DRAY_P,
        ))
        .expect("the Dray-P's plan");
        assert_eq!(hopper.compartments.len(), 1);
        assert_eq!(hopper.compartments[0].id, cid("hopper"));
        assert!(hopper.compartments[0].accepts.contains(&cid("stow.ore")));
        let (mass, volume) = (cid(MASS_KG), cid(VOLUME_L));
        let ore_comp = |plan: &HoldPlan| {
            compartment_for(&goods, &plan_compartments(plan), &cid("metal_ore"))
                .expect("one ore compartment")
        };
        for (plan, limit_t) in [(&hopper, 12_u64), (&hold, 86_u64)] {
            let comp = ore_comp(plan);
            assert_eq!(
                comp.limits.get(&mass).copied(),
                Some(limit_t * per(&goods, "metal_ore", MASS_KG))
            );
            let mut empty = |_: &CanonicalId| Ok(0);
            assert_eq!(
                plan_check(plan, &cid("metal_ore"), limit_t, &mut empty),
                Ok(()),
                "{limit_t} t is admitted"
            );
            match plan_check(plan, &cid("metal_ore"), limit_t + 1, &mut empty) {
                Err(CapacityRefusal::Refused { fits, .. }) => assert_eq!(fits, limit_t),
                other => panic!("{other:?}"),
            }
            let Admission::Refused(refused) = capacity::admits(
                &goods,
                &comp,
                &BTreeMap::new(),
                (&cid("metal_ore"), limit_t + 1),
            ) else {
                panic!("an overfill is refused");
            };
            assert_eq!(refused.bound, vec![mass.clone()], "bound by mass");
        }
        // Carbon ore: bound by packed volume in the hopper, by both measures in the Dray-P hold.
        let carbon_l = per(&goods, "carbon_ore", VOLUME_L);
        let hopper_comp = ore_comp(&hopper);
        let (fit, bound) = bound_of(&goods, &hopper_comp, "carbon_ore");
        assert_eq!(fit, hopper_comp.limits[&volume] / carbon_l);
        assert_eq!(fit, 11);
        assert_eq!(bound, vec![volume.clone()]);
        let hold_comp = ore_comp(&hold);
        let (fit, bound) = bound_of(&goods, &hold_comp, "carbon_ore");
        assert_eq!(fit, 86);
        assert_eq!(bound, vec![mass.clone(), volume.clone()]);
        let mut empty = |_: &CanonicalId| Ok(0);
        match plan_check(&hopper, &cid("carbon_ore"), 12, &mut empty) {
            Err(CapacityRefusal::Refused { fits, .. }) => assert_eq!(fits, 11),
            other => panic!("{other:?}"),
        }
    }

    /// **The market's check is `plan_check`, its IC8 answers byte-unchanged** (doc 20 cut SM.8;
    /// the fix round's conformance/F1): through `PortCapacity::check` over the Dray's plan, an
    /// admitted load is `Ok` and every refusal carries exactly the fit and the §4.3 line IC8's
    /// tests pin (`ic8_the_capacity_lines_read_as_section_4_3_writes_them`,
    /// `ic8_the_check_fails_closed`) — literals, never a second call of the function under test —
    /// and [`plan_check`] over the same plan answers the same.
    #[test]
    fn sm8_the_market_check_is_plan_check() {
        let plan = stowage_plan(&dray()).expect("a plan");
        let value = CapacityPlan(serde_json::to_value(&plan).expect("value"));
        let provider = PortCapacity;
        let refused = |fits: u64, line: &str| {
            Err(CapacityRefusal::Refused {
                fits,
                line: line.to_owned(),
            })
        };
        /// A good, a quantity, what the compartment already holds, and IC8's answer.
        type Case<'a> = (
            &'a str,
            u64,
            &'a [(&'a str, u64)],
            Result<(), CapacityRefusal>,
        );
        let cases: [Case<'_>; 8] = [
            ("metals", 10, &[], Ok(())),
            (
                "volatiles",
                86,
                &[],
                refused(
                    85,
                    "86 t of water ice packs to 120.4 m³; the hold takes 120 m³. 85 t fits.",
                ),
            ),
            (
                "structural_alloys",
                101,
                &[],
                refused(
                    100,
                    "101 t of structural alloy stock weighs past the hold's 100 t rating \
                     (30.3 m³). 100 t fits.",
                ),
            ),
            (
                "propellant",
                81,
                &[],
                refused(
                    80,
                    "81 t of reaction mass weighs past the tank's 80 t rating. 80 t fits.",
                ),
            ),
            (
                "propellant",
                1,
                &[("propellant", 80)],
                refused(0, "The tank is full: no more reaction mass fits."),
            ),
            (
                "provisions",
                121,
                &[],
                refused(
                    120,
                    "121 crew-days of voyage provisions do not fit the stores locker's 120 \
                     crew-days. 120 fit.",
                ),
            ),
            (
                "provisions",
                1,
                &[("provisions", 120)],
                refused(
                    0,
                    "The stores locker is full: no more voyage provisions fits.",
                ),
            ),
            (
                "nonesuch",
                1,
                &[],
                refused(0, "nonesuch has no place aboard."),
            ),
        ];
        for (good, qty, held, wanted) in cases {
            let held: BTreeMap<CanonicalId, u64> = held.iter().map(|(g, q)| (cid(g), *q)).collect();
            let mut read = |good: &CanonicalId| Ok(held.get(good).copied().unwrap_or(0));
            assert_eq!(
                provider.check(&value, &cid(good), qty, &mut read),
                wanted,
                "{good} × {qty}"
            );
            let mut read = |good: &CanonicalId| Ok(held.get(good).copied().unwrap_or(0));
            assert_eq!(
                plan_check(&plan, &cid(good), qty, &mut read),
                wanted,
                "{good} × {qty}"
            );
        }
    }
}
