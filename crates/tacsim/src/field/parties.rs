//! **Who is on a site's ground, and in which party** (doc 32 cut CF.2; Q-CF-4, Q-CF-5, Q-CF-11,
//! Q-CF-16, F-5).
//!
//! Everyone on the ground is admitted (Q-CF-16): every tactical unit placed directly on the
//! site's own domain, at its placement — rigs mid-drive and mid-mining included, after the
//! promotion settled them (Q-CF-31). Programme hulls on their pads are the carriers, admitted as
//! units at their pad poses since doc 32 cut CF.3 (Q-CF-19, [`super::carrier`]): a carrier is in
//! the party of the roster it launched, else a party of one led by its commander.
//!
//! A unit's party is its detachment activation when it flies an open DT flight on this site, else
//! a party of one (the degenerate detachment, F-5). A party's **leader** is the roster's current
//! leader (doc 26), else its slot-order leader; a party of one is led by whoever sits in it, else
//! by the operator who launched it. Two parties are **Friends** when one owner stands behind both
//! — the same organizer for two rosters, the same leader for two parties of one, or a roster's
//! organizer leading a party of one (Q-CF-5) — or, since doc 36 cut GC.10 (Q-36-10, F-1), when
//! their leaders or owners share an organization: an active organization membership, a faction
//! membership, or a faction's principalship, each only where fellow members may know it
//! ([`affiliations`]). A raider's organization (doc 36 cut GC.11) is a faction whose principal is
//! the raider's leader, so a member of it is the raider's friend. Friends rank below a leader's
//! mark and below hostility fire produced (the kernel's [`crate::arena::party::Relations`]).
//!
//! **Declared stances** (doc 40 cut FR.1; Q-38-23, Q-40-12, §4.2): mush-faction's stance table,
//! between the same [`Affiliation`]s, read as a field is built and at a join, never mid-field
//! ([`opening_stances`]). A party whose organization declared Hostile on one of another's opens
//! the field with a Hostile mark on it, exactly as a raider's standing mark (so it beats shared
//! membership and a later Friendly mark replaces it), and the live record keeps it
//! ([`FieldParty::stance_hostile`]) so a clear returns to it. A mutual Allied pair is a friendship
//! beside the ones above (below a mark and fire); a one-sided Allied is nothing. Neutral is no row.
//!
//! **Letters in admission order** (Q-CF-11): the parties sorted by their keys take `A`, `B`, … in
//! that order. Never by who promoted the site: the first letter would tell everyone on the ground
//! who marked whom, which is private (Q-CF-7).

use std::collections::{BTreeMap, BTreeSet};

use mush_core::{CanonicalId, Ctx, ObjId, World};
use mush_sim::DomainId;
use smol_str::SmolStr;

use super::record::{FieldParty, FieldUnit, PartyKey};
use crate::arena::PartyId;
use crate::arena::mind::SortieId;

/// **One unit the field will admit.**
#[derive(Clone, Debug)]
pub(crate) struct Entrant {
    /// The unit.
    pub unit: ObjId,
    /// Its party's key.
    pub key: PartyKey,
    /// Who leads its party, when anyone does.
    pub leader: Option<ObjId>,
    /// Who stands behind its party: the roster's organizer, else the leader.
    pub owner: Option<ObjId>,
    /// Who sits in it now, and on which station.
    pub pilot: Option<(ObjId, SmolStr)>,
    /// Its open hull epoch.
    pub epoch: Option<SortieId>,
    /// **Its open IC mind claim** (doc 23 cut S.4b-2, D-23-23 step 3): the rig record's
    /// `ClaimCursor::Open` token, whose retained seal the field admits it under; `None` seals
    /// the ROM as every entrant before S.4b.
    pub claim: Option<mush_core::CommitToken>,
    /// Everyone physically aboard it at admission, when it is a carrier (Q-CF-38).
    pub aboard: Vec<ObjId>,
    /// **The carrier it came from and goes home to** (doc 32 cut CF.6b): its DT flight's, its
    /// rig lease's hull, or its raider's fixture carrier.
    pub carrier: Option<ObjId>,
    /// **The organizations its leader and owner openly stand in** (doc 36 cut GC.10, Q-36-10).
    pub affiliations: BTreeSet<Affiliation>,
    /// **A director raid's hull** (doc 40 cut FR.2, Q-40-18): a fixture raider's whose carrier
    /// carries the raid director's `raid` key now.
    pub director: bool,
}

/// **One organization a character openly stands in** (doc 36 cut GC.10, Q-36-10, F-1): what two
/// parties share to be Friends.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub(crate) enum Affiliation {
    /// An organization it is an active member of.
    Org(mush_org::OrgId),
    /// A faction it is a member or a principal of.
    Faction(mush_faction::FactionId),
}

/// **The organizations `who` openly stands in** (doc 36 cut GC.10): each organization it is an
/// active member of, and each faction [`mush_faction::open_factions`] names, only where fellow
/// members may know it (public or members-know). A covert membership makes nobody a friend, so a
/// field's colours never tell anyone what it hides.
#[must_use]
pub(crate) fn affiliations(w: &World, who: ObjId) -> BTreeSet<Affiliation> {
    let mut out: BTreeSet<Affiliation> = mush_faction::open_factions(w, who)
        .into_iter()
        .map(Affiliation::Faction)
        .collect();
    if let Some(store) = w.module_state::<mush_org::OrgStore>() {
        let orgs = store.state();
        out.extend(
            orgs.member_orgs(who)
                .filter(|org| {
                    orgs.membership(*org, who).is_some_and(|m| {
                        m.status == mush_org::MembershipStatus::Active
                            && matches!(
                                m.visibility,
                                mush_org::Visibility::Public | mush_org::Visibility::MembersKnow
                            )
                    })
                })
                .map(Affiliation::Org),
        );
    }
    out
}

/// The affiliations of a party's leader and owner together.
fn party_affiliations(
    w: &World,
    leader: Option<ObjId>,
    owner: Option<ObjId>,
) -> BTreeSet<Affiliation> {
    let mut out = BTreeSet::new();
    for who in [leader, owner].into_iter().flatten() {
        out.extend(affiliations(w, who));
    }
    out
}

/// **Who stands behind `party`** (doc 36 cut GC.10): its leader and, for a roster, its
/// organizer — the principals a field's standing writes name. Deduplicated, in that order.
#[must_use]
pub(crate) fn principals(party: &FieldParty) -> Vec<ObjId> {
    let mut out: Vec<ObjId> = party.leader.into_iter().collect();
    if let PartyKey::Operation { operation } = party.key
        && !out.contains(&operation.organizer)
    {
        out.push(operation.organizer);
    }
    out
}

/// **The site's passive domain** (its port map's), when it is a lane site.
#[must_use]
pub(crate) fn site_domain(w: &World, entry: &CanonicalId) -> Option<DomainId> {
    let store = w.module_state::<crate::TacsimStore>()?;
    store
        .port_maps()
        .filter(|map| map.pack.as_str() == crate::definitions::content::LANE_PACK)
        .find(|map| &map.entry == entry)
        .and_then(|map| Some(DomainId(map.domain?)))
}

/// **Every lane site's passive domain, indexed once by site entry** (EXT-P2-12).
#[must_use]
pub(crate) fn site_domains(w: &World) -> BTreeMap<CanonicalId, DomainId> {
    let mut out = BTreeMap::new();
    let Some(store) = w.module_state::<crate::TacsimStore>() else {
        return out;
    };
    for map in store
        .port_maps()
        .filter(|map| map.pack.as_str() == crate::definitions::content::LANE_PACK)
    {
        if let Some(domain) = map.domain {
            out.entry(map.entry.clone()).or_insert(DomainId(domain));
        }
    }
    out
}

