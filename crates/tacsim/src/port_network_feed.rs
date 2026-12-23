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
//!   How the operator serves the reader is `mush_propagation::service::standing`,
//!   which the `+relay` board prints, and why is what `+relay/status` prints.
//! - Private carriage grants include ONLY grants naming the actor's own
//!   personal or active represented principals.
//! - Envelopes are orders and reports. Mail, channel and field traffic is left
//!   out, because a channel line is one envelope for each listener.
//! - A sender's row is `mush_propagation::sender_view`, the projection `+orders`
//!   prints. A recipient never sees an envelope before it arrives, and then reads
//!   its text, marked as another person's words. The sender of an
//!   order is named only when `mush_propagation::attribution` names them to the
//!   actor. The recipient of an order the actor sent goes only to staff: `+orders`
//!   prints none, and a name that came and went would follow their movement.
//! - Hidden factions, covert control records, and covert structural edges are
//!   filtered through `FactionState::faction_listed`,
//!   `FactionState::control_visible` and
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

use std::cmp::Reverse;
use std::collections::BTreeSet;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, ObjId, QueryHandler, RelayRepresentation, TransportRefusal, World};
use mush_faction::{
    ControlRecord, Faction, FactionMembership, FactionState, Region, Stance, StanceRow, StanceSide,
    Visibility, public_standing, side_listed, side_name,
};
use mush_org::{OrgId, OrgStore, PrincipalId};
use mush_propagation::record::DispatchKind;
use mush_propagation::{
    Envelope, EnvelopeState, PropagationStore, access, attribution, routing, schedule, sender_view,
    service, standing_orders,
};
use mush_proto::{OutputEvent, PLAYER_TEXT_TAG, RichText};
use mush_sim::relay::{ClassPolicy, LinkState, RelayPair, RelayRegistry};
use serde::Deserialize;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::client_sync::decode_closed_params;
use crate::port_feed_wire::{
    FeedFrame, NO_CAP, Sections, capped, disabled_frame, enabled_store, is_active_member, merged,
    panel_reply, preview, principal_json,
};

/// Pulled panel feed returning live relay network topology/schedules, factions,
/// standings, territory control, stances, and light-speed-safe envelopes.
pub const PORT_NETWORK_FEED: &str = "port.network";

/// Schema version for `port.network`.
pub const PORT_NETWORK_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
pub(crate) const SECTIONS: [&str; 6] = [
    "relays",
    "envelopes",
    "factions",
    "my_memberships",
    "regions",
    "stances",
];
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
    #[serde(default)]
    sections: Sections,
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
        parsed.sections.check(&SECTIONS, BAD_QUERY)?;
        // Refused whatever the number, so that it cannot be used to try ids.
        if parsed.faction_id.is_some() && !mush_faction::is_admin(w, actor) {
            return Err(RichText::plain(BAD_QUERY));
        }
        let data = build_port_network_frame(w, actor, &parsed);
        panel_reply(
            PORT_NETWORK_FEED,
            params,
            data,
            "Port network payload too large.",
        )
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

/// One side of a stance. Its number goes only to staff.
fn build_side_json(w: &World, is_staff: bool, side: StanceSide) -> Value {
    let (kind, id) = match side {
        StanceSide::Faction(id) => ("faction", id.0),
        StanceSide::Org(id) => ("organization", id.0),
    };
    json!({ "kind": kind, "id": is_staff.then_some(id), "name": side_name(w, side) })
}

fn side_is_own(w: &World, state: &FactionState, actor: ObjId, side: StanceSide) -> bool {
    match side {
        StanceSide::Faction(id) => state.is_member(actor, id),
        StanceSide::Org(id) => is_active_member(w, actor, id),
    }
}

fn org_name(w: &World, id: OrgId) -> String {
    w.module_state::<OrgStore>()
        .and_then(|s| s.state().org(id))
        .map_or_else(|| format!("org:{}", id.0), |o| o.name.to_string())
}

fn service_label(state: service::ServiceState) -> &'static str {
    match state {
        service::ServiceState::Served => "served",
        service::ServiceState::Throttled => "throttled",
        service::ServiceState::Suspended => "suspended",
    }
}

fn service_class_label(class: service::Class) -> &'static str {
    match class {
        service::Class::Sovereign => "sovereign",
        service::Class::Priority => "priority",
        service::Class::Standard => "standard",
        service::Class::Deferred => "deferred",
    }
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
                "half": half.id.as_str(),
                "node": half.node.as_str(),
                "node_label": node.map(|n| n.label.as_str()),
                "place_id": node.map(|n| n.place.to_string()),
                "operator_organization_id": node.map(|n| n.operator.0),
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

