//! The bar with what is offered to the player (doc 53 unit CL.10b, Q-53-6, Q-53-7).

#![cfg(test)]

use super::*;
use crate::tui::frame_text;
use crate::tui::recorded_server::{ANSWERED, RecordedServer, panel, sample};
use serde_json::json;

/// The frame with those offers of the server's sample whose ids start with one of `ids`.
pub(super) fn offered(ids: &[&str]) -> OutputEvent {
    let mut frame = sample("panel_offers.json");
    let rows = frame["offers"]["rows"].as_array_mut().unwrap();
    rows.retain(|row| {
        let id = row["id"].as_str().unwrap();
        ids.iter().any(|start| id.starts_with(start))
    });
    panel(OFFERS_FEED, frame)
}

const FARE: &str = "+passage/accept #805=30000.991.979a736e4e1bb0d6c95606dc";
const HIRE: &str =
    "+sortie/hire #803=ca1d3a514ffcbf9b60b954405a84b87e504f20dda472d976a2689440acee7f23";
const CORE: &str = "+core/accept #902=9000.173226 go";

fn hello() -> OutputEvent {
    OutputEvent::Hello {
        proto: 1,
        server: "test".into(),
        features: Vec::new(),
        panels: Vec::new(),
        asset_pack: None,
    }
}

fn server() -> RecordedServer {
    let mut server = RecordedServer::new();
    let jobs = sample("port_jobs_crew.json");
    server.frames.insert("port.jobs".to_owned(), jobs);
    server
}

fn labels(app: &TuiApp) -> Vec<String> {
    let buttons = app.offer_buttons().into_iter();
    buttons.map(|button| button.label).collect()
}

/// A click on the button that stands `at` on the bar as it was drawn last.
fn click(server: &mut RecordedServer, at: usize) {
    let (row, hits) = server.app.last_offer_bar_hits.clone().expect("the bar");
    let click = format!("\x1b[<0;{};{}M", hits[at].0 + 1, row.y + 1);
    server.press(click.as_bytes());
}

#[test]
fn the_bar_draws_the_servers_list_with_its_commands_as_they_are() {
    let mut server = server();
    server.deliver(&panel(OFFERS_FEED, sample("panel_offers.json")));
    let quest = json!({
        "key": "tacsim.quests.first_steps/quest.ma_connections", "title": "Ma's Connections",
        "giver_id": "#325", "giver_name": "Ma Okafor",
    });
    let quests = json!({ "schema": 1, "active": [], "available": [quest], "completed": [] });
    server.deliver(&panel(QUESTS_FEED, quests));
    server.pass(ANSWERED);
    // Order 1 and #802 are in no row of these samples: the player has hired her.
    assert_eq!(
        labels(&server.app),
        [
            "Accept Passage: Nadia Okafor-Sato (300.00cr)",
            "Accept Quest: Ma's Connections",
            "Hire Rook Adeyemi (10.00cr an IC day)",
            "Hire Sana Okonkwo (20.00cr an IC day)",
            "Take Survey ahuna-a (500.00cr)",
        ]
    );
    let sent = sample("panel_offers.json")["offers"]["rows"].take();
    for button in server.app.offer_buttons() {
        let mut rows = sent.as_array().unwrap().iter();
        let row = rows.find(|row| row["id"] == button.id).unwrap();
        assert_eq!(row["command"], button.command);
    }
    let screen = server.screen();
    assert!(
        screen.contains("[Ctrl+Y: Accept Passage: Nadia Okafor-Sato (300.00cr)]"),
        "{screen}"
    );
    assert!(screen.contains("more [Alt+Shift+X Dismiss]"), "{screen}");
    assert_eq!(server.commands, [""; 0]);
}

/// A list that comes before its rows waits for them, and each new one asks for them again.
#[test]
fn a_list_before_its_rows_waits_for_them() {
    let mut server = server();
    server.deliver(&offered(&["hire_crew:#803"]));
    assert!(labels(&server.app).is_empty());
    server.pass(ANSWERED);
    assert_eq!(
        labels(&server.app),
        ["Hire Rook Adeyemi (10.00cr an IC day)"]
    );
    server.asked.clear();
    server.deliver(&offered(&["hire_crew:#803", "hire_crew:#804"]));
    server.pass(ANSWERED);
    assert_eq!(server.asked.len(), 1);
    assert_eq!(labels(&server.app).len(), 2);
}

