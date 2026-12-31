//! **Occator's rig pool** (doc 20 cut SM.3a; doc 20 §4.1, §4.2, §4.3, Q-20-6;
//! lead rulings 5, 7, 8 and 9 of the SM.3a brief).
//!
//! For a port entry that authors `vehicles` (lane v10: Ceres, Occator Water &
//! Propellant's eight terrain vehicles), the `PortApplier` runs **part (h)**
//! after the hulls of part (f) (`lay_up`), every step idempotent and the map
//! written after every object, in pool order:
//!
//! - **(h0) the shed** — once, a room named `vehicles.shed` with no exits
//!   (nobody reaches it; staff may `@tel`), declared an **unanchored** interior
//!   space (decision D5), so a laid-up rig is `Interior`-placed somewhere and
//!   never "nowhere", and lease and return are two re-placements;
//! - per rig `n`: **the Thing** (`OWP-TV-01` … `OWP-TV-08`, owned by the
//!   applying content owner, as hulls are, created in the shed); **the unit**
//!   from the vehicle unit's binding, only when no unit record claims the Thing;
//!   **the rooms** (`cab`, `hopper`) from the template, dressed; **the spaces**
//!   (the hopper store, then the cab with its one member and its berths
//!   compartment, both riding the TV); **the hopper vault**, owned by the system
//!   principal [`crate::port::site::VEHICLES_PRINCIPAL`] with no scope, so no
//!   player may take from it (doc 20 §4.2); **the placement** in the shed, only
//!   when the TV has no placement record; and **the title** to the lessor org
//!   under the pool's issuer, only when no asset exists.
//!
//! The map records the objects ([`crate::port::RigRow`]); unit, spaces,
//! placement, title and lease are read from their owners. `preflight` refuses
//! every drift before any write. `vehicles_line` is the readiness report's
//! **ungated** vehicles line (mining content never closes the trade-run desk),
//! which also reports a programme hull whose refit bay is not laid up (reviewer
//! F13). The queries below are what `+tv`, the refit, the payload and the
//! recall read ([`rigs_in_bay`], [`hopper_of`], [`rig_row`],
//! [`occator_lease_on`]).

use std::collections::{BTreeMap, BTreeSet};

use mush_core::{CanonicalId, Ctx, ObjId, ObjKind, World};
use mush_economy::{
    CustodyRef, Deliverable, EconomicContract, EconomyStore, Vault, VaultId, VaultStatus,
};
use mush_org::{OrgId, OrgScopeId, PrincipalId, SystemPrincipalId};
use mush_sim::data::{SpaceAnchor, SpatialParent, SpatialState};
use smol_str::SmolStr;

use crate::definitions::{GoodsTable, InteriorDef, LogisticsDef};
use crate::port::def::{Design, PortDef, VehiclesDef};
use crate::port::hull::{declare_space, dress, live, registry_mark, unit_record_claims};
use crate::port::map::{PortMap, RigRow, VehiclesRow};
use crate::port::passage::CarriedRig;
use crate::port::readiness::LineState;
use crate::port::ship::HullView;
use crate::port::site::VEHICLES_PRINCIPAL;
use crate::store::{TacsimStore, put_port_map};

/// **The channels a rig's pilot console carries** (doc 32 cut CF.6c): the helm alone, and an
/// armed rig's (a unit with a weapon) every cockpit channel besides — sensors and fire — so the
/// one seat a lessee boards into drives, locks and fires from the line cockpit.
fn console_channels(w: &World, tv: ObjId) -> BTreeSet<mush_core::ChannelId> {
    let armed = mush_tactics::module::unit_of(w, tv).is_some_and(|cells| {
        w.module_state::<TacsimStore>().is_some_and(|store| {
            !crate::match_::weapon_summaries(store.definitions(), cells).is_empty()
        })
    });
    if armed {
        crate::match_::cockpit::cockpit_channels()
    } else {
        mush_core::ChannelId::new("helm").into_iter().collect()
    }
}

fn ensure_console(ctx: &mut Ctx<'_>, tv: ObjId, cab: ObjId) -> Result<(), String> {
    let pilot = mush_sim::StationId::new("pilot").ok_or("Invalid pilot station.")?;
    let helm = mush_core::ChannelId::new("helm").ok_or("Invalid helm channel.")?;
    let channels = console_channels(ctx.w, tv);
    let spatial = ctx
        .w
        .module_state::<SpatialState>()
        .ok_or("Spatial state unavailable.")?;
    if !ctx.w.get(cab).is_some_and(|o| o.kind == ObjKind::Room)
        || !spatial.spaces.get(&cab).is_some_and(|s| {
            s.anchor == SpaceAnchor::MovingObject { host: tv } && s.rooms.contains(&cab)
        })
    {
        return Err("The rig's cab must remain its actual authored moving interior.".into());
    }
    if let Some(existing) = spatial
        .stations
        .get(&tv)
        .and_then(|s| s.stations.get(&pilot))
    {
        return if existing.space == Some(cab)
            && existing.channels.contains(&helm)
            && channels.is_subset(&existing.channels)
        {
            Ok(())
        } else {
            Err("The pilot station changed; repair its cab and channels explicitly.".into())
        };
    }
    if spatial
        .assignments
        .get(&tv)
        .is_some_and(|a| a.seats.contains_key(&pilot))
    {
        return Err("A missing pilot station has a stale assignment; repair it explicitly.".into());
    }
    mush_sim::declare_station(ctx, tv, &pilot, "pilot", &channels, Some(cab), 0)
        .map(|_| ())
        .map_err(|e| e.to_string())
}

/// Install only the absent console on stock rigs created before physical crew.
/// Do not reapply their port placement, title, lease, unit or station assignment.
pub(crate) fn boot_consoles(ctx: &mut Ctx<'_>) {
    let Some(store) = ctx.w.module_state::<TacsimStore>().filter(|s| s.enabled()) else {
        return;
    };
    let Ok(cab_key) = CanonicalId::new("cab") else {
        return;
    };
    let rigs: Vec<_> = store
        .port_maps()
        .flat_map(|map| {
            lessor_rigs(map).chain(
                map.site
                    .iter()
                    .filter_map(|s| s.yard.as_ref())
                    .flat_map(|y| y.rigs.iter()),
            )
        })
        .filter_map(|r| r.rooms.get(&cab_key).map(|cab| (ObjId(r.tv), ObjId(*cab))))
        .collect();
    for (unit, cab) in rigs {
        if let Err(error) = ensure_console(ctx, unit, cab) {
            tracing::warn!(unit=unit.0,%error,"tacsim: stock rig console unavailable; existing crew and control left unchanged");
        }
    }
}

