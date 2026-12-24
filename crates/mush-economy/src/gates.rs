//! **What a player may do with their money, asked before they try** (doc 53c §3.11). Each answer is
//! that of the check which the command itself makes, in the command's own words.

use mush_core::{CmdError, Ctx, HookReadContext, ObjId, World};
use mush_org::PrincipalId;
use smol_str::SmolStr;

use crate::amount::Amount;
use crate::api::{self, WorldAuth};
use crate::commands::{self, note_refusal};
use crate::contract::{EconomicContract, TypedCondition};
use crate::contract_live;
use crate::custody::WorldCustody;
use crate::engine::{AuthEval, CustodyEval, counting_approvals, required_approvals};
use crate::ids::{AccountId, ApprovalRequestId, ContractId, HoldId, ObligationId, VaultId};
use crate::module::EconomyStore;
use crate::plan::{AssetOp, CustodyOp, EconomyError, HoldOp, NamedResource};
use crate::record::{AccountStatus, ApprovalRequest, Hold, HoldPurpose, Vault, Verdict};

/// **Who asks, in the world as it is**: all that a check or a line reads. A command's [`Ctx`] is
/// one. A feed has no `Ctx`, and asks through the functions here.
pub trait Asks {
    /// The world.
    fn world(&self) -> &World;
    /// The one who asks.
    fn asker(&self) -> ObjId;
}

impl Asks for Ctx<'_> {
    fn world(&self) -> &World {
        self.w
    }
    fn asker(&self) -> ObjId {
        self.actor
    }
}

/// **Why a command does not do what it is asked**: the line that it says, and whether
/// [`note_refusal`] counts it, as hidden or not.
#[derive(Clone, Debug)]
pub(crate) struct Refusal {
    pub(crate) line: String,
    pub(crate) counted: Option<bool>,
}

impl Refusal {
    /// The command's answer, counted against its actor.
    pub(crate) fn told(self, ctx: &mut Ctx<'_>) -> CmdError {
        if let Some(hidden) = self.counted {
            note_refusal(ctx, hidden);
        }
        CmdError::msg(self.line)
    }
}

impl<S: Into<String>> From<S> for Refusal {
    fn from(line: S) -> Self {
        Self {
            line: line.into(),
            counted: None,
        }
    }
}

/// Somebody who only asks.
struct Asker<'w> {
    w: &'w World,
    who: ObjId,
}

impl Asks for Asker<'_> {
    fn world(&self) -> &World {
        self.w
    }
    fn asker(&self) -> ObjId {
        self.who
    }
}

/// The line of a refusal that every command which changes something gives while the economy is frozen.
fn check_thawed(ctx: &impl Asks) -> Result<(), String> {
    commands::refuse_if_frozen(ctx).map_err(|e| e.to_string())
}

/// What the parties to a contract, and those who attest it, can do with it.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ContractAct {
    /// `@contract/accept` for the party of [`contract_party_of`], with the money that it escrows. An
    /// account that needs an approval first does not stand in the way: the command then asks for one.
    Accept,
    /// `@contract/dispute`.
    Dispute,
    /// `@contract/agree`, to either end of a dispute.
    Agree,
    /// `@contract/cancel`.
    Cancel,
    /// `@contract/attest` of the condition with this number, from 0.
    Attest(usize),
}

/// **Whether the command would do `act` for `who`**, and what it would say if not.
///
/// # Errors
///
/// The command's own line.
pub fn may_act_on_contract(
    w: &World,
    who: ObjId,
    id: ContractId,
    act: ContractAct,
) -> Result<(), String> {
    let ctx = &Asker { w, who };
    check_thawed(ctx)?;
    contract_live::check_open_to_edits(ctx, id)?;
    let c = contract_live::contract_of(ctx, &id.0.to_string()).map_err(|e| e.to_string())?;
    match act {
        ContractAct::Accept => contract_live::would_accept(ctx, &c).map_err(|why| why.line),
        ContractAct::Dispute => contract_live::check_dispute(ctx, &c),
        ContractAct::Agree => contract_live::check_agree(ctx, &c),
        ContractAct::Cancel => contract_live::check_cancel(ctx, &c),
        ContractAct::Attest(n) => contract_live::would_attest(ctx, &c, n),
    }
}