/// **Every tactical unit placed directly on any ground domain, grouped by domain in unit order**
/// (EXT-P2-12): a single pass over `UnitStore::units` instead of rescanning all units per site.
#[must_use]
pub(crate) fn ground_by_domain(w: &World) -> BTreeMap<DomainId, Vec<ObjId>> {
    let mut by_domain: BTreeMap<DomainId, Vec<ObjId>> = BTreeMap::new();
    let (Some(store), Some(spatial)) = (
        w.module_state::<mush_tactics::module::UnitStore>(),
        w.module_state::<mush_sim::SpatialState>(),
    ) else {
        return by_domain;
    };
    for &unit in store.units.keys() {
        if let mush_sim::SpatialParent::Direct { domain, .. } = spatial.parent_of(unit) {
            by_domain.entry(domain).or_default().push(unit);
        }
    }
    by_domain
}

/// **Every unit on the site's ground**, in unit order: a tactical unit placed directly on the
/// domain, the carriers on their pads included (doc 32 cut CF.3, Q-CF-19).
#[must_use]
pub(crate) fn on_ground(w: &World, domain: DomainId) -> Vec<ObjId> {
    let (Some(store), Some(spatial)) = (
        w.module_state::<mush_tactics::module::UnitStore>(),
        w.module_state::<mush_sim::SpatialState>(),
    ) else {
        return Vec::new();
    };
    store
        .units
        .keys()
        .copied()
        .filter(|unit| {
            matches!(
                spatial.parent_of(*unit),
                mush_sim::SpatialParent::Direct { domain: on, .. } if on == domain
            )
        })
        .collect()
}

/// **How many of `units` count against `[tacsim.field].max_units`** (Q-CF-21; doc 32 §15, the
/// review's CF-3a): every one but the casualties and wrecks the site record's index holds from
/// an earlier field (Q-CF-26, Q-CF-45), which are admitted all the same. Carriers count.
#[must_use]
pub(crate) fn counted(units: &[ObjId], record: &crate::surface::site_record::SiteRecord) -> usize {
    use crate::surface::site_record::LeftCondition;
    units
        .iter()
        .filter(|unit| {
            !record.units.iter().any(|left| {
                left.unit == **unit
                    && matches!(
                        left.condition,
                        LeftCondition::Casualty | LeftCondition::Wreck
                    )
            })
        })
        .count()
}

/// **How many units `site`'s ground holds against `[tacsim.field].max_units`** (Q-CF-21; doc
/// 36a §11 row 5): everyone the next promotion would admit — every tactical unit on the ground,
/// the carriers on their pads included, less the casualties a tug carries (a tow is one unit,
/// Q-36-20), the hulls held out under a licensed mind (Q-36-44), and the casualties and wrecks an
/// earlier field left ([`counted`]). The admission, the ramp's launch half
/// (`crate::surface::act::commands`) and a DT launch (`crate::detachment::sortie::prepare`) all
/// read it, so a launch refused at the ramp is exactly one the next promotion could not admit.
#[must_use]
pub(crate) fn site_population(
    w: &World,
    site: &CanonicalId,
    record: Option<&crate::surface::site_record::SiteRecord>,
) -> usize {
    let Some(domain) = site_domain(w, site) else {
        return 0;
    };
    let carried = record.map(crate::surface::tow::carried).unwrap_or_default();
    let units: Vec<ObjId> = on_ground(w, domain)
        .into_iter()
        .filter(|unit| {
            !carried.contains_key(unit)
                && !super::admit::held_out(w, *unit)
                // Doc 42b cut SU.3: a yielded hull is clutter, never admitted, never counted.
                && !super::raiders::yielded(w, *unit)
        })
        .collect();
    let ground = record.map_or(units.len(), |record| counted(&units, record));
    // Doc 40 cut FR.3 (Q-40-24): the launches in flight — each live pending row whose hull is
    // not on the ground yet, and each launch the field sent back aboard to join again — so two
    // carriers one short of the cap cannot both put a hull down.
    let mut flying: std::collections::BTreeSet<ObjId> = super::carrier::relaunching(w, site)
        .into_iter()
        .filter(|hull| !units.contains(hull))
        .collect();
    if let Some(record) = record {
        let cycle_ic = super::config(w).launch_cycle_ic(w.world_timeline().current().rate);
        flying.extend(
            record
                .pending_live(
                    w.world_ic_now().at,
                    crate::surface::excursion::LAUNCH_S,
                    cycle_ic,
                )
                .map(|row| row.hull)
                .filter(|hull| !units.contains(hull)),
        );
    }
    ground.saturating_add(flying.len())
}

/// **Who sits in `unit`**: the first occupied station, by station id.
///
/// The seat says who a unit's pilot is and nothing about whether they are there: the assignment
/// outlives a disconnect, so a character who logged off in the cab is still named here. Who
/// holds the controls is [`at_controls`]'s question (doc 45 cut AP.5).
///
/// **One pilot a unit** (Q-44-35: "in the field it is the seated pilot"). A hull with a second
/// occupied station still has one pilot, the first by station id; the second holder neither
/// keeps the unit's mind off nor is handed its controls. No unit the field admits with a seat
/// has more than one station today (a rig's `pilot`, a line hull's `cockpit`, a raider's crew
/// station), and a carrier's bridge is not a cockpit (`carrier_entrant`).
#[must_use]
pub(crate) fn seated(w: &World, unit: ObjId) -> Option<(ObjId, SmolStr)> {
    let state = w.module_state::<mush_sim::SpatialState>()?;
    let host = state.assignments.get(&unit)?;
    host.seats
        .iter()
        .next()
        .map(|(station, seat)| (seat.actor, SmolStr::new(station.as_str())))
}

/// **Who holds a unit's controls as a field takes it in** (doc 45 cut AP.5; Q-45-1, Q-45-2):
/// admission asks the connection as well as the seat.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum AtControls {
    /// Its seated player, connected over a live transport, conscious and at liberty: the seat
    /// is theirs, as before the cut.
    Pilot,
    /// No player's absence: a hired NPC sits in it (its hull is the doctrine's under its
    /// delivered orders, Q-CF-42; an NPC crew is not flown for an absent player, Q-45-13), or
    /// nobody does (a rig worked from its carrier, a carrier: doc 45 cut AP.7's).
    Mind,
    /// Its seated player is not at them, and the unit is an absent player's.
    Away(NotThere),
}

/// **Why a seated player is not at the controls** ([`AtControls::Away`]), in the order the
/// test asks.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum NotThere {
    /// Incapacitated or held (Q-44-43), connected or not: at once.
    Unfit,
    /// Their link was lost at `since_wall_s`, less than the field's five minutes ago
    /// (`super::absent::FIELD_LINKDEAD_GRACE_WALL_S`): the seat is theirs, link-dead, for what
    /// is left of the five minutes (Q-44-36).
    LinkLost {
        /// The wall second the link was lost.
        since_wall_s: i64,
    },
    /// Not connected: they quit (Q-44-46), their session ended long ago, or they hold only a
    /// bare connection, which is never a presence (doc 44 cut MW.24). At once.
    Gone,
}

