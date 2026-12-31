//! The `unit_grants` section of `port.fleet`: who may use whose vehicles, as `@unitgrant/list` tells the
//! two sides of each grant, and what the reader may lend now.
//!
//! All grants are one record, so a change does not say whose it is, and nothing here is counted.

use std::cmp::Reverse;

use mush_core::{HookReadContext, ObjId, World};
use mush_economy::{AssetLifecycle, EconomyStore};
use mush_org::PrincipalId;
use mush_org::unit_authority::reader::{
    UnitAuthorityRequest, UnitAuthorityResponse, UnitLoanOffer,
};
use mush_org::unit_authority::{
    REQUEST_REFUSED, RecoveryPolicy, UnitCapability, UnitGrant, UnitGrantStatus, UnitGrantee,
    UnitScope,
};
use serde_json::{Value, json};

use crate::port::bay_work::is_rig;
use crate::port::coop::name_of;
use crate::port::equipment::reader;
use crate::port::ship::hull_view;
use crate::port_feed_wire::{NO_CAP, capped, marked, merged, principal_json};

fn unit_json(w: &World, unit: ObjId) -> Value {
    json!({ "unit_id": unit.to_string(), "unit_name": name_of(w, unit) })
}

fn is_expired(w: &World, grant: &UnitGrant) -> bool {
    grant.valid_until.is_some_and(|end| w.now() >= end)
}

/// One grant that the reader gave or got. `can_revoke` is the answer of `@unitgrant/revoke`.
fn grant_json(w: &World, grant: &UnitGrant, can_revoke: bool) -> Value {
    let units = |units: &std::collections::BTreeSet<ObjId>| -> Vec<Value> {
        units.iter().map(|unit| unit_json(w, *unit)).collect()
    };
    let (named, every_unit_of, except) = match &grant.scope {
        UnitScope::Units { units: named } => (Some(units(named)), None, None),
        UnitScope::OrganizationControlled {
            organization,
            excluded,
            ..
        } => {
            let organization = principal_json(w, &PrincipalId::Organization(*organization));
            (None, Some(organization), Some(units(excluded)))
        }
    };
    let given_to = match &grant.grantee {
        UnitGrantee::Character(who) => principal_json(w, &PrincipalId::Object(*who)),
        UnitGrantee::Organization { organization, .. } => {
            principal_json(w, &PrincipalId::Organization(*organization))
        }
        UnitGrantee::CurrentLeader(mission) => {
            json!({ "kind": "mission_leader", "id": mission.mission, "name": null })
        }
    };
    json!({
        "grant_id": grant.id.0,
        "capability": grant.capability.as_str(),
        "units": named,
        "every_unit_of": every_unit_of,
        "except_units": except,
        "given_by": principal_json(w, &PrincipalId::Object(grant.grantor)),
        "given_to": given_to,
        "until_utc": grant.valid_until,
        "is_expired": is_expired(w, grant),
        "is_delegable": grant.delegable,
        "is_return_only": grant.recovery == RecoveryPolicy::ReturnOnly,
        "can_revoke": can_revoke,
        "revoke_blocked_text": (!can_revoke).then_some(REQUEST_REFUSED),
    })
}

/// What the reader may lend of one unit. Nothing in the game reads the right to transfer or abandon a
/// title, so it is not offered.
fn loan_json(w: &World, mut offer: UnitLoanOffer) -> Option<Value> {
    offer
        .capabilities
        .retain(|capability| *capability != UnitCapability::TransferAbandonTitle);
    let words = offer
        .capabilities
        .iter()
        .map(|capability| capability.as_str());
    let more = json!({
        "capabilities": words.collect::<Vec<_>>(),
        "parent_id": offer.parent.map(|id| id.0),
    });
    (!offer.capabilities.is_empty()).then(|| merged(unit_json(w, offer.unit), more))
}

/// The ships and rigs that the reader holds the title of.
fn titled_units(w: &World, actor: ObjId) -> Vec<ObjId> {
    let Some(economy) = w.module_state::<EconomyStore>() else {
        return Vec::new();
    };
    let owner = PrincipalId::Object(actor);
    let titles = economy.snapshot().assets_of(&owner);
    titles
        .filter(|asset| asset.lifecycle == AssetLifecycle::Active)
        .map(|asset| asset.object)
        .filter(|unit| hull_view(w, *unit).is_some() || is_rig(w, *unit))
        .collect()
}

