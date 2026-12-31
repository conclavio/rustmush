//! The Co-op tab of the drawer against the recorded server (doc 53 unit CL.39).

#![cfg(test)]

use super::super::super::recorded_server::{ANSWERED, RecordedServer};
use super::*;

/// The drawer on its Co-op tab, with every answer there. `can` opens the gate of the offer.
fn tab(can: bool) -> (RecordedServer, Value) {
    let mut server = RecordedServer::new();
    let offer = &mut server.frames.get_mut(FINANCE_FEED).unwrap()["coop_offer"];
    if can {
        offer["can_enroll"] = json!(true);
    }
    let offer = offer.clone();
    server.press(b"\x14\t\t\t");
    server.pass(ANSWERED);
    server.screen();
    (server, offer)
}

/// The screen in one line: the tab wraps what is long.
fn screen(server: &mut RecordedServer) -> String {
    let screen = server.screen();
    let words = screen.split(|c: char| c.is_whitespace() || "│║─┘┐".contains(c));
    words
        .filter(|w| !w.is_empty())
        .collect::<Vec<_>>()
        .join(" ")
}

/// The time passes in which a key that is held down comes again.
fn lets_go(server: &mut RecordedServer) {
    server.app.port_walk.spending.let_go();
}

#[test]
fn the_tab_draws_the_charter_and_the_offer_and_sends_no_command() {
    let (mut server, offer) = tab(false);
    let screen = screen(&mut server);
    let coop = &server.frames[FINANCE_FEED]["coop"];
    for text in [
        format!(
            "Your charter: {} ({}) — in force",
            word(coop, "hull_name"),
            word(coop, "mark")
        ),
        format!(
            "Free ships: {} of {}.",
            offer["free_ship_count"], offer["ship_count"]
        ),
        format!(
            "until you buy the ship out for {}.",
            word(&offer, "buyout_text")
        ),
        format!("Sign On: {}", word(&offer, "enroll_blocked_text")),
    ] {
        assert!(screen.contains(&text), "{text:?} is not on\n{screen}");
    }
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_captain_signs_on_with_the_servers_terms_on_the_second_press_and_once() {
    let (mut server, offer) = tab(true);
    // A name of the player's own.
    server.press(b"n");
    server.press(&[0x7f; 30]);
    server.press(b"Lark\r");
    assert_eq!(server.commands, [""; 0]);
    // The tab shows the terms whole.
    let (_, terms) = sign_on(&offer, "Lark").unwrap();
    let asks = format!("Press Enter again to send: {terms}.");
    let said = screen(&mut server);
    assert!(said.contains(&asks), "{said}");
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0], "it is still held down");
    screen(&mut server);
    lets_go(&mut server);
    server.press(b"\r");
    assert_eq!(server.commands, ["+coop/enroll Lark"]);
    server.press(b"\r");
    assert!(screen(&mut server).contains("Sent, waiting for the game."));
    assert_eq!(server.commands.len(), 1);
}

#[test]
fn the_terms_leave_the_screen_after_eight_seconds() {
    let (mut server, _) = tab(true);
    let asks = "Press Enter again to send:";
    server.press(b"\r");
    server.pass(Duration::from_secs(5));
    assert!(screen(&mut server).contains(asks));
    server.pass(Duration::from_secs(4));
    let said = screen(&mut server);
    assert!(!said.contains(asks), "{said}");
    lets_go(&mut server);
    server.press(b"\r");
    assert!(screen(&mut server).contains(asks));
    assert_eq!(server.commands, [""; 0]);

    // The clock can stand between two ticks.
    let (mut state, offer) = under_a_picture();
    let (command, _) = sign_on(&offer, &state.custom_hull_input).unwrap();
    let mut out = WalkKeyOutcome::default();
    let first = Instant::now();
    for secs in [0, 8] {
        state.press_sign_on(first + Duration::from_secs(secs), &mut out);
        assert!(panel(&state, 30).contains(asks), "{secs}");
        assert_eq!(out.commands, [""; 0]);
    }
    state.press_sign_on(first + Duration::from_secs(15), &mut out);
    assert_eq!(out.commands, [command]);
}

/// The trouble of an earlier read says nothing of the one that follows the act, and neither does another tab.
#[test]
fn only_the_read_after_signing_on_ends_the_wait() {
    let (mut server, _) = tab(true);
    server.refusal = Some("Busy.");
    server.change(&["port.finance/coop_offer"]);
    server.pass(ANSWERED);
    let signs = |server: &mut RecordedServer| {
        for _ in 0..2 {
            server.press(b"\r");
            server.screen();
            lets_go(server);
        }
        server.commands.len()
    };
    assert_eq!(signs(&mut server), 1);
    // Another tab before the offer is asked for, and back.
    server.press(b"\t");
    server.pass(ANSWERED);
    server.press(b"\x1b[Z");
    assert_eq!(signs(&mut server), 1);
    assert!(screen(&mut server).contains("Sent, waiting for the game."));
    server.pass(ANSWERED);
    server.screen();
    assert_eq!(signs(&mut server), 2);
}

#[test]
fn terms_that_the_server_did_not_give_sign_nobody_on() {
    let row = |without: &str| {
        let mut offer =
            super::super::super::recorded_server::sample("port_finance.json")["coop_offer"].clone();
        offer["can_enroll"] = json!(true);
        offer.as_object_mut().unwrap().remove(without);
        offer
    };
    assert!(sign_on(&row("params"), "Lark").is_ok());
    for key in [
        "share_words",
        "buyout_text",
        "dormancy_utc_secs",
        "can_enroll",
    ] {
        assert!(sign_on(&row(key), "Lark").is_err(), "{key}");
    }
    assert_eq!(
        sign_on(&row("params"), " ").unwrap_err(),
        "Give the ship a name first."
    );
}

