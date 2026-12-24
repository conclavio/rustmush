//! The owner-attributed read path. No World mirror of grant authority exists.
use std::sync::Arc;

use mush_core::mechanics::{DefinitionDescriptor, DefinitionId, DefinitionKind};
use mush_core::read_service::{OwnerReadContext, OwnerReadError, OwnerReadService};
use mush_core::{ModError, ObjId, StateFamilyHandle, World};
use serde::{Deserialize, Serialize};
use serde_json::json;

use super::families::UnitGrantRegistry;
use super::record::*;
use super::resolve::{authorize_unit, prove_unit_grant, validate_unit_grant};
use super::runtime::{PendingIntent, UnitAuthorityWorldFacts};
use crate::wiring::WorldPredicates;
use crate::{OrgStore, PrincipalId};

/// Public selections only. The issuer, identity, status and creation time come
/// from the authenticated command/coordinator, never these fields.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct UnitGrantDraft {
    pub grantee: UnitGrantee,
    pub capability: UnitCapability,
    pub scope: UnitScope,
    #[serde(deserialize_with = "required_option")]
    pub valid_until: Option<i64>,
    pub delegable: bool,
    pub recovery: RecoveryPolicy,
    #[serde(deserialize_with = "required_option")]
    pub parent: Option<UnitGrantParent>,
}

fn required_option<'de, D: serde::Deserializer<'de>, T: Deserialize<'de>>(
    d: D,
) -> Result<Option<T>, D::Error> {
    Option::<T>::deserialize(d)
}

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub enum UnitGrantMutation {
    Issue(UnitGrantDraft),
    /// One bounded lending agreement, committed wholly in the same registry.
    IssueMany(Vec<UnitGrantDraft>),
    Revoke {
        grant: UnitGrantId,
    },
}

#[derive(Clone, Debug, Serialize)]
pub enum UnitAuthorityRequest {
    Authorize {
        unit: ObjId,
        capability: UnitCapability,
        delegate: bool,
        mission: Option<MissionCommand>,
    },
    /// Advisory crew check for a deployment principal. The authenticated caller
    /// must currently be allowed to deploy this unit before learning whether
    /// the named operator may crew it. This never grants either right.
    CrewUse {
        unit: ObjId,
        operator: ObjId,
    },
    /// Bounded owner-attributed field-host observation, never a portable permit.
    /// Actual command admission still needs current unit-use revision guards.
    CommandAvailability {
        crew: Vec<(ObjId, ObjId)>,
    },
    /// Mission-owner observations are accepted only from the registered IC
    /// host. Its source transaction separately fences the actual accepted
    /// roster, eligibility and current term; Org still resolves every grant.
    MissionCommands {
        mission: MissionFacts,
        crew: Vec<(ObjId, ObjId)>,
    },
    List {
        after: u64,
    },
    /// All that a desk of the caller's own grants shows, in one read: every row of [`Self::List`], which
    /// of them the caller may revoke, and what the caller may lend now. `titles` are the units that may
    /// be theirs by title. Whether they are is asked here.
    Desk {
        titles: Vec<ObjId>,
    },
    /// Advisory proposal for a named lender, as opposed to caller authority.
    /// Registered hosts may inspect their actual NPC's proposed loan. This read
    /// writes nothing and confers no permit. Private Prepare and source admission
    /// still re-evaluate as the actual authoritative submission actor.
    Plan {
        grantor: ObjId,
        mutation: UnitGrantMutation,
    },
    /// Used only by Org's own mutation provider and checked against its current
    /// pending input. The result is a proposal, not a portable authority token.
    Prepare(PendingIntent),
}

#[derive(Clone, Debug, Serialize)]
pub enum UnitAuthorityResponse {
    Planned(PendingIntent),
    Authority {
        allowed: bool,
    },
    CommandAvailability {
        allowed: Vec<bool>,
        operate: Vec<bool>,
    },
    MissionCommands(Vec<super::mission::MissionAuthority>),
    Grants {
        grants: Vec<UnitGrant>,
        more: bool,
    },
    Desk {
        /// Each with whether the caller may revoke it.
        grants: Vec<(UnitGrant, bool)>,
        loans: Vec<UnitLoanOffer>,
    },
    Prepared {
        registry_revision: u64,
        grant: UnitGrant,
    },
}

