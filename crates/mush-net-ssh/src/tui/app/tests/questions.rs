//! The questions of the game (interface plan I10): Esc never answers, and nobody who is writing loses a key to one.

#![cfg(test)]

use super::*;
use crate::tui::frame_text;

fn ask(id: u64, kind: RequestKind, prompt: &str, options: &[String]) -> TuiRequest {
    TuiRequest {
        epoch: "test".into(),
        id,
        kind,
        prompt: RichText::plain(prompt),
        options: options
            .iter()
            .map(|label| RequestOption {
                id: label.to_lowercase().into(),
                label: label.clone(),
            })
            .collect(),
        deadline_ms: None,
        kept: String::new(),
    }
}

fn sure(id: u64, prompt: &str) -> TuiRequest {
    ask(id, RequestKind::Confirm, prompt, &[])
}

/// The clock of these tests stands at 52,200 s, and [`clock_ten_s_later`] ten seconds after that.
fn until(deadline_s: u64, question: TuiRequest) -> TuiRequest {
    TuiRequest {
        deadline_ms: Some(deadline_s * 1_000),
        ..question
    }
}

/// The question comes, and the player reads it.
fn arrives(app: &mut TuiApp, question: TuiRequest) {
    comes(app, question);
    app.read_the_question();
}

fn comes(app: &mut TuiApp, question: TuiRequest) {
    app.apply_event(&OutputEvent::Request {
        epoch: question.epoch.as_str().into(),
        id: question.id,
        kind: question.kind,
        prompt: question.prompt,
        options: question.options,
        deadline_ms: question.deadline_ms,
    });
}

fn names(names: &[&str]) -> Vec<String> {
    names.iter().map(|name| (*name).to_owned()).collect()
}

fn answers(app: &mut TuiApp, keys: &[u8]) -> Vec<(u64, RespondChoice)> {
    let responds = app.feed_input(keys).responds;
    responds
        .into_iter()
        .map(|(id, epoch, choice)| {
            assert_eq!(epoch, "test");
            (id, choice)
        })
        .collect()
}

fn shows(app: &mut TuiApp, text: &str) {
    let screen = frame_text(app, 120, 34);
    assert!(screen.contains(text), "{text:?} is not on\n{screen}");
}

fn hides(app: &mut TuiApp, text: &str) {
    let screen = frame_text(app, 120, 34);
    assert!(!screen.contains(text), "{text:?} is on\n{screen}");
}

const ESC: &[u8] = b"\x1b";
const CTRL_L: &[u8] = b"\x0c";
const CTRL_X: &[u8] = b"\x18";
const DOWN: &[u8] = b"\x1b[B";
const UP: &[u8] = b"\x1b[A";

#[test]
fn each_kind_has_its_answer() {
    let mut app = app();
    arrives(&mut app, sure(1, "sure?"));
    assert_eq!(answers(&mut app, b"z"), [], "a key that answers nothing");
    assert_eq!(answers(&mut app, b"y"), [(1, RespondChoice::Confirm(true))]);
    arrives(&mut app, sure(2, "sure?"));
    assert_eq!(
        answers(&mut app, b"n"),
        [(2, RespondChoice::Confirm(false))]
    );
    let two = names(&["Razor", "Mara"]);
    arrives(&mut app, ask(3, RequestKind::Choice, "who?", &two));
    assert_eq!(answers(&mut app, b"3"), []);
    assert_eq!(
        answers(&mut app, b"2"),
        [(3, RespondChoice::Choose("mara".into()))]
    );
    for (id, kind) in [(4, RequestKind::Text), (5, RequestKind::Target)] {
        arrives(&mut app, ask(id, kind, "whom?", &[]));
        assert_eq!(answers(&mut app, b"\r"), [], "Enter opens the box");
        shows(&mut app, "your answer (Esc: later)");
        assert_eq!(
            answers(&mut app, b"Fenris\r"),
            [(id, RespondChoice::Text("Fenris".into()))]
        );
        app.feed_input(ESC);
    }
}