/// **Whether `pilot`, seated in a unit, holds its controls now** ([`AtControls`]; doc 45 cut
/// AP.5). The test is the one the field's hand-over and its way back already make
/// (`super::absent`): fit ([`super::absent::fit`]: conscious and at liberty, Q-44-43) and on
/// watch ([`crate::port_tick::on_watch`]: connected, over a live transport). So:
///
/// - a live connection is at the controls, a `DARK` wizard's included: `DARK` hides a
///   character from a room and from `WHO`, and they still type;
/// - a link-dead session is not on watch. When its link was lost is `lost`'s answer
///   (`super::admit::link_lost_at`), which is `None` once the five minutes have run;
/// - a bare SSH `mind push` connection is neither connected nor live (doc 44 cut MW.24);
/// - `mush-npc`'s `present_for_ambient` (doc 44 cut MW.18) is narrower on purpose, and stays
///   so: it asks who an NPC may speak to unprompted (not `DARK`, typed within ten minutes),
///   which is not who may fly a unit. An idle pilot is still a pilot.
#[must_use]
pub(crate) fn at_controls(w: &World, pilot: Option<ObjId>, lost: Option<i64>) -> AtControls {
    let Some(pilot) = pilot else {
        return AtControls::Mind;
    };
    if super::orders::is_npc(w, pilot) {
        return AtControls::Mind;
    }
    if !super::absent::fit(w, pilot) {
        return AtControls::Away(NotThere::Unfit);
    }
    if crate::port_tick::on_watch(w, pilot) {
        return AtControls::Pilot;
    }
    AtControls::Away(
        lost.map_or(NotThere::Gone, |since_wall_s| NotThere::LinkLost {
            since_wall_s,
        }),
    )
}

/// An open flight's operation, its epoch, its roster's leader, its organizer and its carrier.
type FlightFacts = (
    crate::detachment::sortie::OperationId,
    Option<SortieId>,
    Option<ObjId>,
    Option<ObjId>,
    ObjId,
);

/// **The open DT flight `unit` flies on `entry`**, as its operation and the flight's epoch.
fn flight_of(ctx: &Ctx<'_>, unit: ObjId, entry: &CanonicalId) -> Option<FlightFacts> {
    let handles = ctx
        .w
        .module_state::<crate::detachment::sortie::SortieHandles>()?;
    let head = ctx.action_state(&handles.heads, &unit).ok()??;
    let flight = ctx.action_state(&handles.flights, &head.flight).ok()??;
    if !flight.phase.open() || &flight.site != entry {
        return None;
    }
    let leader = ctx
        .action_state(&handles.operations, &flight.operation)
        .ok()
        .flatten()
        .and_then(roster_leader);
    Some((
        flight.operation,
        flight.epoch.as_ref().map(|open| open.id),
        leader,
        Some(flight.operation.organizer),
        flight.carrier,
    ))
}

/// **An operation's current leader** (doc 26): once reconciled (`record.command` is `Some`),
/// strictly its command roster's current leader (`None` if leaderless or unreadable — never
/// falling back to a deposed or revoked slot-0 controller); before first reconciliation
/// (`record.command` is `None`), its first slot's planned controller.
pub(crate) fn roster_leader(record: &crate::detachment::sortie::OperationRecord) -> Option<ObjId> {
    match record.command.as_deref() {
        Some(saved) => mush_tactics::detachment::roster::DetachmentRoster::restore(saved)
            .ok()
            .and_then(|roster| roster.leader().map(|leader| leader.character)),
        None => record
            .roster
            .plan
            .slots
            .first()
            .and_then(|slot| slot.controller.character()),
    }
}

/// **Where the leader rules read an operation's record**: a command's context, or the context a
/// panel feed is pulled with. One rule ([`current_leader`]) answers both, so a panel and `+field`
/// name the same leader.
pub(crate) trait OperationReads {
    /// The operation's record; `None` when there is none or it will not read.
    fn operation(
        &self,
        id: &crate::detachment::sortie::OperationId,
    ) -> Option<&crate::detachment::sortie::OperationRecord>;
}

impl OperationReads for Ctx<'_> {
    fn operation(
        &self,
        id: &crate::detachment::sortie::OperationId,
    ) -> Option<&crate::detachment::sortie::OperationRecord> {
        let handles = self
            .w
            .module_state::<crate::detachment::sortie::SortieHandles>()?;
        self.action_state(&handles.operations, id).ok().flatten()
    }
}

impl OperationReads for mush_core::HookReadContext<'_> {
    fn operation(
        &self,
        id: &crate::detachment::sortie::OperationId,
    ) -> Option<&crate::detachment::sortie::OperationRecord> {
        let handles = self
            .world()
            .module_state::<crate::detachment::sortie::SortieHandles>()?;
        self.action_state(&handles.operations, id).ok().flatten()
    }
}

/// **Who leads `party` now** (doc 36a §11 row 6): a roster party's leader is its operation's
/// current command roster, read at command time as [`entrants`] reads it at admission, so a
/// succession (doc 26) moves the mark with it — the successor marks, the deposed leader does
/// not. A party of one, or a fixture raider's, keeps the leader its row names. An operation
/// record that will not read keeps the row's leader too.
#[must_use]
pub(crate) fn current_leader(reads: &impl OperationReads, party: &FieldParty) -> Option<ObjId> {
    match party.key {
        PartyKey::Operation { operation } => reads
            .operation(&operation)
            .map_or(party.leader, roster_leader),
        PartyKey::Unit { .. } | PartyKey::Fixture { .. } => party.leader,
    }
}

/// **Whether every operation in `live` reads**: for a feed that must not take a party it cannot
/// tell the crew of for one the reader has no part in. One without its record reads, as nobody's.
#[must_use]
pub(crate) fn operations_read(
    hook: Option<&mush_core::HookReadContext<'_>>,
    live: &super::FieldLive,
) -> bool {
    live.parties.iter().all(|party| match party.key {
        PartyKey::Operation { operation } => hook.is_some_and(|hook| {
            hook.world()
                .module_state::<crate::detachment::sortie::SortieHandles>()
                .is_some_and(|handles| {
                    hook.action_state(&handles.operations, &operation)
                        .inspect_err(|error| {
                            tracing::warn!(%error, "tacsim: an operation cannot be read");
                        })
                        .is_ok()
                })
        }),
        PartyKey::Unit { .. } | PartyKey::Fixture { .. } => true,
    })
}

/// **Whether `who` holds a slot of an operation now**, read as [`roster_leader`] reads it: its
/// command roster once reconciled, its planned slots before.
fn roster_names(record: &crate::detachment::sortie::OperationRecord, who: ObjId) -> bool {
    match record.command.as_deref() {
        Some(saved) => mush_tactics::detachment::roster::DetachmentRoster::restore(saved)
            .is_ok_and(|roster| {
                roster
                    .members()
                    .iter()
                    .any(|member| member.controller.character() == Some(who))
            }),
        None => record
            .roster
            .plan
            .slots
            .iter()
            .any(|slot| slot.controller.character() == Some(who)),
    }
}

/// **Whether `who` holds a slot of `party`'s operation now** ([`roster_names`]). A party of one has
/// no roster, and an operation that will not read names nobody.
#[must_use]
pub(crate) fn on_roster(reads: &impl OperationReads, party: &FieldParty, who: ObjId) -> bool {
    match party.key {
        PartyKey::Operation { operation } => reads
            .operation(&operation)
            .is_some_and(|record| roster_names(record, who)),
        PartyKey::Unit { .. } | PartyKey::Fixture { .. } => false,
    }
}

/// **The party `actor` leads in `live` now** ([`current_leader`] over the record's parties).
#[must_use]
pub(crate) fn led_now(
    reads: &impl OperationReads,
    live: &super::FieldLive,
    actor: ObjId,
) -> Option<PartyId> {
    live.parties
        .iter()
        .find(|party| current_leader(reads, party) == Some(actor))
        .map(|party| party.party)
}

/// **Every party `actor` leads in `live` now** ([`current_leader`] over the record's parties, in
/// letter order; the 38b review's F-08): a commander may lead a carrier's party of one and the
/// operation it launched into the field at once.
#[must_use]
pub(crate) fn led_all(ctx: &Ctx<'_>, live: &super::FieldLive, actor: ObjId) -> Vec<PartyId> {
    live.parties
        .iter()
        .filter(|party| current_leader(ctx, party) == Some(actor))
        .map(|party| party.party)
        .collect()
}