/// **The vehicle unit's interior template, its binding's instantiation shape
/// and its logistics** (doc 20 cut SM.3a), or the refusal naming what is
/// missing.
///
/// # Errors
///
/// A sentence naming the pool and what the catalog lacks.
pub fn template<'a>(
    store: &'a TacsimStore,
    def: &VehiclesDef,
) -> Result<
    (
        &'a InteriorDef,
        &'a mush_tactics::UnitSpec,
        &'a LogisticsDef,
    ),
    String,
> {
    template_of(store, &def.id, &def.unit)
}

/// [`template`] for any design's unit (doc 32 cut CF.6c).
///
/// # Errors
///
/// A sentence naming the pool and what the catalog lacks.
pub fn template_of<'a>(
    store: &'a TacsimStore,
    vid: &CanonicalId,
    unit: &CanonicalId,
) -> Result<
    (
        &'a InteriorDef,
        &'a mush_tactics::UnitSpec,
        &'a LogisticsDef,
    ),
    String,
> {
    let spec = store
        .definitions()
        .specs
        .get(unit)
        .ok_or_else(|| format!("vehicles {vid}: unit {unit} is not fielded"))?;
    let (Some(interior), Some(logistics)) = (spec.interior.as_ref(), spec.logistics.as_ref())
    else {
        return Err(format!(
            "vehicles {vid}: unit {unit} carries no interior template or no logistics"
        ));
    };
    let binding = store
        .definitions()
        .bindings
        .get(unit)
        .ok_or_else(|| format!("vehicles {vid}: no unit schema {unit} is bound"))?;
    Ok((interior, &binding.spec, logistics))
}

/// The cab's berths compartment as a simulation slot id (a template id
/// `SlotId::new` refuses is a preflight refusal, never an `expect`).
fn cab_slot(
    vid: &CanonicalId,
    unit: &CanonicalId,
    interior: &InteriorDef,
) -> Result<mush_sim::SlotId, String> {
    let id = &interior.berths_slot.id;
    mush_sim::SlotId::new(id.as_str()).ok_or_else(|| {
        format!(
            "vehicles {vid}: unit {unit}'s berths compartment '{id}' is not a simulation slot id"
        )
    })
}

/// The hopper vault's owner: the system principal, never a player (§4.2).
fn hopper_owner() -> Option<PrincipalId> {
    SystemPrincipalId::new(VEHICLES_PRINCIPAL).map(PrincipalId::System)
}

/// **Every rig refusal decidable before a write** (doc 20 cut SM.3a; the hull
/// preflight's sentences): the template missing, the issuer unregistered, a
/// recorded rig past the pool, a changed mark, a recorded object gone, a
/// recorded vault gone or not owned by `tacsim.vehicles`. Answers how many rigs
/// this pass would title, for the apply's frozen-economy check. Each refusal is
/// prefixed `"{id}: "`.
pub(crate) fn preflight(
    w: &World,
    pack: &CanonicalId,
    id: &CanonicalId,
    def: &PortDef,
    map: Option<&PortMap>,
) -> Result<usize, String> {
    let key = crate::port::port_map_key(pack, id);
    let recorded_all = map.map_or(0, |m| lessor_rigs(m).count());
    let Some(vehicles) = &def.vehicles else {
        if recorded_all > 0 {
            return Err(format!(
                "{id}: the port map {key} records {recorded_all} rigs but the entry has no \
                 vehicles block; rigs are never retired by a port update"
            ));
        }
        return Ok(0);
    };
    let vid = &vehicles.id;
    if w.module_state::<mush_tactics::UnitStore>().is_none() {
        return Err(format!(
            "{id}: tactical units are not composed on this world"
        ));
    }
    let store = w
        .module_state::<TacsimStore>()
        .ok_or_else(|| format!("{id}: the TacSim layer is not composed on this world"))?;
    let economy = w
        .module_state::<EconomyStore>()
        .ok_or_else(|| format!("{id}: the economy is not composed on this world"))?;
    // Doc 32 cut CF.6c: a laid-up design keeps its index — designs are only appended.
    let laid: &[crate::port::map::DesignRow] = map
        .and_then(|m| m.vehicles.as_ref())
        .map_or(&[], |row| row.designs.as_slice());
    if laid.len() > vehicles.designs.len() {
        return Err(format!(
            "{id}: the port map {key} records {} further designs but the pool authors {}; \
             designs are never retired by a port update",
            laid.len(),
            vehicles.designs.len()
        ));
    }
    if let Some((row, authored)) = laid
        .iter()
        .zip(&vehicles.designs)
        .find(|(row, authored)| row.word != authored.word)
    {
        return Err(format!(
            "{id}: the port map {key} records design {} where the pool authors {}; designs are \
             only ever appended",
            row.word, authored.word
        ));
    }
    for terms in vehicles.all_terms() {
        let (interior, _, _) =
            template_of(store, vid, terms.unit).map_err(|e| format!("{id}: {e}"))?;
        cab_slot(vid, terms.unit, interior).map_err(|e| format!("{id}: {e}"))?;
    }
    let registered = SystemPrincipalId::new(&vehicles.issuer)
        .is_some_and(|issuer| economy.is_title_issuer(&issuer));
    if !registered {
        return Err(format!(
            "{id}: vehicles {vid}: the title issuer {} is not registered on this world",
            vehicles.issuer
        ));
    }
    let owner = hopper_owner();
    if let Some(shed) = map
        .and_then(|m| m.vehicles.as_ref())
        .and_then(|row| row.shed)
        && !live(w, shed)
    {
        return Err(format!(
            "{id}: the port map {key} names the shed #{shed}, which does not exist; it is never \
             re-created — repair the map by hand"
        ));
    }
    let mut to_title = 0_usize;
    let mut absent = 0_usize;
    for terms in vehicles.all_terms() {
        let (interior, _, _) =
            template_of(store, vid, terms.unit).map_err(|e| format!("{id}: {e}"))?;
        let recorded: &[RigRow] = map.map_or(&[], |m| rig_rows(m, RigRows::of(terms.design)));
        for row in recorded {
            let mark = &row.mark;
            if row.n >= terms.pool {
                return Err(format!(
                    "{id}: rig {mark} is in the port map {key} but the pool is {}; rigs are never \
                 retired by a port update",
                    terms.pool
                ));
            }
            let expected = registry_mark(terms.registry_prefix, row.n);
            if *mark != expected {
                return Err(format!(
                    "{id}: rig {mark} in the port map {key} is not {expected}; registry marks are \
                 never re-issued"
                ));
            }
            let objects = std::iter::once(row.tv).chain(row.rooms.values().copied());
            for obj in objects {
                if !live(w, obj) {
                    return Err(format!(
                        "{id}: rig {mark} in the port map {key} names #{obj}, which does not exist; it \
                     is never re-created — repair the map by hand"
                    ));
                }
            }
            if let Some(room) = row.rooms.keys().find(|room| interior.room(room).is_none()) {
                return Err(format!(
                    "{id}: rig {mark} in the port map {key} records room {room}, which the template \
                 does not author"
                ));
            }
            if let Some(vault) = row.vault {
                let ours = economy
                    .snapshot()
                    .vault(VaultId(vault))
                    .is_some_and(|v| Some(&v.owner) == owner.as_ref());
                if !ours {
                    return Err(format!(
                        "{id}: rig {mark} in the port map {key} names hopper vault #{vault}, which is \
                     gone or not owned by {VEHICLES_PRINCIPAL}; it is never re-created — repair \
                     the map by hand"
                    ));
                }
            }
            if economy.snapshot().asset(ObjId(row.tv)).is_none() {
                to_title = to_title.saturating_add(1);
            }
        }
        absent = absent.saturating_add(
            (0..terms.pool)
                .filter(|n| !recorded.iter().any(|row| row.n == *n))
                .count(),
        );
    }
    Ok(to_title.saturating_add(absent))
}