/// What somebody may lend of one unit now, by `@unitgrant/issue`. Whether the person who gets it can
/// take it is checked when it is asked for.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct UnitLoanOffer {
    pub unit: ObjId,
    pub capabilities: Vec<UnitCapability>,
    /// The grant that the loan rests on, or none for a unit that is theirs by title.
    pub parent: Option<UnitGrantId>,
}

pub struct UnitAuthorityReader {
    pub(crate) registry: StateFamilyHandle<(), UnitGrantRegistry>,
    pub(crate) facts: Arc<dyn UnitAuthorityWorldFacts>,
}

pub fn definition_descriptor() -> Result<DefinitionDescriptor, ModError> {
    DefinitionDescriptor::new(
        DefinitionKind::new("owner_read").map_err(|e| ModError::msg(e.to_string()))?,
        DefinitionId::new("unit_authority").map_err(|e| ModError::msg(e.to_string()))?, 1,
        json!({"format":1,"purpose":"unit_authority","actor":"authenticated", "family":super::families::FAMILY}),
    ).map_err(|e| ModError::msg(e.to_string()))
}

/// **The world-readable half of unit authority** (doc 36 cut GC.8b, Q-36-33): whether
/// `actor` may exercise `capability` on `unit` by its title or by the organization path (a
/// grant or a role grant of the capability word on the org that holds the title). The
/// per-unit grant registry is owner-held and is not read here, so a caller with only a
/// `&World` (an audited prepare's live check) answers for title and org grants alone;
/// [`UnitAuthorityRequest::Authorize`] through the owner read answers for both.
#[must_use]
pub fn authorize_in_world(
    world: &World,
    facts: &dyn UnitAuthorityFacts,
    actor: ObjId,
    unit: ObjId,
    capability: UnitCapability,
) -> bool {
    let Some(store) = world.module_state::<OrgStore>() else {
        return false;
    };
    let predicates = WorldPredicates {
        w: world,
        providers: store.providers(),
    };
    authorize_unit(
        store.state(),
        &std::collections::BTreeMap::new(),
        facts,
        &predicates,
        &UnitAuthRequest {
            actor,
            unit,
            action: UnitAction::Exercise(capability),
            now: world.now(),
            mission: None,
        },
    )
    .is_allow()
}

/// The grant that `draft` of `actor` asks for, with the parent that it does not name.
fn proposed(
    working: &UnitGrantRegistry,
    facts: &dyn UnitAuthorityFacts,
    actor: ObjId,
    created_at: i64,
    draft: &UnitGrantDraft,
) -> Result<UnitGrant, OwnerReadError> {
    let parent = match &draft.parent {
        Some(parent) => parent.clone(),
        None => {
            let UnitScope::Units { units } = &draft.scope else {
                return Err(OwnerReadError::Refused);
            };
            if units.len() != 1 {
                return Err(OwnerReadError::Refused);
            }
            let unit = *units.first().ok_or(OwnerReadError::Refused)?;
            let asset = facts.asset(unit).ok_or(OwnerReadError::Refused)?;
            if !asset.active || asset.unit != unit || asset.owner != PrincipalId::Object(actor) {
                return Err(OwnerReadError::Refused);
            }
            UnitGrantParent::PersonalTitle {
                unit,
                owner: actor,
                lineage: asset.lineage,
            }
        }
    };
    let inherited_until = match &parent {
        UnitGrantParent::UnitGrant { id } => working.grants.get(id).and_then(|g| g.valid_until),
        _ => None,
    };
    Ok(UnitGrant {
        id: UnitGrantId(working.next_id),
        revision: 1,
        grantor: actor,
        grantee: draft.grantee.clone(),
        capability: draft.capability,
        scope: draft.scope.clone(),
        valid_from: Some(created_at),
        valid_until: draft.valid_until.or(inherited_until),
        delegable: draft.delegable,
        recovery: draft.recovery,
        parent,
        status: UnitGrantStatus::Active,
    })
}

