//! The E2b public seam + persistence layer.
//!
//! [`post`] and [`reverse`] are the ONLY balance-mutation paths (the §18-E2 exit
//! criterion): each validates through the pure E2a engine, allocates ids, applies,
//! writes the whole bundle — the journal append + every touched account projection +
//! the allocator `meta` — on one `WriteBatch`, and gates the confirmation on the
//! **strict** durable ack (invariant 9 / R-R1). [`WorldAuth`] bridges the injected
//! [`AuthEval`] to `mush_org::authorize_in_world`, re-evaluated live at every post.
//!
//! Persistence (namespace [`NS`] = `economy`): `instrument:{id}`, `account:{id}`,
//! a `meta` allocator doc, and the journal under `log:journal:*`. The idempotency
//! index, the reversed set, and the txid index are NOT persisted separately — they
//! are re-derived from the journal at boot, so a companion-doc drop can never cause a
//! double-post (R-B2).

use mush_core::{
    Ctx, Deferred, HookReadContext, MAX_CONTAINMENT_DEPTH, ModuleOp, ModuleWrite, ObjId, Outbox,
    Powers, PreparedLedgerAppend, Role, World, perm,
};
use mush_org::{
    ApprovalPolicy, AuthRequest, CapabilityId, MembershipStatus, OrgScopeId, OrgStatus,
    PrincipalId, ScopeStatus, authorize_in_world,
};
use smol_str::SmolStr;

use crate::amount::Amount;
use crate::custody::{CustodyError, WorldCustody};
use crate::engine::{APPROVAL_TTL_SECS, AuthEval, ValidateEnv, plan_reversal, validate};
use crate::gates::Asks;
use crate::ids::{
    AccountId, ApprovalRequestId, CadenceId, HoldId, InstrumentId, ObligationId, TransactionId,
    VaultId,
};
use crate::module::{EconomyStore, JOURNAL_LOG, NS};
use crate::observer::{Written, written};
use crate::plan::{
    ApprovalNeed, AssetOp, CustodyOp, EconomyError, EconomyPlan, HoldOp, PlanResult, Prepared,
};
use crate::record::{
    Account, ApprovalRequest, ApprovalStatus, CustodyDirection, EconomicAsset, EconomicCause,
    EconomicTransaction, Hold, InstrumentDef, Vault,
};

/// The kv key of the allocator meta document.
pub const META_KEY: &str = "meta";

// ---- keys -----------------------------------------------------------------

/// `instrument:{id}`.
#[must_use]
pub fn instrument_key(id: &InstrumentId) -> SmolStr {
    SmolStr::new(format!("instrument:{}", id.as_str()))
}
/// `account:{id}`.
#[must_use]
pub fn account_key(id: AccountId) -> SmolStr {
    SmolStr::new(format!("account:{}", id.0))
}
/// `asset:{obj}` — the title projection (journal-authority fields; the `frozen`
/// latch is doc authority).
#[must_use]
pub fn asset_key(object: ObjId) -> SmolStr {
    SmolStr::new(format!("asset:{}", object.0))
}
/// `vault:{id}`.
#[must_use]
pub fn vault_key(id: VaultId) -> SmolStr {
    SmolStr::new(format!("vault:{}", id.0))
}
/// `approval:{id}` — a **leaf** doc (E3b2): a corrupt one is skipped loudly, never
/// a boot failure, because an unreadable approval can only ever cost someone a
/// re-submission.
#[must_use]
pub fn approval_key(id: ApprovalRequestId) -> SmolStr {
    SmolStr::new(format!("approval:{}", id.0))
}
/// `hold:{id}` — a **journal-derived projection** (E4b1, D-E4-1). A hold carries no
/// doc-authority latch at all, so a missing (or unreadable) doc is rebuilt silently
/// from the journal; only a doc that DISAGREES with the journal at its own claimed
/// sequence, or one ahead of it, freezes the economy.
#[must_use]
pub fn hold_key(id: HoldId) -> SmolStr {
    SmolStr::new(format!("hold:{}", id.0))
}
/// `obligation:{id}` — a **container** doc (D-E4-5): obligation *state* is doc
/// authority, its money is the journal. A corrupt one fails the boot.
#[must_use]
pub fn obligation_key(id: ObligationId) -> SmolStr {
    SmolStr::new(format!("obligation:{}", id.0))
}
/// `cadence:{id}` — a **container** doc (D-E4-2): the economy-owned campaign clock.
#[must_use]
pub fn cadence_key(id: CadenceId) -> SmolStr {
    SmolStr::new(format!("cadence:{}", id.0))
}
/// `contract:{id}` — a **container** doc (D-E4-5, §5): contract *state* is doc
/// authority, its money is the journal. A corrupt one fails the boot, because
/// proceeding without it would classify a live agreement — and the escrow standing
/// behind it — as absent.
#[must_use]
pub fn contract_key(id: crate::ids::ContractId) -> SmolStr {
    SmolStr::new(format!("contract:{}", id.0))
}

// ---- persist helpers ------------------------------------------------------

pub(crate) fn push_op(out: &mut Outbox, op: ModuleWrite) {
    out.defer(Deferred::Persist(ModuleOp {
        ns: SmolStr::new_static(NS),
        op,
    }));
}
pub(crate) fn persist_instrument(out: &mut Outbox, def: &InstrumentDef) {
    push_op(
        out,
        ModuleWrite::JsonSet {
            key: instrument_key(&def.id),
            value: serde_json::to_value(def).expect("instrument serializes"),
        },
    );
}
pub(crate) fn persist_account(out: &mut Outbox, a: &Account) {
    push_op(
        out,
        ModuleWrite::JsonSet {
            key: account_key(a.id),
            value: serde_json::to_value(a).expect("account serializes"),
        },
    );
}
pub(crate) fn persist_asset(out: &mut Outbox, a: &EconomicAsset) {
    push_op(
        out,
        ModuleWrite::JsonSet {
            key: asset_key(a.object),
            value: serde_json::to_value(a).expect("asset serializes"),
        },
    );
}
pub(crate) fn persist_vault(out: &mut Outbox, v: &Vault) {
    push_op(
        out,
        ModuleWrite::JsonSet {
            key: vault_key(v.id),
            value: serde_json::to_value(v).expect("vault serializes"),
        },
    );
}
pub(crate) fn persist_approval(out: &mut Outbox, r: &ApprovalRequest) {
    push_op(
        out,
        ModuleWrite::JsonSet {
            key: approval_key(r.id),
            value: serde_json::to_value(r).expect("approval request serializes"),
        },
    );
}
pub(crate) fn persist_hold(out: &mut Outbox, h: &crate::record::Hold) {
    push_op(
        out,
        ModuleWrite::JsonSet {
            key: hold_key(h.id),
            value: serde_json::to_value(h).expect("hold serializes"),
        },
    );
}
pub(crate) fn persist_obligation(out: &mut Outbox, o: &crate::obligation::Obligation) {
    push_op(
        out,
        ModuleWrite::JsonSet {
            key: obligation_key(o.id),
            value: serde_json::to_value(o).expect("obligation serializes"),
        },
    );
}
pub(crate) fn persist_cadence(out: &mut Outbox, c: &crate::clock::CadenceClock) {
    push_op(
        out,
        ModuleWrite::JsonSet {
            key: cadence_key(c.id),
            value: serde_json::to_value(c).expect("cadence serializes"),
        },
    );
}
pub(crate) fn persist_contract(
    out: &mut Outbox,
    c: &crate::contract::EconomicContract,
    created_by: Option<ObjId>,
    filed_salvage_claim: bool,
) {
    let mut value = serde_json::to_value(c).expect("contract serializes");
    if let Some(obj) = value.as_object_mut() {
        if let Some(creator) = created_by {
            obj.insert("created_by".to_string(), serde_json::json!(creator.0));
        }
        if filed_salvage_claim {
            obj.insert("salvage_claim".to_string(), serde_json::json!(true));
        }
    }
    push_op(
        out,
        ModuleWrite::JsonSet {
            key: contract_key(c.id),
            value,
        },
    );
}
pub(crate) fn persist_escalation(out: &mut Outbox, e: &crate::escalation::Escalation) {
    push_op(
        out,
        ModuleWrite::JsonSet {
            key: crate::escalation::escalation_key(e.id),
            value: serde_json::to_value(e).expect("escalation serializes"),
        },
    );
}
pub(crate) fn delete_key(out: &mut Outbox, key: SmolStr) {
    push_op(out, ModuleWrite::Del { key });
}
pub(crate) fn persist_meta(out: &mut Outbox, meta: serde_json::Value) {
    push_op(
        out,
        ModuleWrite::JsonSet {
            key: SmolStr::new_static(META_KEY),
            value: meta,
        },
    );
}
/// Wrap the journal `Ledger::append` write in the economy namespace.
pub(crate) fn persist_journal(out: &mut Outbox, op: ModuleWrite) {
    push_op(out, op);
}

// ---- the authorization bridge ---------------------------------------------

/// The economy capability an actor must hold to move value on a scoped account.
#[must_use]
pub fn post_capability() -> CapabilityId {
    CapabilityId::new("economy.account.post").expect("valid capability id")
}

/// Whether an approver still exists as a live world object (not missing, not
/// `GOING`) — the liveness half of [`AuthEval::authorize_approver`].
#[must_use]
fn approver_live(w: &World, who: ObjId) -> bool {
    w.get(who)
        .is_some_and(|o| !o.flags.contains(mush_core::Flags::GOING))
}

/// Staff: `SIM_ADMIN` or `Royalty` — the one staff predicate the whole crate uses.
#[must_use]
pub(crate) fn is_staff(w: &World, who: ObjId) -> bool {
    perm::has_power(w, who, Powers::SIM_ADMIN) || perm::has_role(w, who, Role::Royalty)
}

/// Whether `actor` currently holds `capability` on `scope` (`AuthRequest.amount:
/// None` — these are not amount-carrying operations, and a `GrantLimit` on a
/// non-amount capability never authorizes, by design).
#[must_use]
pub(crate) fn holds_capability(
    w: &World,
    actor: ObjId,
    capability: &str,
    scope: OrgScopeId,
) -> bool {
    let Some(capability) = CapabilityId::new(capability) else {
        return false;
    };
    let req = AuthRequest {
        actor,
        capability,
        scope,
        now: w.now(),
        amount: None,
    };
    authorize_in_world(w, &req).is_allow()
}

/// Invariant 18's **seam half**: a scoped resource's scope must exist, belong to
/// the organization named in its owner, and be `Active` — with that organization
/// `Active` too. The pure engine proves only the structural half (`scope: Some` ⇒
/// the owner is an organization); which organization, and whether it is live, is a
/// question only the org state can answer.
#[must_use]
pub(crate) fn scope_coherent(w: &World, scope: Option<OrgScopeId>, owner: &PrincipalId) -> bool {
    let Some(sid) = scope else { return true };
    let PrincipalId::Organization(org) = owner else {
        return false;
    };
    let Some(store) = w.module_state::<mush_org::OrgStore>() else {
        return false;
    };
    let state = store.state();
    let Some(sc) = state.scope(sid) else {
        return false;
    };
    if sc.org != *org || sc.status != ScopeStatus::Active {
        return false;
    }
    state
        .org(*org)
        .is_some_and(|o| o.status == OrgStatus::Active)
}

/// An object plus everything it transitively contains, depth-capped — what the
/// destroy gate must clear (§4.9: contents are dispersed, not destroyed, but a
/// container full of titled goods is still not a thing you may delete).
#[must_use]
pub(crate) fn subtree(w: &World, root: ObjId) -> Vec<ObjId> {
    let mut out = vec![root];
    let mut frontier = vec![root];
    for _ in 0..MAX_CONTAINMENT_DEPTH {
        let mut next = Vec::new();
        for id in frontier.drain(..) {
            for &c in w.contents_of(id) {
                if !out.contains(&c) {
                    out.push(c);
                    next.push(c);
                }
            }
        }
        if next.is_empty() {
            break;
        }
        frontier = next;
    }
    out
}

/// Whether an org compartment may still **receive** value (§4.4). A `Dissolving`
/// org must be able to take final settlement — that is what dissolving *is* — while
/// a `Suspended` or `Closed` one must not, and neither may a compartment whose org
/// has vanished. An unscoped account takes credit freely, as in E2.
///
/// `pub(crate)` since the E4b1 verify fold (S1): the sweep's `ObligationAuth` asks
/// the **same** question rather than a second, weaker one of its own.
#[must_use]
pub(crate) fn credit_allowed(w: &World, account: &Account) -> bool {
    if account.scope.is_none() {
        return true;
    }
    let PrincipalId::Organization(org) = &account.owner else {
        return false;
    };
    let Some(store) = w.module_state::<mush_org::OrgStore>() else {
        return false;
    };
    store
        .state()
        .org(*org)
        .is_some_and(|o| matches!(o.status, OrgStatus::Active | OrgStatus::Dissolving))
}

/// Bridges the injected [`AuthEval`] to the live org authorization engine (R-D4).
/// Money-safe defaults: receiving value needs no authority beyond a live
/// compartment; you may move your own unscoped account; a scoped (org) account
/// defers to the live org policy; a system source/sink debit is **staff**.
pub(crate) struct WorldAuth<'a> {
    pub(crate) w: &'a World,
}

impl AuthEval for WorldAuth<'_> {
    fn authorize(&self, actor: &PrincipalId, account: &Account, delta: Amount) -> bool {
        let staff = matches!(actor, PrincipalId::Object(o) if is_staff(self.w, *o));
        // A credit (receiving value) needs no authority — but §4.4 gates WHICH
        // compartment may receive: dissolving settles, suspended/closed does not.
        if !delta.is_negative() {
            return credit_allowed(self.w, account);
        }
        // A6 — **the mint/burn gate, in the bridge**. A negative delta on a
        // registered system source/sink creates money out of nothing, so it is
        // staff, full stop. E2 left this to "the command layer", which fails OPEN
        // the moment `econ_pay`'s owner guard relaxes for divisional wallets (it
        // did, one function below): a non-staff payer naming a faucet as `from`
        // would have minted. The check belongs where every path passes.
        if matches!(account.owner, PrincipalId::System(_)) {
            return staff;
        }
        // Staff may post attributed moves on any other account (corrections, admin).
        if staff {
            return true;
        }
        // Org-scoped → the live org policy decides (E1 capability + amount limit),
        // and only over a LIVE compartment: §4.4 requires the org `Active` and the
        // scope `Active` for a debit. `scope_coherent` proves both, plus that the
        // scope really belongs to the owning org (invariant 18's seam half); org's
        // own `authorize` denies `Inactive` on the same facts after E3b2, so this is
        // defence in depth, not the only lock.
        // E6b (DL-11), tightened by its own verify fold (M4): **an organization acts
        // for itself on its own live compartment, and on nothing else.** The only
        // plans whose actor is an `Organization` are built inside this crate — no
        // command can construct one, because every command's actor is
        // `PrincipalId::Object(ctx.actor)` — and today the only producer is
        // `accept_contract_as`, gated on the wiring-frozen `PartyCap::Accept` table.
        //
        // It sits **above** the scope branch on purpose: below it, an *unscoped*
        // org-owned account fell through to `*actor == account.owner`, which was
        // written when no `Organization` could ever be an actor and would have
        // admitted a `Suspended` org with no liveness check at all. The account's own
        // `ApprovalRule` is untouched and still binds — `evaluate_approvals` asks it
        // independently of this — so a windowed or thresholded vendor treasury still
        // escalates rather than paying.
        if let PrincipalId::Organization(_) = actor {
            let Some(scope) = account.scope else {
                return false;
            };
            return *actor == account.owner && scope_coherent(self.w, Some(scope), &account.owner);
        }
        if let Some(scope) = account.scope {
            let PrincipalId::Object(obj) = actor else {
                return false;
            };
            if !scope_coherent(self.w, Some(scope), &account.owner) {
                return false;
            }
            let amount = delta.minor().checked_abs().unwrap_or(i64::MAX);
            let req = AuthRequest {
                actor: *obj,
                capability: post_capability(),
                scope,
                now: self.w.now(),
                amount: Some(amount),
            };
            return authorize_in_world(self.w, &req).is_allow();
        }
        // Unscoped → own it. An unscoped **org**-owned account never reaches here:
        // the arm above returns `false` for one, deliberately (M4).
        *actor == account.owner
    }

    /// Invariants 19–20 (§4.4). Staff allow; otherwise the actor is the
    /// `title_owner`, or holds the op's capability on the asset's (live, coherent)
    /// org compartment. `Title` and `Encumber` are **staff-only in E3**;
    /// `Release(Lien)` is additionally open to its own creditor, `Release(Disputed)`
    /// is staff.
    fn authorize_asset(
        &self,
        actor: &PrincipalId,
        asset: Option<&EconomicAsset>,
        op: &AssetOp,
    ) -> bool {
        let PrincipalId::Object(a) = actor else {
            return false;
        };
        let staff = is_staff(self.w, *a);
        match op {
            // Creating a title mints a compartment binding; never an incoherent one,
            // staff or not (invariant 18's seam half).
            AssetOp::Title { owner, scope, .. } => staff && scope_coherent(self.w, *scope, owner),
            AssetOp::Encumber { .. } => staff,
            AssetOp::Release { encumbrance, .. } => {
                staff
                    || matches!(encumbrance,
                        crate::record::Encumbrance::Lien { creditor, .. } if creditor == actor)
            }
            // E6b (D-E6-18, §11 q10): the ONE relaxation of invariant 19. Exactly
            // three may file a theft report — the **title owner**, an organization
            // holding the new `asset.insure` capability on the asset's live
            // compartment, and **staff** ("an appropriate authority"). Everyone
            // else, including the assignee and a co-located holder, is refused:
            // possession is not standing to claim a theft.
            //
            // The claimant a report names is not free either: the filer claims for
            // themselves, or for the org whose insurance capability they hold.
            AssetOp::ReportStolen { claimant, .. } => {
                let Some(asset) = asset else { return false };
                // The claimant is never free input — and (E6b verify fold, M6) it is
                // never the *filer* either. `claimant == actor` was an escape hatch:
                // a person holding `asset.insure` on an org's compartment could
                // record a `Disputed` claim in **their own** name on the org's asset,
                // which blocks a title transfer and, for a covert report, hands the
                // visibility to them rather than to the insurer. A theft report is a
                // claim about a **title**, so it names that title's owner and nobody
                // else. `@asset/stolen` already derives it that way.
                if *claimant != asset.title_owner {
                    return false;
                }
                staff
                    || asset.title_owner == *actor
                    || self.scoped_capability(asset.scope, &asset.title_owner, "asset.insure", *a)
            }
            // E6b independent verify fold (M7): **staff.** Cataloguing declares what
            // a thing *is*, and catalogue-keyed rules price from it — the fence
            // baseline first — so it is the same bar `AssetOp::Title` sets for
            // writing the reference in the first place (invariant 20's seam half),
            // not the `asset.title.transfer` bar the catch-all below would have
            // given it. A ruleset that mints its own titles through
            // [`issue_title`]'s registered system principal declares the catalogue
            // in that same `Title` op.
            AssetOp::SetCatalog { .. } => staff,
            // E7 cut 3: abandonment is the **owner's own** unilateral act, so
            // it takes exactly the bar the catch-all below would give it —
            // stated explicitly because a title-destroying verb should never
            // rest on a default. Staff, the title owner, or
            // `asset.title.transfer` on the asset's live compartment.
            AssetOp::Abandon { .. } => {
                let Some(asset) = asset else { return false };
                staff
                    || asset.title_owner == *actor
                    || self.scoped_capability(
                        asset.scope,
                        &asset.title_owner,
                        "asset.title.transfer",
                        *a,
                    )
            }
            _ => {
                let Some(asset) = asset else { return false };
                if staff || asset.title_owner == *actor {
                    return true;
                }
                let capability = match op {
                    AssetOp::Assign { .. } | AssetOp::Unassign { .. } => "asset.assign",
                    _ => "asset.title.transfer",
                };
                self.scoped_capability(asset.scope, &asset.title_owner, capability, *a)
            }
        }
    }

    /// The destination half of D-E3-12: title carries liabilities, so receiving is
    /// not free the way a money credit is. To an org → `asset.title.transfer` on
    /// `to_scope`, which must be present and belong to that org. To an object
    /// principal → the actor IS that principal, or staff.
    fn authorize_title_receipt(
        &self,
        actor: &PrincipalId,
        to: &PrincipalId,
        to_scope: Option<OrgScopeId>,
    ) -> bool {
        let PrincipalId::Object(a) = actor else {
            return false;
        };
        let staff = is_staff(self.w, *a);
        match to {
            PrincipalId::Organization(_) => {
                let Some(scope) = to_scope else { return false };
                if !scope_coherent(self.w, Some(scope), to) {
                    return false;
                }
                staff || holds_capability(self.w, *a, "asset.title.transfer", scope)
            }
            // A non-org principal carries no compartment (the pure engine refuses a
            // scope here too; this is the belt).
            PrincipalId::Object(_) => to_scope.is_none() && (actor == to || staff),
            PrincipalId::System(_) => to_scope.is_none() && staff,
        }
    }

    /// Vault policy (§4.4): the vault's owner, `vault.deposit`/`vault.withdraw` on
    /// its compartment, or staff. Vault ops never consult title (D5).
    fn authorize_vault(&self, actor: &PrincipalId, vault: &Vault, op: &CustodyOp) -> bool {
        let PrincipalId::Object(a) = actor else {
            return false;
        };
        if is_staff(self.w, *a) || vault.owner == *actor {
            return true;
        }
        // E6b: **the contract is the consent** (D-E4-8's rule, applied to custody).
        // A `DepositInto` condition on a **live** contract says both sides agreed
        // that exact object goes into that exact vault, so a party performing it
        // needs no standing capability on the counterparty's compartment — which
        // they could never have, and without which `DepositInto` was undeliverable
        // wherever the vault was not the depositor's own.
        //
        // It is as narrow as the lock it reads: `custody_lock` is derived from
        // `Active`/`ReadyToSettle` contracts' own frozen conditions, so it is `None`
        // before the deal is in force (which is D-E6-9's refusal) and `None` again
        // the moment it ends; the object and the vault must both be the ones the
        // consent surface names; and the actor must be a party to it (or act for
        // one). It authorizes a **deposit** and never a withdrawal — taking
        // something out of somebody's vault is not something a contract's existence
        // could ever license.
        if let CustodyOp::Deposit { object, vault: v } = op
            && *v == vault.id
            && let Some(store) = self.w.module_state::<EconomyStore>()
            && let Some(id) = store.snapshot().custody_lock(*object, *v)
            && let Some(c) = store.snapshot().contract(id)
            && c.consent.managed.is_none()
            && c.consent.parties.iter().any(|p| self.acts_for(actor, p))
        {
            return true;
        }
        let capability = match op {
            CustodyOp::Deposit { .. } => "vault.deposit",
            CustodyOp::Withdraw { .. } => "vault.withdraw",
        };
        self.scoped_capability(vault.scope, &vault.owner, capability, *a)
    }

    /// Invariant 14: pointing maintenance at an account means "may DEBIT it".
    /// Crediting is free, so a zero-delta probe through [`AuthEval::authorize`]
    /// proves nothing — and a `System` faucet/sink is staff-only either way (A6).
    fn authorize_maintenance(&self, actor: &PrincipalId, account: &Account) -> bool {
        let PrincipalId::Object(a) = actor else {
            return false;
        };
        if is_staff(self.w, *a) {
            return true;
        }
        if matches!(account.owner, PrincipalId::System(_)) {
            return false;
        }
        if *actor == account.owner && account.scope.is_none() {
            return true;
        }
        self.scoped_capability(account.scope, &account.owner, "economy.account.post", *a)
    }

    /// Invariant 17 / §4.4 — **re-run LIVE at every post**, never captured at
    /// approve time (A5): an approver who has since lost the capability, the role,
    /// or their place in the named set simply stops counting.
    ///
    /// The two policies ask different questions:
    ///
    /// - **`Threshold`** asks about standing: `economy.account.approve` on the
    ///   account's compartment (staff pass it by fiat), plus — for
    ///   `from_role: Some(r)` — a live `OrgMembership` in that org carrying `r`
    ///   (D-E3-11: role approval needs a REAL membership, not a cosmetic title).
    /// - **`NamedSet`** asks about identity: is this person one of the people staff
    ///   named? Membership in the set is necessary AND sufficient — naming a set is
    ///   itself the authorization, which is why the named need no grant and why
    ///   **staff do not qualify unless named** (staff-in-general is not a person).
    ///   §4.5 pairs this with a view of the request's accounts for its lifetime, so
    ///   a named approver can see what they are signing.
    ///
    /// `OneAuthorizedActor` qualifies nobody: it is inert (the one authorized actor
    /// is the poster, and four-eyes bars them), which is why `@account/approval`
    /// refuses to store it (A11).
    fn authorize_approver(
        &self,
        approver: ObjId,
        account: &Account,
        policy: &ApprovalPolicy,
    ) -> bool {
        self.qualifies(approver, account, policy, is_staff(self.w, approver))
    }

    /// Invariant 25 / E4a's handoff: **`authorize_hold` decides everything about who
    /// may touch a reservation.** The beneficiary captures, the placer (or the
    /// beneficiary, or debit authority on the account, or staff) releases, and the
    /// sweep — and only the sweep — expires.
    ///
    /// Three deliberate absences:
    ///
    /// - **`Hold.holder` is never consulted.** It is a caller-chosen idempotency key,
    ///   an attribution label and nothing more (E4a verify fold, finding 8).
    /// - **Plain debit authority does not capture, and does not release a reservation
    ///   that was made TO someone** (E4b1 verify fold, A1). Releasing hands the money
    ///   back to the account it was reserved on, which takes nothing from anyone —
    ///   *unless* the reservation has a beneficiary, in which case it takes away
    ///   exactly the thing that was promised to them. E4b1 shipped the fallback
    ///   unconditionally, so the payer could destroy their own escrow with their own
    ///   wallet rights and the payee's guarantee was worth nothing. The fallback now
    ///   applies only to a **beneficiary-less** hold; a hold made *to* someone is
    ///   released by that beneficiary (or anyone who acts for them), by its placer, or
    ///   by staff.
    /// - **`Place` is not answered here.** The engine asks it as debit authority on
    ///   the account through [`AuthEval::authorize`] (a reservation is a promise to
    ///   pay); a `Place` reaching this method at all would be a shape the engine does
    ///   not produce, so it fails closed.
    fn authorize_hold(&self, actor: &PrincipalId, hold: &Hold, op: &HoldOp) -> bool {
        // **Escrow is the contract's, and only the contract's** (E4b1 verify fold's
        // E4b2 handoff, §4.8). A reservation whose purpose is a contract's escrow is
        // released by that contract's own refund path, captured by its own
        // settlement, and touched by nothing else — not by its placer, not by the
        // beneficiary, not by staff, and not by the sweep. `ContractAuth` is the only
        // authority that answers `true` for one, and it is reachable only through
        // `post_with(.., PostAuth::Injected(..))` from inside this crate.
        //
        // Without this the placer clause below was an open door: the accepting party
        // places their own escrow, so they would have been able to release it the
        // instant afterwards and leave a live contract standing on nothing.
        //
        // **An engine-owned reservation namespace is the same rule one step out**
        // (E7 cut 9 independent verify fold, C2; decision E2(a)). A campaign bond is
        // a `Reservation`, not an `Escrow` — there is no contract — and the clause
        // above therefore let its *placer* (`@hold/release`) and its *beneficiary*
        // (`@hold/capture`) end it out of band, with no campaign transition, nothing
        // paused and nothing paged. The namespaces in
        // [`ENGINE_OWNED_RESERVATIONS`] are settled by the engine that placed them
        // and by nothing else; see [`settle_engine_reservation`].
        if matches!(hold.purpose, crate::record::HoldPurpose::Escrow { .. })
            || is_engine_owned_reservation(&hold.purpose)
        {
            return false;
        }
        match op {
            HoldOp::Place { .. } => false,
            HoldOp::Capture { .. } => {
                let Some(beneficiary) = &hold.beneficiary else {
                    // A reservation for nobody in particular has no one who may spend
                    // it — it can only be released or aged out.
                    return false;
                };
                self.acts_for(actor, beneficiary)
            }
            HoldOp::Release { .. } => {
                if *actor == hold.placed_by {
                    return true;
                }
                // A promise made TO someone is theirs to give back, not the payer's
                // to take back (A1): with a beneficiary, the beneficiary (or whoever
                // acts for them, staff included) is the only other releaser.
                if let Some(beneficiary) = &hold.beneficiary {
                    return self.acts_for(actor, beneficiary);
                }
                let Some(store) = self.w.module_state::<EconomyStore>() else {
                    return false;
                };
                let Some(account) = store.snapshot().account(hold.account) else {
                    return false;
                };
                let Some(probe) = hold.amount.checked_neg() else {
                    return false;
                };
                self.authorize(actor, account, probe)
            }
            // Expiry is the scheduler's act, not a player verb: only the sweep's own
            // system principal, and the engine additionally requires the sweep cause.
            HoldOp::Expire { .. } => *actor == sweep_principal(),
        }
    }

    /// Who currently qualifies as an attestor (E4b2). Re-run **live** at settlement,
    /// exactly like [`AuthEval::authorize_approver`] (E3's A5 rule).
    ///
    /// E4b1 left this at the trait default (`false`), which was invisible until
    /// contracts went live and then would have been a quiet money bug in the wrong
    /// direction: a `Capability` or `Staff` attestation, which `reverify` re-qualifies
    /// through this method, could never re-qualify, so a contract satisfied by one
    /// could never settle at all.
    ///
    /// - `Party(p)`: the actor **is** `p` when `p` is a person, and **acts for** `p`
    ///   when `p` is an organization (E4b2 verify fold, A3). The identity rule reads
    ///   well — "somebody else's word is not theirs" — and it stays, for people. But
    ///   `p` is a `PrincipalId`, and an **organization never types a command**: a
    ///   contract attested by `party:org:Ironhold` could be satisfied by nobody at
    ///   all, so its escrow sat until the deadline with the org's own officers locked
    ///   out. For that case the question is the same one `may_view_hold` and every
    ///   capture ask (E4b1's A2). The *record* still names the party, not the officer
    ///   (`contract_attest`), so a party attestation still stands once given.
    /// - `Capability { scope, capability }`: the capability, live, on a live
    ///   compartment — the ordinary org question. A capability set with no scope
    ///   qualifies nobody (there is no compartment to hold it on).
    /// - `Staff`: the staff predicate the whole crate uses.
    /// - `Canon { .. }`: never a principal. A canon attestation is recorded by E4c's
    ///   observer from a canon event, and `reverify` matches it on kind and source
    ///   without asking this method at all.
    fn authorize_attestor(&self, actor: &PrincipalId, set: &crate::AttestorSet) -> bool {
        match set {
            crate::AttestorSet::Party(p) => match p {
                // A person's word is their own: naming a party means somebody else's
                // assertion is not theirs, staff included (staff have
                // `@contract/resolve` for what they legitimately need here).
                PrincipalId::Object(_) => actor == p,
                // An organization types nothing. Whoever may spend its money speaks
                // for it — the same predicate `may_view_hold` and every capture ask.
                PrincipalId::Organization(_) => actor == p || self.acts_for(actor, p),
                PrincipalId::System(_) => false,
            },
            crate::AttestorSet::Capability { scope, capability } => {
                let (PrincipalId::Object(a), Some(scope)) = (actor, scope) else {
                    return false;
                };
                let req = AuthRequest {
                    actor: *a,
                    capability: capability.clone(),
                    scope: *scope,
                    now: self.w.now(),
                    amount: None,
                };
                authorize_in_world(self.w, &req).is_allow()
            }
            crate::AttestorSet::Staff => {
                matches!(actor, PrincipalId::Object(o) if is_staff(self.w, *o))
            }
            crate::AttestorSet::Canon { .. } => false,
        }
    }

    fn scope_coherent(&self, scope: Option<OrgScopeId>, owner: &PrincipalId) -> bool {
        scope_coherent(self.w, scope, owner)
    }
}

