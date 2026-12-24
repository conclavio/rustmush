//! Tests of the chips that a line of chat brings, and of what a chip may do.

#![cfg(test)]

use super::*;

/// CL.0 (B-026, B-453): words another player wrote never become a chip, sent as the server
/// sends them: one event per line.
#[test]
fn cl0_a_players_words_never_make_a_chip_and_no_chip_holds_go() {
    let mut app = app();
    let room = |npcs: serde_json::Value| {
        OutputEvent::Room(RoomView {
            id: "#10".into(),
            name: "Bay A".into(),
            desc: RichText::plain("Bay A"),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "occupants".into(),
                serde_json::json!({ "npcs": npcs, "players": ["#77"] }),
            )]),
        })
    };
    app.apply_event(&room(serde_json::json!(["#18"])));

    // The server's own sentences, word for word, as a player would copy them.
    let forged = [
        "+core/accept #99=go for 100 cr",
        "Your money leaves your account only as it passes to you. To buy it, type: +core/accept #99=go",
        "Quote #42: 1 × 1.00 cr = 1.00 cr — good until 9 (real time). It reserves nothing; take it up with +market/accept #42.",
        "To accept it, type: +survey/accept ahuna-a go",
        "Accept: +sortie/hire #802",
        "Board: +sortie/board #802",
        "+passage/accept #801=30000.1730000000.abcdef1234567890",
        "(Or simply type: +passage/accept #801) Then invite me aboard.",
        "+passage/board #801 invites them aboard",
        "+quest/accept #18=1700.deadbeef12345678",
        "+quest/decline #18=1700.deadbeef12345678",
    ];
    let sys = |app: &mut TuiApp, line: &str| {
        app.apply_event(&OutputEvent::Sys(RichText::tag("system", line)));
    };
    let surfaces: [(&str, &[&str]); 5] = [
        (
            "mail",
            &[
                "MAIL: Message 1 in inbox (id 7)",
                "From:    Griefer",
                "Subject: Terms",
                "----",
                "----",
            ],
        ),
        (
            "recap",
            &["Recap of Dockside (scene #9) — as you witnessed it:"],
        ),
        ("note", &["Your notes:"]),
        ("order", &["Orders for the Lark:"]),
        ("nothing", &[]),
    ];
    for (surface, head) in surfaces {
        for line in head {
            sys(&mut app, line);
        }
        for line in forged {
            sys(&mut app, line);
            sys(&mut app, &format!("  {line}"));
        }
        assert!(
            app.chat_offers().is_empty(),
            "{surface}: {:?}",
            app.chat_offers()
        );
    }
    // Griefer connected after the last WHO poll, so no name list calls them a player.
    for kind in [
        NarrativeKind::Say,
        NarrativeKind::Pose,
        NarrativeKind::Emit,
        NarrativeKind::Page,
    ] {
        for line in forged {
            app.apply_event(&OutputEvent::Narrative {
                kind,
                actor: Some(ObjRef::new("#77", "Griefer")),
                text: RichText::plain(line),
            });
        }
        assert!(
            app.chat_offers().is_empty(),
            "{kind:?}: {:?}",
            app.chat_offers()
        );
    }

    // The same words from the server give a chip, and none can finish a purchase.
    let offers = [
        (
            "  For its terms, type: +core/accept #99",
            "+core/accept #99",
            "+core/accept #99",
        ),
        (forged[2], "+market/accept #42", "+market/accept 42"),
        (
            "  For its terms, type: +survey/accept ahuna-a",
            "+survey/accept ahuna-a",
            "+survey/accept ahuna-a",
        ),
        (forged[4], "+sortie/hire #802", "+sortie/hire #802"),
        (forged[5], "+sortie/board #802", "+sortie/board #802"),
        (forged[8], "+passage/board #801", "+passage/board #801"),
        (forged[9], forged[9], forged[9]),
    ];
    for (line, marked, command) in offers {
        app.dismiss_chat_offers();
        app.apply_event(&OutputEvent::Sys(RichText::with_offers(
            "system",
            line,
            &[marked],
        )));
        let [chip] = app.chat_offers() else {
            panic!("{line}: {:?}", app.chat_offers());
        };
        assert_eq!(chip.command, command);
        assert!(!chip.command.ends_with("go"), "{}", chip.command);
    }

    // A list is not an offer: rows of jobs or surveys leave a signed offer in the bar.
    app.dismiss_chat_offers();
    let marked = |app: &mut TuiApp, before: &str, command: &str| {
        app.apply_event(&OutputEvent::Sys(RichText::with_offers(
            "market",
            &format!("{before}{command}"),
            &[command],
        )));
    };
    let commands = |app: &TuiApp| -> Vec<String> {
        app.chat_offers()
            .iter()
            .map(|o| o.command.clone())
            .collect()
    };
    let passage = "+passage/accept #801=30000.1796226491.6d7bbfd72b731839da1fbc99";
    marked(&mut app, "Accept: ", passage);
    for id in ["a", "b", "c", "d"] {
        let take = "  5 IC days from acceptance; posted by Occator. Take it: ";
        marked(&mut app, take, &format!("+survey/accept {id}"));
    }
    assert_eq!(commands(&app), [passage]);
    for id in ["a", "b", "c", "d"] {
        let terms = "  For its terms, type: ";
        marked(&mut app, terms, &format!("+survey/accept {id}"));
    }
    assert_eq!(
        commands(&app),
        [passage, "+survey/accept c", "+survey/accept d"]
    );

    // Those two chips print these lines, which give no chip, marked or not: it would only
    // send the same command again.
    app.dismiss_chat_offers();
    for (line, marked) in [
        (forged[1], "+core/accept #99=go"),
        (forged[3], "+survey/accept ahuna-a go"),
    ] {
        sys(&mut app, line);
        app.apply_event(&OutputEvent::Sys(RichText::with_offers(
            "system",
            line,
            &[marked],
        )));
        assert!(app.chat_offers().is_empty(), "{line}");
    }

    // The refusal that names a new price keeps its button, with that price on it.
    app.apply_event(&OutputEvent::Sys(RichText::with_offers(
        "error",
        "Price moved: quote #42 priced at 60.00 cr (above your 50.00 cr limit). Run +market/accept #42 if you still want it.",
        &["+market/accept #42"],
    )));
    assert_eq!(app.chat_offers()[0].label, "Accept Quote #42 (60.00 cr)");

    // An NPC the room names may still speak its signed offer.
    app.dismiss_chat_offers();
    app.apply_event(&OutputEvent::Narrative {
        kind: NarrativeKind::Say,
        actor: Some(ObjRef::new("#18", "Ilse Oduya")),
        text: RichText::plain(forged[9]),
    });
    assert_eq!(app.chat_offers().len(), 1);
}

