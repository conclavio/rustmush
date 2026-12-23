//! **The figures the help pages quote from this crate** (doc 53 unit CL.5, Q-53-3): each row is a
//! page and a phrase of it built from the constants, so a constant that moves makes a phrase the
//! page does not carry.

#![cfg(test)]

/// `text` with every run of white space as one space.
fn flat(text: &str) -> String {
    text.split_whitespace().collect::<Vec<_>>().join(" ")
}

use crate::trace::{TRACE_LINES, TRACE_WIDTH};

#[test]
fn the_help_quotes_these_constants() {
    let mindcraft_reference = include_str!("../../../docs/help/mindcraft-reference.md");
    let rows: Vec<(&str, String)> = vec![(
        mindcraft_reference,
        format!("keeps {TRACE_LINES} trace lines of {TRACE_WIDTH} characters"),
    )];
    for (page, phrase) in rows {
        assert!(
            flat(page).contains(&flat(&phrase)),
            "a constant and the help disagree; correct the page: {phrase}"
        );
    }
}