/// **Which rig rows a lay-up writes** (doc 20 cut SM.12b): the lessor's pool
/// (`map.vehicles.rigs`) or a site's yard (`map.site.yard.rigs`) — one set of steps, two row
/// lists.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum RigRows {
    /// `map.vehicles.rigs`.
    Pool,
    /// `map.site.yard.rigs`.
    Yard,
    /// **Doc 32 cut CF.6c**: `map.vehicles.designs[i].rigs`, a further design's.
    Design(u8),
}

impl RigRows {
    /// The rows a lessor's `design` is laid up in.
    #[must_use]
    pub(crate) fn of(design: Design) -> RigRows {
        match design {
            Design::Rig => RigRows::Pool,
            Design::Extra(i) => RigRows::Design(i),
        }
    }
}

/// **Every lessor rig row of a port map** (doc 32 cut CF.6c): the pool's own design's, then each
/// further design's, in design order.
pub(crate) fn lessor_rigs(map: &PortMap) -> impl Iterator<Item = &RigRow> {
    map.vehicles.iter().flat_map(|row| {
        row.rigs
            .iter()
            .chain(row.designs.iter().flat_map(|design| design.rigs.iter()))
    })
}

/// **Which design a lessor rig is** (doc 32 cut CF.6c), from the port map row that holds it.
#[must_use]
pub(crate) fn design_of(map: &PortMap, tv: ObjId) -> Option<Design> {
    let row = map.vehicles.as_ref()?;
    if row.rigs.iter().any(|rig| rig.tv == tv.0) {
        return Some(Design::Rig);
    }
    row.designs
        .iter()
        .position(|design| design.rigs.iter().any(|rig| rig.tv == tv.0))
        .and_then(|i| u8::try_from(i).ok())
        .map(Design::Extra)
}

/// **The tools a rig carries** (doc 32 cut CF.6c): a lessor rig its design's; a yard rig (no
/// design holds it) the pool's own, as before.
#[must_use]
pub(crate) fn rig_tools(w: &World, tv: ObjId) -> Vec<CanonicalId> {
    if let Some(terms) = rig_terms(w, tv) {
        return terms.tools.to_vec();
    }
    // Doc 39 cut IN.9: a commissioned rig carries the tools of the pool design it was built to.
    if let Some(owned) = crate::port::owned::owned(w, tv)
        && let Some(tools) = crate::port::coop::programme_port(w).and_then(|port| {
            port.def.vehicles.as_deref().and_then(|pool| {
                pool.all_terms()
                    .find(|terms| *terms.unit == owned.design)
                    .map(|terms| terms.tools.to_vec())
            })
        })
    {
        return tools;
    }
    crate::port::coop::programme_port(w)
        .and_then(|port| port.def.vehicles.as_deref().map(|pool| pool.tools.clone()))
        .unwrap_or_default()
}

/// **A lessor rig's design terms** (doc 32 cut CF.6c): the programme port's pool's terms for the
/// design whose rows hold `tv`. `None` for a yard rig or a Thing no pool holds.
#[must_use]
pub(crate) fn rig_terms(w: &World, tv: ObjId) -> Option<crate::port::def::DesignTerms<'_>> {
    let port = crate::port::coop::programme_port(w)?;
    let design = design_of(port.map, tv)?;
    port.def.vehicles.as_deref()?.terms(design)
}

/// The rig rows `which` names (empty when absent).
pub(crate) fn rig_rows(map: &PortMap, which: RigRows) -> &[RigRow] {
    match which {
        RigRows::Pool => map.vehicles.as_ref().map_or(&[], |row| row.rigs.as_slice()),
        RigRows::Yard => map
            .site
            .as_ref()
            .and_then(|site| site.yard.as_ref())
            .map_or(&[], |yard| yard.rigs.as_slice()),
        RigRows::Design(i) => map
            .vehicles
            .as_ref()
            .and_then(|row| row.designs.get(usize::from(i)))
            .map_or(&[], |design| design.rigs.as_slice()),
    }
}

/// The rig rows `which` names, made when absent; `None` for a design whose row the lay-up has
/// not made (it makes it, with its word, before the design's first rig).
pub(crate) fn rig_rows_mut(map: &mut PortMap, which: RigRows) -> Option<&mut Vec<RigRow>> {
    match which {
        RigRows::Pool => Some(&mut map.vehicles.get_or_insert_with(VehiclesRow::default).rigs),
        RigRows::Yard => Some(
            &mut map
                .site
                .get_or_insert_with(crate::port::map::SiteRow::default)
                .yard
                .get_or_insert_with(crate::port::map::YardRow::default)
                .rigs,
        ),
        RigRows::Design(i) => map
            .vehicles
            .as_mut()?
            .designs
            .get_mut(usize::from(i))
            .map(|design| &mut design.rigs),
    }
}

/// The rig row index of pool number `n` among `which`'s rows.
pub(crate) fn rig_index(map: &PortMap, which: RigRows, n: u32) -> Option<usize> {
    rig_rows(map, which).iter().position(|rig| rig.n == n)
}