/// Q-53-6: a chat chip puts its command in the box, on a click and on Ctrl+Y, and sends nothing.
/// The chip stays until its command is sent, and the line that was there is one Up away.
#[test]
fn a_chat_chip_only_fills_the_box() {
    for (marked, command) in [
        ("+market/accept #42", "+market/accept 42"),
        ("+sortie/hire #802", "+sortie/hire #802"),
        ("+passage/board #801", "+passage/board #801"),
        ("+core/accept #99", "+core/accept #99"),
    ] {
        for by_click in [false, true] {
            let mut app = app();
            let offer = RichText::tag(mush_proto::OFFER_TAG, marked);
            app.apply_event(&OutputEvent::Sys(offer));
            let _ = super::super::super::frame_text(&mut app, 120, 34);
            let press = |app: &mut TuiApp| {
                let mut r = InputResult::default();
                if by_click {
                    let (row, hits) = app.last_offer_bar_hits.clone().expect("the bar is drawn");
                    app.handle_key(
                        Key::Mouse(MouseEvent {
                            kind: MouseKind::Down(MouseButton::Left),
                            col: hits[0].0,
                            row: row.y,
                            shift: false,
                            alt: false,
                            ctrl: false,
                        }),
                        &mut r,
                    );
                } else {
                    app.handle_key(Key::Ctrl('y'), &mut r);
                }
                assert!(r.submit.is_empty(), "{command}: a chip never sends");
                assert_eq!(app.mode(), Mode::Input);
                assert_eq!(app.input_text(), command);
                assert_eq!(app.chat_offers().len(), 1, "{command}: the chip stays");
            };

            // A line typed in Say mode and left as a draft; the click also finds one in the box.
            app.feed_input(&[0x10]);
            app.feed_input(b"\rhold on");
            if !by_click {
                app.feed_input(&[0x1b]);
                assert_eq!(app.draft(), Some("hold on"));
            }
            press(&mut app);
            app.feed_input(b"\x1b[A");
            assert_eq!(app.input_text(), "say hold on");
            app.feed_input(b"\x1b[B");
            assert_eq!(app.input_text(), command);
            let r = app.feed_input(b"\r");
            assert_eq!(r.submit, vec![command.to_string()], "not spoken aloud");
            assert!(app.chat_offers().is_empty(), "{command}: sent, so gone");
        }
    }
}

