//! **Structured port network, relay topology, faction standings, territory
//! control, stances, and light-speed envelope feed** (`port.network`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render discoverable relay links and schedules, active communication principal
//! representation, personal private carriage grants, visible factions, public
//! standings, own faction memberships, territory control records, declared
//! stances, and light-speed-safe envelope status without regex-scraping
//! `+relay`, `+faction`, `+territory`, or `+order`.
//!
//! **What a player reads here is never more than `+orders`, `+relay`,
//! `+faction` and `+territory` show them.** Where a command already decides who
//! may see a fact, the feed calls that rule. A withheld field is `null`. Staff are
//! whom the command calls staff: `mush_sim::commands::is_admin` for links and
//! orders, `mush_faction::is_admin` for factions, territory and stances.
//! - Relay links are filtered through `mush_propagation::access::discoverable`,
//!   and so are the actor's own carriage grants. A link's hardware, class policy
//!   and capacity go only to staff and to holders of `relay.inspect` on it, and
//!   the registry revision only to staff: it moves when a hidden link is added.
//! - Private carriage grants include ONLY grants naming the actor's own
//!   personal or active represented principals.
//! - Envelopes are orders and reports. Mail, channel and field traffic is left
//!   out, because a channel line is one envelope for each listener.
//! - A sender's row is `mush_propagation::sender_view`, the projection `+orders`
//!   prints. A recipient never sees an envelope before it arrives. The sender of an
//!   order is named only when `mush_propagation::attribution` names them to the
//!   actor. The recipient of an order the actor sent goes only to staff: `+orders`
//!   prints none, and a name that came and went would follow their movement.
//! - Hidden factions, covert control records, and covert structural edges are
//!   filtered through `FactionState::faction_listed` and
//!   `FactionState::visibility_passes`, stances through
//!   `mush_faction::side_listed`. The backing organization, the strength of a hold,
//!   the exact dates and the visibility labels go only to staff, except that a
//!   member is told that their own membership is covert.
//! - Faction ids and stance keys go only to staff. They are handed out in order, so
//!   a gap would tell of a hidden faction. A player's rows go by name, as the
//!   commands do, and a player asks for one with the `faction` parameter.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.network`.

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, ObjId, QueryHandler, World};
use mush_faction::{
    ControlRecord, Faction, FactionMembership, FactionState, Region, Stance, StanceRow, StanceSide,
    Visibility, public_standing, side_listed, side_name,
};
use mush_org::{OrgId, OrgStore};
use mush_propagation::record::DispatchKind;
use mush_propagation::{
    Envelope, EnvelopeState, PropagationStore, access, attribution, routing, schedule, sender_view,
    service,
};
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use mush_sim::relay::{ClassPolicy, LinkState, RelayPair, RelayRegistry};
use serde::Deserialize;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::client_sync::{check_keyframe_size, decode_closed_params, resolve_actor_venue};
use crate::port::coop::port_name;
use crate::port::market::port_of_venue;
use crate::store::TacsimStore;

/// Pulled panel feed returning live relay network topology/schedules, factions,
/// standings, territory control, stances, and light-speed-safe envelopes.
pub const PORT_NETWORK_FEED: &str = "port.network";

/// Schema version for `port.network`.
pub const PORT_NETWORK_SCHEMA_VERSION: u32 = 1;

/// Maximum outbound keyframe byte size for `port.network`.
const MAX_NETWORK_KEYFRAME_BYTES: usize = 128 * 1024;
/// Maximum factions returned in one frame.
const MAX_FACTIONS: usize = 64;
/// Maximum territory regions returned in one frame.
const MAX_REGIONS: usize = 64;
/// Maximum stance rows returned in one frame.
const MAX_STANCES: usize = 128;
/// Maximum envelopes returned in one frame.
const MAX_ENVELOPES: usize = 32;

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortNetworkParams {
    #[serde(default)]
    include_terminal_envelopes: Option<bool>,
    /// One faction by name or alias, as `+faction <name>` takes it.
    #[serde(default)]
    faction: Option<String>,
    /// One faction by number, for staff.
    #[serde(default)]
    faction_id: Option<u64>,
    #[serde(default)]
    region_id: Option<u64>,
}

/// Register the `port.network` pulled panel feed and query handler.
///
/// # Errors
///
/// [`ModError`] if the feed or query handler name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    drop(reg.panel_feed(PORT_NETWORK_FEED)?);
    reg.query_handler(PORT_NETWORK_FEED, Arc::new(PortNetworkQuery))?;
    Ok(())
}

struct PortNetworkQuery;

impl QueryHandler for PortNetworkQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid port network query.";
        let parsed: PortNetworkParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
        // Refused whatever the number, so that it cannot be used to try ids.
        if parsed.faction_id.is_some() && !mush_faction::is_admin(w, actor) {
            return Err(RichText::plain(BAD_QUERY));
        }
        let data = build_port_network_frame(w, actor, &parsed);
        check_keyframe_size(
            &data,
            MAX_NETWORK_KEYFRAME_BYTES,
            "Port network payload too large.",
        )?;
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_NETWORK_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
    }
}

fn link_state_label(state: LinkState) -> &'static str {
    match state {
        LinkState::Live => "live",
        LinkState::Degraded => "degraded",
        LinkState::Dead => "dead",
    }
}

fn class_policy_label(policy: ClassPolicy) -> &'static str {
    match policy {
        ClassPolicy::Exchange => "exchange",
        ClassPolicy::Private => "private",
    }
}

fn access_right_label(right: access::Right) -> &'static str {
    match right {
        access::Right::Discover => "discover",
        access::Right::Use => "use",
    }
}

fn stance_label(stance: Stance) -> &'static str {
    match stance {
        Stance::Allied => "allied",
        Stance::Neutral => "neutral",
        Stance::Hostile => "hostile",
    }
}

fn side_kind_label(side: StanceSide) -> &'static str {
    match side {
        StanceSide::Faction(_) => "faction",
        StanceSide::Org(_) => "organization",
    }
}

fn org_name(w: &World, id: OrgId) -> String {
    w.module_state::<OrgStore>()
        .and_then(|s| s.state().org(id))
        .map_or_else(|| format!("org:{}", id.0), |o| o.name.to_string())
}