/// **Each entrant the field already admitted keeps its live party's key** (the 38b review's F-08;
/// `super::carrier::joining_as`): the entrants of a join are built afresh, and a carrier admitted
/// as its commander's party of one reads as the operation its first launch belongs to; the
/// friendships and the stance table key by party, so they read the record's key, not the fresh
/// one.
pub(crate) fn keep_admitted_keys(entrants: &mut [Entrant], live: &super::FieldLive) {
    for entrant in entrants.iter_mut() {
        if let Some(key) = live
            .units
            .iter()
            .find(|row| row.unit == entrant.unit)
            .and_then(|row| live.parties.iter().find(|party| party.party == row.party))
            .map(|party| party.key)
        {
            entrant.key = key;
        }
    }
}

/// **The rig's own record on the excursion family**, when it has one.
pub(crate) fn rig_record(
    ctx: &Ctx<'_>,
    unit: ObjId,
) -> Option<crate::surface::excursion::RigRecord> {
    let handles = ctx.w.module_state::<crate::port::families::PortHandles>()?;
    ctx.action_state(
        &handles.families.excursions,
        &crate::surface::excursion::RigKey(unit),
    )
    .ok()
    .flatten()
    .cloned()
}

/// **Party identity and current leader of one unit standing on a site's ground**, read
/// authoritatively inside an offer projection or [`mush_core::ActionTxn`] (HIGH-57).
#[derive(Clone, Copy, Debug, PartialEq, Eq, serde::Serialize, serde::Deserialize)]
#[serde(deny_unknown_fields)]
pub(crate) struct GroundParty {
    /// The unit.
    pub unit: ObjId,
    /// Its party's key.
    pub key: PartyKey,
    /// Who leads its party, when anyone does.
    pub leader: Option<ObjId>,
}

/// Shared party-ownership resolution for [`ground_parties_in_engine`] (offer projection)
/// and [`ground_parties_in_txn`] (live transaction recheck).
fn ground_parties_with(
    w: &World,
    entry: &CanonicalId,
    units: &[ObjId],
    mut head_of: impl FnMut(
        ObjId,
    ) -> Result<
        Option<crate::detachment::sortie::UnitHead>,
        mush_core::ActionError,
    >,
    mut flight_of: impl FnMut(
        &crate::detachment::sortie::FlightKey,
    ) -> Result<
        Option<crate::detachment::sortie::Flight>,
        mush_core::ActionError,
    >,
    mut operation_of: impl FnMut(
        &crate::detachment::sortie::OperationId,
    ) -> Result<
        Option<crate::detachment::sortie::OperationRecord>,
        mush_core::ActionError,
    >,
    mut rig_of: impl FnMut(
        ObjId,
    ) -> Result<
        Option<crate::surface::excursion::RigRecord>,
        mush_core::ActionError,
    >,
) -> Result<Vec<GroundParty>, mush_core::ActionError> {
    type OpenFlight = (
        ObjId,
        (crate::detachment::sortie::OperationId, Option<ObjId>, ObjId),
    );
    let mut flights: Vec<OpenFlight> = Vec::new();
    for &unit in units {
        let Some(head) = head_of(unit)? else {
            continue;
        };
        let Some(flight) = flight_of(&head.flight)? else {
            continue;
        };
        if !flight.phase.open() || &flight.site != entry {
            continue;
        }
        let leader = operation_of(&flight.operation)?
            .as_ref()
            .and_then(roster_leader);
        flights.push((unit, (flight.operation, leader, flight.carrier)));
    }
    let mut out = Vec::with_capacity(units.len());
    for &unit in units {
        if super::carrier::is_carrier(w, unit) {
            let roster = flights
                .iter()
                .map(|(_, facts)| facts)
                .filter(|facts| facts.2 == unit)
                .min_by_key(|facts| facts.0);
            let commander = crate::port::coop::helm_holder(w, unit);
            let (key, leader) = match roster {
                Some((operation, leader, _)) => (
                    PartyKey::Operation {
                        operation: *operation,
                    },
                    *leader,
                ),
                None => (PartyKey::Unit { unit }, commander),
            };
            out.push(GroundParty { unit, key, leader });
            continue;
        }
        if let Some((_, (operation, leader, _))) = flights.iter().find(|(flier, _)| *flier == unit)
        {
            out.push(GroundParty {
                unit,
                key: PartyKey::Operation {
                    operation: *operation,
                },
                leader: *leader,
            });
            continue;
        }
        if let Some(leader) = super::raiders::leader_of(w, unit) {
            out.push(GroundParty {
                unit,
                key: PartyKey::Fixture { leader },
                leader: Some(leader),
            });
            continue;
        }
        let pilot = seated(w, unit).map(|(actor, _)| actor);
        let operator =
            rig_of(unit)?.and_then(|record| record.excursion.as_ref().map(|ex| ex.operator));
        out.push(GroundParty {
            unit,
            key: PartyKey::Unit { unit },
            leader: pilot.or(operator),
        });
    }
    Ok(out)
}

/// **Resolve each unit's party and leader on `entry`'s ground from `engine`** (HIGH-57, offer
/// projection).
pub(crate) fn ground_parties_in_engine(
    engine: &mush_core::Engine,
    excursions: &mush_core::StateFamilyHandle<
        crate::surface::excursion::RigKey,
        crate::surface::excursion::RigRecord,
    >,
    entry: &CanonicalId,
    units: &[ObjId],
) -> Result<Vec<GroundParty>, mush_core::ActionError> {
    let w = &engine.world;
    let handles = w.module_state::<crate::detachment::sortie::SortieHandles>();
    let state = engine.action_state();
    ground_parties_with(
        w,
        entry,
        units,
        |unit| match handles {
            Some(h) => state.get(&h.heads, &unit).map(|v| v.cloned()).map_err(|_| {
                crate::port_tick::port_error(
                    mush_core::ActionErrorCode::Integrity,
                    "the flight heads are unavailable",
                )
            }),
            None => Ok(None),
        },
        |key| match handles {
            Some(h) => state.get(&h.flights, key).map(|v| v.cloned()).map_err(|_| {
                crate::port_tick::port_error(
                    mush_core::ActionErrorCode::Integrity,
                    "the flight records are unavailable",
                )
            }),
            None => Ok(None),
        },
        |op| match handles {
            Some(h) => state
                .get(&h.operations, op)
                .map(|v| v.cloned())
                .map_err(|_| {
                    crate::port_tick::port_error(
                        mush_core::ActionErrorCode::Integrity,
                        "the operation records are unavailable",
                    )
                }),
            None => Ok(None),
        },
        |unit| {
            state
                .get(excursions, &crate::surface::excursion::RigKey(unit))
                .map(|v| v.cloned())
                .map_err(|_| {
                    crate::port_tick::port_error(
                        mush_core::ActionErrorCode::Integrity,
                        "the rig records are unavailable",
                    )
                })
        },
    )
}

