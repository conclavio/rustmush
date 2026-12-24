//! The `license` section of `port.operations`: the reader's prospecting license.

use mush_core::{ObjId, World};
use serde_json::{Value, json};

use super::{gate_json, money_json};
use crate::port::licence::{self, Licence, LicenceStanding};
use crate::port_feed_wire::merged;
use crate::store::TacsimStore;

/// Where a license stands. Of one whose record does not read nobody knows, so "not authorized" would
/// be a false answer.
fn license_standing_json(standing: LicenceStanding, now_ic: i64) -> Value {
    let (status, authorized, expires_ic, lapses_ic, remaining_ic_secs) = match standing {
        LicenceStanding::Unlicensed => (Some("unlicensed"), Some(false), None, None, None),
        LicenceStanding::InForce {
            expires_ic,
            lapses_ic,
        } => (
            Some("in_force"),
            Some(true),
            Some(expires_ic),
            Some(lapses_ic),
            Some(expires_ic.saturating_sub(now_ic).max(0)),
        ),
        LicenceStanding::Grace {
            expired_ic,
            lapses_ic,
        } => (
            Some("grace"),
            Some(true),
            Some(expired_ic),
            Some(lapses_ic),
            Some(lapses_ic.saturating_sub(now_ic).max(0)),
        ),
        LicenceStanding::Lapsed { at_ic } => {
            (Some("lapsed"), Some(false), None, Some(at_ic), Some(0))
        }
        LicenceStanding::Suspended => (Some("suspended"), Some(false), None, None, None),
        LicenceStanding::Other => (Some("other_character"), Some(false), None, None, None),
        LicenceStanding::Unreadable => (None, None, None, None, None),
    };
    json!({
        "record_unreadable": matches!(standing, LicenceStanding::Unreadable),
        "status": status,
        "authorized": authorized,
        "expires_ic": expires_ic,
        "lapses_ic": lapses_ic,
        "remaining_ic_secs": remaining_ic_secs,
    })
}

pub(super) fn build_license_json(
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    now_ic: i64,
) -> Value {
    let own_record: Option<&Licence> = match licence::gateway_account(w, actor) {
        Some(acct) => match store.licence_state(acct) {
            licence::LicenceState::Present(rec) if rec.holder == actor => Some(rec),
            _ => None,
        },
        None => store.licence_of_holder(actor),
    };

    let record = json!({
        "issuer": own_record.map(|r| r.issuer.as_str()),
        "entitlement_account_id": own_record.map(|r| r.entitlement),
        "terms_bought": own_record.map(|r| r.terms),
        "first_bought_ic": own_record.map(|r| r.first_bought_ic),
        "last_contract_id": own_record.map(|r| r.contract),
    });
    let standing = licence::licence_standing(w, actor, now_ic);
    let row = merged(record, license_standing_json(standing, now_ic));
    merged(row, build_offer_json(w, actor))
}

/// What a license costs, and whether the reader may buy one, or more of theirs.
fn build_offer_json(w: &World, actor: ObjId) -> Value {
    let terms = licence::licence_terms(w);
    let row = json!({
        "term_ic_days": terms.map(|(_, term, _)| term),
        "grace_ic_days": terms.map(|(_, _, grace)| grace),
    });
    let fee = money_json(w, "fee", terms.and_then(|(fee, _, _)| fee));
    merged(
        merged(row, fee),
        gate_json("buy", Some(licence::may_buy(w, actor))),
    )
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port_operations_feed::tests::TestResult;

    /// A license that does not read is not a missing one.
    #[test]
    fn a_license_that_does_not_read_says_so_and_no_more() -> TestResult {
        let shown = |standing| {
            let row = license_standing_json(standing, 100);
            json!([row["record_unreadable"], row["status"], row["authorized"]])
        };
        check_eq!(
            shown(LicenceStanding::Unreadable),
            json!([true, null, null])
        );
        check_eq!(
            shown(LicenceStanding::Unlicensed),
            json!([false, "unlicensed", false])
        );
        Ok(())
    }
}
