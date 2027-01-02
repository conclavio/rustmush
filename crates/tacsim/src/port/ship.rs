//! **The chartered hull** (doc 18 cut IC6; doc 18 §4.2 "The airlock and the
//! berth", "Compartments"; D-18-23, D-18-34, D-18-39; 18a §3; lead rulings L7,
//! L8, L11, L15, L18, L19, L21 of the IC6 brief).
//!
//! - `+ship` and `+ship/hold` read the pilot's chartered hull — where it is,
//!   what its hold vault's pools hold against both limits, the tank and the
//!   locker — anywhere. The hull is the **live lease's** (D-18-23,
//!   [`crate::port::coop::live_charter`]), never the enrolment document's: an
//!   unreadable document darkens only the programme line (L21). Since cut IC13 the
//!   gate is [`crate::port::coop::helm_of`]: the live charter, else the hull the
//!   pilot holds title to (a graduate), whose programme line reads
//!   [`SHIP_GRADUATED`].
//! - `+ship/board` (in the berth gallery where the tenant's hull is docked)
//!   places the tenant `Interior` in the hull's airlock space through
//!   `mush_sim::place_interior` (the berths cap refuses a third), and
//!   `+ship/leave` (in that airlock while docked) unplaces, keeping the room,
//!   and moves them to the gallery — `put_out`'s shape — then stamps the
//!   gallery's port through IC1's `ic_return::stamp` (L15). Board is gated on
//!   the live lease and the placement; leave on the placement alone, so a pilot
//!   whose charter ends aboard is never stranded (L7, an owner item against
//!   D-18-34).
//! - [`ShipLook`] adds a status line to every hull room's `look` (18a §3, with
//!   the mark, L18) and, in the rooms `interior.gauges` lists, the gauge lines
//!   ([`crate::port::gauges`]) read from the hold's pools at look time —
//!   **no pack text carries a load** (D-18-39). Doc 18 cut IC9 added the leg and
//!   the ETA to the status line and `+ship`'s first line, the departing phase,
//!   `+ship/plan` and `+ship/undock` (`crate::port::voyage`), and the refusal of
//!   `+ship/board` and `+ship/leave` while a clearance is filed. Doc 18 cut IC11
//!   added `+ship/orders` and `+ship/order` (`crate::port::orders`) and the
//!   departure hour of a queued depart on the status line and `+ship`'s first
//!   line; the burn and reserve gauge lines go to IC12's content pass (IC11 lead
//!   ruling L21).

use std::collections::BTreeMap;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{
    CanonicalId, CmdError, Ctx, EventHook, HookPoint, HookReadContext, ObjId, World, WorldEvent,
    name_span,
};
use mush_economy::{CustodyRef, EconomyStore, VaultId};
use mush_inventory::record::EndpointRef;
use mush_proto::{NarrativeKind, OutputEvent, RichText};
use mush_sim::SlotId;
use mush_sim::data::{SpatialParent, SpatialState};
use smol_str::SmolStr;

use crate::commands::NOT_ENABLED;
use crate::definitions::content::LANE_PACK;
use crate::definitions::{BayDef, GoodsTable, InteriorDef, LogisticsDef};
use crate::port::capacity::Compartment;
use crate::port::coop::{
    EnrolmentStatus, NO_CHARTER, ProgrammePort, Standing, helm_of, name_of, port_name,
};
use crate::port::def::PortDef;
use crate::port::gauges::{self, DARK, Reading};
use crate::port::map::{HullRow, PortMap};
use crate::port::readiness::report_ports;
use crate::port_tick::{PoolReadError, Reads};
use crate::store::TacsimStore;

/// The verb.
pub const SHIP_VERB: &str = "+ship";

/// `+ship`'s help (doc 18 §4.2).
pub const SHIP_HELP: &str = "+ship  --  Your chartered Dray: where it is, what its hold carries \
     against both of its limits (tonnes and cubic meters), its tank and its stores locker, and \
     your program standing. It reads anywhere.\n+ship/board  in the berth gallery where your \
     Dray is cradled, cycle its lock and go aboard.\n+ship/leave  in your Dray's Airlock while it \
     is docked, cycle out into the berth gallery.\n+ship/hold  the hold, the tank and the locker, \
     good by good, in tonnes and cubic meters.\n+ship/plan [<port>]  a dry run of the passage to \
     <port> (or every port this berth clears for): the hold's room by mass and by packed volume, \
     the payload, the burn, the stores and the passage time. It writes nothing.\n+ship/undock \
     <port>  from aboard your Dray, docked, file the passage and take her out now; the burn is \
     committed when the clearance is granted; to leave at a later hour, queue +ship/order \
     depart.\n+ship/lift <port>  the same as +ship/undock: the word for lifting off a pad (or \
     out of a berth).\n+ship/orders  the sailing plan: each order, its state, the next one due (UTC, IC \
     and real time), any hold, and the last eight lines of its log. It reads anywhere.\n\
     +ship/order sell <good> <qty|all> [min=<cr>] [short=partial|skip|hold] | buy <good> \
     <qty|fill> [max=<cr>] [short=…] | depart <port> [at=now|HH:MM|daily HH:MM|+Nh|+Nm] \
     [until=+Nh|+Nm] | stop | del <n> | move <n>=<pos> | clear | pause | resume | skip <n>  aboard \
     your Dray, or in the port where she is docked: file and amend the sailing plan the port \
     runs under your signature while you are off watch.\n+ship/order file <order>; <order>; …  \
     file up to 16 of them together, or none; check in place of file says what is wrong and what \
     the buys can spend, and files nothing (help orders).\n+ship/captives  the people you hold \
     aboard: a crew taken in a hull your carrier loaded.\n+ship/release <who>  let one of them \
     go, for nothing: docked at a port they are set down in its arrivals; anywhere else they \
     ride on as a passenger.\n+ship/mind  the mind sealed aboard.\n+ship/mind filed:<license> \
     [org=<organization>] [go]  at your berth in a port, on a hull that carries a core: seal a \
     filed mind you hold a license to. It has her helm and sensors while her crew has no link, \
     until she next docks at a port.\n+ship/mind off [go]  unseal it at your berth.\n\
     +ship/posture [return|guard|hold]  read, or from aboard her set, the posture she holds \
     when her crew has no link: RETURN makes for her filed port, HOLD and GUARD stay where she \
     is (help ships).";

/// **`+ship/posture`'s switch** (doc 45 unit AP.9).
pub const POSTURE_SWITCH: &str = "posture";

/// The programme's one hull class (cut IC8 may read it from the spec).
pub const HULL_CLASS: &str = "Dray";

/// **The refitted hull's class word** (doc 20 cut SM.3a; D-20-7): a programme
/// hull bound to a refit unit reads `Dray-P` wherever `+ship` and the status
/// lines name its class ([`HullView::class_word`]).
pub const HULL_CLASS_PROSPECTOR: &str = "Dray-P";

/// **18a §3's status line, docked** (L18: with the mark): `{name}`, `{mark}`,
/// `{port}` replaced.
pub const STATUS_DOCKED: &str = "Aboard the {name} ({mark}), docked at {port}.";
/// The status line under way (doc 18 cut IC9: the leg and the ETA, 18a §3's
/// form "under way, leg 2 of 2, Kirkwood astern, ETA 15:06 UTC"): `{name}`,
/// `{mark}`, `{n}`, `{m}`, `{astern}` (`, {short} astern` once a boundary is
/// passed), `{hhmm}`; at world rate 0 `ETA unknown.`.
pub const STATUS_UNDER_WAY: &str =
    "Aboard the {name} ({mark}), under way, leg {n} of {m}{astern}, ETA {hhmm} UTC.";
/// The status line while a clearance is filed (doc 18 cut IC9): `{name}`,
/// `{mark}`, `{port}`.
pub const STATUS_CLEARED: &str = "Aboard the {name} ({mark}), cleared for {port}.";
/// The status line docked with a queued departure due (doc 18 cut IC11; §2 step
/// 15): `{name}`, `{mark}`, `{port}`, `{hhmm}`, `{span}`.
pub const STATUS_DOCKED_DEPARTS: &str =
    "Aboard the {name} ({mark}), docked at {port}; departs {hhmm} UTC (in {span}).";
/// The status line anywhere else.
pub const STATUS_ELSEWHERE: &str = "Aboard the {name} ({mark}).";

/// **`+ship`'s first line, docked** (doc 18 §2 step 5's form; L19): `{name}`,
/// `{class}`, `{port}`, `{gallery}` replaced.
pub const SHIP_DOCKED: &str = "{name} ({class}): docked {port}, {gallery}.";
/// `+ship`'s first line under way (doc 18 cut IC9): `{name}`, `{class}`,
/// `{port}`, `{n}`, `{m}`, `{icdays}`, `{hhmm}`, `{day}`; at world rate 0 the
/// line ends `…; arrives in {icdays} IC days.`.
pub const SHIP_UNDER_WAY: &str = "{name} ({class}): under way for {port}, leg {n} of {m}; arrives in {icdays} IC days, about {hhmm} UTC {day}.";
/// `+ship`'s first line while a clearance is filed (doc 18 cut IC9): `{name}`,
/// `{class}`, `{port}`.
pub const SHIP_CLEARED: &str = "{name} ({class}): cleared for {port}; the lock is sealing.";
/// `+ship`'s first line docked with a queued departure due (doc 18 cut IC11):
/// `{name}`, `{class}`, `{port}`, `{gallery}`, `{hhmm}`, `{span}`.
pub const SHIP_DOCKED_DEPARTS: &str =
    "{name} ({class}): docked {port}, {gallery}; departs {hhmm} UTC (in {span}).";
/// `+ship`'s first line anywhere else.
pub const SHIP_ELSEWHERE: &str = "{name} ({class}): not at a berth.";
/// `+ship`'s programme line when the enrolment document does not read (L21).
pub const SHIP_BOOKS_DARK: &str = "Program: the Co-op's books cannot be read.";
/// `+ship`'s programme line for a graduate (doc 18 cut IC13); `{name}` the hull's.
pub const SHIP_GRADUATED: &str = "Program: graduated; the {name} is yours.";
/// `+ship`'s hold line when a pool or the goods table does not read.
pub const HOLD_DARK: &str = "Hold: the gauges are dark.";

/// `+ship/board` while placed in a space already.
pub const ALREADY_ABOARD: &str = "You are already aboard.";
/// `+ship/board` away from a berth gallery.
pub const BOARD_WHERE: &str = "You board from the berth gallery where your Dray is cradled.";
/// The hull is cradled at another gallery (`{name}` replaced).
pub const NOT_HERE: &str = "The {name} is not cradled at this gallery.";
/// The hull is under way (`{name}` replaced).
pub const UNDER_WAY_LOCK: &str = "{name} is under way; nothing crosses its lock.";
/// The placement refused.
pub const LOCK_STUCK: &str = "The lock will not cycle right now.";
/// `+ship/leave` while not aboard a programme hull.
pub const LEAVE_NOT_ABOARD: &str = "You are not aboard a Dray.";
/// `+ship/leave` aboard but not in the airlock (`{airlock}` replaced; F3: a
/// refusal that names the room).
pub const LEAVE_WHERE: &str = "You can only leave by the {airlock}.";
/// `+ship/leave` with the hull at no berth (`{name}` replaced).
pub const LEAVE_SEALED: &str = "The {name} is not at a berth; the lock stays sealed.";
/// **Doc 20 cut SM.2**: `+ship`'s first line on a site's pad: `{name}`, `{class}`, `{port}`.
pub const SHIP_SETTLED: &str = "{name} ({class}): settled on the pad at {port}.";
/// The same with a queued departure due: `{name}`, `{class}`, `{port}`, `{hhmm}`, `{span}`.
pub const SHIP_SETTLED_DEPARTS: &str =
    "{name} ({class}): settled on the pad at {port}; departs {hhmm} UTC (in {span}).";
/// The hull room's status line on a pad: `{name}`, `{mark}`, `{port}`.
pub const STATUS_SETTLED: &str = "Aboard the {name} ({mark}), settled on the pad at {port}.";
/// The same with a queued departure due: `{name}`, `{mark}`, `{port}`, `{hhmm}`, `{span}`.
pub const STATUS_SETTLED_DEPARTS: &str =
    "Aboard the {name} ({mark}), settled on the pad at {port}; departs {hhmm} UTC (in {span}).";
/// `+ship/leave` on a pad (decision 10: a soul left on a pad with no exits and no `+ic`
/// route would be stranded when the pilot lifts): `{name}`, `{port}`.
pub const LEAVE_PAD: &str = "The {name} is settled on the pad at {port}. Nobody steps out onto a \
     pad. Work your rig from aboard (+tv), then fly home.";

/// **One programme hull, resolved.**
#[derive(Clone, Debug)]
pub struct HullView<'a> {
    /// The programme's port.
    pub port: ProgrammePort<'a>,
    /// The hull's map row.
    pub row: &'a HullRow,
    /// **The unit the hull reads as** (doc 20 cut SM.3a; D-20-7): its live
    /// `tactics.unit` record's definition — the programme unit, or a refit unit
    /// `+coop/refit` bound it to — else the programme unit
    /// (`crate::port::hull::resolve_hull_unit`).
    pub unit: CanonicalId,
    /// **A unit record claims the hull but boot held it** (frozen, migrating,
    /// quarantined; doc 20 cut SM.3a, reviewer F6). The view then reads the
    /// programme unit's rooms so `airlock`, `stowage` and `room` still work, and
    /// is **dark** wherever the unit matters: the planner answers
    /// `PlanError::Unreadable`, the capacity check reads `Unreadable`, `+tv`
    /// answers `TV_DARK` and `+coop/refit` `REFIT_FAILED`. Only on a world whose
    /// latched programme authors `refits` (lane v10): on a v9 world a held
    /// record reads as the programme unit, as before.
    pub unit_held: bool,
    /// That unit's interior template.
    pub interior: &'a InteriorDef,
    /// Its logistics block.
    pub logistics: &'a LogisticsDef,
    /// **Doc 20 cut SM.12b**: a house's yard hull (`crate::port::yard`), read through the
    /// programme port whose `vehicles` pool is the yard's: its row is the site map's
    /// `yard.hulls` row, its fallback unit the yard's (never refitted). `false` for every
    /// programme hull.
    pub yard: bool,
}