/// **Authoritatively resolve each unit's party and leader on `entry`'s ground inside `txn`**
/// (HIGH-57): matches [`entrants`]'s party-ownership rules using transaction reads of
/// detachment flights and rig records.
pub(crate) fn ground_parties_in_txn(
    w: &World,
    txn: &mut mush_core::ActionTxn<'_>,
    excursions: &mush_core::StateFamilyHandle<
        crate::surface::excursion::RigKey,
        crate::surface::excursion::RigRecord,
    >,
    entry: &CanonicalId,
    units: &[ObjId],
) -> Result<Vec<GroundParty>, mush_core::ActionError> {
    let handles = w
        .module_state::<crate::detachment::sortie::SortieHandles>()
        .cloned();
    let txn_cell = std::cell::RefCell::new(txn);
    ground_parties_with(
        w,
        entry,
        units,
        |unit| match &handles {
            Some(h) => txn_cell
                .borrow_mut()
                .get(&h.heads, &unit)
                .map(|v| v.cloned())
                .map_err(|_| {
                    crate::port_tick::port_error(
                        mush_core::ActionErrorCode::Integrity,
                        "the flight heads are unavailable",
                    )
                }),
            None => Ok(None),
        },
        |key| match &handles {
            Some(h) => txn_cell
                .borrow_mut()
                .get(&h.flights, key)
                .map(|v| v.cloned())
                .map_err(|_| {
                    crate::port_tick::port_error(
                        mush_core::ActionErrorCode::Integrity,
                        "the flight records are unavailable",
                    )
                }),
            None => Ok(None),
        },
        |op| match &handles {
            Some(h) => txn_cell
                .borrow_mut()
                .get(&h.operations, op)
                .map(|v| v.cloned())
                .map_err(|_| {
                    crate::port_tick::port_error(
                        mush_core::ActionErrorCode::Integrity,
                        "the operation records are unavailable",
                    )
                }),
            None => Ok(None),
        },
        |unit| {
            txn_cell
                .borrow_mut()
                .get(excursions, &crate::surface::excursion::RigKey(unit))
                .map(|v| v.cloned())
                .map_err(|_| {
                    crate::port_tick::port_error(
                        mush_core::ActionErrorCode::Integrity,
                        "the rig records are unavailable",
                    )
                })
        },
    )
}

/// **Each unit on the ground as the field admits it** (this module's head), in unit order. A
/// carrier takes the party of the first open flight on this site it launched (by operation),
/// else a party of one led by its commander (doc 32 cut CF.3).
#[must_use]
pub(crate) fn entrants(ctx: &Ctx<'_>, entry: &CanonicalId, units: &[ObjId]) -> Vec<Entrant> {
    let flights: Vec<(ObjId, FlightFacts)> = units
        .iter()
        .filter_map(|unit| flight_of(ctx, *unit, entry).map(|facts| (*unit, facts)))
        .collect();
    units
        .iter()
        .map(|unit| {
            if super::carrier::is_carrier(ctx.w, *unit) {
                return carrier_entrant(ctx, *unit, &flights);
            }
            let pilot = seated(ctx.w, *unit);
            if let Some((_, (operation, epoch, leader, organizer, carrier))) =
                flights.iter().find(|(flier, _)| flier == unit)
            {
                return Entrant {
                    unit: *unit,
                    key: PartyKey::Operation {
                        operation: *operation,
                    },
                    leader: *leader,
                    owner: *organizer,
                    pilot,
                    epoch: *epoch,
                    claim: None,
                    aboard: Vec::new(),
                    carrier: Some(*carrier),
                    affiliations: party_affiliations(ctx.w, *leader, *organizer),
                    director: false,
                };
            }
            // A fixture raider's hull: its leader's party (doc 32 cut CF.6, Q-CF-44).
            if let Some(leader) = super::raiders::leader_of(ctx.w, *unit) {
                return Entrant {
                    unit: *unit,
                    key: PartyKey::Fixture { leader },
                    leader: Some(leader),
                    owner: Some(leader),
                    pilot,
                    epoch: None,
                    claim: None,
                    aboard: Vec::new(),
                    carrier: super::raiders::carrier_of(ctx.w, *unit),
                    affiliations: affiliations(ctx.w, leader),
                    director: super::raiders::carrier_of(ctx.w, *unit)
                        .is_some_and(|carrier| crate::surface::raid::director_raid(ctx.w, carrier)),
                };
            }
            let record = rig_record(ctx, *unit);
            let operator = record
                .as_ref()
                .and_then(|record| record.excursion.as_ref().map(|out| out.operator));
            let leader = pilot.as_ref().map(|(actor, _)| *actor).or(operator);
            Entrant {
                unit: *unit,
                key: PartyKey::Unit { unit: *unit },
                leader,
                owner: leader,
                pilot,
                epoch: record
                    .as_ref()
                    .and_then(|record| record.sortie.as_ref().map(|open| open.id)),
                claim: record
                    .as_ref()
                    .and_then(|record| match record.claim.as_deref() {
                        Some(crate::surface::excursion::ClaimCursor::Open { open, .. }) => {
                            Some(*open)
                        }
                        _ => None,
                    }),
                aboard: Vec::new(),
                carrier: record
                    .as_ref()
                    .and_then(|record| record.excursion.as_ref().map(|out| out.hull)),
                affiliations: party_affiliations(ctx.w, leader, None),
                director: false,
            }
        })
        .collect()
}

/// **A carrier as the field admits it** (Q-CF-19, Q-CF-38): the roster it launched, else its
/// commander's party of one; no pilot (its helm is not a cockpit); its own hull epoch; everyone
/// aboard.
fn carrier_entrant(ctx: &Ctx<'_>, carrier: ObjId, flights: &[(ObjId, FlightFacts)]) -> Entrant {
    let roster = flights
        .iter()
        .map(|(_, facts)| facts)
        .filter(|facts| facts.4 == carrier)
        .min_by_key(|facts| facts.0);
    let commander = crate::port::coop::helm_holder(ctx.w, carrier);
    let (key, leader, owner) = match roster {
        Some((operation, _, leader, organizer, _)) => (
            PartyKey::Operation {
                operation: *operation,
            },
            *leader,
            *organizer,
        ),
        None => (PartyKey::Unit { unit: carrier }, commander, commander),
    };
    Entrant {
        unit: carrier,
        key,
        leader,
        owner,
        pilot: None,
        epoch: super::carrier::open_epoch(ctx, carrier),
        claim: None,
        aboard: super::carrier::souls_aboard(ctx.w, carrier),
        carrier: None,
        affiliations: party_affiliations(ctx.w, leader, owner),
        director: false,
    }
}

/// **The parties the entrants form, lettered in admission order**, and each unit's row.
///
/// # Errors
///
/// More parties than the alphabet holds.
pub(crate) fn letter(
    entrants: &[Entrant],
) -> Result<(Vec<FieldParty>, Vec<FieldUnit>), &'static str> {
    let mut keys: BTreeMap<PartyKey, (Option<ObjId>, Option<ObjId>)> = BTreeMap::new();
    for entrant in entrants {
        keys.entry(entrant.key)
            .or_insert((entrant.leader, entrant.owner));
    }
    let mut letters: BTreeMap<PartyKey, PartyId> = BTreeMap::new();
    let mut parties = Vec::new();
    for (n, (key, (leader, _))) in keys.iter().enumerate() {
        let party = PartyId::nth(n).ok_or("more parties are on the ground than a field letters")?;
        letters.insert(*key, party);
        parties.push(FieldParty {
            party,
            key: *key,
            leader: *leader,
            stance_hostile: Vec::new(),
            director: entrants
                .iter()
                .any(|entrant| entrant.key == *key && entrant.director),
        });
    }
    parties.sort_by_key(|party| party.party);
    let mut units: Vec<FieldUnit> = entrants
        .iter()
        .filter_map(|entrant| {
            Some(FieldUnit {
                unit: entrant.unit,
                party: *letters.get(&entrant.key)?,
                pilot: entrant.pilot.clone(),
                epoch: entrant.epoch,
                aboard: entrant.aboard.clone(),
                arrived: false,
                away: None,
            })
        })
        .collect();
    units.sort_by_key(|row| row.unit);
    Ok((parties, units))
}

/// What two parties may share to be Friends: an owner, or an organization.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
enum Tie {
    Owner(ObjId),
    Org(Affiliation),
}

