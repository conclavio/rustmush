//! The `relays` section of `port.network`: links, their schedules, and whom the reader speaks for.

use mush_core::{CanonicalId, ObjId, RelayRepresentation, TransportRefusal, World};
use mush_org::{OrgId, OrgStore, PrincipalId};
use mush_propagation::{PropagationStore, access, routing, schedule, service};
use mush_sim::relay::{ClassPolicy, LinkState, RelayPair, RelayRegistry};
use serde_json::{Value, json};

use crate::port_feed_wire::{NO_CAP, capped, merged, principal_json};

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

pub(super) fn build_relays_section(w: &World, actor: ObjId, is_staff: bool) -> Value {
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

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeMap;

    use mush_core::ObjKind;
    use mush_sim::relay::{RelayHalf, RelayNode};

    use crate::port_network_feed::tests::{TestResult, enabled_world};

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
}
