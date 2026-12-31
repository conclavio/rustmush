//! The `holds` section of `port.finance`: money that is set aside on an account of the reader's, by
//! them, or for them.

use std::cmp::Reverse;

use mush_core::World;
use mush_economy::{EconomySnapshot, EconomyStore, Hold, HoldAct, HoldPurpose};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::accounts::{accounts_that_wait, share_of_account};
use super::known_whose_json;
use crate::port_feed_wire::{
    Reader, Share, capped, deadline_json, gate_json, known_principal_json, merged,
};
use crate::port_trade_feed::format_price;

/// Maximum holds included in one frame.
const MAX_HOLDS: usize = 48;

/// One hold as its reader stands to it.
struct HoldInView<'a> {
    share: Share,
    /// `payer` when the money lies on an account of `party`'s, `payee` when it is for them, and
    /// `placer` when they only set it aside.
    role: &'static str,
    /// The reader, or the organization they act for.
    party: &'a PrincipalId,
    hold: &'a Hold,
}

/// The reader's side of a hold. Between the payer's and the payee's it is the nearer one, and only who
/// has neither is the placer. `None` when it is none of theirs.
fn hold_in_view<'a>(
    w: &World,
    economy: &'a EconomySnapshot,
    reader: Reader,
    hold: &'a Hold,
) -> Option<HoldInView<'a>> {
    let side = |share: Option<Share>, role, party| {
        share.map(|share| HoldInView {
            share,
            role,
            party,
            hold,
        })
    };
    let account = economy.account(hold.account);
    let pays = account.and_then(|a| side(share_of_account(w, reader, a), "payer", &a.owner));
    let gets = hold.beneficiary.as_ref();
    let gets = gets.and_then(|to| side(reader.share(w, to), "payee", to));
    let placed = side(reader.share(w, &hold.placed_by), "placer", &hold.placed_by);
    let money = pays.into_iter().chain(gets).min_by_key(|side| side.share);
    money.or(placed)
}

/// Every hold that may be the reader's and still stands.
fn standing_holds<'a>(w: &World, economy: &'a EconomySnapshot, reader: Reader) -> Vec<&'a Hold> {
    let Some(parties) = reader.parties(w) else {
        return economy.holds().filter(|h| h.status.is_held()).collect();
    };
    let of = |party: &PrincipalId| {
        let accounts = economy.accounts_of(party);
        let on_theirs = accounts.flat_map(|account| economy.standing_holds_on(account.id));
        let holds: Vec<&Hold> = on_theirs.chain(economy.standing_holds_for(party)).collect();
        holds
    };
    let to_sign = accounts_that_wait(economy);
    let to_sign = to_sign.flat_map(|account| economy.standing_holds_on(account.id));
    parties.iter().flat_map(of).chain(to_sign).collect()
}

/// What `@hold/list` lists of the reader's own that still stands, by [`Share`], the newest first.
pub(super) fn build_holds_json(w: &World, reader: Reader) -> Value {
    let Some(economy) = w.module_state::<EconomyStore>() else {
        return capped(Vec::new(), MAX_HOLDS, |(): ()| Value::Null);
    };
    let economy = economy.snapshot();
    let holds = standing_holds(w, economy, reader).into_iter();
    let mut seen: Vec<HoldInView<'_>> = holds
        .filter_map(|hold| hold_in_view(w, economy, reader, hold))
        .collect();
    seen.sort_by_key(|row| (row.share, Reverse(row.hold.id)));
    // One between two that are both the reader's came from both.
    seen.dedup_by_key(|row| row.hold.id);
    capped(seen, MAX_HOLDS, |row| hold_json(w, economy, reader, &row))
}

fn hold_json(w: &World, economy: &EconomySnapshot, reader: Reader, row: &HoldInView<'_>) -> Value {
    let (who, hold) = (reader.actor, row.hold);
    let account = economy.account(hold.account);
    let account = account.filter(|_| mush_economy::may_view_account(w, who, hold.account));
    let instrument = account.map(|account| &account.instrument);
    let json = json!({
        "id": hold.id.0,
        "role": row.role,
        "account_id": account.map(|account| account.id.0),
        "amount_minor": hold.amount.minor(),
        "amount_text": format_price(w, instrument, hold.amount),
        "expires": hold.expires.map(deadline_json),
    });
    let may = |act| Some(mush_economy::may_act_on_hold(w, who, hold.id, act));
    [
        purpose_json(w, reader, hold),
        gate_json("release", may(HoldAct::Release)),
        gate_json("capture", may(HoldAct::Capture)),
        known_whose_json(w, who, row.party),
    ]
    .into_iter()
    .fold(json, merged)
}

/// **What the money is set aside for, and for whom**, as `@hold/show` tells it. All of it is null when
/// it is the escrow of a contract that is not the reader's to read.
fn purpose_json(w: &World, reader: Reader, hold: &Hold) -> Value {
    let who = reader.actor;
    let to = || {
        let to = hold.beneficiary.as_ref();
        to.map(|to| known_principal_json(w, who, to))
    };
    let (purpose, contract, reason, beneficiary) = match &hold.purpose {
        HoldPurpose::Escrow { .. } if mush_economy::hides_why_it_is_held(w, who, hold) => {
            (None, None, None, None)
        }
        // Its contract says whom it is for.
        HoldPurpose::Escrow { contract } => (Some("contract"), Some(contract.0), None, None),
        HoldPurpose::Reservation { kind, id } => (
            Some("reservation"),
            None,
            Some(mush_economy::reservation_words(kind, Some(*id))),
            to(),
        ),
        HoldPurpose::Manual { reason } => (Some("manual"), None, Some(reason.to_string()), to()),
    };
    json!({
        "purpose": purpose,
        "contract_id": contract,
        "reason": reason,
        "beneficiary": beneficiary,
    })
}