/// Every pair of parties some tie holds together, each pair once, lower letter first.
fn pair_up(ties: impl IntoIterator<Item = (Tie, PartyId)>) -> Vec<(PartyId, PartyId)> {
    let mut by_tie: BTreeMap<Tie, BTreeSet<PartyId>> = BTreeMap::new();
    for (tie, party) in ties {
        by_tie.entry(tie).or_default().insert(party);
    }
    let mut pairs = BTreeSet::new();
    for set in by_tie.values() {
        for a in set {
            for b in set {
                if a < b {
                    pairs.insert((*a, *b));
                }
            }
        }
    }
    pairs.into_iter().collect()
}

/// **The standing friendships** (Q-CF-5; doc 36 cut GC.10, Q-36-10): every pair of parties one
/// owner stands behind, or whose leaders or owners share an organization ([`affiliations`]).
#[must_use]
pub(crate) fn friends(entrants: &[Entrant], parties: &[FieldParty]) -> Vec<(PartyId, PartyId)> {
    let letter_of = |key: &PartyKey| {
        parties
            .iter()
            .find(|party| &party.key == key)
            .map(|party| party.party)
    };
    let mut ties = Vec::new();
    for entrant in entrants {
        let Some(party) = letter_of(&entrant.key) else {
            continue;
        };
        if let Some(owner) = entrant.owner {
            ties.push((Tie::Owner(owner), party));
        }
        ties.extend(
            entrant
                .affiliations
                .iter()
                .map(|affiliation| (Tie::Org(*affiliation), party)),
        );
    }
    pair_up(ties)
}

/// **The standing friendships of a field's parties, read now** (doc 36 cut GC.10): [`friends`]'s
/// rule over the live record's parties, each owned by its leader or, for a roster, its organizer,
/// and since doc 40 cut FR.1 every mutually Allied pair (Q-40-14: the void counts it as it counts
/// shared membership). The demotion reads it to tell friendly fire.
#[must_use]
pub(crate) fn friends_of(w: &World, parties: &[FieldParty]) -> Vec<(PartyId, PartyId)> {
    let mut ties = Vec::new();
    let mut sides: BTreeMap<PartyId, BTreeSet<Affiliation>> = BTreeMap::new();
    for party in parties {
        let owner = match party.key {
            PartyKey::Operation { operation } => Some(operation.organizer),
            PartyKey::Unit { .. } | PartyKey::Fixture { .. } => party.leader,
        };
        if let Some(owner) = owner {
            ties.push((Tie::Owner(owner), party.party));
        }
        let affiliations = party_affiliations(w, party.leader, owner);
        ties.extend(
            affiliations
                .iter()
                .map(|affiliation| (Tie::Org(*affiliation), party.party)),
        );
        sides.insert(party.party, affiliations);
    }
    let mut pairs: BTreeSet<(PartyId, PartyId)> = pair_up(ties).into_iter().collect();
    pairs.extend(declared(w, &sides).1);
    pairs.into_iter().collect()
}

/// An organization as a side of mush-faction's stance table.
fn stance_side(affiliation: Affiliation) -> mush_faction::StanceSide {
    match affiliation {
        Affiliation::Org(org) => mush_faction::StanceSide::Org(org),
        Affiliation::Faction(faction) => mush_faction::StanceSide::Faction(faction),
    }
}

/// **Each party's organizations**: the union of its entrants' [`affiliations`].
fn party_sides(
    entrants: &[Entrant],
    parties: &[FieldParty],
) -> BTreeMap<PartyId, BTreeSet<Affiliation>> {
    let mut sides: BTreeMap<PartyId, BTreeSet<Affiliation>> = parties
        .iter()
        .map(|party| (party.party, BTreeSet::new()))
        .collect();
    for entrant in entrants {
        if let Some(party) = parties.iter().find(|party| party.key == entrant.key) {
            sides
                .entry(party.party)
                .or_default()
                .extend(entrant.affiliations.iter().copied());
        }
    }
    sides
}

/// A set of party pairs.
type Pairs = BTreeSet<(PartyId, PartyId)>;

/// **The declared stances between `sides`, read now** (doc 40 cut FR.1; Q-40-12): every ordered
/// pair `(by, of)` where an organization of `by` declared Hostile on one of `of`'s, and every pair
/// some organization of each holds mutually Allied with one of the other's, lower letter first.
fn declared(w: &World, sides: &BTreeMap<PartyId, BTreeSet<Affiliation>>) -> (Pairs, Pairs) {
    let mut hostile = BTreeSet::new();
    let mut allied = BTreeSet::new();
    let Some(table) = w
        .module_state::<mush_faction::FactionState>()
        .filter(|table| !table.stances.is_empty())
    else {
        return (hostile, allied);
    };
    for (by, mine) in sides {
        for (of, theirs) in sides {
            if by == of {
                continue;
            }
            let any =
                |held: &dyn Fn(mush_faction::StanceSide, mush_faction::StanceSide) -> bool| {
                    mine.iter().any(|a| {
                        theirs
                            .iter()
                            .any(|b| held(stance_side(*a), stance_side(*b)))
                    })
                };
            if any(&|a, b| table.stance(a, b) == mush_faction::Stance::Hostile) {
                hostile.insert((*by, *of));
            }
            if by < of && any(&|a, b| table.mutually_allied(a, b)) {
                allied.insert((*by, *of));
            }
        }
    }
    (hostile, allied)
}

/// **What a field opens with by standing word** (doc 40 cut FR.1, §4.2).
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub(crate) struct OpeningStances {
    /// Every `(by, of)`: `by`'s leader opens marking `of` Hostile — `by`'s organizations declared
    /// Hostile on `of`'s, or `by` is a fixture raider (Q-CF-44).
    pub hostile: Vec<(PartyId, PartyId)>,
    /// Every mutually Allied pair, lower letter first: a friendship (Q-40-12).
    pub allied: Vec<(PartyId, PartyId)>,
}

/// **The stance table read over `parties` now** (doc 40 cut FR.1; Q-38-23): at admission over
/// every party, at a join for the pairs the joining party opens.
#[must_use]
pub(crate) fn opening_stances(
    w: &World,
    entrants: &[Entrant],
    parties: &[FieldParty],
) -> OpeningStances {
    let (mut hostile, allied) = declared(w, &party_sides(entrants, parties));
    // A fixture raider's leader holds a standing Hostile mark on every other party (doc 32 cut
    // CF.6, Q-CF-44): the raider fights whoever it finds, with no player connected.
    for raider in parties.iter().filter(|party| party.key.is_fixture()) {
        for other in parties.iter().filter(|other| other.party != raider.party) {
            hostile.insert((raider.party, other.party));
        }
    }
    OpeningStances {
        hostile: hostile.into_iter().collect(),
        allied: allied.into_iter().collect(),
    }
}

/// **The opening Hostile marks a live record's `stance_hostile` rows hold that name `party`**
/// (doc 40 cut FR.1), as the kernel's `(by, of, mark)` rows.
#[must_use]
pub(crate) fn standing_marks(
    parties: &[FieldParty],
    party: Option<PartyId>,
) -> Vec<(PartyId, PartyId, crate::arena::party::Mark)> {
    parties
        .iter()
        .flat_map(|by| {
            by.stance_hostile
                .iter()
                .map(move |of| (by.party, *of, crate::arena::party::Mark::Hostile))
        })
        .filter(|(by, of, _)| party.is_none_or(|party| *by == party || *of == party))
        .collect()
}