#[test]
fn esc_answers_nothing_and_the_question_can_be_opened_again() {
    let mut app = app();
    let two = names(&["Razor", "Mara"]);
    for question in [
        sure(1, "end the scene?"),
        ask(1, RequestKind::Choice, "end the scene?", &two),
        ask(1, RequestKind::Text, "end the scene?", &[]),
        ask(1, RequestKind::Target, "end the scene?", &[]),
    ] {
        let kind = question.kind;
        arrives(&mut app, question);
        shows(
            &mut app,
            "Esc    later: the question waits, and Ctrl-L opens it",
        );
        assert_eq!(answers(&mut app, ESC), [], "{kind:?}");
        shows(&mut app, "1 question waits (Ctrl-L)");
        hides(&mut app, "the game asks");
        assert!(!app.has_modal_overlay());
        // It takes no key while it waits.
        assert_eq!(answers(&mut app, b"y1nX"), []);
        assert_eq!(answers(&mut app, CTRL_L), []);
        shows(&mut app, "the game asks");
        hides(&mut app, "question waits (Ctrl-L)");
        // The one act that sends that there is no answer.
        let is_written = matches!(kind, RequestKind::Text | RequestKind::Target);
        let (key, line) = if is_written {
            (CTRL_X, "Ctrl-X Do not answer")
        } else {
            (b"X".as_slice(), "X      Do not answer")
        };
        shows(&mut app, line);
        assert_eq!(answers(&mut app, b"x"), []);
        assert_eq!(answers(&mut app, key), [(1, RespondChoice::Cancel)]);
        hides(&mut app, "the game asks");
        hides(&mut app, "(Ctrl-L)");
        app.feed_input(ESC);
    }
}

#[test]
fn esc_out_of_the_answer_box_keeps_the_question_and_what_was_written() {
    let mut app = app();
    arrives(&mut app, ask(1, RequestKind::Text, "name them", &[]));
    app.feed_input(b"\rFenr");
    assert_eq!(answers(&mut app, ESC), []);
    assert_eq!((app.mode(), app.draft()), (Mode::Nav, None));
    assert!(app.answering.is_none());
    shows(&mut app, "1 question waits (Ctrl-L)");
    app.feed_input(CTRL_L);
    app.feed_input(b"\r");
    assert_eq!(app.input_text(), "Fenr");
    assert_eq!(
        answers(&mut app, b"is\r"),
        [(1, RespondChoice::Text("Fenris".into()))]
    );

    // An empty line is no answer either, nor is one of spaces.
    for line in [b"\r".as_slice(), b"  \r"] {
        app.feed_input(ESC);
        arrives(&mut app, ask(2, RequestKind::Text, "name them", &[]));
        app.feed_input(b"\r");
        assert_eq!(answers(&mut app, line), []);
        app.feed_input(ESC);
        app.feed_input(CTRL_L);
        shows(&mut app, "name them");
        assert_eq!(answers(&mut app, CTRL_X), [(2, RespondChoice::Cancel)]);
    }
}

/// `Ctrl-X` is the same on every question, and no letter that can begin the answer is a key where it is written.
#[test]
fn an_answer_can_begin_with_an_x() {
    for kind in [RequestKind::Text, RequestKind::Target] {
        let mut app = app();
        arrives(&mut app, ask(1, kind, "whom?", &[]));
        // The letters before the box is open are lost, and Enter opens it.
        assert_eq!(answers(&mut app, b"Xander\r"), [], "{kind:?}");
        shows(&mut app, "your answer (Esc: later)");
        assert_eq!(
            answers(&mut app, b"Xander\r"),
            [(1, RespondChoice::Text("Xander".into()))]
        );
    }
    let mut app = app();
    arrives(&mut app, sure(2, "sure?"));
    assert_eq!(answers(&mut app, CTRL_X), [(2, RespondChoice::Cancel)]);
}

