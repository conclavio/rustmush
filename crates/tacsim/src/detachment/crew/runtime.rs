//! One typed contract per NPC, committed through the ordinary coordinator.
use super::{CrewContract, HireOffer, MAX_CONTRACT_BYTES, offers};
use mush_core::{
    ActionError, ActionErrorCode, ActionInvocation, ActionProvider, ActionTxn,
    AuthoritativeActionOutput, CanonicalHash, CanonicalId, ClockStamp, DefinitionDescriptor,
    DefinitionId, DefinitionKind, DefinitionRef, Engine, LegalActionQuery, ModError, ObjId,
    OwnerId, PerceivedRef, PrepareCtx, PrincipalId, ProjectedParameter, ProjectedParameterKind,
    ProviderOfferDraft, Registrar, RevisionKey, RevisionKind, RevisionSet, RevisionStamp,
    RevisionValidator, RevisionValidatorContext, RulesValue, StateFamilyHandle, SubjectKey, World,
};
use serde_json::{Value, json};
use std::collections::BTreeMap;

pub const ACTION: &str = "tacsim_crew_hire";
pub const OUTCOME: &str = "tacsim_crew_hire_result";
pub const FAMILY: &str = "tacsim.crew_contracts";
const REVISION: &str = "crew_hiring_presence";
#[derive(Clone, Debug)]
pub struct CrewHandles {
    pub contracts: StateFamilyHandle<ObjId, CrewContract>,
    pub action: DefinitionRef,
}
/// The hiring terms `+sortie/crew` last showed each viewer, keyed by (viewer, NPC): what the
/// short `+sortie/hire #<npc>` accepts. RAM only, never saved, so a restart empties it and the
/// viewer reads the offers again. Each listing replaces the viewer's rows, so a viewer holds at
/// most one port room's offers.
#[derive(Clone, Debug, Default)]
pub struct ShownOffers(BTreeMap<(ObjId, ObjId), CanonicalHash>);
impl ShownOffers {
    pub(super) fn show(
        &mut self,
        viewer: ObjId,
        rows: impl IntoIterator<Item = (ObjId, CanonicalHash)>,
    ) {
        self.0.retain(|(who, _), _| *who != viewer);
        for (npc, terms) in rows {
            self.0.insert((viewer, npc), terms);
        }
    }
    pub(super) fn shown(&self, viewer: ObjId, npc: ObjId) -> Option<CanonicalHash> {
        self.0.get(&(viewer, npc)).copied()
    }
}
/// Whether `+sortie/crew` showed `viewer` anybody.
pub(crate) fn was_shown_any(w: &World, viewer: ObjId) -> bool {
    let theirs = (viewer, ObjId(0))..=(viewer, ObjId(u32::MAX));
    w.module_state::<ShownOffers>()
        .is_some_and(|shown| shown.0.range(theirs).next().is_some())
}
/// The terms of `npc` that `+sortie/crew` last showed `viewer`.
pub(crate) fn shown_offer(w: &World, viewer: ObjId, npc: ObjId) -> Option<CanonicalHash> {
    w.module_state::<ShownOffers>()?.shown(viewer, npc)
}
fn bad(e: impl std::fmt::Display) -> ModError {
    ModError::msg(e.to_string())
}
fn refused() -> ActionError {
    crate::port_tick::port_error(
        ActionErrorCode::ProviderRejected,
        "NPC hire or terms unavailable",
    )
}
fn descriptor(kind: &str, id: &str, payload: Value) -> Result<DefinitionDescriptor, ModError> {
    DefinitionDescriptor::new(
        DefinitionKind::new(kind).map_err(bad)?,
        DefinitionId::new(id).map_err(bad)?,
        1,
        payload,
    )
    .map_err(bad)
}
pub fn outcome_descriptor() -> Result<DefinitionDescriptor, ModError> {
    descriptor(
        "outcome",
        OUTCOME,
        json!({"format":1,"fields":["npc","employer","terms_hash"]}),
    )
}
pub fn action_descriptor(
    outcomes: &BTreeMap<String, DefinitionRef>,
) -> Result<DefinitionDescriptor, ModError> {
    let outcome = outcomes
        .get(OUTCOME)
        .cloned()
        .ok_or_else(|| bad("crew outcome missing"))?;
    descriptor(
        "action",
        ACTION,
        json!({"format":1,"subject":"self_actor","targets":0,"family":FAMILY}),
    )
    .map(|d| d.as_current().with_references(vec![outcome]))
}
pub fn register(
    reg: &mut Registrar<'_>,
    actions: &BTreeMap<String, DefinitionRef>,
    outcomes: &BTreeMap<String, DefinitionRef>,
) -> Result<CrewHandles, ModError> {
    let family = crate::port::families::family_descriptor(
        FAMILY,
        "tacsim.crew_contracts.key.v1",
        "tacsim.crew_contracts",
    )?
    .with_limits(16, MAX_CONTRACT_BYTES)
    .map_err(bad)?;
    let contracts = reg.state_family(
        family,
        |npc: &ObjId| Ok(npc.0.to_string()),
        |v: &Value| serde_json::from_value(v.clone()).map_err(|e| e.to_string()),
        CrewContract::validate,
        |v: &CrewContract| serde_json::to_value(v).map_err(|e| e.to_string()),
    )?;
    let action = actions
        .get(ACTION)
        .cloned()
        .ok_or_else(|| bad("crew action missing"))?;
    let outcome = outcomes
        .get(OUTCOME)
        .cloned()
        .ok_or_else(|| bad("crew outcome missing"))?;
    reg.action_provider(
        action.clone(),
        Provider {
            action: action.clone(),
            outcome,
            contracts: contracts.clone(),
        },
    )?;
    reg.revision_validator(
        RevisionKind::new(CanonicalId::new(REVISION).map_err(bad)?),
        Validator {
            contracts: contracts.clone(),
        },
    )?;
    let handles = CrewHandles { contracts, action };
    reg.state(handles.clone());
    reg.state(ShownOffers::default());
    super::hires::register(reg);
    Ok(handles)
}
pub(super) fn check_contract(npc: ObjId, contract: Option<&CrewContract>) -> Result<bool, String> {
    if let Some(contract) = contract {
        contract.validate()?;
        if contract.npc != npc {
            return Err("NPC contract identity mismatch.".into());
        }
    }
    Ok(contract.is_some())
}
fn key(actor: ObjId) -> Result<RevisionKey, ActionError> {
    Ok(RevisionKey {
        owner: OwnerId::new(crate::NS).map_err(|_| refused())?,
        kind: RevisionKind::new(CanonicalId::new(REVISION).map_err(|_| refused())?),
        subject: SubjectKey::Object { id: actor },
        facet: None,
    })
}
fn generation(
    world: &World,
    actor: ObjId,
    offered: Result<Vec<HireOffer>, String>,
) -> Result<u64, ActionError> {
    let hash = CanonicalHash::for_canonical_value(
        "tacsim.crew_presence.v1",
        1,
        &json!({"actor":actor,"room":world.get(actor).and_then(|o| o.location),
            "clock":world.world_ic_now().clock,"offers":offered.ok()}),
        128 * 1024,
    )
    .map_err(|_| refused())?;
    let bytes: [u8; 8] = hash
        .as_bytes()
        .get(..8)
        .and_then(|b| b.try_into().ok())
        .ok_or_else(refused)?;
    Ok(u64::from_be_bytes(bytes))
}
struct Validator {
    contracts: StateFamilyHandle<ObjId, CrewContract>,
}
fn eligible_offers(
    world: &World,
    actor: ObjId,
    contracted: impl FnMut(ObjId) -> Result<bool, String>,
) -> Result<Vec<HireOffer>, String> {
    let rows = offers(world, actor, contracted)?;
    Ok(rows
        .into_iter()
        .filter(|offer| super::wages::hiring_allowed(world, actor, &offer.terms).is_ok())
        .collect())
}
impl RevisionValidator for Validator {
    fn current_generation(
        &self,
        ctx: &RevisionValidatorContext<'_>,
        coordinate: &RevisionKey,
    ) -> Result<Option<u64>, ActionError> {
        let SubjectKey::Object { id: actor } = coordinate.subject else {
            return Ok(None);
        };
        if coordinate != &key(actor)? {
            return Ok(None);
        }
        let offered = eligible_offers(ctx.world(), actor, |npc| {
            check_contract(
                npc,
                ctx.action_state(&self.contracts, &npc)
                    .map_err(|e| e.to_string())?,
            )
        });
        generation(ctx.world(), actor, offered).map(Some)
    }
}
struct Provider {
    action: DefinitionRef,
    outcome: DefinitionRef,
    contracts: StateFamilyHandle<ObjId, CrewContract>,
}
fn chosen(invocation: &ActionInvocation) -> Result<(HireOffer, ClockStamp), ActionError> {
    if invocation.subject() != &PerceivedRef::SelfActor
        || !invocation.targets().is_empty()
        || invocation.principal()
            != &(PrincipalId::Object {
                id: invocation.actor(),
            })
    {
        return Err(refused());
    }
    let p = invocation
        .parameters()
        .as_object()
        .filter(|p| p.len() == 4)
        .ok_or_else(refused)?;
    let npc = p.get("npc").and_then(Value::as_str).ok_or_else(refused)?;
    let all = p
        .get("offers")
        .and_then(Value::as_object)
        .filter(|o| o.len() <= 32)
        .ok_or_else(refused)?;
    let offer: HireOffer = serde_json::from_value(all.get(npc).cloned().ok_or_else(refused)?)
        .map_err(|_| refused())?;
    if offer.npc.0.to_string() != npc
        || p.get("terms").and_then(Value::as_str) != Some(offer.terms_hash.to_hex().as_str())
    {
        return Err(refused());
    }
    let stamp =
        serde_json::from_value(p.get("at").cloned().ok_or_else(refused)?).map_err(|_| refused())?;
    Ok((offer, stamp))
}
impl ActionProvider for Provider {
    fn validate_invocation(&self, invocation: &ActionInvocation) -> Result<(), ActionError> {
        chosen(invocation).map(|_| ())
    }
    fn project_offer(
        &self,
        action: &DefinitionRef,
        query: &LegalActionQuery,
        engine: &Engine,
    ) -> Result<Option<ProviderOfferDraft>, ActionError> {
        if action != &self.action
            || query.projected_subject() != &PerceivedRef::SelfActor
            || query.truth_subject() != &(SubjectKey::Object { id: query.actor() })
        {
            return Ok(None);
        }
        let offered = eligible_offers(&engine.world, query.actor(), |npc| {
            check_contract(
                npc,
                engine
                    .action_state()
                    .get(&self.contracts, &npc)
                    .map_err(|e| e.to_string())?,
            )
        });
        let Ok(rows) = &offered else { return Ok(None) };
        if rows.is_empty() {
            return Ok(None);
        }
        let fixed: BTreeMap<_, _> = rows
            .iter()
            .map(|offer| (offer.npc.0.to_string(), offer))
            .collect();
        let choices = fixed.keys().cloned().collect();
        let revisions = RevisionSet::from_stamps([RevisionStamp {
            key: key(query.actor())?,
            generation: generation(&engine.world, query.actor(), offered.clone())?,
        }])
        .map_err(|_| refused())?;
        crate::surface::act::offer_draft_with_revisions(
            action,
            engine,
            json!({"offers":fixed,"at":engine.world.world_ic_now()}),
            vec![
                ProjectedParameter {
                    id: CanonicalId::new("npc").map_err(|_| refused())?,
                    required: true,
                    kind: ProjectedParameterKind::Choice { choices },
                },
                ProjectedParameter {
                    id: CanonicalId::new("terms").map_err(|_| refused())?,
                    required: true,
                    kind: ProjectedParameterKind::Text { maximum_bytes: 64 },
                },
            ],
            (
                "crew-hire",
                "Hire an NPC crew member",
                "Accept the NPC's displayed port hiring terms.",
            ),
            revisions,
        )
        .map(Some)
    }
    fn prepare_authoritative_with_context(
        &self,
        invocation: &ActionInvocation,
        txn: &mut ActionTxn<'_>,
        ctx: &mut PrepareCtx<'_>,
    ) -> Result<AuthoritativeActionOutput, ActionError> {
        let (offer, stamp) = chosen(invocation)?;
        let world = ctx.world().map_err(|_| refused())?;
        let current = offers(world, invocation.actor(), |npc| {
            check_contract(
                npc,
                txn.get(&self.contracts, &npc).map_err(|e| e.to_string())?,
            )
        })
        .map_err(|_| refused())?;
        if !current.contains(&offer)
            || stamp.clock != world.world_ic_now().clock
            || stamp.at > world.world_ic_now().at
        {
            return Err(refused());
        }
        // HIGH-69: gate hiring at a waged port on an active non-delinquent account
        // with no standing unpaid crew wage debts.
        if let Err(reason) = super::wages::hiring_allowed(world, invocation.actor(), &offer.terms) {
            return Err(crate::port_tick::port_error(
                ActionErrorCode::ProviderRejected,
                reason,
            ));
        }
        let contract = CrewContract {
            schema: 1,
            npc: offer.npc,
            employer: invocation.actor(),
            hired_at: stamp,
            terms: offer.terms,
            terms_hash: offer.terms_hash,
        };
        contract.validate().map_err(|_| refused())?;
        txn.insert(&self.contracts, &contract.npc, contract.clone())
            .map_err(|_| refused())?;
        let outcome = RulesValue::new(self.outcome.clone(), json!({"npc":contract.npc,"employer":contract.employer,"terms_hash":contract.terms_hash})).map_err(|_| refused())?;
        Ok(AuthoritativeActionOutput::new(outcome)
            .with_eligible_witnesses(vec![invocation.principal().clone()]))
    }
}