/// **The parties on `site`'s ground as a field would admit them now, and which are Friends**
/// (doc 36 cut GC.10; Q-36-10): the presence picture's parties, lettered, with every standing
/// friendship among them — since doc 40 cut FR.1 each mutually Allied pair too, and each party's
/// `stance_hostile` as admission would write it. Staff and the gates read it; nothing is written.
#[must_use]
pub fn friends_on_ground(
    ctx: &Ctx<'_>,
    site: &CanonicalId,
) -> (Vec<FieldParty>, Vec<(PartyId, PartyId)>) {
    let Some(domain) = site_domain(ctx.w, site) else {
        return (Vec::new(), Vec::new());
    };
    let units = on_ground(ctx.w, domain);
    let entrants = entrants(ctx, site, &units);
    let Ok((mut parties, _)) = letter(&entrants) else {
        return (Vec::new(), Vec::new());
    };
    let allied = admit_stances(ctx.w, &entrants, &mut parties);
    let mut pairs = friends(&entrants, &parties);
    for pair in allied {
        if !pairs.contains(&pair) {
            pairs.push(pair);
        }
    }
    pairs.sort_unstable();
    (parties, pairs)
}

/// **Write admission's standing Hostile marks into `parties`** (doc 40 cut FR.1, §4.2) — each
/// party's `stance_hostile`, from [`opening_stances`] — and return its mutually Allied pairs.
pub(crate) fn admit_stances(
    w: &World,
    entrants: &[Entrant],
    parties: &mut [FieldParty],
) -> Vec<(PartyId, PartyId)> {
    let stances = opening_stances(w, entrants, parties);
    for party in parties.iter_mut() {
        party.stance_hostile = stances
            .hostile
            .iter()
            .filter(|(by, _)| *by == party.party)
            .map(|(_, of)| *of)
            .collect();
    }
    stances.allied
}

#[cfg(test)]
mod tests {
    use super::*;

    fn one(unit: u32, leader: Option<u32>) -> Entrant {
        Entrant {
            unit: ObjId(unit),
            key: PartyKey::Unit { unit: ObjId(unit) },
            leader: leader.map(ObjId),
            owner: leader.map(ObjId),
            pilot: None,
            epoch: None,
            claim: None,
            aboard: Vec::new(),
            carrier: None,
            affiliations: BTreeSet::new(),
            director: false,
        }
    }

    /// **Doc 45 cut AP.5** (Q-45-1, Q-45-2): who holds a seated unit's controls. A live
    /// connection does, `DARK` or not; a link-dead session, a session that is gone and a
    /// character with no connection at all do not; an NPC's seat and an empty one are nobody's
    /// absence.
    #[test]
    fn ap5_admission_asks_the_connection_as_well_as_the_seat() {
        let mut w = World::new_minimal();
        let make = |w: &mut World, kind, name: &str| {
            w.create(kind, name, mush_core::GOD, Some(mush_core::LIMBO))
                .expect("a character")
        };
        let player = make(&mut w, mush_core::ObjKind::Player, "Pilot");
        let npc = make(&mut w, mush_core::ObjKind::Npc, "Hand");
        w.set_now(1_000);
        // Nobody in the seat, and a hired NPC in it.
        assert_eq!(at_controls(&w, None, None), AtControls::Mind);
        assert_eq!(at_controls(&w, Some(npc), None), AtControls::Mind);
        // Never connected: gone. A bare connection sets neither mark, so it reads the same.
        assert_eq!(
            at_controls(&w, Some(player), None),
            AtControls::Away(NotThere::Gone)
        );
        // Connected over a live transport: the seat is theirs, `DARK` or not.
        w.set_connected(player, true);
        w.set_live_conns(player, 1);
        assert_eq!(at_controls(&w, Some(player), None), AtControls::Pilot);
        w.set_flag(player, mush_core::Flags::DARK, true)
            .expect("the flag");
        assert_eq!(at_controls(&w, Some(player), None), AtControls::Pilot);
        // A stale loss stamp does not unseat somebody who is here.
        assert_eq!(at_controls(&w, Some(player), Some(900)), AtControls::Pilot);
        // Link-dead: still marked connected, no live transport. The loss's second is carried.
        w.set_live_conns(player, 0);
        assert_eq!(
            at_controls(&w, Some(player), Some(940)),
            AtControls::Away(NotThere::LinkLost { since_wall_s: 940 })
        );
        // The same session once its five minutes are over: no stamp is offered, so gone.
        assert_eq!(
            at_controls(&w, Some(player), None),
            AtControls::Away(NotThere::Gone)
        );
        // The session ended on that lost link inside the five minutes: the stamp still counts.
        w.set_connected(player, false);
        assert_eq!(
            at_controls(&w, Some(player), Some(940)),
            AtControls::Away(NotThere::LinkLost { since_wall_s: 940 })
        );
    }

    #[test]
    fn one_organization_makes_friends_across_owners_and_a_third_party_stays_apart() {
        // Doc 36 cut GC.10 (Q-36-10): three owners; the first two share a faction, the third a
        // different one. Only the first pair are friends.
        let shared = Affiliation::Faction(mush_faction::FactionId(7));
        let other = Affiliation::Faction(mush_faction::FactionId(8));
        let mut entrants = vec![one(10, Some(1)), one(20, Some(2)), one(30, Some(3))];
        entrants[0].affiliations.insert(shared);
        entrants[1].affiliations.insert(shared);
        entrants[2].affiliations.insert(other);
        let (parties, _) = letter(&entrants).expect("three parties");
        assert_eq!(
            friends(&entrants, &parties),
            vec![(PartyId::nth(0).expect("A"), PartyId::nth(1).expect("B"))]
        );
    }

    #[test]
    fn letters_follow_the_keys_and_never_the_promoter() {
        // Whoever marked, the letters are the keys' order.
        let entrants = vec![one(30, Some(3)), one(10, Some(1)), one(20, None)];
        let (parties, units) = letter(&entrants).expect("three parties");
        let letters: Vec<char> = parties.iter().map(|party| party.party.letter()).collect();
        assert_eq!(letters, vec!['A', 'B', 'C']);
        assert_eq!(units[0].unit, ObjId(10));
        assert_eq!(units[0].party, PartyId::nth(0).expect("A"));
        assert_eq!(units[2].party, PartyId::nth(2).expect("C"));
    }

    #[test]
    fn one_owner_makes_friends_and_a_bystander_stays_apart() {
        let entrants = vec![one(10, Some(1)), one(11, Some(1)), one(20, Some(2))];
        let (parties, _) = letter(&entrants).expect("three parties");
        let pairs = friends(&entrants, &parties);
        assert_eq!(
            pairs,
            vec![(PartyId::nth(0).expect("A"), PartyId::nth(1).expect("B"))]
        );
    }

    /// **EXT-P2-12**: `ground_by_domain` indexes all tactical units placed directly on ground
    /// domains in a single pass over `UnitStore::units`, preserving ascending `ObjId` order and
    /// matching `on_ground` per domain while excluding bay/interior/unplaced units.
    #[test]
    fn ext_p2_12_ground_by_domain_matches_on_ground_in_single_pass() {
        struct Seed {
            units: Option<mush_tactics::module::UnitStore>,
            spatial: Option<mush_sim::SpatialState>,
        }
        impl mush_core::GameModule for Seed {
            fn name(&self) -> &'static str {
                "seed"
            }
            fn register(
                &mut self,
                reg: &mut mush_core::Registrar<'_>,
            ) -> Result<(), mush_core::ModError> {
                if let Some(units) = self.units.take() {
                    reg.state(units);
                }
                if let Some(spatial) = self.spatial.take() {
                    reg.state(spatial);
                }
                Ok(())
            }
        }

        let rules = crate::arena::test_support::rules();
        let spec = crate::arena::test_support::tactical_unit_spec(rules.clone());
        let mut units = mush_tactics::module::UnitStore::default();
        let mut spatial = mush_sim::SpatialState::default();