/// Q-53-7: a click on a plain offer sends it, and one that costs money says what it does and asks again.
#[test]
fn a_click_sends_a_plain_offer_and_asks_twice_for_one_that_spends() {
    let mut server = server();
    server.deliver(&offered(&["accept_fare", "hire_crew:#803"]));
    server.pass(ANSWERED);
    server.app.caps.width = 160;
    let _ = frame_text(&mut server.app, 160, 34);
    click(&mut server, 0);
    assert_eq!(server.commands, [FARE]);
    click(&mut server, 1);
    assert_eq!(server.commands, [FARE]);
    let screen = frame_text(&mut server.app, 160, 34);
    let asks = "Press again to send: Hire Rook Adeyemi for 10.00cr an IC day";
    assert!(screen.contains(asks), "{screen}");
    server.app.asks_key.let_go();
    click(&mut server, 1);
    assert_eq!(server.commands, [FARE, HIRE]);

    // The first press is over when its offer is.
    server.app.asks_key.let_go();
    click(&mut server, 1);
    server.deliver(&offered(&["accept_fare"]));
    assert_eq!(server.app.asks.waiting(), None);
    assert_eq!(
        labels(&server.app).len(),
        1,
        "and gone from the list is gone from the bar"
    );
}

/// Q-53-7: a key only prepares a line. It says what the line does, and the player sends it.
#[test]
fn ctrl_y_puts_the_first_offer_on_the_bar_in_the_box() {
    let mut server = server();
    server.deliver(&offered(&["hire_crew:#803"]));
    server.pass(ANSWERED);
    let _ = server.screen();
    server.press(b"3");
    let _ = server.screen();
    server.press(&[0x19]);
    assert_eq!(server.app.mode(), Mode::Nav, "it is not on that screen");
    server.press(b"1");
    let _ = server.screen();
    server.press(&[0x19]);
    assert_eq!(server.app.input_text(), HIRE);
    assert_eq!(server.commands, [""; 0]);
    let screen = server.screen();
    assert!(
        screen.contains("Enter sends: Hire Rook Adeyemi for 10.00cr an IC day"),
        "{screen}"
    );
    server.press(b"\r");
    assert_eq!(server.commands, [HIRE]);
}

#[test]
fn a_closed_gate_shows_its_reason_and_takes_no_press() {
    let mut server = server();
    let board = &mut server.frames.get_mut("port.jobs").unwrap()["board"]["rows"][0];
    board["can_take"] = json!(false);
    board["take_blocked_text"] = json!("You have a survey already.");
    server.deliver(&offered(&["accept_survey"]));
    server.pass(ANSWERED);
    let screen = server.screen();
    assert!(
        screen.contains("[Take Survey ahuna-a (500.00cr): You have a survey already.]"),
        "{screen}"
    );
    server.press(&[0x19]);
    assert_eq!(server.app.mode(), Mode::Nav);
    click(&mut server, 0);
    server.app.asks_key.let_go();
    click(&mut server, 0);
    assert_eq!(server.commands, [""; 0]);
}

/// One that was dismissed stays away until its id changes, also over a reconnect. The ones that had no room come up.
#[test]
fn a_dismissed_offer_stays_away_until_its_id_changes() {
    let mut server = server();
    server.deliver(&panel(OFFERS_FEED, sample("panel_offers.json")));
    server.pass(ANSWERED);
    let _ = server.screen();
    server.press(b"\x1bX");
    assert!(!labels(&server.app).is_empty());
    assert!(!labels(&server.app)[0].starts_with("Accept Passage"));
    server.deliver(&offered(&["accept_fare"]));
    assert!(labels(&server.app).is_empty());
    server.deliver(&hello());
    server.deliver(&offered(&["accept_fare"]));
    assert!(labels(&server.app).is_empty());
    let OutputEvent::Panel {
        data: mut frame, ..
    } = offered(&["accept_fare"])
    else {
        unreachable!()
    };
    frame["offers"]["rows"][0]["id"] = json!("accept_fare:#805.1200.30000");
    server.deliver(&panel(OFFERS_FEED, frame));
    assert_eq!(labels(&server.app).len(), 1);
}