/// The two ends of a link with their condition, for an inspector only: `+relay`
/// tells everyone else the state of the link and nothing about either end. That
/// covers a hidden operator too: both ends have one operator, and the right to
/// inspect is a grant or a role in that same organization.
fn build_endpoints_json(w: &World, registry: &RelayRegistry, pair: &RelayPair) -> Vec<Value> {
    pair.halves
        .iter()
        .map(|half| {
            let node = registry.nodes.get(&half.node);
            json!({
                "half_id": half.id.as_str(),
                "node_id": half.node.as_str(),
                "node_label": node.map(|n| n.label.as_str()),
                "place_id": node.map(|n| n.place.to_string()),
                "operator_org_id": node.map(|n| n.operator.0),
                "operator_name": node.map(|n| org_name(w, n.operator)),
                "enabled": half.enabled,
                "powered": half.powered,
                "staffed": half.staffed,
                "damaged": half.damaged,
                "destroyed": half.destroyed,
            })
        })
        .collect()
}

fn service_state(w: &World) -> Option<&service::State> {
    w.module_state::<PropagationStore>()?
        .relay_transport()
        .service
        .as_ref()
}

fn build_relay_pair_json(
    w: &World,
    actor: ObjId,
    is_staff: bool,
    registry: &RelayRegistry,
    rep: Option<mush_core::RelayRepresentation>,
    pair_id: &CanonicalId,
    pair: &RelayPair,
) -> Value {
    let now_ic = w.world_ic_now().at;
    let service_state = service_state(w);
    let (sched_rev, sched) =
        schedule::current(service_state, pair_id, pair.capacity_units_per_ic_second);
    let inspects = is_staff || access::may_inspect(w, actor, pair_id);

    json!({
        "id": pair_id.as_str(),
        "state": link_state_label(pair.state()),
        "class_policy": inspects.then(|| class_policy_label(pair.class_policy)),
        "is_public": inspects.then(|| access::public(w, pair_id)),
        "can_use": access::can_use(w, pair_id, actor, rep),
        "capacity_units_per_ic_second": inspects.then_some(pair.capacity_units_per_ic_second),
        "endpoints": inspects.then(|| build_endpoints_json(w, registry, pair)),
        "schedule": {
            "revision": sched_rev,
            "standard_delay_s": sched.standard_delay_s,
            "deferred_min_s": sched.deferred_min_s,
            "window_open": sched.window_open(now_ic),
            "window_period_s": sched.window_period_s,
            "window_start_s": sched.window_start_s,
            "window_duration_s": sched.window_duration_s,
            "max_bytes": sched.max_bytes,
            "rate": sched.rate,
            "burst": sched.burst,
        },
    })
}

fn build_relays_section(w: &World, actor: ObjId, is_staff: bool) -> Value {
    let rep = access::selected(w, actor).ok().flatten();

    let mut pairs_json = Vec::new();
    let registry = routing::registry(w);
    if let Some(registry) = registry {
        for (pair_id, pair) in &registry.pairs {
            // Existence-hiding: private relay links that `actor` cannot discover
            // are strictly omitted.
            if !access::discoverable(w, actor, pair_id) {
                continue;
            }
            pairs_json.push(build_relay_pair_json(
                w, actor, is_staff, registry, rep, pair_id, pair,
            ));
        }
    }

    // Actor's own private carriage grants (never disclose other principals' grants).
    let actor_principals = access::principals(w, actor, rep)
        .unwrap_or_else(|| vec![service::Principal::Object(actor)]);
    let mut grants_json = Vec::new();
    if let Some(st) = service_state(w) {
        for g in &st.access.grants {
            if !actor_principals.contains(&g.principal) {
                continue;
            }
            // A right to use a link is not a right to know of it (B-522). The
            // registry check comes first because a leftover discover grant for a
            // removed link would still pass `discoverable`.
            if registry.is_none_or(|r| !r.pairs.contains_key(&g.pair))
                || !access::discoverable(w, actor, &g.pair)
            {
                continue;
            }
            let rights: Vec<&str> = g.rights.iter().copied().map(access_right_label).collect();
            let principal_label = match g.principal {
                service::Principal::Object(id) => format!("obj:{}", id.0),
                service::Principal::Organization(id) => format!("org:{id}"),
            };
            grants_json.push(json!({
                "pair": g.pair.as_str(),
                "principal": principal_label,
                "rights": rights,
            }));
        }
    }

    let rep_json = rep.map(|r| {
        json!({
            "organization_id": r.organization,
            "organization_name": org_name(w, OrgId(r.organization)),
            "scope_id": r.scope,
        })
    });

    json!({
        "registry_revision": registry.filter(|_| is_staff).map(|r| r.revision),
        "representation": rep_json,
        "pairs": pairs_json,
        "private_grants": grants_json,
    })
}

/// One party of an envelope as `actor` may know them: both halves or neither.
fn party_as_seen(w: &World, actor: ObjId, party: ObjId) -> (Option<String>, Option<String>) {
    match attribution(w, actor, party) {
        Some(name) => (Some(party.to_string()), Some(name)),
        None => (None, None),
    }
}

/// Project one envelope for `actor` while strictly honoring light-speed causality.
///
/// - Recipients never see `Queued` or `Transmitted` envelopes before delivery.
/// - Senders get [`sender_view`], which `+orders` prints as well.
fn project_envelope_for_actor(
    w: &World,
    store: &PropagationStore,
    actor: ObjId,
    is_staff: bool,
    env: &Envelope,
    include_terminal: bool,
) -> Option<Value> {
    // Mail, channel and field traffic belongs to other surfaces, and `+orders`
    // skips it by this same test: a channel line is one envelope for each
    // listener, so its rows would name who can hear the channel.
    if env.dispatch_ref().is_some() {
        return None;
    }
    let kind = match env.kind() {
        DispatchKind::Order => "order",
        DispatchKind::Report => "report",
        // An acknowledgement shows as the state of the order it answers.
        DispatchKind::Acknowledgement
        | DispatchKind::Mail
        | DispatchKind::Channel
        | DispatchKind::Detachment
        | DispatchKind::DetachmentReply => return None,
    };

    let (direction, visible_state, advanced_at, is_terminal) = if env.issuer() == actor {
        let view = sender_view(store, env, &w.world_ic_now());
        let label = match view.state {
            EnvelopeState::Queued => "queued",
            EnvelopeState::Acknowledged => "acknowledged",
            EnvelopeState::Expired => "expired",
            EnvelopeState::Transmitted | EnvelopeState::Delivered | EnvelopeState::Superseded => {
                "transmitted"
            }
        };
        ("outgoing", label, view.since_ic, view.state.is_terminal())
    } else if env.recipient() == actor {
        match env.state() {
            EnvelopeState::Delivered => ("incoming", "delivered", Some(env.advanced().at), false),
            // The stored time is when the acknowledgement reached the sender,
            // which is as far away as the order was. `+orders` prints no time.
            EnvelopeState::Acknowledged => ("incoming", "acknowledged", None, true),
            // Causality gate: recipient cannot learn of in-flight, queued, or
            // expired/superseded envelopes before delivery.
            EnvelopeState::Queued
            | EnvelopeState::Transmitted
            | EnvelopeState::Expired
            | EnvelopeState::Superseded => return None,
        }
    } else {
        return None;
    };

    if is_terminal && !include_terminal {
        return None;
    }

    let (issuer_id, issuer_name) = party_as_seen(w, actor, env.issuer());
    // The gate asks where the two stand now, so for a sender the answer would change
    // whenever the recipient walks in or out.
    let (recipient_id, recipient_name) = if is_staff || env.recipient() == actor {
        party_as_seen(w, actor, env.recipient())
    } else {
        (None, None)
    };
    Some(json!({
        "id": env.id(),
        "kind": kind,
        "direction": direction,
        "state": visible_state,
        "issuer_id": issuer_id,
        "issuer_name": issuer_name,
        "recipient_id": recipient_id,
        "recipient_name": recipient_name,
        "revision": env.revision(),
        "issued_at": env.issued().at,
        "advanced_at": advanced_at,
        "is_terminal": is_terminal,
    }))
}