impl HullView<'_> {
    /// The hull Thing.
    #[must_use]
    pub fn hull(&self) -> ObjId {
        ObjId(self.row.hull)
    }

    /// The room of template id `id`.
    #[must_use]
    pub fn room(&self, id: &CanonicalId) -> Option<ObjId> {
        self.row.rooms.get(id).map(|obj| ObjId(*obj))
    }

    /// The airlock space.
    #[must_use]
    pub fn airlock(&self) -> Option<ObjId> {
        self.room(&self.interior.space)
    }

    /// The hold stowage (the hold vault's backing).
    #[must_use]
    pub fn stowage(&self) -> Option<ObjId> {
        self.room(&self.interior.store)
    }

    /// **The hull's vehicle bay and its room** (doc 20 cut SM.3a): the first bay
    /// its unit declares, and the room the row records for it. `None` on a
    /// standard Dray (its unit declares no bay) or a bay never laid up.
    #[must_use]
    pub fn bay(&self) -> Option<(&BayDef, ObjId)> {
        let bay = self.interior.bay()?;
        Some((bay, self.room(&bay.room)?))
    }

    /// **Whether the hull is bound to a refit unit** — a Dray-P (doc 20 cut
    /// SM.3a): its unit is not the programme's.
    #[must_use]
    pub fn is_prospector(&self) -> bool {
        self.unit != self.port.programme.unit
    }

    /// **The class word** `+ship` and the status lines print (doc 20 cut SM.3a):
    /// [`HULL_CLASS`], or [`HULL_CLASS_PROSPECTOR`] for a refitted hull.
    #[must_use]
    pub fn class_word(&self) -> &'static str {
        if self.unit.as_str() == "tacsim.unit.halcyon" {
            "Halcyon"
        } else if self.is_prospector() {
            HULL_CLASS_PROSPECTOR
        } else {
            HULL_CLASS
        }
    }
}

/// The view for a programme port, a row: the hull's own unit (doc 20 cut SM.3a,
/// D-20-7; reviewer F6) and that unit's template and logistics.
fn view_of<'a>(w: &'a World, port: ProgrammePort<'a>, row: &'a HullRow) -> Option<HullView<'a>> {
    let unit = port.programme.unit.clone();
    let refits = !port.programme.refits.is_empty();
    view_with(w, port, row, &unit, refits, false)
}

/// **[`view_of`]'s body over a named fallback unit** (doc 20 cut SM.12b): `default_unit` is what
/// a hull with no live unit record reads as, `refits` whether the held rule applies, `yard` the
/// view's [`HullView::yard`]. The programme path passes its programme's unit and refits
/// byte-identically; the yard path passes the yard's unit, no refits (a yard is never
/// refitted) and `true` — the Ceres programme's unit is the Dray, never the yard's Dray-P.
fn view_with<'a>(
    w: &'a World,
    port: ProgrammePort<'a>,
    row: &'a HullRow,
    default_unit: &CanonicalId,
    refits: bool,
    yard: bool,
) -> Option<HullView<'a>> {
    use crate::port::hull::{HullUnit, live_unit_id, resolve_hull_unit, unit_record_claims};
    let store = w.module_state::<TacsimStore>()?;
    let hull = ObjId(row.hull);
    // The held rule is a v10 world's: a v9 programme authors no refits, so a held
    // record reads as the programme unit there, exactly as before.
    let (unit, unit_held) =
        match resolve_hull_unit(live_unit_id(w, hull), unit_record_claims(w, hull)) {
            HullUnit::Live(id) => (id, false),
            HullUnit::Default => (default_unit.clone(), false),
            HullUnit::Held => (default_unit.clone(), refits),
        };
    let (interior, logistics) = crate::port::hull::spec_for(store, &unit)?;
    Some(HullView {
        port,
        row,
        unit,
        unit_held,
        interior,
        logistics,
        yard,
    })
}

/// **A yard hull's view** (doc 20 cut SM.12b): the yard's row, through the programme port whose
/// `vehicles` pool is the yard's (the one vehicles port), with the yard's unit as its fallback.
fn yard_view<'a>(
    w: &'a World,
    yard: &crate::port::yard::YardView<'a>,
    row: &'a HullRow,
) -> Option<HullView<'a>> {
    let port = crate::port::coop::programme_ports(w)
        .into_iter()
        .find(|p| {
            p.def
                .vehicles
                .as_ref()
                .is_some_and(|pool| pool.id == yard.def.pool)
        })?;
    view_with(w, port, row, &yard.def.unit, false, true)
}

/// **A commissioned hull's view** (doc 39 cut IN.9, §4.13): the register's row, through the
/// programme port (the `+ship` and bay readers' frame), with the design as its fallback unit;
/// never refitted, never a yard's.
fn owned_view<'a>(w: &'a World, owned: &'a crate::port::owned::OwnedHull) -> Option<HullView<'a>> {
    let row = owned.ship()?;
    let port = crate::port::coop::programme_port(w)?;
    view_with(w, port, row, &owned.design, false, false)
}

/// **The view of one programme hull** by its Thing. **Doc 20 cut SM.12b**: the yard rows are
/// searched after every programme's hulls ([`HullView::yard`]). **Doc 39 cut IN.9**: then the
/// owned-hull register (`crate::port::owned`).
#[must_use]
pub fn hull_view(w: &World, hull: ObjId) -> Option<HullView<'_>> {
    if let Some(port) = crate::port::coop::programme_ports(w)
        .into_iter()
        .find(|p| p.map.hulls.iter().any(|r| r.hull == hull.0))
    {
        let row = port.map.hulls.iter().find(|row| row.hull == hull.0)?;
        return view_of(w, port, row);
    }
    if let Some(yard) = crate::port::yard::yard_of_hull(w, hull) {
        let row = yard.row.hulls.iter().find(|row| row.hull == hull.0)?;
        return yard_view(w, &yard, row);
    }
    owned_view(w, crate::port::owned::owned(w, hull)?)
}

/// **The programme hull `room` belongs to**, and the room's template id (a
/// scan of the programme port's hull rows; doc 20 cut SM.12b: then the yard rows).
#[must_use]
pub fn hull_of_room(w: &World, room: ObjId) -> Option<(HullView<'_>, CanonicalId)> {
    let found = |rows: &'_ [HullRow]| {
        rows.iter().find_map(|row| {
            row.rooms
                .iter()
                .find(|(_, obj)| **obj == room.0)
                .map(|(tid, _)| (row.hull, tid.clone()))
        })
    };
    if let Some(port) = crate::port::coop::programme_ports(w)
        .into_iter()
        .find(|p| found(&p.map.hulls).is_some())
    {
        let (row, tid) = port.map.hulls.iter().find_map(|row| {
            row.rooms
                .iter()
                .find(|(_, obj)| **obj == room.0)
                .map(|(tid, _)| (row, tid.clone()))
        })?;
        return Some((view_of(w, port, row)?, tid));
    }
    let Some(yard) = crate::port::yard::yards(w)
        .into_iter()
        .find(|yard| found(&yard.row.hulls).is_some())
    else {
        // Doc 39 cut IN.9: then the owned-hull register.
        let (owned, _, tid) = crate::port::owned::ship_of_room(w, room)?;
        return Some((owned_view(w, owned)?, tid));
    };
    let (row, tid) = yard.row.hulls.iter().find_map(|row| {
        row.rooms
            .iter()
            .find(|(_, obj)| **obj == room.0)
            .map(|(tid, _)| (row, tid.clone()))
    })?;
    Some((yard_view(w, &yard, row)?, tid))
}

/// **Where a hull is.**
#[derive(Clone, Copy, Debug)]
pub enum Berth<'a> {
    /// `Direct` on a port's domain.
    Docked {
        /// That port's map.
        map: &'a PortMap,
        /// That port's entry.
        def: &'a PortDef,
    },
    /// On a journey.
    UnderWay,
    /// Anywhere else.
    Elsewhere,
}

/// **Where `hull` is**: `UnderWay` on a journey, `Docked` when `Direct` on a
/// domain some port map records (with that port's entry from the report's lane
/// pack), else `Elsewhere`.
#[must_use]
pub fn berth_of(w: &World, hull: ObjId) -> Berth<'_> {
    if w.module_state::<mush_sim::JourneyBook>()
        .is_some_and(|book| book.under_way(hull))
        || off_the_lanes(w, hull)
    {
        return Berth::UnderWay;
    }
    let Some((domain, _)) = mush_sim::pose_of(w, hull) else {
        return Berth::Elsewhere;
    };
    let Some(store) = w.module_state::<TacsimStore>() else {
        return Berth::Elsewhere;
    };
    let Some(map) = store
        .port_maps()
        .find(|map| map.domain == Some(domain.0) && map.pack.as_str() == LANE_PACK)
    else {
        return Berth::Elsewhere;
    };
    let (_, ports) = report_ports(store, w);
    match ports.into_iter().find(|(entry, _)| *entry == map.entry) {
        Some((_, def)) => Berth::Docked { map, def },
        None => Berth::Elsewhere,
    }
}

/// **Whether `hull` has left the lanes**: in free flight, or at an orbital cluster. Her journey is
/// only paused then, so [`berth_of`] has her `UnderWay` and `voyage::passage_of` still reads it.
pub(crate) fn off_the_lanes(w: &World, hull: ObjId) -> bool {
    w.module_state::<crate::space::tick::SpaceBubbleBook>()
        .is_some_and(|book| {
            book.free_flights.contains_key(&hull) || book.cluster_sessions.contains_key(&hull)
        })
}

/// **Whether a port entry is a hangar port** (doc 23 cut S.2, the lead's V3; D-23-1, D-23-3; §9's
/// S.0 note that the port entries' hangar kind is declared in content): a port entry with no
/// `site` block — the corridor's five stations today — is a hangar, where a ship's epoch closes;
/// a site (a mining or field site, `def.site` present) is the field, where a landed ship never
/// ends its passage. **The one place the tree decides "hangar"**: every caller asks this, or
/// [`hangar_port_of`] / [`Berth::hangar`] over it.
#[must_use]
pub fn is_hangar_port(def: &PortDef) -> bool {
    def.site.is_none()
}

impl<'a> Berth<'a> {
    /// **The hangar port the hull is docked at** (doc 23 cut S.2, V3): `Docked` at a port entry
    /// [`is_hangar_port`] admits, with its map (the host room a ship's epoch closes into);
    /// `None` under way, elsewhere, or settled on a site's pad (D-23-3).
    #[must_use]
    pub fn hangar(&self) -> Option<(&'a PortMap, &'a PortDef)> {
        match *self {
            Berth::Docked { map, def } if is_hangar_port(def) => Some((map, def)),
            Berth::Docked { .. } | Berth::UnderWay | Berth::Elsewhere => None,
        }
    }
}

/// **The hangar port `hull` is docked at** (doc 23 cut S.2, the lead's V3): [`berth_of`]'s
/// `Docked` at an entry [`is_hangar_port`] admits — `None` under way, elsewhere, or on a site's
/// pad (D-23-3: a site is the field).
#[must_use]
pub fn hangar_port_of(w: &World, hull: ObjId) -> Option<&PortDef> {
    berth_of(w, hull).hangar().map(|(_, def)| def)
}

/// **The hull's hold vault**: the vault backed by its stowage.
#[must_use]
pub fn hold_vault(w: &World, view: &HullView<'_>) -> Option<VaultId> {
    let stowage = view.stowage()?;
    w.module_state::<EconomyStore>()?
        .snapshot()
        .vault_by_backing(&CustodyRef::SpatialInterior(stowage))
        .map(|vault| vault.id)
}

/// **The cargo reading** (doc 50 §7, "Before the chains": unit CR; doc 50a A-4): what `hull`'s
/// hold holds of `good`, its pool **and** the units held in lots there, for a bulk good as for a
/// part ([`crate::port_tick::read_held`]). A buyer of a personal lot ask receives an exact lot,
/// which a pool's balance alone does not count, so strategic ore bought that way was invisible to
/// the picket. The picket's manifest and the hold's fill check read a hold through this one
/// function, and so does every later reader of a hold that must not miss what is aboard (the
/// transit duty, the port audit, a haul's handling). A hull with no hold holds nothing: `Ok(0)`.
///
/// # Errors
///
/// [`PoolReadError`], as [`crate::port_tick::read_held`]'s: a hold that will not read is never 0.
pub fn hold_reading(
    ctx: &impl Reads,
    hull: ObjId,
    good: &CanonicalId,
) -> Result<u64, PoolReadError> {
    let Some(vault) = hull_view(ctx.world(), hull).and_then(|view| hold_vault(ctx.world(), &view))
    else {
        return Ok(0);
    };
    crate::port_tick::read_held(ctx, EndpointRef(vault), good)
}

/// **The hold's unreserved room for ore, kilograms** (doc 20 cut SM.4b; the brief's reviewer
/// resolution R6 and decision P11; §19 item 1): [`hold_unreserved`]'s mass entry, read by the
/// `site.map` frame's `hold.room_t` and by a plan's end summary for the tonnes the hold holds.
/// Since doc 20 cut SM.11r the mining plan's compile, its preview and its end summary's room read
/// the room in every measure instead (`crate::surface::plan`'s `room_in_tonnes_of` over
/// [`hold_unreserved`]), never this mass entry alone. `None` as [`hold_unreserved`].
#[must_use]
pub(crate) fn hold_unreserved_kg(
    w: &World,
    view: &HullView<'_>,
    rigs: &[ObjId],
    read: &dyn Fn(EndpointRef, &CanonicalId) -> Result<u64, PoolReadError>,
    read_rig: &dyn Fn(ObjId) -> Result<Option<crate::surface::excursion::RigRecord>, String>,
) -> Option<u64> {
    let mass = CanonicalId::new(crate::definitions::logistics::MASS_KG).ok()?;
    hold_unreserved(w, view, rigs, read, read_rig).map(|room| room.get(&mass).copied().unwrap_or(0))
}

/// **The hold's unreserved room for ore, per measure** (doc 20 §3.5 and §19 item 1: "a hopper
/// never carries what the hold cannot take"; cut SM.4b's function, generalised by cut SM.7 — the
/// brief's decision R8): over the hull's stowage compartments that accept the ore stowage tag
/// (read from the goods table's `metal_ore` row, never a literal), each one's limit less its
/// current load in every measure it limits (`capacity::load` over every good it holds, through
/// `read` at the hold vault), summed per measure — **less each of `rigs`' hopper load** (each good
/// it holds weighed per measure by the goods table; never the hopper's capacity) — **less each of
/// `rigs`' outstanding cycles** (a rig whose record, read through `read_rig`, holds a run: its
/// `Run::outstanding_t` tonnes of the run's good, the cycle in flight included, weighed per
/// measure) — saturating at 0 in each measure. Packed volume counts as mass does: bulky cargo
/// beside the ore leaves less room than its tonnes say. `None` when any pool or record does not
/// read, the goods table is not loaded, a good does not weigh in a measure, or no compartment
/// accepts ore. **Doc 20 cut SM.8** (decision R16): [`hold_unreserved_with`] over the store's
/// goods table — its callers byte-unchanged.
#[must_use]
pub(crate) fn hold_unreserved(
    w: &World,
    view: &HullView<'_>,
    rigs: &[ObjId],
    read: &dyn Fn(EndpointRef, &CanonicalId) -> Result<u64, PoolReadError>,
    read_rig: &dyn Fn(ObjId) -> Result<Option<crate::surface::excursion::RigRecord>, String>,
) -> Option<crate::port::capacity::Load> {
    let goods = w.module_state::<TacsimStore>()?.goods()?;
    hold_unreserved_with(goods, w, view, rigs, read, read_rig)
}

