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
//! Strict privacy & causality invariants enforced unconditionally:
//! - Private relay pairs are filtered through `mush_propagation::access::discoverable`;
//!   undiscoverable private links are completely omitted (existence-hiding).
//! - Private carriage grants include ONLY grants naming the actor's own
//!   personal or active represented principals.
//! - Envelopes enforce light-speed causality: recipients NEVER see `Queued` or
//!   `Transmitted` envelopes before delivery; issuers NEVER see `Delivered`
//!   before the `Acknowledged` envelope arrives (projected as `"transmitted"`).
//! - Hidden factions, covert control records, and covert structural edges are
//!   strictly filtered through `FactionState::faction_listed` and
//!   `FactionState::visibility_passes`.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.network`.

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, ObjId, QueryHandler, Role, World, perm};
use mush_faction::{
    ControlRecord, Faction, FactionMembership, FactionState, Region, Stance, StanceRow, StanceSide,
    public_standing,
};
use mush_org::{OrgId, OrgStore};
use mush_propagation::{
    Envelope, EnvelopeState, PropagationStore, access, routing, schedule, service,
};
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use mush_sim::relay::{ClassPolicy, LinkState, RelayPair, RelayRegistry};
use serde::Deserialize;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::client_sync::{check_keyframe_size, decode_closed_params, resolve_actor_venue};
use crate::port::coop::{name_of, port_name};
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

fn org_name(w: &World, id: OrgId) -> String {
    w.module_state::<OrgStore>()
        .and_then(|s| s.state().org(id))
        .map_or_else(|| format!("org:{}", id.0), |o| o.name.to_string())
}

fn build_relay_pair_json(
    w: &World,
    actor: ObjId,
    registry: &RelayRegistry,
    service_state: Option<&service::State>,
    rep: Option<mush_core::RelayRepresentation>,
    pair_id: &CanonicalId,
    pair: &RelayPair,
) -> Value {
    let now_ic = w.world_ic_now().at;
    let (sched_rev, sched) =
        schedule::current(service_state, pair_id, pair.capacity_units_per_ic_second);
    let endpoints: Vec<Value> = pair
        .halves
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
        .collect();

    json!({
        "id": pair_id.as_str(),
        "state": link_state_label(pair.state()),
        "class_policy": class_policy_label(pair.class_policy),
        "is_public": access::public(w, pair_id),
        "can_use": access::can_use(w, pair_id, actor, rep),
        "capacity_units_per_ic_second": pair.capacity_units_per_ic_second,
        "endpoints": endpoints,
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

fn build_relays_section(w: &World, actor: ObjId) -> Value {
    let rep = access::selected(w, actor).ok().flatten();
    let prop_store = w.module_state::<PropagationStore>();
    let service_state = prop_store.and_then(|s| s.relay_transport().service.as_ref());

    let mut pairs_json = Vec::new();
    let mut revision = 0_u64;
    if let Some(registry) = routing::registry(w) {
        revision = registry.revision;
        for (pair_id, pair) in &registry.pairs {
            // Existence-hiding: private relay links that `actor` cannot discover
            // are strictly omitted.
            if !access::discoverable(w, actor, pair_id) {
                continue;
            }
            pairs_json.push(build_relay_pair_json(
                w,
                actor,
                registry,
                service_state,
                rep,
                pair_id,
                pair,
            ));
        }
    }

    // Actor's own private carriage grants (never disclose other principals' grants).
    let actor_principals = access::principals(w, actor, rep)
        .unwrap_or_else(|| vec![service::Principal::Object(actor)]);
    let mut grants_json = Vec::new();
    if let Some(st) = service_state {
        for g in &st.access.grants {
            if !actor_principals.contains(&g.principal) {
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
        "registry_revision": revision,
        "representation": rep_json,
        "pairs": pairs_json,
        "private_grants": grants_json,
    })
}

/// Project one envelope for `actor` while strictly honoring light-speed causality.
///
/// - Recipients never see `Queued` or `Transmitted` envelopes before delivery.
/// - Issuers see `Delivered` as `"transmitted"` until `Acknowledged` arrives.
fn project_envelope_for_actor(
    w: &World,
    actor: ObjId,
    env: &Envelope,
    include_terminal: bool,
) -> Option<Value> {
    let is_issuer = env.issuer() == actor;
    let is_recipient = env.recipient() == actor;
    if !is_issuer && !is_recipient {
        return None;
    }

    let state = env.state();
    // Exclude internal ACK transport envelopes from issuer-side outbound lists;
    // recipients only see delivered envelopes.
    if env.ack_of().is_some() {
        return None;
    }

    let (direction, visible_state, is_terminal) = if is_recipient && !is_issuer {
        match state {
            EnvelopeState::Delivered => ("incoming", "delivered", false),
            EnvelopeState::Acknowledged => ("incoming", "acknowledged", true),
            // Causality gate: recipient cannot learn of in-flight, queued, or
            // expired/superseded envelopes before delivery.
            EnvelopeState::Queued
            | EnvelopeState::Transmitted
            | EnvelopeState::Expired
            | EnvelopeState::Superseded => return None,
        }
    } else {
        match state {
            EnvelopeState::Queued => ("outgoing", "queued", false),
            // Causality gate (Q4A): issuer sees `transmitted` until ACK arrives.
            EnvelopeState::Transmitted | EnvelopeState::Delivered => {
                ("outgoing", "transmitted", false)
            }
            EnvelopeState::Acknowledged => ("outgoing", "acknowledged", true),
            EnvelopeState::Expired => ("outgoing", "expired", true),
            EnvelopeState::Superseded => ("outgoing", "superseded", true),
        }
    };

    if is_terminal && !include_terminal {
        return None;
    }

    Some(json!({
        "id": env.id(),
        "direction": direction,
        "state": visible_state,
        "issuer_id": env.issuer().to_string(),
        "issuer_name": name_of(w, env.issuer()),
        "recipient_id": env.recipient().to_string(),
        "recipient_name": name_of(w, env.recipient()),
        "revision": env.revision(),
        "issued_at": env.issued().at,
        "advanced_at": env.advanced().at,
        "is_terminal": is_terminal,
    }))
}

fn build_envelopes_json(w: &World, actor: ObjId, include_terminal: bool) -> Vec<Value> {
    let Some(prop) = w.module_state::<PropagationStore>() else {
        return Vec::new();
    };
    let mut rows: Vec<(u64, Value)> = prop
        .envelopes()
        .filter_map(|env| {
            project_envelope_for_actor(w, actor, env, include_terminal).map(|v| (env.id(), v))
        })
        .collect();
    rows.sort_by_key(|(id, _)| std::cmp::Reverse(*id));
    rows.into_iter()
        .take(MAX_ENVELOPES)
        .map(|(_, v)| v)
        .collect()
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
                "to_faction_id": e.to.0,
                "to_faction_name": target_name,
                "visibility": e.visibility.label(),
            })
        })
        .collect();

    json!({
        "id": f.id.0,
        "name": f.name.as_str(),
        "aliases": f.aliases.iter().map(SmolStr::as_str).collect::<Vec<_>>(),
        "charter": f.charter.as_str(),
        "org_id": f.org.map(|o| o.0),
        "is_member": state.is_member(actor, f.id),
        "standing": standing,
        "edges": edges,
    })
}