/// The newest [`MAX_ENVELOPES`] rows, and how many older ones were left out.
fn build_envelopes_json(
    w: &World,
    actor: ObjId,
    is_staff: bool,
    include_terminal: bool,
) -> (Vec<Value>, usize) {
    let Some(prop) = w.module_state::<PropagationStore>() else {
        return (Vec::new(), 0);
    };
    let mut rows: Vec<(u64, Value)> = prop
        .envelopes()
        .filter_map(|env| {
            project_envelope_for_actor(w, prop, actor, is_staff, env, include_terminal)
                .map(|v| (env.id(), v))
        })
        .collect();
    rows.sort_by_key(|(id, _)| std::cmp::Reverse(*id));
    let omitted = rows.len().saturating_sub(MAX_ENVELOPES);
    rows.truncate(MAX_ENVELOPES);
    (rows.into_iter().map(|(_, v)| v).collect(), omitted)
}

fn build_faction_json(
    w: &World,
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    f: &Faction,
) -> Value {
    let standing = public_standing(w, f.id, actor).map(|sv| {
        json!({
            "score": sv.score,
            "band": sv.band,
        })
    });
    let edges: Vec<Value> = f
        .edges
        .iter()
        .filter(|e| {
            state.visibility_passes(actor, is_staff, f.id, e.visibility)
                && state
                    .factions
                    .get(&e.to)
                    .is_some_and(|target| state.faction_listed(actor, is_staff, target))
        })
        .map(|e| {
            let target_name = state
                .factions
                .get(&e.to)
                .map(|t| t.name.as_str())
                .unwrap_or("unknown");
            json!({
                "kind": e.kind.label(),
                "to_faction_id": is_staff.then_some(e.to.0),
                "to_faction_name": target_name,
                "visibility": is_staff.then(|| e.visibility.label()),
            })
        })
        .collect();

    json!({
        "id": is_staff.then_some(f.id.0),
        "name": f.name.as_str(),
        "aliases": f.aliases.iter().map(SmolStr::as_str).collect::<Vec<_>>(),
        "charter": f.charter.as_str(),
        // `+faction` never says that a faction has a backer (B-524).
        "org_id": f.org.filter(|_| is_staff).map(|o| o.0),
        "is_member": state.is_member(actor, f.id),
        "standing": standing,
        "edges": edges,
    })
}

fn build_membership_json(
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    m: &FactionMembership,
) -> Value {
    let faction_name = state
        .factions
        .get(&m.faction)
        .map_or("unknown", |f| f.name.as_str());
    json!({
        "faction_id": is_staff.then_some(m.faction.0),
        "faction_name": faction_name,
        "title": m.title.as_str(),
        "level": m.level,
        // `+faction` tells a member that they are covert and nothing of the other
        // labels, and it never prints when they joined.
        "visibility": (is_staff || m.visibility == Visibility::Covert)
            .then(|| m.visibility.label()),
        "since": is_staff.then_some(m.since),
        "is_officer": state.is_officer(actor, m.faction),
        "can_read_intel": state.can_read_intel(actor, m.faction),
    })
}

fn build_control_json(
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    rec: &ControlRecord,
) -> Option<Value> {
    let holder = state.factions.get(&rec.faction)?;
    if !state.faction_listed(actor, is_staff, holder) {
        return None;
    }
    if !state.visibility_passes(actor, is_staff, rec.faction, rec.visibility) {
        return None;
    }
    let contested_by: Vec<Value> = rec
        .contested_by
        .iter()
        .filter_map(|fid| {
            let cf = state.factions.get(fid)?;
            state.faction_listed(actor, is_staff, cf).then(|| {
                json!({
                    "faction_id": is_staff.then_some(cf.id.0),
                    "faction_name": cf.name.as_str(),
                })
            })
        })
        .collect();
    Some(json!({
        "faction_id": is_staff.then_some(holder.id.0),
        "faction_name": holder.name.as_str(),
        "kind": rec.kind.label(),
        // `+territory` prints the holder, the kind, the date and the contests.
        "strength": is_staff.then_some(rec.strength),
        "visibility": is_staff.then(|| rec.visibility.label()),
        "since_ic": is_staff.then_some(rec.since_ic),
        "since_date": rec.since_date(),
        "contested_by": contested_by,
    }))
}

fn build_region_json(state: &FactionState, actor: ObjId, is_staff: bool, region: &Region) -> Value {
    let control: Vec<Value> = state
        .control
        .get(&region.id)
        .into_iter()
        .flatten()
        .filter_map(|rec| build_control_json(state, actor, is_staff, rec))
        .collect();
    json!({
        "id": region.id.0,
        "name": region.name.as_str(),
        "atlas": region.atlas.as_deref(),
        "control": control,
    })
}

fn build_stance_json(
    w: &World,
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    row: &StanceRow,
) -> Option<Value> {
    if !side_listed(w, actor, is_staff, row.from) || !side_listed(w, actor, is_staff, row.to) {
        return None;
    }
    Some(json!({
        "from": is_staff.then(|| row.from.key_word()),
        "from_kind": side_kind_label(row.from),
        "from_name": side_name(w, row.from),
        "to": is_staff.then(|| row.to.key_word()),
        "to_kind": side_kind_label(row.to),
        "to_name": side_name(w, row.to),
        "stance": stance_label(row.stance),
        "mutual_allied": state.mutually_allied(row.from, row.to),
        // `+faction` lists a stance without its date.
        "at": is_staff.then_some(row.at),
    }))
}

