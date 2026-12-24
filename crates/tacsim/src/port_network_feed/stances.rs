//! The `stances` section of `port.network`.

use mush_core::{ObjId, World};
use mush_faction::{FactionState, Stance, StanceRow, StanceSide, side_listed, side_name};
use serde_json::{Value, json};

use crate::port_feed_wire::{capped, is_active_member};

/// Maximum stance rows returned in one frame.
pub(super) const MAX_STANCES: usize = 128;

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

/// The listed stances, those of the reader's own factions and organizations first.
pub(super) fn build_stances_json(
    w: &World,
    state: &FactionState,
    actor: ObjId,
    is_staff: bool,
) -> Value {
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

#[cfg(test)]
mod tests {
    use super::*;
    use mush_faction::{Faction, FactionId};
    use mush_org::OrgStore;
    use smol_str::SmolStr;

    use crate::port_network_feed::build_port_network_frame;
    use crate::port_network_feed::tests::{TestResult, enabled_world, every};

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
            let frame = build_port_network_frame(None, &tw.engine().world, alice, &every());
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
}