/// The player walks with `n` and changes the screen with a digit, and the question comes between two presses.
#[test]
fn a_question_that_opened_by_itself_takes_no_key_before_it_can_be_read() {
    let two = names(&["Pass", "Hold it"]);
    let choice = || ask(1, RequestKind::Choice, "pass?", &two);
    for question in [sure(1, "end the scene?"), choice()] {
        let mut app = app();
        comes(&mut app, question);
        assert_eq!(answers(&mut app, b"n1yX\x18"), []);
        shows(&mut app, "the game asks");
        app.read_the_question();
        assert_eq!(answers(&mut app, b"n1").len(), 1);
    }
    // Esc sets it aside at once, and one that the player opened answers at once.
    let mut app = app();
    comes(&mut app, sure(1, "end the scene?"));
    app.feed_input(ESC);
    app.feed_input(CTRL_L);
    assert_eq!(
        answers(&mut app, b"n"),
        [(1, RespondChoice::Confirm(false))]
    );
    // Other options under the same number are another question to read.
    arrives(&mut app, choice());
    let other = names(&["Hold it", "Pass"]);
    comes(&mut app, ask(1, RequestKind::Choice, "pass?", &other));
    assert_eq!(answers(&mut app, b"1"), []);
}

/// The engine takes 2,048 bytes and drops a longer answer without a word.
#[test]
fn an_answer_that_is_too_long_stays_in_the_box() {
    let mut app = app();
    arrives(&mut app, ask(1, RequestKind::Text, "why?", &[]));
    app.feed_input(b"\r");
    let longest = "é".repeat(mush_proto::MAX_REQUEST_TEXT_BYTES / 2);
    app.feed_input(longest.as_bytes());
    assert_eq!(answers(&mut app, b"a\r"), []);
    assert_eq!(app.input_text(), format!("{longest}a"));
    assert_eq!(app.requests.len(), 1);
    shows(&mut app, "That is too long for the game. Shorten it.");
    app.feed_input(b"\x7f");
    assert_eq!(
        answers(&mut app, b"\r"),
        [(1, RespondChoice::Text(longest))]
    );
}

#[test]
fn a_question_takes_no_key_from_a_player_who_writes() {
    let mut app = app();
    app.feed_input(b"\rsay ");
    arrives(&mut app, sure(1, "end the scene?"));
    shows(&mut app, "1 question waits (Ctrl-L)");
    shows(&mut app, "A question waits (Ctrl-L): end the scene?");
    hides(&mut app, "the game asks");
    let sent = app.feed_input(b"yes, nobody\r");
    assert_eq!(sent.responds, []);
    assert_eq!(sent.submit, ["say yes, nobody"]);

    // The box is open and empty, and then closed with a line left in it.
    arrives(&mut app, sure(2, "leave?"));
    hides(&mut app, "the game asks");
    app.feed_input(b"a draft\x1b");
    arrives(&mut app, sure(3, "go?"));
    hides(&mut app, "the game asks");
    shows(&mut app, "3 questions wait (Ctrl-L)");

    // The player opens it over a line, and has the line again after the answer.
    app.feed_input(b"\r");
    app.feed_input(CTRL_L);
    assert_eq!(answers(&mut app, b"y"), [(1, RespondChoice::Confirm(true))]);
    assert_eq!(app.input_text(), "a draft");

    // The box of an answer gives that line back too.
    arrives(
        &mut app,
        until(52_260, ask(4, RequestKind::Text, "name", &[])),
    );
    app.feed_input(CTRL_L);
    app.feed_input(b"\r");
    assert_eq!(app.input_text(), "");
    assert_eq!(
        answers(&mut app, b"Fenris\r"),
        [(4, RespondChoice::Text("Fenris".into()))]
    );
    app.feed_input(b"\r\r");
    assert_eq!(app.input_text(), "a draft");
}

#[test]
fn a_question_opens_nothing_over_a_window_that_is_written_in() {
    let mut app = app();
    app.port_walk.editing_name_for_test();
    arrives(&mut app, sure(1, "sure?"));
    assert!(!app.question_shown());

    let mut app = super::app();
    app.feed_input(&[0x0b]);
    assert!(app.palette.is_some());
    arrives(&mut app, sure(1, "sure?"));
    assert!(!app.question_shown());
}