/// **[`hold_unreserved`] over a named goods table** (doc 20 cut SM.8; the brief's decision R16:
/// the unload weighs its preview, its offer, its prepare and its finish with the one table its
/// hold plan carries, `crate::port::market::plan_goods`). The arithmetic is
/// `crate::port::capacity`'s: each ore compartment's room through `room_less` (`limit − load`,
/// summed per measure), then every reserved load — each of `rigs`' hopper contents and its run's
/// outstanding tonnes — off the summed room through `take_room` (a union compartment of the ore
/// compartments' measures and tags), saturating; SM.7's semantics exactly.
#[must_use]
pub(crate) fn hold_unreserved_with(
    goods: &crate::definitions::GoodsTable,
    w: &World,
    view: &HullView<'_>,
    rigs: &[ObjId],
    read: &dyn Fn(EndpointRef, &CanonicalId) -> Result<u64, PoolReadError>,
    read_rig: &dyn Fn(ObjId) -> Result<Option<crate::surface::excursion::RigRecord>, String>,
) -> Option<crate::port::capacity::Load> {
    let ore = CanonicalId::new("metal_ore").ok()?;
    let tag = goods.good(&ore)?.stowage.clone();
    let comps: Vec<(CanonicalId, Compartment)> = compartments(view)
        .into_iter()
        .filter(|(_, comp)| comp.accepts.contains(&tag))
        .collect();
    if comps.is_empty() {
        return None;
    }
    let readings = readings_with(goods, comps, hold_vault(w, view), read).ok()?;
    let mut room = crate::port::capacity::Load::new();
    // The union of the ore compartments, for weighing a reserved load off the summed room: its
    // measures are the room's, its tags every compartment's.
    let mut union = Compartment {
        id: ore,
        accepts: std::collections::BTreeSet::new(),
        limits: BTreeMap::new(),
    };
    for (_, comp, contents) in &readings {
        let left = crate::port::capacity::room_less(goods, comp, contents, &[]).ok()?;
        for (measure, free) in left {
            let slot = room.entry(measure.clone()).or_insert(0);
            *slot = slot.saturating_add(free);
            union.limits.insert(measure, 0);
        }
        union.accepts.extend(comp.accepts.iter().cloned());
    }
    let pool_unit = crate::port::tv::pool_unit(w);
    for rig in rigs {
        let contents =
            crate::port::tv::hopper_contents_with(w, *rig, pool_unit.as_ref(), read).ok()?;
        for (good, qty) in &contents {
            crate::port::capacity::take_room(goods, &union, &mut room, good, *qty).ok()?;
        }
        // Doc 20 cut SM.7: every outstanding, uncompleted cycle of the rig's run.
        if let Some(run) = read_rig(*rig).ok()?.and_then(|record| record.run) {
            crate::port::capacity::take_room(
                goods,
                &union,
                &mut room,
                &run.good,
                run.outstanding_t(),
            )
            .ok()?;
        }
    }
    Some(room)
}

/// The hull's stowage compartments, in stowage order.
pub(crate) fn compartments(view: &HullView<'_>) -> Vec<(CanonicalId, Compartment)> {
    view.logistics
        .stowage
        .iter()
        .map(|(id, def)| (id.clone(), Compartment::from_stowage(id, def)))
        .collect()
}

/// Why a reading failed: a pool that would not read.
fn reading_error(error: &PoolReadError) -> String {
    format!("{error:?}")
}

/// Each compartment's reading: the accepted goods (table order), each read
/// through `read` at the hold vault; no vault → all zeros, no read.
fn readings_with(
    goods: &GoodsTable,
    comps: Vec<(CanonicalId, Compartment)>,
    vault: Option<VaultId>,
    read: &dyn Fn(EndpointRef, &CanonicalId) -> Result<u64, PoolReadError>,
) -> Result<Vec<Reading>, String> {
    let mut out: Vec<Reading> = Vec::with_capacity(comps.len());
    for (id, comp) in comps {
        let mut contents: BTreeMap<CanonicalId, u64> = BTreeMap::new();
        if let Some(vault) = vault {
            for good in goods
                .goods
                .iter()
                .filter(|good| comp.accepts.contains(&good.stowage))
            {
                let qty = read(EndpointRef(vault), &good.id).map_err(|e| reading_error(&e))?;
                if qty > 0 {
                    contents.insert(good.id.clone(), qty);
                }
            }
        }
        out.push((id, comp, contents));
    }
    Ok(out)
}

/// **The hull room's status line** (18a §3; L18): `{name}` is the hull Thing's
/// current name. Off the lanes it names no passage, as `ship_line` does not (B-540).
#[must_use]
pub fn status_line(w: &World, view: &HullView<'_>) -> String {
    // Doc 18 cut IC9: a hull on passage — departing (a clearance filed) or under
    // way (its leg and ETA) — reads its passage first.
    let passage =
        crate::port::voyage::passage_of(w, view.hull()).filter(|_| !off_the_lanes(w, view.hull()));
    let template = match (passage, berth_of(w, view.hull())) {
        (Some(passage), _) => crate::port::voyage::status_passage_line(w, &passage),
        (None, Berth::Docked { def, .. }) => {
            // Doc 20 cut SM.2: on a site's pad the hull is settled, not docked.
            let (docked, departs) = if def.site.is_some() {
                (STATUS_SETTLED, STATUS_SETTLED_DEPARTS)
            } else {
                (STATUS_DOCKED, STATUS_DOCKED_DEPARTS)
            };
            // Doc 18 cut IC11: a queued departure due names its hour.
            match crate::port::orders::departs_at(w, view.hull()) {
                Some(due) => departs
                    .replace("{port}", &port_name(def))
                    .replace("{hhmm}", &crate::port::voyage::utc_hhmm(due))
                    .replace(
                        "{span}",
                        &crate::port::voyage::real_span(due.saturating_sub(w.now())),
                    ),
                None => docked.replace("{port}", &port_name(def)),
            }
        }
        (None, Berth::UnderWay) => {
            STATUS_UNDER_WAY.replace(", leg {n} of {m}{astern}, ETA {hhmm} UTC", "")
        }
        (None, Berth::Elsewhere) => STATUS_ELSEWHERE.to_owned(),
    };
    template
        .replace("{name}", &name_of(w, view.hull()))
        .replace("{mark}", &view.row.mark)
}

/// `+ship`'s first line (doc 18 §2 step 5's form; L19). `port.fleet` sends it too. Off the lanes it
/// names no passage: hers is only paused, and its arrival moves back with the clock (B-540).
pub(crate) fn ship_line(w: &World, view: &HullView<'_>) -> String {
    // Doc 18 cut IC9: departing and under way read the passage.
    if let Some(passage) = crate::port::voyage::passage_of(w, view.hull())
        && !off_the_lanes(w, view.hull())
    {
        return crate::port::voyage::ship_passage_line(w, &passage)
            .replace("{name}", &name_of(w, view.hull()))
            .replace("{class}", view.class_word());
    }
    let template = match berth_of(w, view.hull()) {
        Berth::Docked { map, def } => {
            let gallery = map
                .presentation
                .map_or_else(String::new, |g| name_of(w, ObjId(g)));
            // Doc 20 cut SM.2: on a site's pad the hull is settled, not docked.
            let (docked, departs) = if def.site.is_some() {
                (SHIP_SETTLED, SHIP_SETTLED_DEPARTS)
            } else {
                (SHIP_DOCKED, SHIP_DOCKED_DEPARTS)
            };
            // Doc 18 cut IC11: a queued departure due names its hour.
            let template = match crate::port::orders::departs_at(w, view.hull()) {
                Some(due) => departs
                    .replace("{hhmm}", &crate::port::voyage::utc_hhmm(due))
                    .replace(
                        "{span}",
                        &crate::port::voyage::real_span(due.saturating_sub(w.now())),
                    ),
                None => docked.to_owned(),
            };
            template
                .replace("{port}", &port_name(def))
                .replace("{gallery}", &gallery)
        }
        Berth::UnderWay => SHIP_UNDER_WAY.replace(
            " for {port}, leg {n} of {m}; arrives in {icdays} IC days, about {hhmm} UTC {day}",
            "",
        ),
        Berth::Elsewhere => SHIP_ELSEWHERE.to_owned(),
    };
    template
        .replace("{name}", &name_of(w, view.hull()))
        .replace("{class}", view.class_word())
}

/// Say one line to the actor under the `tacsim` tag.
fn say(ctx: &mut Ctx<'_>, line: impl Into<String>) {
    let actor = ctx.actor;
    ctx.out.sys_to_actor(actor, "tacsim", line.into());
}

/// An unattributed narrative line, as the kernel's movement lines are
/// (`ic_return`'s shape).
fn narrative(text: RichText) -> OutputEvent {
    OutputEvent::Narrative {
        kind: NarrativeKind::Emit,
        actor: None,
        text,
    }
}

/// The refusal for an actor with no live charter: ended, when their enrolment
/// was revoked, else [`NO_CHARTER`]. **Doc 20 cut SM.12b** (D2): a yard's dispatcher reads
/// `crate::port::yard::YARD_STAYS` first — the yard hull never lifts and never trades.
pub(crate) fn no_charter(w: &World, actor: ObjId) -> CmdError {
    if let Some(line) = crate::port::yard::yard_stays_line(w, actor) {
        return CmdError::msg(line);
    }
    let ended = w
        .module_state::<TacsimStore>()
        .and_then(|store| store.enrolment_of(actor))
        .filter(|e| e.status == EnrolmentStatus::Revoked)
        .map(|e| format!("Your charter of the {} ({}) has ended.", e.name, e.mark));
    CmdError::msg(ended.unwrap_or_else(|| NO_CHARTER.to_owned()))
}

/// **`+ship`, `+ship/hold`, `+ship/board`, `+ship/leave`** (doc 18 §4.2).
///
/// # Errors
///
/// Every refusal is a [`CmdError`] line said to the actor.
pub(crate) fn ship_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let enabled = ctx
        .w
        .module_state::<TacsimStore>()
        .is_some_and(TacsimStore::enabled);
    if !enabled {
        return Err(CmdError::msg(NOT_ENABLED));
    }
    // A plan filed whole asks the gate below by itself, so that its answer says that too.
    if ctx.switches.has("order") {
        let raw = ctx.args.raw().to_owned();
        if let Some(draft) = crate::port::draft::asked(&raw) {
            return crate::port::draft::draft_cmd(ctx, &draft);
        }
    }
    // Doc 42 cut CR.0 (Q-42-2): boarding and leaving move the character; every other switch
    // operates the hull. The two reads, the bare status and `/orders`, pass.
    if ctx.switches.has("board") || ctx.switches.has("leave") {
        crate::field::crew::gate(ctx, crate::field::crew::Gate::Move)?;
    } else if ctx.switches.iter().any(|switch| switch != "orders")
        // Doc 45 unit AP.9: a posture's read is a read, as the status is.
        && !(ctx.switches.has(POSTURE_SWITCH) && ctx.args.raw().trim().is_empty())
    {
        crate::field::crew::gate(ctx, crate::field::crew::Gate::Operate)?;
    }
    // Doc 18 cut IC11: the sailing plan's read and its edits, ahead of the rest.
    if ctx.switches.has("orders") {
        crate::port::orders::orders_cmd(ctx)
    } else if ctx.switches.has("order") {
        crate::port::orders::order_cmd(ctx)
    } else if ctx.switches.has("board") {
        board(ctx)
    } else if ctx.switches.has("plan") {
        crate::port::voyage::plan_cmd(ctx)
    } else if ctx.switches.has("undock") || ctx.switches.has("lift") {
        // Doc 20 cut SM.2: `+ship/lift` is `+ship/undock`, the word for a pad.
        crate::port::voyage::undock_cmd(ctx)
    } else if ctx.switches.has("leave") {
        leave(ctx)
    } else if ctx.switches.has("hold") {
        hold(ctx)
    } else if ctx.switches.has("captives") {
        // Doc 42 cut CR.1 (Q-42-9): the captor's list and release.
        crate::field::crew::captives_cmd(ctx)
    } else if ctx.switches.has("release") {
        crate::field::crew::release_cmd(ctx)
    } else if ctx.switches.has(crate::port::ship_mind::MIND_SWITCH) {
        // Doc 44 unit MW.13 (Q-44-26): a mind sealed aboard.
        crate::port::ship_mind::mind_cmd(ctx)
    } else if ctx.switches.has(POSTURE_SWITCH) {
        posture(ctx)
    } else {
        status(ctx)
    }
}

/// **`+ship`'s damage line** (doc 32 cut CF.3; Q-CF-19): `{sections}`, each section below its
/// structure as `<section> <left>/<full>`, or `<section> destroyed` at its floor.
pub const SHIP_DAMAGE: &str = "Damage: {sections}.";

/// **The hull's damage, read off its own unit record** (doc 32 cut CF.3): every section whose
/// internals are below full, in section order; `None` for an undamaged hull or one with no
/// record. A field's hits come home through the IC check-in into this record (Q-CF-36).
#[must_use]
pub fn damage_line(w: &World, hull: ObjId) -> Option<String> {
    let cells = mush_tactics::module::unit_of(w, hull)?;
    let hurt: Vec<String> = cells
        .cells()
        .filter_map(|(addr, cell)| match addr {
            mush_tactics::CellAddr::Section { section, cell: id }
                if id.as_str() == crate::definitions::unit::INTERNALS_CELL
                    && cell.current < cell.max =>
            {
                Some(if cell.current <= cell.min {
                    format!("{} destroyed", section.as_str())
                } else {
                    format!(
                        "{} {}/{}",
                        section.as_str(),
                        cell.current.saturating_sub(cell.min),
                        cell.max.saturating_sub(cell.min)
                    )
                })
            }
            _ => None,
        })
        .collect();
    (!hurt.is_empty()).then(|| SHIP_DAMAGE.replace("{sections}", &hurt.join(", ")))
}

/// Render `view`'s hold readings, read through `ctx`, with
/// `render` (the layer's goods table, never re-parsed).
fn with_readings<T>(
    ctx: &impl Reads,
    view: &HullView<'_>,
    render: impl FnOnce(&GoodsTable, &[Reading]) -> Result<T, String>,
) -> Result<T, String> {
    let goods = goods_of(ctx.world())?;
    // Doc 48e (48c #6): the hold shows what it holds, a divisible good's lots too.
    let read = |endpoint: EndpointRef, good: &CanonicalId| {
        crate::port_tick::read_held(ctx, endpoint, good)
    };
    render(goods, &readings_by(ctx.world(), view, &read)?)
}

fn goods_of(w: &World) -> Result<&GoodsTable, String> {
    w.module_state::<TacsimStore>()
        .and_then(TacsimStore::goods)
        .ok_or_else(|| "the goods table is not loaded".to_owned())
}

/// [`readings_of`] by any reader of a pool.
pub(crate) fn readings_by(
    w: &World,
    view: &HullView<'_>,
    read: &dyn Fn(EndpointRef, &CanonicalId) -> Result<u64, PoolReadError>,
) -> Result<Vec<Reading>, String> {
    readings_with(goods_of(w)?, compartments(view), hold_vault(w, view), read)
}

/// **The hull's compartment readings** (doc 18 cut IC9: `+ship/plan` reads the same reading the
/// gauges use, IC6's surface note).
///
/// # Errors
///
/// A pool that would not read, or the goods table absent.
pub(crate) fn readings_of(ctx: &impl Reads, view: &HullView<'_>) -> Result<Vec<Reading>, String> {
    with_readings(ctx, view, |_, readings| Ok(readings.to_vec()))
}