/// Build the structured `port.network` keyframe JSON for `actor`.
#[must_use]
fn build_port_network_frame(w: &World, actor: ObjId, params: &PortNetworkParams) -> Value {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return json!({
            "schema": { "id": PORT_NETWORK_FEED, "version": PORT_NETWORK_SCHEMA_VERSION },
            "enabled": false,
        });
    };
    if !store.enabled() {
        return json!({
            "schema": { "id": PORT_NETWORK_FEED, "version": PORT_NETWORK_SCHEMA_VERSION },
            "enabled": false,
        });
    }

    let now_ic = w.world_ic_now().at;
    let now_utc = w.now();
    // Each section asks the staff test of the command it mirrors.
    let sim_staff = mush_sim::commands::is_admin(w, actor);
    let is_staff = mush_faction::is_admin(w, actor);
    let (venue, aboard_docked_port) = resolve_actor_venue(w, actor);
    let venue_port_label = venue
        .as_ref()
        .and_then(|v| port_of_venue(w, v))
        .map(|(def, _)| port_name(def));

    let relays_json = build_relays_section(w, actor, sim_staff);
    let include_terminal = params.include_terminal_envelopes.unwrap_or(false);
    let (envelopes_json, envelopes_omitted) =
        build_envelopes_json(w, actor, sim_staff, include_terminal);

    let (factions_json, my_memberships_json, regions_json, stances_json) =
        if let Some(fstate) = w.module_state::<FactionState>() {
            let named = params.faction.as_deref();
            let wanted_id = named.map(|name| fstate.faction_by_name(name).map(|f| f.id));
            let factions: Vec<Value> = fstate
                .factions
                .values()
                .filter(|f| params.faction_id.is_none_or(|wanted| f.id.0 == wanted))
                .filter(|f| wanted_id.is_none_or(|wanted| wanted == Some(f.id)))
                .filter(|f| fstate.faction_listed(actor, is_staff, f))
                .take(MAX_FACTIONS)
                .map(|f| build_faction_json(w, fstate, actor, is_staff, f))
                .collect();

            let memberships: Vec<Value> = fstate
                .memberships_of(actor)
                .map(|m| build_membership_json(fstate, actor, is_staff, m))
                .collect();

            let regions: Vec<Value> = fstate
                .regions
                .values()
                .filter(|r| params.region_id.is_none_or(|wanted| r.id.0 == wanted))
                .take(MAX_REGIONS)
                .map(|r| build_region_json(fstate, actor, is_staff, r))
                .collect();

            let stances: Vec<Value> = fstate
                .stances
                .values()
                .filter_map(|row| build_stance_json(w, fstate, actor, is_staff, row))
                .take(MAX_STANCES)
                .collect();

            (factions, memberships, regions, stances)
        } else {
            (Vec::new(), Vec::new(), Vec::new(), Vec::new())
        };

    json!({
        "schema": { "id": PORT_NETWORK_FEED, "version": PORT_NETWORK_SCHEMA_VERSION },
        "enabled": true,
        "venue": venue.as_ref().map(mush_market::MarketId::as_str),
        "port_name": venue_port_label,
        "aboard_docked_port": aboard_docked_port,
        "now_ic": now_ic,
        "now_utc": now_utc,
        "relays": relays_json,
        "envelopes": envelopes_json,
        "envelopes_omitted": envelopes_omitted,
        "factions": factions_json,
        "my_memberships": my_memberships_json,
        "regions": regions_json,
        "stances": stances_json,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::{Flags, ObjKind, Powers};
    use mush_faction::{ControlKind, EdgeKind, FactionEdge, FactionId, FactionModule, RegionId};
    use mush_propagation::PropagationModule;
    use mush_sim::relay::{RelayHalf, RelayNode};
    use std::collections::BTreeMap;

    type TestResult = Result<(), Box<dyn std::error::Error>>;

    fn enabled_world() -> mush_testkit::TestWorld {
        let cfg = crate::config::TacsimConfig {
            enabled: true,
            ..Default::default()
        };
        mush_testkit::TestWorld::with_modules(vec![
            Box::new(mush_org::OrgModule::new()),
            Box::new(FactionModule::new()),
            Box::new(mush_sim::SimulationModule::new()),
            Box::new(PropagationModule::new()),
            Box::new(crate::TacsimRuleset::with_config(cfg)),
        ])
    }

    #[test]
    fn disabled_world_returns_enabled_false_schema_v1() -> TestResult {
        let mut tw = mush_testkit::TestWorld::new();
        let alice = tw.spawn_player("Alice");
        let w = &tw.engine().world;
        let handler = PortNetworkQuery;
        let Ok(OutputEvent::Panel { feed, kind, data }) = handler.query(w, alice, &json!({}))
        else {
            return crate::test_checks::failed("expected Panel output event");
        };
        check_eq!(feed.as_str(), PORT_NETWORK_FEED);
        check_eq!(kind, PanelFrameKind::Keyframe);
        check_eq!(data["schema"]["id"], json!(PORT_NETWORK_FEED));
        check_eq!(
            data["schema"]["version"],
            json!(PORT_NETWORK_SCHEMA_VERSION)
        );
        check_eq!(data["enabled"], json!(false));
        Ok(())
    }

    #[test]
    fn rejects_unknown_params_and_non_player_actors() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let thing = tw
            .world_mut()
            .create(ObjKind::Thing, "Dish", ObjId(1), None)?;
        let going_player = tw.spawn_player("GoingPlayer");
        if let Some(obj) = tw.world_mut().get_mut(going_player) {
            obj.flags.insert(Flags::GOING);
        }
        let w = &tw.engine().world;
        let handler = PortNetworkQuery;

        check!(
            handler
                .query(w, alice, &json!({ "bogus_flag": true }))
                .is_err()
        );
        check!(handler.query(w, thing, &json!({})).is_err());
        check!(handler.query(w, going_player, &json!({})).is_err());
        check!(handler.query(w, alice, &Value::Null).is_ok());
        check!(
            handler
                .query(
                    w,
                    alice,
                    &json!({
                        "include_terminal_envelopes": true,
                        "faction": "Freeport Guild",
                        "region_id": 1
                    })
                )
                .is_ok()
        );
        // Faction numbers are for staff: a player could try them one by one.
        let by_number = json!({ "faction_id": 1 });
        check!(handler.query(w, alice, &by_number).is_err());
        check!(handler.query(w, ObjId(1), &by_number).is_ok());
        Ok(())
    }

    #[test]
    fn hides_hidden_factions_covert_control_and_covert_edges_from_outsiders() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");

        if let Some(fstate) = tw.world_mut().module_state_mut::<FactionState>() {
            let mut pub_fac = Faction::new(FactionId(1), "Freeport Guild");
            pub_fac.edges.push(FactionEdge {
                kind: EdgeKind::FrontFor,
                to: FactionId(2),
                visibility: Visibility::Covert,
                note: String::new(),
            });
            let mut hidden_fac = Faction::new(FactionId(2), "Shadow Cabal");
            hidden_fac.hidden = true;
            fstate.factions.insert(FactionId(1), pub_fac);
            fstate.factions.insert(FactionId(2), hidden_fac);

            // Alice is a member of the hidden faction; Bob is not.
            fstate.members.insert(
                (alice, FactionId(2)),
                FactionMembership {
                    character: alice,
                    faction: FactionId(2),
                    title: SmolStr::new("Agent"),
                    level: 2,
                    visibility: Visibility::Covert,
                    since: 100,
                },
            );

            let region = Region {
                id: RegionId(10),
                name: SmolStr::new("Ceres Docks"),
                note: String::new(),
                zones: Vec::new(),
                atlas: Some("ceres".to_owned()),
            };
            fstate.regions.insert(RegionId(10), region);
            fstate.control.insert(
                RegionId(10),
                vec![
                    ControlRecord {
                        region: RegionId(10),
                        faction: FactionId(1),
                        kind: ControlKind::DeFacto,
                        strength: 4,
                        contested_by: Vec::new(),
                        visibility: Visibility::Public,
                        since_ic: 1_000,
                    },
                    ControlRecord {
                        region: RegionId(10),
                        faction: FactionId(2),
                        kind: ControlKind::Covert,
                        strength: 3,
                        contested_by: Vec::new(),
                        visibility: Visibility::Covert,
                        since_ic: 1_200,
                    },
                ],
            );

            // Public stance between two public factions vs stance involving hidden faction.
            fstate.stances.insert(
                (
                    StanceSide::Faction(FactionId(1)),
                    StanceSide::Faction(FactionId(2)),
                ),
                StanceRow {
                    from: StanceSide::Faction(FactionId(1)),
                    to: StanceSide::Faction(FactionId(2)),
                    stance: Stance::Hostile,
                    declared_by: alice,
                    at: 500,
                },
            );
        }

        let w = &tw.engine().world;
        let bob_frame = build_port_network_frame(w, bob, &PortNetworkParams::default());
        check_eq!(bob_frame["factions"].as_array().map(Vec::len), Some(1));
        check_eq!(bob_frame["factions"][0]["name"], json!("Freeport Guild"));
        check_eq!(
            bob_frame["factions"][0]["edges"].as_array().map(Vec::len),
            Some(0)
        );
        check_eq!(
            bob_frame["regions"][0]["control"].as_array().map(Vec::len),
            Some(1)
        );
        check_eq!(bob_frame["stances"].as_array().map(Vec::len), Some(0));

        // Alice is a member of Shadow Cabal, so she sees both factions and the
        // stance referencing it, plus her own membership, while Covert control
        // stays staff-only.
        let alice_frame = build_port_network_frame(w, alice, &PortNetworkParams::default());
        check_eq!(alice_frame["factions"].as_array().map(Vec::len), Some(2));
        check_eq!(
            alice_frame["my_memberships"].as_array().map(Vec::len),
            Some(1)
        );
        check_eq!(alice_frame["stances"].as_array().map(Vec::len), Some(1));
        check_eq!(
            alice_frame["regions"][0]["control"]
                .as_array()
                .map(Vec::len),
            Some(1)
        );
        Ok(())
    }

    #[test]
    fn hides_undiscoverable_private_relay_pairs() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let n1_obj = tw.world_mut().create(ObjKind::Thing, "N1", alice, None)?;
        let n2_obj = tw.world_mut().create(ObjKind::Thing, "N2", alice, None)?;
        let h1_obj = tw.world_mut().create(ObjKind::Thing, "H1", alice, None)?;
        let h2_obj = tw.world_mut().create(ObjKind::Thing, "H2", alice, None)?;
        let h3_obj = tw.world_mut().create(ObjKind::Thing, "H3", alice, None)?;
        let h4_obj = tw.world_mut().create(ObjKind::Thing, "H4", alice, None)?;

        let n1 = CanonicalId::new("ceres_node")?;
        let n2 = CanonicalId::new("phobos_node")?;
        let mut nodes = BTreeMap::new();
        nodes.insert(
            n1.clone(),
            RelayNode {
                object: n1_obj,
                place: ObjId(1),
                label: "Ceres Dish".to_owned(),
                operator: OrgId(1),
                coverage: vec![ObjId(1)],
            },
        );
        nodes.insert(
            n2.clone(),
            RelayNode {
                object: n2_obj,
                place: ObjId(1),
                label: "Phobos Dish".to_owned(),
                operator: OrgId(1),
                coverage: vec![ObjId(1)],
            },
        );
        let mut pairs = BTreeMap::new();
        pairs.insert(
            CanonicalId::new("public_trunk")?,
            RelayPair {
                halves: [
                    RelayHalf {
                        id: CanonicalId::new("pub_a")?,
                        object: h1_obj,
                        node: n1.clone(),
                        enabled: true,
                        powered: true,
                        staffed: true,
                        destroyed: false,
                        damaged: false,
                    },
                    RelayHalf {
                        id: CanonicalId::new("pub_b")?,
                        object: h2_obj,
                        node: n2.clone(),
                        enabled: true,
                        powered: true,
                        staffed: true,
                        destroyed: false,
                        damaged: false,
                    },
                ],
                capacity_units_per_ic_second: 16,
                class_policy: ClassPolicy::Exchange,
            },
        );
        pairs.insert(
            CanonicalId::new("secret_private")?,
            RelayPair {
                halves: [
                    RelayHalf {
                        id: CanonicalId::new("priv_a")?,
                        object: h3_obj,
                        node: n1,
                        enabled: true,
                        powered: true,
                        staffed: true,
                        destroyed: false,
                        damaged: false,
                    },
                    RelayHalf {
                        id: CanonicalId::new("priv_b")?,
                        object: h4_obj,
                        node: n2,
                        enabled: true,
                        powered: true,
                        staffed: true,
                        destroyed: false,
                        damaged: false,
                    },
                ],
                capacity_units_per_ic_second: 8,
                class_policy: ClassPolicy::Private,
            },
        );
        let reg = RelayRegistry {
            version: 1,
            revision: 7,
            source_pack: CanonicalId::new("corridor")?,
            source_entry: CanonicalId::new("relays")?,
            operator: OrgId(1),
            nodes,
            pairs,
            losses: BTreeMap::new(),
            structural_version: 1,
        };

        let w = &tw.engine().world;
        let pub_id = CanonicalId::new("public_trunk")?;
        let priv_id = CanonicalId::new("secret_private")?;
        // Neither pair is discoverable when no registry or grant authorizes the actor.
        check!(!access::discoverable(w, alice, &priv_id));
        if let Some(pub_pair) = reg.pairs.get(&pub_id) {
            let staff = build_relay_pair_json(w, alice, true, &reg, None, &pub_id, pub_pair);
            check_eq!(staff["id"], json!("public_trunk"));
            check_eq!(staff["state"], json!("live"));
            check_eq!(staff["class_policy"], json!("exchange"));
            check_eq!(staff["endpoints"].as_array().map(Vec::len), Some(2));
            // A player reads the state, as `+relay` prints it, and no hardware.
            let player = build_relay_pair_json(w, alice, false, &reg, None, &pub_id, pub_pair);
            check_eq!(player["state"], json!("live"));
            for withheld in [
                "class_policy",
                "is_public",
                "capacity_units_per_ic_second",
                "endpoints",
            ] {
                check!(player[withheld].is_null(), "{withheld}: {player}");
            }
        }
        Ok(())
    }

    #[test]
    fn enforces_light_speed_causality_on_envelope_projections() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let stamp = tw.engine().world.world_ic_now();

        let in_flight =
            Envelope::issue(1, alice, bob, "Hold position".to_owned(), 1, stamp.clone())?
                .in_state(EnvelopeState::Transmitted, stamp.clone());
        let delivered = Envelope::issue(
            2,
            alice,
            bob,
            "Proceed to Ceres".to_owned(),
            1,
            stamp.clone(),
        )?
        .in_state(EnvelopeState::Delivered, stamp);
        if let Some(prop) = tw.world_mut().module_state_mut::<PropagationStore>() {
            prop.put_envelope(in_flight)?;
            prop.put_envelope(delivered)?;
        }

        let w = &tw.engine().world;
        // Bob (recipient) sees ONLY the delivered envelope (#2), NEVER in-flight (#1).
        let bob_frame = build_port_network_frame(w, bob, &PortNetworkParams::default());
        let bob_envs = bob_frame["envelopes"]
            .as_array()
            .ok_or("missing bob envelopes")?;
        check_eq!(bob_envs.len(), 1);
        check_eq!(bob_envs[0]["id"], json!(2));
        check_eq!(bob_envs[0]["direction"], json!("incoming"));
        check_eq!(bob_envs[0]["state"], json!("delivered"));

        // Alice (issuer) sees both #1 and #2 as "transmitted" (NEVER "delivered" before ACK).
        let alice_frame = build_port_network_frame(w, alice, &PortNetworkParams::default());
        let alice_envs = alice_frame["envelopes"]
            .as_array()
            .ok_or("missing alice envelopes")?;
        check_eq!(alice_envs.len(), 2);
        check_eq!(alice_envs[0]["state"], json!("transmitted"));
        check_eq!(alice_envs[1]["state"], json!("transmitted"));
        Ok(())
    }

    /// `who`'s envelope rows, finished ones included when `all`.
    fn rows(tw: &mut mush_testkit::TestWorld, who: ObjId, all: bool) -> Vec<Value> {
        let params = PortNetworkParams {
            include_terminal_envelopes: Some(all),
            ..Default::default()
        };
        let frame = build_port_network_frame(&tw.engine().world, who, &params);
        frame["envelopes"].as_array().cloned().unwrap_or_default()
    }

    fn put(tw: &mut mush_testkit::TestWorld, envelope: Envelope) -> TestResult {
        tw.world_mut()
            .module_state_mut::<PropagationStore>()
            .ok_or("propagation is composed")?
            .put_envelope(envelope)?;
        Ok(())
    }

    /// B-482: whatever becomes of an order at the far end, the sender's whole row
    /// stays as it was, and it stays in the default list. That covers where the
    /// recipient stands: a row that named them only while they share a room would
    /// tell of a hidden visitor.
    #[test]
    fn a_senders_row_does_not_change_until_an_acknowledgement_or_the_time_limit() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let sent = tw.engine().world.world_ic_now();
        let mut later = sent.clone();
        later.at += 500;
        let deck = tw
            .world_mut()
            .create(ObjKind::Room, "Deck", ObjId(1), None)?;
        let hold = tw
            .world_mut()
            .create(ObjKind::Room, "Hold", ObjId(1), None)?;
        for who in [alice, bob] {
            tw.run(ObjId(1), &format!("@teleport {who}={deck}"));
        }
        let order = Envelope::issue(1, alice, bob, "Hold".to_owned(), 1, sent.clone())?;

        // An order that has not left yet reads the same when it ends early.
        put(&mut tw, order.clone())?;
        let waiting = rows(&mut tw, alice, false);
        check_eq!(waiting[0]["state"], json!("queued"));
        put(
            &mut tw,
            order.in_state(EnvelopeState::Expired, later.clone()),
        )?;
        check_eq!(rows(&mut tw, alice, false), waiting);
        check_eq!(rows(&mut tw, alice, true), waiting);

        let flying = order.relayed(ObjId(1), sent.clone())?;
        put(&mut tw, flying.clone())?;
        let before = rows(&mut tw, alice, false);
        check_eq!(before.len(), 1);
        check_eq!(before[0]["state"], json!("transmitted"));
        check!(before[0]["advanced_at"].is_null(), "{before:?}");

        check!(before[0]["recipient_name"].is_null(), "{before:?}");
        check!(before[0]["recipient_id"].is_null(), "{before:?}");
        for room in [hold, deck] {
            tw.run(ObjId(1), &format!("@teleport {bob}={room}"));
            check_eq!(
                rows(&mut tw, alice, false),
                before,
                "a move to {room} shows"
            );
        }

        for (what, fate) in [
            ("a relay hop", flying.relayed(ObjId(1), later.clone())?),
            (
                "the arrival",
                flying.in_state(EnvelopeState::Delivered, later.clone()),
            ),
            (
                "a supersession",
                flying.in_state(EnvelopeState::Superseded, later.clone()),
            ),
            (
                "an early expiry",
                flying.in_state(EnvelopeState::Expired, later.clone()),
            ),
        ] {
            put(&mut tw, fate)?;
            check_eq!(rows(&mut tw, alice, false), before, "{what} shows");
            check_eq!(rows(&mut tw, alice, true), before, "{what} shows");
        }

        // Past the time limit the row is finished, dated by the limit itself and
        // not by the moment the order really ended.
        let ttl = mush_propagation::ENVELOPE_TTL_SECS;
        let old = mush_core::ClockStamp {
            at: sent.at - ttl,
            ..sent.clone()
        };
        put(
            &mut tw,
            Envelope::issue(1, alice, bob, "Hold".to_owned(), 1, old)?
                .in_state(EnvelopeState::Superseded, sent.clone()),
        )?;
        check!(rows(&mut tw, alice, false).is_empty());
        let finished = rows(&mut tw, alice, true);
        check_eq!(finished[0]["state"], json!("expired"));
        check_eq!(finished[0]["advanced_at"], json!(sent.at));
        check_eq!(finished[0]["is_terminal"], json!(true));
        Ok(())
    }

    /// B-482: a newer order does not take back an acknowledgement the sender has
    /// already received. The recipient is not told when it arrived there.
    #[test]
    fn an_acknowledged_order_stays_acknowledged_when_a_newer_one_replaces_it() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let sent = tw.engine().world.world_ic_now();
        let at = |plus: i64| mush_core::ClockStamp {
            at: sent.at + plus,
            ..sent.clone()
        };
        let order = Envelope::issue(1, alice, bob, "Hold".to_owned(), 1, sent.clone())?;
        put(
            &mut tw,
            Envelope::acknowledge(2, &order, at(300))?.in_state(EnvelopeState::Delivered, at(600)),
        )?;
        put(
            &mut tw,
            order.in_state(EnvelopeState::Acknowledged, at(600)),
        )?;
        let before = rows(&mut tw, alice, true);
        check_eq!(before.len(), 1);
        check_eq!(before[0]["state"], json!("acknowledged"));
        check_eq!(before[0]["advanced_at"], json!(sent.at + 600));
        let received = rows(&mut tw, bob, true);
        check_eq!(received[0]["state"], json!("acknowledged"));
        check!(received[0]["advanced_at"].is_null(), "{received:?}");

        put(&mut tw, order.in_state(EnvelopeState::Superseded, at(900)))?;
        check_eq!(rows(&mut tw, alice, true), before);
        Ok(())
    }

    /// B-483 and B-515: a channel line is one envelope for each listener. None is
    /// listed, none pushes an order off the list, and a cut list says so.
    #[test]
    fn mail_and_channel_copies_are_not_orders() -> TestResult {
        use mush_propagation::dispatch::DispatchRef;
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let sent = tw.engine().world.world_ic_now();
        for id in 1..=2 {
            put(
                &mut tw,
                Envelope::issue(id, alice, bob, "Hold".to_owned(), 1, sent.clone())?,
            )?;
        }
        for id in 3..=50 {
            let (kind, key) = if id % 2 == 0 {
                (DispatchKind::Channel, format!("comsys:{id}"))
            } else {
                (DispatchKind::Mail, format!("mail:{id}"))
            };
            let copy = DispatchRef {
                version: 1,
                key,
                bytes: 10,
                origin: None,
                fallback: None,
            };
            put(
                &mut tw,
                Envelope::dispatch(id, alice, bob, kind, copy, sent.clone())?
                    .in_state(EnvelopeState::Delivered, sent.clone()),
            )?;
        }
        let sender = rows(&mut tw, alice, true);
        let ids: Vec<&Value> = sender.iter().map(|row| &row["id"]).collect();
        check_eq!(ids, [&json!(2), &json!(1)]);
        check_eq!(sender[0]["kind"], json!("order"));
        check!(rows(&mut tw, bob, true).is_empty());

        for id in 51..=90 {
            put(
                &mut tw,
                Envelope::issue(id, alice, bob, "Hold".to_owned(), 1, sent.clone())?,
            )?;
        }
        let frame =
            build_port_network_frame(&tw.engine().world, alice, &PortNetworkParams::default());
        check_eq!(frame["envelopes"].as_array().map(Vec::len), Some(32));
        check_eq!(frame["envelopes"][0]["id"], json!(90));
        check_eq!(frame["envelopes_omitted"], json!(10));
        Ok(())
    }

    /// B-517: the feed names a sender exactly when `+orders` does.
    #[test]
    fn a_sender_the_recipient_cannot_address_is_not_named() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let deck = tw
            .world_mut()
            .create(ObjKind::Room, "Deck", ObjId(1), None)?;
        let hold = tw
            .world_mut()
            .create(ObjKind::Room, "Hold", ObjId(1), None)?;
        for who in [alice, bob] {
            tw.run(ObjId(1), &format!("@teleport {who}={deck}"));
        }
        let sent = tw.engine().world.world_ic_now();
        put(
            &mut tw,
            Envelope::issue(1, alice, bob, "Hold".to_owned(), 1, sent.clone())?
                .in_state(EnvelopeState::Delivered, sent),
        )?;
        let near = rows(&mut tw, bob, false);
        check_eq!(near[0]["issuer_name"], json!("Alice"));
        check_eq!(near[0]["issuer_id"], json!(alice.to_string()));

        tw.run(ObjId(1), &format!("@teleport {alice}={hold}"));
        let events = tw.run(bob, "+orders");
        let printed = tw.seen_by(&events, bob).join("\n");
        check!(printed.contains("an unidentified sender"), "{printed}");
        let apart = rows(&mut tw, bob, false);
        check_eq!(apart.len(), 1);
        check!(apart[0]["issuer_name"].is_null(), "{apart:?}");
        check!(apart[0]["issuer_id"].is_null(), "{apart:?}");
        check_eq!(apart[0]["recipient_name"], json!("Bob"));
        // `+orders` names no recipient. Staff can look it up, so they are told.
        let sender = rows(&mut tw, alice, false);
        check!(sender[0]["recipient_name"].is_null(), "{sender:?}");
        if let Some(obj) = tw.world_mut().get_mut(alice) {
            obj.powers.insert(Powers::SIM_ADMIN);
        }
        let sender = rows(&mut tw, alice, false);
        check_eq!(sender[0]["recipient_name"], json!("Bob"));
        check_eq!(sender[0]["recipient_id"], json!(bob.to_string()));
        Ok(())
    }

    /// B-524: what only `@faction/show` prints goes only to staff.
    #[test]
    fn the_backer_of_a_faction_and_the_strength_of_a_hold_are_for_staff() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        let mut guild = Faction::new(FactionId(1), "Freeport Guild");
        guild.org = Some(OrgId(77));
        state.factions.insert(FactionId(1), guild);
        state.regions.insert(
            RegionId(10),
            Region {
                id: RegionId(10),
                name: SmolStr::new("Ceres Docks"),
                note: String::new(),
                zones: Vec::new(),
                atlas: None,
            },
        );
        state.control.insert(
            RegionId(10),
            vec![ControlRecord {
                region: RegionId(10),
                faction: FactionId(1),
                kind: ControlKind::DeFacto,
                strength: 4,
                contested_by: Vec::new(),
                visibility: Visibility::Public,
                since_ic: 1_000,
            }],
        );
        let w = &tw.engine().world;
        let player = build_port_network_frame(w, alice, &PortNetworkParams::default());
        let hold = &player["regions"][0]["control"][0];
        check_eq!(hold["faction_name"], json!("Freeport Guild"));
        check!(hold["since_date"].is_string(), "{hold}");
        for withheld in ["strength", "visibility", "since_ic"] {
            check!(hold[withheld].is_null(), "{withheld}: {hold}");
        }
        check!(player["factions"][0]["org_id"].is_null(), "{player}");

        check!(player["factions"][0]["id"].is_null(), "{player}");
        check!(hold["faction_id"].is_null(), "{hold}");

        // Staff here are whom `+faction` calls staff: the power is enough.
        if let Some(obj) = tw.world_mut().get_mut(alice) {
            obj.powers.insert(Powers::FACTION_ADMIN);
        }
        let w = &tw.engine().world;
        for who in [ObjId(1), alice] {
            let staff = build_port_network_frame(w, who, &PortNetworkParams::default());
            check_eq!(staff["factions"][0]["id"], json!(1));
            check_eq!(staff["factions"][0]["org_id"], json!(77));
            let hold = &staff["regions"][0]["control"][0];
            check_eq!(hold["strength"], json!(4));
            check_eq!(hold["faction_id"], json!(1));
        }
        Ok(())
    }

    /// `+faction` tells a member their level, their title and whether they are
    /// covert. It does not say which other label staff put on the record, nor when
    /// it was made, and no command gives a player the number of a faction.
    #[test]
    fn a_member_reads_of_their_membership_what_the_faction_command_prints() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        for (visibility, told) in [
            (Visibility::Public, Value::Null),
            (Visibility::MembersKnow, Value::Null),
            (Visibility::OfficersKnow, Value::Null),
            (Visibility::Covert, json!("covert")),
        ] {
            let state = tw
                .world_mut()
                .module_state_mut::<FactionState>()
                .ok_or("factions are composed")?;
            for (id, name) in [(1, "Freeport Guild"), (2, "Dock Union")] {
                state
                    .factions
                    .insert(FactionId(id), Faction::new(FactionId(id), name));
            }
            for who in [alice, ObjId(1)] {
                state.members.insert(
                    (who, FactionId(1)),
                    FactionMembership {
                        character: who,
                        faction: FactionId(1),
                        title: SmolStr::new("Agent"),
                        level: 2,
                        visibility,
                        since: 100,
                    },
                );
            }
            let named = PortNetworkParams {
                faction: Some("freeport guild".to_owned()),
                ..Default::default()
            };
            let w = &tw.engine().world;
            let frame = build_port_network_frame(w, alice, &named);
            check_eq!(frame["factions"].as_array().map(Vec::len), Some(1));
            check_eq!(frame["factions"][0]["name"], json!("Freeport Guild"));
            let mine = &frame["my_memberships"][0];
            check_eq!(mine["faction_name"], json!("Freeport Guild"));
            check_eq!(mine["level"], json!(2));
            check_eq!(mine["visibility"], told, "{visibility:?}");
            check!(mine["since"].is_null(), "{mine}");
            check!(mine["faction_id"].is_null(), "{mine}");

            let frame = build_port_network_frame(w, ObjId(1), &named);
            let staff = &frame["my_memberships"][0];
            check_eq!(staff["visibility"], json!(visibility.label()));
            check_eq!(staff["since"], json!(100));
            check_eq!(staff["faction_id"], json!(1));
        }
        Ok(())
    }

    /// B-550: a suspended member keeps the record and loses the sight of it.
    #[test]
    fn a_suspended_member_does_not_see_a_hidden_organizations_stances() -> TestResult {
        use mush_org::{MembershipStatus, OrgAction, OrgMembership, OrgMutationOp};
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let god = ObjId(1);
        tw.run(god, "@org/create SecretSyndicate");
        tw.run(god, "@org/status SecretSyndicate=active hidden=yes");
        let org = tw
            .engine()
            .world
            .module_state::<OrgStore>()
            .and_then(|s| s.state().orgs().find(|o| o.name == "SecretSyndicate"))
            .filter(|o| o.hidden)
            .ok_or("a hidden organization")?
            .id;
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        state
            .factions
            .insert(FactionId(1), Faction::new(FactionId(1), "Freeport Guild"));
        let (from, to) = (StanceSide::Org(org), StanceSide::Faction(FactionId(1)));
        state.stances.insert(
            (from, to),
            StanceRow {
                from,
                to,
                stance: Stance::Hostile,
                declared_by: god,
                at: 500,
            },
        );
        for (status, revision, seen) in [
            (MembershipStatus::Active, 1, 1),
            (MembershipStatus::Suspended, 2, 0),
        ] {
            let plan = mush_org::OrgMutationPlan::of(vec![OrgMutationOp::PutMembership {
                membership: OrgMembership {
                    org,
                    member: alice,
                    status,
                    titles: Vec::new(),
                    roles: std::collections::BTreeSet::new(),
                    visibility: mush_org::Visibility::MembersKnow,
                    since: 1_000,
                    revision,
                },
            }]);
            let mut out = mush_core::Outbox::new();
            let engine = tw.engine_mut();
            let mut ctx = mush_core::Ctx {
                w: &mut engine.world,
                actor: god,
                switches: Default::default(),
                args: Default::default(),
                out: &mut out,
                reg: &engine.registry,
                module: Some("org".into()),
                typed_state: mush_core::ModuleActionState::unavailable(),
            };
            mush_org::submit(
                &mut ctx,
                &plan,
                OrgAction {
                    action: SmolStr::new_static("test.member"),
                    org: Some(org),
                    detail: json!({}),
                },
            )?;
            let frame =
                build_port_network_frame(&tw.engine().world, alice, &PortNetworkParams::default());
            check_eq!(
                frame["stances"].as_array().map(Vec::len),
                Some(seen),
                "{status:?}: {}",
                frame["stances"]
            );
            // `+faction` lists a stance without the date it was declared.
            check!(frame["stances"][0]["at"].is_null(), "{}", frame["stances"]);
            check!(
                frame["stances"][0]["from"].is_null(),
                "{}",
                frame["stances"]
            );
        }
        Ok(())
    }
}