#[test]
fn another_character_and_a_new_login_see_nothing_of_the_last_one() {
    let mut server = server();
    server.log_in("#7", "Ann");
    server.deliver(&offered(&["accept_fare"]));
    assert_eq!(labels(&server.app).len(), 1);
    server.deliver(&hello());
    assert!(labels(&server.app).is_empty());
    server.log_in("#7", "Ann");
    server.deliver(&offered(&["accept_fare"]));
    let _ = server.screen();
    server.press(b"\x1bX");
    server.log_in("#8", "Ben");
    assert!(labels(&server.app).is_empty());
    server.deliver(&offered(&["accept_fare"]));
    assert_eq!(labels(&server.app).len(), 1, "Ben has dismissed nothing");
}

#[test]
fn the_first_list_of_a_login_can_come_before_the_server_says_who_plays() {
    let mut server = server();
    server.deliver(&offered(&["accept_fare", "hire_crew:#803"]));
    server.log_in("#7", "Ann");
    server.pass(ANSWERED);
    assert_eq!(labels(&server.app).len(), 2);
}

/// The offer of core #902 at this price, with its row. Each price has the same command here: the clients do not
/// go by it.
fn core_offer(server: &mut RecordedServer, minor: i64, text: &str) {
    let table = include_str!("../../../../../../web/src/lib/fixtures/offer_buttons.json");
    let table: Value = serde_json::from_str(table).unwrap();
    let mut cases = table["cases"].as_array().unwrap().iter();
    let case = cases.find(|case| case["offer"]["verb"] == "buy_core");
    let (mut offer, mut shop) = (
        case.unwrap()["offer"].clone(),
        case.unwrap()["answer"].clone(),
    );
    offer["id"] = json!(format!("buy_core:#902.991.{minor}"));
    let row = &mut shop["core_shop"]["offers"]["rows"][0];
    (row["price_minor"], row["price_text"]) = (json!(minor), json!(text));
    let industry = server.frames.get_mut("port.industry").unwrap();
    industry["core_shop"] = shop["core_shop"].take();
    let mut frame = sample("panel_offers.json");
    frame["offers"]["rows"] = json!([offer]);
    server.deliver(&panel(OFFERS_FEED, frame));
}

/// Another price behind the same command is another offer. Its button waits for the new row, and neither the first
/// press nor the line in the box takes it up.
#[test]
fn another_price_behind_the_same_command_is_another_offer() {
    let mut server = server();
    core_offer(&mut server, 9_000, "90.00cr");
    server.pass(ANSWERED);
    let _ = server.screen();
    click(&mut server, 0);
    assert!(server.app.asks.waiting().unwrap().1.contains("for 90.00cr"));

    core_offer(&mut server, 900_000, "9,000.00cr");
    assert_eq!(server.app.asks.waiting(), None);
    assert!(labels(&server.app).is_empty(), "the row is the old one");
    server.pass(ANSWERED);
    assert_eq!(labels(&server.app), ["Buy Core #902 (9,000.00cr)"]);

    let _ = server.screen();
    server.press(&[0x19]);
    assert_eq!(server.app.input_text(), CORE);
    core_offer(&mut server, 9_500, "95.00cr");
    assert_eq!(server.app.input_text(), "");
    assert!(
        server
            .screen()
            .contains("This offer is over: Buy core #902")
    );
    server.press(b"\r");
    assert!(
        server
            .commands
            .iter()
            .all(|line| !line.starts_with("+core"))
    );
}