/// `+ship`: three lines (doc 18 §2 step 5's form; L19, L21).
fn status(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let Some(charter) = helm_of(ctx.w, actor) else {
        return Err(no_charter(ctx.w, actor));
    };
    let lines = {
        let Some(view) = hull_view(ctx.w, charter.hull) else {
            return Err(no_charter(ctx.w, actor));
        };
        let mut first = ship_line(ctx.w, &view);
        if let Some(phase) = crate::port::voyage::phase_text(ctx.w, view.hull()) {
            first = format!("{first} {phase}");
        }
        let hold = match with_readings(ctx, &view, |goods, readings| {
            gauges::ship_hold_line(goods, readings).map_err(|e| e.to_string())
        }) {
            Ok(line) => line,
            Err(error) => {
                tracing::warn!(hull = charter.hull.0, %error, "tacsim: +ship could not read the hold");
                HOLD_DARK.to_owned()
            }
        };
        let programme = match charter.standing {
            Standing::Fleet => {
                "Program: Concord Fleet; current economic command assignment.".into()
            }
            // Cut IC13: a graduate's line names the hull (the graduated enrolment's
            // name, else the hull's own).
            Standing::Title => {
                let name = ctx
                    .w
                    .module_state::<TacsimStore>()
                    .and_then(|store| store.enrolment_of(actor))
                    .filter(|e| e.status == EnrolmentStatus::Graduated && e.hull == charter.hull)
                    .map_or_else(|| name_of(ctx.w, charter.hull), |e| e.name.clone());
                SHIP_GRADUATED.replace("{name}", &name)
            }
            Standing::Charter(contract) => {
                let enrolment = ctx
                    .w
                    .module_state::<TacsimStore>()
                    .and_then(|store| store.enrolment_for_lease(contract.0))
                    .cloned();
                match enrolment {
                    Some(e) => {
                        let plural = if e.sales == 1 { "" } else { "s" };
                        let buyout = match mush_economy::InstrumentId::new(crate::economy::CREDIT) {
                            Some(instrument) => mush_economy::money(
                                ctx,
                                &instrument,
                                mush_economy::Amount::from_minor(e.buyout_minor),
                            ),
                            None => e.buyout_minor.to_string(),
                        };
                        format!("Program: {} sale{plural}; buyout {buyout}.", e.sales)
                    }
                    None => {
                        tracing::warn!(
                            lease = contract.0,
                            "tacsim: +ship found a live charter with no readable enrollment"
                        );
                        SHIP_BOOKS_DARK.to_owned()
                    }
                }
            }
        };
        // Doc 20 cut SM.2 (§1 beat 3): on a pad, the stores line after the hold line.
        let stores = crate::port::voyage::settled_stores_line(ctx, &view);
        let mut lines = vec![first, hold];
        // Doc 32 cut CF.3 (Q-CF-19): a field's hits persist into the hull's record and read here.
        lines.extend(damage_line(ctx.w, charter.hull));
        // Only an observer aboard can read the hull's current physical lag.
        // An ashore charter holder must not gain instant remote telemetry.
        if crate::port::voyage::aboard(ctx.w, charter.hull, actor) {
            lines.push(crate::relay_metric::lag_line(ctx, charter.hull));
        }
        lines.extend(stores);
        lines.push(programme);
        // Doc 45 unit AP.9: the posture she holds, when it is not the default.
        let held = crate::posture::record::of(ctx.w, charter.hull);
        if !held.is_return() {
            lines.push(crate::posture::order::POSTURE_SHIP_LINE.replace("{posture}", held.label()));
        }
        lines
    };
    for line in lines {
        say(ctx, line);
    }
    Ok(())
}

/// **`+ship/posture [return|guard|hold]`** (doc 45 unit AP.9; Q-45-23): the posture the
/// actor's ship holds, read anywhere, and set from aboard her
/// (`crate::posture::order::ship`).
fn posture(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let Some(helm) = helm_of(ctx.w, actor) else {
        return Err(no_charter(ctx.w, actor));
    };
    let name = posture_name(ctx.w, helm.hull);
    let aboard = crate::port::voyage::aboard(ctx.w, helm.hull, actor);
    let typed = ctx.args.raw().to_owned();
    for line in crate::posture::order::ship(ctx, helm.hull, &name, aboard, &typed)? {
        say(ctx, line);
    }
    Ok(())
}

/// `+ship/hold`: the hold, good by good.
fn hold(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let Some(charter) = helm_of(ctx.w, actor) else {
        return Err(no_charter(ctx.w, actor));
    };
    let lines = {
        let Some(view) = hull_view(ctx.w, charter.hull) else {
            return Err(no_charter(ctx.w, actor));
        };
        let name = name_of(ctx.w, charter.hull);
        match with_readings(ctx, &view, |goods, readings| {
            gauges::hold_lines(&name, &view.row.mark, goods, readings).map_err(|e| e.to_string())
        }) {
            Ok(lines) => lines,
            Err(error) => {
                tracing::warn!(hull = charter.hull.0, %error, "tacsim: +ship/hold could not read the hold");
                vec![HOLD_DARK.to_owned()]
            }
        }
    };
    for line in lines {
        say(ctx, line);
    }
    Ok(())
}

/// The way through a ship's lock that `+ship/board` and `+ship/leave` take.
struct Lock {
    hull: ObjId,
    airlock: ObjId,
    gallery: ObjId,
}

/// **What `+ship/board` checks before `actor` crosses the lock** (D-18-34): in order — already
/// aboard, at a gallery, a live charter, the hull not under way and cradled at THIS gallery. The way
/// in, and the airlock's berths: whether one is free is the placement's to say.
/// `helm` is the ship that their commands go to.
fn board_open(
    w: &World,
    actor: ObjId,
    helm: Option<crate::port::coop::Helm>,
) -> Result<(Lock, SlotId), CmdError> {
    let aboard = w
        .module_state::<SpatialState>()
        .is_some_and(|st| matches!(st.parent_of(actor), SpatialParent::Interior { .. }));
    if aboard {
        return Err(CmdError::msg(ALREADY_ABOARD));
    }
    let here = w.get(actor).and_then(|o| o.location);
    let at_gallery = here.is_some_and(|room| {
        w.module_state::<TacsimStore>().is_some_and(|store| {
            store
                .port_maps()
                .any(|map| map.presentation == Some(room.0))
        })
    });
    let Some(gallery) = here.filter(|_| at_gallery) else {
        return Err(CmdError::msg(BOARD_WHERE));
    };
    // The lease gate (D-18-34): no live charter is the plain refusal, an ended
    // one included (lens 5: "You hold no charter."). Cut IC13: a graduate boards
    // on the title (`helm_of`).
    let Some(charter) = helm else {
        return Err(CmdError::msg(NO_CHARTER));
    };
    let name = name_of(w, charter.hull);
    // Doc 18 cut IC9 (lead ruling L14; reviewer F10): while a clearance is filed
    // the hull's people are fixed — a person boarding now would be missing from
    // the burn's occupants and the ticket's manifest.
    // Doc 18 cut IC14 row 11 (lead ruling L17): papers that do not read are treated
    // as filed, in their own words.
    if crate::port::voyage::voyage_dark(w, charter.hull) {
        return Err(CmdError::msg(
            crate::port::voyage::VOYAGE_DARK.replace("{name}", &name),
        ));
    }
    if crate::port::voyage::pending_of(w, charter.hull).is_some() {
        return Err(CmdError::msg(
            crate::port::voyage::LEAVE_CLEARED.replace("{name}", &name),
        ));
    }
    let Some(view) = hull_view(w, charter.hull) else {
        return Err(no_charter(w, actor));
    };
    match berth_of(w, charter.hull) {
        Berth::UnderWay => {
            return Err(CmdError::msg(UNDER_WAY_LOCK.replace("{name}", &name)));
        }
        Berth::Docked { map, .. } if map.presentation == Some(gallery.0) => {}
        Berth::Docked { .. } | Berth::Elsewhere => {
            return Err(CmdError::msg(NOT_HERE.replace("{name}", &name)));
        }
    }
    let slot = crate::port::hull::berths_slot(view.port.programme, view.interior);
    let (Some(airlock), Ok(slot)) = (view.airlock(), slot) else {
        tracing::error!(
            hull = charter.hull.0,
            "tacsim: +ship/board: the hull has no airlock or berths"
        );
        return Err(CmdError::msg(LOCK_STUCK));
    };
    let lock = Lock {
        hull: charter.hull,
        airlock,
        gallery,
    };
    Ok((lock, slot))
}

/// **`+ship/board`** (D-18-34): what [`board_open`] checks, then the interior placement in the
/// airlock's berths.
fn board(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let (lock, slot) = board_open(ctx.w, actor, helm_of(ctx.w, actor))?;
    let Lock {
        hull,
        airlock,
        gallery,
    } = lock;
    let name = name_of(ctx.w, hull);
    if let Err(error) = mush_sim::place_interior(ctx, actor, airlock, Some(slot)) {
        tracing::debug!(%error, "tacsim: +ship/board: the placement refused");
        return Err(CmdError::msg(LOCK_STUCK));
    }
    ctx.out
        .info(actor, format!("You cycle the lock into the {name}."));
    let text = RichText::new()
        .span(name_span(ctx.w, actor))
        .text(format!(" cycles through the lock into the {name}."));
    ctx.out
        .to_room_from(gallery, vec![actor], actor, narrative(text));
    let text = RichText::new()
        .span(name_span(ctx.w, actor))
        .text(" comes aboard through the outer door.");
    ctx.out
        .to_room_from(airlock, vec![actor], actor, narrative(text));
    ctx.show_room(actor, airlock);
    ctx.emit_world_event(&WorldEvent::Moved {
        who: actor,
        from: Some(gallery),
        to: airlock,
    });
    Ok(())
}

/// **What `+ship/leave` checks before `actor` crosses the lock** (D-18-34; L7: placement-gated,
/// not lease-gated): aboard a programme hull's airlock space, standing in the airlock, the hull
/// docked.
fn leave_open(w: &World, actor: ObjId) -> Result<Lock, CmdError> {
    let space = w
        .module_state::<SpatialState>()
        .and_then(|st| match st.parent_of(actor) {
            SpatialParent::Interior { space, .. } => Some(space),
            _ => None,
        });
    let Some(space) = space else {
        return Err(CmdError::msg(LEAVE_NOT_ABOARD));
    };
    let hull = hull_of_room(w, space)
        .filter(|(view, _)| view.airlock() == Some(space))
        .map(|(view, _)| view.hull())
        .ok_or_else(|| CmdError::msg(LEAVE_NOT_ABOARD))?;
    let name = name_of(w, hull);
    // Doc 18 cut IC9 (lead ruling L14): a burned hull never launches with its
    // pilot ashore, so nobody leaves while a clearance is filed.
    // Doc 18 cut IC14 row 11 (lead ruling L17): papers that do not read are treated
    // as filed, in their own words.
    if crate::port::voyage::voyage_dark(w, hull) {
        return Err(CmdError::msg(
            crate::port::voyage::VOYAGE_DARK.replace("{name}", &name),
        ));
    }
    if crate::port::voyage::pending_of(w, hull).is_some() {
        return Err(CmdError::msg(
            crate::port::voyage::LEAVE_CLEARED.replace("{name}", &name),
        ));
    }
    if w.get(actor).and_then(|o| o.location) != Some(space) {
        return Err(CmdError::msg(
            LEAVE_WHERE.replace("{airlock}", &name_of(w, space)),
        ));
    }
    let gallery = match berth_of(w, hull) {
        Berth::UnderWay => return Err(CmdError::msg(UNDER_WAY_LOCK.replace("{name}", &name))),
        Berth::Elsewhere => return Err(CmdError::msg(LEAVE_SEALED.replace("{name}", &name))),
        // Doc 20 cut SM.2 (decision 10): nobody steps out onto a pad.
        Berth::Docked { def, .. } if def.site.is_some() => {
            return Err(CmdError::msg(
                LEAVE_PAD
                    .replace("{name}", &name)
                    .replace("{port}", &port_name(def)),
            ));
        }
        Berth::Docked { map, .. } => map.presentation.map(ObjId),
    };
    let Some(gallery) = gallery else {
        tracing::error!(
            hull = hull.0,
            "tacsim: +ship/leave: the port map records no gallery"
        );
        return Err(CmdError::msg(LOCK_STUCK));
    };
    Ok(Lock {
        hull,
        airlock: space,
        gallery,
    })
}

/// The reader's own rigs of `hull` by slot, each with the word of `tv.status` for where it is.
/// `None` unless the reader commands her: `+tv/<n>` acts on that ship's rigs alone.
fn rigs_ambient(w: &World, reader: ObjId, view: &HullView<'_>) -> Option<serde_json::Value> {
    use crate::surface::{TvRecState, TvState};
    let hull = view.hull();
    if crate::port::coop::helm_of(w, reader)?.hull != hull {
        return None;
    }
    let store = w.module_state::<TacsimStore>()?;
    let rows: Vec<serde_json::Value> = crate::surface::act::operator_rigs(w, reader)
        .into_iter()
        .map(|rig| {
            let state = if crate::port::tv::in_bay_of(w, view, rig.tv) {
                TvState::Bay
            } else {
                match store.tv_rec(rig.tv) {
                    Some(TvRecState::Present(rec)) if rec.state != TvState::Bay => rec.state,
                    _ => TvState::Out,
                }
            };
            serde_json::json!({ "slot": rig.slot, "state": state })
        })
        .collect();
    Some(rows.into())
}

/// **`+ship/leave`** (D-18-34): what [`leave_open`] checks, then unplace (keep), move to the
/// gallery, and stamp its port (L15).
fn leave(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let Lock {
        hull,
        airlock,
        gallery,
    } = leave_open(ctx.w, actor)?;
    let name = name_of(ctx.w, hull);
    let ashore = put_ashore(
        ctx,
        actor,
        hull,
        gallery,
        "left the ship by the lock",
        |ctx: &mut Ctx<'_>| {
            let gallery_name = name_of(ctx.w, gallery);
            ctx.out.info(
                actor,
                format!("You cycle the lock out into the {gallery_name}."),
            );
            let text = RichText::new()
                .span(name_span(ctx.w, actor))
                .text(" cycles out through the outer door.");
            ctx.out
                .to_room_from(airlock, vec![actor], actor, narrative(text));
            gallery_line(ctx, actor, gallery, &name);
        },
    );
    if let Err(error) = ashore {
        tracing::error!(%error, "tacsim: +ship/leave: the lock would not cycle");
        return Err(CmdError::msg(LOCK_STUCK));
    }
    Ok(())
}

/// `"{who} comes ashore from the {name}."` to the gallery (`+ship/leave`'s line, and
/// the recall's, cut IC13).
pub(crate) fn gallery_line(ctx: &mut Ctx<'_>, who: ObjId, gallery: ObjId, name: &str) {
    let text = RichText::new()
        .span(name_span(ctx.w, who))
        .text(format!(" comes ashore from the {name}."));
    ctx.out
        .to_room_from(gallery, vec![who], who, narrative(text));
}