#[test]
fn a_password_is_no_answer() {
    let mut app = app();
    let password = OutputEvent::Prompt(PromptSpec {
        mode: InputMode::Masked,
        text: Some(RichText::plain("pw>")),
    });
    arrives(&mut app, sure(1, "sure?"));
    app.apply_event(&password);
    assert!(!app.question_shown());
    let sent = app.feed_input(b"yes\r");
    assert_eq!((sent.responds, sent.submit), (vec![], names(&["yes"])));

    // The box held an answer when the game asked for the password.
    let mut app = super::app();
    arrives(&mut app, ask(1, RequestKind::Text, "name them", &[]));
    app.feed_input(b"\rFen");
    app.apply_event(&password);
    assert_eq!(app.input_text(), "");
    let sent = app.feed_input(b"secret\r");
    assert_eq!((sent.responds, sent.submit), (vec![], names(&["secret"])));
}

#[test]
fn the_nearest_deadline_opens_first_and_nothing_takes_the_place_of_the_one_shown() {
    let mut app = app();
    arrives(&mut app, until(52_900, sure(1, "the late one")));
    arrives(&mut app, until(52_300, sure(2, "the near one")));
    arrives(&mut app, sure(3, "the one without a time"));
    shows(&mut app, "the late one");
    shows(&mut app, "the game asks (1 of 3)");

    // By hand: the nearest first, and each press goes on.
    app.feed_input(ESC);
    shows(&mut app, "3 questions wait (Ctrl-L)");
    for prompt in [
        "the near one",
        "the late one",
        "the one without a time",
        "the near one",
    ] {
        app.feed_input(CTRL_L);
        shows(&mut app, prompt);
    }
    // The same question again stays where it is, also with other words.
    arrives(&mut app, until(52_950, sure(2, "the near one, later")));
    shows(&mut app, "the near one, later");

    // A key that is pressed twice answers one question, and the next one has not been seen.
    assert_eq!(
        answers(&mut app, b"yy"),
        [(2, RespondChoice::Confirm(true))]
    );
    shows(&mut app, "2 questions wait (Ctrl-L)");
    app.feed_input(CTRL_L);
    shows(&mut app, "the late one");
}

#[test]
fn a_long_choice_has_all_of_its_options() {
    let many: Vec<String> = (1..=23).map(|n| format!("Berth {n}")).collect();
    let choice = |app: &mut TuiApp| {
        arrives(app, ask(1, RequestKind::Choice, "which?", &many));
        shows(app, " 1  Berth 1");
    };
    for (keys, berth) in [
        (b"12\r".to_vec(), 12),
        (b"7\r".to_vec(), 7),
        (b"23\r".to_vec(), 23),
        // There is no 24, so the 4 begins anew.
        (b"24\r".to_vec(), 4),
        ([DOWN, DOWN, b"\r"].concat(), 2),
        ([UP, b"\r"].concat(), 23),
        ([b"1".as_slice(), DOWN, b"\r"].concat(), 2),
    ] {
        let mut app = app();
        choice(&mut app);
        // Enter before a pick answers nothing: the player may have wanted the box.
        assert_eq!(answers(&mut app, b"\r"), []);
        assert_eq!(
            answers(&mut app, &keys),
            [(1, RespondChoice::Choose(format!("berth {berth}").into()))]
        );
    }
    let mut app = app();
    choice(&mut app);
    hides(&mut app, "Berth 23");
    app.feed_input(UP);
    shows(&mut app, "> 23  Berth 23");
    shows(&mut app, "12 to 23 of 23");

    // With nine at most the arrows do the same, and other options lose the pick.
    let mut app = super::app();
    let two = names(&["Left", "Right"]);
    arrives(&mut app, ask(1, RequestKind::Choice, "which?", &two));
    app.feed_input(DOWN);
    shows(&mut app, "> 1  Left");
    let other = names(&["Up", "Down"]);
    arrives(&mut app, ask(1, RequestKind::Choice, "which?", &other));
    assert_eq!(answers(&mut app, b"\r"), []);
    app.feed_input(DOWN);
    assert_eq!(
        answers(&mut app, b"\r"),
        [(1, RespondChoice::Choose("up".into()))]
    );
}