impl WorldAuth<'_> {
    /// [`AuthEval::authorize_approver`] without what staff may approve for being staff.
    pub(crate) fn approver_by_right(
        &self,
        approver: ObjId,
        account: &Account,
        policy: &ApprovalPolicy,
    ) -> bool {
        self.qualifies(approver, account, policy, false)
    }

    /// Whether `approver` counts under `policy`, where `staff` passes the question of standing.
    fn qualifies(
        &self,
        approver: ObjId,
        account: &Account,
        policy: &ApprovalPolicy,
        staff: bool,
    ) -> bool {
        // Liveness first, for both policies: a recorded approval is re-qualified at
        // post time, and a destroyed approver qualifies for nothing. The `Threshold`
        // arm fails closed anyway (a dead object holds no capability and no live
        // membership), but `NamedSet` asks only about identity — and an id in a
        // stored set outlives the person, so a destroyed named approver's recorded
        // approval would keep counting forever (A5).
        if !approver_live(self.w, approver) {
            return false;
        }
        match policy {
            ApprovalPolicy::OneAuthorizedActor => false,
            ApprovalPolicy::NamedSet { actors, .. } => actors.contains(&approver),
            ApprovalPolicy::Threshold { from_role, .. } => {
                let base = staff
                    || account.scope.is_some_and(|s| {
                        scope_coherent(self.w, Some(s), &account.owner)
                            && holds_capability(self.w, approver, "economy.account.approve", s)
                    });
                if !base {
                    return false;
                }
                let Some(role) = from_role else { return true };
                let Some(scope) = account.scope else {
                    return false;
                };
                let Some(store) = self.w.module_state::<mush_org::OrgStore>() else {
                    return false;
                };
                let state = store.state();
                let Some(sc) = state.scope(scope) else {
                    return false;
                };
                state
                    .membership(sc.org, approver)
                    .is_some_and(|m| m.status == MembershipStatus::Active && m.roles.contains(role))
            }
        }
    }

    /// The capability path: a live, coherent compartment plus the capability on it.
    fn scoped_capability(
        &self,
        scope: Option<OrgScopeId>,
        owner: &PrincipalId,
        capability: &str,
        actor: ObjId,
    ) -> bool {
        let Some(scope) = scope else { return false };
        scope_coherent(self.w, Some(scope), owner)
            && holds_capability(self.w, actor, capability, scope)
    }

    /// Whether `actor` may commit `asset` to a contract's `TitleTransfer`
    /// deliverable against `asset`'s actual compartment (P2-MOD-1).
    ///
    /// - A wiring-authorized `Organization` actor (`accept_contract_as` /
    ///   `accept_contract_standing`) acts for its own assets on live, coherent
    ///   compartments (or unscoped org assets it directly owns).
    /// - An `Object` actor must be staff, the personal `title_owner`, or hold
    ///   `asset.title.transfer` on `asset.scope` — never a sibling or child
    ///   compartment's `contract.accept` grant.
    pub(crate) fn authorize_title_transfer(
        &self,
        actor: &PrincipalId,
        asset: &EconomicAsset,
        to: &PrincipalId,
    ) -> bool {
        let op = AssetOp::TransferTitle {
            object: asset.object,
            to: to.clone(),
            to_scope: None,
        };
        match actor {
            PrincipalId::Organization(_) => {
                asset.title_owner == *actor
                    && scope_coherent(self.w, asset.scope, &asset.title_owner)
            }
            PrincipalId::Object(_) => self.authorize_asset(actor, Some(asset), &op),
            PrincipalId::System(_) => false,
        }
    }

    /// Whether `actor` may pledge `asset` as a contract's `Collateral` (or
    /// lease) deliverable against `asset`'s actual compartment (P2-MOD-1).
    ///
    /// Mirrors title-disposal authority on `asset.scope` (`asset.title.transfer`
    /// on the asset's live compartment, personal title owner, staff, or a
    /// wiring-authorized org actor for its own live asset), preventing a
    /// sub-compartment `contract.accept` grant from encumbering assets in
    /// another compartment or root treasury.
    pub(crate) fn authorize_collateral(&self, actor: &PrincipalId, asset: &EconomicAsset) -> bool {
        match actor {
            PrincipalId::Organization(_) => {
                asset.title_owner == *actor
                    && scope_coherent(self.w, asset.scope, &asset.title_owner)
            }
            PrincipalId::Object(a) => {
                if is_staff(self.w, *a) || asset.title_owner == *actor {
                    return true;
                }
                self.scoped_capability(asset.scope, &asset.title_owner, "asset.title.transfer", *a)
            }
            PrincipalId::System(_) => false,
        }
    }

    /// Whether `actor` acts **for** `who` — the beneficiary question a capture asks,
    /// and (E4b1 verify fold, A2) the same question `may_view_hold` asks, so that
    /// seeing a reservation and spending it can never come apart.
    ///
    /// An object principal is acted for by itself, by anyone who MUSH-controls it,
    /// or by staff. An organization is acted for by a holder of the spending
    /// capability on its root compartment (`economy.account.post` — the E3
    /// vocabulary's spending entry; no new capability is minted, because "may spend
    /// the org's money" is exactly the right to turn its escrow into a payment) or by
    /// staff.
    ///
    /// A **system** principal is acted for by **nobody, staff included** (A3). The
    /// `System` arm sits above the staff short-circuit deliberately: a `System`
    /// beneficiary is an internal settlement authority ([`crate::ContractAuth`]'s,
    /// and E4b2's), and a staffer who could capture one from a command would be
    /// spending a contract's escrow by hand, outside the settlement that is supposed
    /// to be the only thing that can. Staff have `@econ/mint` and `@econ/reverse` for
    /// what they legitimately need here.
    pub(crate) fn acts_for(&self, actor: &PrincipalId, who: &PrincipalId) -> bool {
        let PrincipalId::Object(a) = actor else {
            return false;
        };
        if matches!(who, PrincipalId::System(_)) {
            return false;
        }
        is_staff(self.w, *a) || self.acts_for_by_right(*a, who)
    }

    /// [`Self::acts_for`] without what staff may do for being staff: the question of whose
    /// business it is, where the other is who may act on it.
    pub(crate) fn acts_for_by_right(&self, a: ObjId, who: &PrincipalId) -> bool {
        match who {
            PrincipalId::Object(o) => a == *o || mush_core::perm::controls(self.w, a, *o),
            PrincipalId::Organization(org) => {
                let Some(store) = self.w.module_state::<mush_org::OrgStore>() else {
                    return false;
                };
                let Some(root) = store.state().org(*org).map(|o| o.root_scope) else {
                    return false;
                };
                scope_coherent(self.w, Some(root), who)
                    && holds_capability(self.w, a, "economy.account.post", root)
            }
            PrincipalId::System(_) => false,
        }
    }
}

/// The system principal every economy **sweep** post is attributed to (§4.3). It is
/// not a faucet and owns no account: `WorldAuth` grants it exactly one thing — the
/// right to age a hold out past its own deadline — and the engine independently
/// requires the `Internal { kind: "hold.expire" }` cause for that op (invariant 24).
///
/// Nothing constructs this from player input, and the E4b1 verify fold made that
/// exact (A3, S9):
///
/// - No command builds a plan whose `actor` is a system principal, and this
///   constructor is now `pub(crate)`, so no other crate can name the sweep either.
/// - `parse_principal` does accept `sys:<name>` — `@account/system` and `@econ/mint`
///   name one, and so may `@hold/place for=`. Every such verb is **staff-only** and
///   resolves the name against a **registered** system account first, so a player
///   cannot conjure a system beneficiary and staff cannot conjure one that does not
///   already exist. (`@econ/mint`'s "the source must be a system account" holds by
///   that usage, not structurally — E2-C159, fix-during: resolve `<sysacct>` through
///   the registered system accounts or check `owner == System` in the command.)
/// - Nobody acts for a `System` principal, staff included ([`WorldAuth::acts_for`]),
///   so a reservation held for one is capturable only through an internal settlement
///   authority — never from a command.
#[must_use]
pub(crate) fn sweep_principal() -> PrincipalId {
    PrincipalId::System(
        mush_org::SystemPrincipalId::new("economy.sweep").expect("valid system principal"),
    )
}

// ---- instrument + account creation (non-money writes) ---------------------

/// Register an instrument definition. Not money — a normal write. The caller has
/// validated the scale ≤ [`crate::MAX_SCALE`].
///
/// **Create-only** (look-back fold, E2-C18). This used to upsert, so a second call
/// with the same id replaced the live definition — and since nothing else ever writes
/// an instrument doc, that was the one route by which `status` could become
/// `Suspended` or `Retired` (or `scale` and the negative policy change) under every
/// account of that instrument, with no verb, no journal line and no page. A
/// registered id is refused; the command and the WoD boot each still check first so
/// their own messages stay readable.
///
/// # Errors
///
/// [`EconomyError::InstrumentExists`] for an id already registered;
/// [`EconomyError::EconomyFrozen`] when the module is not loaded.
pub fn register_instrument(ctx: &mut Ctx<'_>, def: InstrumentDef) -> Result<(), EconomyError> {
    let store = ctx
        .w
        .module_state_mut::<EconomyStore>()
        .ok_or(EconomyError::EconomyFrozen)?;
    if store.snapshot.instrument(&def.id).is_some() {
        return Err(EconomyError::InstrumentExists(def.id));
    }
    store.snapshot.put_instrument(def.clone());
    persist_instrument(ctx.out, &def);
    Ok(())
}

// ---- the layered-module suspension seam (look-back fold, D-LBK-1) ---------

/// **Hold an obligation out of the due pool under `key`** — the seam a layered
/// module uses when it must guarantee that a period is never charged while it
/// decides something (housing's fail-closed quarantine is the first caller).
///
/// The obligation carries a **set** of holders ([`crate::Obligation::suspensions`]);
/// it leaves the due pool the moment the first holder arrives and returns only when
/// the last one releases, so a module's release can never lift the ladder's own
/// page-suspension or a staff suspension, and neither of those can lift the module's
/// ([`crate::SuspensionKey`]). Every period that falls due while it is held is
/// forgiven as it falls due, `Forgiven { cause: Suspension }`, by the sweep — nothing
/// is charged and nothing is left for the release to charge.
///
/// Applied to the in-memory record **synchronously** and queued in the caller's own
/// batch (at boot, the boot batch), so the sweep can never see the obligation as due
/// first. Idempotent: a key already held changes nothing.
///
/// # Errors
///
/// [`EconomyError::NoSuchObligation`]; [`EconomyError::ObligationTerminal`] for a
/// `Cancelled`/`Satisfied` obligation (nobody's to suspend);
/// [`EconomyError::EconomyFrozen`] when the module is not loaded.
pub fn suspend_obligation(
    ctx: &mut Ctx<'_>,
    id: ObligationId,
    key: crate::obligation::SuspensionKey,
) -> Result<(), EconomyError> {
    let now = ctx.w.now();
    let next = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        let o = store
            .snapshot()
            .obligation(id)
            .ok_or(EconomyError::NoSuchObligation(id))?;
        if matches!(
            o.status,
            crate::obligation::ObligationStatus::Cancelled
                | crate::obligation::ObligationStatus::Satisfied
        ) {
            return Err(EconomyError::ObligationTerminal(id));
        }
        let next = crate::obligation::hold(o, crate::obligation::SuspendReason::Held { key }, now);
        if next.revision == o.revision {
            return Ok(());
        }
        next
    };
    put_obligation(ctx, next);
    Ok(())
}

/// **Release `key`'s hold** ([`suspend_obligation`]'s other half). Returns whether the
/// obligation **returned to the due pool** — only when `key` was its last holder.
///
/// The gap since the last sweep fire is forgiven on the way back (`Forgiven {
/// Suspension }`, re-anchoring the schedule past now and consuming no period index),
/// so the next period charged is the next one to fall due. A key that holds nothing
/// is a no-op answering `false`.
///
/// # Errors
///
/// [`EconomyError::NoSuchObligation`]; [`EconomyError::EconomyFrozen`] when the
/// module is not loaded.
pub fn resume_obligation(
    ctx: &mut Ctx<'_>,
    id: ObligationId,
    key: &crate::obligation::SuspensionKey,
) -> Result<bool, EconomyError> {
    let now = ctx.w.now();
    let ic_now = ctx.w.game_now_unix();
    let (next, returned) = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        let snap = store.snapshot();
        let o = snap
            .obligation(id)
            .ok_or(EconomyError::NoSuchObligation(id))?;
        if !o.held_by(key) {
            return Ok(false);
        }
        let mut holders = o.holders();
        holders.remove(key);
        let returning = matches!(
            o.status,
            crate::obligation::ObligationStatus::Suspended { .. }
        ) && holders.is_empty();
        let mut base = o.clone();
        if returning
            && let Some(clock_now) = crate::clock::Clocks::new(now, ic_now).now_on(
                o.schedule.clock,
                snap,
                o.schedule.manual_now,
            )
        {
            let due = crate::clock::due_periods(&o.schedule, clock_now);
            if due > 0 {
                base = crate::obligation::forgive_all(
                    &base,
                    due,
                    crate::obligation::ForgiveCause::Suspension,
                    clock_now,
                );
            }
        }
        crate::obligation::release(&base, key, now)
    };
    put_obligation(ctx, next);
    Ok(returned)
}

/// Open an account (zero balance). Not money — a normal write. The `id` must come
/// from [`EconomyStore::alloc_account`].
///
/// Returns `false` without mutating or persisting anything when the economy store
/// is absent or frozen (`EconomyStore::frozen`).
pub fn open_account(ctx: &mut Ctx<'_>, account: Account) -> bool {
    let meta = {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return false;
        };
        if store.frozen {
            return false;
        }
        store.snapshot.put_account(account.clone());
        store.meta_doc()
    };
    persist_account(ctx.out, &account);
    persist_meta(ctx.out, meta);
    written(ctx.w, Written::Account(&account));
    true
}

/// Create a vault (empty). Not money and not title — a normal record write, like
/// [`open_account`]. The `id` must come from [`EconomyStore::alloc_vault`], and the
/// caller has already proved the backing is usable and unclaimed.
pub fn create_vault(ctx: &mut Ctx<'_>, vault: Vault) {
    let meta = {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return;
        };
        store.snapshot.put_vault(vault.clone());
        store.meta_doc()
    };
    persist_vault(ctx.out, &vault);
    persist_meta(ctx.out, meta);
    let before = None;
    written(
        ctx.w,
        Written::Vault {
            vault: &vault,
            before,
        },
    );
}