/// The grants that the reader gave or got and that nobody took back, those in force first and the
/// newest first, and `can_lend`. Without a record that reads there is neither.
pub(super) fn build_unit_grants_section(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
) -> Value {
    let titles = titled_units(w, actor);
    let desk = ctx.zip(reader(w).ok()).and_then(|(ctx, reader)| {
        ctx.read_owner(&reader, UnitAuthorityRequest::Desk { titles })
            .inspect_err(|error| {
                tracing::warn!(%error, "tacsim: the unit grants cannot be read");
            })
            .ok()
    });
    let Some(UnitAuthorityResponse::Desk { mut grants, loans }) = desk else {
        let none = marked(capped(Vec::<Value>::new(), NO_CAP, |row| row), true);
        return merged(none, json!({ "can_lend": null }));
    };
    grants.retain(|(grant, _)| grant.status == UnitGrantStatus::Active);
    grants.sort_by_key(|(grant, _)| (is_expired(w, grant), Reverse(grant.id)));
    let rows = capped(grants, NO_CAP, |(grant, can_revoke)| {
        grant_json(w, &grant, can_revoke)
    });
    let loans: Vec<Value> = loans
        .into_iter()
        .filter_map(|offer| loan_json(w, offer))
        .collect();
    let can_lend = capped(loans, NO_CAP, |row| row);
    merged(marked(rows, false), json!({ "can_lend": can_lend }))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port_feed_wire::test_rig::{name_faults, rows, wired_world};
    use crate::port_fleet_feed::tests::TestResult;
    use mush_org::unit_authority::{MissionBinding, UnitGrantId, UnitGrantParent};
    use mush_org::{OrgId, OrgScopeId, ScopeSelector};

    /// **The grants that only `@unitgrant/json` makes** have no person or no list of units to name, and
    /// say so.
    #[test]
    fn a_grant_to_no_person_or_over_no_named_unit_says_so() -> TestResult {
        let tw = wired_world();
        let organization = OrgId(7);
        let grant = |grantee, scope| UnitGrant {
            id: UnitGrantId(3),
            revision: 1,
            grantor: ObjId(1),
            grantee,
            capability: UnitCapability::CommandAssignedAi,
            scope,
            valid_from: Some(0),
            valid_until: None,
            delegable: false,
            recovery: RecoveryPolicy::None,
            parent: UnitGrantParent::UnitGrant { id: UnitGrantId(1) },
            status: UnitGrantStatus::Active,
        };
        let organizations = json!({ "kind": "organization", "id": 7, "name": "organization 7" });
        let over_all = grant(
            UnitGrantee::Organization {
                organization,
                scope: OrgScopeId(2),
            },
            UnitScope::OrganizationControlled {
                organization,
                scope: ScopeSelector::Exact(OrgScopeId(2)),
                excluded: [ObjId(1)].into(),
            },
        );
        let row = grant_json(tw.world(), &over_all, true);
        check_eq!(name_faults(&row), Vec::<String>::new());
        check_eq!(row["given_to"], organizations);
        check_eq!(row["units"], Value::Null);
        check_eq!(row["every_unit_of"], organizations);
        check_eq!(row["except_units"][0]["unit_id"], json!("#1"));
        check_eq!(
            (&row["until_utc"], &row["is_expired"]),
            (&Value::Null, &json!(false))
        );

        let mission = MissionBinding {
            mission: 12,
            detachment: 12,
            roster_revision: 1,
            accepted_roster_hash: [0; 32],
        };
        let units = UnitScope::Units {
            units: [ObjId(1)].into(),
        };
        let row = grant_json(
            tw.world(),
            &grant(UnitGrantee::CurrentLeader(mission), units),
            true,
        );
        check_eq!(
            row["given_to"],
            json!({ "kind": "mission_leader", "id": 12, "name": null })
        );
        check_eq!(row["units"][0]["unit_id"], json!("#1"));
        check_eq!(row["every_unit_of"], Value::Null);
        Ok(())
    }

    /// **B-552**: when the record of all grants cannot be asked, the list says so, and nothing is said of
    /// what can be lent.
    #[test]
    fn grants_that_cannot_be_read_are_marked() -> TestResult {
        let tw = wired_world();
        let section = build_unit_grants_section(None, tw.world(), ObjId(1));
        check_eq!(rows(&section)?.len(), 0);
        check_eq!(section["record_unreadable"], json!(true));
        check_eq!(section["can_lend"], Value::Null);
        Ok(())
    }
}