/// **Where a laid-up rig is placed** (doc 20 cut SM.12b): in the lessor's shed (unslotted), or
/// in a yard hull's bay room in its rigs compartment (the lease's placement,
/// `mush_sim::place_interior(ctx, tv, bay_room, Some(bay_slot))`).
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) enum RigPlace {
    /// The lessor's shed.
    Shed(ObjId),
    /// A yard hull's bay room and its rigs compartment.
    Bay {
        /// The bay room.
        room: ObjId,
        /// The bay's rigs compartment.
        slot: mush_sim::SlotId,
    },
}

impl RigPlace {
    /// The room the rig Thing is created in.
    fn room(&self) -> ObjId {
        match self {
            RigPlace::Shed(shed) => *shed,
            RigPlace::Bay { room, .. } => *room,
        }
    }
}

/// **Part (h): lay up the lessor's rigs** (doc 20 cut SM.3a). The shed once,
/// then each rig in pool order, every step idempotent, the map written after
/// every object. [`preflight`] has run: every refusal here is one a write in
/// this pass could not have foreseen.
pub(crate) fn lay_up(
    ctx: &mut Ctx<'_>,
    id: &CanonicalId,
    def: &VehiclesDef,
    map: &mut PortMap,
) -> Result<(), String> {
    let (interior, spec) = {
        let store = ctx
            .w
            .module_state::<TacsimStore>()
            .ok_or_else(|| format!("{id}: the TacSim layer is not composed"))?;
        let (interior, spec, _) = template(store, def).map_err(|e| format!("{id}: {e}"))?;
        (interior.clone(), spec.clone())
    };
    let slot = cab_slot(&def.id, &def.unit, &interior).map_err(|e| format!("{id}: {e}"))?;
    let issuer = SystemPrincipalId::new(&def.issuer).ok_or_else(|| {
        format!(
            "{id}: vehicles {}: the title issuer {} is not a system principal",
            def.id, def.issuer
        )
    })?;
    let lessor = map.orgs.get(&def.org).cloned().ok_or_else(|| {
        format!(
            "{id}: vehicles {}: the org {} has no map row",
            def.id, def.org
        )
    })?;
    // (h0) The shed: made once, declared an unanchored interior space every pass.
    let shed = match map.vehicles.as_ref().and_then(|row| row.shed) {
        Some(shed) => ObjId(shed),
        None => {
            let shed = ctx
                .w
                .create(ObjKind::Room, &def.shed, ctx.actor, None)
                .map_err(|e| format!("{id}: the shed: {e}"))?;
            map.vehicles.get_or_insert_with(VehiclesRow::default).shed = Some(shed.0);
            put_port_map(ctx, map);
            shed
        }
    };
    declare_space(ctx, shed, SpaceAnchor::Unanchored)
        .map_err(|e| format!("{id}: the shed: {e}"))?;
    for n in 0..def.pool {
        lay_up_rig(
            ctx,
            id,
            &mut MapRigRows {
                map,
                which: RigRows::Pool,
                n,
            },
            &RigPlan {
                mark: registry_mark(&def.registry_prefix, n),
                place: RigPlace::Shed(shed),
                interior: &interior,
                spec: &spec,
                slot: &slot,
                n,
            },
        )?;
        let tv = rig_index(map, RigRows::Pool, n)
            .and_then(|i| map.vehicles.as_ref().and_then(|row| row.rigs.get(i)))
            .map(|rig| ObjId(rig.tv))
            .ok_or_else(|| format!("{id}: rig {n} has no map row"))?;
        place_and_title(ctx, id, tv, &RigPlace::Shed(shed), &issuer, &lessor)?;
    }
    // Doc 32 cut CF.6c: each further design, its row made with its word first, laid up in the
    // same shed by the same steps.
    for terms in def.all_terms() {
        let Design::Extra(i) = terms.design else {
            continue;
        };
        let designs = &mut map
            .vehicles
            .get_or_insert_with(VehiclesRow::default)
            .designs;
        if designs.len() == usize::from(i) {
            designs.push(crate::port::map::DesignRow {
                word: terms.word.unwrap_or_default().to_owned(),
                rigs: Vec::new(),
            });
            put_port_map(ctx, map);
        }
        let (interior, spec) = {
            let store = ctx
                .w
                .module_state::<TacsimStore>()
                .ok_or_else(|| format!("{id}: the TacSim layer is not composed"))?;
            let (interior, spec, _) =
                template_of(store, &def.id, terms.unit).map_err(|e| format!("{id}: {e}"))?;
            (interior.clone(), spec.clone())
        };
        let slot = cab_slot(&def.id, terms.unit, &interior).map_err(|e| format!("{id}: {e}"))?;
        let which = RigRows::Design(i);
        for n in 0..terms.pool {
            lay_up_rig(
                ctx,
                id,
                &mut MapRigRows { map, which, n },
                &RigPlan {
                    mark: registry_mark(terms.registry_prefix, n),
                    place: RigPlace::Shed(shed),
                    interior: &interior,
                    spec: &spec,
                    slot: &slot,
                    n,
                },
            )?;
            let tv = rig_index(map, which, n)
                .and_then(|index| rig_rows(map, which).get(index))
                .map(|rig| ObjId(rig.tv))
                .ok_or_else(|| format!("{id}: rig {n} has no map row"))?;
            place_and_title(ctx, id, tv, &RigPlace::Shed(shed), &issuer, &lessor)?;
        }
    }
    super::equipment::bootstrap(ctx, map, def)?;
    Ok(())
}

/// **Where one rig's lay-up row lives** (doc 39 cut IN.9, §4.13): a port map's row list
/// ([`MapRigRows`]) or a yard commission's own record (`crate::port::commission`), the hull's
/// [`crate::port::hull::HullRowSink`] shape.
pub(crate) trait RigRowSink {
    /// The row, once step 1 made it.
    fn row(&self) -> Option<&RigRow>;
    /// The row, mutable.
    fn row_mut(&mut self) -> Option<&mut RigRow>;
    /// Record the row step 1 made; refused for a design whose row list is not made.
    ///
    /// # Errors
    ///
    /// A sentence naming what is wrong.
    fn push(&mut self, row: RigRow) -> Result<(), String>;
    /// Write the owner's document.
    fn save(&self, ctx: &mut Ctx<'_>);
}

/// **A port map's rig `n` among `which`'s rows** — the applier's and the yard's sink.
pub(crate) struct MapRigRows<'m> {
    /// The map.
    pub map: &'m mut PortMap,
    /// The row list.
    pub which: RigRows,
    /// The pool index.
    pub n: u32,
}