/// **The party of `c` for whom `who` would accept next**, for a list that says whose money that takes.
/// It is the one for whom `@contract/accept` acts when they name none, or once that one has accepted
/// another that they speak for: the command then asks for [`contract_party_word`].
#[must_use]
pub fn contract_party_of(w: &World, who: ObjId, c: &EconomicContract) -> Option<PrincipalId> {
    contract_live::next_to_accept(&Asker { w, who }, c)
}

/// What `as=` of `@contract/accept` and `@contract/agree` takes for `party`.
#[must_use]
pub fn contract_party_word(party: &PrincipalId) -> String {
    contract_live::party_word(party)
}

/// **Condition `n` of `c` as `@contract/show` words it** for `who`. A fact that only some may read is
/// said to be one, and no more, to all: whether `who` is one of them takes a command to find out.
#[must_use]
pub fn condition_text(w: &World, who: ObjId, c: &EconomicContract, n: usize) -> Option<String> {
    let condition = c.consent.conditions.get(n)?;
    if let TypedCondition::Fact { fact } = condition {
        let facts = w.module_state::<EconomyStore>()?.facts();
        let provider = facts
            .iter()
            .find(|p| p.provider() == fact.provider.as_str());
        if provider.is_some_and(|provider| provider.requires_scope(fact)) {
            return Some(contract_live::RESTRICTED_FACT.to_owned());
        }
    }
    let ctx = &Asker { w, who };
    Some(contract_live::render_condition_for_contract(
        ctx, c, condition,
    ))
}

/// What the one who is owed can do with a debt.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ObligationAct {
    /// `@obligation/advance`.
    Advance,
    /// `@obligation/reinstate`.
    Reinstate,
    /// `@obligation/cancel`.
    Cancel,
}

/// **Whether the command would do `act` for `who`**, and what it would say if not. A clock that has
/// reached a period which is not settled yet does not move, so that counts as a no.
///
/// # Errors
///
/// The command's own line.
pub fn may_act_on_obligation(
    w: &World,
    who: ObjId,
    id: ObligationId,
    act: ObligationAct,
) -> Result<(), String> {
    let ctx = &Asker { w, who };
    let o = commands::obligation_of(ctx, &id.0.to_string()).map_err(|e| e.to_string())?;
    match act {
        ObligationAct::Advance => {
            commands::check_advance(ctx, &o)?;
            commands::still_due(&o).map_or(Ok(()), Err)
        }
        ObligationAct::Reinstate => commands::check_reinstate(ctx, &o),
        ObligationAct::Cancel => commands::check_cancel(ctx, &o),
    }
}

/// What can be done with a hold by hand.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum HoldAct {
    /// `@hold/release`.
    Release,
    /// `@hold/capture`, into an account of the one who asks.
    Capture,
}

/// **Whether the command would do `act` for `who`**, and what it would say if not.
///
/// # Errors
///
/// The command's own line.
pub fn may_act_on_hold(w: &World, who: ObjId, id: HoldId, act: HoldAct) -> Result<(), String> {
    let ctx = &Asker { w, who };
    check_thawed(ctx)?;
    let verb = match act {
        HoldAct::Release => "released",
        HoldAct::Capture => "captured",
    };
    commands::check_by_hand(ctx, id, verb).map_err(|why| why.line)?;
    let snapshot = w.module_state::<EconomyStore>().map(EconomyStore::snapshot);
    let hold = snapshot.and_then(|snapshot| snapshot.hold(id));
    let (from, amount) = hold.map_or((AccountId(0), Amount::ZERO), |h| (h.account, h.amount));
    let op = match act {
        HoldAct::Release => HoldOp::Release { hold: id },
        HoldAct::Capture => HoldOp::Capture { hold: id, amount },
    };
    let from_account = [NamedResource::Account(from)];
    let (also, answer) = match (act, api::would_post(ctx, &commands::hold_plan(ctx, 0, op))) {
        (HoldAct::Release, answer) => (&[][..], answer),
        // The money lines are for the one who captures to name, and all but them is in order.
        (HoldAct::Capture, Err(EconomyError::CaptureUnbacked(_))) => {
            let pays = snapshot.and_then(|snapshot| snapshot.account(from));
            let pays = pays.is_some_and(|account| account.status == AccountStatus::Active);
            let answer = pays.then_some(());
            (
                &from_account[..],
                answer.ok_or(EconomyError::InactiveAccount(from)),
            )
        }
        (HoldAct::Capture, answer) => (&from_account[..], answer),
    };
    let refusal = |e| commands::refusal(ctx, NamedResource::Hold(id), also, &e).line;
    answer.map_err(refusal)
}