/// Staff recovery: set (or clear) an asset's doc-authority `frozen` latch. **Not
/// journaled** — the latch is deliberately outside every `AssetEffect` (D-E3-1), so
/// clearing it is a doc write and a lost doc rebuilds *frozen*.
///
/// It deliberately does **not** bump `revision`: `revision` is a journal-authority
/// field, and moving it here would make the doc disagree with the journal at its own
/// claimed sequence — the next boot would read the freeze itself as drift and latch
/// the whole-economy freeze (the C2 regression).
pub fn set_asset_frozen(
    ctx: &mut Ctx<'_>,
    object: ObjId,
    frozen: bool,
    reason: Option<SmolStr>,
) -> bool {
    let (prev, doc) = {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return false;
        };
        let Some(a) = store.snapshot.asset_mut(object) else {
            return false;
        };
        let prev = a.clone();
        a.frozen = frozen;
        a.frozen_reason = if frozen { reason } else { None };
        (prev, a.clone())
    };
    persist_asset(ctx.out, &doc);
    let (asset, before) = (&doc, Some(&prev));
    written(ctx.w, Written::Asset { asset, before });
    true
}

/// Set an account's doc-authority `status` (E3b2: `@account/close`, staff
/// `@account/unfreeze`). **Not journaled**, and deliberately **does not bump
/// `revision`** — the same discipline as [`set_asset_frozen`]: `revision` moves with
/// the journal (`apply` bumps it on every touched account), so nudging it from a doc
/// write would make the doc claim a state its own `last_journal_seq` never produced.
/// Returns `false` if the account is unknown.
pub fn set_account_status(
    ctx: &mut Ctx<'_>,
    id: AccountId,
    status: crate::record::AccountStatus,
) -> bool {
    let doc = {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return false;
        };
        let Some(a) = store.snapshot.account_mut(id) else {
            return false;
        };
        a.status = status;
        a.clone()
    };
    persist_account(ctx.out, &doc);
    written(ctx.w, Written::Account(&doc));
    true
}

/// Set (or clear) an account's per-account [`crate::ApprovalRule`] (staff,
/// `@account/approval`). A doc write like [`set_account_status`], and for the same
/// reason it leaves `revision` alone.
///
/// The rule is **not** part of the plan hash: an approval authorizes an intent, so
/// changing the rule never invalidates a request already collected — but the rule is
/// re-read live at every post, so raising it does take effect immediately.
///
/// The rule also says who signs, and so who follows the account while something waits. Those who were
/// to sign are told of each request before it changes, and those who are now after it.
pub fn set_account_approval(
    ctx: &mut Ctx<'_>,
    id: AccountId,
    rule: Option<crate::record::ApprovalRule>,
) -> bool {
    let now = ctx.w.now();
    let waiting: Vec<ApprovalRequest> = {
        let Some(store) = ctx.w.module_state::<EconomyStore>() else {
            return false;
        };
        let waiting = store.snapshot.pending_approvals();
        waiting
            .filter(|request| request.accounts.contains(&id))
            .cloned()
            .collect()
    };
    for request in &waiting {
        written(ctx.w, Written::Approval(request));
    }
    let doc = {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return false;
        };
        let Some(a) = store.snapshot.account_mut(id) else {
            return false;
        };
        a.approval = rule;
        let doc = a.clone();
        // E6a step 1 verify fold (D4): the rolling-window index tracks exactly the
        // accounts whose rule carries a window. A rule that gains one starts tracking
        // **now**, re-derived once from the journal tail — otherwise a treasury could
        // be emptied and then given a window that read it as having spent nothing —
        // and a rule that loses one stops being tracked at all.
        store.rebuild_debit_window(id, now);
        doc
    };
    persist_account(ctx.out, &doc);
    written(ctx.w, Written::Account(&doc));
    for request in &waiting {
        written(ctx.w, Written::Approval(request));
    }
    true
}

/// Staff recovery: set (or clear) the **whole-economy** freeze latch, and persist
/// it (the allocator `meta` doc's `frozen` field).
///
/// The latch is durable precisely so that clearing it is a decision someone makes:
/// the boot that detects drift freezes, heals the drifted projections to the
/// journal, and persists them, so nothing in the docs would ever say "frozen" again
/// — only this write does. Per-account / per-asset / per-vault unfreezing stays
/// separate (`@account/unfreeze`, `@asset/unfreeze`, `@vault/unfreeze`): clearing
/// the economy-wide latch must not silently clear the records that named which
/// resources actually need attention.
pub fn set_economy_frozen(ctx: &mut Ctx<'_>, frozen: bool) -> bool {
    let meta = {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return false;
        };
        store.frozen = frozen;
        store.meta_doc()
    };
    persist_meta(ctx.out, meta);
    true
}

/// Staff: set a vault's doc-authority status. Not journaled (same split).
pub fn set_vault_status(
    ctx: &mut Ctx<'_>,
    id: VaultId,
    status: crate::record::VaultStatus,
) -> bool {
    let doc = {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return false;
        };
        let Some(v) = store.snapshot.vault_mut(id) else {
            return false;
        };
        v.status = status;
        v.revision += 1;
        v.clone()
    };
    persist_vault(ctx.out, &doc);
    let before = None;
    written(
        ctx.w,
        Written::Vault {
            vault: &doc,
            before,
        },
    );
    true
}

/// **Re-own a vault** (doc 18 cut IC13): a doc-authority record write, like
/// [`set_vault_status`] — not journaled, `revision` bumped, persisted. The owner index
/// follows (`EconomySnapshot::put_vault`'s re-owned-vault rule); the backing and the
/// status are untouched, so the pools keyed by the vault's endpoint stay where they are.
/// Returns `false` (nothing written) when the vault is unknown or `owner` is a
/// `System` principal (nobody acts for one, so its vault could never be emptied).
///
/// A re-home moves no allocator, so only the vault document is persisted (the
/// allocator `meta` doc is [`create_vault`]'s write because `alloc_vault` moved it).
pub fn rehome_vault(
    ctx: &mut Ctx<'_>,
    id: VaultId,
    owner: PrincipalId,
    scope: Option<OrgScopeId>,
    name: SmolStr,
) -> bool {
    if matches!(owner, PrincipalId::System(_)) {
        return false;
    }
    let (prev, doc) = {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return false;
        };
        let Some(prev) = store.snapshot.vault(id).cloned() else {
            return false;
        };
        let next = Vault {
            owner,
            scope,
            name,
            revision: prev.revision.saturating_add(1),
            ..prev.clone()
        };
        // Through `put_vault`, never `vault_mut`: the owner index moves with it.
        store.snapshot.put_vault(next.clone());
        (prev, next)
    };
    persist_vault(ctx.out, &doc);
    let before = Some(&prev);
    written(
        ctx.w,
        Written::Vault {
            vault: &doc,
            before,
        },
    );
    true
}

// ---- the money seam -------------------------------------------------------

/// The result of a post.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum PostOutcome {
    /// A new transaction posted (its confirmation is strict-durable-gated).
    Posted(TransactionId),
    /// The idempotency key already resolved to this transaction (no new post).
    AlreadyPosted(TransactionId),
    /// A per-account [`crate::ApprovalRule`] fired: **nothing posted**, and this
    /// request must be satisfied before the same plan will. E3b2 mints it on the
    /// first submission and re-serves the same id on every later one (one live
    /// request per hash, A1), so re-submitting is safe and idempotent.
    NeedsApproval(ApprovalRequestId),
}

/// Post a validated plan: the whole money **and title and custody** path. Refuses
/// when the economy is frozen, validates live, performs the custody moves through
/// the resolved providers, applies, writes the atomic bundle, and gates the
/// confirmation on the strict durable ack.
///
/// **`post` is the LAST fallible call a handler may make** (§4.2 step 6, the
/// `mush_org::submit` contract). A handler that returns `Err` discards its deferred
/// persists but NOT its world mutations, so anything fallible after a successful
/// `post` can leave the world ahead of the journal. Parse and resolve everything
/// before calling it, and never `?` afterwards.
///
/// Ordering inside (§4.2): validate → custody moves (driven **only** by
/// `Prepared.custody_effects`, so an `AlreadyPosted` retry performs zero world
/// mutation) → apply + index → queue the bundle → strict gate. A provider `Err`
/// returns before the store is touched.
pub fn post(ctx: &mut Ctx<'_>, plan: &EconomyPlan) -> Result<PostOutcome, EconomyError> {
    post_with(ctx, plan, PostAuth::World)
}

/// **Whether `actor` could reserve `amount` on `account` now**, by the checks of a post that places
/// one hold. A panel asks this before the player does. An approval rule of the account is not asked:
/// the post itself files the request for one.
///
/// # Errors
///
/// As [`post`].
pub fn may_place_hold(
    w: &World,
    actor: &PrincipalId,
    account: AccountId,
    amount: Amount,
) -> Result<(), EconomyError> {
    let store = w
        .module_state::<EconomyStore>()
        .filter(|store| !store.is_frozen())
        .ok_or(EconomyError::EconomyFrozen)?;
    let auth = WorldAuth { w };
    let account = crate::engine::placeable(store.snapshot(), &auth, actor, account, amount, 0)?;
    crate::engine::covers_placement(account, amount)
}

/// Whether a deterministic idempotency key has **already resolved** to a transaction
/// (E6a verify fold, R3).
///
/// The idempotency index is the authority on "did this one-shot post already land",
/// and it survives every projection a caller keeps beside it: a ruleset's own record
/// of the mint can be corrupted, dropped at boot, or never written, and the key is
/// still spent. A caller deciding "already funded" from its own record alone is
/// deciding from a cache; this is the fact. Read-only and total — an unknown key, a
/// missing store and a frozen economy all answer `false`.
#[must_use]
pub fn idempotency_resolved(ctx: &Ctx<'_>, key: &crate::record::IdempotencyKey) -> bool {
    ctx.w.module_state::<EconomyStore>().is_some_and(|s| {
        // Doc 13 W2: through the gate — a key outside the window the filter
        // has seen is not known to be resolved here; the post decides.
        matches!(
            crate::engine::KeyGate::verdict(&s.key_gate(), s.snapshot(), key),
            crate::engine::KeyVerdict::Known(_)
        )
    })
}

/// Resolve one engine-owned receipt without posting a transaction. A receipt
/// outside the RAM window is read through the economy's existing keyed-read
/// path; callers retry after [`EconomyError::RetryShortly`]. `Ok(None)` means the
/// key is known not to have posted, not merely absent from the RAM window.
///
/// This is a ruleset API, not a player-facing disclosure check. Callers must
/// establish their own authority to expose the result, and separately check
/// reversal status before using an old receipt as proof of completed payment.
pub fn resolve_idempotency(
    ctx: &mut Ctx<'_>,
    key: &crate::record::IdempotencyKey,
) -> Result<Option<crate::record::IdempotencyRecord>, EconomyError> {
    {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .filter(|store| !store.is_frozen())
            .ok_or(EconomyError::EconomyFrozen)?;
        match crate::engine::KeyGate::verdict(&store.key_gate(), store.snapshot(), key) {
            crate::engine::KeyVerdict::Known(record) => return Ok(Some(record.clone())),
            crate::engine::KeyVerdict::Fresh => return Ok(None),
            crate::engine::KeyVerdict::Unknown => {}
        }
    }
    crate::keys::request_key_read(ctx, key);
    Err(EconomyError::RetryShortly)
}

/// Which [`AuthEval`] a post is validated against (§4.1).
///
/// [`WorldAuth`] borrows the world, and a caller holding `&mut Ctx` cannot build one
/// to hand in — so the *choice* is passed instead and the bridge is constructed
/// inside [`post_with`], where the borrow lives exactly as long as validation does.
pub(crate) enum PostAuth<'a> {
    /// The live org bridge — every player-facing post.
    World,
    /// An injected authority: the sweep's per-obligation one, and (E4b2)
    /// [`crate::ContractAuth`], whose acceptances ARE the settlement authority.
    Injected(&'a dyn AuthEval),
}

/// [`post`] with an explicit authority (§4.1). `post` is the only public entry;
/// the sweep and (E4b2) settlement reach the same validate → custody → install
/// sequence through here, so an internal post is never a second, weaker code path.
pub(crate) fn post_with(
    ctx: &mut Ctx<'_>,
    plan: &EconomyPlan,
    auth: PostAuth<'_>,
) -> Result<PostOutcome, EconomyError> {
    post_with_companions(ctx, plan, auth, Vec::new())
}

/// [`post_with`], plus **companion container docs written in the post's own batch**
/// (E4b2 verify fold, B2).
///
/// The problem it solves is `@contract/accept`. The escrow placement and the
/// acceptance are two facts about one act, and they were two writes: the post's
/// journal chunk and hold/account projections, then — separately, afterwards — the
/// contract doc carrying `escrow: [id]` and the acceptance. Lose the second and the
/// hold survives replay (it is journal authority) while the record that names it does
/// not: the payer's money is reserved to `HoldPurpose::Escrow { contract }`, which
/// `WorldAuth` refuses every op on, for a contract whose `escrow` list is empty and
/// whose settlement therefore never reaches it. Nothing anywhere could release it.
///
/// Handing the doc to the post closes that: every companion rides
/// [`install_commit`]'s batch with the journal append, and is installed into the same
/// post-image snapshot, so the two facts are durable together or neither is.
pub(crate) fn post_with_companions(
    ctx: &mut Ctx<'_>,
    plan: &EconomyPlan,
    auth: PostAuth<'_>,
    companions: Vec<crate::contract::EconomicContract>,
) -> Result<PostOutcome, EconomyError> {
    let (outcome, providers) = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        // E4c: the wiring-frozen fact table, read live. An empty table answers
        // `None` for everything, which is unknown, which is unsatisfied — exactly
        // the `NoFacts` behaviour this replaced.
        let facts = crate::facts::scoped::ContextualWorldFacts {
            ctx,
            providers: store.facts(),
        };
        let world_auth = WorldAuth { w: ctx.w };
        let auth: &dyn AuthEval = match auth {
            PostAuth::World => &world_auth,
            PostAuth::Injected(a) => a,
        };
        judge(ctx.w, plan, auth, &facts, &companions)?
    };
    // Doc 13 (W-D1): a key the gate could not decide from RAM is asked of the
    // store off the world loop; this attempt is refused as transient and the
    // answer warms the cold cache for the next one.
    if matches!(outcome, PlanResult::Refused(EconomyError::RetryShortly)) {
        crate::keys::request_key_read(ctx, &plan.idempotency);
    }
    finish(ctx, outcome, &providers, &plan.actor, companions)
}

/// **What the engine says of `plan` in the world as it is**, under `auth` and `facts`, with the
/// providers that would move its goods. Nothing is written.
fn judge(
    w: &World,
    plan: &EconomyPlan,
    auth: &dyn AuthEval,
    facts: &dyn crate::engine::FactEval,
    companions: &[crate::contract::EconomicContract],
) -> Result<(PlanResult, crate::custody::CustodyTable), EconomyError> {
    let store = w
        .module_state::<EconomyStore>()
        .ok_or(EconomyError::EconomyFrozen)?;
    if store.frozen {
        return Err(EconomyError::EconomyFrozen);
    }
    if companions
        .iter()
        .any(|c| !crate::contract::managed::legacy_contract(c, store.snapshot()))
    {
        return Err(EconomyError::ManagedContract);
    }
    // P2-MOD-10 / Invariant 18 seam guard: enforce live org/scope ownership
    // on every title creation and transfer regardless of whether `auth` is
    // `WorldAuth` or an injected authority like `ContractAuth`.
    for op in &plan.asset_ops {
        match op {
            AssetOp::Title { owner, scope, .. } if !scope_coherent(w, *scope, owner) => {
                return Err(EconomyError::ScopeOwnerMismatch);
            }
            AssetOp::TransferTitle { to, to_scope, .. } if !scope_coherent(w, *to_scope, to) => {
                return Err(EconomyError::ScopeOwnerMismatch);
            }
            _ => {}
        }
    }
    let providers = store.providers();
    let custody = WorldCustody {
        w,
        providers: providers.clone(),
    };
    let now = w.now();
    let gate = store.key_gate();
    let env = ValidateEnv {
        auth,
        custody: &custody,
        facts,
        now,
        ic_now: w.game_now_unix(),
        next_hold_id: store.peek_next_hold(),
        spent: spent_for_plan(store, plan, now),
        keys: &gate,
    };
    Ok((validate(plan, store.snapshot(), &env), providers))
}

/// **Whether [`post`] would take `plan`**, for one who only asks. A plan that needs an approval is
/// not refused, as long as there is room for its request.
pub(crate) fn would_post(ctx: &impl Asks, plan: &EconomyPlan) -> Result<(), EconomyError> {
    let w = ctx.world();
    let Some(need) = would_need(w, plan)? else {
        return Ok(());
    };
    let store = w
        .module_state::<EconomyStore>()
        .ok_or(EconomyError::EconomyFrozen)?;
    let live = store.snapshot().live_approval_for_hash(&need.plan_hash);
    if live.is_some_and(|request| w.now() < request.expires_at) {
        return Ok(());
    }
    check_room_to_ask(store, &need, &plan.actor, w.now())
}

/// The approval that [`post`] would ask for before it takes `plan`, `None` when it takes it at
/// once, and its refusal otherwise.
pub(crate) fn would_need(
    w: &World,
    plan: &EconomyPlan,
) -> Result<Option<Box<ApprovalNeed>>, EconomyError> {
    let store = w
        .module_state::<EconomyStore>()
        .ok_or(EconomyError::EconomyFrozen)?;
    let facts = crate::facts::WorldFacts {
        w,
        providers: store.facts(),
    };
    match judge(w, plan, &WorldAuth { w }, &facts, &[])?.0 {
        PlanResult::Post(_) | PlanResult::AlreadyPosted(_) => Ok(None),
        PlanResult::NeedsApproval(need) => Ok(Some(need)),
        PlanResult::Refused(e) => Err(e),
    }
}

/// **Whether the custody provider would make the move of `op` for `actor`**, for one who only asks: what
/// [`post`] finds out when it moves the thing.
pub(crate) fn would_move(
    read: &HookReadContext<'_>,
    actor: ObjId,
    op: &CustodyOp,
) -> Result<(), EconomyError> {
    let w = read.world();
    let store = w
        .module_state::<EconomyStore>()
        .ok_or(EconomyError::EconomyFrozen)?;
    let vault = store.snapshot().vault(op.vault());
    let vault = vault.ok_or(EconomyError::NoSuchVault(op.vault()))?;
    crate::custody::resolve(&store.providers, w, &vault.backing, Some(op.object()))
        .and_then(|p| match op {
            CustodyOp::Deposit { object, .. } => {
                p.check_move_into(read, actor, *object, &vault.backing)
            }
            CustodyOp::Withdraw { object, to, .. } => {
                p.check_move_out(read, actor, *object, &vault.backing, *to)
            }
        })
        .map_err(|e: CustodyError| EconomyError::Custody(e.to_string()))
}

/// What each account this plan debits or places a hold on has spent inside its
/// own [`crate::ApprovalWindow`] (E6a step 1, D-E6-21) — computed only for accounts
/// whose rule carries a window, from the store's RAM-only tail, and handed to the
/// pure engine through [`ValidateEnv::spent`].
fn spent_for_plan(
    store: &EconomyStore,
    plan: &EconomyPlan,
    now: i64,
) -> std::collections::BTreeMap<AccountId, Amount> {
    let snap = store.snapshot();
    let debited = plan
        .requested_lines
        .iter()
        .filter(|l| l.delta.is_negative())
        .map(|l| l.account)
        .chain(plan.hold_ops.iter().filter_map(|op| match op {
            HoldOp::Place { account, .. } => Some(*account),
            HoldOp::Capture { .. } | HoldOp::Release { .. } | HoldOp::Expire { .. } => None,
        }));
    let mut out = std::collections::BTreeMap::new();
    for id in debited {
        if out.contains_key(&id) {
            continue;
        }
        let Some(window) = snap
            .account(id)
            .and_then(|a| a.approval.as_ref())
            .and_then(|rule| rule.window.as_ref())
        else {
            continue;
        };
        out.insert(id, store.spent_in_window(id, now, window.period_secs));
    }
    out
}

/// Reverse transaction `target`: fetch the real original from the journal-derived
/// index and validate its inverse (so the `reverses` back-reference is engine-set,
/// never forgeable). Strict-durable-gated like any money move.
pub fn reverse(
    ctx: &mut Ctx<'_>,
    target: TransactionId,
    actor: PrincipalId,
    cause: EconomicCause,
) -> Result<PostOutcome, EconomyError> {
    let original = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        if store.frozen {
            return Err(EconomyError::EconomyFrozen);
        }
        match store.transaction(target) {
            Some(original) => original.clone(),
            // J2: known to the journal but its body has left the RAM tail — the
            // caller reaches it through the store-read seam and re-enters with
            // [`reverse_original`].
            // Doc 13 W2: an id the window evicted has no ref either, but the
            // allocator minted it and the journal has it — the same cold path.
            None if store.transaction_ref(target).is_some() || store.id_allocated(target) => {
                return Err(EconomyError::TransactionNotInMemory(target));
            }
            None => return Err(EconomyError::NoSuchTransaction(target)),
        }
    };
    reverse_original(ctx, &original, actor, cause)
}

/// [`reverse`] with the original in hand (J2): the re-entry after a cold read
/// of a transaction whose body left the RAM tail. The original is the journal's
/// own record — the completion decoded it from the chunk the index named — so
/// the `reverses` back-reference is as engine-set as on the warm path.
///
/// # Errors
/// Every reason the warm path refuses.
pub fn reverse_original(
    ctx: &mut Ctx<'_>,
    original: &EconomicTransaction,
    actor: PrincipalId,
    cause: EconomicCause,
) -> Result<PostOutcome, EconomyError> {
    let (outcome, providers) = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        if store.frozen {
            return Err(EconomyError::EconomyFrozen);
        }
        // The journal's record of the target must be the record in hand.
        match store.transaction_ref(original.id) {
            Some(r) if r.seq == original.journal_seq && r.idempotency == original.idempotency => {}
            // Doc 13 W2 (W-D6): an id the window evicted has no ref; the body came
            // from the journal's own chunk — the one the chunk map names for the
            // id — and the id is one the allocator minted.
            None if store.id_allocated(original.id)
                && store.chunk_of_id(original.id).is_some()
                && store.chunk_of_id(original.id) == store.chunk_of_seq(original.journal_seq) => {}
            _ => return Err(EconomyError::NoSuchTransaction(original.id)),
        }
        let auth = WorldAuth { w: ctx.w };
        (
            plan_reversal(
                original,
                actor.clone(),
                cause,
                store.snapshot(),
                &auth,
                &store.key_gate(),
            ),
            store.providers(),
        )
    };
    if matches!(outcome, PlanResult::Refused(EconomyError::RetryShortly)) {
        crate::keys::request_key_read(
            ctx,
            &crate::record::IdempotencyKey::reversal_of(original.id),
        );
    }
    finish(ctx, outcome, &providers, &actor, Vec::new())
}