impl RigRowSink for MapRigRows<'_> {
    fn row(&self) -> Option<&RigRow> {
        let index = rig_index(self.map, self.which, self.n)?;
        rig_rows(self.map, self.which).get(index)
    }
    fn row_mut(&mut self) -> Option<&mut RigRow> {
        let index = rig_index(self.map, self.which, self.n)?;
        rig_rows_mut(self.map, self.which)?.get_mut(index)
    }
    fn push(&mut self, row: RigRow) -> Result<(), String> {
        rig_rows_mut(self.map, self.which)
            .ok_or("its design has no map row")?
            .push(row);
        Ok(())
    }
    fn save(&self, ctx: &mut Ctx<'_>) {
        put_port_map(ctx, self.map);
    }
}

/// What one rig is made from (doc 20 cut SM.12b: its mark and where it is placed named by the
/// caller, so a yard's rigs are laid up by the same steps as the pool's; doc 39 cut IN.9: the row
/// it is recorded in is the caller's [`RigRowSink`]).
pub(crate) struct RigPlan<'a> {
    /// Its registry mark, the Thing's name.
    pub mark: String,
    /// Where it is created and placed.
    pub place: RigPlace,
    /// The pool unit's interior template.
    pub interior: &'a InteriorDef,
    /// The pool unit binding's instantiation shape.
    pub spec: &'a mush_tactics::UnitSpec,
    /// The cab's berths compartment.
    pub slot: &'a mush_sim::SlotId,
    /// The pool index.
    pub n: u32,
}

/// Steps 1–5 for rig `plan.n`: the Thing, the unit, the rooms (dressed), the
/// spaces (hopper, then cab with its member and its berths) and the hopper
/// vault. Doc 39 cut IN.9: the row is `sink`'s, written through it after every object made.
pub(crate) fn lay_up_rig(
    ctx: &mut Ctx<'_>,
    id: &CanonicalId,
    sink: &mut dyn RigRowSink,
    plan: &RigPlan<'_>,
) -> Result<(), String> {
    let RigPlan {
        ref mark,
        ref place,
        interior,
        spec,
        slot,
        n,
    } = *plan;
    let mark = mark.clone();
    // 1. The Thing, named by its mark, in the shed (doc 20 cut SM.12b: or a yard's bay room).
    if sink.row().is_none() {
        let tv = ctx
            .w
            .create(ObjKind::Thing, &mark, ctx.actor, Some(place.room()))
            .map_err(|e| format!("{id}: rig {mark}: {e}"))?;
        sink.push(RigRow {
            n,
            mark: mark.clone(),
            tv: tv.0,
            rooms: BTreeMap::new(),
            vault: None,
        })
        .map_err(|e| format!("{id}: rig {mark}: {e}"))?;
        sink.save(ctx);
    }
    let tv = sink
        .row()
        .map(|rig| ObjId(rig.tv))
        .ok_or_else(|| format!("{id}: rig {mark} has no map row"))?;
    // 2. The unit — only when no unit record (a held one included) claims it.
    if !unit_record_claims(ctx.w, tv) {
        mush_tactics::module::create_unit(ctx, tv, spec)
            .map_err(|e| format!("{id}: rig {mark}: {e}"))?;
    }
    // 3. The rooms, template order; then every pass, the dress.
    for room in &interior.rooms {
        let made = sink
            .row()
            .is_some_and(|rig| rig.rooms.contains_key(&room.id));
        if !made {
            let obj = ctx
                .w
                .create(ObjKind::Room, &room.name, ctx.actor, None)
                .map_err(|e| format!("{id}: rig {mark} room {}: {e}", room.id))?;
            if let Some(rig) = sink.row_mut() {
                rig.rooms.insert(room.id.clone(), obj.0);
            }
            sink.save(ctx);
        }
    }
    let rooms: BTreeMap<CanonicalId, ObjId> = sink
        .row()
        .map(|rig| {
            rig.rooms
                .iter()
                .map(|(room, obj)| (room.clone(), ObjId(*obj)))
                .collect()
        })
        .unwrap_or_default();
    for room in &interior.rooms {
        if let Some(obj) = rooms.get(&room.id) {
            dress(ctx, *obj, room)
                .map_err(|e| format!("{id}: rig {mark} room {}: {e}", room.id))?;
        }
    }
    // 4. The spaces: the hopper store, then the cab (its one member and its berths),
    // both riding the TV — the hull's shape.
    let hopper = *rooms
        .get(&interior.store)
        .ok_or_else(|| format!("{id}: rig {mark} has no hopper room"))?;
    let cab = *rooms
        .get(&interior.space)
        .ok_or_else(|| format!("{id}: rig {mark} has no cab room"))?;
    let riding = SpaceAnchor::MovingObject { host: tv };
    declare_space(ctx, hopper, riding.clone())
        .map_err(|e| format!("{id}: rig {mark} hopper: {e}"))?;
    declare_space(ctx, cab, riding).map_err(|e| format!("{id}: rig {mark} cab: {e}"))?;
    let members: BTreeSet<ObjId> = interior
        .rooms
        .iter()
        .filter(|room| room.kind == crate::definitions::InteriorRoomKind::Walkable)
        .filter_map(|room| rooms.get(&room.id).copied())
        .collect();
    let (members_ok, berths_ok) = ctx
        .w
        .module_state::<SpatialState>()
        .and_then(|st| st.spaces.get(&cab))
        .map_or((false, false), |rec| {
            (
                rec.rooms == members,
                rec.compartments.get(slot).is_some_and(|cap| {
                    cap.maximum_items == Some(interior.berths_slot.maximum_items)
                }),
            )
        });
    if !members_ok {
        mush_sim::run(
            ctx,
            &mush_sim::Transition::Members {
                space: cab,
                rooms: members,
            },
        )
        .map_err(|e| format!("{id}: rig {mark} cab members: {e}"))?;
    }
    if !berths_ok {
        mush_sim::declare_compartment(
            ctx,
            cab,
            slot.clone(),
            Some(interior.berths_slot.maximum_items),
        )
        .map_err(|e| format!("{id}: rig {mark} berths: {e}"))?;
    }
    // Physical crew use this actual authored cab. Existing teleoperation from
    // the carrier retains its own admission; laying up a rig seats nobody and
    // takes no control lease.
    ensure_console(ctx, tv, cab).map_err(|e| format!("{id}: rig {mark}: {e}"))?;
    // 5. The hopper vault (doc 20 §4.2): the system principal's, no scope.
    if sink.row().is_some_and(|rig| rig.vault.is_none()) {
        let owner = hopper_owner().ok_or_else(|| {
            format!("{id}: rig {mark}: {VEHICLES_PRINCIPAL} is not a system principal id")
        })?;
        let vault = crate::port::apply::alloc_vault_id(ctx)
            .map_err(|e| format!("{id}: rig {mark} hopper vault: {e}"))?;
        mush_economy::create_vault(
            ctx,
            Vault {
                id: vault,
                owner,
                scope: None,
                name: SmolStr::new(format!("{mark} hopper")),
                backing: CustodyRef::SpatialInterior(hopper),
                status: VaultStatus::Active,
                revision: 1,
            },
        );
        if let Some(rig) = sink.row_mut() {
            rig.vault = Some(vault.0);
        }
        sink.save(ctx);
    }
    Ok(())
}

