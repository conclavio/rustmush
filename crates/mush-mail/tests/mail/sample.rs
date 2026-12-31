//! The clients' sample of the feed `mail` (doc 53c, unit CL.62).

use super::*;

#[path = "../../../tacsim/tests/support/port_sample.rs"]
mod port_sample;

/// `mail_letter.json`: Alice's sent folder with two letters, and the first of them whole. It answers a
/// letter, went to two people and has arrived, so nothing in it is null.
#[test]
fn the_clients_sample_matches_the_live_frame() {
    let (mut engine, alice, bob) = setup();
    engine
        .world
        .create(ObjKind::Player, "Carol", GOD, Some(LIMBO))
        .unwrap();
    run(
        &mut engine,
        bob,
        "@mail/quick Alice, Carol=Lunch/When do we meet?",
    );
    for line in ["@mail/replyall 1", "At noon, by the gate.", "Alice"] {
        run(&mut engine, alice, line);
    }
    let answer = mail(&engine).next_id();
    run(&mut engine, alice, "--");
    run(&mut engine, alice, "@mail/quick Bob=Ore/Two tons came in.");

    let args = serde_json::json!({ "folder": SENT, "message_id": answer });
    let OutputEvent::Panel { data, .. } = web_query(&mut engine, alice, "mail.list", args) else {
        panic!("expected the mail panel");
    };
    let shown = [
        "/entries/1",
        "/message/to/1",
        "/message/reply_to",
        "/message/delivery_text",
    ];
    port_sample::hold_sample("mail_letter.json", &data, &shown).expect("the sample");
}