/// Run the prepared custody moves through their resolved providers — §4.2 step 2,
/// **before** the store advances, so a refusal leaves RAM, the journal, and the
/// deferred persists all untouched.
///
/// Every backing is resolved (and every claim checked) in a read-only first pass, so
/// a mis-routed op never reaches a mutation. A plan carrying several custody ops
/// applies them in order: validation already proved standing and destination for all
/// of them against one snapshot, but a provider that nonetheless refuses the *k*-th
/// move leaves the first *k−1* applied — commands therefore build at most one.
fn run_custody_effects(
    ctx: &mut Ctx<'_>,
    prepared: &Prepared,
    providers: &crate::custody::CustodyTable,
) -> Result<(), EconomyError> {
    if prepared.custody_effects.is_empty() {
        return Ok(());
    }
    // E6b (DL-03): an unwind returning an **organization's** deposit has no world
    // object as its actor — that is precisely why the deposit was stranded before.
    // Every such effect is a `Withdraw` into the backing of a vault that principal
    // owns (the engine's `authorize_vault_home` proved it), so the mover handed to
    // the provider's `CarryAttempt` gate is that backing: the org's own vault takes
    // its property back. Every other non-object actor is still refused outright.
    let actor: Option<ObjId> = match prepared.actor {
        PrincipalId::Object(o) => Some(o),
        PrincipalId::Organization(_) | PrincipalId::System(_) => None,
    };
    if actor.is_none()
        && !prepared
            .custody_effects
            .iter()
            .all(|e| e.direction == CustodyDirection::Withdraw)
    {
        return Err(EconomyError::Custody(
            "only an object principal can move custody".into(),
        ));
    }
    let mut moves: Vec<(crate::record::CustodyRef, ObjId, CustodyDirection, ObjId)> = Vec::new();
    // The destinations that are themselves vault backings — the DL-03 home returns.
    let mut homes: std::collections::BTreeSet<ObjId> = std::collections::BTreeSet::new();
    {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        for e in &prepared.custody_effects {
            let vault = store
                .snapshot()
                .vault(e.vault)
                .ok_or(EconomyError::NoSuchVault(e.vault))?;
            if store.snapshot().is_vault_backing(e.to) {
                homes.insert(e.to);
            }
            moves.push((vault.backing.clone(), e.object, e.direction, e.to));
        }
    }
    // Read-only routing pass: no provider is invoked until every op has exactly one.
    for (backing, obj, _, _) in &moves {
        crate::custody::resolve(providers, ctx.w, backing, Some(*obj))
            .map_err(|e: CustodyError| EconomyError::Custody(e.to_string()))?;
    }
    for (backing, obj, direction, to) in moves {
        let provider = {
            let p = crate::custody::resolve(providers, ctx.w, &backing, Some(obj))
                .map_err(|e: CustodyError| EconomyError::Custody(e.to_string()))?;
            std::sync::Arc::clone(p)
        };
        let mover = actor.unwrap_or(to);
        let done = match direction {
            CustodyDirection::Deposit => provider.move_into(ctx, mover, obj, &backing),
            CustodyDirection::Withdraw => provider.move_out(ctx, mover, obj, &backing, to),
        };
        done.map_err(|e| EconomyError::Custody(e.to_string()))?;
    }
    Ok(())
}

/// The **module-layer** custody arity cap (§4.2 / E3b1's finding). `validate`
/// happily proves a plan carrying several custody ops against one snapshot, but
/// [`run_custody_effects`] applies them one provider call at a time: a provider that
/// refuses the *k*-th move leaves the first *k−1* applied in the world with nothing
/// journaled. Until a two-phase custody protocol exists (not E3), the module refuses
/// the shape outright rather than trusting every caller to build only one.
const MAX_CUSTODY_EFFECTS_AT_MODULE: usize = 1;

/// Evaluate `from`'s approval rule for `plan` BEFORE destination account validation
/// (P2-MOD-42), minting or serving an `ApprovalRequest` immediately when approval is
/// required so `@econ/pay` cannot distinguish nonexistent/inactive/mismatched foreign
/// destinations from active ones behind an approval-ruled source.
pub(crate) fn precheck_pay_approval(
    ctx: &mut Ctx<'_>,
    plan: &EconomyPlan,
    from: AccountId,
    neg: Amount,
) -> Result<Option<PostOutcome>, EconomyError> {
    let need = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        if store.frozen {
            return Err(EconomyError::EconomyFrozen);
        }
        let providers = store.providers();
        let world_auth = WorldAuth { w: ctx.w };
        let custody = WorldCustody {
            w: ctx.w,
            providers,
        };
        let facts = crate::facts::scoped::ContextualWorldFacts {
            ctx,
            providers: store.facts(),
        };
        let now = ctx.w.now();
        let gate = store.key_gate();
        let env = ValidateEnv {
            auth: &world_auth,
            custody: &custody,
            facts: &facts,
            now,
            ic_now: ctx.w.game_now_unix(),
            next_hold_id: store.peek_next_hold(),
            spent: spent_for_plan(store, plan, now),
            keys: &gate,
        };
        crate::engine::evaluate_source_approval(store.snapshot(), &env, plan, from, neg)?
    };
    match need {
        Some(need) => mint_or_serve_approval(ctx, &need, &plan.actor).map(Some),
        None => Ok(None),
    }
}

/// That one more request fits under the caps of its requester and of each of its accounts.
fn check_room_to_ask(
    store: &EconomyStore,
    need: &ApprovalNeed,
    requester: &PrincipalId,
    now: i64,
) -> Result<(), EconomyError> {
    let pending = || {
        let waiting = store.snapshot().pending_approvals();
        waiting.filter(move |r| now < r.expires_at)
    };
    if pending().filter(|r| r.requested_by == *requester).count()
        >= crate::MAX_PENDING_PER_REQUESTER
    {
        return Err(EconomyError::TooLarge(
            "too many pending approval requests for this requester",
        ));
    }
    for account in &need.accounts {
        if pending().filter(|r| r.accounts.contains(account)).count()
            >= crate::MAX_PENDING_PER_ACCOUNT
        {
            return Err(EconomyError::TooLarge(
                "too many pending approval requests for this account",
            ));
        }
    }
    Ok(())
}

/// Serve, or mint, the [`ApprovalRequest`] a `NeedsApproval` plan needs (§4.6).
///
/// **No money moves here**, so the confirmation rides the ordinary (non-strict)
/// durable gate: the worst case for a dropped request doc is that the requester
/// re-submits and gets a fresh id, never a lost or double post.
fn mint_or_serve_approval(
    ctx: &mut Ctx<'_>,
    need: &ApprovalNeed,
    requester: &PrincipalId,
) -> Result<PostOutcome, EconomyError> {
    let now = ctx.w.now();
    // A1: exactly one LIVE request per hash. An existing, unexpired one is simply
    // re-served — this is what makes re-submitting the same plan idempotent instead
    // of minting a second request that could collect approvals in parallel.
    let (live, stale) = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        match store.snapshot().live_approval_for_hash(&need.plan_hash) {
            Some(r) if now < r.expires_at => (Some(r.id), None),
            Some(r) => (None, Some(r.clone())),
            None => (None, None),
        }
    };
    if let Some(id) = live {
        ctx.gate_on_durable_ack();
        return Ok(PostOutcome::NeedsApproval(id));
    }

    // G1 caps FIRST — before the stale-request retire below, which mutates RAM and
    // queues a write. A handler that returns `Err` discards its deferred persists
    // but NOT its world mutations (§4.2), so retiring first would leave the doc
    // saying `Pending` and RAM saying `Expired` whenever a cap then refuses: the
    // by-hash index would go quiet in RAM while the durable record still claimed a
    // live request. Nothing between here and the mint reads the retired request.
    {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        check_room_to_ask(store, need, requester, now)?;
    }

    // A request that aged out still holds the by-hash index (its status is only
    // recomputed against the clock at boot). Retire it explicitly, or the fresh
    // request would be minted and then ignored by `validate`, which reads the index.
    if let Some(mut old) = stale {
        old.status = ApprovalStatus::Expired;
        old.revision += 1;
        put_approval(ctx, old);
    }

    let request = {
        let store = ctx
            .w
            .module_state_mut::<EconomyStore>()
            .expect("economy store");
        // B2: the allocator can refuse at the ceiling. A request that cannot be
        // minted is not an approval that is silently skipped — the post is refused,
        // loudly, and nothing moves.
        let Some(id) = store.alloc_approval() else {
            tracing::error!(
                "economy: the approval-request allocator is exhausted; refusing the post"
            );
            return Err(EconomyError::Overflow);
        };
        ApprovalRequest {
            id,
            plan_hash: need.plan_hash,
            accounts: need.accounts.clone(),
            requested_by: requester.clone(),
            approvals: Vec::new(),
            decisions: Vec::new(),
            created_at: now,
            expires_at: now.saturating_add(APPROVAL_TTL_SECS),
            status: ApprovalStatus::Pending,
            revision: 1,
            debits: need.debits.clone(),
            payees: need.payees.clone(),
        }
    };
    let id = request.id;
    put_approval(ctx, request);
    let meta = ctx
        .w
        .module_state::<EconomyStore>()
        .expect("economy store")
        .meta_doc();
    persist_meta(ctx.out, meta);
    ctx.gate_on_durable_ack();
    Ok(PostOutcome::NeedsApproval(id))
}

/// Install an approval request into the live snapshot and queue its doc. The
/// caller owns the state transition (the command layer records decisions; `post`
/// mints and expires) — this is the single write path for both.
pub(crate) fn put_approval(ctx: &mut Ctx<'_>, request: ApprovalRequest) {
    {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return;
        };
        store.snapshot.put_approval(request.clone());
    }
    persist_approval(ctx.out, &request);
    written(ctx.w, Written::Approval(&request));
}

/// Everything [`create_system_obligation`] needs that is not the faucet itself.
///
/// A struct rather than eight positional arguments, and deliberately **not** an
/// `Obligation`: the id, the two principals, the counters, the history and
/// `minted_by` are the economy's to fill in, not the ruleset's.
#[derive(Clone, Debug)]
pub struct ObligationSpec {
    /// The faucet's own account (its owner must be the faucet principal).
    pub debit_account: AccountId,
    /// Who is paid each period.
    pub credit_account: AccountId,
    /// How much, per period — bounded by the live [`crate::EconomyConfig`] cap.
    pub amount: Amount,
    /// When and how often.
    pub schedule: crate::clock::EconomicSchedule,
    /// How much slack before delinquency.
    pub grace: crate::obligation::GracePolicy,
    /// Whether a routine success notifies.
    pub notify_on_success: bool,
    /// What created it (a ruleset namespace, normally).
    pub cause: crate::obligation::ObligationCause,
}

/// **The ruleset's mint entry** (E4b1 verify fold, M1): create a recurring payment
/// funded by a registered faucet.
///
/// Every other route to a `System` debit is closed and stays closed —
/// `@obligation/create` refuses the shape, and the sweep's `ObligationAuth` refuses
/// it again at every settlement. A faucet-funded obligation is a **standing mint**:
/// the scheduler will execute it forever, with nobody in the loop, so opening it is
/// not a staff verb (a staffer can be socially engineered, and `@econ/mint` already
/// covers the one-off case). It is a call the ruleset makes in code, under four
/// locks:
///
/// 1. **The faucet must be registered** — it must own the debit account, which only
///    `@account/system` creates. A name nobody registered mints nothing.
/// 2. **The debit account must be that faucet's own**, `Active`, and the credit
///    account must be a live account in the same instrument. No implicit exchange,
///    and no minting into a closed wallet.
/// 3. **The amount must be inside the configured cap**
///    ([`crate::EconomyConfig::mint_cap`]), refused as
///    [`EconomyError::MintCapExceeded`] otherwise.
/// 4. **The cap is re-checked at every settlement**, live, so lowering it in the
///    config binds the next sweep and a record edited above it afterwards is paged
///    rather than paid.
///
/// The record is a container doc like any other obligation; the ordinary durable
/// gate applies, because nothing has moved yet.
pub fn create_system_obligation(
    ctx: &mut Ctx<'_>,
    faucet: &mush_org::SystemPrincipalId,
    spec: ObligationSpec,
) -> Result<ObligationId, EconomyError> {
    let owner = PrincipalId::System(faucet.clone());
    if spec.amount.is_zero() || spec.amount.is_negative() {
        return Err(EconomyError::ZeroLine(0));
    }
    if spec.debit_account == spec.credit_account {
        return Err(EconomyError::ScopeOwnerMismatch);
    }
    let (debtor, creditor) = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        if store.frozen {
            return Err(EconomyError::EconomyFrozen);
        }
        let snap = store.snapshot();
        let debit = snap
            .account(spec.debit_account)
            .ok_or(EconomyError::NoSuchAccount(spec.debit_account))?;
        let credit = snap
            .account(spec.credit_account)
            .ok_or(EconomyError::NoSuchAccount(spec.credit_account))?;
        // Lock 1 + 2: this account IS the named faucet's, and both sides are live.
        if debit.owner != owner {
            return Err(EconomyError::Unauthorized);
        }
        if debit.status != crate::record::AccountStatus::Active {
            return Err(EconomyError::InactiveAccount(spec.debit_account));
        }
        if credit.status != crate::record::AccountStatus::Active {
            return Err(EconomyError::InactiveAccount(spec.credit_account));
        }
        if debit.instrument != credit.instrument {
            return Err(EconomyError::NotBalanced(debit.instrument.clone()));
        }
        // Lock 3: the configured ceiling, in this instrument's own minor units. An
        // unrepresentable cap refuses — it is not an absent one.
        let cap = store
            .config()
            .mint_cap(snap, &debit.instrument)
            .ok_or(EconomyError::MintCapExceeded(spec.debit_account))?;
        if spec.amount > cap {
            return Err(EconomyError::MintCapExceeded(spec.debit_account));
        }
        (debit.owner.clone(), credit.owner.clone())
    };
    let id = {
        let store = ctx
            .w
            .module_state_mut::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        store.alloc_obligation().ok_or(EconomyError::Overflow)?
    };
    let o = crate::obligation::Obligation {
        id,
        debtor,
        creditor,
        debit_account: spec.debit_account,
        credit_account: spec.credit_account,
        amount: spec.amount,
        schedule: spec.schedule,
        grace: crate::obligation::GracePolicy::new(spec.grace.periods),
        notify_on_success: spec.notify_on_success,
        status: crate::obligation::ObligationStatus::Active,
        cause: spec.cause,
        minted_by: Some(owner),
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
    put_obligation(ctx, o);
    let meta = ctx
        .w
        .module_state::<EconomyStore>()
        .map(EconomyStore::meta_doc);
    if let Some(meta) = meta {
        persist_meta(ctx.out, meta);
    }
    ctx.gate_on_durable_ack();
    Ok(id)
}

/// **The faucet's own maintenance of a standing mint it created** (E5c, 08d §5.2).
///
/// [`create_system_obligation`] opens the hole; something has to be able to re-rate
/// and close it. A World-of-Darkness character whose Resources drop from 4 to 2 is
/// owed the smaller stipend from the next period on, and a deployment that flips
/// `personal_mode` back to `abstract` must stop minting altogether — and neither can
/// be a staff verb, for exactly the reason opening one is not: a standing mint the
/// scheduler executes forever is a decision the ruleset makes in code.
///
/// `amount = Some(a)` re-rates; `amount = None` **cancels**. The four locks are
/// [`create_system_obligation`]'s, re-asked:
///
/// 1. **The obligation must be one this faucet minted** — `minted_by` names it. A
///    faucet may not touch an obligation somebody else created, and it learns
///    nothing about one: a missing record and one minted by another principal
///    answer the same [`EconomyError::Unauthorized`].
/// 2. **It must still be live.** `Cancelled` and `Satisfied` are over; re-rating one
///    would resurrect a standing mint that had been closed.
/// 3. **The debit account must still be that faucet's own and `Active`**, and the
///    credit account `Active` — the same pair of checks creation made, re-asked
///    because either could have been closed since.
/// 4. **The new amount must sit inside the live cap** ([`crate::EconomyConfig::mint_cap`]).
///    The sweep re-reads the cap at every settlement anyway (M1); this is the same
///    bound applied at the moment the number changes, so a refusal names the change
///    that caused it.
///
/// Only the amount (or the status) moves: the schedule, the grace policy, the
/// counters and the history are untouched, so a re-rate is not a re-anchor and does
/// not forgive or re-charge a period.
///
/// # Errors
///
/// [`EconomyError::EconomyFrozen`] (frozen, or the module is not loaded),
/// [`EconomyError::Unauthorized`] (not this faucet's live standing mint),
/// [`EconomyError::ZeroLine`] (a non-positive amount),
/// [`EconomyError::NoSuchAccount`] / [`EconomyError::InactiveAccount`],
/// [`EconomyError::MintCapExceeded`].
pub fn set_system_obligation(
    ctx: &mut Ctx<'_>,
    faucet: &mush_org::SystemPrincipalId,
    id: ObligationId,
    amount: Option<Amount>,
) -> Result<(), EconomyError> {
    let owner = PrincipalId::System(faucet.clone());
    if let Some(a) = amount
        && (a.is_zero() || a.is_negative())
    {
        return Err(EconomyError::ZeroLine(0));
    }
    let next = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        if store.frozen {
            return Err(EconomyError::EconomyFrozen);
        }
        let snap = store.snapshot();
        let o = snap.obligation(id).ok_or(EconomyError::Unauthorized)?;
        // Lock 1 — it is this faucet's own standing mint.
        if o.minted_by.as_ref() != Some(&owner) {
            return Err(EconomyError::Unauthorized);
        }
        // Lock 2 — it is still live.
        if matches!(
            o.status,
            crate::obligation::ObligationStatus::Cancelled
                | crate::obligation::ObligationStatus::Satisfied
        ) {
            return Err(EconomyError::Unauthorized);
        }
        let mut next = o.clone();
        match amount {
            None => next.status = crate::obligation::ObligationStatus::Cancelled,
            Some(a) => {
                // Locks 3 + 4 — both sides still live, and the new number inside the
                // live ceiling for this instrument.
                let debit = snap
                    .account(o.debit_account)
                    .ok_or(EconomyError::NoSuchAccount(o.debit_account))?;
                let credit = snap
                    .account(o.credit_account)
                    .ok_or(EconomyError::NoSuchAccount(o.credit_account))?;
                if debit.owner != owner {
                    return Err(EconomyError::Unauthorized);
                }
                if debit.status != crate::record::AccountStatus::Active {
                    return Err(EconomyError::InactiveAccount(o.debit_account));
                }
                if credit.status != crate::record::AccountStatus::Active {
                    return Err(EconomyError::InactiveAccount(o.credit_account));
                }
                let cap = store
                    .config()
                    .mint_cap(snap, &debit.instrument)
                    .ok_or(EconomyError::MintCapExceeded(o.debit_account))?;
                if a > cap {
                    return Err(EconomyError::MintCapExceeded(o.debit_account));
                }
                if a == next.amount {
                    return Ok(());
                }
                next.amount = a;
            }
        }
        next.revision = next.revision.saturating_add(1);
        next
    };
    put_obligation(ctx, next);
    ctx.gate_on_durable_ack();
    Ok(())
}

// ---- the ruleset's player-debit obligation seams (E6a step 1, 08f §2 item 3) ----

/// **Create a recurring debit a ruleset owns, under the actor's own debit
/// authority** (E6a step 1, 08f §2 item 3; D-E6-3's lifestyle upkeep is the first
/// caller).
///
/// No player-debit creator existed before this: `@obligation/create` is staff-only
/// and stamps `cause: Staff`, [`crate::offer_lease`] is contract-shaped, and
/// [`create_system_obligation`] needs the faucet to own the debit account. This is
/// the fourth shape, and it is deliberately the narrowest:
///
/// 1. **The cause is the ruleset's** — `spec.cause` must be
///    [`crate::ObligationCause::Ruleset`]; the namespace it names is the lock
///    [`cancel_obligation`] and [`reinstate_obligation`] check (the
///    [`set_system_obligation`] shape: a ruleset touches only what it created).
/// 2. **The debtor is never a `System` principal.** A faucet debit is a standing
///    mint, and the one route to that stays [`create_system_obligation`].
/// 3. **Both accounts are `Active` and share one instrument** — no implicit
///    exchange, no charging a closed wallet.
/// 4. **The actor holds debit authority on the debit account**, asked through the
///    very `WorldAuth::authorize` path every post uses: the player for a debt they
///    take on themselves, an org officer with `economy.account.post` (and the
///    amount inside their grant) for a compartment's, staff for anyone's — the
///    approver at chargen, for instance. Nobody creates a standing charge on a wallet
///    they could not spend from.
///
/// The record carries `minted_by: None`, so the sweep's `ObligationAuth` treats it
/// like any other non-faucet debit: a non-`System` debit on the record's own account
/// is permitted at every settlement, and the account's own `ApprovalRule` is what a
/// per-period amount is measured against there (S9's documented limit).
///
/// # Errors
///
/// [`EconomyError::Unauthorized`] (a non-`Ruleset` cause, a `System` debtor, or no
/// debit authority), [`EconomyError::ZeroLine`] (a non-positive amount),
/// [`EconomyError::ScopeOwnerMismatch`] (one account on both sides),
/// [`EconomyError::NoSuchAccount`] / [`EconomyError::InactiveAccount`],
/// [`EconomyError::NotBalanced`] (two instruments), [`EconomyError::EconomyFrozen`],
/// [`EconomyError::Overflow`] (the allocator at its ceiling).
pub fn create_obligation(
    ctx: &mut Ctx<'_>,
    spec: ObligationSpec,
) -> Result<ObligationId, EconomyError> {
    create_obligation_with_terms(ctx, spec, None)
}
fn create_obligation_with_terms(
    ctx: &mut Ctx<'_>,
    spec: ObligationSpec,
    service_terms: Option<crate::obligation::ServiceTerms>,
) -> Result<ObligationId, EconomyError> {
    if !matches!(
        spec.cause,
        crate::obligation::ObligationCause::Ruleset { .. }
    ) {
        return Err(EconomyError::Unauthorized);
    }
    if spec.amount.is_zero() || spec.amount.is_negative() {
        return Err(EconomyError::ZeroLine(0));
    }
    if spec.debit_account == spec.credit_account {
        return Err(EconomyError::ScopeOwnerMismatch);
    }
    let actor = PrincipalId::Object(ctx.actor);
    let (debtor, creditor) = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        if store.frozen {
            return Err(EconomyError::EconomyFrozen);
        }
        let snap = store.snapshot();
        let debit = snap
            .account(spec.debit_account)
            .ok_or(EconomyError::NoSuchAccount(spec.debit_account))?;
        let credit = snap
            .account(spec.credit_account)
            .ok_or(EconomyError::NoSuchAccount(spec.credit_account))?;
        if matches!(debit.owner, PrincipalId::System(_)) {
            return Err(EconomyError::Unauthorized);
        }
        if debit.status != crate::record::AccountStatus::Active {
            return Err(EconomyError::InactiveAccount(spec.debit_account));
        }
        if credit.status != crate::record::AccountStatus::Active {
            return Err(EconomyError::InactiveAccount(spec.credit_account));
        }
        if debit.instrument != credit.instrument {
            return Err(EconomyError::NotBalanced(debit.instrument.clone()));
        }
        // Lock 4: the same live question a post asks. A standing charge is a promise
        // to pay every period; the one who makes it must be able to pay once.
        let probe = spec.amount.checked_neg().ok_or(EconomyError::Overflow)?;
        if !(WorldAuth { w: ctx.w }).authorize(&actor, debit, probe) {
            return Err(EconomyError::Unauthorized);
        }
        (debit.owner.clone(), credit.owner.clone())
    };
    open_obligation(ctx, spec, debtor, creditor, service_terms)
}