/// Steps 6 and 7 for one rig: the placement in the shed (only for a TV with no
/// placement record at all, held ones included: the hull step-7 rule) and the
/// title to the lessor (only for a TV with no asset record). Doc 20 cut SM.12b: a yard rig is
/// placed in its yard hull's bay, in the bay's rigs compartment (the lease's placement), and
/// titled to the lessor row it is handed — the house's.
pub(crate) fn place_and_title(
    ctx: &mut Ctx<'_>,
    id: &CanonicalId,
    tv: ObjId,
    place: &RigPlace,
    issuer: &SystemPrincipalId,
    lessor: &crate::port::PortOrgRow,
) -> Result<(), String> {
    let placed = ctx
        .w
        .module_state::<SpatialState>()
        .is_some_and(|st| st.placements.contains_key(&tv) || st.held_placement(tv).is_some());
    if !placed {
        match place {
            RigPlace::Shed(shed) => mush_sim::place_interior(ctx, tv, *shed, None),
            RigPlace::Bay { room, slot } => {
                mush_sim::place_interior(ctx, tv, *room, Some(slot.clone()))
            }
        }
        .map_err(|e| format!("{id}: rig #{}: {e}", tv.0))?;
    }
    let titled = ctx
        .w
        .module_state::<EconomyStore>()
        .is_some_and(|store| store.snapshot().asset(tv).is_some());
    if !titled {
        mush_economy::issue_title(
            ctx,
            tv,
            PrincipalId::Organization(OrgId(lessor.org)),
            Some(OrgScopeId(lessor.root_scope)),
            issuer.clone(),
            None,
        )
        .map_err(|e| format!("{id}: rig #{} could not be titled: {e}", tv.0))?;
    }
    Ok(())
}

/// Whether `vault` is a live hopper vault: present and owned by the system
/// principal (§4.2).
fn hopper_vault_ok(economy: Option<&EconomyStore>, vault: Option<u64>) -> bool {
    let owner = hopper_owner();
    vault.is_some_and(|vault| {
        economy.is_some_and(|economy| {
            economy.snapshot().vault(VaultId(vault)).is_some_and(|v| {
                Some(&v.owner) == owner.as_ref() && v.status == VaultStatus::Active
            })
        })
    })
}

/// **The readiness report's vehicles line** (doc 20 cut SM.3a; reported, never
/// gated — mining content never closes the trade-run desk): the first failing
/// check, else ready. `None` for an entry with no `vehicles` block.
pub(crate) fn vehicles_line(
    w: &World,
    store: &TacsimStore,
    entry: &CanonicalId,
    def: &PortDef,
    map: &PortMap,
) -> Option<(LineState, String)> {
    let vehicles = def.vehicles.as_ref()?;
    let pool = vehicles.pool;
    let org_name = def
        .orgs
        .iter()
        .find(|org| org.id == vehicles.org)
        .map_or_else(|| vehicles.org.to_string(), |org| org.name.clone());
    let missing = |text: String| Some((LineState::Missing, format!("{entry} vehicles: {text}")));
    let empty: &[RigRow] = &[];
    let rigs = map
        .vehicles
        .as_ref()
        .map_or(empty, |row| row.rigs.as_slice());
    let made = rigs.iter().filter(|rig| rig.n < pool).count();
    if made < usize::try_from(pool).unwrap_or(usize::MAX) {
        return missing(format!("{made} of {pool} are made."));
    }
    let shed = map.vehicles.as_ref().and_then(|row| row.shed);
    let spatial = w.module_state::<SpatialState>();
    let economy = w.module_state::<EconomyStore>();
    let lessor = map
        .orgs
        .get(&vehicles.org)
        .map(|row| PrincipalId::Organization(OrgId(row.org)));
    // Each design's rigs read alike (doc 32 cut CF.6c): how many are in the shed and leased, or
    // the first failing check's sentence.
    let tally = |rigs: &[RigRow], unit: &CanonicalId| -> Result<(usize, usize), String> {
        let interior = template_of(store, &vehicles.id, unit)
            .ok()
            .map(|(interior, _, _)| interior);
        let mut in_shed = 0_usize;
        let mut leased = 0_usize;
        for rig in rigs {
            let mark = &rig.mark;
            let gone = std::iter::once(rig.tv)
                .chain(rig.rooms.values().copied())
                .chain(shed)
                .find(|obj| !live(w, *obj));
            if let Some(obj) = gone {
                return Err(format!("{mark} (#{obj}) does not exist."));
            }
            let complete = interior.is_some_and(|interior| {
                interior
                    .rooms
                    .iter()
                    .all(|room| rig.rooms.contains_key(&room.id))
                    && [&interior.space, &interior.store].iter().all(|room| {
                        rig.rooms.get(*room).is_some_and(|obj| {
                            spatial.is_some_and(|st| st.spaces.contains_key(&ObjId(*obj)))
                        })
                    })
            });
            if !complete {
                return Err(format!("{mark}'s interior is incomplete."));
            }
            if !hopper_vault_ok(economy, rig.vault) {
                return Err(format!("{mark} has no hopper vault."));
            }
            let tv = ObjId(rig.tv);
            let titled = lessor
                .as_ref()
                .is_some_and(|lessor| crate::port::coop::titled_to(w, tv, lessor));
            if !titled {
                return Err(format!("{mark} is not titled to {org_name}."));
            }
            let parked = shed.is_some_and(|shed| {
                spatial.is_some_and(|st| {
                matches!(st.parent_of(tv), SpatialParent::Interior { space, .. } if space.0 == shed)
            })
            });
            if parked {
                in_shed = in_shed.saturating_add(1);
            }
            if lessor
                .as_ref()
                .and_then(|lessor| occator_lease_on(w, lessor, tv))
                .is_some()
            {
                leased = leased.saturating_add(1);
            }
        }
        Ok((in_shed, leased))
    };
    let (in_shed, leased) = match tally(rigs, &vehicles.unit) {
        Ok(counts) => counts,
        Err(text) => return missing(text),
    };
    // Doc 32 cut CF.6c: each further design, made in full, then tallied the same way.
    let mut designs = String::new();
    for terms in vehicles.all_terms() {
        let (Some(word), Design::Extra(i)) = (terms.word, terms.design) else {
            continue;
        };
        let rows = rig_rows(map, RigRows::Design(i));
        let made = rows.iter().filter(|rig| rig.n < terms.pool).count();
        let pool = terms.pool;
        if made < usize::try_from(pool).unwrap_or(usize::MAX) {
            return missing(format!("{word}: {made} of {pool} are made."));
        }
        match tally(rows, terms.unit) {
            Ok((in_shed, leased)) => designs.push_str(&format!(
                " {word}: {pool} of {pool} made; {in_shed} in the shed, {leased} leased."
            )),
            Err(text) => return missing(format!("{word}: {text}")),
        }
    }
    // Reviewer F13: the first programme hull, in row order, whose refit bay is not
    // laid up — reported here, never on the gated hulls line.
    if let Some(programme) = &def.programme {
        let bays = crate::port::hull::refit_bays(store, programme);
        if let Some(hull) = map.hulls.iter().find(|row| {
            bays.iter()
                .any(|(bay, _)| !crate::port::hull::bay_laid_up(w, row, bay))
        }) {
            return missing(format!("hull {}'s bay is not laid up.", hull.mark));
        }
    }
    Some((
        LineState::Ready,
        format!(
            "{entry} vehicles: {pool} of {pool} made and titled to {org_name}; {in_shed} in the \
             shed, {leased} leased.{designs}"
        ),
    ))
}

