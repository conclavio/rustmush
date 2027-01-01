#![cfg(test)]
//! What the screens must say whole on the smallest terminal, and what no screen may say.

use serde_json::{Value, json};

use super::captures::captures;
use super::stage::{Stage, fixture};

/// The screen, its text, and what must not be there.
type Mend = (
    &'static str,
    &'static [&'static str],
    &'static [&'static str],
);

const AT_120: [Mend; 24] = [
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
    (
        "cargo-hold",
        &["gets its share. It cannot go into a locker."],
        &[],
    ),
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
    (
        "chart-orbits",
        &["the window, hold full (Ctrl+G", "(+under a m…"],
        &[],
    ),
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
        // The flights are those of the solar chart, which the list asks for.
        &["water ice ", "reaction mass ", "before fuel", "4h 36m"],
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

/// The quest stands on the top line beside the words of the picture, and its command is worth more than what draws
/// the picture.
#[test]
fn the_top_line_of_a_bridge_has_the_whole_command_of_the_quest() {
    let captures = captures();
    let done = crate::tui::quests::GUIDED_TOUR_KEYS[..7].iter();
    let done: Vec<Value> = done
        .map(|key| json!({ "key": key, "title": key }))
        .collect();
    let quests = json!({ "schema": 1, "active": [], "available": [], "completed": done });
    for id in ["space-bridge", "space-tactical"] {
        let capture = captures.iter().find(|it| it.id == id).expect(id);
        let mut stage = Stage::open(capture, 120, 36);
        // The ship is among rocks, and nobody fires at it.
        for name in ["cockpit", "holotank"] {
            let frame = fixture(&format!("space/space_cluster_{name}.json"));
            stage.push(&format!("space.{name}"), frame);
        }
        stage.push("tacsim.quests", quests.clone());
        let screen = stage.text();
        let top = screen.lines().next().expect("a top line");
        assert!(top.contains("(+ship/plan stickney)"), "{top}");
        assert!(!top.contains("drawing kitty"), "{top}");
    }
}

/// The numbers for the staff, and the size and the clock that their two keys change, stay on the top line.
#[test]
fn the_diagnostics_stay_on_the_top_line_of_a_cockpit() {
    let captures = captures();
    let capture = captures.iter().find(|it| it.id == "cockpit-picture");
    let mut stage = Stage::open(capture.expect("a capture"), 160, 50);
    stage.diagnostics();
    let screen = stage.text();
    let top = screen.lines().next().expect("a top line");
    assert!(top.contains(" Hz  render "), "{top}");
    assert!(top.ends_with('…') && !top.contains("drawing"), "{top}");
}

/// The window of a question hides the picture. Set aside, the question waits on the top line, and the picture is back.
#[test]
fn a_question_waits_on_the_top_line_of_a_picture() {
    let captures = captures();
    let capture = captures.iter().find(|it| it.id == "space-bridge");
    let mut stage = Stage::open(capture.expect("a capture"), 120, 36);
    stage.server.deliver(&mush_proto::OutputEvent::Request {
        epoch: "test".into(),
        id: 1,
        kind: mush_proto::RequestKind::Confirm,
        prompt: mush_proto::RichText::plain("End the scene?"),
        options: Vec::new(),
        deadline_ms: None,
    });
    let screen = stage.text();
    assert!(screen.contains("End the scene?"), "{screen}");
    assert!(!stage.server.app.pixel_active());
    stage.server.press(b"\x1b");
    assert!(stage.server.app.pixel_active());
    let screen = stage.text();
    let top = screen.lines().next().expect("a top line");
    assert!(top.contains("1 question waits (Ctrl-L)"), "{top}");
    stage.server.press(b"\x0c");
    let screen = stage.text();
    assert!(screen.contains("End the scene?"), "{screen}");
}

/// On a low terminal the way out of the help stays, and the lines that do not fit are counted.
#[test]
fn the_help_of_the_keys_keeps_its_way_out_on_a_low_terminal() {
    let captures = captures();
    let capture = captures.iter().find(|it| it.id == "main-key-help");
    let screen = Stage::open(capture.expect("a capture"), 120, 20).text();
    assert!(screen.contains("+5 more lines"), "{screen}");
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
