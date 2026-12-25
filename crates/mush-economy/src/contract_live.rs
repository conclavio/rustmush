//! Contracts, live (E4b2, 08c §5) — the `@contract/*` surface and the machinery
//! the sweep shares with it.
//!
//! E4a built the pure consent carrier: a hashed consent surface, acceptances bound
//! to it, live re-verification, [`ContractAuth`], and the custody lock. This module
//! is what makes those things happen to real money, and four rules shape every line
//! of it:
//!
//! - **The acceptance is the authority, and it is collected under the accepting
//!   party's own live rights.** `@contract/accept` places that party's consideration
//!   in the same step, through the ordinary `post` seam under `WorldAuth`, so debit
//!   authority is proved **independently** of the right to accept (D-E4-4). An org
//!   member with `contract.accept` and no `economy.account.post` escrows nothing.
//! - **Escrow belongs to the contract.** A hold placed here has
//!   `HoldPurpose::Escrow { contract }` and a `System` beneficiary nobody acts for,
//!   and `WorldAuth::authorize_hold` refuses every op on such a hold. The only
//!   authority that can capture or release it is [`ContractAuth`], built from the
//!   live record at the moment of use.
//! - **The plan lands first, then the state change** (E4b2 verify fold, D31 — the
//!   terminal-transition rule). A terminal transition is a post under the contract's
//!   deterministic key (`settle_key`/`refund_key`/`forfeit_key`) followed by the state
//!   write, with `pending: PendingTerminal` recorded so the sweep and boot can finish
//!   a half-done one; a refund's release runs against a contract already marked
//!   `Cancelled`/`Expired` in the same bundle, because that is what lifts the custody
//!   lock (E4a verify fold, finding 2). A settlement is a single plan that captures,
//!   pays out, moves title and releases pledges, or does none of it.
//! - **Nothing here panics.** The sweep drives the same functions, and a panic in a
//!   tick handler aborts the world — so there is no `unwrap`, no `expect`, and no
//!   indexing that can panic on any path the sweep can reach.

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{ArgShape, CmdError, CommandSpec, Ctx, ObjId, ObjKind, World};
use mush_org::{CapabilityId, OrgScopeId, PrincipalId};
use smol_str::SmolStr;

use crate::amount::Amount;
use crate::api::{self, PostAuth, PostOutcome};
use crate::clock::{EconomicClock, EconomicDeadline, EconomicSchedule};
use crate::commands::{
    asset_target, cmd_key, emit_list, info, is_admin, is_hidden, mask_account, may_view_account,
    may_view_asset, may_view_vault, money_on, money_on_or, next_key, parse_account, parse_amount,
    parse_deadline, parse_opts, parse_principal, parse_scope, parse_vault_id, refusal,
    refusal_named, refuse, refuse_if_frozen, refuse_named, render_principal,
};
use crate::contract::{
    Acceptance, Attestation, AttestorRef, AttestorSet, ConsentSurface, Consideration, ContractAuth,
    ContractError, ContractRoles, ContractState, ContractTerms, DRAFT_TTL_SECS, Deliverable,
    DepositRecord, EconomicContract, EvidenceKind, Expiry, MAX_AGREEMENTS, MAX_AMENDMENTS,
    MAX_CONDITIONS, MAX_CONTRACT_NAME_BYTES, MAX_DELIVERABLES, MAX_DEPOSITS,
    MAX_LIVE_CONTRACTS_PER_PARTY, MAX_OPEN_CONTRACTS_PER_ISSUER, MAX_ORG_PARTIES_PER_CONTRACT,
    MAX_OUTCOME_NAME_BYTES, MAX_OUTCOMES, MAX_PARTIES, MAX_RETAINED_CANCELLED_DRAFTS,
    MAX_RETAINED_CANCELLED_DRAFTS_PER_ISSUER, MAX_SETTLE_ATTEMPTS, MAX_SHARES,
    MAX_UNACCEPTED_CONTRACTS_PER_EXTERNAL_ORG, MAX_UNCONSENTED_ORG_PARTIES, ObligationTemplate,
    OutcomeTerms, PERMILLE, PartyAgreement, PayoutShare, PendingKind, PendingTerminal, Readiness,
    Resolution, Share, TypedCondition, activate_key, check_offerable, consent_hash, forfeit_plan,
    prepare_settlement, principal_key, qualifying_escrow, readiness, refund_plan,
};
use crate::custody::WorldCustody;
use crate::engine::ValidateEnv;
use crate::escalation::{EscalationKind, EscalationSubject};
use crate::facts::scoped;
use crate::gates::{Asks, Refusal};
use crate::ids::{AccountId, ContractId, HoldId, InstrumentId};
use crate::module::{
    EXTERNAL_ORG_OFFER_WINDOW_SECS, EconomyStore, MAX_EXTERNAL_ORG_OFFERS_PER_WINDOW,
};
use crate::obligation::{GracePolicy, Obligation, ObligationCause, ObligationStatus};
use crate::plan::{EconomyError, EconomyPlan, HoldOp, NamedResource};
use crate::record::{
    AccountStatus, AssetLifecycle, EconomicCause, EconomicVisibility, ExternalRef, HoldEffectKind,
    HoldPurpose, InstrumentStatus, MAX_AUDIENCE, MAX_EXTERNAL_REF_FIELD_BYTES,
    MAX_EXTERNAL_REF_ID_BYTES,
};

/// What a condition reads as whose fact is not for the reader.
pub(crate) const RESTRICTED_FACT: &str = "a restricted external fact";

/// The refusal text every unviewable contract renders as (§4.5's existence hiding):
/// "denied" and "there is no such contract" must be one message.
const NO_SUCH: &str = "No such contract.";

// ---- view standing --------------------------------------------------------

/// §4.5 view standing over a contract (doc 10 §15 / T6): staff, the issuer, a party,
/// a member of the declared **audience**, or anyone at all when the surface says
/// `Public`.
///
/// Party and audience membership both ask `api::WorldAuth::acts_for` rather than
/// identity, for the reason E4b1's fold gave for holds (A2): a contract with an
/// organization as a party would otherwise be invisible to every person in it,
/// including the ones who will have to accept and fund it.
///
/// The renderer treats a contract id exactly like an account id for everyone else,
/// so the nonexistent and the unviewable produce identical text.
/// Whether `who` **stands on one side of** contract `id` (E6b independent verify
/// fold, M4).
///
/// True when they are a party (directly, or through `acts_for` — an org's officer
/// stands in their org's contract) or hold one of its named roles: author, payer,
/// representative or facilitator. An unknown contract answers `false`.
///
/// This is the seam a *producer* asks so it can keep 08e answer 22's rule — the
/// authority that ends a contract never stands inside it — on an authority the
/// economy does not own. `mush-scenes` wires it in as its `SealerGate` and never
/// learns what a contract is; the run id it holds stays opaque there.
#[must_use]
pub fn stands_in_contract(w: &World, id: ContractId, who: ObjId) -> bool {
    let Some(store) = w.module_state::<EconomyStore>() else {
        return false;
    };
    let Some(c) = store.snapshot().contract(id) else {
        return false;
    };
    let me = PrincipalId::Object(who);
    let auth = api::WorldAuth { w };
    let stands = |p: &PrincipalId| p == &me || auth.acts_for(&me, p);
    store.snapshot().contract_creator(id) == Some(who)
        || c.consent.parties.iter().any(&stands)
        || [
            c.roles.author.as_ref(),
            c.roles.payer.as_ref(),
            c.roles.representative.as_ref(),
            c.roles.facilitator.as_ref(),
        ]
        .into_iter()
        .flatten()
        .any(stands)
}

#[must_use]
pub fn may_view_contract(w: &World, actor: ObjId, id: ContractId) -> bool {
    if api::is_staff(w, actor) {
        return true;
    }
    let Some(store) = w.module_state::<EconomyStore>() else {
        return false;
    };
    let Some(c) = store.snapshot().contract(id) else {
        return false;
    };
    if c.consent.visibility.is_public() {
        return true;
    }
    let issuer = c.issuer.clone();
    let parties = c.consent.parties.clone();
    let audience = c.consent.visibility.members().to_vec();
    let scope = c.consent.scope;
    let me = PrincipalId::Object(actor);
    let auth = api::WorldAuth { w };
    if auth.acts_for(&me, &issuer) {
        return true;
    }
    if parties
        .iter()
        .chain(audience.iter())
        .any(|p| auth.acts_for(&me, p))
    {
        return true;
    }
    // **Every named attestor sees what they attest** — the adjudicator, and whoever
    // each `Attestation` condition names. Naming an authority in the consent surface
    // and then hiding the contract from it is the same shape the E4b1 fold fixed for
    // holds (A2): a right you cannot see is a right you cannot exercise, and here the
    // right is the one thing that can release the escrow.
    let attestors = c
        .consent
        .adjudicator
        .iter()
        .chain(c.consent.conditions.iter().filter_map(|cond| match cond {
            TypedCondition::Attestation { by } => Some(by),
            _ => None,
        }));
    if attestors
        .into_iter()
        .any(|set| attestor_can_view(w, actor, set))
    {
        return true;
    }
    // An org contract is visible to the people the org authorized to act on it —
    // without this an org member holding `contract.accept` could not read the
    // contract they are supposed to accept.
    scope.is_some_and(|s| {
        [
            "contract.draft",
            "contract.accept",
            "contract.attest",
            "contract.dispute",
            "economy.account.view",
        ]
        .iter()
        .any(|cap| api::holds_capability(w, actor, cap, s))
    })
}

/// Whether `actor` is somebody the attestor set names — the view half of "the
/// adjudicator sees what they adjudicate". Staff are already through the gate above;
/// a canon set names no person at all.
fn attestor_can_view(w: &World, actor: ObjId, set: &AttestorSet) -> bool {
    match set {
        AttestorSet::Party(p) => api::WorldAuth { w }.acts_for(&PrincipalId::Object(actor), p),
        AttestorSet::Capability { scope, capability } => {
            scope.is_some_and(|s| api::holds_capability(w, actor, capability.as_str(), s))
        }
        AttestorSet::Staff => api::is_staff(w, actor),
        AttestorSet::Canon { .. } => false,
    }
}

/// Fetch a contract the actor may see, or the nonexistent-id text.
pub(crate) fn contract_of(ctx: &impl Asks, s: &str) -> Result<EconomicContract, CmdError> {
    let unknown = || CmdError::msg(NO_SUCH);
    let id = parse_contract_id(s).ok_or_else(unknown)?;
    if !may_view_contract(ctx.world(), ctx.asker(), id) {
        return Err(unknown());
    }
    let store = ctx
        .world()
        .module_state::<EconomyStore>()
        .ok_or_else(unknown)?;
    store.snapshot().contract(id).cloned().ok_or_else(unknown)
}

fn parse_contract_id(s: &str) -> Option<ContractId> {
    s.trim()
        .trim_start_matches('#')
        .parse::<u64>()
        .ok()
        .map(ContractId)
}

// ---- registration ---------------------------------------------------------

/// Register `@contract` (§5's verb list plus the four the E6 extensions need).
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    reg.command(
        CommandSpec {
            name: "@contract".into(),
            shape: ArgShape::EqPair,
            switches: [
                "draft", "party", "pay", "deliver", "split", "remainder", "condition", "deadline",
                "visibility", "offer", "accept", "attest", "dispute", "agree", "cancel", "resolve",
                "show", "list", "roster", "amend", "adjudicator", "evidence", "outcome", "role",
            ]
            .iter()
            .copied()
            .map(SmolStr::new)
            .collect(),
            help: "@contract/draft <name> [scope=<id>]        start a draft\n\
                   Builders — the ISSUER (or staff), on a Draft, or on an Offered contract whose\n\
                   roster is still open and which nobody has accepted:\n\
                   @contract/party <id>=<principal>\n\
                   @contract/pay <id>=<acct> <amount>         what that account escrows\n\
                   \x20  the issuer may name only an account they may view; a listed PARTY may add\n\
                   \x20  their own account to a Draft (@contract/pay <id>=<your acct> <amount>)\n\
                   @contract/deliver <id>=title <obj> <from>-><to> | deposit <obj> <vault>\n\
                   \x20                    | collateral <obj> <from> | obligation <debit> <credit> <amt> every=<secs>\n\
                   \x20  a collateral is pledged BY A PARTY who holds its title\n\
                   @contract/split <id>=<acct> <exact|N‰> [<acct> <share> …]\n\
                   @contract/remainder <id>=<acct>\n\
                   @contract/condition <id>=attest <who> | deposit <obj> <vault> | title <obj> <principal>\n\
                   \x20                    | fact <provider> <kind> <id> [revision=<u64>] | before <secs|ic:secs> | after <n> <delay>\n\
                   \x20  <who> = party:<principal> | cap:<capability>:<scope> | staff | canon:<kind>:<source>\n\
                   \x20  `title` takes a bare <principal> (#123, org:Name) — no party: prefix\n\
                   @contract/deadline <id>=<secs|ic:secs> [refund|forfeit=<acct>|dispute]\n\
                   @contract/visibility <id>=parties|staff|public|audience <principal> … [announce=yes]\n\
                   \x20  an audience sees a NOTICE (name, state, window, condition kinds) and no money\n\
                   @contract/adjudicator <id>=<who>|none      who may attest (consented)\n\
                   @contract/evidence <id>=attest,deposit,title,fact,before,after|any\n\
                   @contract/outcome <id>=<name> when=<n,…> pay=<acct>:<share>,… [titles=<n,…>]\n\
                   @contract/role <id>=author|payer|johnson|facilitator <principal>|none\n\
                   @contract/roster <id>=lock|open            issuer or staff: freeze/re-open the parties\n\
                   Lifecycle:\n\
                   @contract/offer <id>                       ISSUER or staff: Draft → Offered; freezes the hash\n\
                   @contract/accept <id> [as=<principal>]     a PARTY; places their escrow in the same step\n\
                   @contract/amend <id>                       ISSUER or staff: Offered → Draft; voids and refunds every\n\
                   \x20  acceptance but the AUTHOR's own (the party you act for, else the issuer), whose escrow stands\n\
                   @contract/attest <id>=<n>                  an ATTESTOR; may settle in the same step (once per condition)\n\
                   @contract/dispute <id>                     a PARTY (or staff); freezes the escrow\n\
                   @contract/agree <id>=settle|refund [as=<principal>]   a PARTY; unanimity ends a dispute\n\
                   \x20  as= says for which party, such as org:Name, when you act for more than one\n\
                   @contract/cancel <id>                      the ISSUER (Draft/Offered) or staff\n\
                   @contract/resolve <id>=settle|refund [reason]   staff; /settle attests
\
                      every unmet attestation condition (deterministic ones are still checked)
\
                   @contract/show <id>   @contract/list\n\
                   Accepting is TWO rights, checked separately: the right to accept, and debit\n\
                   authority on the account your consideration names. Escrow placed here belongs\n\
                   to the contract — nobody can release or capture it by hand."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_contract),
    )?;
    Ok(())
}

/// **What every `@contract` switch that changes contract `id` asks first.** One that the actor may
/// not see is refused by the switch itself.
pub(crate) fn check_open_to_edits(ctx: &impl Asks, id: ContractId) -> Result<(), String> {
    let (w, actor) = (ctx.world(), ctx.asker());
    let store = w.module_state::<EconomyStore>();
    let Some(c) = store.and_then(|store| store.snapshot().contract(id)) else {
        return Ok(());
    };
    if !may_view_contract(w, actor, id) {
        return Ok(());
    }
    if c.consent.managed.is_some() {
        return Err(EconomyError::ManagedContract.to_string());
    }
    // Doc 36a P0-2 (doc 36 cut GC.6, Q-36-24, Q-36-27): a salvage claim is the registry's
    // record, settled by the host's own rules — a contest through `+salvage/contest`, or the
    // window running its course. No `@contract` switch of a player's edits, shortens, disputes,
    // agrees away or cancels it; staff keep theirs.
    if salvage_claim_hull(c).is_some() && !is_admin(w, actor) {
        return Err(SALVAGE_CLAIM_LOCKED.replace("{id}", &id.0.to_string()));
    }
    Ok(())
}

#[allow(clippy::too_many_lines)]
fn cmd_contract(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let sw = &ctx.switches;
    if sw.has("show") {
        return contract_show(ctx);
    }
    if sw.has("list") {
        return contract_list(ctx);
    }
    refuse_if_frozen(ctx)?;
    // `EqPair` cuts at the first `=`, which can be that of `as=`.
    let id = if sw.has("accept") {
        split_as(ctx.args.raw()).0
    } else {
        ctx.args.lhs()
    };
    if !sw.has("draft")
        && let Some(id) = parse_contract_id(id)
    {
        check_open_to_edits(ctx, id).map_err(CmdError::msg)?;
    }
    if sw.has("draft") {
        contract_draft(ctx)
    } else if sw.has("party") {
        build_party(ctx)
    } else if sw.has("pay") {
        build_pay(ctx)
    } else if sw.has("deliver") {
        build_deliver(ctx)
    } else if sw.has("split") {
        build_split(ctx)
    } else if sw.has("remainder") {
        build_remainder(ctx)
    } else if sw.has("condition") {
        build_condition(ctx)
    } else if sw.has("deadline") {
        build_deadline(ctx)
    } else if sw.has("visibility") {
        build_visibility(ctx)
    } else if sw.has("adjudicator") {
        build_adjudicator(ctx)
    } else if sw.has("evidence") {
        build_evidence(ctx)
    } else if sw.has("outcome") {
        build_outcome(ctx)
    } else if sw.has("role") {
        build_role(ctx)
    } else if sw.has("roster") {
        build_roster(ctx)
    } else if sw.has("offer") {
        contract_offer(ctx)
    } else if sw.has("accept") {
        contract_accept(ctx)
    } else if sw.has("amend") {
        contract_amend(ctx)
    } else if sw.has("attest") {
        contract_attest(ctx)
    } else if sw.has("dispute") {
        contract_dispute(ctx)
    } else if sw.has("agree") {
        contract_agree(ctx)
    } else if sw.has("cancel") {
        contract_cancel(ctx)
    } else if sw.has("resolve") {
        contract_resolve(ctx)
    } else {
        Err(CmdError::msg(
            "Usage: @contract/draft|party|pay|deliver|split|remainder|condition|deadline|\
             visibility|adjudicator|evidence|outcome|role|roster|offer|accept|amend|attest|\
             dispute|agree|cancel|resolve|show|list",
        ))
    }
}

// ---- who may act ----------------------------------------------------------

/// Whether `actor` holds a `contract.*` capability on the contract's own
/// compartment. An unscoped contract has no compartment, so the answer is `no` and
/// the party clause is the only way in.
fn holds_contract_capability(ctx: &impl Asks, scope: Option<OrgScopeId>, capability: &str) -> bool {
    let Some(scope) = scope else { return false };
    api::holds_capability(ctx.world(), ctx.asker(), capability, scope)
}

/// Which party this actor speaks for on this contract, if any, unless they name another
/// ([`named_party`]): the first of [`acting_parties`].
pub(crate) fn acting_party(
    ctx: &impl Asks,
    c: &EconomicContract,
    capability: &str,
) -> Option<PrincipalId> {
    let speaks_for = acting_parties(ctx, c, capability, api::WorldAuth::acts_for);
    speaks_for.into_iter().next()
}

/// Every party this actor speaks for on this contract, where `acts_for` says whether they do for an
/// organization: with what staff may do for being staff, or without it.
///
/// Three routes, tried in a fixed order so "which party did I accept for" is never
/// iteration-dependent: the actor **is** a party; the actor holds `capability` on the
/// contract's own compartment and one of the parties is that compartment's
/// organization; or the actor simply [`api::WorldAuth::acts_for`] one of the parties.
///
/// The third is the E4b2 verify fold's A4. The capability route needs a compartment,
/// and an **unscoped** contract has none — so an `org:X` party on a contract drafted
/// without `scope=` could be accepted, disputed and agreed by *nobody*: its escrow
/// would sit until the deadline with the org's own officers locked out. `acts_for` is
/// the same predicate that decides who may spend an organization's money and who may
/// see its holds (E4b1's A2), so seeing a contract, funding it and acting on it stay
/// one question.
fn acting_parties<'w, A: Asks>(
    ctx: &'w A,
    c: &EconomicContract,
    capability: &str,
    acts_for: impl Fn(&api::WorldAuth<'w>, &PrincipalId, &PrincipalId) -> bool,
) -> Vec<PrincipalId> {
    let me = PrincipalId::Object(ctx.asker());
    let mut found: Vec<PrincipalId> = Vec::new();
    if c.consent.parties.contains(&me) {
        found.push(me.clone());
    }
    // Canonical order, so a contract naming two principals one actor speaks for
    // resolves to the same party every time.
    let mut parties: Vec<&PrincipalId> = c.consent.parties.iter().collect();
    parties.sort_by(|a, b| principal_key(a).cmp(&principal_key(b)));
    if holds_contract_capability(ctx, c.consent.scope, capability)
        && let Some(scope) = c.consent.scope
        && let Some(store) = ctx.world().module_state::<mush_org::OrgStore>()
        && let Some(org) = store.state().scope(scope).map(|s| s.org)
    {
        let wanted = PrincipalId::Organization(org);
        if parties.contains(&&wanted) {
            found.push(wanted);
        }
    }
    let auth = api::WorldAuth { w: ctx.world() };
    for p in parties {
        // Only for a principal that cannot act for itself. A **person** party is
        // still an identity match: staff and MUSH controllers get no silent power to
        // accept, dispute or agree in somebody else's name (staff already have
        // `@contract/cancel` and `@contract/resolve`, which say whose act it was).
        if matches!(p, PrincipalId::Organization(_))
            && !found.contains(p)
            && acts_for(&auth, &me, p)
        {
            found.push(p.clone());
        }
    }
    found
}

/// The party that `as=` names, or without one that of [`acting_party`], where agreeing or accepting is
/// the act. An unknown one, a hidden one and one that the actor does not speak for get one answer.
fn named_party(
    ctx: &Ctx<'_>,
    c: &EconomicContract,
    named: Option<&str>,
) -> Result<PrincipalId, String> {
    let speaks_for = acting_parties(ctx, c, "contract.accept", api::WorldAuth::acts_for);
    let Some(first) = speaks_for.first() else {
        return Err(NO_SUCH.to_owned());
    };
    let Some(named) = named else {
        return Ok(first.clone());
    };
    parse_principal(ctx, named)
        .filter(|party| speaks_for.contains(party))
        .ok_or_else(|| format!("You do not act for that party of contract #{}.", c.id))
}

/// `<words> as=<principal>`, cut in two. The principal is all that follows, since the name of an
/// organization can have spaces in it.
fn split_as(text: &str) -> (&str, Option<&str>) {
    let at = text.to_ascii_lowercase().find(" as=");
    at.map_or((text.trim(), None), |at| {
        let (words, named) = text.split_at(at);
        (words.trim(), Some(named[" as=".len()..].trim()))
    })
}

/// What `as=` takes for `party`.
pub(crate) fn party_word(party: &PrincipalId) -> String {
    match party {
        PrincipalId::Object(id) => format!("#{}", id.0),
        PrincipalId::Organization(id) => format!("org:#{id}"),
        PrincipalId::System(id) => format!("sys:{id}"),
    }
}

/// **The party for whom the actor would accept `c` next**: that of [`acting_party`], or once it has
/// accepted an offer the next one that they speak for and that has not. Staff may accept for every
/// organization, and are not pointed to one that is no business of theirs.
pub(crate) fn next_to_accept(ctx: &impl Asks, c: &EconomicContract) -> Option<PrincipalId> {
    let first = acting_party(ctx, c, "contract.accept")?;
    if c.state != ContractState::Offered || !c.accepted_by(&first) {
        return Some(first);
    }
    let by_right = |auth: &api::WorldAuth<'_>, _: &PrincipalId, p: &PrincipalId| {
        auth.acts_for_by_right(ctx.asker(), p)
    };
    let theirs = acting_parties(ctx, c, "contract.accept", by_right);
    let next = theirs.into_iter().find(|p| !c.accepted_by(p));
    Some(next.unwrap_or(first))
}

/// Whether the actor is the contract's issuer (or acts for it), or staff.
fn is_issuer(ctx: &impl Asks, c: &EconomicContract) -> bool {
    if is_admin(ctx.world(), ctx.asker()) {
        return true;
    }
    api::WorldAuth { w: ctx.world() }.acts_for(&PrincipalId::Object(ctx.asker()), &c.issuer)
}

// ---- draft-time editing ---------------------------------------------------

/// Fetch a contract whose consent surface the actor may still edit.
///
/// `Draft` is always editable by the issuer. An `Offered` contract is editable only
/// while its **roster is open** and nobody has accepted yet — 08e answers 5/7: the
/// first acceptance freezes the roster snapshot and the exact shares, because a
/// runner who funded escrow agreed to a specific set of counterparties and a
/// specific split, and adding one afterwards dilutes what they signed. After that
/// the sanctioned route is `@contract/amend`, which refunds and re-collects.
fn editable(ctx: &Ctx<'_>, s: &str) -> Result<EconomicContract, CmdError> {
    let c = contract_of(ctx, s)?;
    if !is_issuer(ctx, &c) {
        return Err(CmdError::msg(NO_SUCH));
    }
    match c.state {
        ContractState::Draft => Ok(c),
        ContractState::Offered if !c.roster_locked && c.acceptances.is_empty() => Ok(c),
        ContractState::Offered => Err(CmdError::msg(format!(
            "Contract #{}'s roster is locked: {} party/parties have already accepted these exact \
             terms. Amend it (@contract/amend #{}), which refunds their escrow and re-collects \
             every acceptance.",
            c.id,
            c.acceptances.len(),
            c.id
        ))),
        _ => Err(CmdError::msg(format!(
            "Contract #{} is no longer being drafted.",
            c.id
        ))),
    }
}

/// Persist an edited contract, re-freezing its consent hash while it is still open
/// for editing so `consent_intact()` never reads a draft as tampered-with.
///
/// **An `Offered` contract is re-validated here** (E4b2 verify fold, M7).
/// `@contract/roster <id>=open` puts an offered contract back under the builders, and
/// every builder then re-signed the surface with no feasibility check at all: an
/// offer that had passed `check_offerable` could be edited into one that could never
/// settle — an infeasible split, an account that had since closed, a `Manual`
/// deadline — and the parties would be looking at a live offer that would refuse
/// every acceptance or strand its escrow. Re-validating is the same gate `/offer`
/// runs, and the parties are told their offer moved, because it did.
fn save_open(ctx: &mut Ctx<'_>, mut c: EconomicContract) -> Result<ContractId, CmdError> {
    scoped::stamp_attachment(ctx, &mut c).map_err(|_| CmdError::msg(NO_SUCH))?;
    c.consent_hash = consent_hash(&c.issuer, &c.consent);
    c.revision = c.revision.saturating_add(1);
    let id = c.id;
    if c.state == ContractState::Offered {
        let verdict = {
            let store = ctx
                .w
                .module_state::<EconomyStore>()
                .ok_or_else(|| CmdError::msg("No economy."))?;
            let outcomes = store.canon_outcome_kinds();
            crate::contract::check_structure(&c, &outcomes)
                .and_then(|()| check_offerable(&c, store.snapshot()))
        };
        if let Err(e) = verdict {
            return Err(contract_refusal(ctx, &c, &e));
        }
    }
    let offered = c.state == ContractState::Offered;
    let parties = c.consent.parties.clone();
    api::put_contract(ctx, c).map_err(|error| CmdError::msg(error.to_string()))?;
    if offered {
        for p in &parties {
            notify(
                ctx,
                p,
                &format!("Contract #{id}'s offered terms have changed (@contract/show #{id})."),
            );
        }
    }
    ctx.gate_on_durable_ack();
    Ok(id)
}

/// Persist a contract whose consent surface must NOT be re-hashed (anything from
/// `Offer` onwards: the hash is what the acceptances bind to).
fn prepare_save(
    ctx: &Ctx<'_>,
    mut contract: EconomicContract,
) -> Result<api::LegacyContractWrite, EconomyError> {
    contract.revision = contract.revision.saturating_add(1);
    api::prepare_contract_write(ctx, contract)
}

fn save(ctx: &mut Ctx<'_>, contract: EconomicContract) -> Result<ContractId, EconomyError> {
    let id = contract.id;
    let prepared = prepare_save(ctx, contract)?;
    api::install_contract_write(ctx, prepared);
    Ok(id)
}

fn report_contract_write_refusal(ctx: &mut Ctx<'_>, error: &EconomyError) {
    tracing::error!(%error, "economy: legacy contract document refused before publication");
    info(ctx, error.to_string());
}

// ---- @contract/draft ------------------------------------------------------

fn contract_draft(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/draft <name> [scope=<id>]";
    let raw = ctx.args.raw().to_string();
    let (rest, opts) = parse_opts(&raw, &["scope"]);
    let name = rest.trim().to_string();
    if name.is_empty() {
        return Err(CmdError::msg(USAGE));
    }
    if name.len() > MAX_CONTRACT_NAME_BYTES {
        return Err(CmdError::msg("That name is too long."));
    }
    let scope = match opts.get("scope") {
        None => None,
        Some(s) => Some(parse_scope(s).ok_or_else(|| CmdError::msg("No such scope."))?),
    };
    // An org contract is issued BY the organization, and drafting one needs
    // `contract.draft` on that compartment — the org's own authorization, not the
    // drafter's personal standing.
    let issuer = match scope {
        None => PrincipalId::Object(ctx.actor),
        Some(s) => {
            let org = ctx
                .w
                .module_state::<mush_org::OrgStore>()
                .and_then(|st| st.state().scope(s).map(|sc| sc.org))
                .ok_or_else(|| CmdError::msg("No such scope."))?;
            if !is_admin(ctx.w, ctx.actor)
                && !api::holds_capability(ctx.w, ctx.actor, "contract.draft", s)
            {
                return Err(CmdError::msg("No such scope."));
            }
            PrincipalId::Organization(org)
        }
    };
    // §9's cap, counted over NON-TERMINAL contracts: a terminal one costs nothing to
    // keep, and an issuer who cannot open a seventeenth draft can still read the
    // sixteen they have.
    // P2-MOD-11: count per-creator quotas against the immutable `created_by`
    // metadata (never the mutable cosmetic `c.roles.author` field).
    let (open, authored_open) = ctx.w.module_state::<EconomyStore>().map_or((0, 0), |st| {
        let snap = st.snapshot();
        let mut by_issuer = 0usize;
        let mut by_creator = 0usize;
        for c in snap.live_contracts() {
            if !counts_as_trade(c) {
                continue;
            }
            if c.issuer == issuer {
                by_issuer += 1;
            }
            if created_by_of(snap, c) == Some(ctx.actor) {
                by_creator += 1;
            }
        }
        (by_issuer, by_creator)
    });
    if open >= MAX_OPEN_CONTRACTS_PER_ISSUER {
        return Err(CmdError::msg(format!(
            "That issuer already has {open} contracts open (the cap is \
             {MAX_OPEN_CONTRACTS_PER_ISSUER}). Settle, cancel or let some expire first."
        )));
    }
    if !is_admin(ctx.w, ctx.actor) && authored_open >= MAX_OPEN_CONTRACTS_PER_ISSUER {
        return Err(CmdError::msg(format!(
            "You already have {authored_open} drafted/open contracts (the cap is \
             {MAX_OPEN_CONTRACTS_PER_ISSUER}). Settle, cancel or let some expire first."
        )));
    }
    let now = ctx.w.now();
    let id = {
        let store = ctx
            .w
            .module_state_mut::<EconomyStore>()
            .ok_or_else(|| CmdError::msg("No economy."))?;
        store.alloc_contract().ok_or_else(|| {
            CmdError::msg("The contract-id allocator is exhausted; nothing was created.")
        })?
    };
    let consent = ConsentSurface {
        fact_consent: None,
        managed: None,
        parties: vec![issuer.clone()],
        terms: ContractTerms {
            consideration: Vec::new(),
            deliverables: Vec::new(),
            split: Vec::new(),
            // Until `@contract/remainder` says otherwise, a floored remainder has
            // nowhere to go. `check_offerable` refuses the offer, which is the point:
            // a contract must say where every minor unit lands before it is signed.
            remainder_to: AccountId(u64::MAX),
            on_expiry: Expiry::Refund,
            outcomes: Vec::new(),
        },
        conditions: Vec::new(),
        deadline: None,
        visibility: EconomicVisibility::Parties,
        scope,
        adjudicator: None,
        evidence: Vec::new(),
    };
    let c = EconomicContract {
        id,
        issuer: issuer.clone(),
        name: SmolStr::new(&name),
        consent_hash: consent_hash(&issuer, &consent),
        consent,
        acceptances: Vec::new(),
        satisfied: Vec::new(),
        escrow: Vec::new(),
        state: ContractState::Draft,
        settle_attempts: 0,
        created_at: now,
        amendments: 0,
        generation_started_at: now,
        disputed_at: None,
        canon_published: None,
        roster_locked: false,
        deposits: Vec::new(),
        agreements: Vec::new(),
        pending: None,
        roles: ContractRoles {
            author: Some(PrincipalId::Object(ctx.actor)),
            ..ContractRoles::default()
        },
        revision: 1,
        real_deadline_extension_secs: 0,
        paused_real_remaining_secs: None,
    };
    api::put_contract(ctx, c).map_err(|error| CmdError::msg(error.to_string()))?;
    let meta = ctx
        .w
        .module_state::<EconomyStore>()
        .map(EconomyStore::meta_doc);
    if let Some(meta) = meta {
        api::persist_meta(ctx.out, meta);
    }
    info(ctx, format!("Contract #{id} drafted: \"{name}\"."));
    info(
        ctx,
        format!(
            "Build it with @contract/party, /pay, /split, /remainder, /condition, then \
             @contract/offer #{id}. A draft is collected after {} days.",
            DRAFT_TTL_SECS / 86_400
        ),
    );
    ctx.gate_on_durable_ack();
    Ok(())
}

// ---- the consent-surface builders -----------------------------------------

/// Whether `ctx.actor` stands for organization principal `p` (by `acts_for` or
/// `contract.accept`/`contract.draft` on the organization's live root compartment).
fn actor_stands_for_org(ctx: &Ctx<'_>, p: &PrincipalId) -> bool {
    let me = PrincipalId::Object(ctx.actor);
    if (api::WorldAuth { w: ctx.w }).acts_for(&me, p) {
        return true;
    }
    let PrincipalId::Organization(org) = p else {
        return false;
    };
    let Some(org_store) = ctx.w.module_state::<mush_org::OrgStore>() else {
        return false;
    };
    let Some(root) = org_store.state().org(*org).map(|o| o.root_scope) else {
        return false;
    };
    api::scope_coherent(ctx.w, Some(root), p)
        && (api::holds_capability(ctx.w, ctx.actor, "contract.accept", root)
            || api::holds_capability(ctx.w, ctx.actor, "contract.draft", root))
}

/// External organizations on `c` that `ctx.actor` does not stand for and that have not
/// accepted `c` (P2-MOD-12).
fn unconsented_external_orgs(ctx: &Ctx<'_>, c: &EconomicContract) -> Vec<mush_org::OrgId> {
    if is_admin(ctx.w, ctx.actor) {
        return Vec::new();
    }
    let mut out: Vec<mush_org::OrgId> = Vec::new();
    for p in &c.consent.parties {
        let PrincipalId::Organization(org) = p else {
            continue;
        };
        if out.contains(org) {
            continue;
        }
        if actor_stands_for_org(ctx, p) {
            continue;
        }
        let accepted = c
            .acceptances
            .iter()
            .any(|a| principal_key(&a.party) == principal_key(p));
        if !accepted {
            out.push(*org);
        }
    }
    out
}

/// P2-MOD-12: external organizations whose officer notice fan-out should be suppressed
/// when a non-staff actor self-cancels (`Draft`/`Offered` -> `Cancelled`) or self-amends
/// (`Offered` -> `Draft`) an unmanaged contract that those external orgs never accepted.
pub(crate) fn suppressed_external_orgs_for_transition(
    ctx: &Ctx<'_>,
    before: Option<&EconomicContract>,
    after: &EconomicContract,
) -> Vec<mush_org::OrgId> {
    if is_admin(ctx.w, ctx.actor) || after.consent.managed.is_some() {
        return Vec::new();
    }
    let Some(before) = before else {
        return Vec::new();
    };
    let is_self_cancel_or_amend =
        matches!(before.state, ContractState::Draft | ContractState::Offered)
            && matches!(after.state, ContractState::Cancelled | ContractState::Draft);
    if !is_self_cancel_or_amend {
        return Vec::new();
    }
    unconsented_external_orgs(ctx, before)
}

/// P2-MOD-12: enforce the per-actor/per-target-org sliding-window offer rate limit so
/// `Draft -> Offer -> Cancel`/`Amend` churn cannot flood external org officer inboxes or
/// FIFO-evict offline notice queues.
fn check_external_org_offer_rate_limit(
    ctx: &Ctx<'_>,
    c: &EconomicContract,
) -> Result<Vec<mush_org::OrgId>, CmdError> {
    let targets = unconsented_external_orgs(ctx, c);
    if targets.is_empty() {
        return Ok(targets);
    }
    let now = ctx.w.now();
    if let Some(store) = ctx.w.module_state::<EconomyStore>() {
        for &org in &targets {
            if store.ext_org_offers_in_window(ctx.actor, org, now)
                >= MAX_EXTERNAL_ORG_OFFERS_PER_WINDOW
            {
                return Err(CmdError::msg(format!(
                    "You have offered too many contracts to that organization recently (limit \
                     {MAX_EXTERNAL_ORG_OFFERS_PER_WINDOW} per {} minutes); wait before offering \
                     another.",
                    EXTERNAL_ORG_OFFER_WINDOW_SECS / 60
                )));
            }
        }
    }
    Ok(targets)
}

/// Bound unconsented organization fan-out on non-staff contracts.
///
/// Every organization party on a contract can fan out `ContractChanged`
/// notices to up to [`crate::notice::MAX_NOTICE_HOLDERS`] officers. Without a
/// cap, a non-staff actor could name up to `MAX_PARTIES - 1` arbitrary
/// organizations on a single contract (or open `MAX_OPEN_CONTRACTS_PER_ISSUER`
/// separate unaccepted contracts against one organization) to trigger hundreds
/// of unconsented officer notices.
///
/// Staff remain unrestricted up to [`MAX_PARTIES`]. For non-staff actors:
/// - At most [`MAX_ORG_PARTIES_PER_CONTRACT`] total organization parties per
///   contract (permitting an org-to-org deal between the actor's own org and
///   one counterparty org).
/// - At most [`MAX_UNCONSENTED_ORG_PARTIES`] organization party that the actor
///   does not act for (and that has not already accepted the contract).
/// - At most [`MAX_UNACCEPTED_CONTRACTS_PER_EXTERNAL_ORG`] open, unaccepted
///   contracts by the same issuer or author naming any single external
///   organization they do not act for.
fn check_org_party_caps(
    ctx: &Ctx<'_>,
    c: &EconomicContract,
    adding: Option<&PrincipalId>,
) -> Result<(), CmdError> {
    if is_admin(ctx.w, ctx.actor) {
        return Ok(());
    }
    let mut org_parties: Vec<&PrincipalId> = c
        .consent
        .parties
        .iter()
        .filter(|p| matches!(p, PrincipalId::Organization(_)))
        .collect();
    if let Some(p) = adding
        && matches!(p, PrincipalId::Organization(_))
        && !org_parties
            .iter()
            .any(|existing| principal_key(existing) == principal_key(p))
    {
        org_parties.push(p);
    }
    if org_parties.len() > MAX_ORG_PARTIES_PER_CONTRACT {
        return Err(CmdError::msg(format!(
            "A contract may name at most {MAX_ORG_PARTIES_PER_CONTRACT} organizations as parties."
        )));
    }
    let is_unconsented = |p: &PrincipalId| {
        !actor_stands_for_org(ctx, p)
            && !c
                .acceptances
                .iter()
                .any(|a| principal_key(&a.party) == principal_key(p))
    };
    let unconsented: Vec<&PrincipalId> = org_parties
        .into_iter()
        .filter(|p| is_unconsented(p))
        .collect();
    if unconsented.len() > MAX_UNCONSENTED_ORG_PARTIES {
        return Err(CmdError::msg(format!(
            "A contract may name at most {MAX_UNCONSENTED_ORG_PARTIES} organization you do not act for."
        )));
    }
    if unconsented.is_empty() {
        return Ok(());
    }
    let Some(store) = ctx.w.module_state::<EconomyStore>() else {
        return Ok(());
    };
    let snap = store.snapshot();
    for org_party in unconsented {
        let target_key = principal_key(org_party);
        let existing = snap
            .live_contracts()
            .filter(|x| x.id != c.id && !x.state.is_terminal())
            .filter(|x| {
                principal_key(&x.issuer) == principal_key(&c.issuer)
                    || created_by_of(snap, x) == Some(ctx.actor)
            })
            .filter(|x| {
                x.consent
                    .parties
                    .iter()
                    .any(|p| principal_key(p) == target_key)
                    && !x
                        .acceptances
                        .iter()
                        .any(|a| principal_key(&a.party) == target_key)
            })
            .count();
        if existing >= MAX_UNACCEPTED_CONTRACTS_PER_EXTERNAL_ORG {
            return Err(CmdError::msg(format!(
                "You already have {MAX_UNACCEPTED_CONTRACTS_PER_EXTERNAL_ORG} unaccepted open \
                 contracts naming that organization."
            )));
        }
    }
    Ok(())
}

/// Immutable creator attribution for quota and rate-limit accounting
/// (P2-MOD-11). Reads the write-once `created_by` metadata recorded when the
/// contract was first created, falling back only to `c.issuer` when `c.issuer`
/// is an object principal (for legacy persisted records predating `created_by`).
/// Never consults the mutable cosmetic `c.roles.author` field.
fn created_by_of(snap: &crate::snapshot::EconomySnapshot, c: &EconomicContract) -> Option<ObjId> {
    snap.contract_creator(c.id).or(match c.issuer {
        PrincipalId::Object(o) => Some(o),
        _ => None,
    })
}

fn build_party(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/party <id>=<principal>";
    let mut c = editable(ctx, ctx.args.lhs())?;
    let rhs = ctx
        .args
        .rhs()
        .ok_or_else(|| CmdError::msg(USAGE))?
        .to_string();
    let who = parse_principal(ctx, &rhs).ok_or_else(|| CmdError::msg("No such principal."))?;
    // E6a step 1 (M4): a `System` principal is never a party (`check_structure`
    // refuses it at offer too); the text is the unresolvable-principal one.
    if matches!(who, PrincipalId::System(_)) {
        return Err(CmdError::msg("No such principal."));
    }
    if c.consent
        .parties
        .iter()
        .any(|p| principal_key(p) == principal_key(&who))
    {
        return Err(CmdError::msg("That principal is already a party."));
    }
    if c.consent.parties.len() >= MAX_PARTIES {
        return Err(CmdError::msg(format!(
            "A contract may name at most {MAX_PARTIES} parties."
        )));
    }
    check_org_party_caps(ctx, &c, Some(&who))?;
    c.consent.parties.push(who.clone());
    let rendered = render_principal(ctx, &who);
    let id = save_open(ctx, c)?;
    info(ctx, format!("Contract #{id}: {rendered} is now a party."));
    Ok(())
}

/// `@contract/pay <id>=<account> <amount>` — what that account escrows at acceptance.
///
/// **Two rules, both from the E4b2 verify fold's A1.**
///
/// (a) The issuer may name only an account they [`may_view_account`]. `/pay` used to
/// answer three different ways for an id the drafter had no standing over — "No such
/// account." for a missing one, the same text for a closed one, and *success* for a
/// live one, whose owner it then printed — which made it an existence-and-owner oracle
/// over every wallet in the game, driveable from a throwaway draft.
///
/// (b) A **listed party** may add their own consideration to a `Draft`, naming an
/// account they may view. That is the other half: with (a) alone, a payer whose wallet
/// the Johnson cannot see could never be written into the contract at all, and the
/// answer to "who pays" would have quietly become "only people whose finances the
/// drafter can read". Self-consideration keeps the disclosure where it belongs — the
/// payer discloses their own account, to a contract they are already named on.
fn build_pay(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/pay <id>=<account> <amount>";
    const HIDDEN: &str = "No such account.";
    let seen = contract_of(ctx, ctx.args.lhs())?;
    let rhs = ctx
        .args
        .rhs()
        .ok_or_else(|| CmdError::msg(USAGE))?
        .to_string();
    let mut words = rhs.split_whitespace();
    let account = words
        .next()
        .and_then(parse_account)
        .ok_or_else(|| CmdError::msg(USAGE))?;
    let amount = words
        .next()
        .and_then(parse_amount)
        .ok_or_else(|| CmdError::msg(USAGE))?;
    if amount.is_zero() || amount.is_negative() {
        return Err(CmdError::msg("A consideration must be positive."));
    }
    // Rule (a)/(b) share one gate: an account the actor may not VIEW renders exactly
    // like one that does not exist, before anything else is decided.
    if !may_view_account(ctx.w, ctx.actor, account) {
        return Err(CmdError::msg(HIDDEN));
    }
    // The payer is whoever OWNS the account: the accountable escrow principal is a
    // fact about the wallet, never a claim the drafter makes (08e answer 4).
    let owner = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or_else(|| CmdError::msg("No economy."))?;
        let a = store
            .snapshot()
            .account(account)
            .ok_or_else(|| CmdError::msg(HIDDEN))?;
        if a.status != AccountStatus::Active {
            return Err(CmdError::msg(HIDDEN));
        }
        // E6a step 1 (M4 / D-E6-4): a `System`-owned account is never a payer — a
        // faucet is not a party, and nobody could accept for it. Decided on the
        // account's OWNER before the surface is touched, and rendered as the
        // account's own existence-hiding text, never a faucet-shaped message: a
        // faucet's existence is exactly what a probe would be after.
        if matches!(a.owner, PrincipalId::System(_)) {
            return Err(CmdError::msg(HIDDEN));
        }
        a.owner.clone()
    };
    let mut c = if is_issuer(ctx, &seen) {
        editable(ctx, ctx.args.lhs())?
    } else {
        // A party's self-consideration: a `Draft` only, and only their own account —
        // adding somebody else's wallet is the issuer's job, and adding one to an
        // offer people have already read would change what they are accepting.
        acting_party(ctx, &seen, "contract.accept")
            .filter(|p| principal_key(p) == principal_key(&owner))
            .ok_or_else(|| CmdError::msg(NO_SUCH))?;
        if seen.state != ContractState::Draft {
            return Err(CmdError::msg(format!(
                "Contract #{} is no longer being drafted; ask its issuer to amend it.",
                seen.id
            )));
        }
        seen
    };
    if c.consent.terms.consideration.len() >= MAX_SHARES {
        return Err(CmdError::msg("Too many considerations."));
    }
    // E6a step 1 (A′): a consideration a `Held` escrow hold backs stands under a
    // surviving acceptance, and its author consented to exactly that amount. Changing
    // it would leave the acceptance binding money the surface no longer names; the
    // route out is a cancellation, which releases it.
    let backed = ctx.w.module_state::<EconomyStore>().is_some_and(|store| {
        let (claims, _) = crate::contract::qualifying_claims(&c, store.snapshot());
        c.consent
            .terms
            .consideration
            .iter()
            .enumerate()
            .any(|(i, x)| {
                x.account == account && x.amount != amount && claims.iter().any(|(_, k)| *k == i)
            })
    });
    if backed {
        return Err(CmdError::msg(format!(
            "Contract #{}: account #{account}'s consideration is backed by escrow that stands \
             under an acceptance and cannot be changed; @contract/cancel #{} releases it.",
            c.id, c.id
        )));
    }
    c.consent
        .terms
        .consideration
        .retain(|x| x.account != account);
    c.consent.terms.consideration.push(Consideration {
        from: owner.clone(),
        account,
        amount,
    });
    // The payer role defaults to the first consideration's owner, and stays whatever
    // `@contract/role` last said.
    if c.roles.payer.is_none() {
        c.roles.payer = Some(owner);
    }
    let id = save_open(ctx, c)?;
    let rendered = money_on(ctx, account, amount);
    info(
        ctx,
        format!("Contract #{id}: account #{account} escrows {rendered} at acceptance."),
    );
    Ok(())
}

/// Whether account `a` is already named on `c`'s own consent terms (excluding the
/// unset `AccountId(0)` placeholder). Used by [`known_contract_account`] after
/// verifying `a` is `Active` and non-`System`, so an issuer editing an already-populated
/// draft (e.g. preserving an organization treasury forfeit destination on an amended
/// claim-fee contract) neither gets locked out nor gains an existence oracle.
fn account_already_on_contract(c: &EconomicContract, a: AccountId) -> bool {
    if a.0 == 0 {
        return false;
    }
    let terms = &c.consent.terms;
    terms.remainder_to == a
        || matches!(terms.on_expiry, Expiry::Forfeit { to } if to == a)
        || terms.consideration.iter().any(|con| con.account == a)
        || terms.split.iter().any(|s| s.to == a)
        || terms
            .outcomes
            .iter()
            .any(|o| o.payouts.iter().any(|p| p.to == a))
        || terms.deliverables.iter().any(|d| {
            matches!(
                d,
                Deliverable::Obligation { template }
                    if template.debit_account == a || template.credit_account == a
            )
        })
}

/// Whether `ctx.actor` has standing to name account `a` in a contract builder
/// (`@contract/deliver obligation`, `/split`, `/remainder`, `/deadline forfeit=`,
/// `/outcome pay=`) without creating an existence oracle (E4c D1 + P2-MOD-13).
///
/// Admits:
/// - any account the actor satisfies [`may_view_account`] on (staff, owner, or
///   `economy.account.view` on its live scope);
/// - an `Active` non-`System` account already referenced on `c`'s own terms (so
///   amending a system- or org-populated draft to preserve existing payout/forfeit
///   accounts works while closed accounts still fail uniformly); OR
/// - an `Active` personal (`Object`) account owned by a party already named on `c`.
///
/// Hidden organization compartments not already on `c`, `System` faucets/sinks,
/// inactive/closed accounts, and non-party stranger accounts are all refused
/// uniformly with `"No such account."`.
fn known_contract_account(ctx: &Ctx<'_>, c: &EconomicContract, a: AccountId) -> bool {
    if may_view_account(ctx.w, ctx.actor, a) {
        return true;
    }
    let Some(store) = ctx.w.module_state::<EconomyStore>() else {
        return false;
    };
    let Some(acct) = store.snapshot().account(a) else {
        return false;
    };
    if acct.status != AccountStatus::Active || matches!(acct.owner, PrincipalId::System(_)) {
        return false;
    }
    if account_already_on_contract(c, a) {
        return true;
    }
    if !matches!(acct.owner, PrincipalId::Object(_)) {
        return false;
    }
    c.consent
        .parties
        .iter()
        .chain(std::iter::once(&c.issuer))
        .any(|p| principal_key(p) == principal_key(&acct.owner))
}

/// P2-MOD-13: standing/viewability check for `title` and `collateral` deliverables.
/// Non-staff must be able to view the asset (`may_view_asset`) AND the asset must be
/// `Active` and currently titled to `from`; any failure returns uniform `"No such asset."`.
fn require_viewable_deliver_asset(
    ctx: &mut Ctx<'_>,
    object: ObjId,
    from: &PrincipalId,
) -> Result<(), CmdError> {
    if is_admin(ctx.w, ctx.actor) {
        return Ok(());
    }
    let ok = may_view_asset(ctx.w, ctx.actor, object)
        && ctx.w.module_state::<EconomyStore>().is_some_and(|store| {
            store.snapshot().asset(object).is_some_and(|a| {
                a.lifecycle == AssetLifecycle::Active
                    && principal_key(&a.title_owner) == principal_key(from)
            })
        });
    if !ok {
        crate::commands::note_refusal(ctx, true);
        return Err(CmdError::msg("No such asset."));
    }
    Ok(())
}

fn build_deliver(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/deliver <id>=title <obj> <from>-><to> | deposit <obj> \
                         <vault> | collateral <obj> <from> | obligation <debit> <credit> <amount> \
                         every=<secs>";
    let seen = contract_of(ctx, ctx.args.lhs())?;
    let rhs = ctx
        .args
        .rhs()
        .ok_or_else(|| CmdError::msg(USAGE))?
        .to_string();
    let (rest, opts) = parse_opts(&rhs, &["every", "grace"]);
    let mut words = rest.split_whitespace();
    let kind = words.next().unwrap_or("").to_ascii_lowercase();
    let (mut c, deliverable) = match kind.as_str() {
        "title" => {
            let object = asset_target(ctx, words.next().unwrap_or(""))?;
            let pair: String = words.collect::<Vec<_>>().join(" ");
            let (from, to) = split_arrow(&pair).ok_or_else(|| CmdError::msg(USAGE))?;
            let from =
                parse_principal(ctx, &from).ok_or_else(|| CmdError::msg("No such principal."))?;
            let to =
                parse_principal(ctx, &to).ok_or_else(|| CmdError::msg("No such principal."))?;
            require_viewable_deliver_asset(ctx, object, &from)?;
            let c = if is_issuer(ctx, &seen) {
                editable(ctx, ctx.args.lhs())?
            } else {
                // Mirror `build_pay`'s listed-party self-contribution rule so a listed
                // seller can attach their own titled asset to a buyer-drafted `Draft`
                // without granting the buyer an asset existence oracle.
                acting_party(ctx, &seen, "contract.accept")
                    .filter(|p| principal_key(p) == principal_key(&from))
                    .ok_or_else(|| CmdError::msg(NO_SUCH))?;
                if seen.state != ContractState::Draft {
                    return Err(CmdError::msg(format!(
                        "Contract #{} is no longer being drafted; ask its issuer to amend it.",
                        seen.id
                    )));
                }
                seen
            };
            (c, Deliverable::TitleTransfer { object, from, to })
        }
        "deposit" => {
            let c = editable(ctx, ctx.args.lhs())?;
            let object = asset_target(ctx, words.next().unwrap_or(""))?;
            // The same draft-time viewability gate `/condition deposit` runs (A2).
            let Some(vault) = words.next().and_then(parse_vault_id) else {
                return Err(CmdError::msg("No such vault."));
            };
            if !may_view_vault(ctx.w, ctx.actor, vault) {
                crate::commands::note_refusal(ctx, true);
                return Err(CmdError::msg("No such vault."));
            }
            (c, Deliverable::DepositInto { object, vault })
        }
        "collateral" => {
            let object = asset_target(ctx, words.next().unwrap_or(""))?;
            let from = words
                .next()
                .and_then(|s| parse_principal(ctx, s))
                .ok_or_else(|| CmdError::msg("No such principal."))?;
            require_viewable_deliver_asset(ctx, object, &from)?;
            let c = if is_issuer(ctx, &seen) {
                editable(ctx, ctx.args.lhs())?
            } else {
                acting_party(ctx, &seen, "contract.accept")
                    .filter(|p| principal_key(p) == principal_key(&from))
                    .ok_or_else(|| CmdError::msg(NO_SUCH))?;
                if seen.state != ContractState::Draft {
                    return Err(CmdError::msg(format!(
                        "Contract #{} is no longer being drafted; ask its issuer to amend it.",
                        seen.id
                    )));
                }
                seen
            };
            (c, Deliverable::Collateral { object, from })
        }
        "obligation" => {
            let c = editable(ctx, ctx.args.lhs())?;
            let debit = words
                .next()
                .and_then(parse_account)
                .ok_or_else(|| CmdError::msg(USAGE))?;
            let credit = words
                .next()
                .and_then(parse_account)
                .ok_or_else(|| CmdError::msg(USAGE))?;
            let amount = words
                .next()
                .and_then(parse_amount)
                .ok_or_else(|| CmdError::msg(USAGE))?;
            if amount.is_zero() || amount.is_negative() {
                return Err(CmdError::msg("An obligation amount must be positive."));
            }
            let min_every = crate::contract::MIN_PLAYER_OBLIGATION_EVERY_SECS;
            let every = opts
                .get("every")
                .and_then(|s| s.parse::<i64>().ok())
                .filter(|n| *n >= min_every)
                .ok_or_else(|| {
                    CmdError::msg(format!("every= must be at least {min_every} seconds."))
                })?;
            let grace = opts
                .get("grace")
                .and_then(|s| s.parse::<u8>().ok())
                .unwrap_or(crate::DEFAULT_GRACE_PERIODS);
            let hidden = |ctx: &mut Ctx<'_>, detail: &str| -> CmdError {
                refuse_named(
                    ctx,
                    NamedResource::Account(debit),
                    [NamedResource::Account(credit)],
                    detail.to_string(),
                )
            };
            if !known_contract_account(ctx, &c, debit) || !known_contract_account(ctx, &c, credit) {
                crate::commands::note_refusal(ctx, true);
                return Err(CmdError::msg("No such account."));
            }
            let (debtor, creditor) = {
                let store = ctx
                    .w
                    .module_state::<EconomyStore>()
                    .ok_or_else(|| CmdError::msg("No economy."))?;
                let snap = store.snapshot();
                let (Some(d), Some(cr)) =
                    (snap.account(debit).cloned(), snap.account(credit).cloned())
                else {
                    return Err(hidden(ctx, "No such account."));
                };
                if matches!(d.owner, PrincipalId::System(_)) {
                    return Err(hidden(
                        ctx,
                        "A system source/sink cannot be the debit side of an obligation: that would \
                         be a standing mint.",
                    ));
                }
                (d.owner.clone(), cr.owner.clone())
            };
            let now = ctx.w.now();
            (
                c,
                Deliverable::Obligation {
                    template: Box::new(ObligationTemplate {
                        debtor,
                        creditor,
                        debit_account: debit,
                        credit_account: credit,
                        amount,
                        schedule: EconomicSchedule::every(now.saturating_add(every), every),
                        grace: GracePolicy::new(grace),
                        notify_on_success: false,
                    }),
                },
            )
        }
        _ => return Err(CmdError::msg(USAGE)),
    };
    if c.consent.terms.deliverables.len() >= MAX_DELIVERABLES {
        return Err(CmdError::msg(format!(
            "At most {MAX_DELIVERABLES} deliverables."
        )));
    }
    c.consent.terms.deliverables.push(deliverable);
    let n = c.consent.terms.deliverables.len() - 1;
    let id = save_open(ctx, c)?;
    info(
        ctx,
        format!("Contract #{id}: deliverable {n} recorded ({kind})."),
    );
    Ok(())
}

/// Split `<a>-><b>` or `<a>→<b>` — the arrow §5 writes with, and the ASCII one a
/// terminal can actually type.
fn split_arrow(s: &str) -> Option<(String, String)> {
    for sep in ["->", "→"] {
        if let Some((a, b)) = s.split_once(sep) {
            return Some((a.trim().to_string(), b.trim().to_string()));
        }
    }
    None
}

/// `<exact>` (a bare number) or `<N>‰` / `<N>pm` (a permille).
fn parse_share(s: &str) -> Option<Share> {
    let t = s.trim();
    for suffix in ["‰", "pm", "permille"] {
        if let Some(n) = t.strip_suffix(suffix) {
            return n
                .trim()
                .parse::<u32>()
                .ok()
                .filter(|p| *p <= PERMILLE)
                .map(Share::Permille);
        }
    }
    parse_amount(t)
        .filter(|a| !a.is_negative())
        .map(Share::Exact)
}

fn build_split(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/split <id>=<acct> <exact|N‰> [<acct> <share> …]";
    let mut c = editable(ctx, ctx.args.lhs())?;
    let rhs = ctx
        .args
        .rhs()
        .ok_or_else(|| CmdError::msg(USAGE))?
        .to_string();
    let shares = parse_shares(&rhs).ok_or_else(|| CmdError::msg(USAGE))?;
    if shares.is_empty() || shares.len() > MAX_SHARES {
        return Err(CmdError::msg(USAGE));
    }
    // P2-MOD-13: standing/viewability gate on every split account BEFORE `save_open`.
    for s in &shares {
        if !known_contract_account(ctx, &c, s.to) {
            crate::commands::note_refusal(ctx, true);
            return Err(CmdError::msg("No such account."));
        }
    }
    c.consent.terms.split = shares;
    let n = c.consent.terms.split.len();
    let id = save_open(ctx, c)?;
    info(
        ctx,
        format!("Contract #{id}: the split now has {n} share(s)."),
    );
    Ok(())
}

/// `<acct> <share> [<acct> <share> …]`, or the comma form `<acct>:<share>,…`.
fn parse_shares(s: &str) -> Option<Vec<PayoutShare>> {
    let mut out: Vec<PayoutShare> = Vec::new();
    if s.contains(':') {
        for part in s.split(',') {
            let (a, sh) = part.split_once(':')?;
            out.push(PayoutShare {
                to: parse_account(a)?,
                share: parse_share(sh)?,
            });
        }
        return Some(out);
    }
    let words: Vec<&str> = s.split_whitespace().collect();
    if words.is_empty() || !words.len().is_multiple_of(2) {
        return None;
    }
    for pair in words.chunks(2) {
        let (a, sh) = (pair.first()?, pair.get(1)?);
        out.push(PayoutShare {
            to: parse_account(a)?,
            share: parse_share(sh)?,
        });
    }
    Some(out)
}

fn build_remainder(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let mut c = editable(ctx, ctx.args.lhs())?;
    let rhs = ctx.args.rhs().unwrap_or("").to_string();
    let account = parse_account(&rhs).ok_or_else(|| CmdError::msg("No such account."))?;
    // P2-MOD-13: standing/viewability gate on remainder account BEFORE `save_open`.
    if !known_contract_account(ctx, &c, account) {
        crate::commands::note_refusal(ctx, true);
        return Err(CmdError::msg("No such account."));
    }
    c.consent.terms.remainder_to = account;
    let id = save_open(ctx, c)?;
    info(
        ctx,
        format!("Contract #{id}: the floored remainder goes to account #{account}."),
    );
    Ok(())
}

/// `party:<principal>` | `cap:<capability>[:<scope>]` | `staff` | `canon:<kind>:<source>`
///
/// The canon source is **mandatory** (E4c verify fold, E2): `canon:scene.outcome`
/// with no source accepted every record of that kind, which is the broad match E5's
/// owner answer 20 exists to refuse — one front's outcome would have discharged
/// another front's contract.
fn parse_attestor(ctx: &Ctx<'_>, s: &str) -> Option<AttestorSet> {
    let t = s.trim();
    if t.eq_ignore_ascii_case("staff") {
        return Some(AttestorSet::Staff);
    }
    if let Some(rest) = t.strip_prefix("party:") {
        return parse_principal(ctx, rest).map(AttestorSet::Party);
    }
    if let Some(rest) = t.strip_prefix("cap:") {
        let mut parts = rest.splitn(2, ':');
        let capability = CapabilityId::new(parts.next()?)?;
        let scope = parts.next().and_then(parse_scope);
        return Some(AttestorSet::Capability { scope, capability });
    }
    if let Some(rest) = t.strip_prefix("canon:") {
        let (kind, source) = rest.split_once(':')?;
        if kind.is_empty()
            || source.is_empty()
            || kind.len() > MAX_OUTCOME_NAME_BYTES
            || source.len() > MAX_OUTCOME_NAME_BYTES
        {
            return None;
        }
        return Some(AttestorSet::Canon {
            kind: SmolStr::new(kind),
            source: Some(SmolStr::new(source)),
        });
    }
    None
}

fn build_condition(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/condition <id>=attest <who> | deposit <obj> <vault> | \
                         title <obj> <principal> | fact <provider> <kind> <id> [revision=<u64>] | \
                         before <secs|ic:secs> | after <n> <delay>   \
                         (<who> = party:<principal> | cap:<capability>:<scope> | staff | \
                         canon:<kind>:<source>; `title` takes a bare <principal>)";
    let mut c = editable(ctx, ctx.args.lhs())?;
    let rhs = ctx
        .args
        .rhs()
        .ok_or_else(|| CmdError::msg(USAGE))?
        .to_string();
    let mut words = rhs.split_whitespace();
    let kind = words.next().unwrap_or("").to_ascii_lowercase();
    let condition = match kind.as_str() {
        "attest" => {
            let spec: String = words.collect::<Vec<_>>().join(" ");
            TypedCondition::Attestation {
                by: parse_attestor(ctx, &spec).ok_or_else(|| CmdError::msg(USAGE))?,
            }
        }
        // E4b2 verify fold, A2: the vault and the object are checked for
        // **viewability at draft**, so an unviewable one and a nonexistent one render
        // identically here and not only at `/offer`. Without it a draft was a probe
        // that took two commands instead of one.
        "deposit" => {
            let object = asset_target(ctx, words.next().unwrap_or(""))?;
            let vault = words
                .next()
                .and_then(parse_vault_id)
                .filter(|v| may_view_vault(ctx.w, ctx.actor, *v))
                .ok_or_else(|| CmdError::msg("No such vault."))?;
            TypedCondition::DepositInto { object, vault }
        }
        "title" => {
            let object = asset_target(ctx, words.next().unwrap_or(""))?;
            let by = words
                .next()
                .and_then(|s| parse_principal(ctx, s))
                .ok_or_else(|| CmdError::msg("No such principal."))?;
            TypedCondition::TitleHeld { object, by }
        }
        "fact" => {
            let provider = words
                .next()
                .ok_or_else(|| CmdError::msg(USAGE))?
                .to_string();
            let fkind = words
                .next()
                .ok_or_else(|| CmdError::msg(USAGE))?
                .to_string();
            let fid = words
                .next()
                .ok_or_else(|| CmdError::msg(USAGE))?
                .to_string();
            let revision = words
                .next()
                .map(|token| {
                    let text = token
                        .strip_prefix("revision=")
                        .ok_or_else(|| CmdError::msg(USAGE))?;
                    let value = text.parse::<u64>().map_err(|_| CmdError::msg(USAGE))?;
                    if value.to_string() != text {
                        return Err(CmdError::msg(USAGE));
                    }
                    Ok(value)
                })
                .transpose()?;
            if words.next().is_some() {
                return Err(CmdError::msg(USAGE));
            }
            if provider.len() > MAX_EXTERNAL_REF_FIELD_BYTES {
                return Err(CmdError::msg(format!(
                    "A fact provider may be at most {MAX_EXTERNAL_REF_FIELD_BYTES} bytes."
                )));
            }
            if fkind.len() > MAX_EXTERNAL_REF_FIELD_BYTES {
                return Err(CmdError::msg(format!(
                    "A fact kind may be at most {MAX_EXTERNAL_REF_FIELD_BYTES} bytes."
                )));
            }
            if fid.len() > MAX_EXTERNAL_REF_ID_BYTES {
                return Err(CmdError::msg(format!(
                    "A fact id may be at most {MAX_EXTERNAL_REF_ID_BYTES} bytes."
                )));
            }
            TypedCondition::Fact {
                fact: ExternalRef {
                    provider: SmolStr::new(provider),
                    kind: SmolStr::new(fkind),
                    id: SmolStr::new(fid),
                    revision,
                },
            }
        }
        "before" => {
            let d = words
                .next()
                .and_then(|s| parse_deadline(ctx, s))
                .ok_or_else(|| {
                    CmdError::msg("Bad deadline (a POSITIVE number of seconds, or ic:<seconds>).")
                })?;
            TypedCondition::Before { deadline: d }
        }
        "after" => {
            let anchor = words
                .next()
                .and_then(|s| s.parse::<usize>().ok())
                .ok_or_else(|| CmdError::msg(USAGE))?;
            let raw = words.next().unwrap_or("");
            let (clock, secs) = match raw.strip_prefix("ic:") {
                Some(rest) => (EconomicClock::WorldIc, rest),
                None => (EconomicClock::RealUtc, raw),
            };
            let delay = secs
                .parse::<i64>()
                .ok()
                .filter(|n| *n > 0)
                .ok_or_else(|| CmdError::msg(USAGE))?;
            TypedCondition::After {
                condition: anchor,
                delay,
                clock,
            }
        }
        _ => return Err(CmdError::msg(USAGE)),
    };
    if c.consent.conditions.len() >= MAX_CONDITIONS {
        return Err(CmdError::msg(format!(
            "At most {MAX_CONDITIONS} conditions."
        )));
    }
    c.consent.conditions.push(condition);
    // `satisfied` is parallel to `conditions` by construction, everywhere.
    c.satisfied.push(None);
    let n = c.consent.conditions.len() - 1;
    let id = save_open(ctx, c)?;
    info(
        ctx,
        format!("Contract #{id}: condition {n} recorded ({kind})."),
    );
    Ok(())
}

fn build_deadline(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str =
        "Usage: @contract/deadline <id>=<secs|ic:secs> [refund|forfeit=<acct>|dispute]";
    let mut c = editable(ctx, ctx.args.lhs())?;
    let rhs = ctx
        .args
        .rhs()
        .ok_or_else(|| CmdError::msg(USAGE))?
        .to_string();
    let (rest, opts) = parse_opts(&rhs, &["forfeit"]);
    let mut words = rest.split_whitespace();
    let deadline: EconomicDeadline = words
        .next()
        .and_then(|s| parse_deadline(ctx, s))
        .ok_or_else(|| {
            CmdError::msg("Bad deadline (a POSITIVE number of seconds, or ic:<seconds>).")
        })?;
    let on_expiry = match (
        words.next().map(str::to_ascii_lowercase).as_deref(),
        opts.get("forfeit"),
    ) {
        (_, Some(acct)) => {
            let to = parse_account(acct).ok_or_else(|| CmdError::msg("No such account."))?;
            // P2-MOD-13: standing/viewability gate on forfeit destination BEFORE `save_open`.
            if !known_contract_account(ctx, &c, to) {
                crate::commands::note_refusal(ctx, true);
                return Err(CmdError::msg("No such account."));
            }
            Expiry::Forfeit { to }
        }
        (Some("dispute"), _) => Expiry::Dispute,
        (Some("refund") | None, _) => Expiry::Refund,
        (Some(_), _) => return Err(CmdError::msg(USAGE)),
    };
    c.consent.deadline = Some(deadline);
    c.consent.terms.on_expiry = on_expiry;
    let id = save_open(ctx, c)?;
    info(
        ctx,
        format!(
            "Contract #{id}: it lapses at {} on {:?}.",
            deadline.at, deadline.clock
        ),
    );
    Ok(())
}

fn build_visibility(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/visibility <id>=parties|staff|public|audience <principal> … [announce=yes]";
    let mut c = editable(ctx, ctx.args.lhs())?;
    let raw = ctx
        .args
        .rhs()
        .ok_or_else(|| CmdError::msg(USAGE))?
        .to_string();
    let (rhs, opts) = parse_opts(&raw, &["announce"]);
    let announce_issuer = opts
        .get("announce")
        .is_some_and(|v| matches!(v.trim().to_ascii_lowercase().as_str(), "yes" | "true" | "1"));
    let mut words = rhs.split_whitespace();
    let word = words.next().unwrap_or("").to_ascii_lowercase();
    let visibility = match word.as_str() {
        "parties" => EconomicVisibility::Parties,
        "staff" => EconomicVisibility::Staff,
        "public" => EconomicVisibility::Public,
        "audience" => {
            let mut members: Vec<PrincipalId> = Vec::new();
            for w in words {
                let p =
                    parse_principal(ctx, w).ok_or_else(|| CmdError::msg("No such principal."))?;
                if members
                    .iter()
                    .all(|m| principal_key(m) != principal_key(&p))
                {
                    members.push(p);
                }
            }
            if members.is_empty() || members.len() > MAX_AUDIENCE {
                return Err(CmdError::msg(format!(
                    "An audience names 1-{MAX_AUDIENCE} principals besides the parties."
                )));
            }
            EconomicVisibility::Audience {
                members,
                announce_issuer,
            }
        }
        _ => return Err(CmdError::msg(USAGE)),
    };
    let label = visibility.label();
    let audience = matches!(visibility, EconomicVisibility::Audience { .. });
    c.consent.visibility = visibility;
    let id = save_open(ctx, c)?;
    info(ctx, format!("Contract #{id}: visibility is now {label}."));
    if audience {
        info(
            ctx,
            format!(
                "The audience sees a notice — name, state, window and the kinds of condition — \
                 and nothing about anyone's money or roles. The issuer is {}named on it.",
                if announce_issuer { "" } else { "NOT " }
            ),
        );
    }
    if label == "public" {
        info(
            ctx,
            "Every party has to accept that disclosure: it is inside the consent surface, and a \
             public contract is the only kind that ever reaches canon."
                .to_string(),
        );
    }
    Ok(())
}

/// The refusal an NPC adjudicator gets, so the surface says why.
const ADJUDICATOR_IS_NOT_A_PRINCIPAL: &str = "The adjudicator's word settles this contract, so it is never a process: name a player, a \
     capability, staff, or a canon source.";

/// **Rule 2 (08i §4), the adjudicator half** — the mirror of `mush-scenes`'
/// `is_sealable_principal`.
///
/// A named adjudicator *replaces* every condition's own attestor set
/// (08e answer 6), so naming one is the single largest authority transfer the
/// `@contract/*` surface can make. An `ObjKind::Npc` is driven by
/// `NpcModule::on_complete` — and, in a later cut, by an LLM controller — so
/// conferring that authority on one would hand a settlement to a process rather
/// than a principal.
///
/// E6b closed the sealer half; this was the open half (08j S5):
/// `parse_principal`'s object arm is a bare `match_object(..).map(Object)` with
/// no kind test, and `attestor_satisfiable` answers `true` for every
/// `AttestorSet::Party(_)`, so nothing anywhere refused it. Only the object arm
/// is constrained — `Staff`, `Capability` and `Canon` name no object, and an
/// organization is a principal with members, not a process.
///
/// Game-neutral: `ObjKind` is `mush-core`'s, and the rule is about who may hold
/// settlement authority, not about any ruleset's content.
fn is_adjudicable_principal(w: &World, set: &AttestorSet) -> bool {
    match set {
        AttestorSet::Party(PrincipalId::Object(id)) => {
            w.get(*id).is_some_and(|o| o.kind == ObjKind::Player)
        }
        AttestorSet::Party(_)
        | AttestorSet::Staff
        | AttestorSet::Capability { .. }
        | AttestorSet::Canon { .. } => true,
    }
}

fn build_adjudicator(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/adjudicator <id>=<who>|none";
    let mut c = editable(ctx, ctx.args.lhs())?;
    let rhs = ctx
        .args
        .rhs()
        .ok_or_else(|| CmdError::msg(USAGE))?
        .trim()
        .to_string();
    c.consent.adjudicator = if rhs.eq_ignore_ascii_case("none") {
        None
    } else {
        let set = parse_attestor(ctx, &rhs).ok_or_else(|| CmdError::msg(USAGE))?;
        if !is_adjudicable_principal(ctx.w, &set) {
            return Err(CmdError::msg(ADJUDICATOR_IS_NOT_A_PRINCIPAL));
        }
        Some(set)
    };
    let named = c.consent.adjudicator.is_some();
    let id = save_open(ctx, c)?;
    if named {
        info(
            ctx,
            format!("Contract #{id}: the adjudicator is named, and only they may attest."),
        );
    } else {
        info(
            ctx,
            format!("Contract #{id}: no adjudicator; each condition's own attestor set applies."),
        );
    }
    Ok(())
}

fn build_evidence(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str =
        "Usage: @contract/evidence <id>=attest,deposit,title,fact,before,after   (or: any)";
    let mut c = editable(ctx, ctx.args.lhs())?;
    let rhs = ctx
        .args
        .rhs()
        .ok_or_else(|| CmdError::msg(USAGE))?
        .trim()
        .to_ascii_lowercase();
    let mut kinds: Vec<EvidenceKind> = Vec::new();
    if rhs != "any" {
        for word in rhs.split([',', ' ']).filter(|w| !w.is_empty()) {
            let k = match word {
                "attest" | "attestation" => EvidenceKind::Attestation,
                "deposit" => EvidenceKind::DepositInto,
                "title" => EvidenceKind::TitleHeld,
                "fact" => EvidenceKind::Fact,
                "before" => EvidenceKind::Before,
                "after" => EvidenceKind::After,
                _ => return Err(CmdError::msg(USAGE)),
            };
            if !kinds.contains(&k) {
                kinds.push(k);
            }
        }
        if kinds.is_empty() {
            return Err(CmdError::msg(USAGE));
        }
    }
    c.consent.evidence = kinds;
    let n = c.consent.evidence.len();
    let id = save_open(ctx, c)?;
    if n == 0 {
        info(
            ctx,
            format!("Contract #{id}: any kind of evidence is permitted."),
        );
    } else {
        info(
            ctx,
            format!("Contract #{id}: {n} permitted kind(s) of evidence; anything else is refused."),
        );
    }
    Ok(())
}

fn build_outcome(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/outcome <id>=<name> when=<n[,n]> pay=<acct>:<share>[,…] \
                         [titles=<n[,n]>] [expense=none|retained|returned|reimbursed]";
    let mut c = editable(ctx, ctx.args.lhs())?;
    let rhs = ctx
        .args
        .rhs()
        .ok_or_else(|| CmdError::msg(USAGE))?
        .to_string();
    let (rest, opts) = parse_opts(&rhs, &["when", "pay", "titles", "expense"]);
    let name = rest.trim().to_string();
    if name.is_empty() || name.len() > MAX_CONTRACT_NAME_BYTES {
        return Err(CmdError::msg(USAGE));
    }
    let when = parse_indexes(opts.get("when").map(String::as_str).unwrap_or(""))
        .ok_or_else(|| CmdError::msg(USAGE))?;
    if when.len() > MAX_CONDITIONS {
        return Err(CmdError::msg(format!(
            "An outcome may name at most {MAX_CONDITIONS} conditions."
        )));
    }
    let payouts = parse_shares(opts.get("pay").map(String::as_str).unwrap_or(""))
        .ok_or_else(|| CmdError::msg(USAGE))?;
    if payouts.is_empty() || payouts.len() > MAX_SHARES {
        return Err(CmdError::msg(format!(
            "An outcome must name between 1 and {MAX_SHARES} payout shares."
        )));
    }
    // P2-MOD-13: standing/viewability gate on every outcome payout account BEFORE `save_open`.
    for s in &payouts {
        if !known_contract_account(ctx, &c, s.to) {
            crate::commands::note_refusal(ctx, true);
            return Err(CmdError::msg("No such account."));
        }
    }
    let asset_consequences = match opts.get("titles") {
        None => Vec::new(),
        Some(s) => parse_indexes(s).ok_or_else(|| CmdError::msg(USAGE))?,
    };
    if asset_consequences.len() > MAX_DELIVERABLES {
        return Err(CmdError::msg(format!(
            "An outcome may name at most {MAX_DELIVERABLES} deliverables."
        )));
    }
    let expense_treatment = match opts.get("expense").map(String::as_str) {
        None | Some("none") => crate::contract::ExpenseTreatment::None,
        Some("retained") => crate::contract::ExpenseTreatment::Retained,
        Some("returned") => crate::contract::ExpenseTreatment::Returned,
        Some("reimbursed") => crate::contract::ExpenseTreatment::Reimbursed,
        Some(_) => return Err(CmdError::msg(USAGE)),
    };
    let replaces_existing = c.consent.terms.outcomes.iter().any(|o| o.name == name);
    if !replaces_existing && c.consent.terms.outcomes.len() >= MAX_OUTCOMES {
        return Err(CmdError::msg(format!("At most {MAX_OUTCOMES} outcomes.")));
    }
    c.consent.terms.outcomes.retain(|o| o.name != name);
    c.consent.terms.outcomes.push(OutcomeTerms {
        name: SmolStr::new(&name),
        when,
        payouts,
        expense_treatment,
        asset_consequences,
    });
    let n = c.consent.terms.outcomes.len();
    let id = save_open(ctx, c)?;
    info(
        ctx,
        format!("Contract #{id}: outcome \"{name}\" recorded ({n} in the table)."),
    );
    info(
        ctx,
        "An outcome's shares must sum to the escrowed total exactly — there is no implicit \
         remainder — and exactly one outcome may be satisfied at settlement."
            .to_string(),
    );
    Ok(())
}

fn parse_indexes(s: &str) -> Option<Vec<usize>> {
    let mut out = Vec::new();
    for w in s.split([',', ' ']).filter(|w| !w.is_empty()) {
        let n = w.trim().parse::<usize>().ok()?;
        if n > MAX_CONDITIONS {
            return None;
        }
        if !out.contains(&n) {
            out.push(n);
        }
    }
    Some(out)
}

fn build_role(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str =
        "Usage: @contract/role <id>=author|payer|johnson|facilitator <principal>|none";
    let mut c = editable(ctx, ctx.args.lhs())?;
    let rhs = ctx
        .args
        .rhs()
        .ok_or_else(|| CmdError::msg(USAGE))?
        .to_string();
    let mut words = rhs.split_whitespace();
    let role = words.next().unwrap_or("").to_ascii_lowercase();
    let rest: String = words.collect::<Vec<_>>().join(" ");
    let who = if rest.trim().eq_ignore_ascii_case("none") || rest.trim().is_empty() {
        None
    } else {
        Some(parse_principal(ctx, &rest).ok_or_else(|| CmdError::msg("No such principal."))?)
    };
    match role.as_str() {
        "author" => c.roles.author = who,
        "payer" => c.roles.payer = who,
        "johnson" | "representative" => c.roles.representative = who,
        "facilitator" => c.roles.facilitator = who,
        _ => return Err(CmdError::msg(USAGE)),
    }
    let id = save_open(ctx, c)?;
    info(
        ctx,
        format!(
            "Contract #{id}: the {role} role is recorded. Roles are attribution, never authority."
        ),
    );
    Ok(())
}

fn build_roster(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/roster <id>=lock|open";
    let c = contract_of(ctx, ctx.args.lhs())?;
    if !is_issuer(ctx, &c) {
        return Err(CmdError::msg(NO_SUCH));
    }
    let rhs = ctx.args.rhs().unwrap_or("").trim().to_ascii_lowercase();
    let mut c = c;
    match rhs.as_str() {
        "lock" => c.roster_locked = true,
        "open" => {
            if !c.acceptances.is_empty() {
                return Err(CmdError::msg(format!(
                    "Contract #{}'s roster cannot re-open: {} party/parties have accepted it. \
                     @contract/amend #{} refunds their escrow and re-collects every acceptance.",
                    c.id,
                    c.acceptances.len(),
                    c.id
                )));
            }
            c.roster_locked = false;
        }
        _ => return Err(CmdError::msg(USAGE)),
    }
    let locked = c.roster_locked;
    let id = save(ctx, c).map_err(|error| CmdError::msg(error.to_string()))?;
    info(
        ctx,
        format!(
            "Contract #{id}: the roster is {}.",
            if locked { "locked" } else { "open" }
        ),
    );
    ctx.gate_on_durable_ack();
    Ok(())
}

// ---- @contract/offer ------------------------------------------------------

fn contract_offer(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let mut c = contract_of(ctx, ctx.args.lhs())?;
    if !is_issuer(ctx, &c) {
        return Err(CmdError::msg(NO_SUCH));
    }
    if c.state != ContractState::Draft {
        return Err(CmdError::msg(format!("Contract #{} is not a draft.", c.id)));
    }
    check_org_party_caps(ctx, &c, None)?;
    // P2-MOD-12: enforce per-actor/per-target-org sliding-window offer rate limit.
    let external_orgs = check_external_org_offer_rate_limit(ctx, &c)?;
    // The satisfaction vector is parallel to the conditions, always.
    c.satisfied.resize(c.consent.conditions.len(), None);
    if let Err(e) = check_offer(ctx, &c) {
        return Err(offer_refusal(ctx, &c, &e));
    }
    let id = freeze_and_offer(ctx, c).map_err(|error| CmdError::msg(error.to_string()))?;
    if !external_orgs.is_empty() {
        let now = ctx.w.now();
        if let Some(store) = ctx.w.module_state_mut::<EconomyStore>() {
            for org in external_orgs {
                store.note_ext_org_offer(ctx.actor, org, now);
            }
        }
    }
    info(
        ctx,
        format!("Contract #{id} is offered; its consent surface is frozen."),
    );
    ctx.gate_on_durable_ack();
    Ok(())
}

/// How many live contracts a party may be on at once, as a refusal the seam can
/// carry (the command renders it with §9's own words).
const PARTY_CAP_REFUSAL: &str = "a party is already on the most live contracts allowed";

/// How many open contracts one issuer may hold, as a refusal the seam can carry.
const ISSUER_CAP_REFUSAL: &str = "that issuer already has the most open contracts allowed";

/// **Whether `c` counts against §9's trade issuer cap**: every non-terminal contract but a live
/// job (doc 48 cut EX.5, Q-48-44), which has its own budget ([`MAX_LIVE_JOBS_PER_PRINCIPAL`]) so
/// standing jobs never block a player's trading.
fn counts_as_trade(c: &EconomicContract) -> bool {
    !c.state.is_terminal() && !(c.state.is_live() && job_shape(c).is_some())
}

/// **§9's party cap**: whether `party` is already on [`MAX_LIVE_CONTRACTS_PER_PARTY`] live
/// contracts, counted as the offer gate (`check_offer`) counts them.
fn party_at_cap(store: &EconomyStore, party: &PrincipalId) -> bool {
    store
        .snapshot()
        .contracts_of(party, false)
        .filter(|c| c.state.is_live())
        .count()
        >= MAX_LIVE_CONTRACTS_PER_PARTY
}

/// Everything that must be true of a draft before it is offered — E4b2's gate plus
/// E6a step 1's re-stamp rule — against the live store, with no side effect. The
/// shared core of `@contract/offer` and the programmatic `offer_contract` seam.
///
/// E4c verify fold, E1 + E2: the canon-outcome table is checked HERE and not inside
/// `check_offerable`, because a live contract must never be stranded by a change to
/// composition-root data. A draft, by contrast, can still be fixed.
///
/// **The re-stamp rule (A′).** An acceptance that survived an amendment is bound to
/// the surface its author wrote; it may be carried onto the amended surface only
/// while every consideration that party owes is still claimed by a `Held` escrow
/// hold ([`crate::contract::party_escrow_backed`]). Otherwise the offer is refused
/// ([`ContractError::AcceptanceUnbacked`]): a new own consideration, or one whose
/// hold was broken, is money the acceptance never covered, and `@contract/cancel`
/// is the route that releases what still stands.
pub(crate) fn check_offer(ctx: &Ctx<'_>, c: &EconomicContract) -> Result<(), ContractError> {
    scoped::validate_attachment(ctx, c)?;
    check_offer_structure(ctx, c)
}

/// Structural/account checks may repeat after the amendment refund; private
/// fact authority has already been captured for the exact surface before it.
fn check_offer_structure(ctx: &Ctx<'_>, c: &EconomicContract) -> Result<(), ContractError> {
    api::require_legacy_contract(ctx, c).map_err(ContractError::Refused)?;
    let store = ctx
        .w
        .module_state::<EconomyStore>()
        .ok_or(ContractError::Infeasible("no economy"))?;
    let outcomes = store.canon_outcome_kinds();
    crate::contract::check_structure(c, &outcomes)?;
    check_offerable(c, store.snapshot())?;
    // §9's per-party cap, counted over the parties this offer would bind.
    for p in &c.consent.parties {
        let live = store
            .snapshot()
            .live_contracts()
            .filter(|x| x.id != c.id && x.state.is_live())
            .filter(|x| x.consent.parties.contains(p))
            .count();
        if live >= MAX_LIVE_CONTRACTS_PER_PARTY {
            return Err(ContractError::TooLarge(PARTY_CAP_REFUSAL));
        }
    }
    if c.acceptances
        .iter()
        .any(|a| !crate::contract::party_escrow_backed(c, store.snapshot(), &a.party))
    {
        return Err(ContractError::AcceptanceUnbacked);
    }
    // P2-MOD-1: any surviving acceptance re-stamped onto an amended surface
    // must also satisfy deliverable authorization (obligations, title transfers,
    // collateral) under the re-offering actor's live authority so `@contract/amend`
    // + `@contract/deliver` + `@contract/offer` can never bypass acceptance gates.
    let reoffer_actor = PrincipalId::Object(ctx.actor);
    for a in &c.acceptances {
        authorize_accept_deliverables(ctx, c, &a.party, &reoffer_actor)?;
    }
    Ok(())
}

/// Render an offer refusal for the command path (the §9 cap keeps its own words).
fn offer_refusal(ctx: &mut Ctx<'_>, c: &EconomicContract, e: &ContractError) -> CmdError {
    match e {
        ContractError::TooLarge(PARTY_CAP_REFUSAL) => CmdError::msg(format!(
            "A party is already on {MAX_LIVE_CONTRACTS_PER_PARTY} live contracts (the cap is \
             {MAX_LIVE_CONTRACTS_PER_PARTY})."
        )),
        ContractError::AcceptanceUnbacked => CmdError::msg(format!(
            "Contract #{}: a surviving acceptance is no longer backed by escrow for every \
             consideration its party owes, so it cannot be re-offered as it stands. \
             @contract/cancel #{} releases what is still reserved.",
            c.id, c.id
        )),
        other => contract_refusal(ctx, c, other),
    }
}

/// Freeze the surface and offer it: the hash, the **re-stamped** survivors, the
/// state, the roster lock, the doc, the notices. The shared core of
/// `@contract/offer` and the programmatic seam; [`check_offer`] has already said
/// yes.
///
/// From here on `save` never re-hashes: the hash IS what the acceptances bind to,
/// and a mutation after Offer must show up as a mismatch. A surviving acceptance is
/// re-stamped onto the new hash — consent by authorship (A′): its party wrote the
/// terms, and `check_offer` proved their escrow still backs every consideration they
/// owe.
///
/// §5's builder block is "Draft only". The E6 extension (08e answers 5/7) that lets
/// an `Offered` contract still carry an unfrozen party is therefore an explicit act —
/// `@contract/roster <id>=open` — and never the default, so "the surface changed
/// after Offer" stays the refusal it has to be.
pub(crate) fn freeze_and_offer(
    ctx: &mut Ctx<'_>,
    mut c: EconomicContract,
) -> Result<ContractId, EconomyError> {
    // Text offers already name a real retained draft. The programmatic path
    // passes its exact preallocation proof to freeze_and_offer_authorized.
    let attachment = scoped::prepare_attachment(ctx, &c).map_err(|_| EconomyError::Unauthorized)?;
    attachment
        .apply(&mut c)
        .map_err(|_| EconomyError::Unauthorized)?;
    freeze_and_offer_authorized(ctx, c, &attachment)
}

fn freeze_and_offer_authorized(
    ctx: &mut Ctx<'_>,
    mut c: EconomicContract,
    attachment: &scoped::FactAttachment,
) -> Result<ContractId, EconomyError> {
    api::require_legacy_contract(ctx, &c)?;
    attachment
        .apply(&mut c)
        .map_err(|_| EconomyError::Unauthorized)?;
    c.consent_hash = consent_hash(&c.issuer, &c.consent);
    let hash = c.consent_hash;
    for a in &mut c.acceptances {
        a.consent_hash = hash;
    }
    c.state = ContractState::Offered;
    c.roster_locked = true;
    let (id, parties) = (c.id, c.consent.parties.clone());
    let standing: Vec<PrincipalId> = c.acceptances.iter().map(|a| a.party.clone()).collect();
    // E6a step 1 verify fold (M5): a re-offer can be **already unanimous**.
    //
    // The last acceptance activates (D-E4-10), and A′ deliberately keeps the author's:
    // a one-party live contract — a run board's own listing — amended and re-offered
    // comes back `Offered` with `fully_accepted()` already true, and nothing else in
    // the world promotes it. It sat `Offered` forever, its escrow reserved, waiting
    // for an acceptance that had already happened. Activation belongs wherever a
    // surface becomes fully accepted, and this is one of those places.
    let unanimous = c.fully_accepted();
    c.revision = c.revision.saturating_add(1);
    let write = api::prepare_contract_write_authorized(ctx, c, attachment)?;
    api::install_contract_write(ctx, write);
    for p in &parties {
        let already = standing
            .iter()
            .any(|s| principal_key(s) == principal_key(p));
        let msg = if already {
            format!(
                "Contract #{id} has been re-offered; your acceptance stands (@contract/show #{id})."
            )
        } else {
            format!("Contract #{id} has been offered to you (@contract/show #{id}).")
        };
        notify(ctx, p, &msg);
    }
    if unanimous {
        activate(ctx, id);
    }
    Ok(id)
}

/// Render a [`ContractError`] behind the existence-hiding rule (§4.5, E4b2 verify
/// fold, A2).
///
/// The caller has already proved the *contract* is viewable, but the error names
/// other people's resources: `no such vault: 7` and `no such account: 12` are answers
/// about a vault or a wallet the actor may have no standing over at all, and rendering
/// them raw made `@contract/offer` a probe — build a draft naming any id, offer it,
/// and read the reply. So every refusal goes through the same
/// [`crate::commands::refuse`] the money verbs use, against the resource the error
/// names *and* (for a refusal that is a policy answer about them) every resource the
/// surface names.
fn contract_refusal(ctx: &mut Ctx<'_>, c: &EconomicContract, e: &ContractError) -> CmdError {
    contract_refused(ctx, c, e).told(ctx)
}

/// [`contract_refusal`] for one who only asks.
fn contract_refused(ctx: &impl Asks, c: &EconomicContract, e: &ContractError) -> Refusal {
    match e {
        // One answer for "no such", "not yours to see", "not a party", "not the
        // issuer" (§4.5).
        ContractError::NoStanding => return NO_SUCH.into(),
        // M4 (ii): a `System` payer or party renders as the ACCOUNT's own
        // existence-hiding text, never a faucet-shaped message — a faucet's existence
        // is exactly what a probe would be after.
        ContractError::SystemParty => return "No such account.".into(),
        _ => {}
    }
    let named = e.named_resources();
    let surface = if e.concerns_named_subjects() {
        ContractError::surface_resources(c)
    } else {
        Vec::new()
    };
    refusal_named(
        ctx,
        NamedResource::Contract(c.id),
        named.iter().chain(surface.iter()).copied(),
        format!("Contract #{}: {e}", c.id),
    )
}

// ---- @contract/accept -----------------------------------------------------

/// **What `@contract/accept` checks before it asks for whom.**
fn check_accept(c: &EconomicContract) -> Result<(), String> {
    if c.state != ContractState::Offered || c.pending.is_some() {
        return Err(format!("Contract #{} is not open for acceptance.", c.id));
    }
    if !c.consent_intact() {
        return Err(format!(
            "Contract #{}'s consent surface has changed since it was offered; it must be re-offered.",
            c.id
        ));
    }
    Ok(())
}

/// **Whether `@contract/accept` would accept `c`** for the party of [`next_to_accept`], the money that
/// it escrows and all. An account that needs an approval first is no refusal: the command then asks for one.
pub(crate) fn would_accept(ctx: &impl Asks, c: &EconomicContract) -> Result<(), Refusal> {
    check_accept(c)?;
    let party = next_to_accept(ctx, c).ok_or(NO_SUCH)?;
    let actor = PrincipalId::Object(ctx.asker());
    let asked = check_acceptance(ctx, c, &party, &actor).and_then(|()| {
        let ops = escrow_ops(c.id, &considerations_of(c, &party));
        if ops.is_empty() {
            return Ok(());
        }
        let visibility = c.consent.visibility.clone();
        let plan = escrow_plan(ctx.world(), c.id, visibility, actor, 0, ops);
        api::would_post(ctx, &plan).map_err(ContractError::Refused)
    });
    asked.map_err(|e| accept_refusal(ctx, c, &party, &e))
}

/// Why `@contract/accept` refused for `party`, once [`check_accept`] has passed.
fn accept_refusal(
    ctx: &impl Asks,
    c: &EconomicContract,
    party: &PrincipalId,
    e: &ContractError,
) -> Refusal {
    let id = c.id;
    match e {
        ContractError::AlreadyAccepted => {
            let said = format!("Contract #{id} is already accepted on your behalf.");
            let next = next_to_accept(ctx, c).filter(|next| !c.accepted_by(next));
            next.map_or(said.clone(), |next| {
                format!(
                    "{said} To accept for {}: @contract/accept {id} as={}",
                    render_principal(ctx, &next),
                    party_word(&next)
                )
            })
            .into()
        }
        ContractError::Refused(e) => {
            let who_key = principal_key(party);
            let mut also: Vec<NamedResource> = c
                .consent
                .terms
                .consideration
                .iter()
                .filter(|x| principal_key(&x.from) == who_key)
                .map(|x| NamedResource::Account(x.account))
                .collect();
            for d in &c.consent.terms.deliverables {
                match d {
                    Deliverable::Obligation { template }
                        if principal_key(&template.debtor) == who_key =>
                    {
                        also.push(NamedResource::Account(template.debit_account));
                    }
                    Deliverable::TitleTransfer { object, from, .. }
                    | Deliverable::Collateral { object, from }
                        if principal_key(from) == who_key =>
                    {
                        also.push(NamedResource::Asset(*object));
                    }
                    _ => {}
                }
            }
            if also.is_empty() {
                also.push(NamedResource::Account(AccountId(0)));
            }
            refusal(ctx, NamedResource::Contract(id), &also, e)
        }
        e => contract_refused(ctx, c, e),
    }
}

/// `@contract/accept <id> [as=<principal>]` — a party, under **their own live authority**.
/// Without `as=` it is always the same party, so that typing it twice never commits another.
///
/// The step does two independent things, and D-E4-4 requires them to be independent:
/// it records an acceptance bound to the exact consent hash, and it places that
/// party's consideration as an escrow hold through the ordinary `post` seam. The
/// hold is a debit-authority plan (invariant 25), so the account's own rules apply —
/// including its [`crate::ApprovalRule`], which returns `NeedsApproval` and records
/// **no acceptance at all** (D-E4-11).
fn contract_accept(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().to_owned();
    let (id, named) = split_as(&raw);
    if id.contains('=') {
        return Err(CmdError::msg(
            "Usage: @contract/accept <id> [as=<principal>]",
        ));
    }
    let c = contract_of(ctx, id)?;
    check_accept(&c).map_err(CmdError::msg)?;
    let party = named_party(ctx, &c, named).map_err(CmdError::msg)?;
    let id = c.id;
    match accept_core(ctx, c.clone(), party.clone()) {
        Ok(AcceptOutcome::Accepted { escrow, .. }) => {
            let escrowed: Vec<String> = escrow.iter().map(|h| format!("#{h}")).collect();
            if escrowed.is_empty() {
                info(ctx, format!("Contract #{id}: accepted."));
            } else {
                info(
                    ctx,
                    format!(
                        "Contract #{id}: accepted; escrow {} placed.",
                        escrowed.join(", ")
                    ),
                );
                info(
                    ctx,
                    "That reservation belongs to the contract now: it is released by its refund \
                     and captured by its settlement, and by nothing else."
                        .to_string(),
                );
            }
            Ok(())
        }
        // D-E4-11: no acceptance is recorded, the contract stays `Offered`, and the
        // party re-runs accept once the approval is collected.
        Ok(AcceptOutcome::NeedsApproval(request)) => {
            let word = named.map_or_else(String::new, |_| format!(" as={}", party_word(&party)));
            info(
                ctx,
                format!(
                    "Approval required before you can escrow that: request #{request}. Nothing \
                     was accepted — run @contract/accept #{id}{word} again once it is approved."
                ),
            );
            Ok(())
        }
        Err(e) => Err(accept_refusal(ctx, &c, &party, &e).told(ctx)),
    }
}

/// What one acceptance did (E6a step 1's seam, and the command behind it).
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum AcceptOutcome {
    /// The acceptance is recorded, its escrow placed, and the contract activated when
    /// it was the last one.
    Accepted {
        /// The escrow holds this acceptance placed (none for a party owing nothing).
        escrow: Vec<HoldId>,
        /// Whether this was the last acceptance, so the contract came into force.
        activated: bool,
    },
    /// The payer's account rule fired: **no acceptance is recorded** and nothing is
    /// placed (D-E4-11). Re-run the accept once the request is approved.
    NeedsApproval(crate::ids::ApprovalRequestId),
}

/// The acceptance itself — the shared core of `@contract/accept` and the
/// programmatic `accept_contract` seam, under the accepting party's **own live
/// authority** (D-E4-4).
///
/// The step does two independent things, and D-E4-4 requires them to be independent:
/// it records an acceptance bound to the exact consent hash, and it places that
/// party's consideration as an escrow hold through the ordinary `post` seam. The
/// hold is a debit-authority plan (invariant 25), so the account's own rules apply —
/// including its [`crate::ApprovalRule`], which returns `NeedsApproval` and records
/// **no acceptance at all** (D-E4-11).
///
/// **The acceptance rides the escrow post's own batch** (E4b2 verify fold, B2). The
/// record is built BEFORE the post, with the hold ids the engine is about to mint
/// (`peek_next_hold` is the very floor `validate` allocates from, one per `Place`),
/// and handed to `post_with_companions` — so the journal chunk, the hold projections
/// and the contract doc that names them are one durable write. A separate later
/// write could drop, leaving escrow reserved to a contract whose record does not
/// list it: money nothing in the world could release.
pub(crate) fn accept_core(
    ctx: &mut Ctx<'_>,
    c: EconomicContract,
    party: PrincipalId,
) -> Result<AcceptOutcome, ContractError> {
    let actor = PrincipalId::Object(ctx.actor);
    accept_core_as(ctx, c, party, actor)
}

/// [`accept_core`] with the **escrow plan's actor** named explicitly (E6b, B4).
///
/// For every command path the actor is the person typing, exactly as before. DL-11's
/// programmatic accept passes the accepting principal itself, so the hold posts under
/// that principal's own debit authority rather than under a bystander's.
pub(crate) fn accept_core_as(
    ctx: &mut Ctx<'_>,
    c: EconomicContract,
    party: PrincipalId,
    actor: PrincipalId,
) -> Result<AcceptOutcome, ContractError> {
    accept_core_backed(ctx, c, party, actor, None).map(|(outcome, _)| outcome)
}

/// [`accept_core_as`] with the party's one consideration **drawn from a hold the party
/// already placed** (doc 48 cut EX.1a, Q-48-50: a bid's own escrow). With `backing`, the
/// one escrow plan releases that hold, places the contract's escrow, and places the
/// remainder again on the same account with the same purpose, beneficiary and deadline,
/// so the money moves from the bid to the contract with no gap and no double hold.
/// Returns the outcome and the remainder hold, if one was placed. `backing: None` is
/// [`accept_core_as`] exactly.
fn accept_core_backed(
    ctx: &mut Ctx<'_>,
    c: EconomicContract,
    party: PrincipalId,
    actor: PrincipalId,
    backing: Option<&crate::record::Hold>,
) -> Result<(AcceptOutcome, Option<HoldId>), ContractError> {
    check_acceptance(ctx, &c, &party, &actor)?;
    // Everything this party owes, escrowed in one plan.
    let considerations = considerations_of(&c, &party);
    // Doc 48 cut EX.1a: a backed acceptance draws exactly one consideration, from the
    // backing hold's own account, and no more than the hold reserves.
    let (backing_ops, remainder_op) = match backing {
        None => (Vec::new(), None),
        Some(hold) => backed_ops(hold, &considerations)?,
    };
    let now = ctx.w.now();
    let mut c = c;
    c.acceptances.push(Acceptance {
        party: party.clone(),
        at: now,
        consent_hash: c.consent_hash,
    });
    let floor = ctx
        .w
        .module_state::<EconomyStore>()
        .map_or(0, EconomyStore::peek_next_hold);
    let escrow_ops = escrow_ops(c.id, &considerations);
    let predicted: Vec<HoldId> = if backing.is_none() {
        (0..considerations.len())
            .map(|i| HoldId(floor.saturating_add(u64::try_from(i).unwrap_or(u64::MAX))))
            .collect()
    } else {
        predict_backed(floor, &escrow_ops, remainder_op.as_ref())
    };
    let mut remainder: Option<HoldId> = None;
    if !considerations.is_empty() {
        c.escrow.extend(predicted.iter().copied());
    }
    // 08e answers 5/7: the first acceptance freezes the roster snapshot and the
    // exact shares. From here a substitution is an amendment.
    c.roster_locked = true;
    let id = c.id;
    let accepted_write = prepare_save(ctx, c.clone()).map_err(ContractError::Refused)?;
    let placed: Vec<HoldId> = if considerations.is_empty() {
        // Nothing to post, so nothing to ride: the ordinary container write.
        api::install_contract_write(ctx, accepted_write.clone());
        Vec::new()
    } else {
        let serial = ctx.w.next_correlation_id();
        let visibility = c.consent.visibility.clone();
        let mut plan = escrow_plan(ctx.w, id, visibility, actor, serial, escrow_ops);
        plan.hold_ops.extend(backing_ops);
        plan.hold_ops.extend(remainder_op);
        let mut committed = c.clone();
        committed.revision = committed.revision.saturating_add(1);
        match api::post_with_companions(ctx, &plan, PostAuth::World, vec![committed]) {
            Ok(PostOutcome::Posted(txid)) => {
                let placed: Vec<(HoldId, bool)> = ctx
                    .w
                    .module_state::<EconomyStore>()
                    .and_then(|s| s.transaction(txid).cloned())
                    .map(|t| {
                        t.hold_effects
                            .iter()
                            .filter(|e| e.kind == HoldEffectKind::Placed)
                            .map(|e| {
                                let escrow = matches!(
                                    e.hold.purpose,
                                    HoldPurpose::Escrow { contract } if contract == id
                                );
                                (e.hold.id, escrow)
                            })
                            .collect()
                    })
                    .unwrap_or_default();
                remainder = placed.iter().find(|(_, escrow)| !escrow).map(|(h, _)| *h);
                placed
                    .into_iter()
                    .filter(|(_, escrow)| *escrow)
                    .map(|(h, _)| h)
                    .collect()
            }
            Ok(PostOutcome::AlreadyPosted(_)) => {
                return Err(ContractError::Infeasible(
                    "that escrow was already placed; try again",
                ));
            }
            // Nothing posted, so the companion was never written either.
            Ok(PostOutcome::NeedsApproval(request)) => {
                return Ok((AcceptOutcome::NeedsApproval(request), None));
            }
            Err(e) => return Err(ContractError::Refused(e)),
        }
    };
    // Belt and braces: if the engine somehow minted ids other than the predicted run,
    // heal the record rather than leave it naming holds that are not this escrow.
    if !placed.is_empty() && placed != predicted {
        tracing::warn!(
            contract = id.0,
            "economy: escrow hold ids differed from the predicted run; healing the contract record"
        );
        let mut healed = c.clone();
        healed.escrow.retain(|h| !predicted.contains(h));
        healed.escrow.extend(placed.iter().copied());
        c = healed.clone();
        api::install_contract_write(ctx, accepted_write.landed_escrow(&predicted, &placed));
    }
    let full = c.fully_accepted();
    if full {
        activate(ctx, id);
    }
    ctx.gate_on_durable_ack();
    Ok((
        AcceptOutcome::Accepted {
            escrow: placed,
            activated: full,
        },
        remainder,
    ))
}

/// **What an acceptance by `party` asks before its escrow is placed**, under `actor`'s authority.
fn check_acceptance(
    ctx: &impl Asks,
    c: &EconomicContract,
    party: &PrincipalId,
    actor: &PrincipalId,
) -> Result<(), ContractError> {
    api::require_legacy_contract(ctx, c).map_err(ContractError::Refused)?;
    if c.state != ContractState::Offered || c.pending.is_some() {
        return Err(ContractError::State(c.id));
    }
    if !c.consent_intact() {
        return Err(ContractError::ConsentMismatch);
    }
    if c.accepted_by(party) {
        return Err(ContractError::AlreadyAccepted);
    }
    // P2-MOD-1: authorize every deliverable committing `party` (recurring
    // obligations, title transfers, and collateral pledges) under `actor`'s
    // live compartment/resource authority BEFORE recording any acceptance,
    // even when `consideration` is empty.
    authorize_accept_deliverables(ctx, c, party, actor)
}

/// What `party` puts in when they accept `c`.
fn considerations_of(c: &EconomicContract, party: &PrincipalId) -> Vec<Consideration> {
    let paid_in = c.consent.terms.consideration.iter();
    paid_in
        .filter(|x| principal_key(&x.from) == principal_key(party))
        .cloned()
        .collect()
}

/// The escrow of `contract` for each of the `considerations`.
fn escrow_ops(contract: ContractId, considerations: &[Consideration]) -> Vec<HoldOp> {
    considerations
        .iter()
        .map(|x| HoldOp::Place {
            account: x.account,
            amount: x.amount,
            // A beneficiary NOBODY acts for (`WorldAuth::acts_for` refuses every
            // `System` principal, staff included), so this escrow is capturable
            // and releasable only through `ContractAuth`.
            beneficiary: Some(api::contract_principal()),
            purpose: HoldPurpose::Escrow { contract },
            // No deadline: the CONTRACT's deadline governs, and a hold that aged
            // out on its own would break an agreement that was still standing.
            expires: None,
        })
        .collect()
}

/// The plan that places the escrow of an acceptance.
fn escrow_plan(
    w: &World,
    contract: ContractId,
    visibility: EconomicVisibility,
    actor: PrincipalId,
    serial: u64,
    escrow_ops: Vec<HoldOp>,
) -> EconomyPlan {
    let mut plan = EconomyPlan::new(
        next_key(w),
        actor,
        EconomicCause::Command { serial },
        Vec::new(),
    );
    plan.visibility = visibility;
    plan.description = format!("escrow for contract {contract}");
    plan.hold_ops = escrow_ops;
    plan
}

/// How many times a schedule can fire within a rolling approval window of
/// `period_secs` seconds (at least 1).
fn fires_in_window(schedule: &EconomicSchedule, period_secs: i64) -> i128 {
    match (schedule.clock, schedule.cadence) {
        (EconomicClock::RealUtc | EconomicClock::WorldIc, Some(every)) if every > 0 => {
            i128::from((period_secs / every).max(1))
        }
        _ => 1,
    }
}

/// P2-MOD-1: enforce live resource-level authority for every deliverable on `c`
/// that commits `party` (`Deliverable::Obligation`, `TitleTransfer`,
/// `Collateral`), preventing a sub-compartment `contract.accept` grant from
/// escaping into another compartment or root treasury.
#[inline(never)]
fn authorize_accept_deliverables(
    ctx: &impl Asks,
    c: &EconomicContract,
    party: &PrincipalId,
    actor: &PrincipalId,
) -> Result<(), ContractError> {
    use crate::engine::AuthEval as _;
    let Some(store) = ctx.world().module_state::<EconomyStore>() else {
        return Err(ContractError::Infeasible("no economy"));
    };
    let snap = store.snapshot();
    let auth = api::WorldAuth { w: ctx.world() };
    let party_key = principal_key(party);
    let mut oblig_per_account: std::collections::BTreeMap<AccountId, Amount> =
        std::collections::BTreeMap::new();

    for d in &c.consent.terms.deliverables {
        match d {
            Deliverable::Obligation { template }
                if principal_key(&template.debtor) == party_key =>
            {
                if template.amount.is_zero() || template.amount.is_negative() {
                    return Err(ContractError::Infeasible(
                        "a contract's obligation amount must be positive",
                    ));
                }
                let min_every = if crate::contract::is_lease_shaped(c) {
                    crate::contract::MIN_LEASE_OBLIGATION_EVERY_SECS
                } else {
                    crate::contract::MIN_PLAYER_OBLIGATION_EVERY_SECS
                };
                if matches!(
                    template.schedule.clock,
                    EconomicClock::RealUtc | EconomicClock::WorldIc
                ) && let Some(every) = template.schedule.cadence
                    && every < min_every
                {
                    return Err(ContractError::Infeasible(
                        "a contract's recurring obligation cadence is too short",
                    ));
                }
                let acct = snap
                    .account(template.debit_account)
                    .ok_or(ContractError::NoSuchAccount(template.debit_account))?;
                if acct.status != AccountStatus::Active {
                    return Err(ContractError::Refused(EconomyError::InactiveAccount(
                        template.debit_account,
                    )));
                }
                if matches!(acct.owner, PrincipalId::System(_))
                    || principal_key(&acct.owner) != party_key
                {
                    return Err(ContractError::Refused(EconomyError::Unauthorized));
                }
                let neg = template
                    .amount
                    .checked_neg()
                    .ok_or(ContractError::Overflow)?;
                if !auth.authorize(actor, acct, neg) {
                    return Err(ContractError::Refused(EconomyError::Unauthorized));
                }
                let slot = oblig_per_account
                    .entry(template.debit_account)
                    .or_insert(Amount::ZERO);
                *slot = slot
                    .checked_add(template.amount)
                    .ok_or(ContractError::Overflow)?;
            }
            Deliverable::TitleTransfer { object, from, to } if principal_key(from) == party_key => {
                let asset = snap
                    .asset(*object)
                    .ok_or(ContractError::NoSuchAsset(*object))?;
                if asset.frozen {
                    return Err(ContractError::Refused(EconomyError::AssetFrozen(*object)));
                }
                if asset.lifecycle != crate::record::AssetLifecycle::Active
                    || principal_key(&asset.title_owner) != party_key
                {
                    return Err(ContractError::NoSuchAsset(*object));
                }
                if !auth.authorize_title_transfer(actor, asset, to) {
                    return Err(ContractError::Refused(EconomyError::Unauthorized));
                }
            }
            Deliverable::Collateral { object, from } if principal_key(from) == party_key => {
                let asset = snap
                    .asset(*object)
                    .ok_or(ContractError::NoSuchAsset(*object))?;
                if asset.frozen {
                    return Err(ContractError::Refused(EconomyError::AssetFrozen(*object)));
                }
                if asset.lifecycle != crate::record::AssetLifecycle::Active
                    || principal_key(&asset.title_owner) != party_key
                {
                    return Err(ContractError::NoSuchAsset(*object));
                }
                if !auth.authorize_collateral(actor, asset) {
                    return Err(ContractError::Refused(EconomyError::Unauthorized));
                }
            }
            _ => {}
        }
    }

    if oblig_per_account.is_empty() {
        return Ok(());
    }

    let now = ctx.world().now();
    for (debit_id, oblig_sum) in oblig_per_account {
        let acct = snap
            .account(debit_id)
            .ok_or(ContractError::NoSuchAccount(debit_id))?;
        let mut cons_sum = Amount::ZERO;
        for cons in &c.consent.terms.consideration {
            if cons.account == debit_id && principal_key(&cons.from) == party_key {
                cons_sum = cons_sum
                    .checked_add(cons.amount)
                    .ok_or(ContractError::Overflow)?;
            }
        }
        let combined = oblig_sum
            .checked_add(cons_sum)
            .ok_or(ContractError::Overflow)?;
        let neg_combined = combined.checked_neg().ok_or(ContractError::Overflow)?;
        // Re-check cumulative obligation + consideration amount against GrantLimit.
        if !auth.authorize(actor, acct, neg_combined) {
            return Err(ContractError::Refused(EconomyError::Unauthorized));
        }
        // Enforce the debit account's ApprovalRule threshold and rolling window:
        // standing obligations are exempt from the rolling window at sweep time
        // (`ObligationAuth::window_exempt`), so accepting a contract that creates
        // obligations over an account's threshold or window budget must fail closed.
        if let Some(rule) = acct.approval.as_ref() {
            if combined > rule.threshold {
                return Err(ContractError::Refused(EconomyError::ApprovalRequired));
            }
            if let Some(window) = rule.window.as_ref() {
                let mut projected: i128 = store
                    .spent_in_window(debit_id, now, window.period_secs)
                    .widen();
                projected = projected.saturating_add(cons_sum.widen());
                for d in &c.consent.terms.deliverables {
                    if let Deliverable::Obligation { template } = d
                        && template.debit_account == debit_id
                        && principal_key(&template.debtor) == party_key
                    {
                        let commitment = template.amount.widen().saturating_mul(fires_in_window(
                            &template.schedule,
                            window.period_secs,
                        ));
                        projected = projected.saturating_add(commitment);
                    }
                }
                // The account is `party`'s, so whatever is taken from it is a debt of theirs.
                for existing in snap.open_obligations_of(party) {
                    if existing.debit_account == debit_id {
                        let commitment = existing.amount.widen().saturating_mul(fires_in_window(
                            &existing.schedule,
                            window.period_secs,
                        ));
                        projected = projected.saturating_add(commitment);
                    }
                }
                if projected > window.total.widen() {
                    return Err(ContractError::Refused(EconomyError::ApprovalRequired));
                }
            }
        }
    }
    Ok(())
}

/// The hold ops a backed acceptance adds to its escrow plan (doc 48 cut EX.1a): the
/// release of the backing hold, and the remainder placed again with the backing hold's
/// own purpose, beneficiary and deadline when anything remains. Refused unless the party
/// owes exactly one consideration, from the backing hold's own account, and no more than
/// the hold reserves.
fn backed_ops(
    hold: &crate::record::Hold,
    considerations: &[Consideration],
) -> Result<(Vec<HoldOp>, Option<HoldOp>), ContractError> {
    let [owed] = considerations else {
        return Err(ContractError::NoStanding);
    };
    if owed.account != hold.account || owed.amount > hold.amount {
        return Err(ContractError::NoStanding);
    }
    let left = hold
        .amount
        .checked_sub(owed.amount)
        .ok_or(ContractError::NoStanding)?;
    let remainder = (!left.is_zero()).then(|| HoldOp::Place {
        account: hold.account,
        amount: left,
        beneficiary: hold.beneficiary.clone(),
        purpose: hold.purpose.clone(),
        expires: hold.expires,
    });
    Ok((vec![HoldOp::Release { hold: hold.id }], remainder))
}

/// The escrow hold ids a backed acceptance's plan mints (doc 48 cut EX.1a): the engine
/// mints one id per `Place` from `floor`, in the plan's canonical hold-op order, so the
/// escrow and the remainder are predicted in that order and the escrow ids kept.
fn predict_backed(floor: u64, escrow: &[HoldOp], remainder: Option<&HoldOp>) -> Vec<HoldId> {
    let mut places: Vec<(&HoldOp, bool)> = escrow.iter().map(|op| (op, true)).collect();
    places.extend(remainder.map(|op| (op, false)));
    places.sort_by_key(|(op, _)| crate::hash::hold_op_key(op));
    places
        .iter()
        .enumerate()
        .filter(|(_, (_, is_escrow))| *is_escrow)
        .map(|(i, _)| HoldId(floor.saturating_add(u64::try_from(i).unwrap_or(u64::MAX))))
        .collect()
}

// ---- activation -----------------------------------------------------------

/// Every party has accepted: bring the contract into force (§5).
///
/// Three things happen, in this order and for this reason:
///
/// 1. the state moves to `Active`, which is what makes the `DepositInto` custody lock
///    real and what makes `ContractAuth` answer at all;
/// 2. the deposits already sitting in the named vaults are recorded with **the
///    depositor the journal names**, so a later refund can put them back;
/// 3. the pledges are encumbered and the `Obligation` deliverables are created.
///
/// Step 3 is a second post, and it can fail (a frozen asset, an encumbrance cap, an
/// exhausted allocator). It must not be allowed to undo step 1 — the escrow is
/// already placed and durable — so a failure here **disputes** the contract and pages
/// a human rather than returning an error that would discard the deferred writes of
/// a post that has already happened.
pub(crate) fn activate(ctx: &mut Ctx<'_>, id: ContractId) {
    let Some(mut c) = live_contract(ctx, id) else {
        return;
    };
    if c.state != ContractState::Offered || !c.fully_accepted() {
        return;
    }
    // E6b independent verify fold (M1): **the same object cannot be two live
    // contracts' deposit deliverable.** `check_offerable` refuses it at the offer,
    // but two offers can both pass that gate before either activates — the lock is
    // taken at `Active` — so the last gate is here, where the lock is about to be
    // taken. Activating anyway would make one hand-over satisfy both escrows.
    // Nothing is stranded: the contract goes `Disputed` with its escrow frozen, which
    // is exactly what an activation that cannot place its pledges already does.
    let contested: Option<(ObjId, ContractId)> = {
        let Some(store) = ctx.w.module_state::<EconomyStore>() else {
            return;
        };
        let snapshot = store.snapshot();
        c.consent
            .conditions
            .iter()
            .filter_map(|con| match con {
                crate::contract::TypedCondition::DepositInto { object, .. } => Some(*object),
                _ => None,
            })
            .find_map(|object| {
                snapshot
                    .deposit_lock_of(object)
                    .filter(|held| *held != id)
                    .map(|held| (object, held))
            })
    };
    if let Some((object, held)) = contested {
        dispute_with(
            ctx,
            id,
            format!(
                "contract #{id} names object #{} as its deposit, and live contract #{held} already \
                 does: one delivery cannot pay two agreements. Its escrow is frozen until a human \
                 decides",
                object.0
            ),
        );
        return;
    }
    c.state = ContractState::Active;
    c.deposits = record_deposits(ctx, &c);
    if let Err(error) = save(ctx, c.clone()) {
        report_contract_write_refusal(ctx, &error);
        return;
    }
    notify_parties(
        ctx,
        &c,
        &format!("Contract #{id} is active: every party has accepted."),
    );

    let ops = crate::contract::activation_asset_ops(&c);
    if !ops.is_empty() {
        let mut plan = EconomyPlan::new(
            activate_key(&c),
            c.issuer.clone(),
            EconomicCause::Internal {
                kind: SmolStr::new_static("contract"),
                id: id.0,
            },
            Vec::new(),
        );
        plan.description = format!("activation of contract {id}");
        plan.visibility = c.consent.visibility.clone();
        plan.asset_ops = ops;
        let owned = c.clone();
        let outcome = {
            let auth = {
                let Some(store) = ctx.w.module_state::<EconomyStore>() else {
                    return;
                };
                ContractAuth::settling(&owned, store.snapshot(), None)
            };
            api::post_with(ctx, &plan, PostAuth::Injected(&auth))
        };
        match outcome {
            Ok(PostOutcome::Posted(_) | PostOutcome::AlreadyPosted(_)) => {}
            Ok(PostOutcome::NeedsApproval(_)) | Err(_) => {
                let detail = match outcome {
                    Err(e) => e.to_string(),
                    _ => "the activation asked for an approval nothing can collect".to_string(),
                };
                tracing::error!(contract = id.0, %detail, "economy: a contract could not place its pledges");
                dispute_with(
                    ctx,
                    id,
                    format!(
                        "contract #{id} could not place the claims its terms pledge: {detail}. Its \
                         escrow is frozen until a human decides"
                    ),
                );
                return;
            }
        }
    }
    create_lease_obligations(ctx, id);
    // E4c verify fold, E4a: canon evidence is **edge-triggered**, and the edge for a
    // record that landed while this contract was still `Offered` is gone. Re-scan
    // what the world has announced since the economy booted, now that there is a live
    // contract to answer. It records nothing twice — a filled slot is skipped — and
    // it may settle in this same step, which is the point.
    crate::attest::rescan_canon_tail(ctx, crate::attest::RescanTrigger::Activation);
}

/// Record what is already deposited into this contract's named vaults, and who put
/// it there — from the **journal's** last-custody map, never from a claim (§5).
fn record_deposits(ctx: &Ctx<'_>, c: &EconomicContract) -> Vec<DepositRecord> {
    let Some(store) = ctx.w.module_state::<EconomyStore>() else {
        return Vec::new();
    };
    let mut out: Vec<DepositRecord> = Vec::new();
    for condition in &c.consent.conditions {
        let TypedCondition::DepositInto { object, vault } = condition else {
            continue;
        };
        let Some(mark) = store.last_custody(*object) else {
            continue;
        };
        if mark.vault != *vault || mark.direction != crate::record::CustodyDirection::Deposit {
            continue;
        }
        if out.len() >= MAX_DEPOSITS {
            break;
        }
        out.push(DepositRecord {
            object: *object,
            vault: *vault,
            deposited_by: mark.by.clone(),
            at: mark.at,
        });
    }
    out
}

/// Create the obligations this contract's `Obligation` deliverables describe, with
/// `cause: Contract(id)` — so E4b1's boot already suspends them when the contract
/// stops being live, and this cut's unwind cancels them outright.
fn create_lease_obligations(ctx: &mut Ctx<'_>, id: ContractId) {
    let Some(c) = live_contract(ctx, id) else {
        return;
    };
    let templates: Vec<ObligationTemplate> = c
        .consent
        .terms
        .deliverables
        .iter()
        .filter_map(|d| match d {
            Deliverable::Obligation { template } => Some((**template).clone()),
            _ => None,
        })
        .collect();
    for t in templates {
        // Already created (a re-run after a restart)? The cause is the key.
        let exists = ctx.w.module_state::<EconomyStore>().is_some_and(|s| {
            s.snapshot().obligations().any(|o| {
                o.cause == ObligationCause::Contract(id)
                    && o.debit_account == t.debit_account
                    && o.credit_account == t.credit_account
            })
        });
        if exists {
            continue;
        }
        let minted = ctx
            .w
            .module_state_mut::<EconomyStore>()
            .and_then(EconomyStore::alloc_obligation);
        let Some(oid) = minted else {
            // H4 (E4b2-D33): an exhausted allocator is not a reason to lose the
            // world — but a lease that is active with no rent record is a fact a
            // person has to hear. Level 2, on the contract, deduped by subject.
            tracing::error!(
                contract = id.0,
                "economy: the obligation allocator is exhausted; a lease has no rent record"
            );
            let now = ctx.w.now();
            let _ = crate::sweep::page(
                ctx,
                crate::escalation::EscalationKind::AllocatorExhausted,
                crate::escalation::EscalationSubject::Contract(id),
                None,
                format!(
                    "contract #{id} activated as a lease but its rent could not be recorded: \
                     the obligation allocator is exhausted, so the lease is running with no \
                     rent record"
                ),
                vec![format!("@contract/show #{id}")],
                now,
            );
            continue;
        };
        let o = Obligation {
            id: oid,
            debtor: t.debtor.clone(),
            creditor: t.creditor.clone(),
            debit_account: t.debit_account,
            credit_account: t.credit_account,
            amount: t.amount,
            schedule: t.schedule,
            grace: t.grace,
            notify_on_success: t.notify_on_success,
            status: ObligationStatus::Active,
            cause: ObligationCause::Contract(id),
            minted_by: None,
            periods_settled: 0,
            history: Vec::new(),
            settled_total: 0,
            missed_total: 0,
            service_terms: None,
            arrears: None,
            forgiven_total: 0,
            suspensions: std::collections::BTreeSet::new(),
            revision: 1,
        };
        api::put_obligation(ctx, o);
        let meta = ctx
            .w
            .module_state::<EconomyStore>()
            .map(EconomyStore::meta_doc);
        if let Some(meta) = meta {
            api::persist_meta(ctx.out, meta);
        }
    }
}

/// Cancel every obligation this contract created (a lease's rent stops when the
/// lease does).
fn cancel_lease_obligations(ctx: &mut Ctx<'_>, id: ContractId) {
    let doomed: Vec<Obligation> = ctx
        .w
        .module_state::<EconomyStore>()
        .map(|s| {
            s.snapshot()
                .obligations()
                .filter(|o| o.cause == ObligationCause::Contract(id))
                .filter(|o| {
                    !matches!(
                        o.status,
                        ObligationStatus::Cancelled | ObligationStatus::Satisfied
                    )
                })
                .cloned()
                .collect()
        })
        .unwrap_or_default();
    for mut o in doomed {
        o.status = ObligationStatus::Cancelled;
        o.revision = o.revision.saturating_add(1);
        api::put_obligation(ctx, o);
    }
}

fn live_contract(ctx: &Ctx<'_>, id: ContractId) -> Option<EconomicContract> {
    legacy_contract(ctx.w, id)
}

/// [`live_contract`] for one who only reads.
fn legacy_contract(w: &World, id: ContractId) -> Option<EconomicContract> {
    w.module_state::<EconomyStore>()?
        .snapshot()
        .contract(id)
        .filter(|contract| contract.consent.managed.is_none())
        .cloned()
}

// ---- @contract/attest -----------------------------------------------------

/// That `c` is in a state in which its conditions can be attested.
fn check_attestable(c: &EconomicContract) -> Result<(), String> {
    // `Disputed` is deliberately included: evidence often arrives *because* somebody
    // disputed, and recording it is what lets `@contract/agree`/`resolve` settle
    // afterwards. Attesting a disputed contract records the attestation and settles
    // nothing — `promote_and_settle` only ever moves an `Active`/`ReadyToSettle` one,
    // so a disputed contract's escrow stays frozen exactly as §5 requires.
    if !matches!(
        c.state,
        ContractState::Active | ContractState::ReadyToSettle | ContractState::Disputed
    ) {
        return Err(format!("Contract #{} is not live.", c.id));
    }
    Ok(())
}

/// **What `@contract/attest` checks of condition `n`**, and who it says may attest it.
fn check_attest(ctx: &impl Asks, c: &EconomicContract, n: usize) -> Result<AttestorSet, String> {
    let Some(TypedCondition::Attestation { by }) = c.consent.conditions.get(n) else {
        return Err(format!(
            "Contract #{} has no attestable condition {n}.",
            c.id
        ));
    };
    // **An attestation is written once** (E4b2 verify fold, M5). Overwriting a filled
    // slot re-stamped `at`, which is the anchor an `After` condition counts its delay
    // from — so a party could push a consented settlement delay forward indefinitely
    // by re-attesting, one command at a time, and the contract would never mature.
    // The one exception is an attestor who no longer qualifies live: their record has
    // stopped counting at re-verification anyway, so replacing it is the difference
    // between a contract that can settle and one that is stuck.
    let filled = c.satisfied.get(n).and_then(|s| s.as_ref());
    let me = PrincipalId::Object(ctx.asker());
    let auth = api::WorldAuth { w: ctx.world() };
    let qualifies = |set: &AttestorSet| -> bool {
        use crate::engine::AuthEval;
        auth.authorize_attestor(&me, set)
    };
    if let Some(recorded) = filled {
        let set = c.consent.adjudicator.clone().unwrap_or_else(|| by.clone());
        let stands = match &recorded.by {
            AttestorRef::Principal(p) => {
                use crate::engine::AuthEval;
                matches!(&set, AttestorSet::Party(want) if want == p)
                    || auth.authorize_attestor(p, &set)
            }
            // A canon record, a fact, the clock, an observation and a staff
            // resolution are not people; nothing about them stops qualifying, so
            // they stand.
            AttestorRef::Canon { .. }
            | AttestorRef::Fact(_)
            | AttestorRef::Clock
            | AttestorRef::Observed { .. }
            | AttestorRef::StaffOverride { .. } => true,
        };
        if stands {
            return Err(format!(
                "Contract #{}: condition {n} is already attested.",
                c.id
            ));
        }
    }
    // 08e answer 6: when the surface NAMES an adjudicator, that authority **replaces**
    // each condition's own attestor set. Runners consent to the adjudicator when they
    // accept, and the whole point of consenting to an authority is that an interested
    // party asserting the same fact is not the same thing. `condition_holds` honours
    // it symmetrically, so the adjudicator's word re-verifies at settlement.
    match &c.consent.adjudicator {
        Some(adjudicator) => {
            if !qualifies(adjudicator) {
                return Err(format!(
                    "Contract #{} names an adjudicator, and only they may attest its conditions.",
                    c.id
                ));
            }
        }
        None => {
            if !qualifies(by) {
                return Err(format!("Condition {n} is not yours to attest."));
            }
        }
    }
    Ok(by.clone())
}

/// **Whether `@contract/attest` would record condition `n` of `c`.**
pub(crate) fn would_attest(ctx: &impl Asks, c: &EconomicContract, n: usize) -> Result<(), String> {
    check_attestable(c)?;
    check_attest(ctx, c, n).map(drop)
}

fn contract_attest(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/attest <id>=<condition number>";
    let c = contract_of(ctx, ctx.args.lhs())?;
    check_attestable(&c).map_err(CmdError::msg)?;
    let n: usize = ctx
        .args
        .rhs()
        .and_then(|s| s.trim().parse().ok())
        .ok_or_else(|| CmdError::msg(USAGE))?;
    let by = check_attest(ctx, &c, n).map_err(CmdError::msg)?;
    let me = PrincipalId::Object(ctx.actor);
    // **Whose attestation is it?** (A3) When the set names a `Party` and the actor
    // merely acts for that party — an org's capability holder speaking for
    // `org:Ironhold` — the record names the **party**, with the human in `source`.
    // Recording the individual instead would make `attestation_matches` (which
    // compares the recorded principal to the named party, and deliberately does not
    // re-qualify — a party attestation stands once given) fail forever, so an
    // org-attested condition could be attested and then never settle.
    let recorded_by = match (&c.consent.adjudicator, &by) {
        (None, AttestorSet::Party(p)) if p != &me => p.clone(),
        _ => me,
    };
    let now = ctx.w.now();
    let mut c = c;
    if c.satisfied.len() < c.consent.conditions.len() {
        c.satisfied.resize(c.consent.conditions.len(), None);
    }
    if let Some(slot) = c.satisfied.get_mut(n) {
        *slot = Some(Attestation {
            by: AttestorRef::Principal(recorded_by),
            at: now,
            clock: EconomicClock::RealUtc,
            source: SmolStr::new(format!("actor:{}", ctx.actor.0)),
        });
    }
    let id = c.id;
    save(ctx, c).map_err(|error| CmdError::msg(error.to_string()))?;
    info(ctx, format!("Contract #{id}: condition {n} attested."));
    // §3.5: the step that satisfies the last condition settles in the same step if
    // every re-verification passes.
    promote_and_settle(ctx, id, true);
    ctx.gate_on_durable_ack();
    Ok(())
}

// ---- settlement -----------------------------------------------------------

/// What one settlement attempt did.
pub(crate) enum Settled {
    /// Posted (or already posted) as this transaction.
    Posted(crate::ids::TransactionId),
    /// Re-verification (or the plan) refused; nothing moved.
    ///
    /// It carries the resources the detail **names** (E4b2 verify fold, A6) as well
    /// as the text, because the text goes to a party: `no usable account: 12` and
    /// `hold 7 is no longer held` are answers about somebody else's wallet, and a
    /// runner who agrees a settlement should not learn from the refusal that the
    /// Johnson's account has been frozen. `refusal_text` collapses those.
    Refused(String, Vec<NamedResource>),
    /// Nothing to do: the contract is not ready, or the outcome table says nothing
    /// happened yet.
    NotReady,
}

/// Render a settlement refusal for a **party** (A6): the detail when every resource
/// it names is one they may view, and otherwise the fact that it failed and that a
/// human has been told — which is all they are owed and all they need.
fn refusal_text(ctx: &Ctx<'_>, detail: &str, named: &[NamedResource]) -> String {
    if named.iter().any(|r| is_hidden(ctx, *r)) {
        "it could not settle; staff have been paged".to_string()
    } else {
        detail.to_string()
    }
}

/// Move a live contract to `ReadyToSettle` if its conditions now hold, and settle it
/// if `settle_now`.
pub(crate) fn promote_and_settle(ctx: &mut Ctx<'_>, id: ContractId, settle_now: bool) -> Settled {
    promote_and_settle_with(ctx, id, settle_now, Vec::new())
}

/// [`promote_and_settle`] with **companion container docs that ride the settlement
/// post's own batch** (E4b2 verify fold, B2's mechanism; E4c's canon observer is the
/// caller).
///
/// The observer records an attestation and settles on it in one step. Handing the
/// attested record to the post means the journal append that paid the split and the
/// evidence that justified it are one durable write: a batch that carries the money
/// can never fail to carry the reason.
pub(crate) fn promote_and_settle_with(
    ctx: &mut Ctx<'_>,
    id: ContractId,
    settle_now: bool,
    companions: Vec<EconomicContract>,
) -> Settled {
    let Some(c) = live_contract(ctx, id) else {
        return Settled::NotReady;
    };
    if !matches!(
        c.state,
        ContractState::Active | ContractState::ReadyToSettle
    ) {
        return Settled::NotReady;
    }
    // A contract on its way out does not settle on the way (M2+M3): the unwind's plan
    // may already be durable, and paying the split out on top of it would spend the
    // escrow twice.
    if c.pending.is_some() {
        return Settled::NotReady;
    }
    let verdict = {
        let Some(store) = ctx.w.module_state::<EconomyStore>() else {
            return Settled::NotReady;
        };
        let providers = store.providers();
        let custody = WorldCustody {
            w: ctx.w,
            providers,
        };
        let facts = scoped::ContextualWorldFacts {
            ctx,
            providers: store.facts(),
        };
        let world = api::WorldAuth { w: ctx.w };
        let gate = store.key_gate();
        let env = ValidateEnv {
            keys: &gate,
            auth: &world,
            custody: &custody,
            facts: &facts,
            now: ctx.w.now(),
            ic_now: ctx.w.game_now_unix(),
            next_hold_id: store.peek_next_hold(),
            spent: std::collections::BTreeMap::new(),
        };
        readiness(&c, store.snapshot(), &env)
    };
    match verdict {
        Readiness::NotYet => return Settled::NotReady,
        // A contract that cannot settle at all as it stands is a decision, not a wait
        // (§3.5: an ambiguous outcome is `Disputed`). Retrying it every thirty seconds
        // would freeze the escrow indefinitely and tell nobody.
        Readiness::Undecidable(e) => {
            let named = e.named_resources();
            return note_settle_failure(ctx, id, &e.to_string(), &named, true);
        }
        Readiness::Ready(_) => {}
    }
    if c.state == ContractState::Active {
        let mut next = c.clone();
        next.state = ContractState::ReadyToSettle;
        if let Err(error) = save(ctx, next) {
            report_contract_write_refusal(ctx, &error);
            return Settled::Refused(error.to_string(), error.named_resources());
        }
    }
    if !settle_now {
        return Settled::NotReady;
    }
    settle_with(ctx, id, companions)
}

/// Attempt one settlement of a `ReadyToSettle` (or `Active`) contract.
///
/// The plan is built against the live world and re-verifies every gating condition on
/// the way (E4a verify fold, finding 6), the outcome is resolved from the same world,
/// and the post runs under a [`ContractAuth`] bounded to exactly that outcome. A
/// failure leaves the contract `ReadyToSettle` with a loud log and one more
/// `settle_attempts`; at [`MAX_SETTLE_ATTEMPTS`] it is `Disputed` and paged.
pub(crate) fn settle(ctx: &mut Ctx<'_>, id: ContractId) -> Settled {
    settle_with(ctx, id, Vec::new())
}

/// [`settle`], with companion container docs riding the post's batch (E4c).
fn settle_with(ctx: &mut Ctx<'_>, id: ContractId, companions: Vec<EconomicContract>) -> Settled {
    let Some(c) = live_contract(ctx, id) else {
        return Settled::NotReady;
    };
    if !matches!(
        c.state,
        ContractState::Active | ContractState::ReadyToSettle
    ) {
        return Settled::NotReady;
    }
    let built = {
        let Some(store) = ctx.w.module_state::<EconomyStore>() else {
            return Settled::NotReady;
        };
        let providers = store.providers();
        let custody = WorldCustody {
            w: ctx.w,
            providers,
        };
        let facts = scoped::ContextualWorldFacts {
            ctx,
            providers: store.facts(),
        };
        let world = api::WorldAuth { w: ctx.w };
        let gate = store.key_gate();
        let env = ValidateEnv {
            keys: &gate,
            auth: &world,
            custody: &custody,
            facts: &facts,
            now: ctx.w.now(),
            ic_now: ctx.w.game_now_unix(),
            next_hold_id: store.peek_next_hold(),
            spent: std::collections::BTreeMap::new(),
        };
        let snap = store.snapshot();
        prepare_settlement(&c, snap, &env)
    };
    let prepared = match built {
        Ok(v) => v,
        Err(e) => {
            let named = e.named_resources();
            return note_settle_failure(
                ctx,
                id,
                &e.to_string(),
                &named,
                matches!(e, ContractError::AmbiguousOutcome),
            );
        }
    };
    let terminal_write = match prepare_save(ctx, c.clone()) {
        Ok(write) => write,
        Err(error) => return Settled::Refused(error.to_string(), error.named_resources()),
    };
    let posted = api::post_with_companions(
        ctx,
        prepared.plan(),
        PostAuth::Injected(prepared.authorization()),
        companions,
    );
    // The preparation borrows the exact consent carrier. Only the existing post
    // result below decides whether that carrier becomes terminal.
    drop(prepared);
    match posted {
        Ok(PostOutcome::Posted(tx) | PostOutcome::AlreadyPosted(tx)) => {
            let mut next = c;
            next.state = ContractState::Settled { transaction: tx };
            next.settle_attempts = 0;
            api::install_contract_write(ctx, terminal_write.settled(tx));
            // P2-MOD-1: non-lease contract obligations terminate when the
            // contract settles; only lease-shaped contracts carry rent beyond
            // settlement.
            if !crate::contract::is_lease_shaped(&next) {
                cancel_lease_obligations(ctx, id);
            }
            notify_parties(ctx, &next, &format!("Contract #{id} has settled."));
            Settled::Posted(tx)
        }
        Ok(PostOutcome::NeedsApproval(request)) => note_settle_failure(
            ctx,
            id,
            &format!(
                "the settlement asked for approval (request #{request}), which nothing can collect"
            ),
            &[],
            true,
        ),
        // Doc 13 W2 (W-D1): the key is being read from the store; the next fire
        // retries, and no attempt is counted.
        Err(EconomyError::RetryShortly) => {
            tracing::info!(
                contract = id.0,
                "economy: a contract settlement waits on its key document"
            );
            Settled::NotReady
        }
        Err(e) => {
            let named = e.named_resources();
            note_settle_failure(ctx, id, &e.to_string(), &named, false)
        }
    }
}

/// Record a failed settlement attempt: loud log, `ReadyToSettle` kept, and
/// `Disputed` + a level-2 page once the attempts are spent (or at once, for a
/// failure no retry can fix — an ambiguous outcome is a decision, not a wait).
fn note_settle_failure(
    ctx: &mut Ctx<'_>,
    id: ContractId,
    detail: &str,
    named: &[NamedResource],
    terminal: bool,
) -> Settled {
    let refused = || Settled::Refused(detail.to_string(), named.to_vec());
    let Some(mut c) = live_contract(ctx, id) else {
        return refused();
    };
    if !matches!(
        c.state,
        ContractState::Active | ContractState::ReadyToSettle
    ) {
        return refused();
    }
    tracing::warn!(
        contract = id.0,
        detail,
        "economy: a contract settlement was refused; nothing moved"
    );
    c.settle_attempts = c.settle_attempts.saturating_add(1);
    let spent = terminal || c.settle_attempts >= MAX_SETTLE_ATTEMPTS;
    if c.state == ContractState::Active {
        c.state = ContractState::ReadyToSettle;
    }
    if let Err(error) = save(ctx, c) {
        report_contract_write_refusal(ctx, &error);
        return Settled::Refused(error.to_string(), error.named_resources());
    }
    if spent {
        dispute_with(
            ctx,
            id,
            format!(
                "contract #{id} could not settle after {MAX_SETTLE_ATTEMPTS} attempts: {detail}. \
                 Its escrow is frozen until a human decides"
            ),
        );
    }
    refused()
}

// ---- dispute, agreement, resolution ---------------------------------------

/// Move a contract to `Disputed` and open the level-2 record for it, through the
/// **ladder's** own `page` (§4.8): one open record per subject, an acknowledged one
/// reopened rather than re-minted.
pub(crate) fn dispute_with(ctx: &mut Ctx<'_>, id: ContractId, context: String) {
    let Some(mut c) = live_contract(ctx, id) else {
        return;
    };
    // A **terminal** contract is not moved to `Disputed` — that would be a state
    // machine going backwards — but it is still **paged** (E4b2 verify fold, M2+M3).
    // The old early return meant every problem discovered about a settled, cancelled
    // or expired contract went nowhere at all: exactly the class of problem that has
    // already touched money and most needs a human.
    if !c.state.is_terminal() && c.state != ContractState::Disputed {
        c.state = ContractState::Disputed;
        c.disputed_at = Some(ctx.w.now());
        if let Err(error) = save(ctx, c.clone()) {
            report_contract_write_refusal(ctx, &error);
            return;
        }
        notify_parties(
            ctx,
            &c,
            &format!("Contract #{id} is disputed: its escrow is frozen until it is resolved."),
        );
    }
    let now = ctx.w.now();
    crate::sweep::page(
        ctx,
        EscalationKind::SettlementRefused,
        EscalationSubject::Contract(id),
        None,
        context,
        vec![
            format!("@contract/show #{id}"),
            format!("@contract/resolve #{id}=settle"),
            format!("@contract/resolve #{id}=refund"),
        ],
        now,
    );
}

/// **What `@contract/dispute` checks.**
pub(crate) fn check_dispute(ctx: &impl Asks, c: &EconomicContract) -> Result<(), String> {
    let party = acting_party(ctx, c, "contract.dispute");
    let admin = is_admin(ctx.world(), ctx.asker());
    if party.is_none() && !admin {
        return Err(NO_SUCH.to_owned());
    }
    // Doc 18 cut IC14 row 7 (lead ruling L6): the composition-frozen veto, asked for
    // a non-admin party only, before the state check — a seller may not dispute their
    // own sale into a bid. Staff resolve through `@contract/resolve`, never asked.
    if let (false, Some(party)) = (admin, party.as_ref()) {
        let guard = ctx
            .world()
            .module_state::<EconomyStore>()
            .and_then(EconomyStore::dispute_guard);
        if let Some(line) = guard.and_then(|guard| guard.refusal(ctx.world(), c, party)) {
            return Err(line.to_owned());
        }
    }
    if !matches!(
        c.state,
        ContractState::Active | ContractState::ReadyToSettle
    ) {
        return Err(format!("Contract #{} is not live.", c.id));
    }
    Ok(())
}

fn contract_dispute(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let c = contract_of(ctx, ctx.args.lhs())?;
    check_dispute(ctx, &c).map_err(CmdError::msg)?;
    let id = c.id;
    dispute_with(ctx, id, format!("contract #{id} was disputed by a party"));
    info(
        ctx,
        format!(
            "Contract #{id} is disputed. Its escrow is frozen: nothing is released and nothing is \
             captured until every party agrees (@contract/agree #{id}=settle|refund) or staff \
             resolve it."
        ),
    );
    ctx.gate_on_durable_ack();
    Ok(())
}

/// **What `@contract/agree` checks**, whichever party the actor agrees for.
pub(crate) fn check_agree(ctx: &impl Asks, c: &EconomicContract) -> Result<(), String> {
    if c.state != ContractState::Disputed {
        return Err(format!("Contract #{} is not disputed.", c.id));
    }
    // E4b2 verify fold, A5: agreeing is an **accept-level** right, not a dispute-level
    // one. `contract.dispute` is the power to freeze an org's escrow and demand a
    // human look at it — a safety valve, deliberately cheap to hand out. Agreeing
    // disposes of the money: a unanimous `settle` pays the whole escrow out, a
    // unanimous `refund` unwinds an agreement the org is bound to. Consenting the org
    // to a disposition is exactly what `contract.accept` is.
    let speaks = acting_party(ctx, c, "contract.accept").is_some();
    speaks.then_some(()).ok_or_else(|| NO_SUCH.to_owned())
}

fn contract_agree(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/agree <id>=settle|refund [as=<principal>]";
    let c = contract_of(ctx, ctx.args.lhs())?;
    check_agree(ctx, &c).map_err(CmdError::msg)?;
    let (word, named) = split_as(ctx.args.rhs().unwrap_or_default());
    let party = named_party(ctx, &c, named).map_err(CmdError::msg)?;
    let resolution = match word.to_ascii_lowercase().as_str() {
        "settle" => Resolution::Settle,
        "refund" => Resolution::Refund,
        _ => return Err(CmdError::msg(USAGE)),
    };
    let now = ctx.w.now();
    let mut c = c;
    c.agreements
        .retain(|a| principal_key(&a.party) != principal_key(&party));
    if c.agreements.len() >= MAX_AGREEMENTS {
        return Err(CmdError::msg("Too many recorded agreements."));
    }
    c.agreements.push(PartyAgreement {
        party,
        resolution,
        at: now,
    });
    // Level 0 (§4.6): unanimity among the parties resolves a dispute with no staff at
    // all — the owner's operating constraint is that a game may have one staffer who
    // is hours away, so the economy resolves whatever it can determine itself.
    let unanimous = c.consent.parties.iter().all(|p| {
        c.agreements
            .iter()
            .any(|a| principal_key(&a.party) == principal_key(p) && a.resolution == resolution)
    });
    let id = c.id;
    save(ctx, c).map_err(|error| CmdError::msg(error.to_string()))?;
    info(
        ctx,
        format!("Contract #{id}: your agreement to {resolution:?} is recorded."),
    );
    if unanimous {
        info(
            ctx,
            format!("Every party agrees; contract #{id} is being resolved."),
        );
        apply_resolution(ctx, id, resolution);
    }
    ctx.gate_on_durable_ack();
    Ok(())
}

/// `@contract/resolve <id>=settle|refund [reason]` — staff, level 2 of the ladder.
///
/// **`settle` records a staff attestation on every unmet `Attestation` condition**
/// (E4c verify fold, E4b), canon sets included. Canon evidence is edge-triggered: a
/// record that landed while the economy was frozen, before the contract came into
/// force, or before the fact provider it names was ever wired, is an edge nobody can
/// produce again — and without this the escrow sat frozen until its deadline with a
/// staffer looking at a resolve command that refused to do anything. The override is
/// visible on the document forever, naming the staffer and their reason.
///
/// It moves **no deterministic condition**. A `Fact`, a `DepositInto`, a `TitleHeld`,
/// a `Before` or an `After` is re-verified against the live world at settlement
/// exactly as before, so staff can resolve a question of *evidence* and never a
/// question of *fact*: the goods are in the vault or they are not.
fn contract_resolve(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @contract/resolve <id>=settle|refund [reason]   (staff)";
    if !is_admin(ctx.w, ctx.actor) {
        return Err(CmdError::msg(NO_SUCH));
    }
    let c = contract_of(ctx, ctx.args.lhs())?;
    if c.state != ContractState::Disputed {
        return Err(CmdError::msg(format!(
            "Contract #{} is not disputed.",
            c.id
        )));
    }
    let rhs = ctx.args.rhs().unwrap_or("").trim().to_string();
    let (verb, reason) = match rhs.split_once(char::is_whitespace) {
        Some((v, rest)) => (v.to_ascii_lowercase(), rest.trim().to_string()),
        None => (rhs.to_ascii_lowercase(), String::new()),
    };
    let resolution = match verb.as_str() {
        "settle" => Resolution::Settle,
        "refund" => Resolution::Refund,
        _ => return Err(CmdError::msg(USAGE)),
    };
    let id = c.id;
    if resolution == Resolution::Settle {
        record_staff_override(ctx, id, &reason);
    }
    apply_resolution(ctx, id, resolution);
    ctx.gate_on_durable_ack();
    Ok(())
}

/// Fill every unmet `Attestation` slot with an [`AttestorRef::StaffOverride`].
fn record_staff_override(ctx: &mut Ctx<'_>, id: ContractId, reason: &str) {
    let Some(mut c) = live_contract(ctx, id) else {
        return;
    };
    if c.satisfied.len() < c.consent.conditions.len() {
        c.satisfied.resize(c.consent.conditions.len(), None);
    }
    let now = ctx.w.now();
    let by = PrincipalId::Object(ctx.actor);
    let reason = if reason.is_empty() {
        "resolved by staff"
    } else {
        reason
    };
    let mut wrote = 0usize;
    for i in 0..c.consent.conditions.len() {
        if !matches!(
            c.consent.conditions.get(i),
            Some(TypedCondition::Attestation { .. })
        ) {
            continue;
        }
        let Some(slot) = c.satisfied.get_mut(i) else {
            continue;
        };
        if slot.is_some() {
            continue;
        }
        *slot = Some(Attestation {
            by: AttestorRef::StaffOverride {
                by: by.clone(),
                reason: SmolStr::new(reason),
            },
            at: now,
            clock: EconomicClock::RealUtc,
            source: SmolStr::new(format!("resolve:{}", ctx.actor.0)),
        });
        wrote += 1;
    }
    if wrote == 0 {
        return;
    }
    c.revision = c.revision.saturating_add(1);
    tracing::warn!(
        contract = id.0,
        conditions = wrote,
        actor = ctx.actor.0,
        reason,
        "economy: staff resolved a dispute by attesting unmet conditions"
    );
    info(
        ctx,
        format!(
            "Contract #{id}: {wrote} unmet attestation condition(s) recorded as resolved by you \
             ({reason}). Deterministic conditions are still checked."
        ),
    );
    if let Err(error) = api::put_contract(ctx, c) {
        report_contract_write_refusal(ctx, &error);
    }
}

/// Apply a resolution to a disputed contract.
///
/// `Settle` puts it back to `ReadyToSettle` and attempts a settlement — which
/// **still re-verifies** (D-E4-4): unanimity is consent to settle, not evidence that
/// the goods are in the vault, and the one thing a contract may never do is pay out
/// on a condition that is not true.
fn apply_resolution(ctx: &mut Ctx<'_>, id: ContractId, resolution: Resolution) {
    let Some(mut c) = live_contract(ctx, id) else {
        return;
    };
    if c.state != ContractState::Disputed {
        return;
    }
    match resolution {
        Resolution::Settle => {
            c.state = ContractState::ReadyToSettle;
            c.settle_attempts = 0;
            if let Err(error) = save(ctx, c) {
                report_contract_write_refusal(ctx, &error);
                return;
            }
            match settle(ctx, id) {
                Settled::Posted(tx) => {
                    info(ctx, format!("Contract #{id} settled as transaction #{tx}."));
                }
                // A6: the detail reaches a **party**, so it goes through the hiding
                // renderer first. Naming another party's frozen account in the reply
                // to `@contract/agree` is a disclosure the surface never made.
                Settled::Refused(detail, named) => {
                    let text = refusal_text(ctx, &detail, &named);
                    info(
                        ctx,
                        format!(
                            "Contract #{id} could not settle even so: {text}. Nothing moved; it \
                             stays where it was."
                        ),
                    );
                }
                Settled::NotReady => {
                    info(
                        ctx,
                        format!("Contract #{id} is not in a state that can settle."),
                    );
                }
            }
        }
        Resolution::Refund => {
            unwind(ctx, id, ContractState::Cancelled);
            if live_contract(ctx, id).is_some_and(|c| !c.state.is_terminal()) {
                info(
                    ctx,
                    format!(
                        "Contract #{id}'s refund was refused; nothing moved. It stays in force with \
                         its escrow reserved, the sweep is retrying, and staff have been paged."
                    ),
                );
            }
        }
    }
}

// ---- cancellation, amendment, refunds --------------------------------------

/// Whether an unmanaged contract has no posted economic history — not a
/// Rust-API-filed salvage claim, no escrow, deposits, pending unwinds, canon
/// output, referencing obligations (including ended leases), or live
/// collateral/lease encumbrances — and can therefore be pruned outright once
/// terminal instead of accumulating as a permanent tombstone (P2-MOD-14).
///
/// Deliberately ignores `acceptances` and `amendments`: a zero-consideration
/// contract that was self-accepted or amended before cancellation/expiry still
/// moved zero value and must not become an uncollectable tombstone.
fn has_no_economic_history(c: &EconomicContract, snap: &crate::snapshot::EconomySnapshot) -> bool {
    c.consent.managed.is_none()
        && !snap.is_filed_salvage_claim(c.id)
        && c.escrow.is_empty()
        && c.deposits.is_empty()
        && c.pending.is_none()
        && c.canon_published.is_none()
        && qualifying_escrow(c, snap).holds.is_empty()
        && !snap
            .holds()
            .any(|h| h.purpose == HoldPurpose::Escrow { contract: c.id })
        && !snap
            .obligations()
            .any(|o| o.cause == ObligationCause::Contract(c.id))
        && !snap.assets().any(|a| {
            a.encumbrances.iter().any(|e| {
                matches!(
                    e,
                    crate::record::Encumbrance::Collateral { contract }
                        | crate::record::Encumbrance::Lease { contract, .. }
                        if *contract == c.id
                )
            })
        })
}

/// A terminal unmanaged tombstone (`Cancelled`, `Expired`, or zero-value/no-tx
/// `Settled`) with no economic history (HIGH-22 + P2-MOD-14).
fn is_prunable_zero_history_terminal(
    c: &EconomicContract,
    snap: &crate::snapshot::EconomySnapshot,
) -> bool {
    let terminal_prunable = match c.state {
        ContractState::Cancelled | ContractState::Expired => true,
        ContractState::Settled { transaction } => {
            transaction.0 == 0
                && c.consent.terms.consideration.is_empty()
                && c.consent.terms.deliverables.is_empty()
        }
        ContractState::Draft
        | ContractState::Offered
        | ContractState::Active
        | ContractState::ReadyToSettle
        | ContractState::Disputed => false,
    };
    terminal_prunable && has_no_economic_history(c, snap)
}

/// A terminal unmanaged, non-scoped tombstone (`Cancelled`, `Expired`, or
/// zero-value/no-tx `Settled`) with no economic history that may be collected
/// outright by `sweep::collect_prunable_contracts` (HIGH-22 + P2-MOD-14).
///
/// Contracts carrying a provider-authorized `fact_consent` marker (e.g. survey
/// commissions and passenger bookings) are excluded from full sweep wipe-to-zero
/// so their game-layer records can inspect the terminal `Cancelled`/`Expired`
/// state across sweeps and restarts to reopen/replace slots; they remain
/// strictly bounded under their own per-issuer (8) and global (64) retention
/// caps via [`prune_excess_cancelled_drafts`] and
/// [`excess_scoped_fact_tombstones`].
pub(crate) fn is_prunable_cancelled_draft(
    c: &EconomicContract,
    snap: &crate::snapshot::EconomySnapshot,
) -> bool {
    c.consent.fact_consent.is_none() && is_prunable_zero_history_terminal(c, snap)
}

/// Oldest zero-history terminal `fact_consent` contracts past the per-issuer
/// and global retention caps, for sweep enforcement.
pub(crate) fn excess_scoped_fact_tombstones(
    snap: &crate::snapshot::EconomySnapshot,
) -> Vec<ContractId> {
    let mut global: Vec<ContractId> = Vec::new();
    let mut by_issuer: std::collections::BTreeMap<_, Vec<ContractId>> =
        std::collections::BTreeMap::new();
    for c in snap.contracts() {
        if c.consent.fact_consent.is_none() || !is_prunable_zero_history_terminal(c, snap) {
            continue;
        }
        global.push(c.id);
        by_issuer
            .entry(principal_key(&c.issuer))
            .or_default()
            .push(c.id);
    }
    let mut evict: std::collections::BTreeSet<ContractId> = std::collections::BTreeSet::new();
    for ids in by_issuer.into_values() {
        let excess = ids
            .len()
            .saturating_sub(MAX_RETAINED_CANCELLED_DRAFTS_PER_ISSUER);
        for id in ids.into_iter().take(excess) {
            evict.insert(id);
        }
    }
    let remaining_global = global.len().saturating_sub(evict.len());
    let mut needed = remaining_global.saturating_sub(MAX_RETAINED_CANCELLED_DRAFTS);
    for id in global {
        if needed == 0 {
            break;
        }
        if evict.insert(id) {
            needed = needed.saturating_sub(1);
        }
    }
    evict.into_iter().collect()
}

/// Evict oldest zero-history terminal tombstones past the per-issuer and
/// global retention caps (HIGH-22 + P2-MOD-14), always keeping `keep` (the
/// contract just transitioned in this call) immediately visible.
///
/// Ordinary drafts (`fact_consent.is_none()`) and provider-authorized scoped
/// contracts (`fact_consent.is_some()`) enforce their caps in separate pools so
/// ordinary draft spam can never evict a retained survey/passenger tombstone.
fn prune_excess_cancelled_drafts(ctx: &mut Ctx<'_>, keep: ContractId) {
    let victims: Vec<ContractId> = {
        let Some(store) = ctx.w.module_state::<EconomyStore>() else {
            return;
        };
        let snap = store.snapshot();
        let Some(just_cancelled) = snap.contract(keep) else {
            return;
        };
        if !is_prunable_zero_history_terminal(just_cancelled, snap) {
            return;
        }
        let scoped = just_cancelled.consent.fact_consent.is_some();
        let issuer = &just_cancelled.issuer;
        // `snap.contracts()` yields in ascending `ContractId` order (oldest first).
        let mut global: Vec<ContractId> = Vec::new();
        let mut by_issuer: Vec<ContractId> = Vec::new();
        for c in snap.contracts() {
            if c.consent.fact_consent.is_some() != scoped
                || !is_prunable_zero_history_terminal(c, snap)
            {
                continue;
            }
            global.push(c.id);
            if c.issuer == *issuer {
                by_issuer.push(c.id);
            }
        }
        let mut evict: std::collections::BTreeSet<ContractId> = std::collections::BTreeSet::new();
        if by_issuer.len() > MAX_RETAINED_CANCELLED_DRAFTS_PER_ISSUER {
            let excess = by_issuer
                .len()
                .saturating_sub(MAX_RETAINED_CANCELLED_DRAFTS_PER_ISSUER);
            for id in by_issuer.into_iter().filter(|&id| id != keep).take(excess) {
                evict.insert(id);
            }
        }
        let remaining_global = global.len().saturating_sub(evict.len());
        let mut needed = remaining_global.saturating_sub(MAX_RETAINED_CANCELLED_DRAFTS);
        for id in global {
            if needed == 0 {
                break;
            }
            if id != keep && evict.insert(id) {
                needed = needed.saturating_sub(1);
            }
        }
        evict.into_iter().collect()
    };
    if victims.is_empty() {
        return;
    }
    if let Some(store) = ctx.w.module_state_mut::<EconomyStore>() {
        for &id in &victims {
            store.snapshot.remove_contract(id);
        }
    }
    for id in victims {
        api::delete_key(ctx.out, api::contract_key(id));
    }
}

/// **What `@contract/cancel` checks.**
pub(crate) fn check_cancel(ctx: &impl Asks, c: &EconomicContract) -> Result<(), String> {
    let staff = is_admin(ctx.world(), ctx.asker());
    if !is_issuer(ctx, c) {
        return Err(NO_SUCH.to_owned());
    }
    match c.state {
        ContractState::Draft | ContractState::Offered => {}
        // A live agreement is not one party's to tear up: the routes are a dispute
        // plus unanimous agreement, the deadline, or staff.
        ContractState::Active | ContractState::ReadyToSettle | ContractState::Disputed if staff => {
        }
        ContractState::Active | ContractState::ReadyToSettle => {
            return Err(format!(
                "Contract #{} is in force. Dispute it (@contract/dispute #{}) and agree a refund, \
                 or wait for its deadline.",
                c.id, c.id
            ));
        }
        ContractState::Disputed => {
            return Err(format!(
                "Contract #{} is disputed; @contract/agree #{}=refund ends it by agreement.",
                c.id, c.id
            ));
        }
        _ => {
            return Err(format!("Contract #{} is already finished.", c.id));
        }
    }
    Ok(())
}

fn contract_cancel(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let c = contract_of(ctx, ctx.args.lhs())?;
    check_cancel(ctx, &c).map_err(CmdError::msg)?;
    let id = c.id;
    unwind(ctx, id, ContractState::Cancelled);
    // M2+M3: the state moves only once the refund posts, so the confirmation says
    // what actually happened rather than what was asked for.
    if live_contract(ctx, id).is_some_and(|c| c.state.is_terminal()) {
        prune_excess_cancelled_drafts(ctx, id);
        info(ctx, format!("Contract #{id} is canceled."));
    } else {
        info(
            ctx,
            format!(
                "Contract #{id} is ending, but its refund was refused: it stays in force with its \
                 escrow reserved while the sweep retries, and staff have been paged."
            ),
        );
    }
    ctx.gate_on_durable_ack();
    Ok(())
}

/// `@contract/amend <id>` — the sanctioned way to change an `Offered` contract's
/// terms after somebody has accepted them (08e answer 5).
///
/// An acceptance binds to the whole consent surface's hash, which is the money-safety
/// spine: changing anything voids an acceptance. **Consent by authorship** (E6a step
/// 1, DL-01 Option A′) is the one exception: the amendment's *author* — the party the
/// actor speaks for, or the issuer — wrote the terms, so their own acceptance survives
/// and their escrow stays reserved. Every other acceptance is voided and refunded
/// exactly as E4b2 did for all of them, the roster re-opens, and the contract returns
/// to `Draft`; the affected parties re-accept the amended terms once it is re-offered.
fn contract_amend(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let c = contract_of(ctx, ctx.args.lhs())?;
    if !is_issuer(ctx, &c) {
        return Err(CmdError::msg(NO_SUCH));
    }
    let author = amend_author(ctx, &c);
    let id = c.id;
    match amend_core(ctx, c.clone(), &author) {
        Ok(outcome) => {
            info(
                ctx,
                format!(
                    "Contract #{id} is back to draft; {} acceptance(s) were voided{}, {} (the \
                     author's) stand and their escrow stays reserved.",
                    outcome.voided,
                    if outcome.refunded {
                        " and refunded"
                    } else {
                        ""
                    },
                    outcome.kept
                ),
            );
            Ok(())
        }
        Err(e) => Err(amend_refusal(ctx, &c, &e)),
    }
}

/// Which party an amendment is **authored by** (A′): the party the actor speaks for
/// through the ordinary [`acting_party`] routes, or the issuer.
///
/// Staff are the one exception to the routes: a staffer who is not a party amends
/// *on the issuer's behalf* (their standing here is `is_issuer`'s staff clause), so
/// the issuer's own acceptance is the one that survives — never a party the staffer
/// happens to act for by fiat.
fn amend_author(ctx: &Ctx<'_>, c: &EconomicContract) -> PrincipalId {
    let me = PrincipalId::Object(ctx.actor);
    if c.consent.parties.contains(&me) {
        return me;
    }
    if is_admin(ctx.w, ctx.actor) {
        return c.issuer.clone();
    }
    // E6a step 1 verify fold (M7): **the issuer first.** `acting_party`'s third route
    // returns the first *sorted* org party the actor acts for, which on an unscoped
    // contract is a coin toss — an officer of both the issuer O and a counterparty Q
    // amending as Q would have voided O's own acceptance and refunded O's escrow while
    // keeping Q's. Only the issuer may reach this seam at all (`is_issuer`), so when
    // the actor acts for the issuer, the issuer is who they are amending as.
    if (api::WorldAuth { w: ctx.w }).acts_for(&me, &c.issuer) {
        return c.issuer.clone();
    }
    acting_party(ctx, c, "contract.draft").unwrap_or_else(|| c.issuer.clone())
}

/// What [`amend_contract`] did (E6a step 1 verify fold, R1).
///
/// The re-offer is the one step that runs after the A′ refund has posted, and it must
/// therefore never be an `Err`: a `Result::Err` from a ruleset handler discards the
/// deferred writes of a transaction that has already happened. A refused re-offer is
/// a **state**, not a failure — the amendment stands as an amendable `Draft`, the
/// author's escrow is still reserved, and the caller retries or cancels.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum AmendReoffer {
    /// The amendment stands. The surface is `Offered` again when `reoffer` was set,
    /// and an amendable `Draft` when it was not.
    Amended(AmendOutcome),
    /// The amendment stands as a `Draft` and the re-offer was refused — nothing was
    /// lost. `@contract/offer` retries it; `@contract/cancel` releases what is left.
    NotReoffered(AmendOutcome, ContractError),
}

impl AmendReoffer {
    /// What the amendment itself did, either way.
    #[must_use]
    pub fn outcome(&self) -> AmendOutcome {
        match self {
            AmendReoffer::Amended(o) | AmendReoffer::NotReoffered(o, _) => *o,
        }
    }

    /// Why the re-offer did not happen, if it did not.
    #[must_use]
    pub fn refusal(&self) -> Option<&ContractError> {
        match self {
            AmendReoffer::Amended(_) => None,
            AmendReoffer::NotReoffered(_, e) => Some(e),
        }
    }
}

/// What one amendment did (E6a step 1).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct AmendOutcome {
    /// Acceptances that survived: the author's.
    pub kept: usize,
    /// Acceptances that were voided: every other party's.
    pub voided: usize,
    /// Whether a refund actually posted — which is the one condition under which the
    /// key generation moved (M16).
    pub refunded: bool,
}

/// **The `Draft` an amendment produces, and the acceptances it voids** — pure, from
/// the snapshot alone (E6a step 1 verify fold, R1).
///
/// It is a separate function precisely so the programmatic seam can build the whole
/// outcome, run every structural and world check against it, and only *then* post the
/// refund: a check that runs after a post is a check that can throw a landed
/// transaction away.
///
/// `refund` is the plan the caller will post (`None` when nothing is voided). The
/// surviving escrow is **every hold the plan does not release** — not just the ones
/// the author's considerations claim (M4). A `Held` hold with this contract's own
/// `Escrow` purpose that matches no consideration is neither released nor kept by
/// the claim rule, and dropping it from `escrow` orphaned real money: nothing would
/// ever release it again but boot's orphan pass. Terminal holds and holds belonging
/// to some other purpose are still dropped — the list is untrusted, and
/// `qualifying_*` filters it anyway.
fn amended_draft(
    c: &EconomicContract,
    snapshot: &crate::snapshot::EconomySnapshot,
    author: &PrincipalId,
    refund: Option<&EconomyPlan>,
    now: i64,
) -> (EconomicContract, Vec<Acceptance>) {
    let key = principal_key(author);
    let (kept, voided): (Vec<Acceptance>, Vec<Acceptance>) = c
        .acceptances
        .iter()
        .cloned()
        .partition(|a| principal_key(&a.party) == key);
    let released: std::collections::BTreeSet<HoldId> = refund
        .map(|p| {
            p.hold_ops
                .iter()
                .filter_map(|op| match op {
                    HoldOp::Release { hold } => Some(*hold),
                    _ => None,
                })
                .collect()
        })
        .unwrap_or_default();
    let mut seen: std::collections::BTreeSet<HoldId> = std::collections::BTreeSet::new();
    let kept_escrow: Vec<HoldId> = c
        .escrow
        .iter()
        .copied()
        // The list is untrusted, so a duplicate id is possible; two `Release` ops on
        // one hold would refuse the whole later unwind ("≤ 1 per hold").
        .filter(|id| seen.insert(*id))
        .filter(|id| !released.contains(id))
        .filter(|id| {
            snapshot.hold(*id).is_some_and(|h| {
                h.status.is_held() && h.purpose == (HoldPurpose::Escrow { contract: c.id })
            })
        })
        .collect();
    let mut back = c.clone();
    back.state = ContractState::Draft;
    back.pending = None;
    back.acceptances = kept;
    back.agreements.clear();
    back.escrow = kept_escrow;
    back.deposits.clear();
    // An attestation belongs to the surface it attested; a re-opened surface starts
    // with none (only an author-only live contract can carry any here).
    back.satisfied = vec![None; back.consent.conditions.len()];
    // E6b independent verify fold (R4): and so does a **canon** attestation, which
    // clearing `satisfied` alone did not achieve. A seal's source names the run and
    // the row, not the generation, so the next re-scan — from the re-activation,
    // from `@econ/unfreeze`, or from the first sweep after a boot — found the old
    // record again and put the old attestation straight back. The stamp is what makes
    // "evidence for the surface you agreed to" checkable: `record_and_settle` ignores
    // a record older than it.
    back.generation_started_at = now;
    back.roster_locked = false;
    back.settle_attempts = 0;
    back.revision = back.revision.saturating_add(1);
    back.real_deadline_extension_secs = 0;
    back.paused_real_remaining_secs = None;
    // The pure preflight and the actual refund must name the same generation.
    // Preserve the existing already-posted recovery rule as well as a new refund.
    let refunding = refund.is_some_and(|p| !p.hold_ops.is_empty());
    let refund_landed = !voided.is_empty()
        && c.escrow.iter().any(|h| {
            snapshot.hold(*h).is_some_and(|hold| {
                hold.purpose == (HoldPurpose::Escrow { contract: c.id })
                    && !hold.status.is_held()
                    && c.consent.terms.consideration.iter().any(|con| {
                        con.account == hold.account
                            && con.amount == hold.amount
                            && principal_key(&con.from) != key
                    })
            })
        });
    if refunding || refund_landed {
        back.amendments = c.amendments.saturating_add(1);
    }
    // A `Draft` is re-hashed on every write; the survivors keep the hash they bound
    // and are re-stamped when the surface is re-offered.
    back.consent_hash = consent_hash(&back.issuer, &back.consent);
    (back, voided)
}

/// The amendment itself — the shared core of `@contract/amend` and the
/// programmatic `amend_contract` seam (E6a step 1, A′).
///
/// The order is the plan-first rule applied to a **non-terminal** transition: the
/// partial refund ([`crate::contract::refund_plan_except`]) posts under the contract's own key at its
/// generation, and the amended `Draft` record **rides that post's own batch** as a
/// companion (`post_with_companions`, B2's mechanism), so the released escrow and the
/// record that no longer lists it are one durable write. A key that resolves
/// `AlreadyPosted` means the refund landed and the doc write was lost: the state
/// write is all that is left, and it is done here. A refused refund refuses the
/// amendment with **nothing changed** — the contract stays `Offered` with its escrow
/// intact; `@contract/cancel` remains the retrying route out.
///
/// The generation moves only when a refund posted (M16): an amendment that released
/// nothing left `contract/{id}/refund/{n}` unused, so a later refund may still post
/// under it, and a run board that re-splits a listing thirty times never exhausts
/// [`MAX_AMENDMENTS`].
pub(crate) fn amend_core(
    ctx: &mut Ctx<'_>,
    c: EconomicContract,
    author: &PrincipalId,
) -> Result<AmendOutcome, ContractError> {
    api::require_legacy_contract(ctx, &c).map_err(ContractError::Refused)?;
    let key = principal_key(author);
    // An `Offered` contract, or — the other face of A′ — one **in force with nobody
    // but its author bound**. A one-party contract activates at its author's own
    // accept (the last acceptance activates, D-E4-10), which is exactly what a run
    // board's `Listed` entry is: the payer's escrow stands and no counterparty has
    // consented to anything. Amending it unwinds nothing, and there is nothing that
    // activation placed to take back (no deliverables: no pledge, no lease). A live
    // contract anybody else accepted, or one carrying deliverables, is an agreement
    // in force and is not amendable — the routes are a dispute and unanimity, or
    // the deadline.
    let author_only_live = matches!(
        c.state,
        ContractState::Active | ContractState::ReadyToSettle
    ) && c.consent.terms.deliverables.is_empty()
        && c.acceptances.iter().all(|a| principal_key(&a.party) == key);
    if c.state != ContractState::Offered && !author_only_live {
        return Err(ContractError::State(c.id));
    }
    if c.amendments >= MAX_AMENDMENTS {
        return Err(ContractError::TooLarge(
            "the contract has been amended the most times allowed",
        ));
    }
    // **An amendment may not run over a refund that has not landed** (E4b2 verify
    // fold, M2+M3): a transition in flight owns the escrow until it lands.
    if c.pending.is_some() {
        return Err(ContractError::Infeasible(
            "the contract's refund has not landed yet; it is being retried",
        ));
    }
    // A surface that no longer matches its hash is tampered with, and an amendment
    // that re-hashed it would launder the tamper into a fresh draft under the author's
    // surviving acceptance. Nothing here moves it; staff resolve it.
    if !c.consent_intact() {
        return Err(ContractError::ConsentMismatch);
    }
    let now = ctx.w.now();
    let (plan, mut back, voided) = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(ContractError::Infeasible("no economy"))?;
        if store.is_frozen() {
            return Err(ContractError::Infeasible("the economy is frozen"));
        }
        let snap = store.snapshot();
        let plan = if c.acceptances.iter().any(|a| principal_key(&a.party) != key) {
            Some(crate::contract::refund_plan_except(&c, snap, author)?)
        } else {
            None
        };
        let (back, voided) = amended_draft(&c, snap, author, plan.as_ref(), now);
        (plan, back, voided)
    };
    let refunding = plan.as_ref().is_some_and(|p| !p.hold_ops.is_empty());
    let id = c.id;
    scoped::stamp_attachment(ctx, &mut back)?;
    let back_write =
        api::prepare_contract_write(ctx, back.clone()).map_err(ContractError::Refused)?;
    match plan.filter(|_| refunding) {
        Some(plan) => {
            let owned = c.clone();
            let posted = {
                let auth = {
                    let store = ctx
                        .w
                        .module_state::<EconomyStore>()
                        .ok_or(ContractError::Infeasible("no economy"))?;
                    ContractAuth::unwinding(&owned, store.snapshot())
                };
                api::post_with_companions(ctx, &plan, PostAuth::Injected(&auth), vec![back.clone()])
            };
            match posted {
                Ok(PostOutcome::Posted(_)) => {
                    // The companion bypassed `put_contract`'s transition event; the
                    // transition is real, so say so (suppressing unaccepted external
                    // orgs on non-staff self-amend per P2-MOD-12).
                    let suppressed = suppressed_external_orgs_for_transition(ctx, Some(&c), &back);
                    api::emit_contract_changed_with_suppression(
                        ctx,
                        &crate::record::EconomicEvent::ContractChanged {
                            id,
                            state: back.state.kind(),
                            transaction: None,
                        },
                        &suppressed,
                    );
                }
                // The refund landed on an earlier attempt and only the state write
                // was lost: finish it.
                Ok(PostOutcome::AlreadyPosted(_)) => api::install_contract_write(ctx, back_write),
                Ok(PostOutcome::NeedsApproval(_)) => {
                    return Err(ContractError::Refused(EconomyError::ApprovalRequired));
                }
                Err(e) => return Err(ContractError::Refused(e)),
            }
        }
        None => api::install_contract_write(ctx, back_write),
    }
    for p in &back.consent.parties {
        let stands = back
            .acceptances
            .iter()
            .any(|a| principal_key(&a.party) == principal_key(p));
        let msg = if stands {
            format!(
                "Contract #{id} has been amended by its author: your acceptance stands and your \
                 escrow stays reserved; it will be re-offered."
            )
        } else {
            format!(
                "Contract #{id} has been amended: any acceptance of yours is void and your escrow \
                 released."
            )
        };
        notify(ctx, p, &msg);
    }
    ctx.gate_on_durable_ack();
    Ok(AmendOutcome {
        kept: back.acceptances.len(),
        voided: voided.len(),
        refunded: refunding,
    })
}

/// Render an amendment refusal for the command path with the texts E4b2 pinned.
fn amend_refusal(ctx: &mut Ctx<'_>, c: &EconomicContract, e: &ContractError) -> CmdError {
    match e {
        ContractError::State(_) => CmdError::msg(format!(
            "Only an offered contract — or one in force that nobody but its author has accepted \
             and that carries no deliverables — can be amended; #{} is not.",
            c.id
        )),
        ContractError::TooLarge(_) => CmdError::msg(format!(
            "Contract #{} has been amended {MAX_AMENDMENTS} times; draft a new one.",
            c.id
        )),
        ContractError::Infeasible(_) if c.pending.is_some() => CmdError::msg(format!(
            "Contract #{}'s refund has not landed yet. It is being retried; try again shortly, or \
             @contract/resolve #{}=refund.",
            c.id, c.id
        )),
        ContractError::ConsentMismatch => CmdError::msg(format!(
            "Contract #{}'s consent surface has changed since it was offered, so it cannot be \
             amended as it stands: nothing was changed. @contract/cancel #{} refunds it under the \
             retrying path, and staff can @contract/resolve it.",
            c.id, c.id
        )),
        ContractError::Refused(inner) => {
            let first = c
                .consent
                .terms
                .consideration
                .first()
                .map_or(AccountId(0), |x| x.account);
            let hidden = refuse(
                ctx,
                NamedResource::Contract(c.id),
                &[NamedResource::Account(first)],
                inner,
            );
            CmdError::msg(format!(
                "Contract #{}'s escrow could not be released ({}), so it cannot be amended: nothing \
                 was changed. @contract/cancel #{} refunds it under the retrying path.",
                c.id, hidden, c.id
            ))
        }
        other => contract_refusal(ctx, c, other),
    }
}

// ---- terminal transitions: the plan first, then the state (M2+M3) ---------
//
// **The rule this whole section turns on.** A terminal transition is:
//
//   1. write `pending: Some(PendingTerminal { kind, .. })` on the live record;
//   2. post the transition's plan under the contract's deterministic key **at its own
//      generation** (`contract/{id}/refund/{n}`, `contract/{id}/forfeit/{n}`);
//   3. only then write the terminal state and clear `pending`.
//
// E4b2 shipped it the other way round — state first, money after — because that is
// what lifts the `DepositInto` custody lock. But a refused post then left a
// **terminal** contract holding live escrow: `unwind` logged, `forfeit` disputed a
// contract it had already expired (and `dispute_with` returned immediately on a
// terminal state, so even the page never happened), and nothing in the world retried
// either. The escrow was unreachable by any command, because every path that could
// release it refuses a terminal contract.
//
// Inverting the order needs one new thing — a way to withdraw a deposit while the
// contract is still live and the lock is still on — which is
// `AuthEval::authorize_custody_unlock`, answered `true` only by
// `ContractAuth::unwinding` for a deposit that contract recorded.
//
// It buys three properties, and each one is a bug the fold closes: the sweep can
// **retry** a half-done transition (step 3), boot can **finish** one by looking the
// same key up in the idempotency index (`boot.rs`), and a refusal is **paged** rather
// than logged, with `@contract/resolve` already written out.

/// Take a contract out of force and give everything back (§5).
///
/// Sets `pending` and attempts the unwind at once; a refusal leaves the contract live,
/// paged, and retried by the sweep.
pub(crate) fn unwind(ctx: &mut Ctx<'_>, id: ContractId, state: ContractState) {
    let kind = match state {
        ContractState::Cancelled => PendingKind::Cancel,
        _ => PendingKind::Expire,
    };
    if begin_pending(ctx, id, kind) {
        finish_terminal(ctx, id);
    }
}

/// Record that a terminal transition has begun. `false` when there is nothing to
/// begin (no contract, or it is already terminal).
fn begin_pending(ctx: &mut Ctx<'_>, id: ContractId, kind: PendingKind) -> bool {
    let Some(mut c) = live_contract(ctx, id) else {
        return false;
    };
    if c.state.is_terminal() {
        return false;
    }
    if c.pending.is_none() {
        // A transition already in flight WINS: two of them would post under two keys
        // and could each hand back a share of the same escrow.
        c.pending = Some(PendingTerminal {
            kind,
            attempts: 0,
            since: ctx.w.now(),
        });
        if let Err(error) = save(ctx, c) {
            report_contract_write_refusal(ctx, &error);
            return false;
        }
    }
    true
}

/// Attempt the pending terminal transition once (the command path's own attempt, the
/// sweep's retry, and the route boot takes when no key resolved).
///
/// Returns `true` when the contract is terminal afterwards.
pub(crate) fn finish_terminal(ctx: &mut Ctx<'_>, id: ContractId) -> bool {
    let Some(c) = live_contract(ctx, id) else {
        return false;
    };
    // A contract that is **already terminal** and still carries `pending` is boot's
    // orphan-escrow recovery (B2): the record ended while money it did not list was
    // still reserved, so boot adopted the hold, advanced the key generation, and
    // asked for the contract's own unwind. Everything below works unchanged —
    // `refund_plan` accepts a `Cancelled`/`Expired` contract by construction, and
    // `land_terminal` leaves a terminal state where it is.
    let Some(pending) = c.pending.clone() else {
        return false;
    };

    // M6: the returns are derived **now**, from the journal's last-custody map, not
    // from what `record_deposits` cached at activation. A `DepositInto` delivered
    // after activation was invisible to the cache, so its object was custody-locked
    // for the contract's whole life and then — because the refund never named it —
    // left in the vault with the lock gone and no record of whose it was.
    let mut working = c.clone();
    working.deposits = record_deposits(ctx, &c);
    // E6b (DL-03): a deposit with nowhere to go is **paged**, never silently
    // stranded in the counterparty's vault. The page names the principal and the
    // command that fixes it, and the unwind still proceeds for everything else.
    for (owner, object) in stranded_deposits(ctx, &working) {
        page_stranded_deposit(ctx, id, &owner, object);
    }
    working.deposits.retain(|d| returnable(ctx, d));

    let built = {
        let Some(store) = ctx.w.module_state::<EconomyStore>() else {
            return false;
        };
        match pending.kind {
            PendingKind::Forfeit => forfeit_plan(&working, store.snapshot()),
            PendingKind::Cancel | PendingKind::Expire => refund_plan(&working, store.snapshot()),
        }
    };
    let plan = match built {
        Ok(p) => p,
        Err(e) => {
            tracing::error!(contract = id.0, error = %e, "economy: a contract's unwind plan could not be built");
            note_terminal_failure(ctx, id, &e.to_string());
            return false;
        }
    };
    let mut terminal = c.clone();
    if !terminal.state.is_terminal() {
        terminal.state = pending.kind.target();
    }
    terminal.pending = None;
    let terminal_write = match prepare_save(ctx, terminal.clone()) {
        Ok(write) => write,
        Err(error) => {
            report_contract_write_refusal(ctx, &error);
            return false;
        }
    };
    // Nothing to post: no escrow to release, no pledge to lift, no deposit to hand
    // back. The transition is complete the moment the state is written.
    if plan.requested_lines.is_empty()
        && plan.hold_ops.is_empty()
        && plan.asset_ops.is_empty()
        && plan.custody_ops.is_empty()
    {
        return land_terminal(ctx, terminal, pending.kind, terminal_write);
    }
    let posted = {
        let auth = {
            let Some(store) = ctx.w.module_state::<EconomyStore>() else {
                return false;
            };
            match pending.kind {
                PendingKind::Forfeit => match working.consent.terms.on_expiry {
                    Expiry::Forfeit { to } => {
                        ContractAuth::forfeiting(&working, store.snapshot(), to)
                    }
                    _ => return false,
                },
                PendingKind::Cancel | PendingKind::Expire => {
                    ContractAuth::unwinding(&working, store.snapshot())
                }
            }
        };
        api::post_with(ctx, &plan, PostAuth::Injected(&auth))
    };
    match posted {
        Ok(PostOutcome::Posted(_) | PostOutcome::AlreadyPosted(_)) => {
            land_terminal(ctx, terminal, pending.kind, terminal_write)
        }
        Ok(PostOutcome::NeedsApproval(request)) => {
            note_terminal_failure(
                ctx,
                id,
                &format!("it asked for approval (request #{request}), which nothing can collect"),
            );
            false
        }
        // Doc 13 W2 (W-D1): the key is being read from the store; the next fire
        // retries, and nothing is counted or paged.
        Err(EconomyError::RetryShortly) => {
            tracing::info!(
                contract = id.0,
                "economy: a contract's terminal transition waits on its key document"
            );
            false
        }
        Err(e) => {
            note_terminal_failure(ctx, id, &e.to_string());
            false
        }
    }
}

/// Doc 13 W2 (W-D7): the transitions boot could not finish because their keys
/// were outside the RAM window — resolved through the store, one keyed read
/// per key, and finished exactly as boot would have; a contract none of whose
/// keys resolves once the store has answered is disputed and paged, as boot
/// would have quarantined it.
pub(crate) fn heal_lost_transitions(ctx: &mut Ctx<'_>) {
    let wanted = match ctx.w.module_state::<EconomyStore>() {
        Some(store) if !store.heal_wanted.is_empty() => store.heal_wanted(),
        _ => return,
    };
    for id in wanted {
        let Some(c) = live_contract(ctx, id) else {
            forget_heal(ctx, id);
            continue;
        };
        let mut finished: Option<ContractState> = None;
        let mut unknown: Vec<crate::record::IdempotencyKey> = Vec::new();
        {
            let Some(store) = ctx.w.module_state::<EconomyStore>() else {
                return;
            };
            let gate = store.key_gate();
            for verb in ["settle", "refund", "forfeit"] {
                let key = crate::contract::contract_op_key(c.id, verb, c.amendments);
                match crate::engine::KeyGate::verdict(&gate, store.snapshot(), &key) {
                    crate::engine::KeyVerdict::Known(record) => {
                        if store.id_allocated(record.transaction)
                            && !store.snapshot().is_reversed(record.transaction)
                        {
                            finished = Some(match verb {
                                "settle" => ContractState::Settled {
                                    transaction: record.transaction,
                                },
                                "forfeit" => ContractState::Expired,
                                _ => ContractState::Cancelled,
                            });
                            break;
                        }
                    }
                    crate::engine::KeyVerdict::Fresh => {}
                    crate::engine::KeyVerdict::Unknown => unknown.push(key),
                }
            }
        }
        if let Some(state) = finished {
            tracing::info!(
                contract = id.0,
                state = ?state.kind(),
                "economy: a contract's terminal transition had posted before the RAM window; \
                 finished from its key document"
            );
            let mut c = c;
            let stop_obligations = !matches!(state, ContractState::Settled { .. })
                || !crate::contract::is_lease_shaped(&c);
            c.state = state;
            c.pending = None;
            c.revision = c.revision.saturating_add(1);
            if let Err(error) = api::put_contract(ctx, c) {
                report_contract_write_refusal(ctx, &error);
                return;
            }
            if stop_obligations {
                cancel_lease_obligations(ctx, id);
            }
            forget_heal(ctx, id);
        } else if unknown.is_empty() {
            forget_heal(ctx, id);
            dispute_with(
                ctx,
                id,
                format!(
                    "contract #{id}'s escrow is not held in the journal, and none of its terminal \
                     keys resolves to a transaction"
                ),
            );
        } else {
            for key in unknown {
                crate::keys::request_key_read(ctx, &key);
            }
        }
    }
}

fn forget_heal(ctx: &mut Ctx<'_>, id: ContractId) {
    if let Some(store) = ctx.w.module_state_mut::<EconomyStore>() {
        store.heal_wanted.remove(&id);
    }
}

/// The transition's plan is durable: write the terminal state, clear `pending`, stop
/// the lease's rent, and tell the parties.
fn land_terminal(
    ctx: &mut Ctx<'_>,
    c: EconomicContract,
    kind: PendingKind,
    prepared: api::LegacyContractWrite,
) -> bool {
    let id = c.id;
    api::install_contract_write(ctx, prepared);
    cancel_lease_obligations(ctx, id);
    // P2-MOD-14: enforce per-issuer and global retention caps across ALL
    // zero-history terminal transitions (`Cancelled` and `Expired`), while
    // keeping `id` itself immediately inspectable.
    prune_excess_cancelled_drafts(ctx, id);
    let msg = match kind {
        PendingKind::Forfeit => format!("Contract #{id} lapsed; its escrow was forfeit."),
        PendingKind::Cancel | PendingKind::Expire => {
            format!("Contract #{id} ended; its escrow was released.")
        }
    };
    notify_parties(ctx, &c, &msg);
    true
}

/// One refused attempt at a terminal transition: the contract stays **live** with its
/// escrow intact, the attempt is counted, and a human is paged with the two commands
/// that end it. At [`MAX_SETTLE_ATTEMPTS`] it is `Disputed` — still not terminal, so
/// the money is still reachable.
fn note_terminal_failure(ctx: &mut Ctx<'_>, id: ContractId, detail: &str) {
    let Some(mut c) = live_contract(ctx, id) else {
        return;
    };
    let Some(mut pending) = c.pending.clone() else {
        return;
    };
    tracing::error!(
        contract = id.0,
        detail,
        "economy: a contract's terminal transition was refused; it stays live and its escrow is intact"
    );
    pending.attempts = pending.attempts.saturating_add(1);
    let spent = pending.attempts >= MAX_SETTLE_ATTEMPTS;
    c.pending = if spent { None } else { Some(pending) };
    if let Err(error) = save(ctx, c) {
        report_contract_write_refusal(ctx, &error);
        return;
    }
    if spent {
        dispute_with(
            ctx,
            id,
            format!(
                "contract #{id} could not be unwound after {MAX_SETTLE_ATTEMPTS} attempts \
                 ({detail}); it is still live and its escrow is still reserved"
            ),
        );
        return;
    }
    let now = ctx.w.now();
    crate::sweep::page(
        ctx,
        EscalationKind::SettlementRefused,
        EscalationSubject::Contract(id),
        None,
        format!(
            "contract #{id} is ending but its plan was refused ({detail}); it is still live, its \
             escrow is still reserved, and the sweep is retrying"
        ),
        vec![
            format!("@contract/show #{id}"),
            format!("@contract/resolve #{id}=refund"),
            format!("@contract/resolve #{id}=settle"),
        ],
        now,
    );
}

/// Whether a recorded deposit can actually be handed back right now: the object is
/// still in the vault, and the depositor is a live object the withdrawal may name as
/// a destination.
fn returnable(ctx: &Ctx<'_>, d: &DepositRecord) -> bool {
    let Some(store) = ctx.w.module_state::<EconomyStore>() else {
        return false;
    };
    let snapshot = store.snapshot();
    let Some(vault) = snapshot.vault(d.vault) else {
        return false;
    };
    if vault.status != crate::record::VaultStatus::Active {
        return false;
    }
    let custody = WorldCustody {
        w: ctx.w,
        providers: store.providers(),
    };
    use crate::engine::CustodyEval;
    if !custody.holds(vault, d.object) {
        return false;
    }
    match &d.deposited_by {
        PrincipalId::Object(to) => custody.destination_ok(&d.deposited_by, *to),
        // E6b (DL-03): an organization or system depositor goes home to the backing
        // of a vault they own. `deposit_returns` is the one router — this asks it
        // the same question the plan and the authority ask.
        owner @ (PrincipalId::Organization(_) | PrincipalId::System(_)) => {
            crate::contract::owner_home(snapshot, owner)
                .and_then(|(id, _)| snapshot.vault(id))
                .is_some_and(|v| custody.backing_valid(v))
        }
    }
}

/// Page the ladder about a deposit with nowhere to go (E6b, DL-03).
///
/// The subject is the **contract**, so the ladder's per-subject dedupe means one
/// page per stuck unwind rather than one per retry, and the recommended command is
/// the one that fixes it: give the depositor a vault. Nothing is silently dropped.
fn page_stranded_deposit(ctx: &mut Ctx<'_>, id: ContractId, owner: &PrincipalId, object: ObjId) {
    let now = ctx.w.now();
    let who = match owner {
        PrincipalId::Object(o) => format!("#{}", o.0),
        PrincipalId::Organization(o) => format!("org:{o}"),
        PrincipalId::System(s) => format!("sys:{s}"),
    };
    crate::sweep::page(
        ctx,
        EscalationKind::SettlementRefused,
        EscalationSubject::Contract(id),
        None,
        format!(
            "contract #{id} is unwinding but {who}'s deposit of object #{} cannot be returned: \
             they own no active vault to take it back into, or it is no longer where the contract \
             recorded it",
            object.0
        ),
        vec![
            format!("@contract/show #{id}"),
            format!("@vault/create <name>=container:<obj> owner={who}"),
        ],
        now,
    );
}

/// Which recorded deposits of `c` have **nowhere to go** (E6b, DL-03): a depositor
/// with no world object and no `Active` vault of their own. Never silently dropped —
/// [`finish_terminal`] pages with the command to fix it, because a stranded deposit
/// is exactly the shape 08a's staff-scarce rule forbids parking on silence.
fn stranded_deposits(ctx: &Ctx<'_>, c: &EconomicContract) -> Vec<(PrincipalId, ObjId)> {
    let Some(store) = ctx.w.module_state::<EconomyStore>() else {
        return Vec::new();
    };
    // E6b independent verify fold (M6): **the complement of `returnable`, exactly.**
    // The router answers "where would this go", and `returnable` answers "can it
    // actually go there right now" — a deposit whose object has left the vault, or
    // whose home vault's backing was destroyed, has a `to` and is still not
    // returnable, so it fell in the gap between the two: dropped by the plan and
    // reported by nothing. One predicate, and the page names it.
    let routes = crate::contract::deposit_returns(c, store.snapshot());
    routes
        .iter()
        .filter(|r| r.to.is_none() || !returnable(ctx, r.deposit))
        .map(|r| (r.deposit.deposited_by.clone(), r.deposit.object))
        .collect()
}

// ---- expiry (the sweep's arm, and the shared logic) ------------------------

/// Apply `on_expiry` to a contract whose deadline has passed (§5).
///
/// An `Offered` contract **always refunds**, whatever `on_expiry` says: it never came
/// into force, and taking the money someone escrowed toward an agreement that never
/// bound anybody is a confiscation rather than a forfeit (§5.1's deviation).
pub(crate) fn expire(ctx: &mut Ctx<'_>, id: ContractId) {
    let Some(c) = live_contract(ctx, id) else {
        return;
    };
    // Only a contract in force **between parties** is bound. An `Offered` one never
    // came into force; a `Draft` holding escrow (E6a step 1, A′: an author's
    // acceptance survives an amendment) has an acceptance but no agreement; and a
    // one-party contract in force — a run board's `Listed` entry — bound nobody but
    // its author, so its deadline gives the author's own money back (M7: an unbound
    // run refunds regardless). All three refund, whatever `on_expiry` says.
    let bound = c.state.is_live() && c.fully_accepted() && c.consent.parties.len() > 1;
    // A forfeit with nothing to forfeit is a refund: `forfeit_plan` refuses an empty
    // escrow, and there is still a pledge to release and a deposit to hand back.
    let has_escrow = ctx
        .w
        .module_state::<EconomyStore>()
        .is_some_and(|s| !qualifying_escrow(&c, s.snapshot()).holds.is_empty());
    match c.consent.terms.on_expiry {
        Expiry::Refund => {
            unwind(ctx, id, ContractState::Expired);
        }
        Expiry::Dispute if bound => {
            dispute_with(
                ctx,
                id,
                format!(
                    "contract #{id} reached its deadline unsettled and its terms say to dispute"
                ),
            );
        }
        Expiry::Dispute => {
            unwind(ctx, id, ContractState::Expired);
        }
        Expiry::Forfeit { .. } if bound && has_escrow => {
            if begin_pending(ctx, id, PendingKind::Forfeit) {
                finish_terminal(ctx, id);
            }
        }
        Expiry::Forfeit { .. } => {
            tracing::warn!(
                contract = id.0,
                bound,
                "economy: a lapsed contract cannot forfeit (it never bound anybody, or there is \
                 nothing escrowed); refunding instead"
            );
            unwind(ctx, id, ContractState::Expired);
        }
    }
}

// ---- notifications --------------------------------------------------------

/// Tell one principal something, if it is a principal that can be told (E4c's
/// observer seam is where an org or system party gets reached).
fn notify(ctx: &mut Ctx<'_>, who: &PrincipalId, msg: &str) {
    if let PrincipalId::Object(obj) = who {
        ctx.out.sys_to_actor(*obj, "economy", msg.to_string());
    }
}

/// Tell every party once. **No message here claims money durably moved** (D-E4-6):
/// the sweep drives the same paths and does not take the whole-step durable gate.
fn notify_parties(ctx: &mut Ctx<'_>, c: &EconomicContract, msg: &str) {
    let parties = c.consent.parties.clone();
    let mut told: Vec<ObjId> = Vec::new();
    for p in &parties {
        if let PrincipalId::Object(o) = p {
            if told.contains(o) {
                continue;
            }
            told.push(*o);
        }
        notify(ctx, p, msg);
    }
}

// ---- @contract/show | list ------------------------------------------------

/// Which disclosure class this viewer is in (E4b2 verify fold, A7).
///
/// `may_view_contract` answers *whether* you may look; this answers **at what**, and
/// the two were the same question before the fold: an audience member — doc 10 T6's
/// "eligible defenders", people told an operation is happening precisely because they
/// are on the other side of it — got the full surface, with every party, every
/// amount, every share and every escrow hold id. That is the plan, not the notice.
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
enum ShowClass {
    /// A party, the issuer, a named attestor, or staff: the whole surface, with
    /// account ids masked by `may_view_account`.
    Full,
    /// A declared audience member: a **notice** — that it exists, its state, its
    /// window, and the kinds of condition. No money, no roles, no ids.
    Notice,
    /// Anyone else who got through the gate **on a route that consented to the
    /// terms**: a `Public` surface, or an org member holding one of the
    /// `contract.*` capabilities on the contract's own compartment. The consent
    /// surface as consented, with account ids masked.
    ///
    /// It is emphatically *not* everyone `may_view_contract` admits (E4c verify
    /// fold, D5): that gate also lets in an auditor holding `economy.account.view`
    /// on the scope, which is standing over the money and not over the agreement.
    /// A `Staff`-visibility org contract was readable in full by every such auditor,
    /// which undid the omission `@econ/history` was built to make.
    Consented,
}

fn show_class(ctx: &Ctx<'_>, c: &EconomicContract) -> ShowClass {
    if is_admin(ctx.w, ctx.actor) || is_issuer(ctx, c) {
        return ShowClass::Full;
    }
    let me = PrincipalId::Object(ctx.actor);
    let auth = api::WorldAuth { w: ctx.w };
    if c.consent.parties.iter().any(|p| auth.acts_for(&me, p)) {
        return ShowClass::Full;
    }
    // A named attestor or the adjudicator is a consented **authority** over this
    // contract's conditions; they have to read what they are being asked to attest.
    let named_attestor = c
        .consent
        .adjudicator
        .iter()
        .chain(c.consent.conditions.iter().filter_map(|cond| match cond {
            TypedCondition::Attestation { by } => Some(by),
            _ => None,
        }))
        .any(|set| attestor_can_view(ctx.w, ctx.actor, set));
    if named_attestor {
        return ShowClass::Full;
    }
    if c.consent
        .visibility
        .members()
        .iter()
        .any(|p| auth.acts_for(&me, p))
    {
        return ShowClass::Notice;
    }
    // D5: a `Public` surface is consent to be read by anybody. Anything else got here
    // through the org route, and only the `contract.*` half of that route is standing
    // over the agreement — `economy.account.view` is an auditor's standing over the
    // money, and it gets the notice.
    if !c.consent.visibility.is_public() {
        let by_contract_capability = [
            "contract.draft",
            "contract.accept",
            "contract.attest",
            "contract.dispute",
        ]
        .iter()
        .any(|cap| holds_contract_capability(ctx, c.consent.scope, cap));
        if !by_contract_capability {
            return ShowClass::Notice;
        }
    }
    ShowClass::Consented
}

fn contract_show(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let c = contract_of(ctx, ctx.args.lhs())?;
    let class = show_class(ctx, &c);
    let staff = is_admin(ctx.w, ctx.actor);
    if class == ShowClass::Notice {
        for l in notice_lines(ctx, &c) {
            info(ctx, l);
        }
        return Ok(());
    }
    // Every account id on this page goes through the same per-class rule: an id the
    // viewer may see, or the word "an account". E4c's disclosure filter renders
    // through `commands::mask_account` and nothing else — this closure is now that
    // one function, so `@econ/history`, `@hold/show` and this page cannot drift.
    let acct = |ctx: &Ctx<'_>, id: AccountId| -> String { mask_account(ctx, id, "an account") };
    let mut lines = vec![
        format!(
            "contract #{} \"{}\" — {}",
            c.id,
            c.name,
            render_state(&c.state)
        ),
        format!("  issued by {}", render_principal(ctx, &c.issuer)),
    ];
    let parties: Vec<String> = c
        .consent
        .parties
        .iter()
        .map(|p| render_principal(ctx, p))
        .collect();
    lines.push(format!("  parties: {}", parties.join(", ")));
    // A party sees the other parties as the consent surface names them, and nothing
    // more: no balances, no account contents, only what they agreed to.
    let accepted: Vec<String> = c
        .acceptances
        .iter()
        .filter(|a| a.consent_hash == c.consent_hash)
        .map(|a| render_principal(ctx, &a.party))
        .collect();
    lines.push(format!(
        "  accepted by: {}",
        if accepted.is_empty() {
            "nobody yet".to_string()
        } else {
            accepted.join(", ")
        }
    ));
    // M8: the contract's own instrument, for every row whose account this viewer may
    // not see or that no longer resolves.
    let instrument = contract_instrument(ctx, &c);
    for x in &c.consent.terms.consideration {
        // A1: the payer's NAME comes from the party list, never from the account's
        // owner — otherwise `/pay` plus `/show` was an owner oracle over any wallet
        // the drafter could name. A `from` the surface does not list as a party is
        // rendered as a payer, not as a person.
        let who = if c
            .consent
            .parties
            .iter()
            .any(|p| principal_key(p) == principal_key(&x.from))
        {
            render_principal(ctx, &x.from)
        } else {
            "a payer".to_string()
        };
        lines.push(format!(
            "  {who} escrows {} from {}",
            money_on_or(ctx, x.account, x.amount, instrument.as_ref()),
            acct(ctx, x.account)
        ));
    }
    if c.consent.terms.outcomes.is_empty() {
        for sh in &c.consent.terms.split {
            lines.push(format!(
                "  pays {} {}",
                acct(ctx, sh.to),
                render_share(ctx, sh.to, sh.share, instrument.as_ref())
            ));
        }
        lines.push(format!(
            "  remainder to {}",
            acct(ctx, c.consent.terms.remainder_to)
        ));
    } else {
        for o in &c.consent.terms.outcomes {
            let pays: Vec<String> = o
                .payouts
                .iter()
                .map(|sh| {
                    format!(
                        "{} {}",
                        acct(ctx, sh.to),
                        render_share(ctx, sh.to, sh.share, instrument.as_ref())
                    )
                })
                .collect();
            lines.push(format!(
                "  outcome \"{}\" when {:?} pays {}",
                o.name,
                o.when,
                pays.join(", ")
            ));
        }
    }
    for (i, d) in c.consent.terms.deliverables.iter().enumerate() {
        lines.push(format!("  deliverable {i}: {}", render_deliverable(ctx, d)));
    }
    for (i, cond) in c.consent.conditions.iter().enumerate() {
        if let TypedCondition::Fact { fact } = cond
            && !scoped::permitted(ctx, &c, fact, scoped::FactPurpose::Read)
        {
            lines.push(format!("  condition {i}: {RESTRICTED_FACT}"));
            continue;
        }
        let mark = match c.satisfied.get(i).and_then(|s| s.as_ref()) {
            Some(a) => format!(" [attested by {} at {}]", render_attestor(ctx, &a.by), a.at),
            None => String::new(),
        };
        lines.push(format!(
            "  condition {i}: {}{mark}",
            render_condition_for_contract(ctx, &c, cond)
        ));
    }
    if let Some(a) = &c.consent.adjudicator {
        lines.push(format!("  adjudicator: {}", render_attestor_set(ctx, a)));
    }
    if !c.consent.evidence.is_empty() {
        lines.push(format!("  permitted evidence: {:?}", c.consent.evidence));
    }
    if let Some(d) = c.effective_deadline() {
        lines.push(format!(
            "  deadline {} on {:?}; on expiry {}",
            d.at,
            d.clock,
            render_expiry_masked(ctx, c.consent.terms.on_expiry)
        ));
    }
    lines.push(format!("  visibility: {}", c.consent.visibility.label()));
    if let EconomicVisibility::Audience { members, .. } = &c.consent.visibility {
        let who: Vec<String> = members.iter().map(|p| render_principal(ctx, p)).collect();
        lines.push(format!("  audience: {}", who.join(", ")));
    }
    // The roles and the escrow hold ids are operational detail about the people
    // running this, not part of what a public reader consented to see.
    if class == ShowClass::Full {
        for (label, who) in [
            ("author", &c.roles.author),
            ("payer", &c.roles.payer),
            ("johnson", &c.roles.representative),
            ("facilitator", &c.roles.facilitator),
        ] {
            if let Some(p) = who {
                lines.push(format!("  {label}: {}", render_principal(ctx, p)));
            }
        }
        if !c.escrow.is_empty() {
            let ids: Vec<String> = c.escrow.iter().map(|h| format!("#{h}")).collect();
            lines.push(format!("  escrow holds: {}", ids.join(", ")));
        }
        if let Some(pending) = &c.pending {
            lines.push(format!(
                "  ending ({:?}) — attempt {} of {MAX_SETTLE_ATTEMPTS}; its escrow is still reserved",
                pending.kind, pending.attempts
            ));
        }
    }
    if staff {
        lines.push(format!(
            "  roster {}, settle attempts {}, revision {}",
            if c.roster_locked { "locked" } else { "open" },
            c.settle_attempts,
            c.revision
        ));
        for d in &c.deposits {
            lines.push(format!(
                "  deposit #{} in vault #{} by {}",
                d.object.0,
                d.vault,
                render_principal(ctx, &d.deposited_by)
            ));
        }
    }
    for l in lines {
        info(ctx, l);
    }
    Ok(())
}

/// The **audience notice** (A7, doc 10 T6): notice of the window, not the plan.
///
/// What is here is deliberate and short — that a contract exists, what it is called,
/// where it is in its life, how long it runs, and what *kinds* of thing have to be
/// true for it to settle. What is NOT here is everything a defender would use to act
/// against the parties rather than prepare for the operation: who is on it, what
/// anyone is paying or being paid, which accounts, which objects, which holds, and
/// (unless the surface says `announce=yes`) who is running it.
fn notice_lines(ctx: &Ctx<'_>, c: &EconomicContract) -> Vec<String> {
    let mut lines = vec![format!(
        "contract #{} \"{}\" — {} (you are seeing a notice, not the terms)",
        c.id,
        c.name,
        // D6: the settlement's transaction id is a handle into `@econ/history`;
        // a notice says that it settled and no more.
        render_state_notice(&c.state)
    )];
    if c.consent.visibility.announce_issuer() {
        lines.push(format!("  issued by {}", render_principal(ctx, &c.issuer)));
    }
    if let Some(d) = c.effective_deadline() {
        lines.push(format!("  window closes at {} on {:?}", d.at, d.clock));
    }
    let kinds: Vec<String> = c
        .consent
        .conditions
        .iter()
        .enumerate()
        .map(|(i, cond)| {
            let visible = match cond {
                TypedCondition::Fact { fact } => {
                    scoped::permitted(ctx, c, fact, scoped::FactPurpose::Read)
                }
                _ => true,
            };
            let mark = if visible && c.satisfied.get(i).and_then(|s| s.as_ref()).is_some() {
                " (met)"
            } else {
                ""
            };
            format!("{:?}{mark}", cond.evidence_kind())
        })
        .collect();
    if kinds.is_empty() {
        lines.push("  no recorded conditions".to_string());
    } else {
        lines.push(format!("  conditions: {}", kinds.join(", ")));
    }
    lines.push(format!("  visibility: {}", c.consent.visibility.label()));
    lines.push(
        "  This is a notice, not the terms: an audience is told that something is happening and \
         when, never who is paying whom."
            .to_string(),
    );
    lines
}

/// [`render_state`] for a **notice**-class viewer (E4c verify fold, D6): the state
/// word and nothing that hangs off it. A settlement's transaction id is a handle into
/// `@econ/history`, and an audience was told an operation exists, not what it paid.
fn render_state_notice(s: &ContractState) -> String {
    match s {
        ContractState::Settled { .. } => "settled".to_string(),
        other => render_state(other),
    }
}

fn render_state(s: &ContractState) -> String {
    match s {
        ContractState::Draft => "draft".to_string(),
        ContractState::Offered => "offered".to_string(),
        ContractState::Active => "active".to_string(),
        ContractState::ReadyToSettle => "ready to settle".to_string(),
        ContractState::Settled { transaction } => format!("settled (transaction #{transaction})"),
        ContractState::Disputed => "disputed".to_string(),
        ContractState::Cancelled => "cancelled".to_string(),
        ContractState::Expired => "expired".to_string(),
    }
}

/// **The instrument a contract is denominated in** (E6a step 1 verify fold, M8): the
/// one its escrow is held in, taken from the first consideration whose account still
/// resolves. `check_offerable` proves every consideration and every exact share share
/// one instrument, so "the first" is "the contract's".
///
/// It is what a payout row renders in when the payee account is unviewable or gone.
/// The viewer is already reading this contract's terms, so its scale and symbol are
/// not a disclosure — and `500` where the world says `¥500` is a number nobody can
/// act on.
fn contract_instrument(ctx: &Ctx<'_>, c: &EconomicContract) -> Option<InstrumentId> {
    let store = ctx.w.module_state::<EconomyStore>()?;
    let snap = store.snapshot();
    c.consent
        .terms
        .consideration
        .iter()
        .find_map(|x| snap.account(x.account).map(|a| a.instrument.clone()))
}

/// A share, an exact one rendered in the instrument the payee account holds — or, for
/// an account this viewer may not see (D2) or that no longer exists, the contract's
/// own instrument (M8).
fn render_share(
    ctx: &Ctx<'_>,
    to: AccountId,
    s: Share,
    instrument: Option<&InstrumentId>,
) -> String {
    match s {
        Share::Exact(a) => money_on_or(ctx, to, a, instrument),
        Share::Permille(p) => format!("{p}‰"),
    }
}

/// `on_expiry`, with the forfeit account behind the same per-class mask as every
/// other account id on the page (A7).
fn render_expiry_masked(ctx: &Ctx<'_>, e: Expiry) -> String {
    match e {
        Expiry::Refund => "refund".to_string(),
        Expiry::Forfeit { to } => {
            if may_view_account(ctx.w, ctx.actor, to) {
                format!("forfeit to account #{to}")
            } else {
                "forfeit to an account".to_string()
            }
        }
        Expiry::Dispute => "dispute".to_string(),
    }
}

fn render_deliverable(ctx: &Ctx<'_>, d: &Deliverable) -> String {
    match d {
        Deliverable::TitleTransfer { object, from, to } => format!(
            "title of #{} from {} to {}",
            object.0,
            render_principal(ctx, from),
            render_principal(ctx, to)
        ),
        Deliverable::DepositInto { object, vault } => {
            format!("#{} deposited into vault #{vault}", object.0)
        }
        Deliverable::Collateral { object, from } => {
            format!("#{} pledged by {}", object.0, render_principal(ctx, from))
        }
        Deliverable::Obligation { template } => {
            let side = |id: crate::ids::AccountId| {
                if may_view_account(ctx.w, ctx.actor, id) {
                    format!("account #{id}")
                } else {
                    "an account".to_string()
                }
            };
            format!(
                "an obligation: {} owes {} {} each period",
                side(template.debit_account),
                side(template.credit_account),
                money_on(ctx, template.debit_account, template.amount)
            )
        }
    }
}

pub(crate) fn render_condition_for_contract(
    ctx: &impl Asks,
    contract: &EconomicContract,
    c: &TypedCondition,
) -> String {
    match c {
        TypedCondition::Before { deadline } => {
            let deadline = contract.effective_before_deadline(*deadline);
            // The time that is left does not run while the world clock is frozen: what the freeze
            // recorded is the rest of the contract's last window, which says when it began. A
            // contract that ended in the freeze keeps the record, and nothing resumes it.
            let frozen = contract
                .paused_real_remaining_secs
                .filter(|_| {
                    !contract.state.is_terminal() && deadline.clock == EconomicClock::RealUtc
                })
                .zip(contract.effective_real_window_end())
                .map(|(rest, end)| end.saturating_sub(rest));
            match frozen {
                Some(at) if deadline.at > at => format!(
                    "within {} once the world clock runs again",
                    span(deadline.at.saturating_sub(at))
                ),
                _ => before_words(ctx, deadline),
            }
        }
        other => render_condition(ctx, other),
    }
}

fn render_condition(ctx: &impl Asks, c: &TypedCondition) -> String {
    match c {
        TypedCondition::Attestation { by } => {
            format!("attested by {}", render_attestor_set(ctx, by))
        }
        TypedCondition::DepositInto { object, vault } => {
            format!("#{} is in vault #{vault}", object.0)
        }
        TypedCondition::TitleHeld { object, by } => {
            format!("{} holds title to #{}", render_principal(ctx, by), object.0)
        }
        TypedCondition::Fact { fact } => {
            format!("the fact {}/{}/{}", fact.provider, fact.kind, fact.id)
        }
        TypedCondition::Before { deadline } => before_words(ctx, *deadline),
        TypedCondition::After {
            condition,
            delay,
            clock,
        } => match clock {
            EconomicClock::RealUtc => format!("{} after condition {condition}", span(*delay)),
            EconomicClock::WorldIc => {
                format!("{} (IC) after condition {condition}", span(*delay))
            }
            EconomicClock::Manual => {
                format!("{delay} steps, counted by hand, after condition {condition}")
            }
            EconomicClock::Cadence(id) => {
                format!("{delay} periods of cadence #{id} after condition {condition}")
            }
        },
    }
}

/// A condition that holds until `deadline`, by the time that is left, as the desks say when a
/// contract runs out.
fn before_words(ctx: &impl Asks, deadline: EconomicDeadline) -> String {
    let (now, ic) = match deadline.clock {
        EconomicClock::RealUtc => (ctx.world().now(), ""),
        EconomicClock::WorldIc => (ctx.world().game_now_unix(), " (IC)"),
        EconomicClock::Manual => return format!("before step {}, counted by hand", deadline.at),
        EconomicClock::Cadence(id) => {
            return format!("before period {} of cadence #{id}", deadline.at);
        }
    };
    if deadline.at <= now {
        return "before a time that has passed".to_owned();
    }
    format!("within {}{ic}", span(deadline.at.saturating_sub(now)))
}

/// A length of time in the largest unit that fits, as the desks print one.
fn span(secs: i64) -> String {
    match secs {
        s @ ..60 => format!("{s}s"),
        s @ 60..3_600 => format!("{}m", s / 60),
        s @ 3_600..86_400 => format!("{}h", s / 3_600),
        s => format!("{}d", s / 86_400),
    }
}

fn render_attestor_set(ctx: &impl Asks, set: &AttestorSet) -> String {
    match set {
        AttestorSet::Party(p) => render_principal(ctx, p),
        AttestorSet::Capability { scope, capability } => match scope {
            Some(s) => format!("anyone with {capability} on scope #{s}"),
            None => format!("anyone with {capability} (no scope: nobody)"),
        },
        AttestorSet::Staff => "staff".to_string(),
        AttestorSet::Canon { kind, source } => match source {
            Some(s) => format!("a canon {kind} naming {s}"),
            None => format!("any canon {kind}"),
        },
    }
}

fn render_attestor(ctx: &Ctx<'_>, by: &AttestorRef) -> String {
    match by {
        AttestorRef::Principal(p) => render_principal(ctx, p),
        AttestorRef::Canon { canon, .. } => canon.to_string(),
        AttestorRef::Fact(f) => format!("{}/{}", f.provider, f.kind),
        AttestorRef::Clock => "the clock".to_string(),
        AttestorRef::Observed { .. } => "observed holding".to_string(),
        AttestorRef::StaffOverride { by, reason } => {
            format!(
                "staff resolution by {} ({reason})",
                render_principal(ctx, by)
            )
        }
    }
}

fn contract_list(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let ids: Vec<ContractId> = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or_else(|| CmdError::msg("No economy."))?;
        store.snapshot().contracts().map(|c| c.id).collect()
    };
    let rows: Vec<String> = ids
        .into_iter()
        .filter(|id| may_view_contract(ctx.w, ctx.actor, *id))
        .filter_map(|id| {
            // D6: `/list` renders per class too. A notice-class viewer used to read
            // the party count and the settlement transaction id here — the two facts
            // `@contract/show` had just been taught to withhold from them.
            let c = ctx
                .w
                .module_state::<EconomyStore>()?
                .snapshot()
                .contract(id)?
                .clone();
            if show_class(ctx, &c) == ShowClass::Notice {
                return Some(format!(
                    "#{} \"{}\" — {}",
                    c.id,
                    c.name,
                    render_state_notice(&c.state)
                ));
            }
            Some(format!(
                "#{} \"{}\" — {} ({} part{})",
                c.id,
                c.name,
                render_state(&c.state),
                c.consent.parties.len(),
                if c.consent.parties.len() == 1 {
                    "y"
                } else {
                    "ies"
                }
            ))
        })
        .collect();
    emit_list(ctx, rows, "No contracts.");
    Ok(())
}

// ---- the lease seam a layered module offers (E5b, 08d §4) ------------------

/// Everything [`offer_lease`] needs. A struct rather than nine positional
/// arguments, and deliberately **not** an [`EconomicContract`]: the id, the consent
/// hash, the roster lock, the landlord's own acceptance and the state are the
/// economy's to fill in, not the caller's.
#[derive(Clone, Debug)]
pub struct LeaseSpec {
    /// A short human label for `@contract/show`.
    pub name: SmolStr,
    /// The **lessor**: the contract's issuer, its first party, and the principal the
    /// `Lease` encumbrance names.
    pub lessor: PrincipalId,
    /// The org compartment the lease belongs to, when the lessor is an organization.
    pub scope: Option<OrgScopeId>,
    /// The tenant(s). Each becomes a party and each must accept.
    pub tenants: Vec<PrincipalId>,
    /// The room the lease is *of* — pledged as the lessor's collateral, which is
    /// what makes the claim placed at activation an [`crate::Encumbrance::Lease`]
    /// rather than a plain `Collateral` ([`crate::contract_encumbrance`]).
    pub premises: ObjId,
    /// The rent: the obligation created at activation.
    pub rent: ObligationTemplate,
}

/// **Offer a lease** on behalf of a layered module (E5b's housing).
///
/// It is one call because a lease is one act. `@contract/draft` + `/party` + `/deliver
/// collateral` + `/deliver obligation` + `/remainder` + `/condition` + `/offer` is
/// seven commands whose intermediate states — a draft with a pledge and no rent, a
/// lease with rent and no premises — are all things a housing tenancy must never be
/// bound to; and `@contract/deliver` is the **issuer's** verb, so a system landlord
/// (`sys:wod.housing`, which types nothing) could not build one at all.
///
/// What it builds, and why each piece is there:
///
/// - **parties = lessor + tenants**, with the lessor as issuer (`check_structure`
///   requires the issuer to be a party). The lessor's acceptance is recorded here:
///   offering the lease *is* the landlord side's consent, which is exactly the shape
///   `mush_housing::accept(t, landlord_accepted, …)` already has. Every tenant then
///   accepts for themselves through the ordinary `@contract/accept`, under their own
///   live rights — that acceptance is the consent, and it is the last one, so it
///   activates.
/// - **no consideration**: a lease escrows nothing. The rent is a recurring
///   obligation the sweep settles period by period, not a lump the contract holds.
/// - **`Collateral { premises, lessor }` + `Obligation { rent }`**: the pair is what
///   [`crate::contract_encumbrance`] reads as a lease, so activation places
///   `Encumbrance::Lease { lessor, contract }` on the premises and the unwind takes
///   it off again. `check_offerable` proves the lessor really holds that title.
/// - **one `Attestation { by: Staff }` condition**: without it a contract with no
///   conditions is `Ready` the moment it activates, and the very next sweep would
///   settle it — terminal — which cancels the rent obligation it just created. A
///   lease ends when somebody says it ends (D-E5-1 through and through), and this is
///   how that is written in the consent surface the tenant signs.
///
/// # Errors
///
/// Every structural refusal `@contract/offer` would give, plus
/// [`ContractError::TooLarge`] when the contract allocator is exhausted. Nothing is
/// written on any error path.
pub fn offer_lease(ctx: &mut Ctx<'_>, spec: LeaseSpec) -> Result<ContractId, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_some_and(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    if spec.tenants.is_empty() {
        return Err(ContractError::Infeasible(
            "a lease needs at least one tenant",
        ));
    }
    let mut parties = vec![spec.lessor.clone()];
    for t in &spec.tenants {
        if parties.iter().any(|p| principal_key(p) == principal_key(t)) {
            return Err(ContractError::Infeasible("a party is named twice"));
        }
        parties.push(t.clone());
    }
    let now = ctx.w.now();
    // Read before `spec.rent` is moved into the deliverable below.
    let rent_credit = spec.rent.credit_account;
    let consent = ConsentSurface {
        fact_consent: None,
        managed: None,
        parties,
        terms: ContractTerms {
            consideration: Vec::new(),
            deliverables: vec![
                Deliverable::Collateral {
                    object: spec.premises,
                    from: spec.lessor.clone(),
                },
                Deliverable::Obligation {
                    template: Box::new(spec.rent),
                },
            ],
            split: Vec::new(),
            // Nothing is escrowed, so nothing is split and the remainder is zero —
            // but `check_offerable` still proves the account exists and fixes the
            // contract's one instrument, so name the rent's creditor rather than an
            // id that does not resolve.
            remainder_to: rent_credit,
            on_expiry: Expiry::Refund,
            outcomes: Vec::new(),
        },
        conditions: vec![TypedCondition::Attestation {
            by: AttestorSet::Staff,
        }],
        deadline: None,
        visibility: EconomicVisibility::Parties,
        scope: spec.scope,
        adjudicator: None,
        evidence: Vec::new(),
    };
    let mut c = EconomicContract {
        id: ContractId(0),
        issuer: spec.lessor.clone(),
        name: spec.name,
        consent_hash: [0u8; 32],
        consent,
        acceptances: Vec::new(),
        satisfied: vec![None],
        escrow: Vec::new(),
        state: ContractState::Offered,
        settle_attempts: 0,
        created_at: now,
        amendments: 0,
        generation_started_at: now,
        disputed_at: None,
        canon_published: None,
        roster_locked: true,
        deposits: Vec::new(),
        agreements: Vec::new(),
        pending: None,
        roles: ContractRoles {
            payer: Some(spec.lessor.clone()),
            ..ContractRoles::default()
        },
        revision: 1,
        real_deadline_extension_secs: 0,
        paused_real_remaining_secs: None,
    };
    // Validate against a **provisional** id: nothing is allocated and nothing is
    // written until the whole shape is known good, so a refusal costs no id.
    {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(ContractError::Infeasible("no economy"))?;
        let outcomes = store.canon_outcome_kinds();
        crate::contract::check_structure(&c, &outcomes)?;
        check_offerable(&c, store.snapshot())?;
    }
    let id = {
        let store = ctx
            .w
            .module_state_mut::<EconomyStore>()
            .ok_or(ContractError::Infeasible("no economy"))?;
        store.alloc_contract().ok_or(ContractError::TooLarge(
            "the contract-id allocator is exhausted",
        ))?
    };
    c.id = id;
    // The lessor's acceptance, then the frozen hash — in that order, so the
    // acceptance binds the hash every tenant will also bind.
    c.consent_hash = consent_hash(&c.issuer, &c.consent);
    c.acceptances.push(Acceptance {
        party: spec.lessor.clone(),
        at: now,
        consent_hash: c.consent_hash,
    });
    api::put_contract(ctx, c.clone()).map_err(ContractError::Refused)?;
    let meta = ctx
        .w
        .module_state::<EconomyStore>()
        .map(EconomyStore::meta_doc);
    if let Some(meta) = meta {
        api::persist_meta(ctx.out, meta);
    }
    for p in &spec.tenants {
        notify(
            ctx,
            p,
            &format!(
                "Lease #{id} has been offered to you (@contract/show #{id}, @contract/accept #{id})."
            ),
        );
    }
    ctx.gate_on_durable_ack();
    Ok(id)
}

/// What proves a lease is the caller's to end (look-back fold, rent-after-end).
///
/// The economy keeps no record of *which module* offered a contract, and adding one
/// would be a field nothing else reads. What it does keep is the two facts
/// [`LeaseSpec`] fixed when the lease was offered — the lessor, who is the issuer and
/// the `Lease` encumbrance's principal, and the premises pledged as their collateral
/// — so those are the key: a caller that can name both is ending its own lease, and
/// a wrong id (the bug this exists for) fails closed on either.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct LeaseKey {
    /// The lessor `offer_lease` was called with.
    pub lessor: PrincipalId,
    /// The premises `offer_lease` was called with.
    pub premises: ObjId,
}

/// What [`end_lease`] did.
#[derive(Copy, Clone, Debug, PartialEq, Eq)]
pub enum LeaseEnd {
    /// The unwind posted under the contract's deterministic key and the contract is
    /// `Cancelled`: its pledge is released and every obligation it created is
    /// `Cancelled`.
    Ended,
    /// The contract was already terminal. Nothing was written.
    AlreadyEnded,
    /// The unwind's plan was refused. The contract stays **live** with
    /// `pending: PendingTerminal` recorded, the sweep retries it, and staff have been
    /// paged with the commands that finish it (the E4b2 terminal-transition rule).
    Retrying,
}

/// **End a lease** on behalf of the layered module that offered it (look-back fold,
/// rent-after-end; the counterpart of [`offer_lease`]).
///
/// Housing's tenancy is the shadow of the lease, and the lease is the economy's
/// record: when the tenancy ends — a staff resolution, the last tenant moving out,
/// an eviction decided — the rent has to stop **in the same step**, or a former
/// tenant keeps being debited for a home they no longer have. Before this seam the
/// only routes out of a live lease were `@contract/cancel` (staff, E4b2-D21) and a
/// staff attestation, and a module could call neither.
///
/// It is the ordinary cancellation, through the ordinary machinery, and nothing
/// else: `unwind` writes `pending`, posts the refund plan under
/// `contract/{id}/refund/{generation}` under a [`ContractAuth`] built for
/// [`crate::ContractPurpose::Unwind`] — which for a lease releases the `Lease`
/// encumbrance from the premises (a lease escrows nothing, so there is no hold to
/// give back) — and only then writes `Cancelled`, which is the step that cancels
/// every obligation the contract created (`cause: Contract(id)`). Replayed, the key
/// resolves to the first post (`AlreadyPosted`) and the state write is the only
/// thing left to do; called on a contract that is already terminal it writes
/// nothing at all.
///
/// A lease that is `Offered` (the tenant never accepted) ends the same way with an
/// empty plan, so a later `@contract/accept` cannot activate a lease whose tenancy is
/// gone. A `Disputed` lease ends too: the dispute is a party's, but the home is over,
/// and the one thing a dispute must never do is keep charging rent for it.
///
/// # Errors
///
/// [`ContractError::Infeasible`] when there is no such contract, when it is not a
/// lease this `key` offered (not lease-shaped, a different issuer, or different
/// premises — nothing is written, and the text does not say which), or when the
/// economy is frozen (no write can land; housing's boot pass ends it once the
/// economy is back).
pub fn end_lease(
    ctx: &mut Ctx<'_>,
    contract: ContractId,
    key: &LeaseKey,
) -> Result<LeaseEnd, ContractError> {
    let c = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(ContractError::Infeasible("no economy"))?;
        if store.is_frozen() {
            return Err(ContractError::Infeasible("the economy is frozen"));
        }
        store
            .snapshot()
            .contract(contract)
            .cloned()
            .ok_or(ContractError::Infeasible("no such lease"))?
    };
    if !owns_lease(&c, key) {
        return Err(ContractError::Infeasible(
            "not a lease this lessor offered on these premises",
        ));
    }
    if c.state.is_terminal() {
        return Ok(LeaseEnd::AlreadyEnded);
    }
    unwind(ctx, contract, ContractState::Cancelled);
    let terminal = live_contract(ctx, contract).is_some_and(|c| c.state.is_terminal());
    Ok(if terminal {
        LeaseEnd::Ended
    } else {
        LeaseEnd::Retrying
    })
}

/// Whether `c` is the lease `key` describes: issued by the lessor, pledging exactly
/// these premises as the lessor's collateral, and creating an obligation — the shape
/// [`offer_lease`] builds and [`crate::contract_encumbrance`] reads as a lease.
///
/// Doc 18 cut IC6: the shape itself is [`crate::contract::is_lease_shaped`] (one
/// predicate); only the key-specific checks — this lessor, these premises — live here.
fn owns_lease(c: &EconomicContract, key: &LeaseKey) -> bool {
    crate::contract::is_lease_shaped(c)
        && principal_key(&c.issuer) == principal_key(&key.lessor)
        && c.consent.terms.deliverables.iter().any(|d| {
            matches!(
                d,
                Deliverable::Collateral { object, from }
                    if *object == key.premises && principal_key(from) == principal_key(&key.lessor)
            )
        })
}

// ---- the programmatic contract seams (E6a step 1, 08f §2 item 4) -------------

/// One account's escrow in a [`ContractSpec`]: what it puts up at its owner's
/// accept. The payer — the `from` of the resulting [`Consideration`] — is **derived
/// from the account's owner**, never named by the caller (08e answer 4: the
/// accountable escrow principal is a fact about the wallet), and the owner must be a
/// party of the surface.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ConsiderationSpec {
    /// The account escrowed from.
    pub account: AccountId,
    /// How much (> 0).
    pub amount: Amount,
}

/// Everything [`offer_contract`] needs — the [`LeaseSpec`] shape generalized to the
/// whole `@contract` builder surface, so a ruleset never types a command. A struct
/// rather than fifteen positional arguments, and deliberately **not** an
/// [`EconomicContract`]: the id, the issuer, the consent hash, the payers behind the
/// considerations, the satisfaction vector, the roster lock and the state are the
/// economy's to fill in.
#[derive(Clone, Debug)]
pub struct ContractSpec {
    /// A short human label (≤ [`MAX_CONTRACT_NAME_BYTES`]).
    pub name: SmolStr,
    /// `Some(scope)`: the issuer is that compartment's organization, and the actor
    /// needs `contract.draft` on it (or staff) — `@contract/draft … scope=`'s rule.
    /// `None`: the actor is the issuer.
    pub scope: Option<OrgScopeId>,
    /// The parties besides the issuer (the issuer is always a party; naming it here
    /// is harmless).
    pub parties: Vec<PrincipalId>,
    /// What is escrowed, and from where (one or more). The actor must be able to
    /// **view** each account (`@contract/pay`'s rule (a)), its owner must be a
    /// party, and a `System`-owned one is refused outright (M4).
    pub considerations: Vec<ConsiderationSpec>,
    /// The outcome table — **at least one row** (D-E6-6): each row's payouts name
    /// exactly where every minor unit lands and sum to the escrowed total; there is
    /// no implicit remainder. A programmatic offer never carries E4a's single split.
    pub outcomes: Vec<OutcomeTerms>,
    /// Inert under a table, but it must still resolve to a live account in the
    /// contract's instrument (M18) — the payer's own, by convention.
    pub remainder_to: AccountId,
    /// The conditions the outcome rows index. **`Attestation` only** unless
    /// `deterministic` is set: E6a settles by attestation alone (D-E6-20), and a bare
    /// `Before` row would be `Ready` the moment the last party accepted.
    pub conditions: Vec<TypedCondition>,
    /// The named adjudicator (08e answer 6), consented at offer.
    pub adjudicator: Option<AttestorSet>,
    /// The permitted evidence kinds (empty admits every kind).
    pub evidence: Vec<EvidenceKind>,
    /// When the offer lapses, on its own clock.
    pub deadline: Option<EconomicDeadline>,
    /// What a lapsed deadline does once the contract is bound (an unbound one always
    /// refunds).
    pub on_expiry: Expiry,
    /// The disclosure every party consents to.
    pub visibility: EconomicVisibility,
    /// The separate roles (attribution, never authority). `author` defaults to the
    /// actor and `payer` to the first consideration's owner when unset.
    pub roles: ContractRoles,
    /// Admit `DepositInto`/`TitleHeld`/`Fact`/`Before`/`After` conditions — E6b's
    /// settlement routes. Off by default.
    pub deterministic: bool,
    /// What the contract delivers besides money (E6c).
    ///
    /// The field E6a step 1 left out and E6c needs: `offer_contract` hard-coded
    /// `deliverables: Vec::new()`, so a programmatic offer could move money and never
    /// goods — and a market purchase of a titled artefact **is** a
    /// [`Deliverable::TitleTransfer`], which E4b2 already executes at settlement under
    /// D-E3-12's both-parties-accepted rule. Adding the field costs no new settlement
    /// machinery at all: `check_offer` validates it exactly as it validates the
    /// `@contract/deliver` builder's, and each outcome row names the indexes it
    /// causes through `OutcomeTerms::asset_consequences`.
    pub deliverables: Vec<Deliverable>,
}

/// What [`amend_contract`] changes (E6a step 1). Each field is optional so a
/// caller re-splitting a listing touches nothing else.
#[derive(Clone, Debug, Default)]
pub struct ContractAmendment {
    /// Parties to add (each must be new; the cap is [`MAX_PARTIES`]).
    pub add_parties: Vec<PrincipalId>,
    /// Replace the outcome table when `Some` (the same rules as at offer).
    pub outcomes: Option<Vec<OutcomeTerms>>,
    /// Replace what a lapsed deadline does when `Some` — a board posts `Refund`
    /// while nobody but the payer is bound and switches to `Dispute` at crewing
    /// (D-E6-22).
    pub on_expiry: Option<Expiry>,
    /// Re-offer in the same call. When the re-offer is refused the amendment and the
    /// edits **stand** as a `Draft` — the caller retries or cancels (M10: the sweep
    /// expires a draft holding escrow past its deadline).
    pub reoffer: bool,
}

/// The economy's records, unless the economy is frozen.
fn thawed(w: &World) -> Result<&EconomyStore, ContractError> {
    w.module_state::<EconomyStore>()
        .filter(|store| !store.is_frozen())
        .ok_or(ContractError::Infeasible("the economy is frozen"))
}

/// §9's cap on the trade contracts of one issuer, counted over NON-TERMINAL contracts (as
/// `@contract/draft`).
fn issuer_has_room(store: &EconomyStore, issuer: &PrincipalId) -> Result<(), ContractError> {
    // The issuer is always a party, so the index by party has them all.
    let open = store
        .snapshot()
        .contracts_of(issuer, false)
        .filter(|c| c.issuer == *issuer && counts_as_trade(c))
        .count();
    if open >= MAX_OPEN_CONTRACTS_PER_ISSUER {
        return Err(ContractError::TooLarge(ISSUER_CAP_REFUSAL));
    }
    Ok(())
}

/// **Whether [`offer_contract`] has room for one more contract of `issuer`'s with `other`
/// now**, whatever its terms: the economy is not frozen, and neither is at a cap of §9. A panel
/// asks it.
///
/// # Errors
///
/// [`ContractError::Infeasible`] and [`ContractError::TooLarge`], as the offer refuses.
pub fn may_offer_contract(
    w: &World,
    issuer: &PrincipalId,
    other: &PrincipalId,
) -> Result<(), ContractError> {
    let store = thawed(w)?;
    issuer_has_room(store, issuer)?;
    if party_at_cap(store, issuer) || party_at_cap(store, other) {
        return Err(ContractError::TooLarge(PARTY_CAP_REFUSAL));
    }
    Ok(())
}

/// **Whether `payer`'s escrow of `amount` from `account` would be placed now**, were they to accept
/// the next contract themselves or by standing, drawn from the hold `against` when it is named. A
/// caller asks it before [`offer_contract`]: once a contract is offered its other party is told of
/// it, so a payer who cannot pay must be found out first. `false` when a rule of the account would
/// ask for an approval first.
///
/// # Errors
///
/// As [`accept_contract`] and [`accept_contract_standing`] refuse for the money.
pub fn may_place_escrow(
    w: &World,
    payer: &PrincipalId,
    account: AccountId,
    amount: Amount,
    against: Option<HoldId>,
) -> Result<bool, ContractError> {
    let id = ContractId(thawed(w)?.peek_next_contract());
    let owed = [Consideration {
        from: payer.clone(),
        account,
        amount,
    }];
    let mut ops = escrow_ops(id, &owed);
    if let Some(hold) = against {
        let (release, remainder) = backed_ops(&standing_backing(w, hold, payer)?, &owed)?;
        ops.extend(release);
        ops.extend(remainder);
    }
    let visibility = EconomicVisibility::Parties;
    let plan = escrow_plan(w, id, visibility, payer.clone(), 0, ops);
    let need = api::would_need(w, &plan).map_err(ContractError::Refused)?;
    Ok(need.is_none())
}

/// **Whether the ledger can tell now that the key of the next command's posting is new**, and if it
/// cannot, the store is asked, so that a later try can. [`may_place_escrow`] only reads and cannot ask:
/// a caller about to offer asks this first, or each retry meets the same undecided key.
///
/// # Errors
///
/// [`EconomyError::RetryShortly`] while the store has not answered, and
/// [`EconomyError::EconomyFrozen`].
pub fn decide_next_key(ctx: &mut Ctx<'_>) -> Result<(), EconomyError> {
    let key = next_key(ctx.w);
    api::resolve_idempotency(ctx, &key).map(|_| ())
}

/// Who a programmatic offer is issued by: the actor, or the compartment's
/// organization when `scope` is named and the actor holds `contract.draft` on it.
fn resolve_issuer(ctx: &Ctx<'_>, scope: Option<OrgScopeId>) -> Result<PrincipalId, ContractError> {
    let Some(s) = scope else {
        return Ok(PrincipalId::Object(ctx.actor));
    };
    let org = ctx
        .w
        .module_state::<mush_org::OrgStore>()
        .and_then(|st| st.state().scope(s).map(|sc| sc.org))
        .ok_or(ContractError::Infeasible("no such scope"))?;
    if !is_admin(ctx.w, ctx.actor) && !api::holds_capability(ctx.w, ctx.actor, "contract.draft", s)
    {
        return Err(ContractError::Infeasible("no such scope"));
    }
    Ok(PrincipalId::Organization(org))
}

/// `@contract/pay`'s rules, for a programmatic offer: a positive amount, an
/// account the actor may **view** (a hidden one answers exactly like a missing one),
/// `Active`, and — E6a step 1's M4 fold — never `System`-owned.
fn consideration_for(
    ctx: &Ctx<'_>,
    spec: &ConsiderationSpec,
    parties: &[PrincipalId],
) -> Result<(Consideration, bool), ContractError> {
    if spec.amount.is_zero() || spec.amount.is_negative() {
        return Err(ContractError::Infeasible(
            "a consideration must be positive",
        ));
    }
    let store = ctx
        .w
        .module_state::<EconomyStore>()
        .ok_or(ContractError::Infeasible("no economy"))?;
    let account = store
        .snapshot()
        .account(spec.account)
        .ok_or(ContractError::NoSuchAccount(spec.account))?;
    // §11 q7: the caller may not name an account they cannot view — the rule that
    // stops a poster using `account=` as an existence probe.
    //
    // E6b (DL-11) is its one exception, and it is composition-shaped: a
    // **wiring-named vendor's** own account. A fence publishes a price and the deal
    // names that price back to it; the account is derived from the vendor's own
    // record and never typed, no player can add a principal to the table, and the id
    // is still masked in every render (`render_account`). Without it a vendor could
    // quote a number nobody was allowed to name back to it.
    //
    // E6b verify fold (D4): and only for a vendor that is a **party to this very
    // contract**. The first form widened the predicate for every consideration on
    // every offer, which made a vendor's account nameable by anyone building any
    // surface — the next caller of this `pub` seam would have inherited an existence
    // oracle it never asked for.
    //
    // Doc 18 cut IC7 (L8, F3): the order is viewable → party → capability, so the
    // capability predicate (which may now ask a content source) is asked only when
    // it can matter — never about a buyer naming their own account, never about an
    // account whose owner is not a party. Same truth table as before for every
    // table-named vendor.
    let viewable = may_view_account(ctx.w, ctx.actor, spec.account);
    let party = parties
        .iter()
        .any(|p| principal_key(p) == principal_key(&account.owner));
    let vendor = !viewable
        && party
        && crate::module::party_cap(ctx.w, &account.owner, crate::contract::PartyCap::Accept);
    // Doc 48 cut EX.1a (Q-48-50): a party's **standing** acceptance is the other exception,
    // and it is narrower than the vendor's: the account is admitted here only
    // provisionally, and `offer_contract` asks the composition-frozen seam about the
    // finished surface — this very contract, this owner — before anything is written. It
    // is how a seller selling into a player's bid names the bid's own account.
    let standing = !viewable
        && !vendor
        && party
        && store.standing_acceptance().is_some()
        && !matches!(account.owner, PrincipalId::System(_));
    if !viewable && !vendor && !standing {
        return Err(ContractError::NoSuchAccount(spec.account));
    }
    if account.status != AccountStatus::Active {
        return Err(ContractError::NoSuchAccount(spec.account));
    }
    if matches!(account.owner, PrincipalId::System(_)) {
        return Err(ContractError::SystemParty);
    }
    Ok((
        Consideration {
            from: account.owner.clone(),
            account: spec.account,
            amount: spec.amount,
        },
        standing,
    ))
}

/// **Draft and offer a contract in one call** on behalf of a ruleset (E6a step 1,
/// 08f §2 item 4; D-E6-19's `+run/post` is the first caller).
///
/// It is the whole `@contract/draft` → builders → `@contract/offer` sequence with
/// the same gates, and none of the intermediate states: nothing is allocated and
/// nothing is written until the surface has passed `check_offer` — the structural
/// half, the world half, the per-party cap and the re-stamp rule — so a refused
/// offer leaves **no draft behind** (M17) and costs no id. The issuer is the actor
/// or, through `scope`, an organization the actor holds `contract.draft` on
/// (D-E6-19: the payer is the issuer); a `System` payer is refused before anything
/// exists (M4).
///
/// # Errors
///
/// Every structural refusal `@contract/offer` gives, plus
/// [`ContractError::NoSuchAccount`] for a consideration account the actor may not
/// view (rendered as the hiding text), [`ContractError::SystemParty`],
/// [`ContractError::EvidenceNotPermitted`] for a deterministic condition without
/// `deterministic`, [`ContractError::Infeasible`] for a missing table, an unknown
/// scope, or a frozen economy, and [`ContractError::TooLarge`] for the caps
/// (including the allocator at its ceiling). Nothing is written on any error path.
pub fn offer_contract(ctx: &mut Ctx<'_>, spec: ContractSpec) -> Result<ContractId, ContractError> {
    thawed(ctx.w)?;
    if spec.name.is_empty() || spec.name.len() > MAX_CONTRACT_NAME_BYTES {
        return Err(ContractError::TooLarge("the name is empty or too long"));
    }
    if spec.outcomes.is_empty() {
        return Err(ContractError::Infeasible(
            "a programmatic offer carries an outcome table",
        ));
    }
    if spec.considerations.is_empty() {
        return Err(ContractError::Infeasible(
            "a programmatic offer escrows at least one consideration",
        ));
    }
    let issuer = resolve_issuer(ctx, spec.scope)?;
    if spec
        .parties
        .iter()
        .chain(std::iter::once(&issuer))
        .any(|p| matches!(p, PrincipalId::System(_)))
    {
        return Err(ContractError::SystemParty);
    }
    issuer_has_room(thawed(ctx.w)?, &issuer)?;
    if !spec.deterministic
        && let Some(i) = spec
            .conditions
            .iter()
            .position(|c| !matches!(c, TypedCondition::Attestation { .. }))
    {
        return Err(ContractError::EvidenceNotPermitted(i));
    }
    let mut parties = vec![issuer.clone()];
    for p in &spec.parties {
        // The issuer named as a party is harmless; anyone else twice is refused by
        // `check_structure` below.
        if principal_key(p) == principal_key(&issuer) {
            continue;
        }
        parties.push(p.clone());
    }
    let mut consideration: Vec<Consideration> = Vec::with_capacity(spec.considerations.len());
    // Doc 48 cut EX.1a: the considerations admitted only by a party's standing, each held
    // to the seam once the surface is built.
    let mut by_standing: Vec<(PrincipalId, AccountId)> = Vec::new();
    for c in &spec.considerations {
        let (built, standing) = consideration_for(ctx, c, &parties)?;
        consideration.retain(|x| x.account != built.account);
        by_standing.retain(|(_, account)| *account != built.account);
        if standing {
            by_standing.push((built.from.clone(), built.account));
        }
        consideration.push(built);
    }
    let now = ctx.w.now();
    let mut roles = spec.roles;
    if roles.author.is_none() {
        roles.author = Some(PrincipalId::Object(ctx.actor));
    }
    if roles.payer.is_none() {
        roles.payer = consideration.first().map(|x| x.from.clone());
    }
    let satisfied = vec![None; spec.conditions.len()];
    let consent = ConsentSurface {
        fact_consent: None,
        managed: None,
        parties,
        terms: ContractTerms {
            consideration,
            deliverables: spec.deliverables,
            split: Vec::new(),
            remainder_to: spec.remainder_to,
            on_expiry: spec.on_expiry,
            outcomes: spec.outcomes,
        },
        conditions: spec.conditions,
        deadline: spec.deadline,
        visibility: spec.visibility,
        scope: spec.scope,
        adjudicator: spec.adjudicator,
        evidence: spec.evidence,
    };
    let mut c = EconomicContract {
        // Validated against a PROVISIONAL id nothing else can carry, so the per-party
        // cap never mistakes a real contract for this one.
        id: ContractId(u64::MAX),
        issuer: issuer.clone(),
        name: spec.name,
        consent_hash: [0u8; 32],
        consent,
        acceptances: Vec::new(),
        satisfied,
        escrow: Vec::new(),
        state: ContractState::Draft,
        settle_attempts: 0,
        created_at: now,
        amendments: 0,
        generation_started_at: now,
        disputed_at: None,
        canon_published: None,
        roster_locked: false,
        deposits: Vec::new(),
        agreements: Vec::new(),
        pending: None,
        roles,
        revision: 1,
        real_deadline_extension_secs: 0,
        paused_real_remaining_secs: None,
    };
    // Provisional MAX is only for structure/cap checks, never subject authority.
    check_offer_structure(ctx, &c)?;
    let next = ctx
        .w
        .module_state::<EconomyStore>()
        .ok_or(ContractError::Infeasible("no economy"))?
        .peek_next_contract();
    if next == u64::MAX {
        return Err(ContractError::TooLarge(
            "the contract-id allocator is exhausted",
        ));
    }
    c.id = ContractId(next);
    // Doc 48 cut EX.1a (Q-48-50): a consideration named only by a party's standing stands
    // only if the seam says so of this very surface, under the id it is about to take
    // (`against: None`: naming draws nothing; the acceptance names its backing hold). One
    // refusal for a no and an unviewable account alike, so it is no existence probe.
    if !by_standing.is_empty() {
        let seam = ctx
            .w
            .module_state::<EconomyStore>()
            .and_then(EconomyStore::standing_acceptance);
        for (owner, account) in &by_standing {
            if !seam
                .as_ref()
                .is_some_and(|seam| seam.stands(ctx.w, &c, owner, None))
            {
                return Err(ContractError::NoSuchAccount(*account));
            }
        }
    }
    let attachment = scoped::prepare_attachment(ctx, &c)?;
    attachment.apply(&mut c)?;
    // The immutable preflight cannot mutate the World; this synchronous handler
    // has no intervening callback or await before consuming the same allocator.
    let id = {
        let store = ctx
            .w
            .module_state_mut::<EconomyStore>()
            .ok_or(ContractError::Infeasible("no economy"))?;
        store.alloc_contract().ok_or(ContractError::TooLarge(
            "the contract-id allocator is exhausted",
        ))?
    };
    // A wiring fault, never a gameplay outcome: the world-owning task must
    // refuse rather than panic (docs/PLAN.md).
    if id != c.id {
        return Err(ContractError::Infeasible(
            "synchronous preflight did not retain the next contract ID",
        ));
    }
    let id = freeze_and_offer_authorized(ctx, c, &attachment).map_err(ContractError::Refused)?;
    let meta = ctx
        .w
        .module_state::<EconomyStore>()
        .map(EconomyStore::meta_doc);
    if let Some(meta) = meta {
        api::persist_meta(ctx.out, meta);
    }
    ctx.gate_on_durable_ack();
    Ok(id)
}

/// **Accept a contract** on behalf of the actor, under their own authority (E6a
/// step 1) — `@contract/accept` without the command: the actor must be a party (or
/// act for one, the `acting_party` routes), and the escrow is placed exactly as the
/// command places it, in one `post_with_companions`. `NeedsApproval` surfaces as
/// [`AcceptOutcome::NeedsApproval`] with **no acceptance recorded** (D-E4-11).
///
/// # Errors
///
/// [`ContractError::NoStanding`] (no such contract, unviewable, or not a party — one
/// answer), [`ContractError::State`] (not open for acceptance),
/// [`ContractError::ConsentMismatch`], [`ContractError::AlreadyAccepted`],
/// [`ContractError::Refused`] (the escrow post was refused: no funds, a suspended
/// compartment, no debit authority), [`ContractError::Infeasible`] (frozen).
pub fn accept_contract(ctx: &mut Ctx<'_>, id: ContractId) -> Result<AcceptOutcome, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    if !may_view_contract(ctx.w, ctx.actor, id) {
        return Err(ContractError::NoStanding);
    }
    let c = live_contract(ctx, id).ok_or(ContractError::NoStanding)?;
    let party = acting_party(ctx, &c, "contract.accept").ok_or(ContractError::NoStanding)?;
    accept_core(ctx, c, party)
}

// ---- E6b: B4 — DL-11's vendor accept --------------------------------------

/// **Accept a contract on a wiring-named principal's behalf** (E6b, DL-11 / M15).
///
/// The narrow answer to "a staff-built NPC fence has no officer": `acting_party`
/// takes the `acts_for` route for an organization and nothing else, and a vendor org
/// with no member and no grantee has nobody who can accept, which would put a
/// staffer in every deal.
///
/// Everything about it is bounded:
///
/// - `party` must carry [`crate::contract::PartyCap::Accept`] in the **wiring-frozen** table
///   (`EconomyModule::with_party_caps`) — never a grant, never a document;
/// - `party` must already be a party to `c`; this creates no party and no term;
/// - the acceptance runs the same `accept_core` the command runs, so the roster
///   still locks, the consent hash is still checked, and the escrow is still placed;
/// - the escrow plan's actor is `party` itself, so the hold posts under **that
///   principal's own debit authority** and refuses on `InsufficientAvailable`. A
///   fence that runs out of money stops being able to accept, which is exactly how
///   "a fence that runs out stops quoting" is enforced (M19, D-E6-15).
///
/// # Errors
///
/// [`ContractError::NoStanding`] when the economy is frozen to the caller, the
/// contract is unviewable, `party` is not a party, or the wiring never named it;
/// otherwise everything `accept_core` refuses.
pub fn accept_contract_as(
    ctx: &mut Ctx<'_>,
    id: ContractId,
    party: &PrincipalId,
) -> Result<AcceptOutcome, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    if !crate::module::party_cap(ctx.w, party, crate::contract::PartyCap::Accept) {
        return Err(ContractError::NoStanding);
    }
    let c = live_contract(ctx, id).ok_or(ContractError::NoStanding)?;
    if !c.consent.parties.contains(party) {
        return Err(ContractError::NoStanding);
    }
    accept_core_as(ctx, c, party.clone(), party.clone())
}

// ---- doc 48 cut EX.1a: standing acceptance (Q-48-50) ------------------------

/// What one standing acceptance did (doc 48 cut EX.1a).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct StandingAccepted {
    /// The acceptance itself, exactly as [`accept_contract`] reports one.
    pub outcome: AcceptOutcome,
    /// The hold placed again for what the backing hold still reserves (a bid's
    /// remaining intake), when the call named one and anything remains.
    pub remainder: Option<HoldId>,
}

/// **Accept a contract under a party's standing acceptance** (doc 48 Q-48-50, cut
/// EX.1a): a player's listing or bid is their acceptance, in advance, of any sale within
/// its own terms, so the sale settles while they are away.
///
/// Bounded the way [`accept_contract_as`] is, and narrower:
///
/// - the composition-frozen [`crate::StandingAcceptance`] seam must say yes for **this**
///   contract, **this** party and **this** backing hold. It is asked nothing else, and an
///   unwired seam refuses every call;
/// - `party` must already be a party and not the issuer (the issuer accepts in its own
///   verb); this creates no party and no term;
/// - the party is held to §9's per-party cap, as the retrieval join is;
/// - the acceptance runs the same `accept_core` the command runs, and the escrow plan's
///   actor is `party`, so the hold posts under the party's **own** debit authority and
///   refuses on `InsufficientAvailable`;
/// - with `against`, the party's one consideration is drawn from that hold: it must be
///   the party's own `Held` reservation (placed by the party, not an escrow, not an
///   engine-owned namespace) on the consideration's own account, covering it. The one
///   escrow plan releases the hold, places the escrow, and places the remainder again,
///   so the money is reserved throughout, once.
///
/// # Errors
///
/// [`ContractError::NoStanding`] when the economy has no such live contract, `party` is
/// not a non-issuer party, the seam is unwired or says no, or `against` is not a hold
/// the party's consideration may be drawn from; [`ContractError::TooLarge`] at the party
/// cap; otherwise everything `accept_core` refuses.
pub fn accept_contract_standing(
    ctx: &mut Ctx<'_>,
    id: ContractId,
    party: &PrincipalId,
    against: Option<HoldId>,
) -> Result<StandingAccepted, ContractError> {
    let Some(store) = ctx.w.module_state::<EconomyStore>() else {
        return Err(ContractError::Infeasible("the economy is frozen"));
    };
    if store.is_frozen() {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    let seam = store
        .standing_acceptance()
        .ok_or(ContractError::NoStanding)?;
    if matches!(party, PrincipalId::System(_)) {
        return Err(ContractError::NoStanding);
    }
    let c = live_contract(ctx, id).ok_or(ContractError::NoStanding)?;
    if !c.consent.parties.contains(party) || principal_key(&c.issuer) == principal_key(party) {
        return Err(ContractError::NoStanding);
    }
    if !seam.stands(ctx.w, &c, party, against) {
        return Err(ContractError::NoStanding);
    }
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_some_and(|store| party_at_cap(store, party))
    {
        return Err(ContractError::TooLarge(PARTY_CAP_REFUSAL));
    }
    let backing = match against {
        None => None,
        Some(hold) => Some(standing_backing(ctx.w, hold, party)?),
    };
    accept_core_backed(ctx, c, party.clone(), party.clone(), backing.as_ref())
        .map(|(outcome, remainder)| StandingAccepted { outcome, remainder })
}

/// The hold a standing acceptance draws from (doc 48 cut EX.1a): live, placed by the
/// party itself, and a reservation no engine owns — never another contract's escrow.
/// Whether it covers the consideration is `backed_ops`' check, inside the accept.
fn standing_backing(
    w: &World,
    hold: HoldId,
    party: &PrincipalId,
) -> Result<crate::record::Hold, ContractError> {
    let found = w
        .module_state::<EconomyStore>()
        .and_then(|store| store.snapshot().hold(hold).cloned())
        .ok_or(ContractError::NoStanding)?;
    let own = found.status.is_held()
        && principal_key(&found.placed_by) == principal_key(party)
        && matches!(found.purpose, HoldPurpose::Reservation { .. })
        && !api::is_engine_owned_reservation(&found.purpose);
    if !own {
        return Err(ContractError::NoStanding);
    }
    Ok(found)
}

/// **Deliver the goods leg of a contract that has already settled** (E6c B6) — the
/// seventh programmatic seam, game-neutral, and the reason it exists is arithmetic:
/// an [`EconomicContract`] holds **one instrument** (`check_structure`'s
/// `InstrumentMismatch`; there is no implicit exchange in this economy), so a
/// purchase paid in currency cannot also pay out a commodity or an entitlement.
/// Those move as a second, ordinary journal post afterwards — and until now no
/// caller could make one, because the debit is the **seller's** and every command's
/// actor is `PrincipalId::Object(ctx.actor)`.
///
/// It is bounded exactly as [`accept_contract_as`] is, by the same wiring-frozen
/// table and two facts about the contract:
///
/// 1. `from`'s owner holds [`crate::contract::PartyCap::Accept`] — a composition-named vendor
///    organization, never something a command, a document or a grant can add to;
/// 2. that owner is a **party to `contract`**, so a vendor can only ever deliver
///    against a deal it actually made;
/// 3. `contract` is `Settled`, so the goods move only after the money did.
///
/// It confers **no money authority whatever**: the plan's actor is the seller, so
/// the debit posts under that account's own authority (`WorldAuth`'s organization
/// arm, over its own live compartment), its `ApprovalRule` still binds, and a seller
/// with no stock is refused exactly as one with no money is. The key is
/// `contract.deliver/{contract}`, so a re-entered observer delivers **once**.
///
/// # Errors
///
/// [`ContractError::NoStanding`] when the economy is frozen, the contract is
/// unviewable or unsettled, the wiring never named the seller, or the seller is not a
/// party; [`ContractError::Refused`] carrying the economy's own refusal otherwise.
pub fn deliver_settled(
    ctx: &mut Ctx<'_>,
    contract: ContractId,
    from: AccountId,
    to: AccountId,
    amount: Amount,
) -> Result<PostOutcome, ContractError> {
    if amount.minor() <= 0 {
        return Err(ContractError::Infeasible(
            "a delivery moves a positive amount",
        ));
    }
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    let (seller, settled) = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(ContractError::NoStanding)?;
        let snap = store.snapshot();
        let account = snap.account(from).ok_or(ContractError::NoStanding)?;
        let c = snap.contract(contract).ok_or(ContractError::NoStanding)?;
        (
            account.owner.clone(),
            c.consent.managed.is_none()
                && matches!(c.state, ContractState::Settled { .. })
                && c.consent.parties.contains(&account.owner),
        )
    };
    if !settled {
        return Err(ContractError::NoStanding);
    }
    if !crate::module::party_cap(ctx.w, &seller, crate::contract::PartyCap::Accept) {
        return Err(ContractError::NoStanding);
    }
    let plan = EconomyPlan::new(
        crate::record::IdempotencyKey::new(
            SmolStr::new_static("contract.deliver"),
            SmolStr::new(contract.0.to_string()),
        ),
        seller,
        crate::record::EconomicCause::Internal {
            kind: SmolStr::new_static("contract.deliver"),
            id: contract.0,
        },
        vec![
            crate::plan::RequestedLine {
                account: from,
                delta: Amount::from_minor(-amount.minor()),
                memo: SmolStr::new_static("delivery"),
            },
            crate::plan::RequestedLine {
                account: to,
                delta: amount,
                memo: SmolStr::new_static("delivery"),
            },
        ],
    );
    api::post(ctx, &plan).map_err(ContractError::Refused)
}

/// **Amend an offered contract** on behalf of its issuer (E6a step 1): S1's rules —
/// the author's own acceptance and escrow stand, every other acceptance is voided
/// and refunded — then the roster and the outcome table are rewritten, and the
/// surface is re-offered in the same call when `reoffer` says so. `+run/crew accept`
/// is the first caller: with only the payer accepted, the crew is added and every
/// row rewritten to their accounts without the escrow moving.
///
/// # Errors
///
/// Everything is refused **before anything posts** (E6a step 1 verify fold, R1):
/// [`ContractError::NoStanding`] (no such contract, unviewable, or not the issuer),
/// everything `amend_core` refuses, [`ContractError::SystemParty`],
/// [`ContractError::TooLarge`] for the party cap, [`ContractError::Infeasible`] for a
/// duplicate party, and — when `reoffer` is set — every refusal `check_offer`
/// gives. An `Err` therefore means **nothing changed at all**.
///
/// A re-offer that is refused *after* the amendment lands is not an error: it comes
/// back as [`AmendReoffer::NotReoffered`], with the amendment standing as an
/// amendable `Draft` (retry, or cancel — M10, and the sweep expires an escrowed draft
/// on its deadline or the draft TTL).
pub fn amend_contract(
    ctx: &mut Ctx<'_>,
    id: ContractId,
    amend: ContractAmendment,
) -> Result<AmendReoffer, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    if !may_view_contract(ctx.w, ctx.actor, id) {
        return Err(ContractError::NoStanding);
    }
    let c = live_contract(ctx, id).ok_or(ContractError::NoStanding)?;
    if !is_issuer(ctx, &c) {
        return Err(ContractError::NoStanding);
    }
    let author = amend_author(ctx, &c);
    let now = ctx.w.now();
    // ---- R1: every fallible step, BEFORE the refund posts ----
    //
    // `amend_core` posts the A′ refund through `post_with_companions`, and four
    // fallible steps used to follow it: the `System` party test, the duplicate-party
    // test, the party cap, and `check_offer`'s whole battery. Every economy write is
    // `Deferred::Persist`, and dispatch truncates a failed handler's deferred queue —
    // so any one of those refusals threw away the journal chunk, the hold and account
    // projections and the contract doc, while RAM had already released the escrow and
    // moved the contract to `Draft`. After a reboot the escrow was back and the
    // contract was `Offered` again: RAM and disk disagreeing about money.
    //
    // The fix is order, not rescue. Build exactly the surface the amendment would
    // produce — the same pure `amended_draft` the core uses, plus this amendment's own
    // edits — and run every check against it here. Past this point nothing between the
    // post and the return can refuse.
    let probe = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(ContractError::Infeasible("no economy"))?;
        let snap = store.snapshot();
        let refund = if c
            .acceptances
            .iter()
            .any(|a| principal_key(&a.party) != principal_key(&author))
        {
            Some(crate::contract::refund_plan_except(&c, snap, &author)?)
        } else {
            None
        };
        let (draft, _) = amended_draft(&c, snap, &author, refund.as_ref(), now);
        draft
    };
    let mut probe = apply_amendment(probe, &amend)?;
    let attachment = scoped::prepare_attachment(ctx, &probe)?;
    attachment.apply(&mut probe)?;
    if amend.reoffer {
        check_offer(ctx, &probe)?;
    }
    // ---- the amendment itself ----
    let outcome = amend_core(ctx, c, &author)?;
    let back = live_contract(ctx, id).ok_or(ContractError::NoStanding)?;
    // The edits were validated against an identical projection above, so this cannot
    // refuse; if a future edit makes it possible, the amendment still stands and the
    // caller is told which step did not run — never an `Err` over a landed post.
    let mut back = match apply_amendment(back, &amend) {
        Ok(back) => back,
        Err(e) => return Ok(AmendReoffer::NotReoffered(outcome, e)),
    };
    // Same synchronous handler: only our own refund has run since preflight.
    // Rebind the exact prepared surface, never re-authorize after money moved.
    if let Err(e) = attachment.apply(&mut back) {
        ctx.gate_on_durable_ack();
        return Ok(AmendReoffer::NotReoffered(outcome, e));
    }
    back.revision = back.revision.saturating_add(1);
    match api::prepare_contract_write_authorized(ctx, back.clone(), &attachment) {
        Ok(write) => api::install_contract_write(ctx, write),
        Err(error) => {
            ctx.gate_on_durable_ack();
            return Ok(AmendReoffer::NotReoffered(
                outcome,
                ContractError::Refused(error),
            ));
        }
    }
    if amend.reoffer {
        // Re-checked live: the projection was built before the refund posted, and
        // releasing escrow is exactly the kind of change `check_offer` reads.
        if let Err(e) = check_offer_structure(ctx, &back) {
            ctx.gate_on_durable_ack();
            return Ok(AmendReoffer::NotReoffered(outcome, e));
        }
        if let Err(error) = freeze_and_offer_authorized(ctx, back, &attachment) {
            ctx.gate_on_durable_ack();
            return Ok(AmendReoffer::NotReoffered(
                outcome,
                ContractError::Refused(error),
            ));
        }
    }
    ctx.gate_on_durable_ack();
    Ok(AmendReoffer::Amended(outcome))
}

/// **Cancel a contract the actor issues** on behalf of a ruleset (E6a) — the fourth
/// programmatic seam, and `@contract/cancel` without the command.
///
/// It exists because the other three make cancellation *reachable*: `+run/post`
/// offers and then accepts, and a refused accept must leave no unfunded `Offered`
/// contract standing against the issuer's cap (M17); `+run/withdraw` is the payer
/// taking a listing down. A ruleset that had to type `@contract/cancel` would be
/// dispatching a command from inside a handler, re-running its per-invocation gates
/// against an actor who has already passed them.
///
/// Only a `Draft` or `Offered` contract: a live agreement is not one party's to tear
/// up, and the routes for that stay the dispute, the deadline, and staff.
///
/// Returns whether the contract actually **reached a terminal state**. `Ok(false)`
/// means the refund was refused — the contract stays in force with its escrow
/// reserved while the sweep retries, and staff have been paged — which is exactly
/// what `@contract/cancel` reports, and the caller must not treat it as done.
///
/// # Errors
///
/// [`ContractError::NoStanding`] (no such contract, unviewable, or not the issuer),
/// [`ContractError::State`] (live, disputed or already finished),
/// [`ContractError::Infeasible`] (a frozen economy).
pub fn cancel_contract(ctx: &mut Ctx<'_>, id: ContractId) -> Result<bool, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    if !may_view_contract(ctx.w, ctx.actor, id) {
        return Err(ContractError::NoStanding);
    }
    let c = live_contract(ctx, id).ok_or(ContractError::NoStanding)?;
    if !is_issuer(ctx, &c) {
        return Err(ContractError::NoStanding);
    }
    // `@contract/cancel`'s rule, plus **A′'s other face** (S1 deviation 2): a live
    // contract with no deliverables that nobody but its own author has accepted. A
    // one-party contract activates at its author's accept, so that is exactly the
    // shape a run board's `Listed` entry has — the payer's escrow standing with no
    // counterparty consented to anything. "A live agreement is not one party's to
    // tear up" is a rule about *other people's* consent; where there is none to tear
    // up, `+run/withdraw` is the payer taking back their own money.
    let author = amend_author(ctx, &c);
    let key = principal_key(&author);
    let author_only_live = matches!(
        c.state,
        ContractState::Active | ContractState::ReadyToSettle
    ) && c.consent.terms.deliverables.is_empty()
        && c.acceptances.iter().all(|a| principal_key(&a.party) == key);
    match c.state {
        ContractState::Draft | ContractState::Offered => {}
        _ if author_only_live => {}
        ContractState::Active
        | ContractState::ReadyToSettle
        | ContractState::Disputed
        | ContractState::Settled { .. }
        | ContractState::Cancelled
        | ContractState::Expired => return Err(ContractError::State(id)),
    }
    unwind(ctx, id, ContractState::Cancelled);
    let done = live_contract(ctx, id).is_some_and(|c| c.state.is_terminal());
    if done {
        prune_excess_cancelled_drafts(ctx, id);
    }
    ctx.gate_on_durable_ack();
    Ok(done)
}

/// Apply one [`ContractAmendment`]'s edits to a surface — pure and fallible, so the
/// seam can run it against a projection before anything posts (R1).
fn apply_amendment(
    mut c: EconomicContract,
    amend: &ContractAmendment,
) -> Result<EconomicContract, ContractError> {
    for p in &amend.add_parties {
        // M4/D-E6-4: nobody acts for a `System` principal, so one named as a party is
        // an offer that can never be accepted and a faucet that could never be
        // controlled.
        if matches!(p, PrincipalId::System(_)) {
            return Err(ContractError::SystemParty);
        }
        if c.consent
            .parties
            .iter()
            .any(|q| principal_key(q) == principal_key(p))
        {
            return Err(ContractError::Infeasible("a party is named twice"));
        }
        if c.consent.parties.len() >= MAX_PARTIES {
            return Err(ContractError::TooLarge("too many parties"));
        }
        c.consent.parties.push(p.clone());
    }
    if let Some(outcomes) = &amend.outcomes {
        c.consent.terms.outcomes = outcomes.clone();
    }
    if let Some(on_expiry) = amend.on_expiry {
        c.consent.terms.on_expiry = on_expiry;
    }
    // A `Draft` is re-hashed on every write; the author's acceptance is re-stamped
    // by the re-offer.
    c.consent_hash = consent_hash(&c.issuer, &c.consent);
    c.satisfied.resize(c.consent.conditions.len(), None);
    Ok(c)
}

// ---- the notice class and the hiding helpers, exported (E6a step 1, E5b-D36/D37) --

/// **The notice a contract shows to somebody outside its terms** (E4b2's audience
/// class, `ShowClass::Notice`): its name, its state (a settlement's transaction id
/// withheld), its window, the *kinds* of condition it settles on, its visibility,
/// and the issuer only when the surface says `announce=yes` — never a party, an
/// amount, an account, a hold or a role.
///
/// Exported for the run board (08f §3.4 `+run/show`) and every later notice surface,
/// so a ruleset renders the notice the economy renders and never makes a third
/// copy of the rule (E5b-D36/D37).
#[must_use]
pub fn contract_notice(ctx: &Ctx<'_>, c: &EconomicContract) -> Vec<String> {
    notice_lines(ctx, c)
}

/// Render a [`ContractError`] about an existing contract for a person, behind the
/// existence-hiding rule — exactly what `@contract/*` shows (E4b2 verify fold, A2;
/// E6a step 1's `NoStanding` and `SystemParty` included). For a ruleset that calls
/// [`accept_contract`] or [`amend_contract`] and has to answer its actor.
#[must_use]
pub fn refuse_contract(ctx: &mut Ctx<'_>, c: &EconomicContract, e: &ContractError) -> CmdError {
    contract_refusal(ctx, c, e)
}

/// Render a [`ContractError`] for a person when there is **no contract yet** — a
/// refused [`offer_contract`] — against the resources the caller's spec named
/// (`named`: every account, vault and asset it mentioned), behind the same
/// existence-hiding rule. A `NoStanding` renders as the nonexistent-contract text, a
/// `SystemParty` as the account's, and anything naming a resource the actor may not
/// view as that resource's "No such …".
#[must_use]
pub fn refuse_contract_offer(
    ctx: &mut Ctx<'_>,
    e: &ContractError,
    named: impl IntoIterator<Item = NamedResource>,
) -> CmdError {
    match e {
        ContractError::NoStanding => return CmdError::msg(NO_SUCH),
        ContractError::SystemParty => return CmdError::msg("No such account."),
        _ => {}
    }
    let own = e.named_resources();
    let also: Vec<NamedResource> = if e.concerns_named_subjects() {
        named.into_iter().collect()
    } else {
        Vec::new()
    };
    let mut hidden: Option<String> = None;
    for r in own.iter().chain(also.iter()) {
        if let Some(text) = crate::commands::hidden_text(ctx, *r) {
            hidden = Some(text.to_string());
            break;
        }
    }
    crate::commands::note_refusal(ctx, hidden.is_some());
    CmdError::msg(hidden.unwrap_or_else(|| e.to_string()))
}

// ---- W-clock / Q-F3 / P-4: real-time contest/contract deadline freeze & unfreeze --

/// Pause active real-time (`RealUtc`) contract and salvage contest windows at
/// `frozen_real_unix`, recording their remaining duration so server-unavailable
/// time cannot consume a real-time window (`W-clock` / `Q-F3` / `P-4`).
pub fn pause_real_time_deadlines(ctx: &mut Ctx<'_>, frozen_real_unix: i64) -> usize {
    let candidates: Vec<EconomicContract> = {
        let Some(store) = ctx.w.module_state::<EconomyStore>() else {
            return 0;
        };
        store
            .snapshot()
            .contracts()
            .filter(|c| {
                !c.state.is_terminal()
                    && c.consent.managed.is_none()
                    && c.has_real_time_window()
                    && c.paused_real_remaining_secs.is_none()
            })
            .cloned()
            .collect()
    };
    let mut paused = 0usize;
    for mut c in candidates {
        let Some(end) = c.effective_real_window_end() else {
            continue;
        };
        let rem = end.saturating_sub(frozen_real_unix);
        if rem <= 0 {
            continue;
        }
        c.paused_real_remaining_secs = Some(rem);
        if let Err(error) = save(ctx, c) {
            report_contract_write_refusal(ctx, &error);
            continue;
        }
        paused = paused.saturating_add(1);
    }
    paused
}

/// Resume paused real-time (`RealUtc`) contract and salvage contest windows by
/// excluding `unavailable_secs` (outage + recovery countdown or deliberate
/// freeze duration) and publishing the adjusted deadline to parties and
/// audience members (`W-clock` / `Q-F3` / `P-4`).
pub fn resume_real_time_deadlines(ctx: &mut Ctx<'_>, unavailable_secs: i64) -> usize {
    let ext = unavailable_secs.max(0);
    let frozen_at = ctx.w.now().saturating_sub(ext);
    let candidates: Vec<EconomicContract> = {
        let Some(store) = ctx.w.module_state::<EconomyStore>() else {
            return 0;
        };
        store
            .snapshot()
            .contracts()
            .filter(|c| {
                !c.state.is_terminal()
                    && c.consent.managed.is_none()
                    && (c.has_real_time_window() || c.paused_real_remaining_secs.is_some())
            })
            .cloned()
            .collect()
    };
    let mut adjusted = 0usize;
    for mut c in candidates {
        let active_at_freeze = c.paused_real_remaining_secs.is_some_and(|rem| rem > 0)
            || (c.paused_real_remaining_secs.is_none()
                && c.effective_real_window_end()
                    .is_some_and(|end| end > frozen_at));
        if !active_at_freeze && c.paused_real_remaining_secs.is_none() {
            continue;
        }
        c.paused_real_remaining_secs = None;
        if active_at_freeze && ext > 0 {
            c.real_deadline_extension_secs = c.real_deadline_extension_secs.saturating_add(ext);
        }
        let updated = c.clone();
        if let Err(error) = save(ctx, c) {
            report_contract_write_refusal(ctx, &error);
            continue;
        }
        if active_at_freeze
            && ext > 0
            && let Some(new_end) = updated.effective_real_window_end()
        {
            let msg = format!(
                "Contract #{} \"{}\" real-time deadline adjusted (+{}s excluded for world clock \
                 freeze/outage): window now closes at {} on RealUtc.",
                updated.id, updated.name, ext, new_end
            );
            notify_deadline_adjusted(ctx, &updated, &msg);
            adjusted = adjusted.saturating_add(1);
        }
    }
    adjusted
}

fn notify_deadline_adjusted(ctx: &mut Ctx<'_>, c: &EconomicContract, msg: &str) {
    let mut recipients: Vec<PrincipalId> = Vec::new();
    recipients.push(c.issuer.clone());
    recipients.extend(c.consent.parties.iter().cloned());
    recipients.extend(c.consent.visibility.members().iter().cloned());
    if let Some(AttestorSet::Party(p)) = &c.consent.adjudicator {
        recipients.push(p.clone());
    }
    let mut told_objs: Vec<ObjId> = Vec::new();
    for p in &recipients {
        if let PrincipalId::Object(o) = p {
            if told_objs.contains(o) {
                continue;
            }
            told_objs.push(*o);
        }
        notify(ctx, p, msg);
    }
}

pub(crate) fn on_world_clock_frozen(ctx: &mut Ctx<'_>, ev: &mush_core::WorldEvent) {
    if let mush_core::WorldEvent::WorldClockFrozen { real_unix, .. } = ev {
        let _ = pause_real_time_deadlines(ctx, *real_unix);
    }
}

pub(crate) fn on_world_clock_resumed(ctx: &mut Ctx<'_>, ev: &mush_core::WorldEvent) {
    if let mush_core::WorldEvent::WorldClockResumed {
        unavailable_secs, ..
    } = ev
    {
        let _ = resume_real_time_deadlines(ctx, *unavailable_secs);
    }
}

// ---- the salvage claim (doc 36 cut GC.6; Q-36-24, Q-36-27) -------------------------

/// **Doc 36a P0-2**: the line every player `@contract` switch answers on a salvage claim:
/// `{id}`.
pub const SALVAGE_CLAIM_LOCKED: &str = "Contract #{id} is a salvage claim: the registry settles it when its contest window runs, and +salvage/contest is the only answer to it.";

/// The most real seconds a salvage claim's contest window may run (a year). The host counts
/// the window in IC days (doc 41: any wait on a player's response is at least 28 IC days) and
/// files it in real seconds at the world's rate, so a slow world runs a long real window; a
/// host's test knob compresses it, and nothing may stretch it past this.
pub const MAX_SALVAGE_CLAIM_WINDOW_SECS: i64 = 365 * 24 * 3_600;

/// A salvage claim's contest window, real seconds (doc 27 Q-S15, doc 36 Q-36-24: 48 real
/// hours).
pub const SALVAGE_CLAIM_WINDOW_SECS: i64 = 48 * 3_600;

/// The idempotency kind a salvage award posts under (`salvage.award/<contract>`).
const SALVAGE_AWARD_KIND: &str = "salvage.award";

/// Everything [`file_salvage_claim`] needs (doc 36 cut GC.6, Q-36-24). Deliberately **not**
/// an [`EconomicContract`]: the id, the consent hash, the acceptance and the state are the
/// economy's to fill in.
#[derive(Clone, Debug)]
pub struct SalvageClaimSpec {
    /// A short human label for `@contract/show`.
    pub name: SmolStr,
    /// The claimant: the custodian who recovered the hull. The contract's issuer and its one
    /// party.
    pub claimant: ObjId,
    /// The hull claimed. It must carry a live title record.
    pub hull: ObjId,
    /// Who is told and may view it besides the claimant: the title holder and, on owned
    /// ground, the landholder (Q-36-25). At most [`MAX_AUDIENCE`].
    pub audience: Vec<PrincipalId>,
    /// The contest window, real seconds (`1..=`[`MAX_SALVAGE_CLAIM_WINDOW_SECS`]).
    pub window_secs: i64,
    /// An account the claimant holds, which fixes the contract's one instrument (nothing is
    /// escrowed; `check_offerable` still proves it resolves).
    pub remainder_to: AccountId,
}

/// **Whether `c` is a salvage claim**, and on which hull (doc 36 cut GC.6): issued by one
/// character who is its only party, escrowing and delivering nothing, with exactly the two
/// conditions [`file_salvage_claim`] writes — a staff attestation nobody gives (so the
/// sweep never settles it on its own) and the claimant holding the hull's title — and a
/// `RealUtc` deadline: the contest window, which the world clock's outages pause.
#[must_use]
pub fn salvage_claim_hull(c: &EconomicContract) -> Option<ObjId> {
    let PrincipalId::Object(claimant) = &c.issuer else {
        return None;
    };
    let consent = &c.consent;
    let [party] = consent.parties.as_slice() else {
        return None;
    };
    if consent.managed.is_some()
        || principal_key(party) != principal_key(&c.issuer)
        || !consent.terms.consideration.is_empty()
        || !consent.terms.deliverables.is_empty()
        || !consent.terms.outcomes.is_empty()
        || consent
            .deadline
            .is_none_or(|d| d.clock != EconomicClock::RealUtc)
    {
        return None;
    }
    match consent.conditions.as_slice() {
        [
            TypedCondition::Attestation {
                by: AttestorSet::Staff,
            },
            TypedCondition::TitleHeld {
                object,
                by: PrincipalId::Object(by),
            },
        ] if by == claimant => Some(*object),
        _ => None,
    }
}

/// The salvage claim `id`, when it is one `claimant` filed on `hull`.
fn salvage_claim_of(
    ctx: &Ctx<'_>,
    id: ContractId,
    claimant: ObjId,
    hull: ObjId,
) -> Option<EconomicContract> {
    live_contract(ctx, id).filter(|c| {
        c.issuer == PrincipalId::Object(claimant) && salvage_claim_hull(c) == Some(hull)
    })
}

/// **The live salvage claim `claimant` holds on `hull`**, if any: the one a second filing
/// reuses, so a refused landing never leaves two windows on one hull.
#[must_use]
pub fn live_salvage_claim(w: &World, claimant: ObjId, hull: ObjId) -> Option<ContractId> {
    w.module_state::<EconomyStore>()?
        .snapshot()
        .contracts()
        .find(|c| {
            !c.state.is_terminal()
                && c.issuer == PrincipalId::Object(claimant)
                && salvage_claim_hull(c) == Some(hull)
        })
        .map(|c| c.id)
}

/// **File a salvage claim** on behalf of the module that holds the hull's custody (doc 36
/// cut GC.6; Q-36-24, Q-36-25).
///
/// A claim is the claimant's own act, recorded at the site's port registry: one `Active`
/// contract whose only party is the claimant (accepted at filing), with a `RealUtc`
/// deadline `window_secs` from now — the contest window. The world clock's outages pause it
/// through [`pause_real_time_deadlines`] and extend it through
/// [`resume_real_time_deadlines`], like every real-time window. It escrows nothing and moves
/// nothing: at the deadline the sweep expires it, and the host adjudicates (an uncontested
/// claim's title moves by [`award_salvage_title`]; a vacated one is closed by
/// [`close_salvage_claim`]). The audience — the title holder and the landholder — may view
/// it; it is never `Public` (doc 27 Q-S4: no broadcasts).
///
/// A live claim the claimant already holds on the hull is answered instead of a second one.
///
/// # Errors
///
/// [`ContractError::Infeasible`] for a frozen economy, a window out of bounds, or a hull with
/// no live title record ([`ContractError::NoSuchAsset`]); every structural refusal; and
/// [`ContractError::TooLarge`] for the allocator. Nothing is written on any error path.
pub fn file_salvage_claim(
    ctx: &mut Ctx<'_>,
    spec: SalvageClaimSpec,
) -> Result<ContractId, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    if spec.window_secs <= 0 || spec.window_secs > MAX_SALVAGE_CLAIM_WINDOW_SECS {
        return Err(ContractError::Infeasible(
            "the contest window is out of bounds",
        ));
    }
    if spec.name.is_empty() || spec.name.len() > MAX_CONTRACT_NAME_BYTES {
        return Err(ContractError::TooLarge("the name is empty or too long"));
    }
    if spec.audience.len() > MAX_AUDIENCE {
        return Err(ContractError::TooLarge("the audience is too large"));
    }
    if let Some(id) = live_salvage_claim(ctx.w, spec.claimant, spec.hull) {
        return Ok(id);
    }
    let titled = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|store| store.snapshot().asset(spec.hull))
        .is_some_and(|asset| {
            matches!(
                asset.lifecycle,
                crate::record::AssetLifecycle::Active | crate::record::AssetLifecycle::Abandoned
            )
        });
    if !titled {
        return Err(ContractError::NoSuchAsset(spec.hull));
    }
    let claimant = PrincipalId::Object(spec.claimant);
    let now = ctx.w.now();
    let mut audience: Vec<PrincipalId> = Vec::new();
    for member in spec.audience {
        if principal_key(&member) != principal_key(&claimant)
            && !audience
                .iter()
                .any(|m| principal_key(m) == principal_key(&member))
        {
            audience.push(member);
        }
    }
    let consent = ConsentSurface {
        fact_consent: None,
        managed: None,
        parties: vec![claimant.clone()],
        terms: ContractTerms {
            consideration: Vec::new(),
            deliverables: Vec::new(),
            split: Vec::new(),
            remainder_to: spec.remainder_to,
            on_expiry: Expiry::Refund,
            outcomes: Vec::new(),
        },
        conditions: vec![
            TypedCondition::Attestation {
                by: AttestorSet::Staff,
            },
            TypedCondition::TitleHeld {
                object: spec.hull,
                by: claimant.clone(),
            },
        ],
        deadline: Some(EconomicDeadline {
            clock: EconomicClock::RealUtc,
            at: now.saturating_add(spec.window_secs),
        }),
        visibility: if audience.is_empty() {
            EconomicVisibility::Parties
        } else {
            EconomicVisibility::Audience {
                members: audience,
                announce_issuer: true,
            }
        },
        scope: None,
        adjudicator: None,
        evidence: Vec::new(),
    };
    let mut c = EconomicContract {
        id: ContractId(0),
        issuer: claimant.clone(),
        name: spec.name,
        consent_hash: [0u8; 32],
        consent,
        acceptances: Vec::new(),
        satisfied: vec![None, None],
        escrow: Vec::new(),
        state: ContractState::Active,
        settle_attempts: 0,
        created_at: now,
        amendments: 0,
        generation_started_at: now,
        disputed_at: None,
        canon_published: None,
        roster_locked: true,
        deposits: Vec::new(),
        agreements: Vec::new(),
        pending: None,
        roles: ContractRoles {
            author: Some(claimant.clone()),
            ..ContractRoles::default()
        },
        revision: 1,
        real_deadline_extension_secs: 0,
        paused_real_remaining_secs: None,
    };
    {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(ContractError::Infeasible("no economy"))?;
        let outcomes = store.canon_outcome_kinds();
        crate::contract::check_structure(&c, &outcomes)?;
        check_offerable(&c, store.snapshot())?;
    }
    let id = {
        let store = ctx
            .w
            .module_state_mut::<EconomyStore>()
            .ok_or(ContractError::Infeasible("no economy"))?;
        store.alloc_contract().ok_or(ContractError::TooLarge(
            "the contract-id allocator is exhausted",
        ))?
    };
    c.id = id;
    c.consent_hash = consent_hash(&c.issuer, &c.consent);
    c.acceptances.push(Acceptance {
        party: claimant,
        at: now,
        consent_hash: c.consent_hash,
    });
    if let Some(store) = ctx.w.module_state_mut::<EconomyStore>() {
        store.snapshot.mark_filed_salvage_claim(id);
    }
    if let Err(err) = api::put_contract(ctx, c) {
        if let Some(store) = ctx.w.module_state_mut::<EconomyStore>() {
            store.snapshot.unmark_filed_salvage_claim(id);
        }
        return Err(ContractError::Refused(err));
    }
    let meta = ctx
        .w
        .module_state::<EconomyStore>()
        .map(EconomyStore::meta_doc);
    if let Some(meta) = meta {
        api::persist_meta(ctx.out, meta);
    }
    Ok(id)
}

/// The effective end of salvage claim `id`'s contest window, real seconds, and whether a
/// world-clock outage holds it paused now. `None` when `id` is not a salvage claim.
#[must_use]
pub fn salvage_claim_window(w: &World, id: ContractId) -> Option<(i64, bool)> {
    let store = w.module_state::<EconomyStore>()?;
    let c = store.snapshot().contract(id)?;
    salvage_claim_hull(c)?;
    let end = c.effective_real_window_end()?;
    Some((end, c.paused_real_remaining_secs.is_some_and(|rem| rem > 0)))
}

/// **Close a salvage claim** whose host vacated it (doc 36 cut GC.6, Q-36-27): the ordinary
/// cancellation, through the ordinary machinery — the claim escrows nothing, so the unwind's
/// plan is empty and the state write is the whole of it. Answers whether the claim is
/// terminal afterwards; a claim already terminal writes nothing.
///
/// # Errors
///
/// [`ContractError::Infeasible`] when `id` is not a salvage claim `claimant` filed on
/// `hull`, or the economy is frozen.
pub fn close_salvage_claim(
    ctx: &mut Ctx<'_>,
    id: ContractId,
    claimant: ObjId,
    hull: ObjId,
) -> Result<bool, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    let c = salvage_claim_of(ctx, id, claimant, hull)
        .ok_or(ContractError::Infeasible("no such salvage claim"))?;
    if c.state.is_terminal() {
        return Ok(true);
    }
    unwind(ctx, id, ContractState::Cancelled);
    Ok(live_contract(ctx, id).is_some_and(|c| c.state.is_terminal()))
}

/// **The one authority a salvage award posts under** (doc 36 cut GC.6): exactly one
/// `TransferTitle` of the claim's hull to its claimant, by the registered issuer. No money,
/// no other asset, no other destination.
struct SalvageAwardAuth {
    issuer: PrincipalId,
    hull: ObjId,
    to: PrincipalId,
}

impl crate::engine::AuthEval for SalvageAwardAuth {
    /// No money authority whatsoever: an award moves a title, never value.
    fn authorize(
        &self,
        _actor: &PrincipalId,
        _account: &crate::record::Account,
        _delta: Amount,
    ) -> bool {
        false
    }
    fn authorize_asset(
        &self,
        actor: &PrincipalId,
        asset: Option<&crate::record::EconomicAsset>,
        op: &crate::plan::AssetOp,
    ) -> bool {
        asset.is_some_and(|a| a.object == self.hull)
            && *actor == self.issuer
            && matches!(op, crate::plan::AssetOp::TransferTitle { object, to, to_scope: None }
                if *object == self.hull && *to == self.to)
    }
    fn authorize_title_receipt(
        &self,
        actor: &PrincipalId,
        to: &PrincipalId,
        to_scope: Option<OrgScopeId>,
    ) -> bool {
        *actor == self.issuer && *to == self.to && to_scope.is_none()
    }
}

/// **Award an uncontested salvage claim's title** (doc 36 cut GC.6; Q-36-27, doc 27 Q-S2,
/// Q-S15, Q-R1): the hull's title moves to the claimant through the economy's journal, as
/// one `TransferTitle` posted by `issuer` — a title issuer registered in composition
/// ([`crate::EconomyModule::with_title_issuers`]), the site's port registry — under an
/// authority that admits that one op and nothing else.
///
/// The claim must be one `claimant` filed on `hull`, and its contest window must have run
/// its course: the contract `Expired` (the sweep lapsed it at its effective deadline, which
/// the world clock's outages extend) or still live past that deadline and not paused. The
/// host has adjudicated it uncontested (or contested on no ground that vacates). Idempotent
/// under `salvage.award/<contract>`: a second call answers `AlreadyPosted`.
///
/// An encumbered title refuses (invariant 12), as any transfer does.
///
/// # Errors
///
/// [`EconomyError::Unauthorized`] for an unregistered issuer, a contract that is not that
/// salvage claim, or an organization's hull under a live lease or charter (doc 41 Q-41-22);
/// [`EconomyError::RetryShortly`] while the window is still open (or paused, or the claim was
/// cancelled: never awarded); every posting error, among them [`EconomyError::NoSuchAsset`]
/// for a hull with no title.
pub fn award_salvage_title(
    ctx: &mut Ctx<'_>,
    id: ContractId,
    claimant: ObjId,
    hull: ObjId,
    issuer: mush_org::SystemPrincipalId,
) -> Result<PostOutcome, EconomyError> {
    let registered = ctx
        .w
        .module_state::<EconomyStore>()
        .is_some_and(|s| s.is_title_issuer(&issuer));
    if !registered {
        return Err(EconomyError::Unauthorized);
    }
    let c = salvage_claim_of(ctx, id, claimant, hull).ok_or(EconomyError::Unauthorized)?;
    // Doc 36a P0-3 (doc 36 Q-36-29), narrowed by doc 41 cut RS.3 (Q-41-22): an organization's
    // hull under a live lease or charter is never awarded by salvage — the lease rule takes it
    // home — and the economy's own view of one is a `Lease` or `Collateral` claim on the title
    // (a rig lease the game keeps itself is the host's to refuse). An organization's hull with
    // no lessee — a house hull lost on a raid, a hull whose charter lapsed — is awardable.
    let leased_org_title = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|store| store.snapshot().asset(hull))
        .is_some_and(|asset| {
            matches!(asset.title_owner, PrincipalId::Organization(_))
                && (asset.assignment.is_some()
                    || asset.encumbrances.iter().any(|claim| {
                        matches!(
                            claim,
                            crate::record::Encumbrance::Lease { .. }
                                | crate::record::Encumbrance::Collateral { .. }
                        )
                    }))
        });
    if leased_org_title {
        return Err(EconomyError::Unauthorized);
    }
    let now = ctx.w.now();
    // Doc 36a P0-2: only a claim still in force (`Active`), or one the sweep lapsed at its
    // effective deadline (`Expired`), is awarded; a Draft, a disputed, a cancelled or a settled
    // claim never is.
    let run = match c.state {
        ContractState::Expired => true,
        ContractState::Active => {
            c.paused_real_remaining_secs.is_none_or(|rem| rem <= 0)
                && c.effective_real_window_end().is_some_and(|end| now >= end)
        }
        _ => false,
    };
    if !run {
        return Err(EconomyError::RetryShortly);
    }
    let to = PrincipalId::Object(claimant);
    let actor = PrincipalId::System(issuer);
    let mut plan = EconomyPlan::new(
        crate::record::IdempotencyKey::new(
            SmolStr::new_static(SALVAGE_AWARD_KIND),
            SmolStr::new(id.0.to_string()),
        ),
        actor.clone(),
        crate::record::EconomicCause::Internal {
            kind: SmolStr::new_static(SALVAGE_AWARD_KIND),
            id: id.0,
        },
        Vec::new(),
    );
    plan.asset_ops = vec![crate::plan::AssetOp::TransferTitle {
        object: hull,
        to: to.clone(),
        to_scope: None,
    }];
    plan.description = format!("salvage claim #{id} awards #{} to #{}", hull.0, claimant.0);
    let auth = SalvageAwardAuth {
        issuer: actor,
        hull,
        to,
    };
    api::post_with(ctx, &plan, PostAuth::Injected(&auth))
}

// ---- the retrieval contract (doc 41 cut RS.5; Q-41-8, Q-38-6) ----------------------------

/// Everything [`post_retrieval`] needs (doc 41 cut RS.5, Q-41-8). Like [`SalvageClaimSpec`],
/// deliberately **not** an [`EconomicContract`]: the id, the consent hash, the acceptances and
/// the state are the economy's to fill in.
#[derive(Clone, Debug)]
pub struct RetrievalSpec {
    /// A short human label for `@contract/show`.
    pub name: SmolStr,
    /// The poster, who pays: the contract's issuer and first party. The hull's title holder, or
    /// (doc 41's RS.9a follow-up) one who answers for it in the host's rules, named with
    /// [`RetrievalSpec::title_holder`].
    pub poster: PrincipalId,
    /// **Whose title the contract conditions on** when it is not the poster's (doc 41's RS.9a
    /// follow-up: a chartered hull's live tenant posts for the Trust that holds her). `None`: the
    /// poster's own.
    pub title_holder: Option<PrincipalId>,
    /// The poster's account the fee is escrowed from at posting.
    pub poster_account: AccountId,
    /// The hull to be retrieved: the poster must hold its title throughout.
    pub hull: ObjId,
    /// The fee, escrowed whole at posting and paid whole on delivery.
    pub fee: Amount,
    /// The delivery fact (the host's `tacsim.retrieval.delivered`): the one condition beside
    /// the title, answered by the host's provider once a handover act lands the hull at the
    /// destination.
    pub delivered: ExternalRef,
    /// The contract's one deadline, World IC seconds: the acceptance and performance windows'
    /// sum, which the host keeps on its own record (the deadline is hashed into the consent).
    pub deadline_ic: i64,
}

/// **A job's shape** (doc 48 cut EX.5, Q-48-12): what [`job_shape`] reads from a standing
/// offer a stranger may join.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct JobShape {
    /// The fee, escrowed whole by the poster at posting.
    pub fee: Amount,
    /// The poster's account the fee was escrowed from: where a forfeit bond is paid.
    pub fee_account: AccountId,
    /// The object whose title the poster must hold throughout (a retrieval's hull), if any.
    pub object: Option<ObjId>,
    /// The bond the acceptor escrowed at the join, if any (Q-48-13).
    pub bond: Option<Amount>,
}

/// **Whether `c` is a job** (doc 48 cut EX.5, Q-48-12; generalised from doc 41 cut RS.5's
/// retrieval, Q-41-8): a standing offer whose shape is its whole content.
///
/// - The issuer is the first party, and at most one party stands beside it (the acceptor).
/// - The fee is the one consideration from the issuer; after a bonded join the acceptor's
///   bond is the one more, and the expiry then forfeits both to the fee's account (the
///   bond to the poster, the fee back), otherwise the expiry refunds.
/// - Nothing delivered, split or outcome-bound; `Public`; a `WorldIc` deadline.
/// - The conditions are one external fact (the performance), after the object's title held
///   by the issuer (or by the principal the issuer answers for) when the job names an object.
#[must_use]
pub fn job_shape(c: &EconomicContract) -> Option<JobShape> {
    let consent = &c.consent;
    let issuer = principal_key(&c.issuer);
    let others: Vec<&PrincipalId> = consent
        .parties
        .iter()
        .filter(|p| principal_key(p) != issuer)
        .collect();
    if consent.managed.is_some()
        || consent.parties.first().map(principal_key) != Some(issuer)
        || others.len() > 1
        || consent.parties.len() != others.len() + 1
        || !consent.terms.deliverables.is_empty()
        || !consent.terms.split.is_empty()
        || !consent.terms.outcomes.is_empty()
        || consent.visibility != EconomicVisibility::Public
        || consent
            .deadline
            .is_none_or(|d| d.clock != EconomicClock::WorldIc)
    {
        return None;
    }
    let (fee, bond) = match consent.terms.consideration.as_slice() {
        [fee] if principal_key(&fee.from) == issuer && fee.amount.minor() > 0 => (fee, None),
        [fee, bond]
            if principal_key(&fee.from) == issuer
                && fee.amount.minor() > 0
                && bond.amount.minor() > 0
                && others
                    .first()
                    .is_some_and(|p| principal_key(p) == principal_key(&bond.from)) =>
        {
            (fee, Some(bond.amount))
        }
        _ => return None,
    };
    match (&consent.terms.on_expiry, bond) {
        (Expiry::Refund, None) => {}
        (Expiry::Forfeit { to }, Some(_)) if *to == fee.account => {}
        _ => return None,
    }
    let object = match consent.conditions.as_slice() {
        [
            TypedCondition::TitleHeld { object, .. },
            TypedCondition::Fact { .. },
        ] => Some(*object),
        [TypedCondition::Fact { .. }] => None,
        _ => return None,
    };
    Some(JobShape {
        fee: fee.amount,
        fee_account: fee.account,
        object,
        bond,
    })
}

/// **Whether `c` is a retrieval contract**, and on which hull (doc 41 cut RS.5, Q-41-8): a job
/// ([`job_shape`]) that names the hull whose title its poster holds.
#[must_use]
pub fn retrieval_contract_hull(c: &EconomicContract) -> Option<ObjId> {
    job_shape(c)?.object
}

/// The retrieval contract `id`, when it is one.
fn retrieval_of(ctx: &Ctx<'_>, id: ContractId) -> Option<EconomicContract> {
    live_contract(ctx, id).filter(|c| retrieval_contract_hull(c).is_some())
}

/// **Who accepted retrieval `c`**: the party beside the issuer, if any.
#[must_use]
pub fn retrieval_acceptor(c: &EconomicContract) -> Option<&PrincipalId> {
    retrieval_contract_hull(c)?;
    job_acceptor(c)
}

/// **Who joined job `c`**: the party beside the issuer, if any (doc 48 cut EX.5).
#[must_use]
pub fn job_acceptor(c: &EconomicContract) -> Option<&PrincipalId> {
    job_shape(c)?;
    let issuer = principal_key(&c.issuer);
    c.consent
        .parties
        .iter()
        .find(|p| principal_key(p) != issuer)
}

/// **Post a retrieval** (doc 41 cut RS.5; Q-41-8, Q-38-6): one public contract whose shape
/// [`retrieval_contract_hull`] recognises, issued by the poster, its fee escrowed at posting
/// from the poster's account under the poster's own debit authority (the escrow plan's actor
/// is the poster principal, as [`accept_contract_as`]'s is), so a poster who cannot cover the
/// fee posts nothing. With the poster its only party the contract is in force at once; the
/// acceptor joins through [`accept_retrieval`]. Until then the remainder names the poster, so
/// nothing could pay a stranger, and `expire` at the deadline refunds the escrow.
///
/// # Errors
///
/// [`ContractError::Infeasible`] for a frozen economy, a non-positive fee or a deadline not
/// in the future; [`ContractError::NoSuchAsset`] for a hull with no live title the poster
/// holds; [`ContractError::TooLarge`] for a poster at §9's issuer or party cap; every
/// structural refusal; whatever the escrow's acceptance refuses (the poster's
/// funds). Nothing is written when the checks refuse; an escrow the economy refuses leaves
/// the offered contract cancelled.
pub fn post_retrieval(ctx: &mut Ctx<'_>, spec: RetrievalSpec) -> Result<ContractId, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    if spec.fee.minor() <= 0 {
        return Err(ContractError::Infeasible("a retrieval pays a positive fee"));
    }
    if spec.deadline_ic <= ctx.w.world_ic_now().at {
        return Err(ContractError::Infeasible("the deadline has passed"));
    }
    if spec.name.is_empty() || spec.name.len() > MAX_CONTRACT_NAME_BYTES {
        return Err(ContractError::TooLarge("the name is empty or too long"));
    }
    let holder = spec
        .title_holder
        .clone()
        .unwrap_or_else(|| spec.poster.clone());
    let titled = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|store| store.snapshot().asset(spec.hull))
        .is_some_and(|asset| {
            principal_key(&asset.title_owner) == principal_key(&holder)
                && matches!(
                    asset.lifecycle,
                    crate::record::AssetLifecycle::Active
                        | crate::record::AssetLifecycle::Abandoned
                )
        });
    if !titled {
        return Err(ContractError::NoSuchAsset(spec.hull));
    }
    post_standing(
        ctx,
        StandingJob {
            name: spec.name,
            poster: spec.poster,
            poster_account: spec.poster_account,
            fee: spec.fee,
            conditions: vec![
                TypedCondition::TitleHeld {
                    object: spec.hull,
                    by: holder,
                },
                TypedCondition::Fact {
                    fact: spec.delivered,
                },
            ],
            evidence: vec![EvidenceKind::TitleHeld, EvidenceKind::Fact],
            deadline_ic: spec.deadline_ic,
        },
    )
}

/// **A job with no object** (doc 48 cut EX.6; Q-48-11, -12): a haul or an escort, whose one
/// condition is its performance fact, named when the job is posted.
#[derive(Clone, Debug)]
pub struct JobSpec {
    /// A short human label for `@contract/show`.
    pub name: SmolStr,
    /// The poster, who pays: the contract's issuer and first party.
    pub poster: PrincipalId,
    /// The poster's account the fee is escrowed from at posting.
    pub poster_account: AccountId,
    /// The fee, escrowed whole at posting and paid whole on performance.
    pub fee: Amount,
    /// The performance fact: the job's one condition.
    pub fact: ExternalRef,
    /// The posted deadline, World IC seconds; the join may bring it nearer (Q-48-58's term).
    pub deadline_ic: i64,
}

/// **Post a job with no object** (doc 48 cut EX.6): [`post_retrieval`]'s standing offer with
/// the one fact for its whole condition, so [`job_shape`] recognises it and [`join_job`] takes
/// it.
///
/// # Errors
///
/// As [`post_retrieval`], less its title refusal.
pub fn post_job(ctx: &mut Ctx<'_>, spec: JobSpec) -> Result<ContractId, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    if spec.fee.minor() <= 0 {
        return Err(ContractError::Infeasible("a job pays a positive fee"));
    }
    if spec.deadline_ic <= ctx.w.world_ic_now().at {
        return Err(ContractError::Infeasible("the deadline has passed"));
    }
    if spec.name.is_empty() || spec.name.len() > MAX_CONTRACT_NAME_BYTES {
        return Err(ContractError::TooLarge("the name is empty or too long"));
    }
    post_standing(
        ctx,
        StandingJob {
            name: spec.name,
            poster: spec.poster,
            poster_account: spec.poster_account,
            fee: spec.fee,
            conditions: vec![TypedCondition::Fact { fact: spec.fact }],
            evidence: vec![EvidenceKind::Fact],
            deadline_ic: spec.deadline_ic,
        },
    )
}

/// What [`post_standing`] writes: a job's standing offer, checked by its caller.
struct StandingJob {
    name: SmolStr,
    poster: PrincipalId,
    poster_account: AccountId,
    fee: Amount,
    conditions: Vec<TypedCondition>,
    evidence: Vec<EvidenceKind>,
    deadline_ic: i64,
}

/// The standing offer every job posts (doc 41 cut RS.5, generalised by doc 48 cut EX.6): the
/// poster held to the job budget and the party cap, one public contract with the fee escrowed
/// under the poster's own authority, in force at once with the poster its only party.
fn post_standing(ctx: &mut Ctx<'_>, spec: StandingJob) -> Result<ContractId, ContractError> {
    let slots = spec.conditions.len();
    // Doc 48 §4.3 (the second review, doc 48b): a retrieval is a contract, so its poster is
    // held to §9's two caps as every other contract path holds an issuer and a party.
    if let Some(store) = ctx.w.module_state::<EconomyStore>() {
        // Doc 48 cut EX.5 (Q-48-44): the job budget, apart from the trade issuer cap.
        if job_budget_spent(store, &spec.poster) {
            return Err(ContractError::TooLarge(JOB_CAP_REFUSAL));
        }
        if party_at_cap(store, &spec.poster) {
            return Err(ContractError::TooLarge(PARTY_CAP_REFUSAL));
        }
    }
    let now = ctx.w.now();
    let consent = ConsentSurface {
        fact_consent: None,
        managed: None,
        parties: vec![spec.poster.clone()],
        terms: ContractTerms {
            consideration: vec![Consideration {
                from: spec.poster.clone(),
                account: spec.poster_account,
                amount: spec.fee,
            }],
            deliverables: Vec::new(),
            split: Vec::new(),
            remainder_to: spec.poster_account,
            on_expiry: Expiry::Refund,
            outcomes: Vec::new(),
        },
        conditions: spec.conditions,
        deadline: Some(EconomicDeadline {
            clock: EconomicClock::WorldIc,
            at: spec.deadline_ic,
        }),
        visibility: EconomicVisibility::Public,
        scope: None,
        adjudicator: None,
        evidence: spec.evidence,
    };
    let mut c = EconomicContract {
        id: ContractId(0),
        issuer: spec.poster.clone(),
        name: spec.name,
        consent_hash: [0u8; 32],
        consent,
        acceptances: Vec::new(),
        satisfied: vec![None; slots],
        escrow: Vec::new(),
        state: ContractState::Offered,
        settle_attempts: 0,
        created_at: now,
        amendments: 0,
        generation_started_at: now,
        disputed_at: None,
        canon_published: None,
        roster_locked: false,
        deposits: Vec::new(),
        agreements: Vec::new(),
        pending: None,
        roles: ContractRoles {
            author: Some(spec.poster.clone()),
            payer: Some(spec.poster.clone()),
            ..ContractRoles::default()
        },
        revision: 1,
        real_deadline_extension_secs: 0,
        paused_real_remaining_secs: None,
    };
    {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(ContractError::Infeasible("no economy"))?;
        let outcomes = store.canon_outcome_kinds();
        crate::contract::check_structure(&c, &outcomes)?;
        check_offerable(&c, store.snapshot())?;
    }
    let id = {
        let store = ctx
            .w
            .module_state_mut::<EconomyStore>()
            .ok_or(ContractError::Infeasible("no economy"))?;
        store.alloc_contract().ok_or(ContractError::TooLarge(
            "the contract-id allocator is exhausted",
        ))?
    };
    c.id = id;
    c.consent_hash = consent_hash(&c.issuer, &c.consent);
    api::put_contract(ctx, c.clone()).map_err(ContractError::Refused)?;
    let meta = ctx
        .w
        .module_state::<EconomyStore>()
        .map(EconomyStore::meta_doc);
    if let Some(meta) = meta {
        api::persist_meta(ctx.out, meta);
    }
    match accept_core_as(ctx, c, spec.poster.clone(), spec.poster) {
        Ok(AcceptOutcome::Accepted { .. }) => Ok(id),
        Ok(AcceptOutcome::NeedsApproval(_)) => {
            unwind(ctx, id, ContractState::Cancelled);
            Err(ContractError::Infeasible(
                "the poster's account needs an approval to escrow the fee",
            ))
        }
        Err(error) => {
            unwind(ctx, id, ContractState::Cancelled);
            Err(error)
        }
    }
}

/// **How many live jobs one principal may be on at once** (doc 48 cut EX.5, Q-48-44): a
/// budget of its own, apart from the trade issuer cap, so standing jobs never block a
/// player's trading. The poster's posts and the acceptor's joins both count.
pub const MAX_LIVE_JOBS_PER_PRINCIPAL: usize = 16;

/// The job budget's refusal, as the seam carries it.
const JOB_CAP_REFUSAL: &str = "that principal is already on the most live jobs allowed";

/// **A job's bond threshold** (doc 48 cut EX.5, Q-48-13, provisional): a fee above
/// 10,000 cr asks the provider for a bond.
pub const JOB_BOND_ABOVE_MINOR: i64 = 1_000_000;

/// **A job's bond rate** (Q-48-13, provisional): 20% of the fee, in per-mille.
pub const JOB_BOND_PERMILLE: i64 = 200;

/// **The bond a job of `fee` asks its provider for** (doc 48 cut EX.5, Q-48-13): 20% of a fee
/// above 10,000 cr, rounded down, and `None` at or under it.
#[must_use]
pub fn job_bond(fee: Amount) -> Option<Amount> {
    if fee.minor() <= JOB_BOND_ABOVE_MINOR {
        return None;
    }
    // P2-MOD-76: widen to `i128` so large fees never saturate on `* 200` and
    // under-compute the 20% bond by up to 200x.
    let bond = i128::from(fee.minor()).checked_mul(i128::from(JOB_BOND_PERMILLE))? / 1_000;
    let minor = i64::try_from(bond).ok()?;
    (minor > 0).then(|| Amount::from_minor(minor))
}

/// Whether `principal` is already on [`MAX_LIVE_JOBS_PER_PRINCIPAL`] live jobs.
fn job_budget_spent(store: &EconomyStore, principal: &PrincipalId) -> bool {
    store
        .snapshot()
        .contracts_of(principal, false)
        .filter(|c| c.state.is_live() && job_shape(c).is_some())
        .count()
        >= MAX_LIVE_JOBS_PER_PRINCIPAL
}

/// **What a job's join fills in** (doc 48 cut EX.5; Q-48-12, -13, -58).
#[derive(Clone, Debug)]
pub struct JoinTerms {
    /// Who takes the job: a character for themselves, or an organization one of its members
    /// accepts for.
    pub acceptor: PrincipalId,
    /// The acceptor's account: where the fee (and the bond, back) is paid on performance, and
    /// what the bond is escrowed from.
    pub account: AccountId,
    /// The provider's bond, escrowed at the join and forfeit to the poster if the fact never
    /// arrives ([`job_bond`]). `None`: no bond.
    pub bond: Option<Amount>,
    /// **"N IC days from acceptance"** (Q-48-58): the job's deadline becomes the join's IC time
    /// plus this many IC seconds, never later than the posted deadline. `None`: the posted
    /// deadline stands (a retrieval's, as before).
    pub term_ic: Option<i64>,
}

/// **Accept a retrieval** (doc 41 cut RS.5, Q-41-8): [`join_job`] for a character taking a
/// retrieval with no bond and the posted deadline.
///
/// # Errors
///
/// As [`join_job`]; [`ContractError::NoStanding`] for a contract that is not a retrieval.
pub fn accept_retrieval(
    ctx: &mut Ctx<'_>,
    id: ContractId,
    acceptor: &PrincipalId,
    acceptor_account: AccountId,
) -> Result<(), ContractError> {
    if retrieval_of(ctx, id).is_none() {
        return Err(ContractError::NoStanding);
    }
    join_job(
        ctx,
        id,
        JoinTerms {
            acceptor: acceptor.clone(),
            account: acceptor_account,
            bond: None,
            term_ic: None,
        },
    )
}

/// **Join a job** (doc 48 cut EX.5; Q-48-12, -13, -58; generalised from RS.5's
/// `accept_retrieval`): `terms.acceptor` joins contract `id` as its second party and accepts it
/// in one write, with the fee's remainder pointed at `terms.account`. Guarded by the shape
/// ([`job_shape`]): only a live job with no acceptor yet, whose fee the poster escrowed at
/// posting.
///
/// The poster's acceptance is re-bound to the joined consent: a job's shape is the poster's
/// standing offer to whoever takes it, and the shape check here is that offer's whole content.
/// The fee, the object and the fact are unchanged. The join fills in the acceptor's name and
/// account; the bond and the term are the venue's posted terms for the kind (the market's
/// service row), which the poster published, so the join writes them as posted:
///
/// - **The bond**, when given, is the acceptor's own consideration, escrowed now under the
///   acceptor's debit authority, and the expiry forfeits the escrow to the poster's fee
///   account: the fee back and the bond with it. On performance both are the acceptor's.
/// - **The term**, when given, moves the deadline to the join plus the term, never past the
///   posted deadline.
///
/// Authority: a character accepts for themselves (`ctx.actor`). An organization is accepted
/// for by a member holding its spending capability (`economy.account.post` on its root
/// scope, as [`crate::acts_for`] reads it), or through the wiring's
/// [`crate::contract::PartyCap::Accept`] (the host's house acceptor, run on a tick).
///
/// Caps: the acceptor is held to §9's party cap and to the job budget
/// ([`MAX_LIVE_JOBS_PER_PRINCIPAL`]); the join adds no contract, so the poster's caps, asked
/// at the post, are not asked again.
///
/// # Errors
///
/// [`ContractError::NoStanding`] for a contract that is not a live job, an acceptor who is the
/// poster or who may not accept, or an account the acceptor does not own;
/// [`ContractError::State`] when it already has an acceptor or is not in force;
/// [`ContractError::TooLarge`] for an acceptor at the party cap or the job budget;
/// [`ContractError::Infeasible`] for a frozen economy, a non-positive bond or term, or a term
/// that ends past the posted deadline; whatever the bond's escrow refuses (the acceptor's
/// funds). Nothing is written when a check refuses.
pub fn join_job(ctx: &mut Ctx<'_>, id: ContractId, terms: JoinTerms) -> Result<(), ContractError> {
    let (mut c, fee_account) = joinable(ctx.w, ctx.actor, id, &terms)?;
    let JoinTerms {
        acceptor,
        account,
        bond,
        ..
    } = terms;
    c.consent.parties.push(acceptor.clone());
    c.consent.terms.remainder_to = account;
    if let Some(bond) = bond {
        c.consent.terms.consideration.push(Consideration {
            from: acceptor.clone(),
            account,
            amount: bond,
        });
        c.consent.terms.on_expiry = Expiry::Forfeit { to: fee_account };
    }
    c.consent_hash = consent_hash(&c.issuer, &c.consent);
    let now = ctx.w.now();
    for acceptance in &mut c.acceptances {
        acceptance.consent_hash = c.consent_hash;
    }
    c.acceptances.push(Acceptance {
        party: acceptor.clone(),
        at: now,
        consent_hash: c.consent_hash,
    });
    c.roster_locked = true;
    let Some(bond) = bond else {
        save(ctx, c).map_err(ContractError::Refused)?;
        ctx.gate_on_durable_ack();
        return Ok(());
    };
    // The bond's escrow and the joined contract land in one post, so a bond the account
    // cannot cover writes no join.
    let predicted = HoldId(
        ctx.w
            .module_state::<EconomyStore>()
            .map_or(0, EconomyStore::peek_next_hold),
    );
    c.escrow.push(predicted);
    let joined = prepare_save(ctx, c.clone()).map_err(ContractError::Refused)?;
    let actor = match &acceptor {
        PrincipalId::Object(_) => acceptor.clone(),
        _ => PrincipalId::Object(ctx.actor),
    };
    let mut plan = EconomyPlan::new(
        cmd_key(ctx),
        actor,
        EconomicCause::Command {
            serial: ctx.w.next_correlation_id(),
        },
        Vec::new(),
    );
    plan.visibility = c.consent.visibility.clone();
    plan.description = format!("bond for job {}", c.id);
    plan.hold_ops = vec![HoldOp::Place {
        account,
        amount: bond,
        beneficiary: Some(api::contract_principal()),
        purpose: HoldPurpose::Escrow { contract: id },
        expires: None,
    }];
    let mut committed = c;
    committed.revision = committed.revision.saturating_add(1);
    let placed = match api::post_with_companions(ctx, &plan, PostAuth::World, vec![committed]) {
        Ok(PostOutcome::Posted(txid)) => ctx
            .w
            .module_state::<EconomyStore>()
            .and_then(|s| s.transaction(txid).cloned())
            .and_then(|t| {
                t.hold_effects
                    .iter()
                    .find(|e| e.kind == HoldEffectKind::Placed)
                    .map(|e| e.hold.id)
            }),
        Ok(PostOutcome::AlreadyPosted(_)) => {
            return Err(ContractError::Infeasible(
                "that bond was already placed; try again",
            ));
        }
        Ok(PostOutcome::NeedsApproval(_)) => {
            return Err(ContractError::Infeasible(
                "the acceptor's account needs an approval to escrow the bond",
            ));
        }
        Err(e) => return Err(ContractError::Refused(e)),
    };
    if let Some(placed) = placed.filter(|h| *h != predicted) {
        tracing::warn!(
            contract = id.0,
            "economy: a job's bond hold id differed from the predicted one; healing the record"
        );
        api::install_contract_write(ctx, joined.landed_escrow(&[predicted], &[placed]));
    }
    ctx.gate_on_durable_ack();
    Ok(())
}

/// **Whether [`join_job`] would take these terms from `actor` now**: its own checks, and whether
/// the acceptor's account covers the bond. A panel asks this before the player does.
///
/// # Errors
///
/// As [`join_job`].
pub fn may_join_job(
    w: &World,
    actor: ObjId,
    id: ContractId,
    terms: &JoinTerms,
) -> Result<(), ContractError> {
    joinable(w, actor, id, terms)?;
    let Some(bond) = terms.bond else {
        return Ok(());
    };
    let store = w
        .module_state::<EconomyStore>()
        .ok_or(ContractError::NoStanding)?;
    let account = store
        .snapshot()
        .account(terms.account)
        .ok_or(ContractError::NoStanding)?;
    crate::engine::covers_placement(account, bond).map_err(ContractError::Refused)
}

/// Every check that [`join_job`] makes before it writes. Answers the contract with its deadline
/// moved to the term's end, and the account that the poster paid the fee from.
fn joinable(
    w: &World,
    actor: ObjId,
    id: ContractId,
    terms: &JoinTerms,
) -> Result<(EconomicContract, AccountId), ContractError> {
    let store = w
        .module_state::<EconomyStore>()
        .filter(|store| !store.is_frozen())
        .ok_or(ContractError::Infeasible("the economy is frozen"))?;
    let snap = store.snapshot();
    let acceptor = &terms.acceptor;
    let standing = match acceptor {
        PrincipalId::Object(who) => *who == actor,
        PrincipalId::Organization(_) => {
            crate::module::party_cap(w, acceptor, crate::contract::PartyCap::Accept)
                || crate::notice::acts_for(w, actor, acceptor)
        }
        PrincipalId::System(_) => false,
    };
    if !standing {
        return Err(ContractError::NoStanding);
    }
    let acceptor_instrument = snap
        .account(terms.account)
        .filter(|row| {
            principal_key(&row.owner) == principal_key(acceptor)
                && row.status == AccountStatus::Active
        })
        .map(|row| &row.instrument)
        .ok_or(ContractError::NoStanding)?;
    let mut c = legacy_contract(w, id)
        .filter(|c| job_shape(c).is_some())
        .ok_or(ContractError::NoStanding)?;
    if principal_key(&c.issuer) == principal_key(acceptor) {
        return Err(ContractError::NoStanding);
    }
    if job_acceptor(&c).is_some()
        || c.state != ContractState::Active
        || c.pending.is_some()
        || !c.fully_accepted()
        || c.escrow.is_empty()
    {
        return Err(ContractError::State(id));
    }
    if party_at_cap(store, acceptor) {
        return Err(ContractError::TooLarge(PARTY_CAP_REFUSAL));
    }
    if job_budget_spent(store, acceptor) {
        return Err(ContractError::TooLarge(JOB_CAP_REFUSAL));
    }
    if terms.bond.is_some_and(|b| b.minor() <= 0) {
        return Err(ContractError::Infeasible("a bond is positive"));
    }
    if let Some(term) = terms.term_ic {
        if term <= 0 {
            return Err(ContractError::Infeasible("a job's term is positive"));
        }
        let ends = w.world_ic_now().at.saturating_add(term);
        let posted = c.consent.deadline.map(|d| d.at);
        if posted.is_none_or(|at| ends > at) {
            return Err(ContractError::Infeasible(
                "the job's term ends past its posted deadline",
            ));
        }
        c.consent.deadline = Some(EconomicDeadline {
            clock: EconomicClock::WorldIc,
            at: ends,
        });
    }
    let fee_account = job_shape(&c)
        .map(|j| j.fee_account)
        .ok_or(ContractError::NoStanding)?;
    // P2-MOD-45: verify `acceptor`'s account matches the posted job's fee instrument
    // (and that the instrument is active) BEFORE mutating the contract or placing bond
    // escrow, preventing permanently un-settleable / un-forfeitable mixed-instrument jobs.
    let fee_row = snap
        .account(fee_account)
        .filter(|row| row.status == AccountStatus::Active)
        .ok_or(ContractError::NoSuchAccount(fee_account))?;
    if *acceptor_instrument != fee_row.instrument {
        return Err(ContractError::InstrumentMismatch);
    }
    let inst_active = snap
        .instrument(&fee_row.instrument)
        .is_some_and(|i| i.status == InstrumentStatus::Active);
    if !inst_active {
        return Err(ContractError::Infeasible("instrument is not active"));
    }
    Ok((c, fee_account))
}

/// **Cancel a retrieval** (doc 41 cut RS.5, Q-41-11): the host's clerk ends a lapsed
/// acceptor's contract through the ordinary unwind, the escrow back to the poster, before it
/// posts a fresh one for the house. Answers whether the contract is terminal afterwards; one
/// already terminal writes nothing.
///
/// # Errors
///
/// [`ContractError::Infeasible`] when `id` is not a retrieval, or the economy is frozen.
pub fn cancel_retrieval(ctx: &mut Ctx<'_>, id: ContractId) -> Result<bool, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    let c = retrieval_of(ctx, id).ok_or(ContractError::Infeasible("no such retrieval"))?;
    if c.state.is_terminal() {
        return Ok(true);
    }
    unwind(ctx, id, ContractState::Cancelled);
    Ok(live_contract(ctx, id).is_some_and(|c| c.state.is_terminal()))
}

/// **Lapse a job now** (48e services:G26): the job's expiry, run when its host's performance
/// window ends before the contract's deadline. A bound job with a bond forfeits by its
/// `on_expiry` (the bond, with the fee, to the poster's fee account, Q-48-13); one with nothing
/// to forfeit refunds, as a deadline does. Answers whether the contract is terminal afterwards.
///
/// # Errors
///
/// [`ContractError::Infeasible`] for a frozen economy or a contract that is not a job.
pub fn lapse_job(ctx: &mut Ctx<'_>, id: ContractId) -> Result<bool, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    let c = live_contract(ctx, id)
        .filter(|c| job_shape(c).is_some())
        .ok_or(ContractError::Infeasible("no such job"))?;
    if c.state.is_terminal() {
        return Ok(true);
    }
    expire(ctx, id);
    Ok(live_contract(ctx, id).is_some_and(|c| c.state.is_terminal()))
}

/// **Cancel a job** (doc 48 cut EX.6): [`cancel_retrieval`] for any job ([`job_shape`]): the
/// ordinary unwind, every escrow back to whoever placed it (the fee to the poster, a bond to
/// its acceptor). The host decides when a job may be cancelled: before anyone takes it, or
/// before the work has begun. Answers whether the contract is terminal afterwards.
///
/// # Errors
///
/// [`ContractError::Infeasible`] for a frozen economy or a contract that is not a job.
pub fn cancel_job(ctx: &mut Ctx<'_>, id: ContractId) -> Result<bool, ContractError> {
    if ctx
        .w
        .module_state::<EconomyStore>()
        .is_none_or(EconomyStore::is_frozen)
    {
        return Err(ContractError::Infeasible("the economy is frozen"));
    }
    let c = live_contract(ctx, id)
        .filter(|c| job_shape(c).is_some())
        .ok_or(ContractError::Infeasible("no such job"))?;
    if c.state.is_terminal() {
        return Ok(true);
    }
    unwind(ctx, id, ContractState::Cancelled);
    Ok(live_contract(ctx, id).is_some_and(|c| c.state.is_terminal()))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::clock::{EconomicClock, EconomicDeadline};
    use crate::module::{EconomyModule, EconomyStore};
    use crate::record::EconomicVisibility;
    use mush_core::{Effects, Engine, GOD, LIMBO, ObjKind, Outbox, Registry, World, WorldEvent};

    /// **Doc 36 cut GC.6**: a salvage claim is recognised by its exact shape — one character
    /// issuer who is its only party, nothing escrowed or delivered, the staff attestation and the
    /// claimant's title over the hull, and a `RealUtc` deadline — and a world-clock outage pauses
    /// and extends its window like any real-time contract.
    #[test]
    fn gc6_a_salvage_claim_is_its_shape_and_the_w_clock_pauses_its_window() {
        let mut world = World::new_minimal();
        let claimant = world
            .create(ObjKind::Player, "Claimant", GOD, Some(LIMBO))
            .unwrap();
        let mut engine = Engine::with_modules(
            world,
            Registry::new(),
            vec![Box::new(EconomyModule::default())],
        )
        .unwrap();
        let issuer = PrincipalId::Object(claimant);
        let hull = ObjId(4_242);
        let consent = ConsentSurface {
            fact_consent: None,
            managed: None,
            parties: vec![issuer.clone()],
            terms: ContractTerms {
                consideration: Vec::new(),
                deliverables: Vec::new(),
                split: Vec::new(),
                remainder_to: crate::ids::AccountId(1),
                on_expiry: Expiry::Refund,
                outcomes: Vec::new(),
            },
            conditions: vec![
                TypedCondition::Attestation {
                    by: AttestorSet::Staff,
                },
                TypedCondition::TitleHeld {
                    object: hull,
                    by: issuer.clone(),
                },
            ],
            deadline: Some(EconomicDeadline {
                clock: EconomicClock::RealUtc,
                at: 1_600,
            }),
            visibility: EconomicVisibility::default(),
            scope: None,
            adjudicator: None,
            evidence: Vec::new(),
        };
        let hash = consent_hash(&issuer, &consent);
        let contract = EconomicContract {
            id: ContractId(7),
            issuer: issuer.clone(),
            name: SmolStr::new("Salvage claim: the Reacher"),
            consent,
            consent_hash: hash,
            acceptances: Vec::new(),
            satisfied: vec![None, None],
            escrow: Vec::new(),
            state: ContractState::Active,
            settle_attempts: 0,
            created_at: 1_000,
            amendments: 0,
            generation_started_at: 1_000,
            disputed_at: None,
            canon_published: None,
            roster_locked: true,
            deposits: Vec::new(),
            agreements: Vec::new(),
            pending: None,
            roles: ContractRoles::default(),
            revision: 1,
            real_deadline_extension_secs: 0,
            paused_real_remaining_secs: None,
        };
        assert_eq!(salvage_claim_hull(&contract), Some(hull));
        let mut two_parties = contract.clone();
        two_parties.consent.parties.push(PrincipalId::Object(GOD));
        assert_eq!(salvage_claim_hull(&two_parties), None, "one party only");
        let mut someone_elses = contract.clone();
        someone_elses.consent.conditions[1] = TypedCondition::TitleHeld {
            object: hull,
            by: PrincipalId::Object(GOD),
        };
        assert_eq!(
            salvage_claim_hull(&someone_elses),
            None,
            "the claimant's title"
        );
        let mut ic_window = contract.clone();
        ic_window.consent.deadline = Some(EconomicDeadline {
            clock: EconomicClock::WorldIc,
            at: 1_600,
        });
        assert_eq!(salvage_claim_hull(&ic_window), None, "a real-time window");
        engine
            .world
            .module_state_mut::<EconomyStore>()
            .unwrap()
            .snapshot
            .put_contract(contract);
        assert_eq!(
            salvage_claim_window(&engine.world, ContractId(7)),
            Some((1_600, false))
        );
        let (mut out, mut fx) = (Outbox::new(), Effects::new());
        engine.emit_world_event(
            &WorldEvent::WorldClockFrozen {
                real_unix: 1_200,
                ic_unix: 5_000,
            },
            &mut out,
            &mut fx,
        );
        assert_eq!(
            salvage_claim_window(&engine.world, ContractId(7)),
            Some((1_600, true)),
            "paused"
        );
        engine.emit_world_event(
            &WorldEvent::WorldClockResumed {
                frozen_real_unix: 1_200,
                resumed_real_unix: 1_500,
                unavailable_secs: 300,
                ic_unix: 5_000,
            },
            &mut out,
            &mut fx,
        );
        assert_eq!(
            salvage_claim_window(&engine.world, ContractId(7)),
            Some((1_900, false)),
            "extended by the time lost"
        );
    }

    #[test]
    fn w_clock_freeze_and_resume_events_pause_extend_and_announce_real_utc_contract_deadline() {
        let mut world = World::new_minimal();
        let buyer = world
            .create(ObjKind::Player, "Buyer", GOD, Some(LIMBO))
            .unwrap();
        let mut engine = Engine::with_modules(
            world,
            Registry::new(),
            vec![Box::new(EconomyModule::default())],
        )
        .unwrap();

        let issuer = PrincipalId::Object(GOD);
        let consent = ConsentSurface {
            fact_consent: None,
            managed: None,
            parties: vec![PrincipalId::Object(GOD), PrincipalId::Object(buyer)],
            terms: ContractTerms {
                consideration: Vec::new(),
                deliverables: Vec::new(),
                split: Vec::new(),
                remainder_to: crate::ids::AccountId(1),
                on_expiry: Expiry::Refund,
                outcomes: Vec::new(),
            },
            conditions: Vec::new(),
            deadline: Some(EconomicDeadline {
                clock: EconomicClock::RealUtc,
                at: 2_000,
            }),
            visibility: EconomicVisibility::default(),
            scope: None,
            adjudicator: None,
            evidence: Vec::new(),
        };
        let hash = consent_hash(&issuer, &consent);
        let contract = EconomicContract {
            id: ContractId(1),
            issuer,
            name: SmolStr::new("SalvageContest"),
            consent,
            consent_hash: hash,
            acceptances: Vec::new(),
            satisfied: Vec::new(),
            escrow: Vec::new(),
            state: ContractState::Active,
            settle_attempts: 0,
            created_at: 1_000,
            amendments: 0,
            generation_started_at: 1_000,
            disputed_at: None,
            canon_published: None,
            roster_locked: false,
            deposits: Vec::new(),
            agreements: Vec::new(),
            pending: None,
            roles: ContractRoles::default(),
            revision: 1,
            real_deadline_extension_secs: 0,
            paused_real_remaining_secs: None,
        };
        engine
            .world
            .module_state_mut::<EconomyStore>()
            .unwrap()
            .snapshot
            .put_contract(contract);

        let mut out = Outbox::new();
        let mut fx = Effects::new();
        engine.emit_world_event(
            &WorldEvent::WorldClockFrozen {
                real_unix: 1_400,
                ic_unix: 5_000,
            },
            &mut out,
            &mut fx,
        );

        let paused = engine
            .world
            .module_state::<EconomyStore>()
            .unwrap()
            .snapshot()
            .contract(ContractId(1))
            .unwrap()
            .clone();
        assert_eq!(paused.paused_real_remaining_secs, Some(600));
        assert!(paused.consent_intact());

        engine.emit_world_event(
            &WorldEvent::WorldClockResumed {
                frozen_real_unix: 1_400,
                resumed_real_unix: 1_820,
                unavailable_secs: 420,
                ic_unix: 5_000,
            },
            &mut out,
            &mut fx,
        );

        let resumed = engine
            .world
            .module_state::<EconomyStore>()
            .unwrap()
            .snapshot()
            .contract(ContractId(1))
            .unwrap()
            .clone();
        assert_eq!(resumed.paused_real_remaining_secs, None);
        assert_eq!(resumed.real_deadline_extension_secs, 420);
        assert_eq!(
            resumed.effective_deadline(),
            Some(EconomicDeadline {
                clock: EconomicClock::RealUtc,
                at: 2_420,
            })
        );
        assert!(resumed.consent_intact());
    }
}

/// Doc 48 cut EX.1a: the backed acceptance's plan, as pure data.
#[cfg(test)]
mod ex1a_tests {
    use super::*;
    use crate::record::{Hold, HoldStatus, IdempotencyKey};

    fn bid_hold(amount: i64) -> Hold {
        Hold {
            id: HoldId(40),
            account: AccountId(7),
            amount: Amount::from_minor(amount),
            beneficiary: None,
            purpose: HoldPurpose::Reservation {
                kind: SmolStr::new_static("market.bid"),
                id: 3,
            },
            placed_by: PrincipalId::Object(ObjId(5)),
            holder: IdempotencyKey::new(SmolStr::new_static("market.bid"), SmolStr::new("3")),
            expires: Some(EconomicDeadline {
                clock: EconomicClock::RealUtc,
                at: 9_000,
            }),
            status: HoldStatus::Held,
            last_journal_seq: 0,
            revision: 1,
        }
    }

    fn owed(account: u64, amount: i64) -> Consideration {
        Consideration {
            from: PrincipalId::Object(ObjId(5)),
            account: AccountId(account),
            amount: Amount::from_minor(amount),
        }
    }

    /// The bid's hold is released and what it still reserves is placed again with its own
    /// purpose, beneficiary and deadline; a draw of the whole hold places nothing again.
    #[test]
    fn ex1a_a_backed_acceptance_releases_the_bid_and_places_the_rest_again() {
        let hold = bid_hold(5_000);
        let (ops, rest) = backed_ops(&hold, &[owed(7, 2_000)]).expect("backed");
        assert_eq!(ops, vec![HoldOp::Release { hold: HoldId(40) }]);
        assert_eq!(
            rest,
            Some(HoldOp::Place {
                account: AccountId(7),
                amount: Amount::from_minor(3_000),
                beneficiary: None,
                purpose: hold.purpose.clone(),
                expires: hold.expires,
            })
        );
        let (_, none) = backed_ops(&hold, &[owed(7, 5_000)]).expect("the whole hold");
        assert_eq!(none, None);
    }

    /// A backed acceptance draws exactly one consideration, from the hold's own account, and
    /// no more than it reserves.
    #[test]
    fn ex1a_a_backed_acceptance_draws_only_on_its_own_holds_account() {
        let hold = bid_hold(5_000);
        for owes in [
            vec![owed(8, 2_000)],
            vec![owed(7, 5_001)],
            Vec::new(),
            vec![owed(7, 1), owed(9, 1)],
        ] {
            assert!(
                matches!(backed_ops(&hold, &owes), Err(ContractError::NoStanding)),
                "{owes:?}"
            );
        }
    }
}