// ---- the queries the next cuts build on ------------------------------------------

/// **One rig in a hull's bay** (doc 20 cut SM.3a).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct RigInBay {
    /// Its slot number: the slot of its **live** lease record (Active or
    /// Forfeit), or `0` for a rig placed in the bay with no live record — which
    /// `+tv` reports as unlisted.
    pub slot: u8,
    /// The terrain vehicle.
    pub tv: ObjId,
    /// Its registry mark (the rig row's), else its name.
    pub mark: String,
    /// Its hopper vault.
    pub hopper: Option<VaultId>,
    /// Its live lease record's lease contract, `ContractId.0`.
    pub lease: Option<u64>,
}

/// **The bay rooms a hull's row records** (doc 20 cut SM.3a): its own unit's bays
/// and, so a held or standard view still sees them, every refit unit's — the bay
/// room is the row's, not the unit's (D-20-7).
pub(crate) fn bay_rooms(w: &World, view: &HullView<'_>) -> Vec<ObjId> {
    let mut rooms: Vec<ObjId> = view
        .interior
        .bays
        .iter()
        .filter_map(|bay| view.room(&bay.room))
        .collect();
    if let Some(store) = w.module_state::<TacsimStore>() {
        for (bay, _) in crate::port::hull::refit_bays(store, view.port.programme) {
            if let Some(room) = view.room(&bay.room)
                && !rooms.contains(&room)
            {
                rooms.push(room);
            }
        }
    }
    rooms
}

/// **What stands in the bay `room`**: every non-actor placement `Interior` in it. Crew may stand
/// there after leaving a console. They count as people aboard, never as unlisted vehicles with
/// hoppers.
pub(crate) fn stowed_in(w: &World, room: ObjId) -> impl Iterator<Item = ObjId> + '_ {
    w.module_state::<SpatialState>()
        .into_iter()
        .flat_map(move |st| {
            let inside = st.children_of(room).iter().copied();
            inside.filter(move |obj| match st.parent_of(*obj) {
                SpatialParent::Interior { space, .. } => {
                    space == room && w.get(*obj).is_none_or(|o| !o.kind.is_actor())
                }
                _ => false,
            })
        })
}

/// **The rigs placed in `view`'s bay** (doc 20 cut SM.3a): what is `stowed_in` one of
/// `bay_rooms`, by slot number — the numbered first, an unlisted rig (slot `0`) after them.
#[must_use]
pub fn rigs_in_bay(w: &World, view: &HullView<'_>) -> Vec<RigInBay> {
    let mut out: Vec<RigInBay> = Vec::new();
    for room in bay_rooms(w, view) {
        for obj in stowed_in(w, room) {
            // Doc 20 cut SM.12b: the one lessee reader — a yard rig reads its own slot and the
            // house's lease word (`HOUSE_LEASE`), never "unlisted".
            let record = crate::port::yard::rig_lease(w, obj);
            let record = record.as_ref();
            let mark = rig_row(w, obj)
                .map(|(_, rig)| rig)
                .or_else(|| crate::port::owned::rig_row(w, obj))
                .map_or_else(
                    || crate::port::coop::name_of(w, obj),
                    |rig| rig.mark.clone(),
                );
            out.push(RigInBay {
                slot: record.map_or(0, |record| record.slot),
                tv: obj,
                mark,
                hopper: hopper_of(w, obj),
                lease: record.map(|record| record.lease),
            });
        }
    }
    out.sort_by_key(|rig| (rig.slot == 0, rig.slot, rig.tv));
    out
}

/// **A rig's hopper vault** (doc 20 cut SM.3a): its rig row's `vault`.
#[must_use]
pub fn hopper_of(w: &World, tv: ObjId) -> Option<VaultId> {
    rig_row(w, tv)
        .map(|(_, rig)| rig)
        // Doc 39 cut IN.9: a commissioned rig's register row.
        .or_else(|| crate::port::owned::rig_row(w, tv))
        .and_then(|rig| rig.vault.map(VaultId))
}

/// **A rig's map row** (doc 20 cut SM.3a) and the port map that holds it. **Doc 20 cut SM.12b**:
/// a site map's yard rigs are searched after every pool's rows, so `hopper_of` and the tool
/// reads find a yard rig (they read `coop::programme_port`'s pool, which the validator makes the
/// yard's pool).
#[must_use]
pub fn rig_row(w: &World, tv: ObjId) -> Option<(&PortMap, &RigRow)> {
    let store = w.module_state::<TacsimStore>()?;
    store
        .port_maps()
        .find_map(|map| {
            lessor_rigs(map)
                .find(|rig| rig.tv == tv.0)
                .map(|rig| (map, rig))
        })
        .or_else(|| {
            store.port_maps().find_map(|map| {
                rig_rows(map, RigRows::Yard)
                    .iter()
                    .find(|rig| rig.tv == tv.0)
                    .map(|rig| (map, rig))
            })
        })
}

