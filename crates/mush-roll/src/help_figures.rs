//! **The figures the help pages quote from this crate** (doc 53 unit CL.5, Q-53-3): each row is a
//! page and a phrase of it built from the constants, so a constant that moves makes a phrase the
//! page does not carry.

#![cfg(test)]

/// `text` with every run of white space as one space.
fn flat(text: &str) -> String {
    text.split_whitespace().collect::<Vec<_>>().join(" ")
}

use crate::commerce::authored_fork::MAX_DERIVATIVE_DRAFTS_PER_CHARACTER;
use crate::commerce::filed::MAX_PARENT_DEPTH;
use crate::commerce::proceeds::{MAX_PARENT_CUTS, MAX_PARENT_PERMILLE};
use crate::commerce::registry_inspection::seizure::{
    DEFAULT_INSPECTION_MAX_AGE_IC_DAYS, DEFAULT_SEIZURE_HOLD_IC_DAYS,
};

#[test]
fn the_help_quotes_these_constants() {
    let mind_licenses = include_str!("../../../docs/help/mind-licenses.md");
    let law = include_str!("../../../docs/help/law.md");
    assert_eq!(MAX_PARENT_CUTS, MAX_PARENT_DEPTH, "one cut a parent");
    let rows: Vec<(&str, String)> = vec![
        (
            mind_licenses,
            format!("can make {MAX_DERIVATIVE_DRAFTS_PER_CHARACTER} forks in all"),
        ),
        (
            mind_licenses,
            format!("A royalty is 0 to {MAX_PARENT_PERMILLE} per mille"),
        ),
        (
            mind_licenses,
            format!(
                "stand at most {MAX_PARENT_DEPTH} forks from the first mind, and those royalties \
                 together cannot pass {}% of the price",
                MAX_PARENT_PERMILLE / 10
            ),
        ),
        (
            law,
            format!("inspection and within {DEFAULT_INSPECTION_MAX_AGE_IC_DAYS} IC days of it"),
        ),
        (
            law,
            format!("After {DEFAULT_SEIZURE_HOLD_IC_DAYS} more IC days the Registry may take"),
        ),
    ];
    for (page, phrase) in rows {
        assert!(
            flat(page).contains(&flat(&phrase)),
            "a constant and the help disagree; correct the page: {phrase}"
        );
    }
}
