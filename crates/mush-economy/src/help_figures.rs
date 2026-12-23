//! **The figures the help pages quote from this crate** (doc 53 unit CL.5, Q-53-3): each row is a
//! page and a phrase of it built from the constants, so a constant that moves makes a phrase the
//! page does not carry.

#![cfg(test)]

/// `text` with every run of white space as one space.
fn flat(text: &str) -> String {
    text.split_whitespace().collect::<Vec<_>>().join(" ")
}

use crate::contract::{DRAFT_TTL_SECS, MAX_OPEN_CONTRACTS_PER_ISSUER};
use crate::{JOB_BOND_ABOVE_MINOR, JOB_BOND_PERMILLE, PLAYER_OWED_MIN_GRACE};

#[test]
fn the_help_quotes_these_constants() {
    let exchange = include_str!("../../../docs/help/exchange.md");
    let detachments = include_str!("../../../docs/help/detachments.md");
    assert_eq!(JOB_BOND_PERMILLE, 200, "a fifth of the pay");
    assert_eq!(JOB_BOND_ABOVE_MINOR, 10_000 * 100, "10,000 cr");
    let rows: Vec<(&str, String)> = vec![
        (
            exchange,
            format!("is deleted after {} real days", DRAFT_TTL_SECS / 86_400),
        ),
        (
            exchange,
            format!("have {MAX_OPEN_CONTRACTS_PER_ISSUER} contracts open at once"),
        ),
        (
            exchange,
            "paying more than 10,000 cr asks for a bond of a fifth".to_owned(),
        ),
        (
            detachments,
            format!("After {PLAYER_OWED_MIN_GRACE} unpaid IC days the wage is delinquent"),
        ),
    ];
    for (page, phrase) in rows {
        assert!(
            flat(page).contains(&flat(&phrase)),
            "a constant and the help disagree; correct the page: {phrase}"
        );
    }
}
