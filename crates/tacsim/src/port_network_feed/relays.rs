//! The `relays` section of `port.network`: links, their schedules, and whom the reader speaks for.

use mush_core::{CanonicalId, ObjId, RelayRepresentation, TransportRefusal, World};
use mush_economy::Amount;
use mush_org::{OrgId, OrgStore, PrincipalId};
use mush_propagation::{PropagationStore, access, routing, schedule, service};
use mush_sim::relay::{ClassPolicy, LinkState, RelayPair, RelayRegistry};
use serde_json::{Value, json};

use crate::port::board::money;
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

/// What the Exchange takes for one unit of one copy in each paid class, as the `+relay` board prints
/// it to everybody. Null where nothing is sold.
fn build_tariff_json(w: &World) -> Option<Value> {
    let market = mush_propagation::commerce::current(w)?;
    let price = |minor| money(w, Amount::from_minor(minor));
    let tariff = &market.tariff;
    Some(json!({
        "standard_minor": tariff.standard_minor,
        "standard_text": price(tariff.standard_minor),
        "priority_minor": tariff.priority_minor,
        "priority_text": price(tariff.priority_minor),
        "unit_bytes": routing::BYTES_PER_UNIT,
        // The board says that nothing can be bought before the Exchange has its capital.
        "is_on_sale": market.capital_transaction.is_some(),
    }))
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
        "tariff": registry.and_then(|_| build_tariff_json(w)),
        "pairs": capped(pairs_json, NO_CAP, |row| row),
        "private_grants": capped(grants_json, NO_CAP, |row| row),
    })
}