/// `chosen` is whom the reader speaks for. While that is refused, so is everything they send.
fn build_relay_pair_json(
    w: &World,
    actor: ObjId,
    is_staff: bool,
    registry: &RelayRegistry,
    chosen: Result<Option<RelayRepresentation>, TransportRefusal>,
    pair_id: &CanonicalId,
    pair: &RelayPair,
) -> Value {
    let now_ic = w.world_ic_now().at;
    let service_state = service_state(w);
    let (sched_rev, sched) =
        schedule::current(service_state, pair_id, pair.capacity_units_per_ic_second);
    let inspects = is_staff || access::may_inspect(w, actor, pair_id);
    let standing = service_state.map(|s| service::standing(s, w, actor, pair_id));
    let suspended =
        standing.is_some_and(|standing| standing.status == service::ServiceState::Suspended);
    // The lines name what is wrong, so a link that serves the reader in full has none.
    let why = service_state
        .filter(|_| standing.is_some_and(|s| s.status != service::ServiceState::Served))
        .map(|s| service::reasons(s, w, actor, pair_id).join("\n"))
        .filter(|lines| !lines.is_empty());

    json!({
        "pair": pair_id.as_str(),
        "state": link_state_label(pair.state()),
        "class_policy": inspects.then(|| class_policy_label(pair.class_policy)),
        "is_public": inspects.then(|| access::public(w, pair_id)),
        "can_use": !suspended
            && chosen.is_ok_and(|rep| access::can_use(w, pair_id, actor, rep)),
        "service": standing.map(|standing| service_label(standing.status)),
        "service_class": standing
            .and_then(|standing| standing.class)
            .map(service_class_label),
        "service_text": why,
        "capacity_units_per_ic_second": inspects.then_some(pair.capacity_units_per_ic_second),
        "endpoints": inspects.then(|| build_endpoints_json(w, registry, pair)),
        "schedule": {
            "revision": sched_rev,
            "standard_delay_ic_secs": sched.standard_delay_s,
            "deferred_min_ic_secs": sched.deferred_min_s,
            "window_open": sched.window_open(now_ic),
            "window_period_ic_secs": sched.window_period_s,
            "window_start_ic_secs": sched.window_start_s,
            "window_duration_ic_secs": sched.window_duration_s,
            "aging_ic_secs": sched.aging_s,
            "max_bytes": sched.max_bytes,
            "rate": sched.rate,
            "burst": sched.burst,
        },
    })
}