/// **Whether `@vault/close` would close `id` for `who`**, and what it would say if not.
///
/// # Errors
///
/// The command's own line.
pub fn may_close_vault(read: &HookReadContext<'_>, who: ObjId, id: VaultId) -> Result<(), String> {
    commands::check_close(read, who, id)
}

/// **Whether `@vault/withdraw` would hand `object` out of vault `id` to `who`**, and what it would say
/// if not.
///
/// # Errors
///
/// The command's own line.
pub fn may_withdraw(
    read: &HookReadContext<'_>,
    who: ObjId,
    object: ObjId,
    id: VaultId,
) -> Result<(), String> {
    let (vault, to) = (id, who);
    may_move(read, who, CustodyOp::Withdraw { object, vault, to })
}

/// **Whether `who` could put `object` into some vault**, as `@vault/deposit` has it: they carry it, or it
/// lies beside them and is theirs. Which vault takes it is [`may_deposit`].
#[must_use]
pub fn may_put_in(w: &World, who: ObjId, object: ObjId) -> bool {
    let Some(store) = w.module_state::<EconomyStore>() else {
        return false;
    };
    let providers = store.providers();
    WorldCustody { w, providers }.may_deposit(object, &PrincipalId::Object(who))
}

/// **Whether `@vault/deposit` would put `object` into vault `id` for `who`**, and what it would say if
/// not.
///
/// # Errors
///
/// The command's own line.
pub fn may_deposit(
    read: &HookReadContext<'_>,
    who: ObjId,
    object: ObjId,
    id: VaultId,
) -> Result<(), String> {
    may_move(read, who, CustodyOp::Deposit { object, vault: id })
}

fn may_move(read: &HookReadContext<'_>, who: ObjId, op: CustodyOp) -> Result<(), String> {
    let ctx = &Asker {
        w: read.world(),
        who,
    };
    let vault = NamedResource::Vault(op.vault());
    let answer = api::would_post(ctx, &commands::custody_plan(ctx, 0, op));
    let answer = answer.and_then(|()| api::would_move(read, who, &op));
    answer.map_err(|e| commands::refusal(ctx, vault, &[], &e).line)
}

/// What can be done with an asset for another to use it.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum AssetAct {
    /// `@asset/assign`, to anybody but its owner.
    Assign,
    /// `@asset/unassign`.
    Unassign,
}

/// **Whether the command would do `act` for `who`**, and what it would say if not.
///
/// # Errors
///
/// The command's own line.
pub fn may_act_on_asset(w: &World, who: ObjId, object: ObjId, act: AssetAct) -> Result<(), String> {
    let ctx = &Asker { w, who };
    let op = match act {
        AssetAct::Assign => AssetOp::Assign {
            object,
            // Limbo owns nothing, so it is somebody other than the owner.
            to: PrincipalId::Object(mush_core::LIMBO),
            purpose: SmolStr::default(),
            valid_until: None,
        },
        AssetAct::Unassign => AssetOp::Unassign { object },
    };
    let answer = api::would_post(ctx, &commands::asset_plan(ctx, 0, vec![op]));
    answer.map_err(|e| commands::refusal(ctx, NamedResource::Asset(object), &[], &e).line)
}

/// **What lies in `vault`, as `@vault/show` lists it**: the things in it, and not the goods. `None` when
/// nobody can say.
#[must_use]
pub fn vault_contents(w: &World, vault: &Vault) -> Option<Vec<ObjId>> {
    let store = w.module_state::<EconomyStore>()?;
    let provider = crate::custody::resolve(&store.providers, w, &vault.backing, None).ok()?;
    provider.contents(w, &vault.backing)
}