/// **Put one person ashore from a docked hull** (doc 18 cut IC13, factored out of
/// `+ship/leave`): the move to the gallery **first**, then `mush_sim::unplace`
/// (keeping the room) with `reason` — doc 18 cut IC14 row 19 (lead ruling L12): a
/// refused move leaves the person aboard and still placed, and a refused unplace moves
/// the person back where they stood (logged) — then `narrate` (the caller's lines,
/// said before the room is shown), `show_room`, `Moved { from: the person's room, to:
/// gallery }` and IC1's last-port stamp (L15: no `Moved` out of a port room happened,
/// so the stamp is this step's own), only once both succeeded. `Err` (nothing
/// narrated, nothing changed) when the move or the unplace refused.
///
/// # Errors
///
/// The refusal, as a sentence for the log.
pub(crate) fn put_ashore(
    ctx: &mut Ctx<'_>,
    person: ObjId,
    hull: ObjId,
    gallery: ObjId,
    reason: &str,
    narrate: impl FnOnce(&mut Ctx<'_>),
) -> Result<(), String> {
    let from = ctx.w.get(person).and_then(|o| o.location);
    ctx.w
        .move_to(person, gallery)
        .map_err(|error| format!("the move of #{} to the gallery refused: {error}", person.0))?;
    if let Err(error) = mush_sim::unplace(ctx, person, reason) {
        match from.map(|back| ctx.w.move_to(person, back)) {
            Some(Ok(())) => tracing::warn!(
                who = person.0,
                hull = hull.0,
                %error,
                "tacsim: a put-ashore's unplace refused; the person was moved back aboard"
            ),
            Some(Err(undo)) => tracing::error!(
                who = person.0,
                hull = hull.0,
                %undo,
                "tacsim: a refused put-ashore could not move the person back aboard"
            ),
            None => tracing::error!(
                who = person.0,
                hull = hull.0,
                %error,
                "tacsim: a put-ashore's unplace refused and the person had no room to go back to"
            ),
        }
        return Err(format!(
            "the unplace of #{} from #{} refused: {error}",
            person.0, hull.0
        ));
    }
    narrate(ctx);
    ctx.show_room(person, gallery);
    ctx.emit_world_event(&WorldEvent::Moved {
        who: person,
        from,
        to: gallery,
    });
    if let Some(port) = crate::ic_return::port_of_room(ctx.w, gallery)
        && let Err(error) = crate::ic_return::stamp(ctx.w, person, port)
    {
        tracing::warn!(who = person.0, port = port.id, %error, "tacsim: the last-port stamp did not write");
    }
    Ok(())
}

// ---- the look hook ------------------------------------------------------------

/// **The burn-and-reserve gauge** (doc 18 cut IC14 row 54; IC11 L21; Q-18-47), after
/// the tank line in the rooms whose instruments show the tank (the rooms
/// `interior.gauges` lists for `propellant`, other than the passage's manifest
/// slate): `{burn}` the filed passage's burn in tonnes, `{reserve}` what the tank
/// holds less that burn — or, once the burn has landed (its ticket exists, the tank
/// already debited), what the tank holds. Nothing is written.
pub const BURN_GAUGE: &str = "Burn for the filed plan: {burn} t; reserve after it: {reserve} t.";

/// [`BURN_GAUGE`] when no passage is filed.
pub const BURN_GAUGE_NONE: &str = "Burn for the filed plan: none filed.";

/// The compartment whose rooms carry the burn gauge.
const BURN_COMPARTMENT: &str = "propellant";

/// The room whose propellant reading is a manifest line, not a tank gauge.
const MANIFEST_ROOM: &str = "passage";

/// Whether the burn of passage `seq` has landed: its ticket reads (doc 18 cut IC14
/// row 54). `None` when the ticket cannot be read or names another key.
fn burn_landed(hook: &HookReadContext<'_>, hull: ObjId, seq: u32) -> Option<bool> {
    let handles = hook
        .world()
        .module_state::<crate::port::families::PortHandles>()?;
    let id = crate::port::families::TicketId { hull, seq };
    match hook.action_state(&handles.families.tickets, &id).ok()? {
        None => Some(false),
        Some(ticket) => (ticket.ticket_id() == id).then_some(true),
    }
}

/// Insert the burn gauge after the tank line of `lines` (doc 18 cut IC14 row 54):
/// one reading renders the tank as the room's only line; several render a heading
/// and one indented line per compartment, in `readings` order. `burn` is the filed
/// passage's burn and whether it has landed; `None` renders [`BURN_GAUGE_NONE`].
fn insert_burn_gauge(
    lines: &mut Vec<String>,
    goods: &GoodsTable,
    readings: &[Reading],
    burn: Option<(u64, bool)>,
) -> Result<(), String> {
    let Some((at, (_, comp, contents))) = readings
        .iter()
        .enumerate()
        .find(|(_, (id, _, _))| id.as_str() == BURN_COMPARTMENT)
    else {
        return Ok(());
    };
    let tank = gauges::single_qty(goods, comp, contents)
        .map_err(|e| e.to_string())?
        .unwrap_or(0);
    let line = match burn {
        Some((burn, landed)) => {
            let reserve = if landed {
                tank
            } else {
                tank.saturating_sub(burn)
            };
            BURN_GAUGE
                .replace("{burn}", &burn.to_string())
                .replace("{reserve}", &reserve.to_string())
        }
        None => BURN_GAUGE_NONE.to_owned(),
    };
    let (index, indent) = if readings.len() == 1 {
        (1, "")
    } else {
        (at.saturating_add(2), "  ")
    };
    let index = index.min(lines.len());
    lines.insert(index, format!("{indent}{line}"));
    Ok(())
}

/// **The hull rooms' status line and gauges** (18a §3; D-18-39): on a `look`
/// in a programme hull room, the status line, then — in a room some
/// `interior.gauges` list names — that room's gauge lines over exactly those
/// compartments, read from the hold's pools at look time (no vault → zeros). A
/// read or capacity error is one `{Instrument}: dark.` line. Nothing while the
/// layer is absent or disabled (a kept world that turns the layer off keeps its
/// hull rooms); nothing is written.
#[derive(Debug)]
pub struct ShipLook;

impl EventHook for ShipLook {
    fn look_rendered(
        &self,
        ctx: &HookReadContext<'_>,
        looker: ObjId,
        room: ObjId,
    ) -> Vec<RichText> {
        let w = ctx.world();
        let Some(store) = w.module_state::<TacsimStore>() else {
            return Vec::new();
        };
        if !store.enabled() {
            return Vec::new();
        }
        let Some((view, tid)) = hull_of_room(w, room) else {
            return Vec::new();
        };
        let mut lines = vec![status_line(w, &view)];
        // The compartments the gauges map lists for this room, in its order.
        let shown: Vec<(CanonicalId, Compartment)> = view
            .interior
            .gauges
            .iter()
            .filter(|(_, rooms)| rooms.contains(&tid))
            .filter_map(|(comp, _)| {
                view.logistics
                    .stowage
                    .get(comp)
                    .map(|def| (comp.clone(), Compartment::from_stowage(comp, def)))
            })
            .collect();
        if !shown.is_empty() {
            let label = gauges::room_instrument(&tid);
            let read = |endpoint: EndpointRef, good: &CanonicalId| {
                crate::port_tick::read_held_in(ctx, endpoint, good)
            };
            // Doc 18 cut IC14 row 54: the tank's rooms (not the manifest slate) carry
            // the burn gauge; an unreadable sailing plan shows no burn line at all.
            let burn_room =
                tid.as_str() != MANIFEST_ROOM
                    && view.interior.gauges.iter().any(|(comp, rooms)| {
                        comp.as_str() == BURN_COMPARTMENT && rooms.contains(&tid)
                    });
            let hull = view.hull();
            let burn = if burn_room && !crate::port::voyage::voyage_dark(w, hull) {
                match crate::port::voyage::pending_of(w, hull) {
                    None => Some(None),
                    // The burn has landed when its ticket exists; an unreadable
                    // ticket shows no burn line rather than a wrong reserve.
                    Some(pending) => burn_landed(ctx, hull, pending.seq)
                        .map(|landed| Some((pending.plan.burn_t, landed))),
                }
            } else {
                None
            };
            let rendered = store
                .goods()
                .ok_or_else(|| "the goods table is not loaded".to_owned())
                .and_then(|goods| {
                    let readings = readings_with(goods, shown, hold_vault(w, &view), &read)?;
                    let mut out =
                        gauges::room_lines(&tid, goods, &readings).map_err(|e| e.to_string())?;
                    if let Some(burn) = burn {
                        insert_burn_gauge(&mut out, goods, &readings, burn)?;
                    }
                    Ok(out)
                });
            match rendered {
                Ok(gauge_lines) => lines.extend(gauge_lines),
                Err(error) => {
                    tracing::warn!(room = room.0, %error, "tacsim: a hull gauge could not be read");
                    lines.push(format!("{label}: {DARK}."));
                }
            }
        }
        if tid.as_str() == crate::match_::ship_sim::ENGINEERING_ROOM_ID {
            lines.push(crate::match_::ship_sim::engineering_look_line(w, &view));
        } else if tid.as_str() == crate::match_::ship_sim::CREW_ROOM_ID {
            lines.push(crate::match_::ship_sim::crew_log_line(
                w,
                looker,
                view.hull(),
            ));
        } else if tid.as_str() == crate::match_::ship_sim::HOLD_ROOM_ID {
            lines.push(crate::match_::ship_sim::hold_console_line(
                view.class_word(),
            ));
        }
        lines
            .into_iter()
            .map(|line| RichText::new().text(line))
            .collect()
    }

    fn room_ambient(
        &self,
        ctx: &HookReadContext<'_>,
        looker: ObjId,
        room: ObjId,
    ) -> Vec<(SmolStr, serde_json::Value)> {
        let w = ctx.world();
        let Some(store) = w.module_state::<TacsimStore>() else {
            return Vec::new();
        };
        if !store.enabled() {
            return Vec::new();
        }
        if let Some((view, tid)) = hull_of_room(w, room) {
            let hull = view.hull();
            let (docked, settled_pad, port_entry) = match berth_of(w, hull) {
                Berth::Docked { map, def } => {
                    (true, def.site.is_some(), Some(map.entry.to_string()))
                }
                Berth::UnderWay | Berth::Elsewhere => (false, false, None),
            };
            let is_engineering = tid.as_str() == crate::match_::ship_sim::ENGINEERING_ROOM_ID;
            let is_hold = tid.as_str() == crate::match_::ship_sim::HOLD_ROOM_ID;
            let is_crew = tid.as_str() == crate::match_::ship_sim::CREW_ROOM_ID;
            let mut ambient = serde_json::json!({
                "mode": "interior",
                "hull_id": hull.to_string(),
                "hull_name": name_of(w, hull),
                "mark": view.row.mark,
                "unit": view.unit.to_string(),
                "class": view.class_word(),
                "room": tid.to_string(),
                "docked": docked,
                "settled_pad": settled_pad,
                "port": port_entry,
            });
            if let Some(obj) = ambient.as_object_mut() {
                if let Some(rigs) = rigs_ambient(w, looker, &view) {
                    obj.insert("rigs".to_owned(), rigs);
                }
                if is_engineering {
                    let spec = crate::match_::ship_sim::ShipSimSpec::for_unit(view.unit.as_str());
                    let (delay_s, _) = crate::match_::ship_sim::relay_status(w, hull);
                    obj.insert("has_ship_sim".to_owned(), serde_json::json!(true));
                    obj.insert("rig_name".to_owned(), serde_json::json!(spec.rig_name));
                    obj.insert("max_pods".to_owned(), serde_json::json!(spec.max_pods));
                    obj.insert("relay_delay_s".to_owned(), serde_json::json!(delay_s));
                }
                if is_hold {
                    obj.insert("has_hold_console".to_owned(), serde_json::json!(true));
                }
                if is_crew {
                    obj.insert("has_crew_log".to_owned(), serde_json::json!(true));
                }
            }
            return vec![(SmolStr::new_static("tacsim"), ambient)];
        }
        if let Some(map) = store.port_maps().find(|m| m.presentation == Some(room.0)) {
            let resolved_own = resolve_actor_hull(w, looker, Some(room), None);
            let own_hull_id = resolved_own.map(|r| r.hull);
            let docked = docked_hulls_at_gallery(w, looker, room, own_hull_id);
            let docked_count = docked.len();
            let (own_hull, own_hull_name, own_hull_docked_here) = match own_hull_id {
                Some(h) => (
                    Some(h.to_string()),
                    Some(name_of(w, h)),
                    docked.contains(&h),
                ),
                None => (None, None, false),
            };
            return vec![(
                SmolStr::new_static("tacsim"),
                serde_json::json!({
                    "mode": "berth_gallery",
                    "port_entry": map.entry.to_string(),
                    "docked_count": docked_count,
                    "own_hull": own_hull,
                    "own_hull_name": own_hull_name,
                    "own_hull_docked_here": own_hull_docked_here,
                }),
            )];
        }
        let sim_role = crate::match_::centre::room_role(w, room).or_else(|| {
            crate::match_::centre::pod_slot(w, room)
                .map(|(team, _)| crate::match_::centre::CentreRoom::Team(team))
        });
        if let Some(role) = sim_role {
            let room_word = match role {
                crate::match_::centre::CentreRoom::Lobby => "lobby",
                crate::match_::centre::CentreRoom::Team(p)
                    if p == crate::arena::state::PartyId::RED =>
                {
                    "red"
                }
                crate::match_::centre::CentreRoom::Team(_) => "blue",
            };
            let in_pod = crate::match_::centre::pod_slot(w, room).is_some();
            if let Some(centre) = crate::match_::centre_of(w) {
                let mut my_team: Option<&'static str> = None;
                let mut my_slot: Option<u8> = None;
                let mut my_unit: Option<String> = None;
                for s in &centre.slots {
                    if s.pilot == looker {
                        my_team = Some(if s.team == crate::arena::state::PartyId::RED {
                            "red"
                        } else {
                            "blue"
                        });
                        my_slot = Some(s.index);
                        my_unit = Some(slot_unit_id(
                            w,
                            &centre.arena,
                            s.unit_type.as_deref(),
                            s.team,
                            s.index,
                        ));
                        break;
                    }
                }
                return vec![(
                    SmolStr::new_static("tacsim"),
                    serde_json::json!({
                        "mode": "simulator",
                        "room": room_word,
                        "in_pod": in_pod,
                        "match_state": centre.state.as_str(),
                        "ai_fill": centre.ai_side_size,
                        "my_team": my_team,
                        "my_slot": my_slot,
                        "my_unit": my_unit,
                    }),
                )];
            }
        }
        Vec::new()
    }
}

fn slot_unit_id(
    w: &World,
    arena: &str,
    picked: Option<&str>,
    team: crate::arena::state::PartyId,
    index: u8,
) -> String {
    if let Some(picked) = picked {
        return picked.to_owned();
    }
    CanonicalId::new(arena)
        .ok()
        .and_then(|aid| {
            let s = w.module_state::<TacsimStore>()?;
            let def = s.definitions().arenas.get(&aid)?;
            def.tanks
                .iter()
                .filter(|t| t.team == team)
                .nth(usize::from(index.saturating_sub(1)))
                .map(|t| t.unit.to_string())
        })
        .unwrap_or_else(|| crate::definitions::content::LINE_TANK.to_owned())
}

/// Resolved active ship for `actor` in contextual client sync feeds (`port.trade`,
/// berth gallery ambient/rosters).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) struct ResolvedActorHull {
    pub hull: ObjId,
    pub standing_word: &'static str,
    pub charter_contract: Option<mush_economy::ContractId>,
}

