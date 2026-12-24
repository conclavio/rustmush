//! A line that the client puts in the box is never said to the room (doc 53): whatever way it gets
//! there, it turns the sticky mode off. A speech sign, a draft and a bare Enter keep the mode.

#![cfg(test)]

use super::*;
use crate::tui::port_walk::PortDrawerKind;
use crate::tui::recorded_server::{ANSWERED, RecordedServer};

/// The sticky modes, each with how often Ctrl+P is pressed for it.
const MODES: [(usize, StickyMode); 4] = [
    (1, StickyMode::Say),
    (2, StickyMode::Pose),
    (3, StickyMode::Emit),
    (4, StickyMode::Ooc),
];

/// In each mode, `keys` put `line` in the box of the window that `make` builds, and Enter sends
/// exactly that line.
fn goes_out_as_typed(make: impl Fn() -> TuiApp, keys: &[u8], line: &str) {
    goes_out_after(make, |app| app.feed_input(keys), line);
}

fn goes_out_after(
    make: impl Fn() -> TuiApp,
    fill: impl Fn(&mut TuiApp) -> InputResult,
    line: &str,
) {
    for (presses, mode) in MODES {
        let mut app = make();
        for _ in 0..presses {
            app.feed_input(b"\x10");
        }
        assert_eq!(app.sticky(), mode);
        let filled = fill(&mut app);
        assert!(filled.submit.is_empty(), "{mode:?}: {:?}", filled.submit);
        assert_eq!((app.mode(), app.input_text().as_str()), (Mode::Input, line));
        assert_eq!(app.sticky(), StickyMode::None, "{mode:?}: {line}");
        assert_eq!(app.feed_input(b"\r").submit, [line], "{mode:?}");
    }
}

fn quests() -> TuiApp {
    let mut app = app();
    app.apply_event(&panel(
        QUESTS_FEED,
        serde_json::json!({
            "available": [],
            "active": [{
                "key": "k", "title": "A refit", "next_step": "+coop/refit", "checkpoints": [],
            }],
            "completed": [],
        }),
    ));
    app
}

/// The case of the outside review: a private note was said to the room.
#[test]
fn a_private_note_edited_from_the_squad_desk_is_not_said() {
    for (presses, mode) in MODES {
        let mut server = RecordedServer::new();
        let operations = server.frames.get_mut("port.operations").unwrap();
        operations["notes"]["rows"][0]["text"] = "Block C first. Then home.".into();
        for _ in 0..presses {
            server.press(b"\x10");
        }
        assert_eq!(server.app.sticky(), mode);
        server.press(b"\x022");
        server.pass(ANSWERED);
        assert!(server.screen().contains("Edit it in the input box"));
        server.commands.clear();
        server.press(b"\r Twice.\r");
        assert_eq!(
            server.commands,
            ["+note me/route=Block C first. Then home. Twice."],
            "{mode:?}"
        );
    }
}

#[test]
fn a_key_of_a_screen_puts_a_command_in_the_box() {
    goes_out_as_typed(app, b"3s", "@mail/send ");
    goes_out_as_typed(app, b"p", "page ");
    goes_out_as_typed(app, b"\x12", "+roll ");
    goes_out_as_typed(app, b"+", "+");
}

#[test]
fn enter_on_a_row_puts_its_command_in_the_box() {
    let mail = || {
        let mut app = app();
        app.feed_input(b"3");
        app.apply_event(&panel(
            "mail",
            serde_json::json!({ "folder": "inbox", "entries": [
                { "index": 1, "id": 9, "status": "read", "from": { "name": "Al" }, "subject": "Hi" },
            ]}),
        ));
        app
    };
    goes_out_as_typed(mail, b"\r", "@mail id:9");
}

#[test]
fn a_palette_pick_puts_a_command_in_the_box() {
    let flying = || {
        let mut app = app();
        aboard(&mut app);
        let frame = serde_json::json!({ "hull_pct": 100, "emcon": "GHOST", "contacts": [] });
        app.apply_event(&cockpit_frame(with_orders(frame, &[])));
        app
    };
    // From the open box, where Ctrl+K itself puts no line. Both keys that pick.
    for pick in ["\r", "\t"] {
        let keys = format!("\r\x0bcycle emcon{pick}");
        goes_out_as_typed(flying, keys.as_bytes(), "+helm/emcon passive");
    }
    let named = || {
        let mut app = app();
        app.set_commands(&serde_json::json!({ "commands": [{ "name": "+note" }] }));
        app
    };
    goes_out_as_typed(named, b"\r\x0bnote\r", "+note");
}

#[test]
fn a_quest_puts_its_command_in_the_box() {
    goes_out_as_typed(quests, b"\x1b[23~p", "+coop/refit prospector");
}

#[test]
fn the_drawer_puts_its_line_in_the_box() {
    // The drawer has every key while it is open, Ctrl+P too.
    let talk = |app: &mut TuiApp| {
        app.port_walk
            .open_drawer(PortDrawerKind::Npc, &[], &mut Vec::new());
        app.feed_input(b"t")
    };
    goes_out_after(app, talk, "say ");
}

#[test]
fn an_order_key_puts_the_order_in_the_box() {
    goes_out_as_typed(|| flying_app(|_| {}), b"\x1bOP", "ORDER ALL ");
}

#[test]
fn speech_a_draft_and_a_bare_enter_keep_the_mode() {
    for (presses, mode) in MODES {
        let mut app = app();
        for _ in 0..presses {
            app.feed_input(b"\x10");
        }
        for sign in ["\"", ":", ";", "\\"] {
            app.feed_input(sign.as_bytes());
            assert_eq!((app.input_text().as_str(), app.sticky()), (sign, mode));
            // Take the line out, so that no draft is left.
            app.feed_input(b"\x15\x1b");
        }
        app.feed_input(b"\r");
        assert_eq!((app.input_text().as_str(), app.sticky()), ("", mode));
        app.feed_input(b"hold on");
        app.feed_input(b"\x1b");
        app.feed_input(b"\r");
        assert_eq!((app.input_text().as_str(), app.sticky()), ("hold on", mode));
        let said = app.feed_input(b"\r").submit;
        assert!(said[0].ends_with(" hold on"), "{mode:?}: {said:?}");
    }
}