/// The drawer under a picture: the lower part of the screen, with a quest's banner and a full log.
fn under_a_picture() -> (PortWalkState, Value) {
    let mut offer =
        super::super::super::recorded_server::sample("port_finance.json")["coop_offer"].clone();
    offer["can_enroll"] = json!(true);
    let mut state = PortWalkState::new();
    state.drawer = Some(PortDrawerKind::Coop);
    state.coop.charter = "You hold no charter.".to_owned();
    state.coop.offer = Some(offer.clone());
    // The longest name that the box takes.
    state.custom_hull_input = "Lark of the Longest Crossing".to_owned();
    state.quest_coop_action = Some(QuestSuggestedAction {
        label: "Sign on".to_owned(),
        command: "+coop/enroll Starling".to_owned(),
    });
    for line in 0..DRAWER_LOG_CAP {
        state.push_drawer_log(format!("line {line} of the log"));
    }
    (state, offer)
}

/// The panel below the picture in a terminal of 120 columns and this many rows, in one line.
fn panel(state: &PortWalkState, terminal_rows: u16) -> String {
    let areas = super::super::super::cockpit_text::areas(Rect::new(0, 0, 120, terminal_rows));
    // The bar of actions has the last row of it.
    let rows = areas.panel.height - 1;
    let backend = ratatui::backend::TestBackend::new(120, rows);
    let mut terminal = ratatui::Terminal::new(backend).unwrap();
    terminal
        .draw(|frame| state.draw_bottom_panel(frame, frame.area(), true, &|_| {}))
        .unwrap();
    let buffer = terminal.backend().buffer();
    let drawer = (0..rows).map(|y| (1..71).map(|x| buffer[(x, y)].symbol()).collect::<String>());
    let text = drawer.collect::<Vec<_>>().join(" ").replace('║', " ");
    text.split_whitespace().collect::<Vec<_>>().join(" ")
}

#[test]
fn under_a_picture_the_whole_terms_and_the_name_are_on_the_screen() {
    let (mut state, offer) = under_a_picture();
    let (command, terms) = sign_on(&offer, &state.custom_hull_input).unwrap();
    let name = format!("Hull: {}", state.custom_hull_input);
    let before = panel(&state, 40);
    assert!(before.contains(&name), "{before}");
    assert!(before.contains("... s: all of it"), "{before}");
    let first = Instant::now();
    let mut out = WalkKeyOutcome::default();
    state.press_sign_on(first, &mut out);
    let asks = format!("Press Enter again to send: {terms}.");
    for rows in [30, 40] {
        let said = panel(&state, rows);
        assert!(said.contains(&asks) && said.contains(&name), "{said}");
    }
    state.press_sign_on(first + Duration::from_secs(1), &mut out);
    assert_eq!(out.commands, [command]);
}

#[test]
fn nobody_signs_terms_that_do_not_fit_on_the_screen() {
    let (mut state, _) = under_a_picture();
    let mut out = WalkKeyOutcome::default();
    let now = Instant::now();
    for press in 0..4 {
        state.press_sign_on(now + Duration::from_secs(press), &mut out);
        let said = panel(&state, 20);
        assert!(!said.contains("Press Enter again"), "{said}");
        // The tab says so, and after the second press the log.
        assert!(said.contains("The terms do not fit here."), "{said}");
    }
    assert_eq!(out.commands, [""; 0]);
}

#[test]
fn under_a_picture_an_offer_that_is_gone_says_why_on_the_next_press() {
    for (gone, why) in [
        (false, "Sign On: No free ship."),
        (true, "Sign On: No answer."),
    ] {
        let (mut state, _) = under_a_picture();
        let mut out = WalkKeyOutcome::default();
        let now = Instant::now();
        state.press_sign_on(now, &mut out);
        assert!(panel(&state, 30).contains("Press Enter again"));
        if gone {
            state.coop.offer = None;
            state.coop.trouble = "No answer.".to_owned();
        } else {
            let offer = state.coop.offer.as_mut().unwrap();
            offer["can_enroll"] = json!(false);
            offer["enroll_blocked_text"] = json!("No free ship.");
        }
        state.press_sign_on(now + Duration::from_secs(1), &mut out);
        let said = panel(&state, 30);
        assert!(!said.contains("Press Enter again"), "{said}");
        assert!(said.contains(&format!("[Co-op] {why}")), "{said}");
        assert_eq!(out.commands, [""; 0]);
    }
}

#[test]
fn terms_that_changed_leave_the_screen_before_the_next_press() {
    let (mut server, offer) = tab(true);
    server.press(b"\r");
    server.pass(ANSWERED);
    let asks = "Press Enter again to send:";
    assert!(
        screen(&mut server).contains(asks),
        "the same offer keeps the press"
    );
    let next = &mut server.frames.get_mut(FINANCE_FEED).unwrap()["coop_offer"];
    next["buyout_text"] = json!(format!("1{}", word(&offer, "buyout_text")));
    server.change(&["port.finance/coop_offer"]);
    server.pass(ANSWERED);
    let said = screen(&mut server);
    assert!(!said.contains(asks), "{said}");
    assert!(
        said.contains("The offer has changed. Press Enter to read it."),
        "{said}"
    );
    lets_go(&mut server);
    server.press(b"\r");
    assert!(screen(&mut server).contains(asks));
    assert_eq!(server.commands, [""; 0]);
}
