//! The `accounts` section of `port.finance`.

use mush_core::{ObjId, World};
use mush_economy::{Account, AccountStatus, Amount, EconomySnapshot, EconomyStore};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::known_whose_json;
use crate::port_feed_wire::{Reader, Share, capped, merged};
use crate::port_trade_feed::format_price;

/// Maximum visible accounts included in one frame.
pub(super) const MAX_ACCOUNTS: usize = 32;

fn account_status_label(status: AccountStatus) -> &'static str {
    match status {
        AccountStatus::Active => "active",
        AccountStatus::Frozen => "frozen",
        AccountStatus::Closing => "closing",
        AccountStatus::Closed => "closed",
    }
}

pub(super) fn build_account_json(w: &World, actor: ObjId, account: &Account) -> Value {
    let available = account.available().unwrap_or(Amount::ZERO);
    let inst = Some(&account.instrument);
    let account_json = json!({
        "id": account.id.0,
        "name": account.name.as_str(),
        "instrument": account.instrument.as_str(),
        "scope_id": account.scope.map(|s| s.0),
        "status": account_status_label(account.status),
        "posted_minor": account.posted_balance.minor(),
        "posted_text": format_price(w, inst, account.posted_balance),
        "held_minor": account.held_amount.minor(),
        "held_text": format_price(w, inst, account.held_amount),
        "available_minor": available.minor(),
        "available_text": format_price(w, inst, available),
        "may_spend": mush_economy::may_spend_from(w, actor, account.id),
    });
    merged(account_json, known_whose_json(w, actor, &account.owner))
}

/// The accounts of which a payment waits for signatures. Somebody whom an account's rule names may
/// look at it, and at what is held on it, until then, whoever owns it.
pub(super) fn accounts_that_wait(economy: &EconomySnapshot) -> impl Iterator<Item = &Account> {
    economy
        .pending_approvals()
        .flat_map(|request| &request.accounts)
        .filter_map(|id| economy.account(*id))
}

/// Every account that may be the reader's to follow.
fn accounts_to_ask_about<'a>(
    w: &World,
    economy: &'a EconomySnapshot,
    reader: Reader,
) -> Vec<&'a Account> {
    let Some(parties) = reader.parties(w) else {
        return economy.accounts().collect();
    };
    parties
        .iter()
        .flat_map(|party| economy.accounts_of(party))
        .chain(accounts_that_wait(economy))
        .collect()
}

/// Whose account it is to the reader, `None` when it is not theirs to follow.
pub(super) fn share_of_account(w: &World, reader: Reader, account: &Account) -> Option<Share> {
    let by_right = || mush_economy::may_view_account_by_right(w, reader.actor, account.id);
    match &account.owner {
        PrincipalId::Organization(_) => reader.of_organization(by_right),
        // It is another's to somebody who signs for it.
        owner => reader
            .share(w, owner)
            .or_else(|| by_right().then_some(Share::Organization)),
    }
}

/// The accounts that are the reader's to follow: open before closed, by [`Share`], then the lowest
/// number.
pub(super) fn build_accounts_json(w: &World, reader: Reader, include_closed: bool) -> Value {
    let share = |account: &Account| share_of_account(w, reader, account);
    let mut seen: Vec<(Share, &Account)> = w
        .module_state::<EconomyStore>()
        .map_or_else(Vec::new, |economy| {
            accounts_to_ask_about(w, economy.snapshot(), reader)
        })
        .into_iter()
        .filter(|account| include_closed || account.status != AccountStatus::Closed)
        .filter_map(|account| Some((share(account)?, account)))
        .collect();
    seen.sort_by_key(|(share, account)| {
        (account.status == AccountStatus::Closed, *share, account.id)
    });
    seen.dedup_by_key(|(_, account)| account.id);
    capped(seen, MAX_ACCOUNTS, |(_, account)| {
        build_account_json(w, reader.actor, account)
    })
}

#[cfg(test)]
pub(super) mod tests {
    use super::*;
    use mush_economy::{AccountId, InstrumentId};
    use smol_str::SmolStr;

    use crate::economy::CREDIT;
    use crate::port_feed_wire::test_rig::{pull, rows, wired_world};
    use crate::port_finance_feed::PORT_FINANCE_FEED;
    use crate::port_finance_feed::tests::{GUILD, TestResult};

    /// **B-553**: an account of the reader's own goes before an organization's, and a closed one last.
    #[test]
    fn the_readers_own_open_accounts_come_first() -> TestResult {
        let mut tw = wired_world();
        let staff = ObjId(1);
        let own = PrincipalId::Object(staff);
        let mut out = mush_core::Outbox::new();
        let engine = tw.engine_mut();
        let mut ctx = mush_core::Ctx {
            w: &mut engine.world,
            actor: staff,
            switches: Default::default(),
            args: Default::default(),
            out: &mut out,
            reg: &engine.registry,
            module: Some("tacsim".into()),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        for (id, owner, status) in [
            (901, own.clone(), AccountStatus::Closed),
            (902, GUILD, AccountStatus::Active),
            (903, own.clone(), AccountStatus::Active),
            (904, own.clone(), AccountStatus::Active),
        ] {
            let account = Account {
                status,
                ..account_of(id, owner)?
            };
            check!(mush_economy::open_account(&mut ctx, account));
        }
        let mut ids = |mut args: Value| -> Result<(Vec<u64>, Value), Box<dyn std::error::Error>> {
            args["sections"] = json!(["accounts"]);
            let frame = pull(&mut tw, staff, PORT_FINANCE_FEED, args).ok_or("answers")?;
            let list = frame["accounts"].clone();
            let ids = rows(&list)?
                .iter()
                .filter_map(|row| row["id"].as_u64())
                .filter(|id| *id > 900)
                .collect();
            Ok((ids, list["total"].clone()))
        };
        // A closed one is left out, and out of the total, unless asked for.
        let (open, open_total) = ids(json!({ "include_every_organization": true }))?;
        check_eq!(open, [903, 904, 902]);
        let (all, total) = ids(json!({
            "include_closed_accounts": true, "include_every_organization": true,
        }))?;
        check_eq!(all, [903, 904, 902, 901]);
        // Staff who do not ask read their own (B-501).
        check_eq!(ids(json!({}))?.0, [903, 904]);
        check_eq!(total.as_u64(), open_total.as_u64().map(|open| open + 1));
        Ok(())
    }

    pub(crate) fn account_of(id: u64, owner: PrincipalId) -> Result<Account, &'static str> {
        Ok(Account {
            id: AccountId(id),
            owner,
            instrument: InstrumentId::new(CREDIT).ok_or("the credit")?,
            scope: None,
            name: SmolStr::new("purse"),
            status: AccountStatus::Active,
            posted_balance: Amount::ZERO,
            held_amount: Amount::ZERO,
            last_hold_seq: 0,
            credit: mush_economy::CreditPolicy::forbid(),
            last_journal_seq: 0,
            revision: 1,
            approval: None,
        })
    }
}
