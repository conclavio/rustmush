//! **The figures the help pages quote from this crate** (doc 53 unit CL.5, Q-53-3): each row is a
//! page and a phrase of it built from the constants, so a constant that moves makes a phrase the
//! page does not carry.

#![cfg(test)]

/// `text` with every run of white space as one space.
fn flat(text: &str) -> String {
    text.split_whitespace().collect::<Vec<_>>().join(" ")
}

use crate::api::{DEFAULT_LISTING_TTL_SECS, MAX_LISTING_TTL_SECS};

#[test]
fn the_help_quotes_these_constants() {
    let exchange = include_str!("../../../docs/help/exchange.md");
    let days = DEFAULT_LISTING_TTL_SECS / 86_400;
    let most = MAX_LISTING_TTL_SECS / 86_400;
    // The live clock runs 24 IC seconds to a real one.
    let ic_days = days * 24;
    let rows: Vec<(&str, String)> = vec![
        (
            exchange,
            format!("stands for {days} days unless you name `days=`, and up to {most}"),
        ),
        (exchange, format!("{days} of them are {ic_days} IC days")),
    ];
    for (page, phrase) in rows {
        assert!(
            flat(page).contains(&flat(&phrase)),
            "a constant and the help disagree; correct the page: {phrase}"
        );
    }
}