/// The obligation record over a checked `spec`, persisted on the caller's batch and gated on
/// its durable acknowledgement: the creators' shared tail.
fn open_obligation(
    ctx: &mut Ctx<'_>,
    spec: ObligationSpec,
    debtor: PrincipalId,
    creditor: PrincipalId,
    service_terms: Option<crate::obligation::ServiceTerms>,
) -> Result<ObligationId, EconomyError> {
    let id = {
        let store = ctx
            .w
            .module_state_mut::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        store.alloc_obligation().ok_or(EconomyError::Overflow)?
    };
    let o = crate::obligation::Obligation {
        id,
        debtor,
        creditor,
        debit_account: spec.debit_account,
        credit_account: spec.credit_account,
        amount: spec.amount,
        schedule: spec.schedule,
        grace: crate::obligation::GracePolicy::new(spec.grace.periods),
        notify_on_success: spec.notify_on_success,
        status: crate::obligation::ObligationStatus::Active,
        cause: spec.cause,
        minted_by: None,
        periods_settled: 0,
        history: Vec::new(),
        settled_total: 0,
        missed_total: 0,
        service_terms,
        arrears: None,
        forgiven_total: 0,
        suspensions: std::collections::BTreeSet::new(),
        revision: 1,
    };
    put_obligation(ctx, o);
    let meta = ctx
        .w
        .module_state::<EconomyStore>()
        .map(EconomyStore::meta_doc);
    if let Some(meta) = meta {
        persist_meta(ctx.out, meta);
    }
    ctx.gate_on_durable_ack();
    Ok(id)
}

/// **A sanction** (doc 17h cut M8d D3; doc 17 §10): one fine the Registry levies on a
/// principal's account for what an inspection found.
pub struct SanctionSpec {
    /// The sanctioned principal's account (never a `System` account: a fine mints nothing).
    pub debit_account: AccountId,
    /// The levy sink paid.
    pub credit_account: AccountId,
    /// The fine.
    pub amount: Amount,
    /// The one due instant, World IC seconds.
    pub due_ic: i64,
    /// The obligation's ordinary grace after the due instant.
    pub grace: crate::obligation::GracePolicy,
    /// The inspection the fine is for, as its owner keys it (a record, never a surface).
    pub inspection: SmolStr,
    /// The authority the fine is levied under: the Org capability and scope the actor must
    /// hold it on, live (`roll.registry.fine` on the Registry's scope, for the Roll).
    pub capability: mush_org::CapabilityId,
    /// The scope the capability is held on.
    pub scope: mush_org::OrgScopeId,
    /// Who levies it: the object whose live grant is checked. The Registry's fine is
    /// recorded by its operator's action and levied later by a tick running as GOD, so the
    /// grant is the operator's, named here, and re-checked live at creation.
    pub levied_by: ObjId,
}

/// **Create a one-period sanction obligation** (doc 17h cut M8d D3): one due instant, the
/// obligation's existing grace and delinquency after it, debiting the sanctioned principal's
/// account — under `spec.levied_by`'s live Org grant of `spec.capability` on `spec.scope` (the
/// amount presented to any grant limit), **not** anyone's debit authority — and paying
/// the levy sink. An account that cannot pay carries the obligation into grace and
/// delinquency exactly as any other; nothing is minted, and a `System` account is refused.
///
/// # Errors
/// `Unauthorized` without the live grant, for an empty or oversized inspection key, or on
/// a `System` debit; the account and instrument refusals of [`create_obligation`].
pub fn create_sanction_obligation(
    ctx: &mut Ctx<'_>,
    spec: SanctionSpec,
) -> Result<ObligationId, EconomyError> {
    if spec.inspection.is_empty()
        || spec.inspection.len() > crate::MAX_REASON_BYTES
        || spec.inspection.chars().any(char::is_control)
    {
        return Err(EconomyError::Unauthorized);
    }
    if spec.amount.is_zero() || spec.amount.is_negative() {
        return Err(EconomyError::ZeroLine(0));
    }
    if spec.debit_account == spec.credit_account {
        return Err(EconomyError::ScopeOwnerMismatch);
    }
    let allowed = mush_org::authorize_in_world(
        ctx.w,
        &mush_org::AuthRequest {
            actor: spec.levied_by,
            capability: spec.capability.clone(),
            scope: spec.scope,
            now: ctx.w.now(),
            amount: Some(spec.amount.minor()),
        },
    );
    if !matches!(allowed, mush_org::Decision::Allow(_)) {
        return Err(EconomyError::Unauthorized);
    }
    let (debtor, creditor) = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        if store.frozen {
            return Err(EconomyError::EconomyFrozen);
        }
        let snap = store.snapshot();
        let debit = snap
            .account(spec.debit_account)
            .ok_or(EconomyError::NoSuchAccount(spec.debit_account))?;
        let credit = snap
            .account(spec.credit_account)
            .ok_or(EconomyError::NoSuchAccount(spec.credit_account))?;
        if matches!(debit.owner, PrincipalId::System(_)) {
            return Err(EconomyError::Unauthorized);
        }
        if debit.status != crate::record::AccountStatus::Active {
            return Err(EconomyError::InactiveAccount(spec.debit_account));
        }
        if credit.status != crate::record::AccountStatus::Active {
            return Err(EconomyError::InactiveAccount(spec.credit_account));
        }
        if debit.instrument != credit.instrument {
            return Err(EconomyError::NotBalanced(debit.instrument.clone()));
        }
        (debit.owner.clone(), credit.owner.clone())
    };
    let obligation = ObligationSpec {
        debit_account: spec.debit_account,
        credit_account: spec.credit_account,
        amount: spec.amount,
        // One period: one due instant and no cadence, so the first settlement satisfies it.
        schedule: crate::clock::EconomicSchedule::new(
            crate::EconomicClock::WorldIc,
            spec.due_ic,
            None,
            1,
        ),
        grace: spec.grace,
        notify_on_success: true,
        cause: crate::obligation::ObligationCause::Sanction {
            inspection: spec.inspection,
        },
    };
    open_obligation(ctx, obligation, debtor, creditor, None)
}

/// Enroll a quoted recurring service using the ordinary obligation creator.
/// No class entitlement is implied: consumers wait for a real settled installment.
/// The optional end is exclusive on World IC time. No fallible work follows the
/// creator's writes, so terms and the obligation share its durable batch.
pub fn create_service_obligation(
    ctx: &mut Ctx<'_>,
    spec: ObligationSpec,
    until_ic: Option<i64>,
) -> Result<ObligationId, EconomyError> {
    if spec.schedule.clock != crate::EconomicClock::WorldIc
        || spec.schedule.cadence.is_none_or(|n| n <= 0)
        || until_ic.is_some_and(|end| end <= ctx.w.game_now_unix() || end <= spec.schedule.next_due)
    {
        return Err(EconomyError::Unauthorized);
    }
    create_obligation_with_terms(
        ctx,
        spec,
        Some(crate::obligation::ServiceTerms {
            until_ic,
            cured_misses: 0,
            cure_transaction: None,
        }),
    )
}

/// Pay precisely the quoted unpaid service installments and restore only their
/// missed-payment run. The actor must still debit the actual account; namespace
/// ownership alone is never authority. External suspension holders survive. A
/// cancelled/expired service may have debt paid but is never enrolled again.
/// Money, cure receipt and lifecycle post-images share the same durable step.
pub fn cure_service_obligation(
    ctx: &mut Ctx<'_>,
    id: ObligationId,
    namespace: &str,
    expected_missed: u32,
    expected_cured: u32,
) -> Result<PostOutcome, EconomyError> {
    let mut o = ruleset_obligation_inner(ctx, id, namespace, true)?;
    let terms = o.service_terms.clone().ok_or(EconomyError::Unauthorized)?;
    if terms.cured_misses > o.missed_total {
        return Err(EconomyError::Unauthorized);
    }
    if o.missed_total == expected_missed
        && terms.cured_misses == expected_missed
        && expected_cured < expected_missed
        && let Some(tx) = terms.cure_transaction
    {
        return Ok(PostOutcome::AlreadyPosted(tx));
    }
    if o.missed_total != expected_missed
        || terms.cured_misses != expected_cured
        || expected_cured >= expected_missed
    {
        return Err(EconomyError::Unauthorized);
    }
    let minor = o
        .amount
        .minor()
        .checked_mul(i64::from(expected_missed - expected_cured))
        .ok_or(EconomyError::Overflow)?;
    if minor <= 0 {
        return Err(EconomyError::Unauthorized);
    }
    let now = ctx.w.now();
    let ic_now = ctx.w.game_now_unix();
    let ended = terms.until_ic.is_some_and(|end| ic_now >= end);
    // Compute every fallible/preflight part before the post; no post-success error.
    if ended {
        o.status = crate::ObligationStatus::Cancelled;
    } else if o.holders().is_empty() {
        match o.status {
            crate::ObligationStatus::Grace { .. } => {
                o = crate::commands::transition(
                    &o,
                    crate::ObligationStatus::Active,
                    Some(crate::ObligationEvent::Resumed { at: now }),
                );
            }
            crate::ObligationStatus::Delinquent => {
                o = crate::commands::transition(
                    &o,
                    crate::ObligationStatus::Active,
                    Some(crate::ObligationEvent::Resumed { at: now }),
                );
                o.schedule = crate::clock::reanchor(&o.schedule, ic_now);
            }
            _ => {}
        }
    }
    let mut plan = EconomyPlan::new(
        crate::IdempotencyKey::new("obligation.cure", format!("{id}/{expected_missed}")),
        PrincipalId::Object(ctx.actor),
        EconomicCause::Internal {
            kind: namespace.into(),
            id: id.0,
        },
        vec![
            crate::RequestedLine {
                account: o.debit_account,
                delta: Amount::from_minor(-minor),
                memo: "service arrears".into(),
            },
            crate::RequestedLine {
                account: o.credit_account,
                delta: Amount::from_minor(minor),
                memo: "service arrears".into(),
            },
        ],
    );
    plan.description = format!(
        "service obligation #{id}: cure {} missed installments",
        expected_missed - expected_cured
    );
    let outcome = post(ctx, &plan)?;
    let transaction = match outcome {
        PostOutcome::Posted(tx) => tx,
        PostOutcome::AlreadyPosted(_) => return Err(EconomyError::IdempotencyConflict),
        PostOutcome::NeedsApproval(_) => return Ok(outcome),
    };
    o.service_terms = Some(crate::obligation::ServiceTerms {
        cured_misses: expected_missed,
        cure_transaction: Some(transaction),
        ..terms
    });
    o.revision = o.revision.saturating_add(1);
    put_obligation(ctx, o);
    ctx.gate_on_durable_ack();
    Ok(outcome)
}

/// Fetch a **live** obligation `namespace` owns, for its own seams — the lock
/// [`set_system_obligation`] applies to a faucet's standing mint, applied to a
/// ruleset's cause: a missing record and one another namespace created answer the
/// same [`EconomyError::Unauthorized`], and a finished one is
/// [`EconomyError::ObligationTerminal`].
///
/// **The namespace is not the whole gate** (E6a step 1 verify fold, M3). It says
/// *which records this seam may touch*; it says nothing about *who is asking*, and
/// `Ctx::actor` is whoever typed the command that reached the ruleset. A `+lifestyle`
/// verb wired to [`cancel_obligation`] would have let any player cancel any
/// lifestyle obligation in the game, their own or a stranger's — and
/// [`reinstate_obligation`] re-anchors the schedule, so a stranger could also have
/// *forgiven* somebody's arrears. So the actor is asked the same live question
/// [`create_obligation`] asks: **may you take money out of the debit account?**
/// ([`WorldAuth::authorize`] with the period's own negative amount). That admits the
/// debtor, an officer of a debtor organization holding `economy.account.post`, and
/// staff — and nobody else.
fn ruleset_obligation(
    ctx: &Ctx<'_>,
    id: ObligationId,
    namespace: &str,
) -> Result<crate::obligation::Obligation, EconomyError> {
    ruleset_obligation_inner(ctx, id, namespace, false)
}
fn ruleset_obligation_inner(
    ctx: &Ctx<'_>,
    id: ObligationId,
    namespace: &str,
    allow_terminal: bool,
) -> Result<crate::obligation::Obligation, EconomyError> {
    locked_obligation(ctx, id, DebtCause::Ruleset(namespace), allow_terminal)
}

/// **Whose one-term debt a reader or a payer admits** (doc 41 cut RS.5; doc 42 cut CR.2): a
/// ruleset's namespace, or a sanction whose inspection key starts with a prefix (a release fee
/// keyed `release:<captive>:<due>`, Q-42-7).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum DebtCause<'a> {
    /// `ObligationCause::Ruleset { namespace }` with this namespace.
    Ruleset(&'a str),
    /// `ObligationCause::Sanction { inspection }` whose key starts with this prefix.
    Sanction(&'a str),
}

impl DebtCause<'_> {
    /// Whether `cause` is this one's.
    #[must_use]
    pub fn admits(&self, cause: &crate::obligation::ObligationCause) -> bool {
        match (self, cause) {
            (DebtCause::Ruleset(ns), crate::obligation::ObligationCause::Ruleset { namespace }) => {
                namespace.as_str() == *ns
            }
            (
                DebtCause::Sanction(prefix),
                crate::obligation::ObligationCause::Sanction { inspection },
            ) => inspection.starts_with(prefix),
            _ => false,
        }
    }

    /// The internal cause kind a payment posts under.
    fn kind(&self) -> &str {
        match self {
            DebtCause::Ruleset(kind) | DebtCause::Sanction(kind) => kind,
        }
    }
}

/// [`ruleset_obligation_inner`]'s lock for any [`DebtCause`]: the record is that cause's, and
/// the actor may take money out of its debit account (the debtor, an authorized officer, or
/// staff).
fn locked_obligation(
    ctx: &Ctx<'_>,
    id: ObligationId,
    cause: DebtCause<'_>,
    allow_terminal: bool,
) -> Result<crate::obligation::Obligation, EconomyError> {
    let store = ctx
        .w
        .module_state::<EconomyStore>()
        .ok_or(EconomyError::EconomyFrozen)?;
    if store.frozen {
        return Err(EconomyError::EconomyFrozen);
    }
    let o = store
        .snapshot()
        .obligation(id)
        .ok_or(EconomyError::Unauthorized)?;
    if !cause.admits(&o.cause) {
        return Err(EconomyError::Unauthorized);
    }
    // M3: the live actor check, before the terminal test — "no such record" and "not
    // yours to touch" answer alike, as everywhere else in the crate.
    let account = store
        .snapshot()
        .account(o.debit_account)
        .ok_or(EconomyError::Unauthorized)?;
    let debit = o.amount.checked_neg().ok_or(EconomyError::Unauthorized)?;
    if !(WorldAuth { w: ctx.w }).authorize(&PrincipalId::Object(ctx.actor), account, debit) {
        return Err(EconomyError::Unauthorized);
    }
    if !allow_terminal
        && matches!(
            o.status,
            crate::obligation::ObligationStatus::Cancelled
                | crate::obligation::ObligationStatus::Satisfied
        )
    {
        return Err(EconomyError::ObligationTerminal(id));
    }
    Ok(o.clone())
}

/// **Cancel an obligation the ruleset created** (E6a step 1): a tier change replaces
/// the record, a `lifestyle = false` migration ends it. Only a record whose cause is
/// `Ruleset { namespace }` for this very `namespace`, only a live one, and only for
/// an **actor who may debit its debit account** (M3: the debtor, an authorized
/// officer, or staff — the namespace says which records, never who).
///
/// # Errors
///
/// [`EconomyError::Unauthorized`] (no such record, another namespace's, or an actor
/// with no standing over the debit account), [`EconomyError::ObligationTerminal`],
/// [`EconomyError::EconomyFrozen`].
pub fn cancel_obligation(
    ctx: &mut Ctx<'_>,
    id: ObligationId,
    namespace: &str,
) -> Result<(), EconomyError> {
    let o = ruleset_obligation(ctx, id, namespace)?;
    let next =
        crate::commands::transition(&o, crate::obligation::ObligationStatus::Cancelled, None);
    put_obligation(ctx, next);
    ctx.gate_on_durable_ack();
    Ok(())
}

/// **Reinstate a delinquent obligation the ruleset created** (E6a step 1) — the
/// seam behind "pay the arrears, then reinstate". The same namespace lock and the
/// same **actor** lock as [`cancel_obligation`] (M3), and the same rules
/// `@obligation/reinstate` applies: only a `Delinquent` record, never one a holder
/// keeps out of the due pool, both accounts still `Active`.
///
/// **Reinstating re-anchors the schedule** (D-E6-23), which is the whole reason the
/// actor lock matters: the periods the record spent delinquent are not charged, so
/// reinstating *is* forgiving the arrears. The economy does not collect them and will
/// not — enforcing "pay the arrears first" is the ruleset's, which knows what the
/// arrears were for; this seam is what it calls once it is satisfied. A terminal
/// record is refused outright, so a cancelled obligation can never be reinstated into
/// a fresh schedule.
///
/// Returns whether it **returned to the due pool**: `Ok(false)` means there was
/// nothing to reinstate — the record is not delinquent, or a holder (the ladder, a
/// staff suspension, a layered module) still keeps it out — and nothing was written.
///
/// # Errors
///
/// [`EconomyError::Unauthorized`] (including an actor with no standing over the debit
/// account), [`EconomyError::ObligationTerminal`], [`EconomyError::InactiveAccount`]
/// (repoint first), [`EconomyError::EconomyFrozen`].
pub fn reinstate_obligation(
    ctx: &mut Ctx<'_>,
    id: ObligationId,
    namespace: &str,
) -> Result<bool, EconomyError> {
    let o = ruleset_obligation(ctx, id, namespace)?;
    reinstate_locked(ctx, &o)
}

/// [`reinstate_obligation`] past its lock.
fn reinstate_locked(
    ctx: &mut Ctx<'_>,
    o: &crate::obligation::Obligation,
) -> Result<bool, EconomyError> {
    if !matches!(o.status, crate::obligation::ObligationStatus::Delinquent)
        || !o.holders().is_empty()
    {
        return Ok(false);
    }
    let now = ctx.w.now();
    let ic_now = ctx.w.game_now_unix();
    let clock_now = {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(EconomyError::EconomyFrozen)?;
        let snap = store.snapshot();
        for account in [o.debit_account, o.credit_account] {
            match snap.account(account) {
                Some(a) if a.status == crate::record::AccountStatus::Active => {}
                _ => return Err(EconomyError::InactiveAccount(account)),
            }
        }
        crate::clock::Clocks::new(now, ic_now).now_on(o.schedule.clock, snap, o.schedule.manual_now)
    };
    let mut next = crate::commands::transition(
        o,
        crate::obligation::ObligationStatus::Active,
        Some(crate::obligation::ObligationEvent::Resumed { at: now }),
    );
    if let Some(clock_now) = clock_now {
        next.schedule = crate::clock::reanchor(&next.schedule, clock_now);
    }
    put_obligation(ctx, next);
    ctx.gate_on_durable_ack();
    Ok(true)
}

// ---- doc 48 cut EX.4: the player-owed class (Q-48-54) ------------------------------------

/// **The IC seconds a player-owed obligation's arrears debt stands before it is first swept**
/// (doc 48 cut EX.4): [`crate::obligation::PLAYER_OWED_MIN_GRACE`] IC days, the owner's rule that
/// any wait on a player is at least 28 IC days. Until then it is `Active` and payable, so nothing
/// that reads a delinquent debt can act on it sooner.
pub const ARREARS_DUE_IC_SECS: i64 = crate::obligation::PLAYER_OWED_MIN_GRACE as i64 * 86_400;

/// **Open a player-owed obligation** (doc 48 cut EX.4, Q-48-54): [`create_obligation`]'s record
/// and locks, with a grace of at least [`crate::obligation::PLAYER_OWED_MIN_GRACE`] periods and
/// the arrears class stamped, its arrears debt kept under `arrears_namespace`. A missed period
/// then accrues into one one-term debt instead of being lost (`accrue_arrears`); a funded
/// account pays it (`collect_arrears`) and returns a delinquent record to the due pool
/// (`reinstate_funded`).
///
/// # Errors
///
/// Everything [`create_obligation`] refuses.
pub fn create_player_obligation(
    ctx: &mut Ctx<'_>,
    spec: ObligationSpec,
    arrears_namespace: &str,
) -> Result<ObligationId, EconomyError> {
    let grace = crate::obligation::GracePolicy::new(
        spec.grace
            .allowance()
            .max(crate::obligation::PLAYER_OWED_MIN_GRACE),
    );
    let id = create_obligation(ctx, ObligationSpec { grace, ..spec })?;
    let stamped = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|store| store.snapshot().obligation(id).cloned())
        .map(|o| crate::obligation::Obligation {
            arrears: Some(crate::obligation::Arrears {
                namespace: SmolStr::new(arrears_namespace),
                debt: None,
                accrued: Amount::ZERO,
            }),
            ..o
        });
    if let Some(o) = stamped {
        put_obligation(ctx, o);
    }
    Ok(id)
}

/// The live one-term debt `o`'s arrears accrue into, if it still stands.
fn live_arrears_debt(
    ctx: &Ctx<'_>,
    o: &crate::obligation::Obligation,
) -> Option<crate::obligation::Obligation> {
    let id = o.arrears.as_ref()?.debt?;
    ctx.w
        .module_state::<EconomyStore>()?
        .snapshot()
        .obligation(id)
        .filter(|d| owed_one_term(d))
        .cloned()
}

/// **One missed period accrues into the arrears** (doc 48 cut EX.4): the period's amount is
/// added to the live arrears debt, or opens one ([`create_debt_due`], first swept
/// [`ARREARS_DUE_IC_SECS`] on), and the record's [`crate::obligation::Arrears`] is updated in
/// `o`, which the caller persists. A record of the E4 class is untouched. A debt that cannot be
/// opened or grown is logged; the period stays missed, as E4's are.
pub(crate) fn accrue_arrears(ctx: &mut Ctx<'_>, o: &mut crate::obligation::Obligation) {
    let Some(arrears) = o.arrears.clone() else {
        return;
    };
    let debt = match live_arrears_debt(ctx, o) {
        Some(mut debt) => match debt.amount.checked_add(o.amount) {
            Some(grown) => {
                debt.amount = grown;
                debt.revision = debt.revision.saturating_add(1);
                let id = debt.id;
                put_obligation(ctx, debt);
                Some(id)
            }
            None => {
                tracing::error!(
                    obligation = o.id.0,
                    "economy: an arrears debt is at its ceiling; the period was not accrued"
                );
                return;
            }
        },
        None => {
            let due = ctx.w.world_ic_now().at.saturating_add(ARREARS_DUE_IC_SECS);
            match create_debt_due(
                ctx,
                (o.debit_account, o.credit_account),
                o.amount,
                &arrears.namespace,
                due,
            ) {
                Ok(id) => Some(id),
                Err(error) => {
                    tracing::error!(
                        obligation = o.id.0,
                        %error,
                        "economy: an arrears debt could not be opened; the period was not accrued"
                    );
                    return;
                }
            }
        }
    };
    o.arrears = Some(crate::obligation::Arrears {
        debt,
        accrued: arrears
            .accrued
            .checked_add(o.amount)
            .unwrap_or(arrears.accrued),
        ..arrears
    });
}