fn build_membership_json(state: &FactionState, actor: ObjId, m: &FactionMembership) -> Value {
    let faction_name = state
        .factions
        .get(&m.faction)
        .map_or("unknown", |f| f.name.as_str());
    json!({
        "faction_id": m.faction.0,
        "faction_name": faction_name,
        "title": m.title.as_str(),
        "level": m.level,
        "visibility": m.visibility.label(),
        "since": m.since,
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
                    "faction_id": cf.id.0,
                    "faction_name": cf.name.as_str(),
                })
            })
        })
        .collect();
    Some(json!({
        "faction_id": holder.id.0,
        "faction_name": holder.name.as_str(),
        "kind": rec.kind.label(),
        "strength": rec.strength,
        "visibility": rec.visibility.label(),
        "since_ic": rec.since_ic,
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

fn side_visible_and_label(
    w: &World,
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    side: StanceSide,
) -> Option<(String, String)> {
    match side {
        StanceSide::Faction(fid) => {
            let f = state.factions.get(&fid)?;
            state
                .faction_listed(actor, is_staff, f)
                .then(|| (side.key_word(), f.name.to_string()))
        }
        StanceSide::Org(oid) => {
            let org_store = w.module_state::<OrgStore>()?;
            let orgs = org_store.state();
            let org = orgs.org(oid)?;
            let is_member = orgs.membership(oid, actor).is_some();
            if org.hidden && !is_staff && !is_member {
                return None;
            }
            Some((side.key_word(), org.name.to_string()))
        }
    }
}

fn build_stance_json(
    w: &World,
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
    row: &StanceRow,
) -> Option<Value> {
    let (from_key, from_name) = side_visible_and_label(w, state, actor, is_staff, row.from)?;
    let (to_key, to_name) = side_visible_and_label(w, state, actor, is_staff, row.to)?;
    Some(json!({
        "from": from_key,
        "from_name": from_name,
        "to": to_key,
        "to_name": to_name,
        "stance": stance_label(row.stance),
        "mutual_allied": state.mutually_allied(row.from, row.to),
        "at": row.at,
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
    let is_staff = perm::has_role(w, actor, Role::Royalty);
    let (venue, aboard_docked_port) = resolve_actor_venue(w, actor);
    let venue_port_label = venue
        .as_ref()
        .and_then(|v| port_of_venue(w, v))
        .map(|(def, _)| port_name(def));

    let relays_json = build_relays_section(w, actor);
    let include_terminal = params.include_terminal_envelopes.unwrap_or(false);
    let envelopes_json = build_envelopes_json(w, actor, include_terminal);

    let (factions_json, my_memberships_json, regions_json, stances_json) =
        if let Some(fstate) = w.module_state::<FactionState>() {
            let factions: Vec<Value> = fstate
                .factions
                .values()
                .filter(|f| params.faction_id.is_none_or(|wanted| f.id.0 == wanted))
                .filter(|f| fstate.faction_listed(actor, is_staff, f))
                .take(MAX_FACTIONS)
                .map(|f| build_faction_json(w, fstate, actor, is_staff, f))
                .collect();

            let memberships: Vec<Value> = fstate
                .memberships_of(actor)
                .map(|m| build_membership_json(fstate, actor, m))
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
        "factions": factions_json,
        "my_memberships": my_memberships_json,
        "regions": regions_json,
        "stances": stances_json,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::{Flags, ObjKind};
    use mush_faction::{
        ControlKind, EdgeKind, FactionEdge, FactionId, FactionModule, RegionId, Visibility,
    };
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
                        "faction_id": 1,
                        "region_id": 1
                    })
                )
                .is_ok()
        );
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
            let projected = build_relay_pair_json(w, alice, &reg, None, None, &pub_id, pub_pair);
            check_eq!(projected["id"], json!("public_trunk"));
            check_eq!(projected["state"], json!("live"));
            check_eq!(projected["class_policy"], json!("exchange"));
            check_eq!(projected["endpoints"].as_array().map(Vec::len), Some(2));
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
}