/// **The lessor's live lease on one rig** (doc 20 cut SM.3a; `trust_lease_on`'s
/// shape): non-terminal, issued by `lessor`, pledging `tv` as the lessor's
/// collateral and lease-shaped. It answers "is the economy lease live"; the
/// lease record answers "is the record live" (`TacsimStore::tv_lease_on`), and
/// `+tv` needs both (reviewer F2, F15).
#[must_use]
pub fn occator_lease_on<'a>(
    w: &'a World,
    lessor: &PrincipalId,
    tv: ObjId,
) -> Option<&'a EconomicContract> {
    w.module_state::<EconomyStore>()?
        .snapshot()
        .live_contracts()
        .find(|c| {
            !c.state.is_terminal()
                && c.issuer == *lessor
                && c.consent.terms.deliverables.iter().any(|d| {
                    matches!(
                        d,
                        Deliverable::Collateral { object, from } if *object == tv && from == lessor
                    )
                })
                && mush_economy::is_lease_shaped(c)
        })
}

/// **The rigs in `view`'s bay as the payload counts them** (doc 20 cut SM.3a;
/// §4.3, D-20-7): per rig its dry mass (its live unit's `dry_mass_t` × 1,000,
/// else the pool's unit's), its hopper vault and every good its hopper accepts
/// (every goods row whose stowage some compartment of the TV's logistics
/// accepts), in [`rigs_in_bay`]'s order.
///
/// # Errors
///
/// A rig whose unit or logistics cannot be read.
pub(crate) fn carried_rigs(
    w: &World,
    view: &HullView<'_>,
    goods: &GoodsTable,
) -> Result<Vec<CarriedRig>, String> {
    let rigs = rigs_in_bay(w, view);
    let store = w
        .module_state::<TacsimStore>()
        .ok_or_else(|| "the layer's state is absent".to_owned())?;
    let pool_unit = view.port.def.vehicles.as_ref().map(|v| v.unit.clone());
    let mut out = Vec::with_capacity(rigs.len() + 1);
    if let Some((_, half)) = crate::relay_mobile::mounted(w, view.hull()) {
        out.push(CarriedRig {
            tv: half.0,
            dry_kg: crate::relay_foundry::HALF_KG,
            hopper: None,
            goods: Vec::new(),
        });
    }
    for rig in rigs {
        if crate::relay_foundry::cargo(w, rig.tv) {
            out.push(CarriedRig {
                tv: rig.tv.0,
                dry_kg: crate::relay_foundry::HALF_KG,
                hopper: None,
                goods: Vec::new(),
            });
            continue;
        }
        if crate::relay_foundry::known_cargo(w, rig.tv) {
            return Err(format!("relay cargo #{} is unavailable", rig.tv.0));
        }
        out.push(carried_rig(
            w,
            store,
            rig.tv,
            rig.hopper,
            pool_unit.as_ref(),
            goods,
        )?);
    }
    Ok(out)
}

/// **Whether a unit in the bay is a combat hull, not a rig** (doc 36a lane 3, P0-5): its live
/// unit's spec carries no logistics — a casualty or wreck a tow loaded (doc 36 cuts GC.4, GC.5),
/// never a leased rig, which has a hopper and stowage. The bay gate reads it as inert cargo, as
/// it reads relay cargo: it has no excursion record to be out on, no hopper to be empty.
#[must_use]
pub(crate) fn combat_hull(w: &World, tv: ObjId) -> bool {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return false;
    };
    crate::port::hull::live_unit_id(w, tv)
        .and_then(|unit| store.definitions().specs.get(&unit))
        .is_some_and(|spec| combat_spec(w, tv, spec))
}

/// **Whether `spec` makes `tv` a combat hull rather than a rig**: no logistics, or (doc 39 cut
/// IN.9b) only a class template's (`LogisticsDef::derived_mass`) on a unit the yard did not
/// commission — a fielded tank or biped, not a register rig with its own locker.
fn combat_spec(w: &World, tv: ObjId, spec: &crate::definitions::UnitSpec) -> bool {
    spec.logistics.as_ref().is_none_or(|logistics| {
        logistics.derived_mass && crate::port::owned::rig_row(w, tv).is_none()
    })
}

/// **One rig as the payload counts it** ([`carried_rigs`]' per-rig read): its dry mass and the
/// goods its hopper accepts, from its live unit's logistics (a fitted root reads as its base
/// chassis, `crate::port::hull::live_unit_id`; doc 17h cut M8b G1), else the pool's unit's.
///
/// **Doc 36a lane 3 (P0-5)**: a hull whose unit carries no logistics — a combat casualty or
/// wreck a tow loaded into the bay (doc 36 cuts GC.4, GC.5) — weighs its FO-13 dry mass
/// (`crate::field_ops::dry_mass_kg_for_spec`) with no hopper and no goods, as relay cargo does,
/// so a loaded wreck never darkens the passage's basis.
///
/// # Errors
///
/// A rig whose unit cannot be read.
pub(crate) fn carried_rig(
    w: &World,
    store: &TacsimStore,
    tv: ObjId,
    hopper: Option<VaultId>,
    pool_unit: Option<&CanonicalId>,
    goods: &GoodsTable,
) -> Result<CarriedRig, String> {
    let unit = crate::port::hull::live_unit_id(w, tv)
        .or_else(|| pool_unit.cloned())
        .ok_or_else(|| format!("rig #{} has no unit", tv.0))?;
    let spec = store
        .definitions()
        .specs
        .get(&unit)
        .ok_or_else(|| format!("rig #{}'s unit {unit} has no spec", tv.0))?;
    let logistics = match spec.logistics.as_ref() {
        Some(logistics) if !combat_spec(w, tv, spec) => logistics,
        _ => {
            return Ok(CarriedRig {
                tv: tv.0,
                dry_kg: crate::field_ops::dry_mass_kg_for_spec(spec),
                hopper: None,
                goods: Vec::new(),
            });
        }
    };
    // Doc 39 cut IN.9b: a templated rig weighs its field-ops mass, as it always did.
    let dry_kg = if logistics.derived_mass {
        crate::field_ops::dry_mass_kg_for_spec(spec)
    } else {
        u64::from(logistics.dry_mass_t)
            .checked_mul(1_000)
            .ok_or_else(|| format!("rig #{}'s dry mass overflows", tv.0))?
    };
    let accepted: Vec<CanonicalId> = goods
        .goods
        .iter()
        .filter(|good| {
            logistics
                .stowage
                .values()
                .any(|compartment| compartment.accepts.contains(&good.stowage))
        })
        .map(|good| good.id.clone())
        .collect();
    Ok(CarriedRig {
        tv: tv.0,
        dry_kg,
        hopper: hopper.map(|vault| vault.0),
        goods: accepted,
    })
}