/// **A funded account pays its arrears** (doc 48 cut EX.4): when `o`'s debit account can cover
/// its live arrears debt, the debt is paid whole ([`pay_debt`]'s one post) and `o` forgets it;
/// otherwise nothing is written. Called after a period settles, so the account just showed it
/// had money.
pub(crate) fn collect_arrears(ctx: &mut Ctx<'_>, o: &mut crate::obligation::Obligation) {
    let Some(arrears) = o.arrears.clone() else {
        return;
    };
    let Some(debt) = live_arrears_debt(ctx, o) else {
        if arrears.debt.is_some() {
            o.arrears = Some(crate::obligation::Arrears {
                debt: None,
                ..arrears
            });
        }
        return;
    };
    if !covers(ctx, o.debit_account, debt.amount) {
        return;
    }
    match settle_debt(ctx, &debt, DebtCause::Ruleset(&arrears.namespace)) {
        Ok(PostOutcome::Posted(_) | PostOutcome::AlreadyPosted(_)) => {
            o.arrears = Some(crate::obligation::Arrears {
                debt: None,
                ..arrears
            });
        }
        Ok(PostOutcome::NeedsApproval(_)) => {}
        Err(error) => tracing::info!(
            obligation = o.id.0,
            debt = debt.id.0,
            %error,
            "economy: an arrears debt was not collected; it stands"
        ),
    }
}

/// Whether `account`'s available funds cover `amount`.
fn covers(ctx: &Ctx<'_>, account: AccountId, amount: Amount) -> bool {
    ctx.w
        .module_state::<EconomyStore>()
        .and_then(|store| {
            store
                .snapshot()
                .account(account)
                .and_then(|a| a.available())
        })
        .is_some_and(|available| available >= amount)
}

/// **A delinquent player-owed obligation returns once its account is funded** (doc 48 cut EX.4,
/// Q-48-54): every delinquent record of the class whose debit account covers one period is
/// reinstated ([`reinstate_obligation`]'s rule: back to `Active`, its schedule re-anchored, so
/// the periods past its grace are not charged twice; what it accrued stands as its arrears
/// debt). At most [`crate::MAX_OBLIGATIONS_PER_SWEEP`] a fire; called from the sweep.
pub(crate) fn reinstate_funded(ctx: &mut Ctx<'_>) {
    let funded: Vec<crate::obligation::Obligation> = {
        let Some(store) = ctx.w.module_state::<EconomyStore>() else {
            return;
        };
        let snap = store.snapshot();
        snap.obligations()
            .filter(|o| {
                o.arrears.is_some()
                    && matches!(o.status, crate::obligation::ObligationStatus::Delinquent)
                    && o.holders().is_empty()
                    && snap
                        .account(o.debit_account)
                        .and_then(|a| a.available())
                        .is_some_and(|available| available >= o.amount)
            })
            .take(crate::MAX_OBLIGATIONS_PER_SWEEP)
            .cloned()
            .collect()
    };
    for o in funded {
        if let Err(error) = reinstate_locked(ctx, &o) {
            tracing::info!(obligation = o.id.0, %error, "economy: a funded obligation was not reinstated");
        }
    }
}

/// **Reprice a player-owed obligation** (doc 48 cut EX.4): its per-period amount becomes `amount`
/// (positive), under [`cancel_obligation`]'s namespace and actor locks. A charge that follows a
/// quantity (a locker's tonnes) is repriced as the quantity moves; periods already closed keep
/// what they cost.
///
/// # Errors
///
/// [`EconomyError::Unauthorized`] (another namespace's record, one of the E4 class, or an actor
/// with no standing over the debit account), [`EconomyError::ZeroLine`] for a non-positive amount,
/// [`EconomyError::ObligationTerminal`].
pub fn reprice_player_obligation(
    ctx: &mut Ctx<'_>,
    id: ObligationId,
    namespace: &str,
    amount: Amount,
) -> Result<(), EconomyError> {
    let mut o = ruleset_obligation(ctx, id, namespace)?;
    if o.arrears.is_none() {
        return Err(EconomyError::Unauthorized);
    }
    if amount.is_zero() || amount.is_negative() {
        return Err(EconomyError::ZeroLine(0));
    }
    // P2-MOD-76: re-check live `WorldAuth::authorize` against the NEW amount so a
    // `GrantLimit`-capped officer cannot reprice an obligation past their authority.
    let new_debit = amount.checked_neg().ok_or(EconomyError::Unauthorized)?;
    let authorized = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().account(o.debit_account))
        .is_some_and(|account| {
            (WorldAuth { w: ctx.w }).authorize(&PrincipalId::Object(ctx.actor), account, new_debit)
        });
    if !authorized {
        return Err(EconomyError::Unauthorized);
    }
    o.amount = amount;
    o.revision = o.revision.saturating_add(1);
    put_obligation(ctx, o);
    ctx.gate_on_durable_ack();
    Ok(())
}

/// **The player-owed obligations and arrears `debtor` owes under `namespace`** (doc 48 cut EX.4):
/// the live records of the class kept under it, in id order.
#[must_use]
pub fn player_obligations_of(
    w: &mush_core::World,
    debtor: &PrincipalId,
    namespace: &str,
) -> Vec<crate::obligation::Obligation> {
    let Some(store) = w.module_state::<EconomyStore>() else {
        return Vec::new();
    };
    let mut out: Vec<crate::obligation::Obligation> = store
        .snapshot()
        .open_obligations_of(debtor)
        .filter(|o| {
            &o.debtor == debtor
                && o.arrears
                    .as_ref()
                    .is_some_and(|a| a.namespace.as_str() == namespace)
        })
        .cloned()
        .collect();
    out.sort_by_key(|o| o.id);
    out
}

// ---- one-term debts (doc 41 cut RS.5; Q-41-13, doc 42 Q-42-7) ------------------------------

/// **Open a one-term debt** (doc 41 cut RS.5, Q-41-13): one [`create_obligation`] record with
/// one due instant, World IC now, and no cadence — debtor the debit account's owner, creditor
/// the credit account's, cause `Ruleset { namespace }`. Under the same actor lock as every
/// ruleset obligation: the actor must be able to debit the debtor's account (the debtor at
/// their own return, staff for a tick running as GOD), so no character's command opens a debt
/// on another's wallet. A debt the account cannot cover at its first sweep goes straight to
/// `Delinquent` and out of the due pool (a one-shot has no next period); [`pay_debt`] and
/// [`reinstate_debt`] are its cures.
///
/// # Errors
///
/// Everything [`create_obligation`] refuses.
pub fn create_debt(
    ctx: &mut Ctx<'_>,
    debit_account: AccountId,
    credit_account: AccountId,
    amount: Amount,
    namespace: &str,
) -> Result<ObligationId, EconomyError> {
    let due = ctx.w.world_ic_now().at;
    create_debt_due(ctx, (debit_account, credit_account), amount, namespace, due)
}

/// **[`create_debt`] falling due at `due`**, a World IC instant (doc 41's 2026-11-04 rule: any
/// wait on a player's response is at least 28 IC days): the debt stands `Active` — payable at
/// any time by [`pay_debt`] — until `due`, and is first swept then, going `Delinquent` only if
/// the account cannot cover it. A `due` in the past is due now.
///
/// # Errors
///
/// Everything [`create_obligation`] refuses.
pub fn create_debt_due(
    ctx: &mut Ctx<'_>,
    (debit_account, credit_account): (AccountId, AccountId),
    amount: Amount,
    namespace: &str,
    due: i64,
) -> Result<ObligationId, EconomyError> {
    let due = due.max(ctx.w.world_ic_now().at);
    create_obligation(
        ctx,
        ObligationSpec {
            debit_account,
            credit_account,
            amount,
            schedule: crate::clock::EconomicSchedule::new(
                crate::EconomicClock::WorldIc,
                due,
                None,
                1,
            ),
            grace: crate::obligation::GracePolicy::new(0),
            notify_on_success: true,
            cause: crate::obligation::ObligationCause::Ruleset {
                namespace: SmolStr::new(namespace),
            },
        },
    )
}

/// Whether `o` is a one-term ruleset debt still owed: no cadence, a ruleset cause, and live.
fn owed_debt(o: &crate::obligation::Obligation) -> bool {
    matches!(o.cause, crate::obligation::ObligationCause::Ruleset { .. }) && owed_one_term(o)
}

/// Whether `o` is a one-term debt still owed, whatever its cause: no cadence, and live.
fn owed_one_term(o: &crate::obligation::Obligation) -> bool {
    o.schedule.cadence.is_none()
        && matches!(
            o.status,
            crate::obligation::ObligationStatus::Active
                | crate::obligation::ObligationStatus::Grace { .. }
                | crate::obligation::ObligationStatus::Delinquent
        )
}

/// **The one-term debts `debtor` owes** (doc 41 cut RS.5, `+debts`): every live one-shot
/// ruleset obligation whose debtor is `debtor`, in id order — `namespaces` narrows it to the
/// callers' own (an empty slice reads every ruleset's).
#[must_use]
pub fn debts_of(
    w: &mush_core::World,
    debtor: &PrincipalId,
    namespaces: &[&str],
) -> Vec<crate::obligation::Obligation> {
    debts_of_with(w, debtor, namespaces, &[])
}

/// **[`debts_of`], and the one-shot sanctions keyed under `sanction_prefixes`** (doc 42 cut CR.2,
/// Q-42-7: a captive's release fee, a `Sanction { inspection: "release:..." }` one-shot): every
/// live one-term debt of `debtor`, ruleset or sanction, in id order.
#[must_use]
pub fn debts_of_with(
    w: &mush_core::World,
    debtor: &PrincipalId,
    namespaces: &[&str],
    sanction_prefixes: &[&str],
) -> Vec<crate::obligation::Obligation> {
    let Some(store) = w.module_state::<EconomyStore>() else {
        return Vec::new();
    };
    let mut out: Vec<crate::obligation::Obligation> = store
        .snapshot()
        .open_obligations_of(debtor)
        .filter(|o| &o.debtor == debtor && owed_one_term(o))
        .filter(|o| match &o.cause {
            crate::obligation::ObligationCause::Ruleset { namespace } => {
                namespaces.is_empty() || namespaces.contains(&namespace.as_str())
            }
            crate::obligation::ObligationCause::Sanction { inspection } => sanction_prefixes
                .iter()
                .any(|prefix| inspection.starts_with(prefix)),
            _ => false,
        })
        .cloned()
        .collect();
    out.sort_by_key(|o| o.id);
    out
}

/// **Pay a one-term debt now** (doc 41 cut RS.5, `+debts/pay`): its amount from the debit
/// account to the credit account and the record `Satisfied`, in one post — a delinquent
/// debt is reinstated and settled in the same step, so it never waits on a sweep. The actor
/// lock is [`reinstate_obligation`]'s (the debtor, an authorized officer, or staff), and the
/// post is the actor's own: an account that cannot cover it refuses with nothing written.
/// Idempotent under `obligation.debt/{id}`.
///
/// # Errors
///
/// [`EconomyError::Unauthorized`] (another namespace's record, one that is not a one-term
/// debt, or an actor with no standing over the debit account),
/// [`EconomyError::ObligationTerminal`] for one already paid or cancelled, and every posting
/// refusal (`InsufficientAvailable` among them).
pub fn pay_debt(
    ctx: &mut Ctx<'_>,
    id: ObligationId,
    namespace: &str,
) -> Result<PostOutcome, EconomyError> {
    let o = ruleset_obligation(ctx, id, namespace)?;
    if !owed_debt(&o) {
        return Err(EconomyError::Unauthorized);
    }
    settle_debt(ctx, &o, DebtCause::Ruleset(namespace))
}

/// **[`pay_debt`] for a one-shot sanction keyed under `prefix`** (doc 42 cut CR.2, Q-42-7: a
/// release fee): the same lock over the debit account, the same one post and `Satisfied`.
/// Idempotent under `obligation.debt/{id}`.
///
/// # Errors
///
/// As [`pay_debt`].
pub fn pay_sanction_debt(
    ctx: &mut Ctx<'_>,
    id: ObligationId,
    prefix: &str,
) -> Result<PostOutcome, EconomyError> {
    let cause = DebtCause::Sanction(prefix);
    let o = locked_obligation(ctx, id, cause, false)?;
    if !owed_one_term(&o) {
        return Err(EconomyError::Unauthorized);
    }
    settle_debt(ctx, &o, cause)
}

/// [`pay_debt`] past its lock: the one post, and the record `Satisfied`.
fn settle_debt(
    ctx: &mut Ctx<'_>,
    o: &crate::obligation::Obligation,
    cause: DebtCause<'_>,
) -> Result<PostOutcome, EconomyError> {
    if !o.holders().is_empty() {
        return Err(EconomyError::Unauthorized);
    }
    let id = o.id;
    let namespace = cause.kind();
    let minor = o.amount.minor();
    let mut plan = EconomyPlan::new(
        crate::IdempotencyKey::new("obligation.debt", id.0.to_string()),
        PrincipalId::Object(ctx.actor),
        EconomicCause::Internal {
            kind: SmolStr::new(namespace),
            id: id.0,
        },
        vec![
            crate::RequestedLine {
                account: o.debit_account,
                delta: Amount::from_minor(minor.saturating_neg()),
                memo: "debt".into(),
            },
            crate::RequestedLine {
                account: o.credit_account,
                delta: Amount::from_minor(minor),
                memo: "debt".into(),
            },
        ],
    );
    plan.description = format!("debt #{id} paid");
    let outcome = post(ctx, &plan)?;
    let transaction = match outcome {
        PostOutcome::Posted(tx) => tx,
        PostOutcome::AlreadyPosted(_) => return Err(EconomyError::IdempotencyConflict),
        PostOutcome::NeedsApproval(_) => return Ok(outcome),
    };
    let mut next = crate::commands::transition(
        o,
        crate::obligation::ObligationStatus::Satisfied,
        Some(crate::obligation::ObligationEvent::Settled {
            period: o.periods_settled,
            at: ctx.w.world_ic_now().at,
            transaction: Some(transaction),
        }),
    );
    next.periods_settled = next.periods_settled.saturating_add(1);
    next.settled_total = next.settled_total.saturating_add(1);
    next.schedule.next_due = i64::MAX;
    put_obligation(ctx, next);
    ctx.gate_on_durable_ack();
    Ok(outcome)
}

/// **Return a delinquent one-term debt to the due pool for one more attempt** (doc 41 cut
/// RS.5, Q-41-13: the lessor's desk refusing a delinquent debtor, and the docking check):
/// [`reinstate_obligation`]'s locks, with the one difference a one-shot needs — its due
/// instant is set to now, since re-anchoring a schedule with no cadence leaves it due never,
/// so the next sweep tries it once more. Answers whether it returned to the due pool.
///
/// # Errors
///
/// Everything [`reinstate_obligation`] refuses, and [`EconomyError::Unauthorized`] for a
/// record that is not a one-term debt.
pub fn reinstate_debt(
    ctx: &mut Ctx<'_>,
    id: ObligationId,
    namespace: &str,
) -> Result<bool, EconomyError> {
    let o = ruleset_obligation(ctx, id, namespace)?;
    reinstate_one_term(ctx, &o)
}

/// **[`reinstate_debt`] for a one-shot sanction keyed under `prefix`** (doc 42 cut CR.2: a
/// delinquent release fee at the desk), under the same lock as [`pay_sanction_debt`].
///
/// # Errors
///
/// As [`reinstate_debt`].
pub fn reinstate_sanction_debt(
    ctx: &mut Ctx<'_>,
    id: ObligationId,
    prefix: &str,
) -> Result<bool, EconomyError> {
    let o = locked_obligation(ctx, id, DebtCause::Sanction(prefix), false)?;
    reinstate_one_term(ctx, &o)
}

/// [`reinstate_debt`] past its lock.
fn reinstate_one_term(
    ctx: &mut Ctx<'_>,
    o: &crate::obligation::Obligation,
) -> Result<bool, EconomyError> {
    let id = o.id;
    if o.schedule.cadence.is_some() {
        return Err(EconomyError::Unauthorized);
    }
    if !reinstate_locked(ctx, o)? {
        return Ok(false);
    }
    let Some(mut next) = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|store| store.snapshot().obligation(id).cloned())
    else {
        return Ok(false);
    };
    next.schedule.next_due = ctx.w.world_ic_now().at;
    next.revision = next.revision.saturating_add(1);
    put_obligation(ctx, next);
    Ok(true)
}

/// The most cadence clocks one world may name (E4b1's `@econ/cadence` cap, lifted
/// here so [`create_cadence`] and the staff verb share one number).
pub const MAX_CADENCES: usize = 32;
/// The largest name a cadence stores (the crate's bounded-string discipline).
pub const MAX_CADENCE_NAME_BYTES: usize = 32;

/// Why a cadence clock could not be created.
///
/// A small dedicated error rather than a new [`EconomyError`] variant: creating a
/// clock moves no value, and `sweep::disposition` classifies **every**
/// `EconomyError` by name with no `_` arm, so widening that enum for a
/// non-monetary refusal would force a settlement-disposition decision that does not
/// exist.
#[derive(Clone, Debug, PartialEq, Eq, thiserror::Error)]
pub enum CadenceError {
    /// Empty, or longer than [`MAX_CADENCE_NAME_BYTES`].
    #[error("a cadence needs a name of 1..={MAX_CADENCE_NAME_BYTES} bytes")]
    Name,
    /// A non-positive period.
    #[error("a cadence period must be a positive number of seconds")]
    Period,
    /// The name is taken (case-insensitively).
    #[error("a cadence with that name already exists")]
    Duplicate,
    /// [`MAX_CADENCES`] already exist.
    #[error("this world already has {MAX_CADENCES} cadence clocks")]
    TooMany,
    /// The id allocator is at the `u64` ceiling.
    #[error("the cadence-id allocator is exhausted; nothing was created")]
    Exhausted,
    /// The economy module is not loaded.
    #[error("the economy module is not loaded")]
    NoEconomy,
}

/// Create a cadence clock (E5c, 08d §5.1).
///
/// `@econ/cadence create` is the staff path and calls this; a **ruleset's boot** is
/// the other caller, because a campaign clock named in configuration has to exist
/// before the first period is assessed on it and there is nobody to type the verb at
/// boot. Both go through one creator, so the caps, the duplicate-name rule and the
/// anchoring below cannot drift between them.
///
/// The clock is anchored at **now**, not at the epoch: a clock anchored at zero
/// would "elapse" fifty years on its first sweep and forgive all but its catch-up
/// cap, which reads as a catch-up incident on a clock created a second ago.
///
/// # Errors
///
/// See [`CadenceError`].
pub fn create_cadence(
    ctx: &mut Ctx<'_>,
    name: &str,
    source: crate::clock::CadenceSource,
    period: i64,
    catch_up: Option<u8>,
) -> Result<CadenceId, CadenceError> {
    create_cadence_with_schema(
        ctx,
        name,
        source,
        period,
        catch_up,
        crate::clock::CADENCE_SCHEMA_LEGACY,
    )
}

/// [`create_cadence`] with an explicit record `schema` — the boot path for a
/// **declared** cadence (SP1, D-LBK-7) stamps [`crate::clock::CADENCE_SCHEMA_DECLARED`]
/// at creation; every runtime creator stamps the legacy schema through the public
/// verb. Same caps, same duplicate-name rule, same anchoring.
pub(crate) fn create_cadence_with_schema(
    ctx: &mut Ctx<'_>,
    name: &str,
    source: crate::clock::CadenceSource,
    period: i64,
    catch_up: Option<u8>,
    schema: u16,
) -> Result<CadenceId, CadenceError> {
    let name = name.trim();
    if name.is_empty() || name.len() > MAX_CADENCE_NAME_BYTES {
        return Err(CadenceError::Name);
    }
    if period <= 0 {
        return Err(CadenceError::Period);
    }
    {
        let store = ctx
            .w
            .module_state::<EconomyStore>()
            .ok_or(CadenceError::NoEconomy)?;
        if store.snapshot().cadences().count() >= MAX_CADENCES {
            return Err(CadenceError::TooMany);
        }
        if store
            .snapshot()
            .cadences()
            .any(|c| c.name.eq_ignore_ascii_case(name))
        {
            return Err(CadenceError::Duplicate);
        }
    }
    let now = ctx.w.now();
    let ic_now = ctx.w.game_now_unix();
    let id = {
        let store = ctx
            .w
            .module_state_mut::<EconomyStore>()
            .ok_or(CadenceError::NoEconomy)?;
        store.alloc_cadence().ok_or(CadenceError::Exhausted)?
    };
    let c = crate::clock::CadenceClock {
        id,
        name: SmolStr::new(name),
        source,
        period,
        // Clamped at both ends by `advance_cadence` anyway; clamped here too so the
        // stored record never *claims* a cap it cannot honour.
        catch_up_cap: catch_up
            .unwrap_or(crate::DEFAULT_CATCH_UP)
            .clamp(1, crate::MAX_CATCH_UP_CAP),
        position: 0,
        advanced_at: match source {
            crate::clock::CadenceSource::RealUtc => now,
            crate::clock::CadenceSource::WorldIc => ic_now,
            crate::clock::CadenceSource::Manual => 0,
        },
        revision: 1,
        generation: crate::clock::CADENCE_GENERATION_INITIAL,
        schema,
    };
    put_cadence(ctx, c);
    let meta = ctx
        .w
        .module_state::<EconomyStore>()
        .map(EconomyStore::meta_doc);
    if let Some(meta) = meta {
        persist_meta(ctx.out, meta);
    }
    ctx.gate_on_durable_ack();
    Ok(id)
}

/// Install an obligation into RAM and queue its container doc (E4b1).
///
/// The latch rule (§4.2) is trivially satisfied here and worth stating: an
/// [`crate::Obligation`] carries **no journal-authority field at all**. Its money is
/// the journal — every settled period is an ordinary transaction — while its status,
/// schedule and history are doc authority end to end (D-E4-5), so a status write can
/// never make a doc disagree with the journal at a sequence it claims.
pub(crate) fn put_obligation(ctx: &mut Ctx<'_>, o: crate::obligation::Obligation) {
    let (changed, before) = {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return;
        };
        // E4c: an event marks a **transition**, not a write. An obligation is
        // re-persisted on every settled period, and an observer that published one
        // canon line per rent payment would be a chronicle nobody could read.
        let before = store.snapshot.obligation(o.id);
        let changed = before.map(|p| p.status.kind()) != Some(o.status.kind());
        let before = before.map(|p| vec![p.debtor.clone(), p.creditor.clone()]);
        store.snapshot.put_obligation(o.clone());
        (changed, before.unwrap_or_default())
    };
    persist_obligation(ctx.out, &o);
    let debt = Written::Obligation {
        debt: &o,
        before: &before,
    };
    written(ctx.w, debt);
    if changed {
        crate::observer::emit(
            ctx,
            &crate::record::EconomicEvent::ObligationChanged {
                id: o.id,
                status_kind: o.status.kind(),
            },
        );
    }
}