/// [`crate::may_view_hold`] without what staff may read for being staff: whether the hold is on an
/// account of `who`'s to follow, by them, or for them.
#[must_use]
pub fn may_view_hold_by_right(w: &World, who: ObjId, hold: &Hold) -> bool {
    let auth = WorldAuth { w };
    let is_for = |to: &PrincipalId| auth.acts_for_by_right(who, to);
    hold.placed_by == PrincipalId::Object(who)
        || hold.beneficiary.as_ref().is_some_and(is_for)
        || crate::may_view_account_by_right(w, who, hold.account)
}

/// **Whether `@hold/show` keeps from `who` what `hold` is for and for whom**: it is the escrow of a
/// contract that is not theirs to read.
#[must_use]
pub fn hides_why_it_is_held(w: &World, who: ObjId, hold: &Hold) -> bool {
    matches!(hold.purpose, HoldPurpose::Escrow { .. })
        && commands::escrow_contract_hidden(&Asker { w, who }, hold)
}

/// **Whether `@econ/approve` or `@econ/deny` would record this from `who`**, and what it would say if
/// not. One who has approved already has nothing more to approve.
///
/// # Errors
///
/// The command's own line.
pub fn may_decide(
    w: &World,
    who: ObjId,
    id: ApprovalRequestId,
    verdict: Verdict,
) -> Result<(), String> {
    match commands::check_decide(&Asker { w, who }, id, verdict) {
        Ok(_) => Ok(()),
        Err(commands::Undecided::Refused(line) | commands::Undecided::Stands(line)) => Err(line),
    }
}

/// **Whether `request` waits for `who`**: the question of `@econ/approvals`, without what staff may
/// decide for being staff.
#[must_use]
pub fn may_decide_by_right(w: &World, who: ObjId, request: &ApprovalRequest) -> bool {
    let Some(store) = w.module_state::<EconomyStore>() else {
        return false;
    };
    let auth = WorldAuth { w };
    let mut accounts = request.accounts.iter();
    accounts.any(|id| {
        store.snapshot().account(*id).is_some_and(|account| {
            let rule = account.approval.as_ref();
            rule.is_some_and(|rule| auth.approver_by_right(who, account, &rule.policy))
        })
    })
}

/// **How many approvals count for each account of `request`, and how many its rule asks for**, as the
/// post itself would count them now.
#[must_use]
pub fn approval_counts(w: &World, request: &ApprovalRequest) -> Vec<(AccountId, usize, usize)> {
    let store = w.module_state::<EconomyStore>();
    let auth = WorldAuth { w };
    let count = |id: &AccountId| {
        let account = store.and_then(|store| store.snapshot().account(*id));
        let policy = account.and_then(|a| Some((a, &a.approval.as_ref()?.policy)));
        policy.map_or((*id, 0, 0), |(account, policy)| {
            let have = counting_approvals(&auth, request, account, policy);
            (*id, have, required_approvals(policy).unwrap_or_default())
        })
    };
    request.accounts.iter().map(count).collect()
}

/// **Whether `who` may pay from account `id`** as things stand: the question that `@econ/pay` asks,
/// of the smallest sum. What the account has, what its rule needs an approval for and what a grant
/// allows at once are for the payment itself.
#[must_use]
pub fn may_spend_from(w: &World, who: ObjId, id: AccountId) -> bool {
    let store = w
        .module_state::<EconomyStore>()
        .filter(|store| !store.is_frozen());
    let account = store.and_then(|store| store.snapshot().account(id));
    account.is_some_and(|account| {
        account.status == AccountStatus::Active
            && WorldAuth { w }.authorize(&PrincipalId::Object(who), account, Amount::from_minor(-1))
    })
}

/// **Whether `who` may be told that a hidden organization is there**, as every line of the economy asks
/// before it names one: staff, a member, or somebody with a grant of it.
#[must_use]
pub fn may_know_org(w: &World, who: ObjId, org: mush_org::OrgId) -> bool {
    commands::may_see_org(w, who, org)
}