/// **What `actor` sails**, worked out once: the fleet desk asks about each of up to 16 hulls, and
/// each answer needs all of it (doc 53c §3.2). Whoever asks about one hull asks a fresh one.
pub(crate) struct Sails {
    pub(crate) actor: ObjId,
    /// The hull their `+ship` commands go to.
    pub(crate) helm: Option<crate::port::coop::Helm>,
    charter: Option<crate::port::coop::Charter>,
    /// The fleet's hull, the ferry and the hauler that they are given to sail.
    posts: [Option<ObjId>; 3],
    /// The hulls whose holds they may trade from.
    pub(crate) trade: Vec<ObjId>,
}

impl Sails {
    pub(crate) fn of(w: &World, actor: ObjId) -> Self {
        Self {
            actor,
            helm: helm_of(w, actor),
            charter: crate::port::coop::live_charter(w, actor),
            posts: [
                crate::relay_mobile::assigned_hull(w, actor),
                crate::port::pools::ferry_hull(w, actor),
                crate::port::hauler::hauler_hull(w, actor),
            ],
            trade: crate::port::coop::trade_hulls(w, actor),
        }
    }

    /// On what standing they have `hull`.
    pub(crate) fn standing(&self, hull: ObjId) -> ResolvedActorHull {
        let charter = self.charter.filter(|charter| charter.hull == hull);
        let standing_word = if charter.is_some() {
            "charter"
        } else if self.posts.contains(&Some(hull)) {
            "fleet"
        } else if self.trade.contains(&hull) || self.helm.is_some_and(|helm| helm.hull == hull) {
            // The helm's hull too: an organization's pilot may fly her and not trade her hold.
            "title"
        } else {
            CREW
        };
        ResolvedActorHull {
            hull,
            standing_word,
            charter_contract: charter.map(|charter| charter.contract),
        }
    }

    /// **Whether they operate `hull`**: by charter, assignment, title or trade. It stays so while
    /// they are held captive, as `+ship` shows them.
    pub(crate) fn operates(&self, hull: ObjId) -> bool {
        self.standing(hull).standing_word != CREW
    }

    /// **Whether they are crew of `hull`**: they operate her or hold a seat aboard. A visitor, a
    /// passenger, a stowaway and a captive are not, wherever they stand.
    fn crews(&self, w: &World, hull: ObjId) -> bool {
        crate::field::crew::held(w, self.actor).is_none()
            && (self.operates(hull)
                || w.module_state::<SpatialState>()
                    .and_then(|st| st.assignments.get(&hull))
                    .is_some_and(|a| a.seats.values().any(|seat| seat.actor == self.actor)))
    }

    /// **Whether they hold authorized crew or operator standing on `hull` to read its full
    /// itemized cargo manifest in `port.trade`** (`P2-TSW-45`): staff, charter/fleet/title/trade
    /// operators, or actors seated at a bridge/station billet on `hull` — excluding visitors,
    /// passengers, stowaways, and held captives (`crate::field::crew::held`).
    pub(crate) fn may_view_stowage(&self, w: &World, hull: ObjId) -> bool {
        crate::commands::is_staff(w, self.actor) || self.crews(w, hull)
    }

    /// Whether `port.fleet` may tell them of `hull`. A captive sees the ships that are theirs, as
    /// `+ship` has it, and not one they had a station on (B-504).
    pub(crate) fn may_see(&self, w: &World, hull: ObjId) -> bool {
        self.operates(hull) || self.may_view_stowage(w, hull)
    }

    /// Whether `hull` is the ship that `port.trade` shows them, or can become it when she docks or
    /// leaves: [`Self::active`] chooses among these.
    pub(crate) fn may_have_active(&self, w: &World, hull: ObjId) -> bool {
        self.trade.contains(&hull)
            || self.helm.is_some_and(|helm| helm.hull == hull)
            || w.get(self.actor)
                .and_then(|person| hull_of_room(w, person.location?))
                .is_some_and(|(view, _)| view.hull() == hull)
    }

    /// Resolve their active hull using contextual priority (`CS-H3`):
    /// 1. The hull they are physically aboard (`hull_of_room`), including crew aboard another
    ///    captain's ship.
    /// 2. A hull they trade from that is docked at the current berth gallery or market venue.
    /// 3. Fallback to the helm's hull, then the first they trade from.
    pub(crate) fn active(
        &self,
        w: &World,
        room: Option<ObjId>,
        venue: Option<&mush_market::MarketId>,
    ) -> Option<ResolvedActorHull> {
        let aboard = || Some(hull_of_room(w, room?)?.0.hull());
        let docked = |here: &dyn Fn(&PortMap, &PortDef) -> bool| {
            let at = |hull: &ObjId| match berth_of(w, *hull) {
                Berth::Docked { map, def } => here(map, def),
                Berth::UnderWay | Berth::Elsewhere => false,
            };
            self.trade.iter().copied().find(at)
        };
        aboard()
            .or_else(|| {
                let gallery = room?.0;
                docked(&|map, _| map.presentation == Some(gallery))
            })
            .or_else(|| {
                let venue = venue?.as_str();
                docked(&|_, def| def.venue.as_str() == venue)
            })
            .or_else(|| self.helm.map(|helm| helm.hull))
            .or_else(|| self.trade.first().copied())
            .map(|hull| self.standing(hull))
    }
}

/// The standing of somebody who is no more than crew.
const CREW: &str = "crew";

/// [`Sails::active`] of `actor`.
pub(crate) fn resolve_actor_hull(
    w: &World,
    actor: ObjId,
    room: Option<ObjId>,
    venue: Option<&mush_market::MarketId>,
) -> Option<ResolvedActorHull> {
    Sails::of(w, actor).active(w, room, venue)
}

/// [`Sails::may_view_stowage`] of `actor`.
pub(crate) fn may_view_stowage(w: &World, actor: ObjId, hull: ObjId) -> bool {
    Sails::of(w, actor).may_view_stowage(w, hull)
}

/// Whether `actor` is crew of `hull`: they operate her or hold a seat aboard, and are nobody's
/// captive.
pub(crate) fn is_crew_of(w: &World, actor: ObjId, hull: ObjId) -> bool {
    Sails::of(w, actor).crews(w, hull)
}