/// Install a cadence clock into RAM and queue its container doc (E4b1, D-E4-2).
pub(crate) fn put_cadence(ctx: &mut Ctx<'_>, c: crate::clock::CadenceClock) {
    {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return;
        };
        store.snapshot.put_cadence(c.clone());
    }
    persist_cadence(ctx.out, &c);
}

/// Preflight both the supplied consent and the actual retained identity.
/// In particular, clearing a marker on a cloned record does not restore legacy
/// mutation authority. Read-only visibility remains a separate policy.
pub(crate) fn require_legacy_contract(
    ctx: &impl Asks,
    contract: &crate::contract::EconomicContract,
) -> Result<(), EconomyError> {
    let store = ctx
        .world()
        .module_state::<EconomyStore>()
        .ok_or(EconomyError::EconomyFrozen)?;
    if crate::contract::managed::legacy_contract(contract, store.snapshot()) {
        Ok(())
    } else {
        Err(EconomyError::ManagedContract)
    }
}

/// A complete ordinary contract document admitted before any preceding money
/// publication. No generic mutable record accessor is exposed.
///
/// The latch rule (§4.2) holds here the way it does for an obligation: an
/// [`crate::EconomicContract`] carries **no journal-authority field**. Its money is
/// the journal — the escrow holds, the settlement transaction — while its state,
/// acceptances, attestations and roles are doc authority end to end (D-E4-5), so a
/// state write can never make a doc disagree with the journal at a sequence it
/// claims.
///
/// [`crate::snapshot::EconomySnapshot::put_contract`] re-derives the custody locks from the record's
/// `DepositInto` conditions as it installs it, so the lock lifts on exactly the
/// state change that is being written and never a moment earlier.
#[derive(Clone)]
pub(crate) struct LegacyContractWrite {
    contract: crate::contract::EconomicContract,
}
impl LegacyContractWrite {
    pub(crate) fn settled(mut self, transaction: TransactionId) -> Self {
        self.contract.state = crate::contract::ContractState::Settled { transaction };
        self.contract.settle_attempts = 0;
        self
    }

    /// The acceptance already admitted these exact considerations. Replace only
    /// the predicted new hold IDs with the actual IDs returned by that post.
    pub(crate) fn landed_escrow(mut self, predicted: &[HoldId], placed: &[HoldId]) -> Self {
        self.contract
            .escrow
            .retain(|hold| !predicted.contains(hold));
        self.contract.escrow.extend(placed.iter().copied());
        self
    }
}

pub(crate) fn prepare_contract_write(
    ctx: &Ctx<'_>,
    contract: crate::contract::EconomicContract,
) -> Result<LegacyContractWrite, EconomyError> {
    require_legacy_contract(ctx, &contract)?;
    let current = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|store| store.snapshot().contract(contract.id));
    if current.is_none_or(|old| {
        old.issuer != contract.issuer
            || old.consent != contract.consent
            || old.amendments != contract.amendments
    }) {
        let attachment = crate::facts::scoped::prepare_attachment(ctx, &contract)
            .map_err(|_| EconomyError::Unauthorized)?;
        if !attachment.matches(&contract) {
            return Err(EconomyError::Unauthorized);
        }
    }
    Ok(LegacyContractWrite { contract })
}

/// Only synchronous offer/amendment code holds this exact attachment preflight.
/// No provider callback or actor/subject replacement occurs after money lands.
pub(crate) fn prepare_contract_write_authorized(
    ctx: &Ctx<'_>,
    contract: crate::contract::EconomicContract,
    attachment: &crate::facts::scoped::FactAttachment,
) -> Result<LegacyContractWrite, EconomyError> {
    require_legacy_contract(ctx, &contract)?;
    if !attachment.matches(&contract) {
        return Err(EconomyError::Unauthorized);
    }
    Ok(LegacyContractWrite { contract })
}

/// Direct document-only legacy write. A refusal happens before RAM, deferred
/// persistence, or observer publication. Post-money callers prepare the image
/// before posting and call `install_contract_write` instead.
pub(crate) fn put_contract(
    ctx: &mut Ctx<'_>,
    contract: crate::contract::EconomicContract,
) -> Result<(), EconomyError> {
    let prepared = prepare_contract_write(ctx, contract)?;
    install_contract_write(ctx, prepared);
    Ok(())
}

/// Emit a `ContractChanged` observer event while temporarily suppressing officer notice
/// fan-out for `suppressed_orgs` (P2-MOD-12: self-cancel/amend on unaccepted external orgs).
pub(crate) fn emit_contract_changed_with_suppression(
    ctx: &mut Ctx<'_>,
    event: &crate::record::EconomicEvent,
    suppressed_orgs: &[mush_org::OrgId],
) {
    let previous = if suppressed_orgs.is_empty() {
        None
    } else {
        ctx.w.module_state_mut::<EconomyStore>().map(|store| {
            let prev = store.suppressed_notice_orgs.clone();
            store
                .suppressed_notice_orgs
                .extend(suppressed_orgs.iter().copied());
            prev
        })
    };
    crate::observer::emit(ctx, event);
    if let (Some(prev), Some(store)) = (previous, ctx.w.module_state_mut::<EconomyStore>()) {
        store.suppressed_notice_orgs = prev;
    }
}

/// Install the already-admitted document and publish its normal legacy event.
pub(crate) fn install_contract_write(ctx: &mut Ctx<'_>, prepared: LegacyContractWrite) {
    let c = prepared.contract;
    let (before_rec, changed, created_by, filed_salvage_claim) = {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return;
        };
        // Only a real **state transition** is an event (E4c). A contract doc is
        // rewritten by every builder verb, every acceptance and every failed settle
        // attempt; publishing all of those would make the canon bridge a firehose.
        let before_rec = store.snapshot.contract(c.id).cloned();
        let before = before_rec.as_ref().map(|p| p.state.kind());
        let after = c.state.kind();
        // P2-MOD-11: stamp the immutable creator on initial contract creation.
        if before.is_none() {
            store.snapshot.set_contract_creator(c.id, ctx.actor);
        }
        store.snapshot.put_contract(c.clone());
        (
            before_rec,
            before != Some(after),
            store.snapshot.contract_creator(c.id),
            store.snapshot.is_filed_salvage_claim(c.id),
        )
    };
    persist_contract(ctx.out, &c, created_by, filed_salvage_claim);
    let before_parties = before_rec.as_ref().map(|c| c.consent.parties.as_slice());
    let contract = Written::Contract {
        contract: &c,
        before: before_parties.unwrap_or_default(),
    };
    written(ctx.w, contract);
    if changed {
        // The **landed transaction id** is the event's dedupe key (§6.1): a
        // settlement finished a second time — by the sweep's `AlreadyPosted` retry,
        // or by boot reading the same deterministic key out of the idempotency
        // index — carries the same id, so a publishing observer can tell a repeat
        // from a new settlement. A non-money transition carries `None`.
        let transaction = match &c.state {
            crate::contract::ContractState::Settled { transaction } => Some(*transaction),
            _ => None,
        };
        let suppressed = crate::contract_live::suppressed_external_orgs_for_transition(
            ctx,
            before_rec.as_ref(),
            &c,
        );
        emit_contract_changed_with_suppression(
            ctx,
            &crate::record::EconomicEvent::ContractChanged {
                id: c.id,
                state: c.state.kind(),
                transaction,
            },
            &suppressed,
        );
    }
}

// ---- title issuance for registered system principals (E4c, §6.1 item 6) ----

/// The one [`AuthEval`] a [`issue_title`] post runs under: it authorizes **exactly
/// one** `AssetOp::Title`, for exactly the object, owner and compartment the caller
/// named, on behalf of exactly the registered issuer — and nothing else at all.
///
/// Every other method keeps the trait's `false` default, so this authority cannot
/// move money, transfer a title, encumber, assign, touch a vault, qualify an
/// approver, or reach a reservation. It is not a staff impersonation: `WorldAuth`
/// would refuse the same plan outright, because a `System` principal is not an
/// object and nobody acts for one.
struct TitleIssuerAuth {
    issuer: PrincipalId,
    object: ObjId,
    owner: PrincipalId,
    scope: Option<OrgScopeId>,
}

impl AuthEval for TitleIssuerAuth {
    /// No money authority whatsoever — a title issuer mints records, never value.
    fn authorize(&self, _actor: &PrincipalId, _account: &Account, _delta: Amount) -> bool {
        false
    }
    fn authorize_asset(
        &self,
        actor: &PrincipalId,
        asset: Option<&EconomicAsset>,
        op: &AssetOp,
    ) -> bool {
        asset.is_none()
            && *actor == self.issuer
            && matches!(op, AssetOp::Title { object, owner, scope, .. }
                if *object == self.object && *owner == self.owner && *scope == self.scope)
    }
}

/// Mint a title record for `object` on behalf of a **registered** system principal
/// (D-E3-13, fed back by E5's 08d §7 item 4).
///
/// E3 made creating a title staff-only (invariant 20) because the alternative was a
/// capability any org officer could be granted, and title is the thing money buys.
/// But a ruleset that *produces* things — E5's `sys:wod.housing` handing a character
/// the flat they just bought, E7's production output — cannot ask a staffer to type
/// `@asset/title` for every one of them. The resolution is the **frozen-table**
/// pattern this crate already uses for custody providers and the capability
/// vocabulary: an issuer is part of server composition
/// ([`crate::EconomyModule::with_title_issuers`]), not something a command, a
/// document or a grant can add to. An unregistered issuer is refused here, before
/// anything is built, and would be refused again at the engine seam.
///
/// The effect is an ordinary journaled `Created` [`crate::AssetEffect`] with cause
/// `Internal { kind: "title.issue", id: object }` and the deterministic idempotency
/// key `title.issue/{object}`, so two calls for one object resolve to the same
/// transaction rather than racing the `AssetExists` check. The **transaction's actor
/// is the issuer**, so the journal says who minted it forever.
///
/// # Errors
///
/// [`EconomyError::Unauthorized`] for an unregistered issuer or an owner/scope pair
/// the compartment rules refuse; every other refusal is the ordinary posting error.
pub fn issue_title(
    ctx: &mut Ctx<'_>,
    object: ObjId,
    owner: PrincipalId,
    scope: Option<OrgScopeId>,
    issuer: mush_org::SystemPrincipalId,
    catalog: Option<crate::record::CatalogRef>,
) -> Result<PostOutcome, EconomyError> {
    // E4c verify fold, E6: **the object has to exist.** The staff path reaches
    // `@asset/title` through `asset_target`, which resolves a live world object; this
    // one took an `ObjId` from its caller and minted title for whatever number it was
    // handed. A title record on a destroyed or never-created object is an asset the
    // economy will carry forever, that no custody provider can locate, that
    // `@asset/show` renders as a ghost, and that boot's reconciliation pass must
    // freeze. Refuse it where it is cheap.
    if !approver_live(ctx.w, object) {
        tracing::warn!(
            issuer = issuer.as_str(),
            object = object.0,
            "economy: a title issuer named an object that is not a live world object; refused"
        );
        return Err(EconomyError::NoSuchAsset(object));
    }
    let registered = ctx
        .w
        .module_state::<EconomyStore>()
        .is_some_and(|s| s.is_title_issuer(&issuer));
    if !registered {
        tracing::warn!(
            issuer = issuer.as_str(),
            object = object.0,
            "economy: an unregistered system principal tried to issue title; refused"
        );
        return Err(EconomyError::Unauthorized);
    }
    // Invariant 18's world half, which the injected authority cannot ask (it holds
    // no `&World`): a scoped title must name the compartment's own organization.
    if !scope_coherent(ctx.w, scope, &owner) {
        return Err(EconomyError::ScopeOwnerMismatch);
    }
    // E4c verify fold, E7: the key carries the object's **title generation** — how
    // many `Created` title effects the journal already has for it. `title.issue/{object}`
    // alone made a re-issue after a write-off an idempotency HIT: the caller got
    // `AlreadyPosted(<the old transaction>)`, which reads as success, and no title was
    // minted. A ruleset handing out the same flat twice would have handed it out once.
    // Two calls in the same generation still resolve to one transaction, which is the
    // property the key exists for.
    let generation = title_generation(ctx, object);
    let actor = PrincipalId::System(issuer);
    let mut plan = EconomyPlan::new(
        crate::record::IdempotencyKey::new(
            SmolStr::new_static("title.issue"),
            SmolStr::new(format!("{}/{generation}", object.0)),
        ),
        actor.clone(),
        EconomicCause::Internal {
            kind: SmolStr::new_static("title.issue"),
            id: u64::from(object.0),
        },
        Vec::new(),
    );
    plan.asset_ops = vec![AssetOp::Title {
        object,
        owner: owner.clone(),
        scope,
        // E6c B4(a): the issuer says what the thing **is**, at the moment title is
        // minted. `AssetOp::Title` has carried a `catalog` since E3 and **both**
        // producers hard-coded `None`, so nothing a ruleset produced could ever be
        // catalogued at birth — which made every catalogue-keyed rule (E6b's fence
        // baseline first, E6c's own entry lookup second) unreachable for it, and
        // `AssetOp::SetCatalog` a mandatory second act for every single sale.
        catalog,
    }];
    plan.description = format!("title issued for #{} by {actor:?}", object.0);
    let auth = TitleIssuerAuth {
        issuer: actor,
        object,
        owner,
        scope,
    };
    post_with(ctx, &plan, PostAuth::Injected(&auth))
}

/// How many title records the journal has already `Created` for `object` (E4c
/// verify fold, E7) — the generation the next issue mints under.
///
/// The **journal** and not the live asset, because that is the record a write-off
/// leaves behind: the asset is `WrittenOff`, the effect that created it is still
/// there, and "how many times has this been titled" is exactly what the key needs.
fn title_generation(ctx: &Ctx<'_>, object: ObjId) -> u64 {
    // J2: counted by the index over every transaction ever posted, not over the
    // bodies the RAM tail happens to hold.
    ctx.w
        .module_state::<EconomyStore>()
        .map_or(0, |store| store.created_count(object))
}

/// Record that this contract's settlement reached the chronicle (E4c verify fold,
/// V2+V3+V5).
///
/// The canon **bridge** calls it — from `mush-server`, after `mush_canon::commit`
/// returned an id — and it is the whole reason publication stopped being
/// best-effort: the marker is durable, so a commit that failed leaves it unset and
/// the sweep re-announces the settlement on its next fire. It is deliberately a
/// narrow, public seam rather than a general "write this contract" API: an observer
/// may record *that it published*, and nothing else.
///
/// Idempotent, and never moves an existing marker: the first line published is the
/// line, and re-pointing it at a second one would be admitting the duplicate this
/// exists to prevent.
pub fn mark_canon_published(ctx: &mut Ctx<'_>, id: crate::ids::ContractId, canon_ref: &str) {
    let Some(mut c) = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().contract(id).cloned())
    else {
        return;
    };
    if c.consent.managed.is_some() || c.canon_published.is_some() {
        return;
    }
    c.canon_published = Some(SmolStr::new(canon_ref));
    c.revision = c.revision.saturating_add(1);
    if let Err(error) = put_contract(ctx, c) {
        tracing::error!(%error, "economy: legacy contract document refused before publication");
    }
}

/// The system principal every contract's escrow is made out to (§5).
///
/// It is not a faucet and owns no account. Its whole job is to be a beneficiary
/// **nobody acts for** ([`WorldAuth::acts_for`] returns `false` for every `System`
/// principal, staff included), so a reservation whose purpose is a contract's escrow
/// is capturable only through [`crate::ContractAuth`] — never from a command, never
/// by the payer who placed it, and never by the payee who is owed it.
#[must_use]
pub(crate) fn contract_principal() -> PrincipalId {
    PrincipalId::System(
        mush_org::SystemPrincipalId::new("economy.contract").expect("valid system principal"),
    )
}

// ---- engine-owned reservation namespaces (E7 cut 9 fold, C2/E2(a)) ---------

/// The `HoldPurpose::Reservation { kind }` namespaces the **engine owns**, and
/// which `@hold/release` and `@hold/capture` therefore refuse (E7 cut 9 independent
/// verify fold, C2; decision E2(a)).
///
/// `HoldPurpose::Escrow` was the first of these and is handled by its own clause in
/// `WorldAuth::authorize_hold`, because a contract's escrow has a contract to name.
/// A campaign bond has none — §4.0g (iv) chose `Reservation` for exactly that reason
/// — and the cost was not seen: `authorize_hold` locked only `Escrow`, so the bond's
/// *placer* released it and its *beneficiary* captured it through the economy's own
/// verbs, with no campaign transition, nothing paused and nothing paged, while the
/// campaign settlement read the vanished hold as a replay hit.
///
/// It is a **frozen table in code**, not a document, a grant or a command argument:
/// a namespace any caller could stamp on a purpose is not a lockout, it is a hole.
/// A hold in one of these namespaces moves only through
/// [`settle_engine_reservation`], which is the seam the placing engine settles under.
///
/// **E7 residue pass 1, R1** adds `"industry.workorder"` — the work-order budget
/// hold `mush-industry`'s `@wo/submit` places on `WorkOrder::budget_account` before
/// it submits. It is a **money hold on an account**, which is the only thing this
/// table can guard (10b §15.5, G2): a K4b inventory `ReservationRecord` is locked
/// out structurally by the `(OwnerId, AuthorityGuardKind::Reservation)` registry and
/// never belongs here. Without the entry, an order's own owner could `@hold/release`
/// the reservation out from under a running order and produce for free.
///
/// **Doc 20 cut SM.3a** adds `"tacsim.tv.deposit"` — the terrain vehicle's deposit,
/// a money hold the game places on the pilot's own account when Occator leases them
/// a rig. Only `settle_engine_reservation` may release or capture it, so the pilot
/// cannot `@hold/release` the deposit with the rig still aboard. It is the first
/// game-namespace string compiled into this platform crate, and that is deliberate:
/// this table is frozen in code and is not registrable at runtime (so no module can
/// widen what `authorize_hold` refuses after boot), and the platform runs one game
/// (the single-game direction), so the game's namespace sits beside the engine
/// crates' namespaces rather than behind a registration seam that does not exist.
///
/// **Doc 39 cut IN.3** adds `"industry.booking"` — an order contract's booking fee (one
/// slot-day), held on the payer's account when the order is booked and forfeit to the
/// facility on a cancel. Only the contract's engine may settle it, so the payer cannot
/// `@hold/release` a booking out from under a queued order.
pub const ENGINE_OWNED_RESERVATIONS: &[&str] = &[
    "campaign.operation",
    "industry.workorder",
    "tacsim.tv.deposit",
    "relay.message",
    "industry.booking",
];

/// Whether `purpose` is a reservation in an [`ENGINE_OWNED_RESERVATIONS`] namespace.
#[must_use]
pub fn is_engine_owned_reservation(purpose: &crate::record::HoldPurpose) -> bool {
    match purpose {
        crate::record::HoldPurpose::Reservation { kind, .. } => {
            ENGINE_OWNED_RESERVATIONS.contains(&kind.as_str())
        }
        crate::record::HoldPurpose::Escrow { .. } | crate::record::HoldPurpose::Manual { .. } => {
            false
        }
    }
}

/// **What a reservation of `kind` is**, for people: `booking fee of works order 170`, or
/// `booking fee of a works order` without the number of its subject. A kind with no words here goes
/// by its own.
#[must_use]
pub fn reservation_words(kind: &str, id: Option<u64>) -> String {
    let (what, one, subject) = match kind {
        "campaign.operation" => ("bond", "an", "operation"),
        "industry.workorder" => ("budget", "a", "work order"),
        "industry.booking" => ("booking fee", "a", "works order"),
        "tacsim.tv.deposit" => ("deposit", "a", "rig lease"),
        "relay.message" => ("fee", "a", "relay purchase"),
        "market.bid" => ("money", "a", "bid"),
        crate::core_integration::HOLD_PURPOSE => ("price", "a", "core order"),
        crate::core_refit::HOLD_PURPOSE => ("price", "a", "core fitting"),
        crate::bay_refit::HOLD_PURPOSE => ("price", "a", "bay refit"),
        _ => return id.map_or_else(|| kind.to_owned(), |id| format!("{kind} #{id}")),
    };
    match id {
        Some(id) => format!("{what} of {subject} {id}"),
        None => format!("{what} of {one} {subject}"),
    }
}

/// The injected authority one engine-owned reservation is settled under. It is
/// deliberately built **per settlement, around one hold**, exactly as
/// [`crate::ContractAuth`] is built around one contract's own escrow: it authorizes a
/// `Release` of that hold, or a `Capture` of one named amount of it (its whole
/// amount, or the part [`capture_engine_reservation_part`] names) plus the two lines
/// that move it, and nothing else at all.
struct EngineReservationAuth {
    hold: Hold,
    /// The account a capture pays. `None` settles as a release.
    capture_to: Option<AccountId>,
    /// How much a capture takes: the hold's own amount, or a part of it
    /// (`0 < amount <= hold.amount`). The rest is released by the same effect.
    amount: Amount,
}

impl AuthEval for EngineReservationAuth {
    fn authorize(&self, _actor: &PrincipalId, account: &Account, delta: Amount) -> bool {
        // A release moves no money at all; only a capture writes lines, and it writes
        // exactly two: the hold's own account debited by the hold's own amount, and
        // the named beneficiary account credited by the same. Anything else — a third
        // line, a different account, a different figure — is refused here.
        let Some(to) = self.capture_to else {
            return false;
        };
        if delta.is_negative() {
            account.id == self.hold.account && delta.checked_neg() == Some(self.amount)
        } else {
            account.id == to && delta == self.amount
        }
    }

    fn authorize_hold(&self, _actor: &PrincipalId, hold: &Hold, op: &HoldOp) -> bool {
        if hold.id != self.hold.id || !is_engine_owned_reservation(&hold.purpose) {
            return false;
        }
        match op {
            HoldOp::Release { hold: id } => self.capture_to.is_none() && *id == hold.id,
            HoldOp::Capture { hold: id, amount } => {
                self.capture_to.is_some() && *id == hold.id && *amount == self.amount
            }
            HoldOp::Place { .. } | HoldOp::Expire { .. } => false,
        }
    }
}