        let (d1, d2, d_empty) = (DomainId(10), DomainId(20), DomainId(30));
        for id in [ObjId(5), ObjId(12), ObjId(25), ObjId(30), ObjId(40)] {
            units.units.insert(
                id,
                mush_tactics::TacticalUnit::from_spec(&spec, id).expect("unit"),
            );
        }
        let direct = |obj: ObjId, domain: DomainId| mush_sim::data::PlacementRecord {
            object: obj,
            parent: mush_sim::SpatialParent::Direct {
                domain,
                pose: mush_sim::data::Pose::at(0, 0, 0, rules.clone()),
            },
            unplaced: None,
            revision: 1,
        };
        spatial.placements.insert(ObjId(25), direct(ObjId(25), d1));
        spatial.placements.insert(ObjId(5), direct(ObjId(5), d1));
        spatial.placements.insert(ObjId(12), direct(ObjId(12), d2));
        // Interior (bay) and unplaced units must NOT appear in `ground_by_domain`.
        spatial.placements.insert(
            ObjId(30),
            mush_sim::data::PlacementRecord {
                object: ObjId(30),
                parent: mush_sim::SpatialParent::Interior {
                    space: ObjId(999),
                    slot: None,
                },
                unplaced: None,
                revision: 1,
            },
        );
        // ObjId(40) has no placement record (unplaced).

        let engine = mush_core::Engine::with_modules(
            World::new_minimal(),
            mush_core::Registry::new(),
            vec![Box::new(Seed {
                units: Some(units),
                spatial: Some(spatial),
            })],
        )
        .expect("engine");

        let indexed = ground_by_domain(&engine.world);
        assert_eq!(indexed.len(), 2);
        assert_eq!(indexed.get(&d1), Some(&vec![ObjId(5), ObjId(25)]));
        assert_eq!(indexed.get(&d2), Some(&vec![ObjId(12)]));
        assert_eq!(indexed.get(&d_empty), None);
        assert_eq!(on_ground(&engine.world, d1), vec![ObjId(5), ObjId(25)]);
        assert_eq!(on_ground(&engine.world, d2), vec![ObjId(12)]);
        assert!(on_ground(&engine.world, d_empty).is_empty());
    }

    /// **P2-TSC-3**: once an operation's command roster has reconciled (`record.command` is
    /// `Some`), `roster_leader` must return strictly the reconciled roster's leader (`None` when
    /// leaderless) with NO fallback to a deposed/revoked slot-0 controller; only pre-reconciliation
    /// (`record.command` is `None`) falls back to slot 0.
    #[test]
    fn p2_tsc_3_roster_leader_does_not_fall_back_to_deposed_slot0_when_reconciled_leaderless() {
        use crate::detachment::activation::ActiveDetachment;
        use crate::detachment::crew::CrewDuty;
        use crate::detachment::sortie::{OperationId, OperationRecord};
        use mush_core::{ClockRef, ClockStamp};
        use mush_tactics::detachment::planning::{
            Plan, PlanHash, PlanId, PlannedController, SlotPlan,
        };
        use mush_tactics::detachment::roster::{
            Connection, Controller as RosterController, DetachmentId, DetachmentRoster,
            LeadershipPolicy, Member, MemberFacts, Slot,
        };

        let organizer = ObjId(10);
        let slot0_pilot = ObjId(11);
        let slot1_pilot = ObjId(12);
        let unit0 = ObjId(100);
        let unit1 = ObjId(101);
        let carrier = ObjId(99);
        let slot1 = Slot::new(1).expect("slot 1");
        let slot2 = Slot::new(2).expect("slot 2");
        let plan = Plan {
            carrier,
            slots: vec![
                SlotPlan {
                    slot: slot1,
                    unit: Some(unit0),
                    controller: PlannedController::Player {
                        character: slot0_pilot,
                    },
                    role: None,
                    mind: None,
                },
                SlotPlan {
                    slot: slot2,
                    unit: Some(unit1),
                    controller: PlannedController::Player {
                        character: slot1_pilot,
                    },
                    role: None,
                    mind: None,
                },
            ],
            npc_commander: None,
            financial_terms: None,
            work_point: None,
        };
        let stamp = ClockStamp {
            clock: ClockRef::WorldIc { generation: 1 },
            at: 1_000,
        };
        let active = ActiveDetachment {
            schema: 1,
            organizer,
            draft: PlanId(1),
            detachment: 1,
            revision: 1,
            source_revision: 1,
            plan_hash: PlanHash::new("0".repeat(64)).expect("hash"),
            plan,
            duty: CrewDuty::Combat,
            npc_terms: BTreeMap::new(),
            activated_at: stamp.clone(),
            closed_at: None,
        };
        let mut record = OperationRecord {
            schema: 1,
            id: OperationId::of(&active),
            roster: active,
            began: stamp,
            ended: None,
            flights: Vec::new(),
            command: None,
            orders: None,
        };

        // Pre-reconciliation (`command: None`): falls back to slot-0's planned controller.
        assert_eq!(roster_leader(&record), Some(slot0_pilot));
        assert!(roster_names(&record, slot0_pilot) && roster_names(&record, slot1_pilot));
        assert!(!roster_names(&record, organizer), "no slot of theirs");

        let mut roster = DetachmentRoster::new(
            DetachmentId(1),
            1,
            vec![
                Member {
                    slot: slot1,
                    unit: unit0,
                    controller: RosterController::Player {
                        character: slot0_pilot,
                    },
                },
                Member {
                    slot: slot2,
                    unit: unit1,
                    controller: RosterController::Player {
                        character: slot1_pilot,
                    },
                },
            ],
            None,
            LeadershipPolicy::default(),
        )
        .expect("roster");

        // Reconciled with slot 0 incapacitated/revoked and slot 1 eligible: successor leads.
        roster
            .reconcile(
                1_000,
                &[
                    MemberFacts {
                        slot: slot1,
                        capable: false,
                        controls_unit: false,
                        unit_disabled: true,
                        connection: Connection::Disconnected,
                        command_authorized: false,
                    },
                    MemberFacts {
                        slot: slot2,
                        capable: true,
                        controls_unit: true,
                        unit_disabled: false,
                        connection: Connection::Connected,
                        command_authorized: true,
                    },
                ],
            )
            .expect("reconcile to successor");
        record.command = Some(Box::new(roster.checkpoint()));
        assert_eq!(roster_leader(&record), Some(slot1_pilot));

        // Reconciled leaderless (slot 0's grant revoked / deposed and no eligible successor):
        // MUST return `None`, NEVER falling back to slot-0!
        roster
            .reconcile(
                2_000,
                &[
                    MemberFacts {
                        slot: slot1,
                        capable: true,
                        controls_unit: true,
                        unit_disabled: false,
                        connection: Connection::Connected,
                        command_authorized: false,
                    },
                    MemberFacts {
                        slot: slot2,
                        capable: false,
                        controls_unit: false,
                        unit_disabled: true,
                        connection: Connection::Disconnected,
                        command_authorized: false,
                    },
                ],
            )
            .expect("reconcile leaderless");
        assert_eq!(roster.leader(), None, "reconciled roster is leaderless");
        record.command = Some(Box::new(roster.checkpoint()));
        assert_eq!(
            roster_leader(&record),
            None,
            "reconciled leaderless operation must never reinstate deposed slot-0 controller"
        );
        assert!(roster_names(&record, slot0_pilot), "deposed, still a slot");

        // A slot the command roster no longer has is nobody's, whatever the plan said.
        let one = DetachmentRoster::new(
            DetachmentId(1),
            2,
            vec![Member {
                slot: slot2,
                unit: unit1,
                controller: RosterController::Player {
                    character: slot1_pilot,
                },
            }],
            None,
            LeadershipPolicy::default(),
        )
        .expect("roster of one");
        record.command = Some(Box::new(one.checkpoint()));
        assert!(roster_names(&record, slot1_pilot) && !roster_names(&record, slot0_pilot));
    }
}