/// Where a ship is, in one word (B-540). `port.fleet` and `port.trade` both send it.
pub(crate) fn berth_state(w: &World, hull: ObjId, berth: &Berth<'_>) -> &'static str {
    match berth {
        Berth::Docked { def, .. } if is_hangar_port(def) => "docked",
        Berth::Docked { .. } => "settled",
        Berth::UnderWay if off_the_lanes(w, hull) => "free_flight",
        Berth::UnderWay => "under_way",
        Berth::Elsewhere => "elsewhere",
    }
}

/// Of a ship `+ship` does not act on: `{name}` is the one it does.
pub(crate) const COMMANDS_OTHER: &str = "Your +ship commands go to the {name}.";

/// **Why the `+ship/order` and `+ship/undock` of whoever sails `sails` do not reach `hull`**: the
/// gate both pass first, then the one ship that `helm_of` names. `None` when they do.
pub(crate) fn command_refusal(w: &World, sails: &Sails, hull: ObjId) -> Option<String> {
    use crate::field::crew::{Gate, refusal};
    if let Some(line) = refusal(w, sails.actor, Gate::Operate) {
        return Some(line);
    }
    match sails.helm {
        Some(helm) if helm.hull == hull => None,
        Some(helm) => Some(COMMANDS_OTHER.replace("{name}", &name_of(w, helm.hull))),
        None => Some(no_charter(w, sails.actor).to_string()),
    }
}

/// Of a ship that `+ship/leave` does not leave: `{name}` is the one it does.
pub(crate) const ABOARD_OTHER: &str = "You are aboard the {name}.";

/// **Why `+ship/board` does not take whoever sails `sails` aboard `hull` now**: the gate it passes
/// first, what [`board_open`] checks, then the one ship that it boards. `None` when it does, but for a
/// lock that will not cycle or berths that are full.
pub(crate) fn board_refusal(w: &World, sails: &Sails, hull: ObjId) -> Option<String> {
    let actor = sails.actor;
    let boarded = board_open(w, actor, sails.helm).map(|(lock, _)| lock.hull);
    lock_refusal(w, actor, hull, boarded, COMMANDS_OTHER)
}

/// **Why `+ship/leave` does not take `actor` off `hull` now**, as [`board_refusal`] has it.
pub(crate) fn leave_refusal(w: &World, actor: ObjId, hull: ObjId) -> Option<String> {
    let left = leave_open(w, actor).map(|lock| lock.hull);
    lock_refusal(w, actor, hull, left, ABOARD_OTHER)
}

/// The refusal of a command through a lock that would cross `taken`'s, asked about `hull`: `other`
/// says that it is another ship's.
fn lock_refusal(
    w: &World,
    actor: ObjId,
    hull: ObjId,
    taken: Result<ObjId, CmdError>,
    other: &str,
) -> Option<String> {
    use crate::field::crew::{Gate, refusal};
    if let Some(line) = refusal(w, actor, Gate::Move) {
        return Some(line);
    }
    match taken {
        Ok(ship) if ship == hull => None,
        Ok(ship) => Some(other.replace("{name}", &name_of(w, ship))),
        Err(refused) => Some(refused.to_string()),
    }
}

/// **Whether `actor`, whose ship `hull` is, may set her posture now** (`+ship/posture <word>`).
///
/// # Errors
///
/// [`crate::posture::order::ship_open`]'s.
pub(crate) fn posture_open(w: &World, actor: ObjId, hull: ObjId) -> Result<(), CmdError> {
    let aboard = crate::port::voyage::aboard(w, hull, actor);
    crate::posture::order::ship_open(w, actor, &posture_name(w, hull), aboard)
}

/// How the lines of `+ship/posture` name a ship.
fn posture_name(w: &World, hull: ObjId) -> String {
    format!("The {}", name_of(w, hull))
}

/// All live (non-`GOING`, and non-`DARK` unless `looker` is staff or owns the hull) hulls
/// currently docked at `room`'s berth gallery across programme hulls, yard hulls,
/// yard-commissioned ships (`owned::ships`), and EX.10 NPC haulers (`VCC-01`/`VCC-02`), sorted
/// and deduplicated by `ObjId` (`CS-H3`, `P2-TSW-45`).
fn docked_hulls_at_gallery(
    w: &World,
    looker: ObjId,
    room: ObjId,
    own_hull: Option<ObjId>,
) -> Vec<ObjId> {
    let mut hulls: Vec<ObjId> = crate::port::coop::programme_ports(w)
        .into_iter()
        .flat_map(|p| p.map.hulls.iter().map(|r| ObjId(r.hull)))
        .chain(
            crate::port::yard::yards(w)
                .into_iter()
                .flat_map(|y| y.row.hulls.iter().map(|r| ObjId(r.hull))),
        )
        .chain(crate::port::owned::ships(w))
        .collect();
    hulls.sort_unstable();
    hulls.dedup();
    let trade = crate::port::coop::trade_hulls(w, looker);
    hulls.retain(|&h| {
        gallery_names(w, looker, own_hull, &trade, h)
            && matches!(
                berth_of(w, h),
                Berth::Docked { map: bm, .. } if bm.presentation == Some(room.0)
            )
    });
    hulls
}

/// Whether the roster of a berth gallery may name `hull` to `looker`: a dark one only to staff and
/// to those who have her as `own_hull` or in `trade`, the hulls they trade from.
pub(crate) fn gallery_names(
    w: &World,
    looker: ObjId,
    own_hull: Option<ObjId>,
    trade: &[ObjId],
    hull: ObjId,
) -> bool {
    w.get(hull).is_some_and(|o| {
        !o.flags.contains(mush_core::Flags::GOING)
            && (!o.flags.contains(mush_core::Flags::DARK)
                || own_hull == Some(hull)
                || trade.contains(&hull)
                || crate::commands::is_staff(w, looker))
    })
}

/// The port whose berth gallery `room` is.
pub(crate) fn gallery_port(store: &TacsimStore, room: ObjId) -> Option<&PortMap> {
    store
        .port_maps()
        .find(|map| map.presentation == Some(room.0))
}

/// Structured berth gallery roster (`docked_hulls` and actor charter summary)
/// when `room` is a port presentation gallery (`None` elsewhere). Served over
/// pulled `port.trade` rather than `RoomView.ambient` so `ambient` stays scalar
/// and well within `MAX_AMBIENT_BYTES`.
pub(crate) fn berth_gallery_json(
    w: &World,
    store: &TacsimStore,
    looker: ObjId,
    room: ObjId,
) -> Option<serde_json::Value> {
    let map = gallery_port(store, room)?;
    let resolved_own = resolve_actor_hull(w, looker, Some(room), None);
    let own_hull_id = resolved_own.map(|r| r.hull);
    let docked = docked_hulls_at_gallery(w, looker, room, own_hull_id);
    let docked_count = docked.len();

    // Prioritize `looker`'s own docked hull first inside the 16-row cap so a crowded
    // gallery never hides the viewer's own ship.
    let mut ordered = Vec::with_capacity(docked.len().min(16));
    if let Some(own) = own_hull_id
        && docked.contains(&own)
    {
        ordered.push(own);
    }
    for &h in &docked {
        if ordered.len() >= 16 {
            break;
        }
        if Some(h) != own_hull_id {
            ordered.push(h);
        }
    }

    let mut docked_hulls = Vec::with_capacity(ordered.len());
    for h in ordered {
        let (mark, unit) = match hull_view(w, h) {
            Some(hv) => (hv.row.mark.clone(), hv.unit.to_string()),
            None => (String::new(), String::new()),
        };
        docked_hulls.push(serde_json::json!({
            "id": h.to_string(),
            "name": name_of(w, h),
            "mark": mark,
            "unit": unit,
        }));
    }

    let (own_hull, own_hull_name, own_hull_docked_here) = match own_hull_id {
        Some(h) => (
            Some(h.to_string()),
            Some(name_of(w, h)),
            docked.contains(&h),
        ),
        None => (None, None, false),
    };
    Some(serde_json::json!({
        "port_entry": map.entry.to_string(),
        "docked_count": docked_count,
        "docked_hulls": docked_hulls,
        "own_hull": own_hull,
        "own_hull_name": own_hull_name,
        "own_hull_docked_here": own_hull_docked_here,
    }))
}

/// Structured simulator lobby/team/pod roster (`slots`, `match_state`, `my_unit`)
/// when `room` is part of the simulator centre (`None` elsewhere). Served over
/// pulled `port.trade` rather than `RoomView.ambient`.
pub(crate) fn simulator_lobby_json(
    w: &World,
    looker: ObjId,
    room: ObjId,
) -> Option<serde_json::Value> {
    // Wave 196: ships carry their own hull-isolated combat simulator bay in Engineering.
    if let Some((view, tid)) = hull_of_room(w, room)
        && tid.as_str() == crate::match_::ship_sim::ENGINEERING_ROOM_ID
    {
        return Some(crate::match_::ship_sim::bay_json(w, looker, &view));
    }
    let sim_role = crate::match_::centre::room_role(w, room).or_else(|| {
        crate::match_::centre::pod_slot(w, room)
            .map(|(team, _)| crate::match_::centre::CentreRoom::Team(team))
    })?;
    let centre = crate::match_::centre_of(w)?;
    let room_word = match sim_role {
        crate::match_::centre::CentreRoom::Lobby => "lobby",
        crate::match_::centre::CentreRoom::Team(p) if p == crate::arena::state::PartyId::RED => {
            "red"
        }
        crate::match_::centre::CentreRoom::Team(_) => "blue",
    };
    let in_pod = crate::match_::centre::pod_slot(w, room).is_some();
    let mut my_team: Option<&'static str> = None;
    let mut my_slot: Option<u8> = None;
    let mut my_unit: Option<String> = None;
    let mut slots_json = Vec::with_capacity(centre.slots.len());
    for s in &centre.slots {
        let side_word = if s.team == crate::arena::state::PartyId::RED {
            "red"
        } else {
            "blue"
        };
        let unit_id = slot_unit_id(w, &centre.arena, s.unit_type.as_deref(), s.team, s.index);
        if s.pilot == looker {
            my_team = Some(side_word);
            my_slot = Some(s.index);
            my_unit = Some(unit_id.clone());
        }
        slots_json.push(serde_json::json!({
            "team": side_word,
            "index": s.index,
            "pilot": s.pilot.to_string(),
            "pilot_name": name_of(w, s.pilot),
            "unit": unit_id,
            "seated": s.is_seated() && !s.left,
        }));
    }
    Some(serde_json::json!({
        "is_ship_sim": false,
        "room": room_word,
        "in_pod": in_pod,
        "arena": centre.arena.as_str(),
        "match_state": centre.state.as_str(),
        "ai_fill": centre.ai_side_size,
        "my_team": my_team,
        "my_slot": my_slot,
        "my_unit": my_unit,
        "slots": slots_json,
        "tournaments": crate::match_::ship_sim::tournaments_json(w, looker),
    }))
}

/// The most sales of one hold that `stowage` lists: more than a hold sells in one run.
const MAX_SALES_LISTED: usize = 64;

struct StowageItemCtx<'a, 'c> {
    ctx: &'a HookReadContext<'c>,
    w: &'a World,
    store: &'a TacsimStore,
    goods: &'a crate::definitions::goods::GoodsTable,
    mass_id: &'a CanonicalId,
    vol_id: &'a CanonicalId,
    actor: ObjId,
    vault_id: Option<u64>,
}

/// Build one enriched stowage item JSON row with unit/total mass, volume, catalog description,
/// what the viewer paid (`avg_cost_minor`, `total_cost_minor`, `cost_source`), and how much of
/// `qty` one `@inv/move` can take (`movable_qty`): the loose units nothing holds, so never a lot
/// or a part, and `0` where they cannot be read.
fn build_stowage_item_json(
    ic: &StowageItemCtx<'_, '_>,
    good_id: &CanonicalId,
    qty: u64,
) -> serde_json::Value {
    let def = ic.goods.good(good_id);
    let label = def.map_or_else(|| good_id.as_str().to_owned(), |g| g.label.clone());
    let category = def
        .and_then(|g| g.family.as_ref().map(|f| f.as_str().to_owned()))
        .unwrap_or_else(|| {
            def.map_or("trade", |g| match g.class {
                crate::definitions::goods::GoodClass::Trade => "trade",
                crate::definitions::goods::GoodClass::ShipSupply => "ship_supply",
                crate::definitions::goods::GoodClass::Part => "part",
                crate::definitions::goods::GoodClass::Kit => "kit",
            })
            .to_owned()
        });
    let unit = def.map_or("t", |g| g.ledger_unit.as_str());
    let stowage = def.map_or("stow.bulk", |g| g.stowage.as_str());
    let unit_mass_kg = def
        .and_then(|g| g.measures.get(ic.mass_id).copied())
        .unwrap_or(0);
    let unit_volume_l = def
        .and_then(|g| g.measures.get(ic.vol_id).copied())
        .unwrap_or(0);
    let total_mass_kg = unit_mass_kg.saturating_mul(qty);
    let total_volume_l = unit_volume_l.saturating_mul(qty);
    let reference_minor = def
        .map(|g| {
            i64::try_from(g.reference_major)
                .unwrap_or(i64::MAX)
                .saturating_mul(100)
        })
        .unwrap_or(0);
    let note = def.map_or("", |g| g.note.as_str());
    let basis = crate::port::bulletin::resolve_cost_basis(
        ic.store,
        ic.actor,
        ic.vault_id,
        good_id.as_str(),
        qty,
    );
    let movable_qty = ic.vault_id.map_or(0, |vault| {
        let endpoint = EndpointRef(mush_economy::VaultId(vault));
        crate::port::site_map::SurfaceReads::available(ic.ctx, endpoint, good_id).unwrap_or(0)
    });
    let avg_cost_text = basis
        .avg_cost_minor
        .map(|m| crate::port::board::money(ic.w, mush_economy::Amount::from_minor(m)));
    let total_cost_text = basis
        .total_cost_minor
        .map(|m| crate::port::board::money(ic.w, mush_economy::Amount::from_minor(m)));

    serde_json::json!({
        "good": good_id.as_str(),
        "label": label,
        "category": category,
        "unit": unit,
        "stowage": stowage,
        "qty": qty,
        "movable_qty": movable_qty,
        "unit_mass_kg": unit_mass_kg,
        "unit_volume_l": unit_volume_l,
        "total_mass_kg": total_mass_kg,
        "total_volume_l": total_volume_l,
        "reference_minor": reference_minor,
        "note": note,
        "avg_cost_minor": basis.avg_cost_minor,
        "avg_cost_text": avg_cost_text,
        "total_cost_minor": basis.total_cost_minor,
        "total_cost_text": total_cost_text,
        "cost_source": basis.cost_source,
    })
}

/// **What the port where `actor` stands pays them most for `good` out of `hold` now**
/// ([`mush_market::best_bid`]), wherever that bid is in the pages of the listings. Null when they can
/// sell it into none. `can_sell` is the gate of `+market/sell <listing>=all`
/// ([`mush_market::may_sell_all`]), and `sell_waits` says that a closed one opens by itself
/// ([`mush_market::sale_waits`]), so a client that sells a whole hold waits and goes on.
fn bid_here_json(
    ctx: &HookReadContext<'_>,
    w: &World,
    actor: ObjId,
    hold: Option<mush_economy::VaultId>,
    good: &CanonicalId,
) -> serde_json::Value {
    let best = || {
        let (venue, _) = crate::port_trade_feed::resolve_actor_venue(w, actor);
        mush_market::best_bid(ctx, actor, &venue?, EndpointRef(hold?), good)
    };
    let Some((bid, units)) = best() else {
        return serde_json::Value::Null;
    };
    let summary = mush_market::summarize_listing(w, bid);
    let instrument = summary.instrument.as_ref();
    let here = mush_market::Presence::Here;
    let refused = mush_market::may_sell_all(ctx, actor, bid.id, here).err();
    serde_json::json!({
        "can_sell": refused.is_none(),
        "sell_blocked_text": refused.as_ref().map(ToString::to_string),
        "sell_waits": refused.as_ref().is_some_and(mush_market::sale_waits),
        "listing": bid.id.0,
        "party": crate::port_trade_feed::party_of(bid),
        "unit_price_minor": summary.price.minor(),
        "price_text": crate::port_trade_feed::format_price(w, instrument, summary.price),
        "qty": units,
        "net_unit_minor": mush_market::fees::bid_net_unit(w, bid).map(|net| net.minor()),
    })
}

/// Structured stowage gauges for `view` (cargo mass/volume, reaction mass tankage,
/// and crew stores), read via the live typed-state snapshot. Returns `None` if
/// the goods table or any pool cannot be read right now.
pub(crate) fn hull_stowage_json(
    ctx: &HookReadContext<'_>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    view: &HullView<'_>,
) -> Option<serde_json::Value> {
    let goods = store.goods()?;
    let read = |endpoint: EndpointRef, good: &CanonicalId| {
        crate::port_tick::read_held_in(ctx, endpoint, good)
    };
    let vault = hold_vault(w, view);
    let vault_id = vault.map(|v| v.0);
    let readings = readings_with(goods, compartments(view), vault, &read).ok()?;
    let mass_id = CanonicalId::new(crate::definitions::logistics::MASS_KG).ok()?;
    let vol_id = CanonicalId::new(crate::definitions::logistics::VOLUME_L).ok()?;
    let item_ctx = StowageItemCtx {
        ctx,
        w,
        store,
        goods,
        mass_id: &mass_id,
        vol_id: &vol_id,
        actor,
        vault_id,
    };
    let mut cargo_kg: u64 = 0;
    let mut cargo_limit_kg: u64 = 0;
    let mut cargo_l: u64 = 0;
    let mut cargo_limit_l: u64 = 0;
    let mut tank_kg: u64 = 0;
    let mut tank_limit_kg: u64 = 0;
    let mut stores_days: u64 = 0;
    let mut stores_limit_days: u64 = 0;
    let mut items = Vec::new();
    let mut supplies = Vec::new();
    // A good whose stowage is in none of these has no place aboard (`market::plan_check`).
    let accepts: std::collections::BTreeSet<&str> = readings
        .iter()
        .flat_map(|(_, comp, _)| comp.accepts.iter().map(CanonicalId::as_str))
        .collect();
    for (comp_id, comp, contents) in &readings {
        let comp_load = crate::port::capacity::load(goods, comp, contents).ok()?;
        match comp_id.as_str() {
            "cargo" => {
                cargo_kg = comp_load.get(&mass_id).copied().unwrap_or(0);
                cargo_limit_kg = comp.limits.get(&mass_id).copied().unwrap_or(0);
                cargo_l = comp_load.get(&vol_id).copied().unwrap_or(0);
                cargo_limit_l = comp.limits.get(&vol_id).copied().unwrap_or(0);
                for (good_id, qty) in contents {
                    let mut item = build_stowage_item_json(&item_ctx, good_id, *qty);
                    item["bid_here"] = bid_here_json(ctx, w, actor, vault, good_id);
                    let sold = vault.map_or(0, |hold| {
                        mush_market::being_handed_over(ctx, actor, EndpointRef(hold), good_id)
                    });
                    item["handing_over_qty"] = sold.into();
                    items.push(item);
                }
            }
            "propellant" => {
                tank_kg = comp_load.get(&mass_id).copied().unwrap_or(0);
                tank_limit_kg = comp.limits.get(&mass_id).copied().unwrap_or(0);
                for (good_id, qty) in contents {
                    if *qty > 0 {
                        supplies.push(build_stowage_item_json(&item_ctx, good_id, *qty));
                    }
                }
            }
            "provisions" => {
                if let Some((_good, qty, cap)) =
                    crate::port::gauges::single_reading(goods, comp, contents).ok()?
                {
                    stores_days = qty;
                    stores_limit_days = cap;
                }
                for (good_id, qty) in contents {
                    if *qty > 0 {
                        supplies.push(build_stowage_item_json(&item_ctx, good_id, *qty));
                    }
                }
            }
            _ => {}
        }
    }
    let charter_locked =
        vault.is_some_and(|v| crate::port::proceeds::is_chartered_hold(w, EndpointRef(v)));
    let sales: Vec<_> = vault
        .into_iter()
        .flat_map(|hold| mush_market::sales_out_of(w, actor, EndpointRef(hold), MAX_SALES_LISTED))
        .map(|(id, net)| serde_json::json!({ "id": id.0, "net_minor": net.minor() }))
        .collect();
    Some(serde_json::json!({
        "vault_id": vault_id,
        "accepts": accepts,
        "sales": sales,
        "charter_locked": charter_locked,
        "stays_aboard": charter_locked.then_some(crate::port::market::MOVE_CHARTER_CARGO),
        "cargo_kg": cargo_kg,
        "cargo_limit_kg": cargo_limit_kg,
        "cargo_l": cargo_l,
        "cargo_limit_l": cargo_limit_l,
        "tank_kg": tank_kg,
        "tank_limit_kg": tank_limit_kg,
        "stores_days": stores_days,
        "stores_limit_days": stores_limit_days,
        "items": items,
        "supplies": supplies,
    }))
}

/// Projects the actor's port storage locker at `venue` (capacity, daily rent, arrears,
/// vault endpoint id, and itemized stored lots) for the `port.trade` feed (Wave H). `None` when a
/// good in it does not read, as [`hull_stowage_json`] answers for a hold: at a port the clients take
/// a null locker for one that cannot be read, not for none (B-432).
pub(crate) fn locker_stowage_json(
    ctx: &HookReadContext<'_>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    venue: &mush_market::MarketId,
) -> Option<serde_json::Value> {
    let goods = store.goods()?;
    let mass_id = CanonicalId::new(crate::definitions::logistics::MASS_KG).ok()?;
    let vol_id = CanonicalId::new(crate::definitions::logistics::VOLUME_L).ok()?;
    let Some(record) = crate::port::locker::locker_of(w, actor, venue) else {
        return Some(serde_json::json!({
            "open": false,
            "venue": venue.as_str(),
            "vault_id": serde_json::Value::Null,
            "mass_kg": 0,
            "mass_limit_kg": crate::port::locker::LOCKER_KG,
            "volume_l": 0,
            "volume_limit_l": crate::port::locker::LOCKER_L,
            "rate_minor": 0,
            "rate_text": crate::port::board::money(w, mush_economy::Amount::from_minor(0)),
            "arrears_minor": 0,
            "arrears_text": crate::port::board::money(w, mush_economy::Amount::from_minor(0)),
            "items": [],
        }));
    };
    let endpoint = EndpointRef(mush_economy::VaultId(record.vault));
    let item_ctx = StowageItemCtx {
        ctx,
        w,
        store,
        goods,
        mass_id: &mass_id,
        vol_id: &vol_id,
        actor,
        vault_id: Some(record.vault),
    };
    let mut mass_kg: u64 = 0;
    let mut volume_l: u64 = 0;
    let mut items = Vec::new();
    for good in &goods.goods {
        let qty = crate::port_tick::read_held_in(ctx, endpoint, &good.id).ok()?;
        if qty == 0 {
            continue;
        }
        mass_kg = mass_kg.saturating_add(good.mass_kg_per_unit().unwrap_or(0).saturating_mul(qty));
        let unit_vol = good.measures.get(&vol_id).copied().unwrap_or(0);
        volume_l = volume_l.saturating_add(unit_vol.saturating_mul(qty));
        let mut item = build_stowage_item_json(&item_ctx, &good.id, qty);
        item["handing_over_qty"] =
            mush_market::being_handed_over(ctx, actor, endpoint, &good.id).into();
        items.push(item);
    }
    let rate_minor = crate::port::locker::daily_rent_minor(mass_kg);
    let ns = crate::port::berth::locker_namespace(venue.as_str(), actor);
    let arrears_minor =
        crate::port::berth::arrears_of(w, &mush_org::PrincipalId::Object(actor), &ns);
    Some(serde_json::json!({
        "open": true,
        "venue": venue.as_str(),
        "vault_id": record.vault,
        "mass_kg": mass_kg,
        "mass_limit_kg": crate::port::locker::LOCKER_KG,
        "volume_l": volume_l,
        "volume_limit_l": crate::port::locker::LOCKER_L,
        "rate_minor": rate_minor,
        "rate_text": crate::port::board::money(w, mush_economy::Amount::from_minor(rate_minor)),
        "arrears_minor": arrears_minor,
        "arrears_text": crate::port::board::money(w, mush_economy::Amount::from_minor(arrears_minor)),
        "items": items,
    }))
}

/// Register [`ShipLook`] on the `LookRendered` and `RoomAmbient` points.
///
/// # Errors
///
/// Never today; the `Result` is the registrar's shape.
pub fn register_hooks(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let hook: Arc<dyn EventHook> = Arc::new(ShipLook);
    reg.hook(HookPoint::LookRendered, Arc::clone(&hook));
    reg.hook(HookPoint::RoomAmbient, hook);
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    /// **The hangar kind is the content's** (doc 23 cut S.2, the lead's V3; D-23-3): on the
    /// shipped lane every station entry is a hangar port and every site entry is not — Ceres and
    /// Stickney yes, Ahuna Flank no — and nothing but `is_hangar_port` decides it.
    #[test]
    fn s2_a_station_is_a_hangar_and_a_site_is_the_field() {
        let pack = crate::pack::load_pack(crate::definitions::content::LANE_JSON).expect("lane");
        let port = |entry: &str| -> PortDef {
            let id = CanonicalId::new(entry).expect("an id");
            match pack.entry(&id) {
                Some(crate::pack::PackEntry::Port(def)) => def.clone(),
                _ => panic!("{entry} is a port entry"),
            }
        };
        for station in ["ceres_port", "stickney_port"] {
            assert!(is_hangar_port(&port(station)), "{station} is a hangar");
        }
        for site in ["ahuna_port", "occator_port"] {
            assert!(!is_hangar_port(&port(site)), "{site} is the field");
        }
        assert!(Berth::UnderWay.hangar().is_none());
        assert!(Berth::Elsewhere.hangar().is_none());
    }

    /// Regression (CS-H3): `berth_gallery_json` and `ShipLook::room_ambient` include
    /// yard-commissioned ships (`owned::ships`) and EX.10 haulers (`VCC-01`), skip `GOING`
    /// hulls, prioritize `looker`'s own docked hull within the 16-row cap, and
    /// `resolve_actor_hull` prefers `hull_of_room` when aboard over `helm_of`.
    #[test]
    fn cs_h3_berth_gallery_includes_owned_ships_and_resolves_active_hull()
    -> Result<(), Box<dyn std::error::Error>> {
        use crate::port::owned::{Held, OwnedBody, OwnedHull};
        use mush_core::Flags;
        use mush_sim::data::Pose;

        let mut tw = mush_testkit::TestWorld::with_modules(vec![
            Box::new(mush_sim::SimulationModule::new()),
            Box::new(crate::TacsimRuleset::default()),
        ]);
        let pilot = tw.spawn_player("Captain");
        let gallery = tw.world_mut().create(
            mush_core::ObjKind::Room,
            "Visiting Berth Gallery",
            ObjId(1),
            None,
        )?;
        let owned_hull =
            tw.world_mut()
                .create(mush_core::ObjKind::Thing, "Yard Dray-P", ObjId(1), None)?;
        let owned_bridge =
            tw.world_mut()
                .create(mush_core::ObjKind::Room, "Yard Bridge", ObjId(1), None)?;
        let hauler_hull =
            tw.world_mut()
                .create(mush_core::ObjKind::Thing, "VCC Hauler", ObjId(1), None)?;
        let going_hull =
            tw.world_mut()
                .create(mush_core::ObjKind::Thing, "Scrapped Dray", ObjId(1), None)?;

        let posture = mush_sim::passive_rules_value(serde_json::json!({}))?;
        let domain = {
            let mut out = mush_core::Outbox::new();
            let engine = tw.engine_mut();
            let mut ctx = mush_core::Ctx {
                w: &mut engine.world,
                actor: mush_core::GOD,
                switches: mush_core::SwitchSet::default(),
                args: mush_core::ParsedArgs::default(),
                out: &mut out,
                reg: &engine.registry,
                module: Some(smol_str::SmolStr::new(crate::store::NS)),
                typed_state: mush_core::ModuleActionState::unavailable(),
            };
            let domain = mush_sim::open_passive_domain(&mut ctx, gallery, gallery)
                .map_err(|e| format!("open_passive_domain failed: {e}"))?;
            for hull in [owned_hull, hauler_hull, going_hull] {
                mush_sim::place(&mut ctx, hull, domain, Pose::passive(posture.clone()))
                    .map_err(|e| format!("place hull failed: {e}"))?;
            }
            domain
        };
        if let Some(obj) = tw.world_mut().get_mut(going_hull) {
            obj.flags.insert(Flags::GOING);
        }

        let lane_id = CanonicalId::new(LANE_PACK)?;
        let ceres_entry = CanonicalId::new("ceres_port")?;
        let dray_p = CanonicalId::new(crate::definitions::content::DRAY_P)?;
        let dray = CanonicalId::new(crate::definitions::content::DRAY)?;
        let lane_pack = crate::pack::load_pack(crate::definitions::content::LANE_JSON)?;
        let lane_ver = lane_pack.manifest().version();

        {
            let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() else {
                return crate::test_checks::failed("store missing from TacsimRuleset");
            };
            store.cfg.enabled = true;
            store.stage_pack(crate::LoadedPack {
                source: "<test lane>".to_owned(),
                pack: lane_pack,
            })?;
            // Latch lane version so `report_ports` and `berth_of` resolve `ceres_port`.
            store.seeded_keys.insert((lane_id.clone(), lane_ver));
            store.applied.insert(lane_id.clone(), lane_ver);
            let mut map = PortMap::new(lane_id.clone(), ceres_entry.clone());
            map.domain = Some(domain.0);
            map.presentation = Some(gallery.0);
            store.port_maps.insert((lane_id, ceres_entry.clone()), map);

            let mut bridge_rooms = BTreeMap::new();
            bridge_rooms.insert(CanonicalId::new("bridge")?, owned_bridge.0);
            for (idx, (hull, mark, design, rooms)) in [
                (owned_hull, "FPC-P-9001", dray_p.clone(), bridge_rooms),
                (hauler_hull, "VCC-01", dray.clone(), BTreeMap::new()),
                (going_hull, "FPC-D-9999", dray, BTreeMap::new()),
            ]
            .into_iter()
            .enumerate()
            {
                let row = HullRow {
                    n: idx as u32,
                    mark: mark.to_owned(),
                    hull: hull.0,
                    rooms,
                    exits: Vec::new(),
                };
                store.yard.owned.insert(
                    hull,
                    Held::Present(Box::new(OwnedHull {
                        hull,
                        design,
                        mark: mark.to_owned(),
                        home: ceres_entry.clone(),
                        provenance: (idx as u64) + 1,
                        body: OwnedBody::Ship(row),
                    })),
                );
            }
        }

        let w = tw.world();
        let Some(store_ref) = w.module_state::<TacsimStore>() else {
            return crate::test_checks::failed("store missing");
        };
        let Some(berth) = berth_gallery_json(w, store_ref, pilot, gallery) else {
            return crate::test_checks::failed("expected berth_gallery_json");
        };
        check_eq!(berth["docked_count"], serde_json::json!(2));
        let Some(hulls_arr) = berth["docked_hulls"].as_array() else {
            return crate::test_checks::failed("docked_hulls array missing");
        };
        check_eq!(hulls_arr.len(), 2);
        let marks: Vec<&str> = hulls_arr
            .iter()
            .filter_map(|h| h["mark"].as_str())
            .collect();
        check!(marks.contains(&"FPC-P-9001"));
        check!(marks.contains(&"VCC-01"));
        check!(!marks.contains(&"FPC-D-9999"));

        // `resolve_actor_hull` resolves the hull the actor is physically aboard via `hull_of_room`.
        let Some(aboard) = resolve_actor_hull(w, pilot, Some(owned_bridge), None) else {
            return crate::test_checks::failed("expected resolve_actor_hull aboard owned ship");
        };
        check_eq!(aboard.hull, owned_hull);
        check_eq!(aboard.standing_word, "crew");
        Ok(())
    }

    /// **P2-TSW-45**: `may_view_stowage` denies visitors/passengers and held captives while
    /// allowing assigned station crew and staff; `berth_gallery_json` hides foreign `Flags::DARK`
    /// docked hulls from non-staff lookers while still showing them to staff.
    #[test]
    fn p2_tsw_45_stowage_gating_and_dark_hull_filtering() -> Result<(), Box<dyn std::error::Error>>
    {
        use crate::field::crew::{CREW_FORMAT, CrewCondition, CrewLocation, CrewRecord};
        use crate::port::owned::{Held, OwnedBody, OwnedHull};
        use mush_core::Flags;
        use mush_sim::data::Pose;

        let mut tw = mush_testkit::TestWorld::with_modules(vec![
            Box::new(mush_sim::SimulationModule::new()),
            Box::new(crate::TacsimRuleset::default()),
        ]);
        let gallery = tw.world_mut().create(
            mush_core::ObjKind::Room,
            "Ceres Berth Gallery",
            ObjId(1),
            None,
        )?;
        let visitor = tw.spawn_player("Visitor");
        let crew_member = tw.spawn_player("BridgeCrew");
        let captive = tw.spawn_player("Captive");
        let staff = tw.spawn_player("Staff");
        if let Some(o) = tw.world_mut().get_mut(staff) {
            o.flags.insert(Flags::WIZARD);
        }
        let visible_hull =
            tw.world_mut()
                .create(mush_core::ObjKind::Thing, "Visible Ship", ObjId(1), None)?;
        let dark_hull =
            tw.world_mut()
                .create(mush_core::ObjKind::Thing, "Dark Ship", ObjId(1), None)?;
        if let Some(o) = tw.world_mut().get_mut(dark_hull) {
            o.flags.insert(Flags::DARK);
        }

        let posture = mush_sim::passive_rules_value(serde_json::json!({}))?;
        let domain = {
            let mut out = mush_core::Outbox::new();
            let engine = tw.engine_mut();
            let mut ctx = mush_core::Ctx {
                w: &mut engine.world,
                actor: mush_core::GOD,
                switches: mush_core::SwitchSet::default(),
                args: mush_core::ParsedArgs::default(),
                out: &mut out,
                reg: &engine.registry,
                module: Some(smol_str::SmolStr::new(crate::store::NS)),
                typed_state: mush_core::ModuleActionState::unavailable(),
            };
            let domain = mush_sim::open_passive_domain(&mut ctx, gallery, gallery)
                .map_err(|e| format!("open_passive_domain failed: {e}"))?;
            let seat_id =
                mush_sim::StationId::new("helm").ok_or_else(|| "station id".to_owned())?;
            let channels = std::collections::BTreeSet::from([
                mush_core::ChannelId::new("move").ok_or_else(|| "channel id".to_owned())?
            ]);
            for (hull, occupant) in [(visible_hull, crew_member), (dark_hull, captive)] {
                mush_sim::place(&mut ctx, hull, domain, Pose::passive(posture.clone()))
                    .map_err(|e| format!("place hull failed: {e}"))?;
                mush_sim::declare_station(&mut ctx, hull, &seat_id, "helm", &channels, None, 0)
                    .map_err(|e| format!("declare_station failed: {e}"))?;
                // Also seat `captive` on `dark_hull` to prove `crew::held` overrides even a seat.
                mush_sim::commands::assign_station(&mut ctx, hull, &seat_id, occupant)
                    .map_err(|e| format!("assign_station failed: {e}"))?;
            }
            domain
        };

        let lane_id = CanonicalId::new(crate::definitions::content::LANE_PACK)?;
        let ceres_entry = CanonicalId::new("ceres_port")?;
        let dray = CanonicalId::new("tacsim.unit.dray")?;
        let lane_pack = crate::pack::load_pack(crate::definitions::content::LANE_JSON)?;
        let lane_ver = lane_pack.manifest().version();
        {
            let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() else {
                return crate::test_checks::failed("store missing");
            };
            store.cfg.enabled = true;
            store.stage_pack(crate::LoadedPack {
                source: "<test lane>".to_owned(),
                pack: lane_pack,
            })?;
            store.seeded_keys.insert((lane_id.clone(), lane_ver));
            store.applied.insert(lane_id.clone(), lane_ver);
            let mut map = PortMap::new(lane_id.clone(), ceres_entry.clone());
            map.domain = Some(domain.0);
            map.presentation = Some(gallery.0);
            store.port_maps.insert((lane_id, ceres_entry.clone()), map);
            for (idx, (hull, mark)) in [(visible_hull, "VIS-01"), (dark_hull, "DRK-01")]
                .into_iter()
                .enumerate()
            {
                let row = HullRow {
                    n: idx as u32,
                    mark: mark.to_owned(),
                    hull: hull.0,
                    rooms: BTreeMap::new(),
                    exits: Vec::new(),
                };
                store.yard.owned.insert(
                    hull,
                    Held::Present(Box::new(OwnedHull {
                        hull,
                        design: dray.clone(),
                        mark: mark.to_owned(),
                        home: ceres_entry.clone(),
                        provenance: (idx as u64) + 1,
                        body: OwnedBody::Ship(row),
                    })),
                );
            }
        }
        crate::field::crew::hold_for_tests(
            tw.world_mut(),
            CrewRecord {
                format: CREW_FORMAT,
                character: captive,
                location: CrewLocation::Captured {
                    carrier: dark_hull,
                    captor: crew_member,
                    since_ic: 100,
                },
                condition: CrewCondition::Fit,
                at_ic: 100,
                organizer: None,
                extraction: None,
                treatment: None,
                resolve_permille: None,
            },
        );

        let w = tw.world();
        // 1. Stowage authorization gate.
        check!(!may_view_stowage(w, visitor, visible_hull));
        check!(may_view_stowage(w, crew_member, visible_hull));
        check!(!may_view_stowage(w, captive, dark_hull));
        check!(may_view_stowage(w, staff, visible_hull));
        check!(may_view_stowage(w, staff, dark_hull));

        // 2. DARK docked hull is hidden from ordinary lookers and visible to staff.
        let Some(store_ref) = w.module_state::<TacsimStore>() else {
            return crate::test_checks::failed("store missing");
        };
        let Some(visitor_berth) = berth_gallery_json(w, store_ref, visitor, gallery) else {
            return crate::test_checks::failed("visitor berth gallery missing");
        };
        check_eq!(visitor_berth["docked_count"], serde_json::json!(1));
        let visitor_marks: Vec<&str> = visitor_berth["docked_hulls"]
            .as_array()
            .into_iter()
            .flatten()
            .filter_map(|h| h["mark"].as_str())
            .collect();
        check_eq!(visitor_marks, vec!["VIS-01"]);

        let Some(staff_berth) = berth_gallery_json(w, store_ref, staff, gallery) else {
            return crate::test_checks::failed("staff berth gallery missing");
        };
        check_eq!(staff_berth["docked_count"], serde_json::json!(2));
        Ok(())
    }
}