/// **Settle one engine-owned reservation** — the only path a hold in an
/// [`ENGINE_OWNED_RESERVATIONS`] namespace moves through (E7 cut 9 fold, E2(a)).
///
/// `capture_to` is `None` for a release and `Some(account)` for a capture to that
/// account. The plan is the caller's — its key, cause and description are what the
/// journal records — but the authority is this crate's, so the placing engine cannot
/// hand itself any power beyond releasing or capturing the one hold it names.
///
/// # Errors
///
/// [`EconomyError::Unauthorized`] when the hold is absent, is not live, or is not in
/// an engine-owned namespace; every other refusal is the ordinary posting error.
pub fn settle_engine_reservation(
    ctx: &mut Ctx<'_>,
    plan: &EconomyPlan,
    hold: HoldId,
    capture_to: Option<AccountId>,
) -> Result<PostOutcome, EconomyError> {
    let Some(hold) = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().hold(hold).cloned())
        .filter(|h| is_engine_owned_reservation(&h.purpose))
    else {
        return Err(EconomyError::Unauthorized);
    };
    let amount = hold.amount;
    let auth = EngineReservationAuth {
        hold,
        capture_to,
        amount,
    };
    post_with(ctx, plan, PostAuth::Injected(&auth))
}

/// **Capture part of one engine-owned reservation** — [`settle_engine_reservation`]'s
/// capture with an explicit `amount` (`0 < amount <= hold.amount`) in place of the
/// hold's whole amount. The economy's own `HoldOp::Capture` releases the uncaptured
/// remainder by the same effect, so this is the same seam and the same one post: the
/// plan carries one `Capture { hold, amount }` and the two lines that move `amount`
/// from the hold's account to `capture_to` (doc 36 cut GC.9: a lease deposit that
/// pays the rig's restoration and releases the rest).
///
/// # Errors
///
/// [`EconomyError::Unauthorized`] when the hold is absent, is not live, is not in an
/// engine-owned namespace, or `amount` is not positive or exceeds the hold; every
/// other refusal is the ordinary posting error.
pub fn capture_engine_reservation_part(
    ctx: &mut Ctx<'_>,
    plan: &EconomyPlan,
    hold: HoldId,
    capture_to: AccountId,
    amount: Amount,
) -> Result<PostOutcome, EconomyError> {
    let Some(hold) = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().hold(hold).cloned())
        .filter(|h| is_engine_owned_reservation(&h.purpose))
        .filter(|h| !amount.is_negative() && !amount.is_zero() && amount <= h.amount)
    else {
        return Err(EconomyError::Unauthorized);
    };
    let auth = EngineReservationAuth {
        hold,
        capture_to: Some(capture_to),
        amount,
    };
    post_with(ctx, plan, PostAuth::Injected(&auth))
}

// ---- the layered-module escalation seam (E5b) ------------------------------

/// **Open (or reuse) one level-2 record on behalf of a module layered on the
/// economy** — E5b's housing today (08d §4).
///
/// It is the same `sweep`-side ladder every economy page goes through, with the
/// same three dedupe rules: one open record per subject, an acknowledged record
/// **reopened** rather than replaced once its cause comes back past the cool-off,
/// and the acknowledgement/`@econ/alerts`/GC lifecycle a staffer already knows. The
/// alternative — a second ladder inside housing — would have given a staffer two
/// alert lists with two acknowledgement verbs and two renotify schedules for one job,
/// which is exactly what 08a decision 25 is written against.
///
/// The `subject` is an [`crate::EscalationSubject::HousingProperty`] /
/// `HousingTenancy` id the economy stores and renders but never interprets: the
/// dependency runs housing → economy, so the ladder cannot resolve the record it
/// names, and it does not have to — the point of a level-2 page is the **filled-in
/// recommended command**, which the caller supplies.
///
/// Returns `None` only when the economy is not loaded or the escalation allocator is
/// exhausted; the caller must still do whatever it was going to do to the subject
/// (E4b1's B2 rule: the subject stops either way).
pub fn open_escalation(
    ctx: &mut Ctx<'_>,
    kind: crate::escalation::EscalationKind,
    subject: crate::escalation::EscalationSubject,
    context: String,
    recommended: Vec<String>,
) -> Option<crate::ids::EscalationId> {
    let now = ctx.w.now();
    crate::sweep::page(ctx, kind, subject, None, context, recommended, now)
}

/// Acknowledge an open escalation record on behalf of `by` — the seam a layered
/// module uses when **the cause resolved itself** (E5a's S8: a tenancy that
/// recovered out of `EvictionPending` must ack the page it opened, or a staffer is
/// left holding an alert about a home that is fine).
///
/// Idempotent: a record that is already acknowledged, or is not there at all, is
/// left exactly as it is and answers `false`. It deliberately does **not** resume
/// anything — resumption is subject-specific and belongs to whoever owns the
/// subject (`@econ/ack` does the obligation half).
pub fn acknowledge_escalation(ctx: &mut Ctx<'_>, id: crate::ids::EscalationId, by: ObjId) -> bool {
    let record = ctx
        .w
        .module_state::<EconomyStore>()
        .and_then(|s| s.escalation(id).cloned());
    let Some(mut record) = record.filter(crate::escalation::Escalation::is_open) else {
        return false;
    };
    let now = ctx.w.now();
    record.acked_by = Some(by);
    record.acked_at = Some(now);
    record.revision = record.revision.saturating_add(1);
    put_escalation(ctx, record);
    true
}

/// Install an escalation record into RAM and queue its leaf doc (E4b1, §4.6).
pub(crate) fn put_escalation(ctx: &mut Ctx<'_>, e: crate::escalation::Escalation) {
    {
        let Some(store) = ctx.w.module_state_mut::<EconomyStore>() else {
            return;
        };
        store.put_escalation(e.clone());
    }
    persist_escalation(ctx.out, &e);
}

/// Common tail: turn a [`PlanResult`] into a durable-gated outcome or an error.
fn finish(
    ctx: &mut Ctx<'_>,
    outcome: PlanResult,
    providers: &crate::custody::CustodyTable,
    requester: &PrincipalId,
    companions: Vec<crate::contract::EconomicContract>,
) -> Result<PostOutcome, EconomyError> {
    match outcome {
        PlanResult::AlreadyPosted(id) => {
            // R-R2: an idempotency HIT during the ORIGINAL's durability window must
            // not confirm before the original is durable — else a retry (a
            // deterministic reversal key, or a ruleset's stable key) could deliver
            // "already posted" for a transaction whose sole durable write then drops,
            // so it never happened at reboot (balances are journal-derived). Gating
            // rides the E0 retained-seal re-emit: a HIT's durable flush carries any
            // un-acked sealed journal chunk (the original's), so the confirmation
            // waits for it to ack. (An original still in the open chunk is covered by
            // its own in-flight strict gate; that residual sub-window closes with the
            // deferred durability checkpoint, R-D1.)
            ctx.gate_on_durable_ack_strict();
            Ok(PostOutcome::AlreadyPosted(id))
        }
        // The plan is well-formed and authorized but unapproved: mint (or re-serve)
        // its request. Nothing posts either way — this is not a refusal, it is the
        // §4.6 escalation, and the requester's next submission of the SAME plan
        // posts once the approvals are live-qualifying.
        PlanResult::NeedsApproval(need) => mint_or_serve_approval(ctx, &need, requester),
        PlanResult::Refused(e) => Err(e),
        PlanResult::Post(prepared) => {
            // The module-layer custody arity cap: refuse a shape that could
            // half-apply, BEFORE any provider is called.
            if prepared.custody_effects.len() > MAX_CUSTODY_EFFECTS_AT_MODULE {
                return Err(EconomyError::TooLarge(
                    "one custody op per plan at the module layer",
                ));
            }
            let now = ctx.w.now();
            // Prove the exact journal append and every economic post-image
            // representable before custody can move an object. This closes the
            // K0 poison-append seam without changing E3's rule that the world move
            // occurs before the economic state becomes live.
            let commit = prepare_commit(ctx, &prepared, now, companions)?;
            // §4.2 step 2: the world moves BEFORE the store advances, and only from
            // the prepared effects (never the plan's ops — see `AlreadyPosted` above,
            // which performs zero world mutation). **This is the last fallible act
            // of a post** (08c §12): `install_commit` below cannot fail.
            run_custody_effects(ctx, &prepared, providers)?;
            let thefts = thefts_changed(ctx.w, &commit.asset_docs);
            let txid = install_commit(ctx, commit);
            // Invariant 9 / R-R1: the "posted" confirmation must never outrun the
            // durable ack — strict so a dropped write suppresses it entirely.
            ctx.gate_on_durable_ack_strict();
            // E4c §6.1 item 3: the compact events, **post-commit**. Nothing fallible
            // remains, so an observer can never see a state that still rolls back.
            emit_post_events(ctx, txid, &thefts);
            Ok(PostOutcome::Posted(txid))
        }
    }
}

/// The assets on which `after` files or lifts a theft report. Read before the post is installed.
fn thefts_changed(w: &World, after: &[EconomicAsset]) -> Vec<ObjId> {
    let Some(store) = w.module_state::<EconomyStore>() else {
        return Vec::new();
    };
    let reported = |object| {
        let before = store.snapshot().asset(object);
        before.is_some_and(|asset| asset.stolen.is_some())
    };
    after
        .iter()
        .filter(|asset| asset.stolen.is_some() != reported(asset.object))
        .map(|asset| asset.object)
        .collect()
}

/// Announce what one committed transaction did (E4c, §6.1 item 3) — **ids and kinds
/// only** (D-E4-13).
///
/// Read back out of the indexed transaction rather than the plan, so an event can
/// only ever describe something the journal has: the reservation ids come from the
/// hold effects, the title ids from the asset effects, and no amount, party, memo or
/// `cause` string is carried anywhere.
///
/// `thefts` are the assets whose theft report it filed or lifted ([`thefts_changed`]).
fn emit_post_events(ctx: &mut Ctx<'_>, txid: TransactionId, thefts: &[ObjId]) {
    let events: Vec<crate::record::EconomicEvent> = {
        let Some(store) = ctx.w.module_state::<EconomyStore>() else {
            return;
        };
        if store.observers.is_empty() {
            return;
        }
        let Some(tx) = store.transaction(txid) else {
            return;
        };
        let mut v = vec![crate::record::EconomicEvent::TransactionPosted { id: txid }];
        for e in &tx.hold_effects {
            v.push(crate::record::EconomicEvent::HoldChanged {
                id: e.hold.id,
                kind: e.kind,
            });
        }
        for e in &tx.asset_effects {
            v.push(crate::record::EconomicEvent::AssetTitleChanged {
                object: e.object,
                kind: e.kind,
                theft: thefts.contains(&e.object),
                revision: e.post.revision,
            });
        }
        v
    };
    for ev in &events {
        crate::observer::emit(ctx, ev);
    }
}

/// A fully bounded economy post-image. Building this value is fallible but leaves
/// the world and the economy store untouched; installation only checks that the
/// allocator and ledger tail still match the exact preparation point.
struct PreparedEconomyCommit {
    txid: TransactionId,
    next_transaction: u64,
    journal_seq: u64,
    journal: PreparedLedgerAppend,
    /// What the post changes (W1-F1): applied to the live snapshot at install.
    delta: crate::engine::Delta,
    transaction: EconomicTransaction,
    account_docs: Vec<Account>,
    asset_docs: Vec<EconomicAsset>,
    hold_docs: Vec<Hold>,
    /// Caller-supplied container docs that must be durable with this post (B2).
    contract_docs: Vec<crate::contract::EconomicContract>,
}

fn prepare_commit(
    ctx: &Ctx<'_>,
    prepared: &Prepared,
    now: i64,
    companions: Vec<crate::contract::EconomicContract>,
) -> Result<PreparedEconomyCommit, EconomyError> {
    let store = ctx.w.module_state::<EconomyStore>().expect("economy store");
    let txid = TransactionId(store.peek_next_transaction());
    let next_transaction = store
        .peek_next_transaction()
        .checked_add(1)
        .ok_or(EconomyError::Overflow)?;
    let journal_seq = store.journal.next_seq(JOURNAL_LOG);
    // W1-F1: what the post changes, not a clone of the whole snapshot; the live
    // snapshot takes it at install, with the companion docs in the same step,
    // so RAM and the batch carry one state (B2).
    let (delta, transaction) =
        crate::engine::apply_delta(store.snapshot(), prepared, txid, journal_seq, now);
    let journal = store
        .journal
        .prepare_append(
            JOURNAL_LOG,
            serde_json::to_value(&transaction).expect("transaction serializes"),
        )
        .map_err(|error| {
            tracing::error!(%error, "economy journal refused a validated transaction post-image");
            EconomyError::JournalUnavailable
        })?;
    // Every account whose `posted_balance`/`last_journal_seq` moved — AND (E4b1)
    // every account whose `held_amount`/`last_hold_seq` moved, which an effect-only
    // placement does without touching a single money line (D11) — and every
    // touched title and `hold:{id}` projection (§4.2): exactly the delta's records.
    // The post-state of a hold is already in the journal entry; the doc is the
    // read side, healed from the journal at boot.
    let account_docs = delta.accounts.clone();
    let asset_docs = delta.assets.clone();
    let hold_docs = delta.holds.clone();
    Ok(PreparedEconomyCommit {
        txid,
        next_transaction,
        journal_seq,
        journal,
        delta,
        transaction,
        account_docs,
        asset_docs,
        hold_docs,
        contract_docs: companions,
    })
}

/// Install a prepared commit. **Infallible** (08c §12, E4b1).
///
/// K's two-phase split left `install_commit` returning `Err` *after*
/// `run_custody_effects` had already moved an object in the world — which
/// contradicts this file's own rule that `post` is a handler's last fallible call,
/// and would leave the world ahead of the journal with nothing to roll it back.
/// E4b1 turns the two post-move checks into **asserted invariants**, keeping the
/// custody move as the last fallible act (`mush-org`'s split is the shape).
///
/// The reachability argument for each, in full, because that is what makes an
/// assertion legitimate rather than optimistic:
///
/// 1. **The allocator cannot move between prepare and install.** `next_transaction`
///    advances in exactly one place — this function — and the world task is
///    single-threaded, so the only way to interleave a second post is for something
///    *between* `prepare_commit` and here to re-enter the economy. The one call in
///    that window is `run_custody_effects`, which drives [`crate::CustodyProvider`]s
///    with a `&mut Ctx`. No shipped provider re-enters: `ContainerProvider` and
///    `mush_sim::InteriorCustodyProvider` move an object and consult the
///    `CarryAttempt` hook chain, whose signature is
///    `carry_attempt(&self, w: &mut World, mover, obj, dest) -> Result<(), RichText>`
///    (`mush_core::module`). That `&mut World` reaches the economy store, but posting
///    needs a `Ctx` — the `Outbox` that carries the journal append, every projection
///    write, and the durable gate — and a hook has none. So a hook can read the
///    economy, and can even mutate the store's own fields, but it **cannot post**:
///    the allocator and the ledger tail have no path to move under it.
/// 2. **The journal tail cannot move either**, for the same reason: `apply_prepared`
///    is the only appender and only this function calls it. E4b1's verify fold (B7)
///    narrowed `EconomyStore::journal` and `::frozen` to `pub(crate)` so that "one
///    mutator" is a property of the type and not a convention — no crate outside this
///    one ever used either field, and both now have read accessors.
///
/// So a fired assertion means a provider (or a future hook) re-entered the posting
/// path — a **programming** error that must be found in test, not a desync silently
/// converted into `JournalUnavailable` after the world had already moved. The
/// regression test in `tests/e4b1.rs` drives exactly such a provider and proves it
/// is the assertion, not a mismatch, that fires.
fn install_commit(ctx: &mut Ctx<'_>, commit: PreparedEconomyCommit) -> TransactionId {
    let PreparedEconomyCommit {
        txid,
        next_transaction,
        journal_seq,
        journal,
        delta,
        transaction,
        account_docs,
        asset_docs,
        hold_docs,
        contract_docs,
    } = commit;
    let moved_things = transaction.custody_effects.iter();
    let vaults: Vec<VaultId> = moved_things.map(|effect| effect.vault).collect();
    let (journal_op, meta, key_doc, approval_doc, contract_creators) =
        {
            let store = ctx
                .w
                .module_state_mut::<EconomyStore>()
                .expect("economy store");
            assert_eq!(
                store.peek_next_transaction(),
                txid.0,
                "economy: the transaction allocator moved between prepare and install — \
             something re-entered post() after the custody move (see install_commit)"
            );
            // J2: the entry goes into the chunk that is open now (a seal, if this
            // append causes one, happens after the entry is in).
            let chunk_now = store.journal.open_chunk(JOURNAL_LOG);
            let (applied_seq, journal_op) = store.journal.apply_prepared(journal).unwrap_or_else(
                |error| {
                    panic!(
                        "economy: the journal tail moved between prepare and install ({error}) — \
                 something re-entered post() after the custody move (see install_commit)"
                    )
                },
            );
            assert_eq!(
                journal_seq, applied_seq,
                "economy: prepared journal seq is exact"
            );
            store.next_transaction = next_transaction;
            // The end of this function tells of it.
            if store.next_untold == txid.0 {
                store.next_untold = next_transaction;
            }
            // W1-F1: the delta lands on the live snapshot, the companion docs
            // with it (B2), and the consumed approval's post-image is read back
            // for its own doc.
            let consumed = delta.consumed_approval;
            delta.apply_to(&mut store.snapshot);
            let mut contract_meta = Vec::with_capacity(contract_docs.len());
            for c in &contract_docs {
                let before = store.snapshot.contract(c.id);
                let before = before.map(|old| old.consent.parties.clone());
                if before.is_none() {
                    store.snapshot.set_contract_creator(c.id, ctx.actor);
                }
                store.snapshot.put_contract(c.clone());
                contract_meta.push((
                    before.unwrap_or_default(),
                    store.snapshot.contract_creator(c.id),
                    store.snapshot.is_filed_salvage_claim(c.id),
                ));
            }
            let approval_doc = consumed.and_then(|(id, _)| store.snapshot.approval(id).cloned());
            store.note_chunk(chunk_now, applied_seq, txid);
            // Doc 13 (W-D4): the key document rides in the same batch as the entry.
            let key_doc = crate::keys::IdemDoc::of(&transaction);
            store.index_transaction(transaction);
            (
                journal_op,
                store.meta_doc(),
                key_doc,
                approval_doc,
                contract_meta,
            )
        };
    persist_journal(ctx.out, journal_op);
    crate::keys::persist_idem(ctx.out, &key_doc);
    for a in &account_docs {
        persist_account(ctx.out, a);
    }
    for a in &asset_docs {
        persist_asset(ctx.out, a);
    }
    for h in &hold_docs {
        persist_hold(ctx.out, h);
    }
    if let Some(r) = &approval_doc {
        persist_approval(ctx.out, r);
    }
    for (c, (_, created_by, filed_salvage_claim)) in contract_docs.iter().zip(&contract_creators) {
        persist_contract(ctx.out, c, *created_by, *filed_salvage_claim);
    }
    persist_meta(ctx.out, meta);
    // E6a step 1 verify fold (R1): **a landed post is a terminal commit.**
    //
    // Dispatch does not roll RAM back when a handler returns `Err` — only the
    // deferred queue — so a ruleset handler that calls one of the economy's seams and
    // then fails for a reason of its own used to discard this batch while RAM kept
    // every effect of it: the journal chunk, the account and hold projections and the
    // contract doc all gone, with the escrow released in memory and back again after
    // the next reboot. The individual seams now do their fallible work before they
    // post (that is the real fix), but the guarantee should not depend on every future
    // caller getting the order right. Pinning is the same move `mush_canon::commit`
    // makes for exactly the same reason: past this line, "posted" means the same thing
    // in RAM and on disk whatever the caller does next.
    ctx.out.pin_deferred();
    let accounts = account_docs.iter().map(Written::Account);
    let holds = hold_docs.iter().map(Written::Hold);
    let approval = approval_doc.iter().map(Written::Approval);
    let contracts = contract_docs.iter().zip(&contract_creators);
    let contracts =
        contracts.map(|(contract, (before, ..))| Written::Contract { contract, before });
    for record in accounts.chain(holds).chain(approval).chain(contracts) {
        written(ctx.w, record);
    }
    crate::observer::tell_assets(ctx.w);
    for id in vaults {
        let store = ctx.w.module_state::<EconomyStore>();
        let vault = store.and_then(|store| store.snapshot().vault(id).cloned());
        if let Some(vault) = &vault {
            let before = None;
            written(ctx.w, Written::Vault { vault, before });
        }
    }
    txid
}

#[cfg(test)]
mod engine_reservation_tests {
    use super::*;

    /// **E7 cut 9 fold, C2 / decision E2(a).** The engine-owned namespace table is
    /// exact, and every other purpose is untouched by it. The behavioural half — the
    /// placer's `@hold/release` and the beneficiary's `@hold/capture` both refused on
    /// a live campaign bond, with the money still reserved after a reboot and a full
    /// drain — is `mush-campaign`'s `vf_c2a`, which drives the real commands.
    #[test]
    fn vf_c2_the_engine_owned_reservation_table_is_exact_on_every_purpose_arm() {
        // E7 residue pass 1, R1: `"industry.workorder"` joined the table in the same
        // commit that first places a work-order budget hold. The table is a money
        // table (10b §15.5, G2) — a lot reservation never enters it.
        // Doc 20 cut SM.3a: `"tacsim.tv.deposit"`, the terrain vehicle's deposit,
        // joined it in the commit that first places one; it is a money hold too.
        assert_eq!(
            ENGINE_OWNED_RESERVATIONS,
            [
                "campaign.operation",
                "industry.workorder",
                "tacsim.tv.deposit",
                "relay.message",
                "industry.booking"
            ]
        );
        for kind in ENGINE_OWNED_RESERVATIONS {
            assert!(is_engine_owned_reservation(
                &crate::record::HoldPurpose::Reservation {
                    kind: SmolStr::new(*kind),
                    id: 3,
                }
            ));
            // A refusal names it to a player, so each has its words.
            assert!(!reservation_words(kind, Some(3)).contains('.'), "{kind}");
        }
        // These stand on a player's own account, so a list of its holds names them.
        for kind in [
            crate::core_integration::HOLD_PURPOSE,
            crate::core_refit::HOLD_PURPOSE,
            crate::bay_refit::HOLD_PURPOSE,
        ] {
            assert!(!reservation_words(kind, Some(3)).contains('.'), "{kind}");
        }
        assert_eq!(
            reservation_words("industry.booking", Some(3)),
            "booking fee of works order 3"
        );
        let owned = crate::record::HoldPurpose::Reservation {
            kind: SmolStr::new_static("campaign.operation"),
            id: 7,
        };
        assert!(is_engine_owned_reservation(&owned));
        // A reservation in any other namespace is an ordinary one: `@hold/release`
        // and `@hold/capture` keep working exactly as E4a wrote them.
        for kind in ["housing.deposit", "campaign", "campaign.operations", ""] {
            assert!(
                !is_engine_owned_reservation(&crate::record::HoldPurpose::Reservation {
                    kind: SmolStr::new(kind),
                    id: 7,
                }),
                "{kind} was locked out"
            );
        }
        // …and the other two purpose arms are not reservations at all.
        assert!(!is_engine_owned_reservation(
            &crate::record::HoldPurpose::Escrow {
                contract: crate::ids::ContractId(1)
            }
        ));
        assert!(!is_engine_owned_reservation(
            &crate::record::HoldPurpose::Manual {
                reason: SmolStr::new_static("campaign.operation")
            }
        ));
    }
}
