#![cfg(test)]
//! What the screens must say whole on the smallest terminal, and what no screen may say.

use super::captures::captures;
use super::stage::Stage;

/// The screen, its text, and what must not be there.
type Mend = (
    &'static str,
    &'static [&'static str],
    &'static [&'static str],
);

const AT_120: [Mend; 25] = [
    // Everybody who is here, and the next step of the quest under them.
    (
        "main-log",
        &[
            "• Bob ",
            "• Carol ",
            "  Dee ",
            "Co-op Chandlery ",
            " 8  Quests",
        ],
        &[],
    ),
    ("main-palette", &["and completed log (F11)│"], &[]),
    ("main-key-help", &["m: the market)", "Esc closes"], &[]),
    (
        "quests-log",
        &["t: track", "Tab: tab", "Esc: close"],
        &["…  Esc"],
    ),
    ("cargo-hold", &["Locker Closed (o: +locker/open)"], &[]),
    ("replay-picture", &["Esc:back"], &[]),
    ("space-bridge", &["v:view", "Esc:close"], &["drawing kitty"]),
    (
        "space-tactical",
        &["Esc:close", "in the drive ", "section."],
        &["drawing kitty"],
    ),
    (
        "main-3d-station",
        &["[QUEST -> Co-op Ch…", "Petrossian — …"],
        &["drawing kitty"],
    ),
    (
        "chart-sky",
        &["Ceres Freeport on ceres", "S saturn with titan"],
        &[],
    ),
    ("chart-orbits", &["(+under a mi…"], &[]),
    (
        "unit-sections",
        &["(not published by this server)"],
        &["projection", "plan §"],
    ),
    (
        "cockpit-picture",
        &["ready   14/20    62%", "(Free) +2"],
        &[],
    ),
    (
        "trade-other-ports",
        &["water ice ", "reaction mass "],
        &["volatiles"],
    ),
    ("trade-history", &["anti-armor missiles, canistered "], &[]),
    ("mind-workshop-draft", &["edit 3 / revision 1"], &["Some("]),
    (
        "mind-workshop-flight",
        &["│> Profile 1: Sniper (active)"],
        &["> >"],
    ),
    (
        "trade-exchange",
        &["anti-armor missiles, canistered ", "Buy(b)|Sell(l)"],
        &["Sell(s)"],
    ),
    (
        "trade-bids",
        &["counter-jamming pod, mark 1 ", "Buy(h)|Sell(s)"],
        &["Buy(b)"],
    ),
    (
        "trade-works-menu",
        &[
            "Port Works & Orders               (Works)",
            "Core Shop & End-User Register     (Cores)",
        ],
        &[],
    ),
    ("trade-works", &["30 mm AP rounds "], &["ap_30", "ball_762"]),
    ("trade-jobs", &["Posted by Shi…│"], &[]),
    (
        "sailing-plan-held",
        // A line that goes on keeps its place.
        &["at Stickn…│", "│  docked."],
        &[],
    ),
    (
        "mail-sent",
        &["  1  Re: Lunch to Bob, Carol [", "  2  Ore ["],
        &["Alice"],
    ),
    ("avatar-hair", &["x=33ddff "], &[]),
];

#[test]
fn what_a_screen_says_is_whole_or_has_a_mark() {
    let captures = captures();
    for (id, says, never) in AT_120 {
        let capture = captures.iter().find(|it| it.id == id).expect(id);
        let screen = Stage::open(capture, 120, 36).text();
        for text in says {
            assert!(screen.contains(text), "{id}: {text:?} is not on\n{screen}");
        }
        for text in never {
            assert!(!screen.contains(text), "{id}: {text:?} is on\n{screen}");
        }
    }
}

/// On a low terminal the way out of the help stays, and the lines that do not fit are counted.
#[test]
fn the_help_of_the_keys_keeps_its_way_out_on_a_low_terminal() {
    let captures = captures();
    let capture = captures.iter().find(|it| it.id == "main-key-help");
    let screen = Stage::open(capture.expect("a capture"), 120, 20).text();
    assert!(screen.contains("+4 more lines"), "{screen}");
    assert!(screen.contains("Esc closes"), "{screen}");
}

/// A desk leaves no strip of the screen behind it.
#[test]
fn a_desk_takes_the_whole_width_of_the_smallest_terminal() {
    let captures = captures();
    for id in ["trade-bay", "world-factions", "squad-party", "coop-charter"] {
        let capture = captures.iter().find(|it| it.id == id).expect(id);
        let screen = Stage::open(capture, 120, 36).text();
        let ends =
            |line: &str| line.starts_with(['┌', '│', '└']) && line.ends_with(['┐', '│', '┘']);
        assert!(screen.lines().all(ends), "{id}\n{screen}");
        assert!(!screen.contains("││"), "{id}\n{screen}");
    }
}
