//! **The figures the help pages quote from this crate** (doc 53 unit CL.5, Q-53-3): each row is a
//! page and a phrase of it built from a constant, so a constant that moves makes a phrase the
//! page does not carry.

#![cfg(test)]

/// `text` with every run of white space as one space.
fn flat(text: &str) -> String {
    text.split_whitespace().collect::<Vec<_>>().join(" ")
}

use crate::physics::LocomotionTable;

#[test]
fn the_help_quotes_these_constants() {
    let cockpit = include_str!("../../../docs/help/cockpit.md");
    let mining = include_str!("../../../docs/help/mining.md");
    let travel = include_str!("../../../docs/help/travel.md");
    let intercept = include_str!("travel_cmd.rs");
    let hold_minutes = crate::travel::MAX_INTERCEPT_HOLD_REAL_S / 60;
    let table = LocomotionTable::shipped();
    let slope = |locomotion: &str| table.max_slope_pct(locomotion, &[]).unwrap_or(0);
    let cost = |class: &str| table.cost(class, "tracked", &[]).unwrap_or(0);
    assert_eq!(cost("ice") * 3, cost("regolith") * 4, "ice a third longer");
    assert_eq!(cost("rock"), cost("regolith") * 2, "rock twice that");
    assert_eq!(
        cost("regolith") * 15,
        2_250,
        "a battery's 15 cu a cell, over 100 cells"
    );
    let rows: Vec<(&str, String)> = vec![
        (
            cockpit,
            format!(
                "wheels stop at {} per cent, tracks at {}, legs at {}",
                slope("wheeled"),
                slope("tracked"),
                slope("legged")
            ),
        ),
        (
            mining,
            format!("a slope steeper than {} per cent", slope("tracked")),
        ),
        (
            travel,
            format!("ends by itself after {hold_minutes} minutes"),
        ),
        (
            intercept,
            format!("ends by itself after {hold_minutes} minutes"),
        ),
    ];
    for (page, phrase) in rows {
        assert!(
            flat(page).contains(&flat(&phrase)),
            "a constant and the help disagree; correct the page: {phrase}"
        );
    }
}