#[test]
fn a_long_question_is_read_whole() {
    let mut app = app();
    let words = "The scene has gone on for a long time, and two of the five at the table want to end it now, tonight";
    arrives(&mut app, sure(1, words));
    let screen = frame_text(&mut app, 120, 34);
    for word in words.split(' ') {
        assert!(screen.contains(word), "{word} is not on\n{screen}");
    }
}

/// The engine drops a question whose time is over and tells nobody.
#[test]
fn a_question_whose_time_is_over_eats_no_answer() {
    let mut app = app();
    arrives(&mut app, until(52_205, sure(1, "the stale one")));
    arrives(&mut app, until(52_260, sure(2, "the live one")));
    shows(&mut app, "the stale one");
    app.set_clock(clock_ten_s_later);
    assert_eq!(answers(&mut app, b"y"), []);
    hides(&mut app, "the stale one");
    shows(&mut app, "1 question waits (Ctrl-L)");
    assert_eq!(app.requests.len(), 1);

    // One behind the question on the screen goes too, and the key still answers.
    let mut app = super::app();
    arrives(&mut app, until(52_260, sure(1, "the live one")));
    arrives(&mut app, until(52_205, sure(2, "the stale one")));
    app.set_clock(clock_ten_s_later);
    assert_eq!(answers(&mut app, b"y"), [(1, RespondChoice::Confirm(true))]);
    assert!(app.requests.is_empty());

    // Nor is one painted that nobody pressed a key for.
    let mut app = super::app();
    arrives(&mut app, until(52_205, sure(1, "the stale one")));
    app.set_clock(clock_ten_s_later);
    hides(&mut app, "the game asks");
    assert!(app.requests.is_empty());
}

/// The world counts its questions from one again when it restarts, and the `Hello` says that it did.
#[test]
fn a_hello_drops_every_open_question() {
    let mut app = app();
    let hello = OutputEvent::Hello {
        proto: 1,
        server: "rustmush".into(),
        features: vec![],
        panels: vec![],
        asset_pack: None,
    };
    arrives(&mut app, ask(1, RequestKind::Text, "name them", &[]));
    arrives(&mut app, sure(2, "sure?"));
    app.feed_input(b"\rFenr");
    app.apply_event(&hello);
    assert!(app.requests.is_empty() && app.answering.is_none());
    assert_eq!(app.mode(), Mode::Nav);
    assert_eq!(app.draft(), Some("Fenr"), "the typing is kept as a draft");
    hides(&mut app, "the game asks");
    assert_eq!(answers(&mut app, b"y"), []);

    // The new world asks its first question while the player writes. The old one with that number was on the screen.
    let mut app = super::app();
    arrives(&mut app, sure(1, "sure?"));
    app.apply_event(&hello);
    app.feed_input(b"\rsay ");
    arrives(&mut app, sure(1, "sure?"));
    assert!(!app.question_shown());
}

#[test]
fn no_more_questions_are_held_than_the_engine_opens() {
    let mut app = app();
    for id in 0..(MAX_OPEN_REQUESTS_PER_SUBJECT as u64 + 5) {
        arrives(&mut app, sure(id, "sure?"));
    }
    assert_eq!(app.requests.len(), MAX_OPEN_REQUESTS_PER_SUBJECT);
    assert_eq!(answers(&mut app, b"y"), [(0, RespondChoice::Confirm(true))]);
}

/// A window below the floor has no status line, and says it above its one sentence.
#[test]
fn a_narrow_window_says_that_a_question_waits() {
    let mut app = app();
    arrives(&mut app, sure(1, "sure?"));
    app.feed_input(ESC);
    let screen = frame_text(&mut app, 80, 24);
    assert!(screen.contains("1 question waits (Ctrl-L)"), "{screen}");
}