fn build_relays_section(w: &World, actor: ObjId, is_staff: bool) -> Value {
    let chosen = access::selected(w, actor);
    let rep = chosen.ok().flatten();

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
                w, actor, is_staff, registry, chosen, pair_id, pair,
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
            let principal = match g.principal {
                service::Principal::Object(id) => principal_json(w, &PrincipalId::Object(id)),
                // The reader acts for it, so they read its name, as `representation` gives it.
                service::Principal::Organization(id) => merged(
                    principal_json(w, &PrincipalId::Organization(OrgId(id))),
                    json!({ "name": org_name(w, OrgId(id)) }),
                ),
            };
            grants_json.push(json!({
                "pair": g.pair.as_str(),
                "principal": principal,
                "rights": rights,
            }));
        }
    }

    // The choice outlives the right to speak, and until the reader makes another every send is
    // refused (B-521). `+relay/represent` then still prints its two numbers and never the name.
    let stored = service_state(w).and_then(|s| s.access.represented.get(&actor));
    let rep_json = stored.map(|r| {
        json!({
            "organization_id": r.organization,
            "organization_name": chosen.is_ok().then(|| org_name(w, OrgId(r.organization))),
            "scope_id": r.scope,
            "valid": chosen.is_ok(),
            "blocked_text": chosen.err().map(TransportRefusal::message),
        })
    });

    json!({
        "registry_revision": registry.filter(|_| is_staff).map(|r| r.revision),
        "representation": rep_json,
        "pairs": capped(pairs_json, NO_CAP, |row| row),
        "private_grants": capped(grants_json, NO_CAP, |row| row),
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
///
/// `standing` are the orders the reader is under. The row's rank in the list comes with it: those
/// first, then what is live, then what is finished.
fn project_envelope_for_actor(
    w: &World,
    store: &PropagationStore,
    actor: ObjId,
    is_staff: bool,
    env: &Envelope,
    include_terminal: bool,
    standing: &BTreeSet<u64>,
) -> Option<(u8, Value)> {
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

    let stands = standing.contains(&env.id());
    let (direction, visible_state, advanced_ic, is_terminal) = if env.issuer() == actor {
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
            // The recipient is under the order until a newer one replaces it or it reaches
            // `ENVELOPE_TTL_SECS`, when the delivery pass takes it out of the book (B-516).
            EnvelopeState::Acknowledged => ("incoming", "acknowledged", None, !stands),
            // An order is replaced where it was delivered, so its recipient was there.
            EnvelopeState::Superseded => ("incoming", "superseded", Some(env.advanced().at), true),
            // Causality gate: recipient cannot learn of in-flight, queued, or
            // expired envelopes before delivery.
            EnvelopeState::Queued | EnvelopeState::Transmitted | EnvelopeState::Expired => {
                return None;
            }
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
    let row = json!({
        "id": env.id(),
        "kind": kind,
        "direction": direction,
        "state": visible_state,
        "issuer_id": issuer_id,
        "issuer_name": issuer_name,
        "recipient_id": recipient_id,
        "recipient_name": recipient_name,
        "revision": env.revision(),
        "issued_ic": env.issued().at,
        "advanced_ic": advanced_ic,
        "is_terminal": is_terminal,
        // A sender is not told what became of an order at the far end.
        "standing": (direction == "incoming").then_some(stands),
        // The key is `mush_proto`'s word for text that another person wrote.
        (PLAYER_TEXT_TAG): (kind == "order").then(|| env.payload()),
        "contact": env.shares().map(|contact| contact.to_hex()),
    });
    let rank = match (stands, is_terminal) {
        (true, _) => 0,
        (false, false) => 1,
        (false, true) => 2,
    };
    Some((rank, row))
}

/// The orders and reports the reader may see: the orders they are under, then what is live, then what
/// is finished, the newest first.
fn build_envelopes_json(w: &World, actor: ObjId, is_staff: bool, include_terminal: bool) -> Value {
    let Some(store) = w.module_state::<PropagationStore>() else {
        return capped(Vec::new(), MAX_ENVELOPES, |row: Value| row);
    };
    let standing: BTreeSet<u64> = standing_orders(store, actor)
        .into_iter()
        .map(Envelope::id)
        .collect();
    let mut seen: Vec<(u8, u64, Value)> = store
        .envelopes()
        .filter_map(|env| {
            let (rank, row) = project_envelope_for_actor(
                w,
                store,
                actor,
                is_staff,
                env,
                include_terminal,
                &standing,
            )?;
            Some((rank, env.id(), row))
        })
        .collect();
    seen.sort_by_key(|(rank, id, _)| (*rank, Reverse(*id)));
    capped(seen, MAX_ENVELOPES, |(_, _, row)| row)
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

    let (charter, charter_truncated) = preview(&f.charter);
    json!({
        "id": is_staff.then_some(f.id.0),
        "name": f.name.as_str(),
        "aliases": f.aliases.iter().map(SmolStr::as_str).collect::<Vec<_>>(),
        "charter": charter,
        "charter_truncated": charter_truncated,
        // `+faction` never says that a faction has a backer (B-524).
        "organization_id": f.org.filter(|_| is_staff).map(|o| o.0),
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
        "since_utc": is_staff.then_some(m.since),
        "is_officer": state.is_officer(actor, m.faction),
        "can_read_intel": state.can_read_intel(actor, m.faction),
    })
}

/// The `my_memberships` section.
fn build_memberships_section(state: &FactionState, actor: ObjId, is_staff: bool) -> Value {
    capped(state.memberships_of(actor).collect(), NO_CAP, |m| {
        build_membership_json(state, actor, is_staff, m)
    })
}

fn build_control_json(
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    rec: &ControlRecord,
) -> Option<Value> {
    if !state.control_visible(actor, is_staff, rec) {
        return None;
    }
    let holder = state.factions.get(&rec.faction)?;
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
        "since_date_text": rec.since_date(),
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

fn build_stance_json(w: &World, state: &FactionState, is_staff: bool, row: &StanceRow) -> Value {
    json!({
        "from": build_side_json(w, is_staff, row.from),
        "to": build_side_json(w, is_staff, row.to),
        "stance": stance_label(row.stance),
        "mutual_allied": state.mutually_allied(row.from, row.to),
        // `+faction` lists a stance without its date.
        "declared_utc": is_staff.then_some(row.at),
    })
}

/// The listed factions: the reader's own first, then by name, as a player has no number to read them
/// by.
fn build_factions_json(
    w: &World,
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    params: &PortNetworkParams,
) -> Value {
    let named = params.faction.as_deref();
    let wanted = named.map(|name| state.faction_by_name(name).map(|f| f.id));
    let mut seen: Vec<&Faction> = state
        .factions
        .values()
        .filter(|f| params.faction_id.is_none_or(|id| f.id.0 == id))
        .filter(|f| wanted.is_none_or(|id| id == Some(f.id)))
        .filter(|f| state.faction_listed(actor, is_staff, f))
        .collect();
    seen.sort_by_key(|f| (!state.is_member(actor, f.id), f.name.to_ascii_lowercase()));
    capped(seen, MAX_FACTIONS, |f| {
        build_faction_json(w, state, actor, is_staff, f)
    })
}

/// The regions: those a faction of the reader is seen to hold first, then by name. The order asks what
/// the row shows, so that it does not tell a member of a covert hold.
fn build_regions_json(
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    region_id: Option<u64>,
) -> Value {
    let own = |region: &Region| {
        state
            .control
            .get(&region.id)
            .into_iter()
            .flatten()
            .any(|rec| {
                state.is_member(actor, rec.faction) && state.control_visible(actor, is_staff, rec)
            })
    };
    let mut seen: Vec<&Region> = state
        .regions
        .values()
        .filter(|r| region_id.is_none_or(|wanted| r.id.0 == wanted))
        .collect();
    seen.sort_by_cached_key(|r| (!own(r), r.name.to_ascii_lowercase()));
    capped(seen, MAX_REGIONS, |r| {
        build_region_json(state, actor, is_staff, r)
    })
}

/// The listed stances, those of the reader's own factions and organizations first.
fn build_stances_json(w: &World, state: &FactionState, actor: ObjId, is_staff: bool) -> Value {
    let mut seen: Vec<&StanceRow> = state
        .stances
        .values()
        .filter(|row| {
            side_listed(w, actor, is_staff, row.from) && side_listed(w, actor, is_staff, row.to)
        })
        .collect();
    seen.sort_by_cached_key(|row| {
        !side_is_own(w, state, actor, row.from) && !side_is_own(w, state, actor, row.to)
    });
    capped(seen, MAX_STANCES, |row| {
        build_stance_json(w, state, is_staff, row)
    })
}

/// Build the structured `port.network` keyframe JSON for `actor`.
#[must_use]
fn build_port_network_frame(w: &World, actor: ObjId, params: &PortNetworkParams) -> Value {
    if enabled_store(w).is_none() {
        return disabled_frame(PORT_NETWORK_FEED, PORT_NETWORK_SCHEMA_VERSION);
    }
    let mut frame = FeedFrame::open(
        w,
        actor,
        PORT_NETWORK_FEED,
        PORT_NETWORK_SCHEMA_VERSION,
        &params.sections,
    );
    // Each section asks the staff test of the command it mirrors.
    let sim_staff = mush_sim::commands::is_admin(w, actor);
    let is_staff = mush_faction::is_admin(w, actor);
    let none = FactionState::default();
    let state = w.module_state::<FactionState>().unwrap_or(&none);

    frame.section("relays", || build_relays_section(w, actor, sim_staff));
    frame.section("envelopes", || {
        let include_terminal = params.include_terminal_envelopes.unwrap_or(false);
        build_envelopes_json(w, actor, sim_staff, include_terminal)
    });
    frame.section("factions", || {
        build_factions_json(w, state, actor, is_staff, params)
    });
    frame.section("my_memberships", || {
        build_memberships_section(state, actor, is_staff)
    });
    frame.section("regions", || {
        build_regions_json(state, actor, is_staff, params.region_id)
    });
    frame.section("stances", || build_stances_json(w, state, actor, is_staff));
    frame.finish()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port_feed_wire::MAX_FEED_FRAME_BYTES;
    use crate::port_feed_wire::test_rig::{name_faults, pull, rows as rows_of};
    use mush_core::{Flags, ObjKind, Powers};
    use mush_faction::{ControlKind, EdgeKind, FactionEdge, FactionId, FactionModule, RegionId};
    use mush_propagation::PropagationModule;
    use mush_proto::PanelFrameKind;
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

    /// A request for every section.
    fn every() -> PortNetworkParams {
        PortNetworkParams {
            sections: Sections::default().or_all(&SECTIONS),
            ..Default::default()
        }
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
        let bob_frame = build_port_network_frame(w, bob, &every());
        check_eq!(
            bob_frame["factions"]["rows"].as_array().map(Vec::len),
            Some(1)
        );
        check_eq!(
            bob_frame["factions"]["rows"][0]["name"],
            json!("Freeport Guild")
        );
        check_eq!(
            bob_frame["factions"]["rows"][0]["edges"]
                .as_array()
                .map(Vec::len),
            Some(0)
        );
        check_eq!(
            bob_frame["regions"]["rows"][0]["control"]
                .as_array()
                .map(Vec::len),
            Some(1)
        );
        check_eq!(
            bob_frame["stances"]["rows"].as_array().map(Vec::len),
            Some(0)
        );

        // Alice is an officer of Shadow Cabal, so she sees both factions and the
        // stance referencing it, plus her own membership and its covert hold (B-519).
        let alice_frame = build_port_network_frame(w, alice, &every());
        check_eq!(
            alice_frame["factions"]["rows"].as_array().map(Vec::len),
            Some(2)
        );
        check_eq!(
            alice_frame["my_memberships"]["rows"]
                .as_array()
                .map(Vec::len),
            Some(1)
        );
        check_eq!(
            alice_frame["stances"]["rows"].as_array().map(Vec::len),
            Some(1)
        );
        check_eq!(
            alice_frame["regions"]["rows"][0]["control"]
                .as_array()
                .map(Vec::len),
            Some(2)
        );
        Ok(())
    }

    /// **B-519**: an officer reads their faction's covert hold where `+territory` prints it. A member
    /// below that rank and an outsider read the frame they would read if there were none.
    #[test]
    fn a_covert_hold_is_its_officers_to_read_and_changes_nothing_for_others() -> TestResult {
        let mut tw = enabled_world();
        let officer = tw.spawn_player("Officer");
        let member = tw.spawn_player("Member");
        let outsider = tw.spawn_player("Outsider");
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        let guild = FactionId(1);
        state
            .factions
            .insert(guild, Faction::new(guild, "Freeport Guild"));
        for (who, level) in [(officer, 2), (member, 1)] {
            state.members.insert(
                (who, guild),
                FactionMembership {
                    character: who,
                    faction: guild,
                    title: SmolStr::new("Agent"),
                    level,
                    visibility: Visibility::Public,
                    since: 100,
                },
            );
        }
        for (id, name) in [(10, "Aft Docks"), (11, "Bore Four")] {
            state.regions.insert(
                RegionId(id),
                Region {
                    id: RegionId(id),
                    name: SmolStr::new(name),
                    note: String::new(),
                    zones: Vec::new(),
                    atlas: None,
                },
            );
        }
        let readers = [officer, member, outsider];
        let read = |tw: &mut mush_testkit::TestWorld| {
            readers.map(|who| {
                let events = tw.run(who, "+territory");
                let said = tw.seen_by(&events, who).join("\n");
                (pull(tw, who, PORT_NETWORK_FEED, json!({})), said)
            })
        };
        let before = read(&mut tw);
        tw.world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?
            .control
            .insert(
                RegionId(11),
                vec![ControlRecord {
                    region: RegionId(11),
                    faction: guild,
                    kind: ControlKind::Covert,
                    strength: 3,
                    contested_by: Vec::new(),
                    visibility: Visibility::Covert,
                    since_ic: 1_200,
                }],
            );
        let [hers, rest @ ..] = read(&mut tw);
        check_eq!(rest.as_slice(), before.get(1..).unwrap_or_default());
        check!(hers.1.contains("Freeport Guild (covert"), "{}", hers.1);
        let frame = hers.0.ok_or("the feed answers")?;
        // Held by her own faction, so it leads the list for her alone.
        let first = &frame["regions"]["rows"][0];
        check_eq!(first["name"], json!("Bore Four"));
        check_eq!(first["control"][0]["faction_name"], json!("Freeport Guild"));
        check_eq!(first["control"][0]["kind"], json!("covert"));
        // What `+territory` leaves out stays out for her too.
        for withheld in ["strength", "visibility", "since_ic"] {
            check!(first["control"][0][withheld].is_null(), "{first}");
        }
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
            let personal = Ok(None);
            let staff = build_relay_pair_json(w, alice, true, &reg, personal, &pub_id, pub_pair);
            check_eq!(staff["pair"], json!("public_trunk"));
            check_eq!(staff["state"], json!("live"));
            check_eq!(staff["class_policy"], json!("exchange"));
            check_eq!(staff["endpoints"].as_array().map(Vec::len), Some(2));
            // A player reads the state, as `+relay` prints it, and no hardware.
            let player = build_relay_pair_json(w, alice, false, &reg, personal, &pub_id, pub_pair);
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
        let bob_frame = build_port_network_frame(w, bob, &every());
        let bob_envs = bob_frame["envelopes"]["rows"]
            .as_array()
            .ok_or("missing bob envelopes")?;
        check_eq!(bob_envs.len(), 1);
        check_eq!(bob_envs[0]["id"], json!(2));
        check_eq!(bob_envs[0]["direction"], json!("incoming"));
        check_eq!(bob_envs[0]["state"], json!("delivered"));

        // Alice (issuer) sees both #1 and #2 as "transmitted" (NEVER "delivered" before ACK).
        let alice_frame = build_port_network_frame(w, alice, &every());
        let alice_envs = alice_frame["envelopes"]["rows"]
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
            ..every()
        };
        let frame = build_port_network_frame(&tw.engine().world, who, &params);
        frame["envelopes"]["rows"]
            .as_array()
            .cloned()
            .unwrap_or_default()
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
        check!(before[0]["advanced_ic"].is_null(), "{before:?}");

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
        check_eq!(finished[0]["advanced_ic"], json!(sent.at));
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
        check_eq!(before[0]["advanced_ic"], json!(sent.at + 600));
        let received = rows(&mut tw, bob, true);
        check_eq!(received[0]["state"], json!("acknowledged"));
        check!(received[0]["advanced_ic"].is_null(), "{received:?}");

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
        let frame = pull(&mut tw, alice, PORT_NETWORK_FEED, json!({})).ok_or("the feed answers")?;
        check_eq!(rows_of(&frame["envelopes"])?.len(), MAX_ENVELOPES);
        check_eq!(frame["envelopes"]["rows"][0]["id"], json!(90));
        check_eq!(frame["envelopes"]["total"], json!(42));
        check_eq!(frame["envelopes"]["truncated"], json!(true));

        // Finished ones, though newer, take no live one's place.
        for id in 91..=130 {
            put(
                &mut tw,
                Envelope::issue(id, alice, bob, "Hold".to_owned(), 1, sent.clone())?
                    .in_state(EnvelopeState::Acknowledged, sent.clone()),
            )?;
        }
        let listed = rows(&mut tw, alice, true);
        check_eq!(listed.len(), 32);
        check_eq!(listed[0]["id"], json!(90));
        Ok(())
    }

    /// B-516 and B-518: `+orders` prints every standing order whatever else there is, so a cut list
    /// keeps them. A report has the contact it hands over, and no words of anybody's.
    #[test]
    fn the_orders_a_reader_is_under_come_first() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let sent = tw.engine().world.world_ic_now();
        let contact = mush_core::ContactId::from_bytes([0xd1; 16]);
        let order = |id, from, to, text: &str, revision| {
            Envelope::issue(id, from, to, text.to_owned(), revision, sent.clone())
        };
        put(
            &mut tw,
            order(1, alice, bob, "Hold", 1)?.in_state(EnvelopeState::Superseded, sent.clone()),
        )?;
        put(
            &mut tw,
            order(2, alice, bob, "Load", 2)?.in_state(EnvelopeState::Acknowledged, sent.clone()),
        )?;
        put(
            &mut tw,
            Envelope::report(3, alice, bob, contact, 1, sent.clone())?
                .in_state(EnvelopeState::Delivered, sent.clone()),
        )?;
        let shown = |row: &Value| {
            json!([
                row["id"],
                row["standing"],
                row["is_terminal"],
                row[PLAYER_TEXT_TAG],
                row["contact"]
            ])
        };
        let hex = contact.to_hex();
        let received = rows(&mut tw, bob, true);
        check_eq!(
            received.iter().map(shown).collect::<Vec<_>>(),
            [
                json!([2, true, false, "Load", null]),
                json!([3, false, false, null, hex]),
                json!([1, false, true, "Hold", null]),
            ]
        );
        check_eq!(received[2]["state"], json!("superseded"));
        for id in 4..=60 {
            put(&mut tw, order(id, bob, alice, "Wait", 1)?)?;
        }
        let args = json!({ "include_terminal_envelopes": true });
        let frame = pull(&mut tw, bob, PORT_NETWORK_FEED, args).ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        let list = rows_of(&frame["envelopes"])?;
        check_eq!(list.len(), MAX_ENVELOPES);
        check_eq!(list[0]["id"], json!(2));
        // What Bob sent: his own words, and nothing on what became of them.
        check_eq!(shown(&list[1]), json!([60, null, false, "Wait", null]));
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
        let player = build_port_network_frame(w, alice, &every());
        let hold = &player["regions"]["rows"][0]["control"][0];
        check_eq!(hold["faction_name"], json!("Freeport Guild"));
        check!(hold["since_date_text"].is_string(), "{hold}");
        for withheld in ["strength", "visibility", "since_ic"] {
            check!(hold[withheld].is_null(), "{withheld}: {hold}");
        }
        check!(
            player["factions"]["rows"][0]["organization_id"].is_null(),
            "{player}"
        );

        check!(player["factions"]["rows"][0]["id"].is_null(), "{player}");
        check!(hold["faction_id"].is_null(), "{hold}");

        // Staff here are whom `+faction` calls staff: the power is enough.
        if let Some(obj) = tw.world_mut().get_mut(alice) {
            obj.powers.insert(Powers::FACTION_ADMIN);
        }
        let w = &tw.engine().world;
        for who in [ObjId(1), alice] {
            let staff = build_port_network_frame(w, who, &every());
            check_eq!(staff["factions"]["rows"][0]["id"], json!(1));
            check_eq!(staff["factions"]["rows"][0]["organization_id"], json!(77));
            let hold = &staff["regions"]["rows"][0]["control"][0];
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
                ..every()
            };
            let w = &tw.engine().world;
            let frame = build_port_network_frame(w, alice, &named);
            check_eq!(frame["factions"]["rows"].as_array().map(Vec::len), Some(1));
            check_eq!(
                frame["factions"]["rows"][0]["name"],
                json!("Freeport Guild")
            );
            let mine = &frame["my_memberships"]["rows"][0];
            check_eq!(mine["faction_name"], json!("Freeport Guild"));
            check_eq!(mine["level"], json!(2));
            check_eq!(mine["visibility"], told, "{visibility:?}");
            check!(mine["since_utc"].is_null(), "{mine}");
            check!(mine["faction_id"].is_null(), "{mine}");

            let frame = build_port_network_frame(w, ObjId(1), &named);
            let staff = &frame["my_memberships"]["rows"][0];
            check_eq!(staff["visibility"], json!(visibility.label()));
            check_eq!(staff["since_utc"], json!(100));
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
            let frame = build_port_network_frame(&tw.engine().world, alice, &every());
            check_eq!(
                frame["stances"]["rows"].as_array().map(Vec::len),
                Some(seen),
                "{status:?}: {}",
                frame["stances"]
            );
            // `+faction` lists a stance without the date it was declared.
            check!(
                frame["stances"]["rows"][0]["declared_utc"].is_null(),
                "{}",
                frame["stances"]
            );
            check!(
                frame["stances"]["rows"][0]["from"]["id"].is_null(),
                "{}",
                frame["stances"]
            );
        }
        Ok(())
    }

    /// **B-554, B-553**: charters at full length used to refuse the whole frame. Each is a preview now.
    /// When the rows are still too many bytes the last factions go, the frame says so, and the other
    /// sections stay. The reader's own faction is first and the rest go by name.
    #[test]
    fn long_faction_records_do_not_cost_the_reader_the_frame() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let long = "\u{2014}".repeat(5_000);
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        for id in 1..=40 {
            let mut row = Faction::new(FactionId(id), &format!("House {:02}", 41 - id));
            row.charter = long.clone();
            state.factions.insert(FactionId(id), row);
        }
        state.members.insert(
            (alice, FactionId(3)),
            FactionMembership {
                character: alice,
                faction: FactionId(3),
                title: SmolStr::new("Agent"),
                level: 2,
                visibility: Visibility::Public,
                since: 100,
            },
        );
        let frame = pull(&mut tw, alice, PORT_NETWORK_FEED, json!({})).ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        let list = rows_of(&frame["factions"])?;
        check_eq!(list.len(), 40);
        let names: Vec<&Value> = list.iter().take(3).map(|row| &row["name"]).collect();
        check_eq!(
            names,
            [&json!("House 38"), &json!("House 01"), &json!("House 02")]
        );
        check_eq!(list[0]["charter_truncated"], json!(true));
        check!(
            list[0]["charter"].as_str().is_some_and(|c| c.len() <= 512),
            "{}",
            list[0]
        );

        // Aliases are sent whole, so a great many of them still pass the limit.
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        for row in state.factions.values_mut() {
            row.aliases = (0..200)
                .map(|n| SmolStr::new(format!("alias number {n}")))
                .collect();
        }
        let frame = pull(&mut tw, alice, PORT_NETWORK_FEED, json!({})).ok_or("the feed answers")?;
        check!(serde_json::to_vec(&frame)?.len() <= MAX_FEED_FRAME_BYTES);
        let kept = rows_of(&frame["factions"])?;
        check!((1..40).contains(&kept.len()), "{} kept", kept.len());
        check_eq!(kept[0]["name"], json!("House 38"));
        check_eq!(frame["factions"]["total"], json!(40));
        check_eq!(frame["factions"]["truncated"], json!(true));
        check_eq!(rows_of(&frame["my_memberships"])?.len(), 1);
        Ok(())
    }

    /// Each list of factions has its cap. A hidden faction, and a stance towards it, is in no count.
    /// A member reads the faction's intelligence from the level the faction set.
    #[test]
    fn faction_lists_are_cut_at_their_caps_and_count_only_what_is_listed() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        for id in 1..=70 {
            let mut row = Faction::new(FactionId(id), &format!("House {id:02}"));
            row.hidden = id == 70;
            row.intel_level = 3;
            state.factions.insert(FactionId(id), row);
            state.regions.insert(
                RegionId(id),
                Region {
                    id: RegionId(id),
                    name: SmolStr::new(format!("Region {id:02}")),
                    note: String::new(),
                    zones: Vec::new(),
                    atlas: None,
                },
            );
        }
        for (id, level) in [(1, 2), (2, 3)] {
            state.members.insert(
                (alice, FactionId(id)),
                FactionMembership {
                    character: alice,
                    faction: FactionId(id),
                    title: SmolStr::new("Agent"),
                    level,
                    visibility: Visibility::Public,
                    since: 100,
                },
            );
        }
        let side = |id| StanceSide::Faction(FactionId(id));
        for from in 1..=2 {
            for to in 3..=70 {
                state.stances.insert(
                    (side(from), side(to)),
                    StanceRow {
                        from: side(from),
                        to: side(to),
                        stance: Stance::Hostile,
                        declared_by: alice,
                        at: 500,
                    },
                );
            }
        }
        let frame = pull(&mut tw, alice, PORT_NETWORK_FEED, json!({})).ok_or("the feed answers")?;
        for (name, sent, total) in [
            ("factions", MAX_FACTIONS, 69),
            ("regions", MAX_REGIONS, 70),
            ("stances", MAX_STANCES, 134),
        ] {
            let list = &frame[name];
            check_eq!((name, rows_of(list)?.len()), (name, sent));
            check_eq!((name, &list["total"]), (name, &json!(total)));
            check_eq!((name, &list["truncated"]), (name, &json!(true)));
        }
        check!(!frame.to_string().contains("House 70"), "{frame}");
        let mut reads: Vec<Value> = rows_of(&frame["my_memberships"])?
            .iter()
            .map(|row| json!([row["faction_name"], row["can_read_intel"]]))
            .collect();
        reads.sort_by_key(Value::to_string);
        check_eq!(
            reads,
            [json!(["House 01", false]), json!(["House 02", true])]
        );
        Ok(())
    }

    /// The reader's own stances and regions come first. A covert hold of their own faction, which
    /// only staff may see, moves nothing: the order would tell a member of it.
    #[test]
    fn the_order_of_a_list_tells_no_more_than_its_rows() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let state = tw
            .world_mut()
            .module_state_mut::<FactionState>()
            .ok_or("factions are composed")?;
        for (id, name) in [(1, "Freeport Guild"), (2, "Dock Union"), (3, "Lamp Trust")] {
            state
                .factions
                .insert(FactionId(id), Faction::new(FactionId(id), name));
        }
        state.members.insert(
            (alice, FactionId(3)),
            FactionMembership {
                character: alice,
                faction: FactionId(3),
                title: SmolStr::new("Agent"),
                level: 1,
                visibility: Visibility::Public,
                since: 100,
            },
        );
        let side = |id| StanceSide::Faction(FactionId(id));
        for (from, to) in [(side(1), side(2)), (side(2), side(3))] {
            state.stances.insert(
                (from, to),
                StanceRow {
                    from,
                    to,
                    stance: Stance::Hostile,
                    declared_by: alice,
                    at: 500,
                },
            );
        }
        for (id, name, visibility) in [
            (10, "Aft Docks", None),
            (11, "Bore Four", Some(Visibility::Covert)),
            (12, "Core Ring", Some(Visibility::Public)),
        ] {
            state.regions.insert(
                RegionId(id),
                Region {
                    id: RegionId(id),
                    name: SmolStr::new(name),
                    note: String::new(),
                    zones: Vec::new(),
                    atlas: None,
                },
            );
            let held = visibility.map(|visibility| ControlRecord {
                region: RegionId(id),
                faction: FactionId(3),
                kind: ControlKind::DeFacto,
                strength: 4,
                contested_by: Vec::new(),
                visibility,
                since_ic: 1_000,
            });
            state
                .control
                .insert(RegionId(id), held.into_iter().collect());
        }
        let w = &tw.engine().world;
        let frame = build_port_network_frame(w, alice, &every());
        let names: Vec<&Value> = rows_of(&frame["regions"])?
            .iter()
            .map(|row| &row["name"])
            .collect();
        check_eq!(
            names,
            [
                &json!("Core Ring"),
                &json!("Aft Docks"),
                &json!("Bore Four")
            ]
        );
        let first = &frame["stances"]["rows"][0];
        check_eq!(first["to"]["name"], json!("Lamp Trust"));
        check_eq!(name_faults(&frame), Vec::<String>::new());
        Ok(())
    }
}