/// The row of `grant` once `actor` has taken it back.
fn revoked(
    registry: &UnitGrantRegistry,
    actor: ObjId,
    grant: UnitGrantId,
) -> Result<UnitGrant, OwnerReadError> {
    let mut row = registry
        .grants
        .get(&grant)
        .cloned()
        .ok_or(OwnerReadError::Refused)?;
    if row.grantor != actor || row.status != UnitGrantStatus::Active {
        return Err(OwnerReadError::Refused);
    }
    row.revision = row.revision.checked_add(1).ok_or(OwnerReadError::Limit)?;
    row.status = UnitGrantStatus::Revoked;
    Ok(row)
}

/// Whether `grant` is `actor`'s to read: they gave it, or it was given to them.
fn is_party(grant: &UnitGrant, actor: ObjId) -> bool {
    grant.grantor == actor || grant.grantee == UnitGrantee::Character(actor)
}

/// **What `actor` may lend now**: of `titles` what is theirs, then what a grant to them lets them pass
/// on, by its number. Each is asked as `@unitgrant/issue` asks it, for themselves in the place of the
/// one who would get it. A grant over whatever an organization controls names no unit, so it is not
/// here.
fn lendable(
    world: &World,
    store: &OrgStore,
    facts: &dyn UnitAuthorityFacts,
    registry: &UnitGrantRegistry,
    actor: ObjId,
    titles: Vec<ObjId>,
) -> Vec<UnitLoanOffer> {
    let now = world.now();
    let predicates = WorldPredicates {
        w: world,
        providers: store.providers(),
    };
    let working = registry.pruned_for_facts(now, facts);
    // Asked once, with the first: the next would take as much room.
    let mut has_room = None;
    let mut may_lend = |unit, capability, parent: Option<UnitGrantId>| {
        let draft = UnitGrantDraft {
            grantee: UnitGrantee::Character(actor),
            capability,
            scope: UnitScope::Units {
                units: [unit].into(),
            },
            valid_until: None,
            delegable: false,
            recovery: RecoveryPolicy::None,
            parent: parent.map(|id| UnitGrantParent::UnitGrant { id }),
        };
        proposed(&working, facts, actor, now, &draft).is_ok_and(|grant| {
            prove_unit_grant(
                store.state(),
                &working.grants,
                facts,
                &predicates,
                &grant,
                now,
            )
            .is_ok()
                && *has_room.get_or_insert_with(|| working.with_grant(grant).is_ok())
        })
    };
    let mut offers = Vec::new();
    for unit in titles {
        // A title is asked once for all: nothing about it depends on the capability.
        if may_lend(unit, UnitCapability::OperateCrew, None) {
            offers.push(UnitLoanOffer {
                unit,
                capabilities: UnitCapability::ALL.to_vec(),
                parent: None,
            });
        }
    }
    for grant in working.grants.values() {
        if let UnitScope::Units { units } = &grant.scope
            && grant.grantee == UnitGrantee::Character(actor)
        {
            let own = units.iter().copied();
            let own = own.filter(|unit| may_lend(*unit, grant.capability, Some(grant.id)));
            offers.extend(own.map(|unit| UnitLoanOffer {
                unit,
                capabilities: vec![grant.capability],
                parent: Some(grant.id),
            }));
        }
    }
    offers
}

pub(crate) fn evaluate(
    world: &World,
    factory: &dyn UnitAuthorityWorldFacts,
    registry: &UnitGrantRegistry,
    actor: ObjId,
    intent: &PendingIntent,
) -> Result<UnitGrant, OwnerReadError> {
    registry.validate().map_err(|_| OwnerReadError::Integrity)?;
    if intent.registry_revision != registry.revision || !intent.is_current(world.now()) {
        return Err(OwnerReadError::Refused);
    }
    let store = world
        .module_state::<OrgStore>()
        .ok_or(OwnerReadError::Unavailable)?;
    let facts = factory.facts(world);
    if !facts.principal_exists(actor) {
        return Err(OwnerReadError::Refused);
    }
    let predicates = WorldPredicates {
        w: world,
        providers: store.providers(),
    };
    match &intent.mutation {
        UnitGrantMutation::IssueMany(_) => evaluate_all(world, factory, registry, actor, intent)?
            .into_iter()
            .next()
            .ok_or(OwnerReadError::Refused),
        UnitGrantMutation::Issue(draft) => {
            let working = registry.pruned_for_facts(world.now(), facts.as_ref());
            let grant = proposed(&working, facts.as_ref(), actor, intent.created_at, draft)?;
            let validate = if matches!(grant.grantee, UnitGrantee::CurrentLeader(_)) {
                super::resolve::validate_mission_declaration
            } else {
                validate_unit_grant
            };
            validate(
                store.state(),
                &working.grants,
                facts.as_ref(),
                &predicates,
                &grant,
                world.now(),
            )
            .map_err(|_| OwnerReadError::Refused)?;
            working
                .with_grant(grant.clone())
                .map_err(|_| OwnerReadError::Limit)?;
            Ok(grant)
        }
        UnitGrantMutation::Revoke { grant } => {
            let row = revoked(registry, actor, *grant)?;
            registry
                .with_grant(row.clone())
                .map_err(|_| OwnerReadError::Limit)?;
            Ok(row)
        }
    }
}