/// The line that Ctrl+Y put in the box is over with its offer wherever it is kept, and when the bar has no button.
#[test]
fn a_filled_line_is_over_with_its_offer_wherever_it_is() {
    let password = OutputEvent::Prompt(PromptSpec {
        mode: InputMode::Masked,
        text: Some(RichText::plain("Password:")),
    });
    let normal = OutputEvent::Prompt(PromptSpec {
        mode: InputMode::Normal,
        text: None,
    });
    type Step<'a> = &'a dyn Fn(&mut RecordedServer);
    let cases: [(&str, Step<'_>, Step<'_>); 4] = [
        ("the draft", &|s| s.press(b"\x1b[27u"), &|s| {
            s.press(b"\r\r")
        }),
        (
            "the draft behind a password",
            &|s| s.deliver(&password),
            &|s| {
                s.deliver(&normal);
                s.press(b"\x1b[27u\r\r");
            },
        ),
        ("behind the history", &|s| s.press(b"\x1b[A"), &|s| {
            s.press(b"\x1b[B\r");
        }),
        ("dismissed", &|s| s.app.dismiss_offers(), &|s| {
            s.press(b"\r")
        }),
    ];
    for (name, away, back) in cases {
        let mut server = server();
        server.press(b"\rlook\r");
        core_offer(&mut server, 9_000, "90.00cr");
        server.pass(ANSWERED);
        let _ = server.screen();
        server.app.fill_from_offer();
        assert_eq!(server.app.input_text(), CORE, "{name}");
        away(&mut server);
        // The same list again ends nothing.
        core_offer(&mut server, 9_000, "90.00cr");
        assert!(!server.screen().contains("This offer is over"), "{name}");
        core_offer(&mut server, 900_000, "9,000.00cr");
        let screen = server.screen();
        assert!(
            screen.contains("This offer is over: Buy core #902"),
            "{name}: {screen}"
        );
        back(&mut server);
        let mut sent = server.commands.iter();
        assert!(sent.all(|line| !line.starts_with("+core")), "{name}");
    }
}

/// A server too old for the feed never sends it, and a newer version of it is not read.
#[test]
fn an_old_server_offers_nothing() {
    let mut server = server();
    server.pass(ANSWERED);
    assert!(!server.screen().contains("Offers:"));
    let mut frame = sample("panel_offers.json");
    frame["schema"]["version"] = json!(2);
    server.deliver(&panel(OFFERS_FEED, frame));
    assert!(labels(&server.app).is_empty());
    server.deliver(&panel(OFFERS_FEED, Value::Null));
    server.pass(ANSWERED);
    assert!(labels(&server.app).is_empty());
}

/// B-026, B-453: no line makes a button, whoever wrote it, and each is in the log as it came.
#[test]
fn no_line_of_the_game_makes_a_button() {
    let mut server = server();
    let words = "+passage/accept #801=30000.17.6d7bbfd72b731839";
    for kind in [NarrativeKind::Say, NarrativeKind::Emit, NarrativeKind::Page] {
        server.deliver(&OutputEvent::Narrative {
            kind,
            actor: Some(ObjRef::new("#801", "Leila")),
            text: RichText::plain(words),
        });
    }
    for tag in [mush_proto::OFFER_TAG, mush_proto::PLAYER_TEXT_TAG, "system"] {
        server.deliver(&OutputEvent::Sys(RichText::tag(tag, words)));
    }
    assert!(labels(&server.app).is_empty());
    assert_eq!(server.screen().matches(words).count(), 6);
}

/// A line set aside by Up is kept too, and a password never reaches the history.
#[test]
fn an_offer_loses_no_line_and_keeps_out_of_a_hidden_prompt() {
    let mut app = app();
    app.apply_event(&offered(&["accept_fare"]));
    let _ = frame_text(&mut app, 120, 34);
    app.feed_input(b"\rlook\rhold on\x1b[A");
    assert_eq!(app.input_text(), "look");
    app.fill_from_offer();
    assert_eq!(app.input_text(), FARE);
    app.feed_input(b"\x1b[A");
    assert_eq!(app.input_text(), "hold on");

    app.apply_event(&OutputEvent::Prompt(PromptSpec {
        mode: InputMode::Masked,
        text: Some(RichText::plain("Password:")),
    }));
    app.feed_input(b"hunter2");
    app.fill_from_offer();
    let mut r = InputResult::default();
    app.click_offer(Some("accept_fare:#805.991.30000"), &mut r);
    assert!(r.submit.is_empty());
    assert_eq!(app.input_text(), "hunter2");
}

