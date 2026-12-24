//! The `approvals` section of `port.finance`: the payments that wait for the reader's signature.

use std::cmp::Reverse;

use mush_core::World;
use mush_economy::{ApprovalPayee, ApprovalRequest, EconomySnapshot, EconomyStore, Verdict};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::known_whose_json;
use crate::port_feed_wire::{Reader, Share, capped, gate_json, known_principal_json, merged};
use crate::port_trade_feed::format_price;

/// Maximum requests included in one frame.
const MAX_APPROVALS: usize = 32;

/// What `@econ/approvals` lists: those that the reader has not signed yet first, then the one that
/// lapses soonest.
pub(super) fn build_approvals_json(w: &World, reader: Reader) -> Value {
    let Some(economy) = w.module_state::<EconomyStore>() else {
        return capped(Vec::new(), MAX_APPROVALS, |(): ()| Value::Null);
    };
    let economy = economy.snapshot();
    let now = w.now();
    let mut seen: Vec<(bool, Share, &ApprovalRequest)> = economy
        .pending_approvals()
        .filter(|request| now < request.expires_at)
        .filter_map(|request| {
            let share = reader
                .of_organization(|| mush_economy::may_decide_by_right(w, reader.actor, request))?;
            Some((has_signed(reader, request), share, request))
        })
        .collect();
    seen.sort_by_key(|(signed, share, r)| (*signed, *share, r.expires_at, Reverse(r.id)));
    capped(seen, MAX_APPROVALS, |(_, _, request)| {
        request_json(w, economy, reader, request)
    })
}

fn has_signed(reader: Reader, request: &ApprovalRequest) -> bool {
    let mut signed = request.approvals.iter();
    signed.any(|approval| approval.approver == reader.actor)
}

fn request_json(
    w: &World,
    economy: &EconomySnapshot,
    reader: Reader,
    request: &ApprovalRequest,
) -> Value {
    let accounts: Vec<Value> = mush_economy::approval_counts(w, request)
        .into_iter()
        .map(|(id, approved, needed)| {
            let mut debits = request.debits.iter();
            let amount = debits.find(|debit| debit.account == id);
            let amount = amount.map(|debit| debit.amount);
            let instrument = economy.account(id).map(|account| &account.instrument);
            json!({
                "id": id.0,
                "amount_minor": amount.map(|amount| amount.minor()),
                "amount_text": amount.map(|amount| format_price(w, instrument, amount)),
                "approved_count": approved,
                "needed_count": needed,
            })
        })
        .collect();
    let payees = request.payees.iter();
    let payees: Vec<Value> = payees
        .map(|payee| payee_json(w, economy, reader, payee))
        .collect();
    let row = json!({
        "id": request.id.0,
        "requested_by": known_principal_json(w, reader.actor, &request.requested_by),
        "requested_by_you": request.requested_by == PrincipalId::Object(reader.actor),
        "requested_utc": request.created_at,
        "expires_utc": request.expires_at,
        "accounts": accounts,
        "payees": payees,
        "approved_by_you": has_signed(reader, request),
    });
    let may = |verdict| {
        Some(mush_economy::may_decide(
            w,
            reader.actor,
            request.id,
            verdict,
        ))
    };
    let first = request.accounts.first();
    let owner = first.and_then(|id| economy.account(*id)).map(|a| &a.owner);
    [
        gate_json("approve", may(Verdict::Approved)),
        gate_json("deny", may(Verdict::Denied)),
        owner.map_or(Value::Null, |owner| {
            known_whose_json(w, reader.actor, owner)
        }),
    ]
    .into_iter()
    .fold(row, merged)
}

/// **Who or what is paid.** Whose an account is, is said only to somebody who may look at it, and its
/// number also when the payer typed it. A debt has the number of its creditor's account, which
/// `@obligation/show` keeps from them.
fn payee_json(
    w: &World,
    economy: &EconomySnapshot,
    reader: Reader,
    payee: &ApprovalPayee,
) -> Value {
    let who = reader.actor;
    match payee {
        ApprovalPayee::Principal(to) => known_principal_json(w, who, to),
        ApprovalPayee::Account { id, is_typed } => {
            let account = economy.account(*id);
            let account = account.filter(|_| mush_economy::may_view_account(w, who, *id));
            let owner = account.map(|account| known_principal_json(w, who, &account.owner));
            json!({
                "kind": "account",
                "id": (*is_typed || account.is_some()).then_some(id.0),
                "name": owner.map(|owner| owner["name"].clone()),
            })
        }
        ApprovalPayee::Contract(id) => {
            let contract = economy.contract(*id);
            let contract = contract.filter(|_| mush_economy::may_view_contract(w, who, *id));
            json!({
                "kind": "contract",
                "id": contract.map(|c| c.id.0),
                "name": contract.map(|c| c.name.as_str()),
            })
        }
    }
}