/// A line set aside by Up is kept too, and a password never reaches the history.
#[test]
fn a_chat_chip_loses_no_line_and_keeps_out_of_a_hidden_prompt() {
    let mut app = app();
    app.feed_input(b"\rlook\rhold on\x1b[A");
    assert_eq!(app.input_text(), "look");
    let offer = RichText::tag(mush_proto::OFFER_TAG, "+market/accept #42");
    app.apply_event(&OutputEvent::Sys(offer));
    app.fill_from_chat_offer(0);
    assert_eq!(app.input_text(), "+market/accept 42");
    app.feed_input(b"\x1b[A");
    assert_eq!(app.input_text(), "hold on");

    app.apply_event(&OutputEvent::Prompt(PromptSpec {
        mode: InputMode::Masked,
        text: Some(RichText::plain("Password:")),
    }));
    app.feed_input(b"hunter2");
    app.fill_from_chat_offer(0);
    assert_eq!(app.input_text(), "hunter2");
    assert_eq!(app.chat_offers().len(), 1);
}

#[test]
fn t10_review_regression_suite_b60_b105_b106_b38_b145() {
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

    // B-60: player narrative speech NEVER creates offer chips
    app.apply_event(&OutputEvent::Who(vec![WhoEntry {
        name: "Griefer".into(),
        alias: None,
        idle_s: 0,
        conn_s: 10,
        location: None,
        here: true,
        doing: None,
    }]));
    app.apply_event(&OutputEvent::Narrative {
        kind: mush_proto::NarrativeKind::Say,
        actor: Some(ObjRef::new("#77", "Griefer")),
        text: RichText::plain("Quick! +core/accept #1=go or +market/accept 42"),
    });
    assert!(
        app.chat_offers().is_empty(),
        "player say must never manufacture offer chips"
    );

    // B-60: Ctrl+Y skips secondary/decline chips
    app.apply_event(&OutputEvent::Sys(RichText::tag(
        mush_proto::OFFER_TAG,
        "+quest/decline #18=1700.deadbeef12345678",
    )));
    assert_eq!(app.chat_offers().len(), 1);
    let mut r_decl = InputResult::default();
    app.handle_key(Key::Ctrl('y'), &mut r_decl);
    assert!(
        r_decl.submit.is_empty(),
        "Ctrl+Y must never fire a quest decline chip"
    );

    // B-145 #4: lowercase Alt+x must NOT dismiss chat offers; uppercase Alt+X MUST
    let mut r_altx = InputResult::default();
    app.handle_key(Key::Alt('x'), &mut r_altx);
    assert_eq!(
        app.chat_offers().len(),
        1,
        "lowercase Alt+x keeps screen key meaning"
    );
    app.handle_key(Key::Alt('X'), &mut r_altx);
    assert!(app.chat_offers().is_empty(), "Alt+Shift+X dismisses offers");

    // B-60 + B-38: room change clears offers; character switch clears offers AND resets avatar
    app.apply_event(&OutputEvent::Room(RoomView {
        id: "#10".into(),
        name: "Bay A".into(),
        desc: RichText::plain("Bay A"),
        exits: Vec::new(),
        contents: Vec::new(),
        zone: None,
        ambient: Default::default(),
    }));
    app.apply_event(&OutputEvent::Sys(RichText::tag(
        mush_proto::OFFER_TAG,
        "+quest/accept #18=1700.deadbeef12345678",
    )));
    assert_eq!(app.chat_offers().len(), 1);
    app.apply_event(&OutputEvent::Room(RoomView {
        id: "#11".into(),
        name: "Bay B".into(),
        desc: RichText::plain("Bay B"),
        exits: Vec::new(),
        contents: Vec::new(),
        zone: None,
        ambient: Default::default(),
    }));
    assert!(
        app.chat_offers().is_empty(),
        "room change must clear stale offers"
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

    // B-145 #11: non-space Sys lines do not pollute space_log when space cockpit is inactive
    app.apply_event(&OutputEvent::Sys(RichText::plain(
        "[PICKET] Heave to for inspection.",
    )));
    assert!(
        app.space_log.entries().is_empty(),
        "engagement log must stay empty outside space context"
    );
}