#[test]
fn t10_review_regression_suite_b105_b106_b38_b145() {
    let mut caps = caps();
    caps.width = 120;
    caps.height = 40;
    let mut app = TuiApp::new(caps);
    app.set_manifest(TuiManifest {
        character: Some("Alice".into()),
        ..TuiManifest::default()
    });

    // B-145 #2: ENTER_ALT_SCREEN does NOT enable mouse tracking by default; `/mouse` toggles it
    assert!(
        !super::super::super::backend::ENTER_ALT_SCREEN
            .windows(6)
            .any(|w| w == b"?1000h"),
        "default alt-screen enter must preserve terminal drag-select"
    );
    let mut r_mouse = InputResult::default();
    app.submit_line("/mouse on".to_string(), &mut r_mouse);
    assert_eq!(app.take_osc52_bytes(), ENABLE_MOUSE_REPORTING);
    app.submit_line("/mouse off".to_string(), &mut r_mouse);
    assert_eq!(app.take_osc52_bytes(), DISABLE_MOUSE_REPORTING);

    app.apply_event(&offered(&["accept_fare"]));
    let _ = super::super::super::frame_text(&mut app, 120, 40);
    // B-145 #4: lowercase Alt+x must NOT dismiss the offers; uppercase Alt+X MUST
    let mut r_altx = InputResult::default();
    app.handle_key(Key::Alt('x'), &mut r_altx);
    assert_eq!(
        app.offer_buttons().len(),
        1,
        "lowercase Alt+x keeps screen key meaning"
    );
    app.handle_key(Key::Alt('X'), &mut r_altx);
    assert!(
        app.offer_buttons().is_empty(),
        "Alt+Shift+X dismisses offers"
    );

    app.apply_event(&OutputEvent::Panel {
        feed: crate::tui::avatar_modal::AVATAR_FEED.into(),
        kind: PanelFrameKind::Keyframe,
        data: serde_json::json!({
            "self_id": "#42",
            "self_avatar": "v1:a=astra;p=a8323c;x=f0b83c",
            "avatars": { "#42": "v1:a=astra;p=a8323c;x=f0b83c" }
        }),
    });
    assert_eq!(app.avatar_modal.saved_self.archetype().wire_id, "astra");
    app.set_manifest(TuiManifest {
        character: Some("Bob".into()),
        ..TuiManifest::default()
    });
    assert_eq!(
        app.avatar_modal.saved_self,
        super::super::super::avatar_modal::AvatarProfile::default(),
        "character switch must reset cached avatar profile"
    );

    // B-105: mouse clicks are blocked while a modal is open
    let backend = ratatui::backend::TestBackend::new(120, 40);
    let mut terminal = ratatui::Terminal::new(backend).expect("term");
    terminal.draw(|f| app.draw(f)).expect("draw");
    let initial_active = app.active;
    let tab2_hit = app
        .last_tab_hits
        .as_ref()
        .and_then(|(rect, hits)| {
            hits.iter()
                .find(|(_, _, sid)| *sid != initial_active)
                .map(|(s, _, _)| (rect.y, *s))
        })
        .expect("drawn tab hit");
    let mut r_modal = InputResult::default();
    app.handle_key(Key::F(12), &mut r_modal); // open World Affairs Desk
    assert!(app.world_desk.open);
    app.handle_key(
        Key::Mouse(MouseEvent {
            kind: MouseKind::Down(MouseButton::Left),
            col: tab2_hit.1,
            row: tab2_hit.0,
            shift: false,
            alt: false,
            ctrl: false,
        }),
        &mut r_modal,
    );
    assert_eq!(
        app.active, initial_active,
        "mouse click must not switch tabs behind open modal"
    );
    app.handle_key(Key::Esc, &mut r_modal);

    // B-106: Command Palette Tab and Enter on SubmitCommands prefill composer only (no submit)
    app.palette = Some(Palette {
        entries: vec![PaletteEntry {
            insert: "+tac/beam".to_string(),
            label: "[Space] Fire Beam Lasers".to_string(),
            detail: "+tac/beam".to_string(),
            quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                "+tac/beam".to_string(),
            ])),
        }],
        selected: 0,
    });
    app.mode = Mode::Input;
    let mut r_pal = InputResult::default();
    app.handle_key(Key::Tab, &mut r_pal);
    assert!(
        r_pal.submit.is_empty(),
        "Palette Tab must never submit commands"
    );
    assert_eq!(app.line.text(), "+tac/beam");
}

/// All three clients look for the same tag. If the word drifts, a player's words can pass for a help page.
#[test]
fn the_tag_of_a_players_words_is_the_same_on_all_clients() {
    let tag = mush_proto::PLAYER_TEXT_TAG;
    let web = include_str!("../../../../../../web/src/lib/render.ts");
    assert!(web.contains(&format!("export const PLAYER_TEXT_TAG = \"{tag}\";")));
    let unity =
        include_str!("../../../../../../unity/Assets/_TacSim/Scripts/Runtime/Net/MushProtocol.cs");
    assert!(unity.contains(&format!("public const string PlayerTextTag = \"{tag}\";")));
}
