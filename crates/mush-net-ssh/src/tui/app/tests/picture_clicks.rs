//! Clicks on the picture of a fight, as the terminal reports them.

#![cfg(test)]

use super::*;

/// B-357: with BA locked, a click on X4 locks X4, and a click on empty ground sends nothing and
/// leaves the lock alone. Before, both locked BA, the client's own first choice.
#[test]
fn b357_a_click_in_the_cockpit_locks_what_is_under_it() {
    let mut app = flying_app(|_| {});
    let _ = super::super::super::frame_text(&mut app, 120, 34);
    assert!(!app.pixel_paint().is_empty());
    let mut click = |col: u16, row: u16| {
        let r = app.feed_input(format!("\x1b[<0;{};{}M", col + 1, row + 1).as_bytes());
        (r.submit, r.queries.len())
    };
    // X4 is 15 degrees left of the middle, and both contacts stand on the horizon.
    let on_the_horizon = |col: u16, click: &mut dyn FnMut(u16, u16) -> (Vec<String>, usize)| {
        let mut sent: Vec<String> = (9..15).flat_map(|row| click(col, row).0).collect();
        sent.dedup();
        sent
    };
    assert_eq!(on_the_horizon(36, &mut click), ["LOCK X4"]);
    assert_eq!(on_the_horizon(60, &mut click), ["LOCK BA"]);
    assert_eq!(on_the_horizon(90, &mut click), [] as [&str; 0]);
    assert_eq!(click(90, 11), (Vec::new(), 0));
}