pub(crate) fn evaluate_all(
    world: &World,
    factory: &dyn UnitAuthorityWorldFacts,
    registry: &UnitGrantRegistry,
    actor: ObjId,
    intent: &PendingIntent,
) -> Result<Vec<UnitGrant>, OwnerReadError> {
    let UnitGrantMutation::IssueMany(drafts) = &intent.mutation else {
        return evaluate(world, factory, registry, actor, intent).map(|g| vec![g]);
    };
    if drafts.is_empty()
        || drafts.len() > 6
        || intent.registry_revision != registry.revision
        || !intent.is_current(world.now())
    {
        return Err(OwnerReadError::Refused);
    }
    let facts = factory.facts(world);
    let mut working = registry.pruned_for_facts(world.now(), facts.as_ref());
    let mut grants = Vec::with_capacity(drafts.len());
    for draft in drafts {
        let next = PendingIntent {
            created_at: intent.created_at,
            registry_revision: working.revision,
            mutation: UnitGrantMutation::Issue(draft.clone()),
        };
        let grant = evaluate(world, factory, &working, actor, &next)?;
        working = working
            .with_grant(grant.clone())
            .map_err(|_| OwnerReadError::Limit)?;
        grants.push(grant);
    }
    Ok(grants)
}

impl OwnerReadService for UnitAuthorityReader {
    type State = OrgStore;
    type Request = UnitAuthorityRequest;
    type Output = UnitAuthorityResponse;
    fn read(
        &self,
        store: &OrgStore,
        ctx: &OwnerReadContext<'_>,
        request: Self::Request,
    ) -> Result<Self::Output, OwnerReadError> {
        let registry = ctx
            .action_state(&self.registry, &())?
            .cloned()
            .unwrap_or_default();
        registry.validate().map_err(|_| OwnerReadError::Integrity)?;
        match request {
            UnitAuthorityRequest::Plan { grantor, mutation } => {
                let intent = PendingIntent {
                    created_at: ctx.world().now(),
                    registry_revision: registry.revision,
                    mutation,
                };
                if serde_json::to_vec(&intent)
                    .map_err(|_| OwnerReadError::Refused)?
                    .len()
                    > super::runtime::MAX_INTENT_BYTES
                {
                    return Err(OwnerReadError::Limit);
                }
                evaluate(
                    ctx.world(),
                    self.facts.as_ref(),
                    &registry,
                    grantor,
                    &intent,
                )?;
                Ok(UnitAuthorityResponse::Planned(intent))
            }
            UnitAuthorityRequest::Authorize {
                unit,
                capability,
                delegate,
                mission,
            } => {
                let facts = self.facts.facts(ctx.world());
                let predicates = WorldPredicates {
                    w: ctx.world(),
                    providers: store.providers(),
                };
                let request = UnitAuthRequest {
                    actor: ctx.actor(),
                    unit,
                    action: if delegate {
                        UnitAction::Delegate(capability)
                    } else {
                        UnitAction::Exercise(capability)
                    },
                    now: ctx.world().now(),
                    mission,
                };
                let allowed = authorize_unit(
                    store.state(),
                    &registry.grants,
                    facts.as_ref(),
                    &predicates,
                    &request,
                )
                .is_allow();
                Ok(UnitAuthorityResponse::Authority { allowed })
            }
            UnitAuthorityRequest::CommandAvailability { crew } => {
                if ctx.requester().as_str() != "tacsim"
                    || crew.len() > 6
                    || crew
                        .iter()
                        .any(|(unit, operator)| unit.0 == 0 || operator.0 == 0)
                {
                    return Err(OwnerReadError::Refused);
                }
                let facts = self.facts.facts(ctx.world());
                let predicates = WorldPredicates {
                    w: ctx.world(),
                    providers: store.providers(),
                };
                let decision = |unit, actor, capability| {
                    authorize_unit(
                        store.state(),
                        &registry.grants,
                        facts.as_ref(),
                        &predicates,
                        &UnitAuthRequest {
                            actor,
                            unit,
                            action: UnitAction::Exercise(capability),
                            now: ctx.world().now(),
                            mission: None,
                        },
                    )
                    .is_allow()
                };
                let allowed = crew
                    .iter()
                    .map(|(u, a)| decision(*u, *a, UnitCapability::CommandAssignedAi))
                    .collect();
                let operate = crew
                    .iter()
                    .map(|(u, a)| decision(*u, *a, UnitCapability::OperateCrew))
                    .collect();
                Ok(UnitAuthorityResponse::CommandAvailability { allowed, operate })
            }
            UnitAuthorityRequest::MissionCommands { mission, crew } => {
                if ctx.requester().as_str() != "tacsim" {
                    return Err(OwnerReadError::Authority);
                }
                super::mission::commands(
                    ctx.world(),
                    store,
                    self.facts.as_ref(),
                    &registry,
                    &mission,
                    &crew,
                )
                .map(UnitAuthorityResponse::MissionCommands)
            }
            UnitAuthorityRequest::CrewUse { unit, operator } => {
                let facts = self.facts.facts(ctx.world());
                let predicates = WorldPredicates {
                    w: ctx.world(),
                    providers: store.providers(),
                };
                let allowed = |actor, capability| {
                    authorize_unit(
                        store.state(),
                        &registry.grants,
                        facts.as_ref(),
                        &predicates,
                        &UnitAuthRequest {
                            actor,
                            unit,
                            action: UnitAction::Exercise(capability),
                            now: ctx.world().now(),
                            mission: None,
                        },
                    )
                    .is_allow()
                };
                if !allowed(ctx.actor(), UnitCapability::Deploy) {
                    return Err(OwnerReadError::Authority);
                }
                Ok(UnitAuthorityResponse::Authority {
                    allowed: allowed(operator, UnitCapability::OperateCrew),
                })
            }
            UnitAuthorityRequest::List { after } => {
                let mut rows = registry
                    .grants
                    .values()
                    .filter(|g| g.id.0 > after && is_party(g, ctx.actor()));
                let grants: Vec<_> = rows.by_ref().take(32).cloned().collect();
                Ok(UnitAuthorityResponse::Grants {
                    grants,
                    more: rows.next().is_some(),
                })
            }
            UnitAuthorityRequest::Desk { titles } => {
                let actor = ctx.actor();
                let facts = self.facts.facts(ctx.world());
                let own = registry.grants.values().filter(|g| is_party(g, actor));
                let may_revoke = |g: &UnitGrant| revoked(&registry, actor, g.id).is_ok();
                Ok(UnitAuthorityResponse::Desk {
                    grants: own.map(|g| (g.clone(), may_revoke(g))).collect(),
                    loans: lendable(ctx.world(), store, facts.as_ref(), &registry, actor, titles),
                })
            }
            UnitAuthorityRequest::Prepare(intent) => {
                if ctx.requester().as_str() != crate::NS
                    || super::runtime::pending(ctx.world(), ctx.actor()) != Some(&intent)
                {
                    return Err(OwnerReadError::Authority);
                }
                let grant = evaluate(
                    ctx.world(),
                    self.facts.as_ref(),
                    &registry,
                    ctx.actor(),
                    &intent,
                )?;
                Ok(UnitAuthorityResponse::Prepared {
                    registry_revision: registry.revision,
                    grant,
                })
            }
        }
    }
}