// ---- doc 42 cut CR.1: a captured hull's NPC leaves the roster (Q-42-5, Q-42-26) ------------

pub const CAPTURED_ACTION: &str = "tacsim_crew_captured";
pub const CAPTURED_OUTCOME: &str = "tacsim_crew_captured_result";
#[derive(Clone, Debug)]
pub struct CapturedHandles {
    pub action: DefinitionRef,
}
fn captured_refused() -> ActionError {
    crate::port_tick::port_error(
        ActionErrorCode::ProviderRejected,
        "No captured hull's crew exit is owed to you for that NPC",
    )
}
pub fn captured_outcome_descriptor() -> Result<DefinitionDescriptor, ModError> {
    descriptor(
        "outcome",
        CAPTURED_OUTCOME,
        json!({"format":1,"fields":["npc","employer","recovered_ic"]}),
    )
}
/// **`tacsim_crew_captured`** (doc 42 Q-42-26, Draft 0.4): the tacsim module's one action over
/// both families an NPC's hire holds — the contract and the roster reservation — so a captured
/// hull's NPC leaves the roster in one bundle. Doc 48 cut EX.7b: an employer's discharge at a
/// port owes the same exit and lands through this action too (`submit_discharged`).
pub fn captured_action_descriptor(
    outcomes: &BTreeMap<String, DefinitionRef>,
) -> Result<DefinitionDescriptor, ModError> {
    let outcome = outcomes
        .get(CAPTURED_OUTCOME)
        .cloned()
        .ok_or_else(|| bad("crew captured outcome missing"))?;
    descriptor(
        "action",
        CAPTURED_ACTION,
        json!({"format":1,"subject":"self_actor","targets":0,
            "families":[FAMILY, crate::detachment::activation::RESERVATIONS]}),
    )
    .map(|d| d.as_current().with_references(vec![outcome]))
}
/// Register `tacsim_crew_captured` over the contracts and the activation's reservations (after
/// both are registered).
pub fn register_captured(
    reg: &mut Registrar<'_>,
    actions: &BTreeMap<String, DefinitionRef>,
    outcomes: &BTreeMap<String, DefinitionRef>,
    contracts: &StateFamilyHandle<ObjId, CrewContract>,
    reservations: &StateFamilyHandle<ObjId, crate::detachment::activation::Reservation>,
) -> Result<(), ModError> {
    let action = actions
        .get(CAPTURED_ACTION)
        .cloned()
        .ok_or_else(|| bad("crew captured action missing"))?;
    let outcome = outcomes
        .get(CAPTURED_OUTCOME)
        .cloned()
        .ok_or_else(|| bad("crew captured outcome missing"))?;
    reg.action_provider(
        action.clone(),
        CapturedProvider {
            action: action.clone(),
            outcome,
            contracts: contracts.clone(),
            reservations: reservations.clone(),
        },
    )?;
    reg.state(CapturedHandles { action });
    Ok(())
}
/// **Submit an owed exit as its organizer** (doc 42 Q-42-26): one closed call through
/// `Fire::as_principal`, the NPC the agent. The key is `tacsim.crew/<npc>/captured/<recovered_ic>`
/// with this boot's try ordinal after it (the bay's owed-act precedent), so a refused try never
/// blocks the next. Whether it was submitted.
pub(crate) fn submit_captured(
    ctx: &mut mush_core::Ctx<'_>,
    fire: &mut crate::port_tick::Fire,
    exit: &crate::field::NpcExit,
    tries: u32,
) -> bool {
    let Some(action) = ctx
        .w
        .module_state::<CapturedHandles>()
        .map(|handles| handles.action.clone())
    else {
        return false;
    };
    let wall = ctx.w.now();
    let seq = crate::field::crew::next_exit_seq(ctx.w);
    let Ok(key) = mush_core::IdempotencyKeyText::parse_canonical(format!(
        "tacsim.crew/{}/captured/{}/{wall}/{tries}/{seq}",
        exit.npc.0, exit.recovered_ic
    )) else {
        return false;
    };
    let parameters = json!({ "npc": exit.npc.0.to_string() });
    fire.as_principal(ctx, exit.npc, exit.organizer, |ctx| {
        ctx.submit_authoritative(action, PerceivedRef::SelfActor, Vec::new(), parameters, key);
    })
    .is_ok()
}
/// **Submit a discharge's owed exit as its employer** (doc 48 cut EX.7b): the same closed call,
/// from the employer's own command, so the roster's half lands with the discharge instead of at
/// the tow tick's next pass. The tick still submits it until it lands ([`submit_captured`]).
/// Includes `hired_at`, wall time, and a monotonic sequence so frozen-IC-clock repeat discharges
/// never collide on idempotency keys.
pub(super) fn submit_discharged(ctx: &mut mush_core::Ctx<'_>, npc: ObjId, at: i64, hired_at: i64) {
    let Some(action) = ctx
        .w
        .module_state::<CapturedHandles>()
        .map(|handles| handles.action.clone())
    else {
        return;
    };
    let wall = ctx.w.now();
    let seq = crate::field::crew::next_exit_seq(ctx.w);
    let Ok(key) = mush_core::IdempotencyKeyText::parse_canonical(format!(
        "tacsim.crew/{}/discharged/{at}/{hired_at}/{wall}/{seq}",
        npc.0
    )) else {
        return;
    };
    ctx.submit_authoritative(
        action,
        PerceivedRef::SelfActor,
        Vec::new(),
        json!({ "npc": npc.0.to_string() }),
        key,
    );
}
struct CapturedProvider {
    action: DefinitionRef,
    outcome: DefinitionRef,
    contracts: StateFamilyHandle<ObjId, CrewContract>,
    reservations: StateFamilyHandle<ObjId, crate::detachment::activation::Reservation>,
}
/// The chosen NPC and the load's instant the offer fixed for it.
fn captured_chosen(invocation: &ActionInvocation) -> Result<(ObjId, i64), ActionError> {
    if invocation.subject() != &PerceivedRef::SelfActor
        || !invocation.targets().is_empty()
        || invocation.principal()
            != &(PrincipalId::Object {
                id: invocation.actor(),
            })
    {
        return Err(captured_refused());
    }
    let p = invocation
        .parameters()
        .as_object()
        .ok_or_else(captured_refused)?;
    let npc = p
        .get("npc")
        .and_then(Value::as_str)
        .ok_or_else(captured_refused)?;
    let at = p
        .get("exits")
        .and_then(Value::as_object)
        .and_then(|exits| exits.get(npc))
        .and_then(Value::as_i64)
        .ok_or_else(captured_refused)?;
    let id = npc
        .parse::<u32>()
        .ok()
        .filter(|id| *id > 0)
        .map(ObjId)
        .ok_or_else(captured_refused)?;
    Ok((id, at))
}
impl ActionProvider for CapturedProvider {
    fn validate_invocation(&self, invocation: &ActionInvocation) -> Result<(), ActionError> {
        captured_chosen(invocation).map(|_| ())
    }
    fn project_offer(
        &self,
        action: &DefinitionRef,
        query: &LegalActionQuery,
        engine: &Engine,
    ) -> Result<Option<ProviderOfferDraft>, ActionError> {
        if !crate::surface::act::self_query(action, &self.action, query) {
            return Ok(None);
        }
        let owed = crate::field::crew::npc_exits_for(&engine.world, query.actor());
        if owed.is_empty() {
            return Ok(None);
        }
        let exits: serde_json::Map<String, Value> = owed
            .iter()
            .map(|exit| (exit.npc.0.to_string(), json!(exit.recovered_ic)))
            .collect();
        let choices = exits.keys().cloned().collect();
        crate::surface::act::offer_draft(
            action,
            engine,
            json!({ "exits": exits }),
            vec![crate::surface::act::parameter(
                "npc",
                true,
                ProjectedParameterKind::Choice { choices },
            )?],
            (
                "crew-captured",
                "End a captured hull's crew contract",
                "A hired NPC whose hull a non-friend loaded leaves your roster.",
            ),
        )
        .map(Some)
    }
    fn prepare_authoritative_with_context(
        &self,
        invocation: &ActionInvocation,
        txn: &mut ActionTxn<'_>,
        ctx: &mut PrepareCtx<'_>,
    ) -> Result<AuthoritativeActionOutput, ActionError> {
        let (npc, recovered_ic) = captured_chosen(invocation)?;
        let actor = invocation.actor();
        let world = ctx.world().map_err(|_| captured_refused())?;
        // The world half stands: the load owed this exit to this organizer at this instant.
        crate::field::crew::npc_exit_of(world, npc)
            .filter(|exit| exit.organizer == actor && exit.recovered_ic == recovered_ic)
            .ok_or_else(captured_refused)?;
        let mut ended = false;
        let contract = txn
            .get(&self.contracts, &npc)
            .map_err(|_| captured_refused())?
            .cloned();
        if contract
            .is_some_and(|c| c.npc == npc && c.employer == actor && c.hired_at.at <= recovered_ic)
        {
            txn.remove(&self.contracts, &npc)
                .map_err(|_| captured_refused())?;
            ended = true;
        }
        let reservation = txn
            .get(&self.reservations, &npc)
            .map_err(|_| captured_refused())?
            .cloned();
        if reservation.is_some_and(|r| r.entity == npc && r.organizer == actor) {
            txn.remove(&self.reservations, &npc)
                .map_err(|_| captured_refused())?;
            ended = true;
        }
        if !ended {
            return Err(captured_refused());
        }
        let outcome = RulesValue::new(
            self.outcome.clone(),
            json!({"npc": npc, "employer": actor, "recovered_ic": recovered_ic}),
        )
        .map_err(|_| captured_refused())?;
        Ok(AuthoritativeActionOutput::new(outcome)
            .with_eligible_witnesses(vec![invocation.principal().clone()]))
    }
}
