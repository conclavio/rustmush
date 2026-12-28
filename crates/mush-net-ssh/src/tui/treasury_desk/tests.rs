//! The Treasury desk against the recorded server (doc 53 unit CL.39). Numbers and amounts are read from the
//! sample, because it is written anew.

#![cfg(test)]

use mush_proto::{OutputEvent, RichText};
use serde_json::json;

use super::super::recorded_server::{ANSWERED, RecordedServer};
use super::*;

/// Ctrl-T opens the drawer on its Jobs tab, and three tabs on is the Co-op's.
const COOP: &[u8] = b"\x14\t\t\t";

/// The server at the time of its sample, when nothing has run out.
fn at_the_sample() -> RecordedServer {
    let mut server = RecordedServer::new();
    server.app.set_clock(|| 292_865);
    server
}

/// The desk on tab `number`, with every answer there and nothing noted yet.
fn desk(server: &mut RecordedServer, number: &[u8]) {
    server.press(COOP);
    server.press(b"s");
    server.press(number);
    server.pass(ANSWERED);
    server.commands.clear();
    server.asked.clear();
}

fn finance(server: &mut RecordedServer) -> &mut Value {
    server.frames.get_mut(FINANCE_FEED).unwrap()
}

/// The first row of a list that `is` true of.
fn row<'a>(
    server: &'a mut RecordedServer,
    list: &str,
    is: impl Fn(&Value) -> bool,
) -> &'a mut Value {
    let rows = finance(server)[list]["rows"].as_array_mut().unwrap();
    rows.iter_mut().find(|row| is(row)).unwrap()
}

/// The list has this row alone.
fn only(server: &mut RecordedServer, list: &str, row: Value) {
    finance(server)[list]["rows"] = json!([row]);
}

fn text(row: &Value, key: &str) -> String {
    word(row, key)
}

/// The screen in one line: the desk wraps what is long.
fn screen(server: &mut RecordedServer) -> String {
    let screen = server.screen();
    let words = screen.split(|c: char| c.is_whitespace() || c == '│');
    words
        .filter(|w| !w.is_empty())
        .collect::<Vec<_>>()
        .join(" ")
}

fn shows(server: &mut RecordedServer, texts: &[&str]) {
    let screen = screen(server);
    for text in texts {
        assert!(screen.contains(text), "{text:?} is not on\n{screen}");
    }
}

fn hides(server: &mut RecordedServer, texts: &[&str]) {
    let screen = screen(server);
    for text in texts {
        assert!(!screen.contains(text), "{text:?} is on\n{screen}");
    }
}

/// Goes down to the first line that has this act, which `>` marks.
fn go_to(server: &mut RecordedServer, act: &str) {
    for _ in 0..60 {
        let screen = server.screen();
        let at = screen.lines().find_map(|line| line.split_once("> "));
        if at.is_some_and(|(_, line)| line.trim_start().starts_with(act)) {
            return;
        }
        server.press(b"j");
    }
    panic!("no line has {act}\n{}", server.screen());
}

fn change(server: &mut RecordedServer, section: &'static str) {
    server.change(&[section]);
    server.pass(ANSWERED);
}

// ---- opening ----

/// The done test of CL.39: a tab that has moved sends no command.
#[test]
fn opening_a_tab_sends_no_command_and_asks_for_its_sections_once() {
    let mut server = at_the_sample();
    server.press(COOP);
    server.press(b"s");
    server.pass(ANSWERED);
    server.asked.clear();
    for (key, sections) in [
        (b"2", json!(["accounts"])),
        (b"3", json!(["approvals"])),
        (b"4", json!(["accounts", "holds"])),
        (b"5", json!(["obligations"])),
        (b"6", json!(["contracts"])),
        (b"7", json!(["lots"])),
    ] {
        server.press(key);
        server.pass(ANSWERED);
        server.press(b"jjkk");
        server.pass(ANSWERED);
        let asked = server.asked.drain(..).map(|r| r.params["sections"].clone());
        assert_eq!(asked.collect::<Vec<_>>(), [sections]);
    }
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_lost_answer_is_no_empty_list() {
    for (number, tab) in [b"2", b"3", b"4", b"5", b"6", b"7"]
        .into_iter()
        .zip(&TreasuryTab::ALL[1..])
    {
        let mut server = at_the_sample();
        let (_, empty) = tab.words();
        server.refusal = Some("You're doing that too fast.");
        desk(&mut server, number);
        shows(&mut server, &["too fast. Press r to ask again."]);
        hides(&mut server, &[empty]);
        server.refusal = None;
        for list in [
            "accounts",
            "approvals",
            "holds",
            "obligations",
            "contracts",
            "lots",
        ] {
            finance(&mut server)[list]["rows"] = json!([]);
        }
        server.press(b"r");
        server.pass(ANSWERED);
        shows(&mut server, &[empty]);
    }
}

#[test]
fn a_list_that_was_cut_says_how_many_are_not_shown() {
    let mut server = at_the_sample();
    let list = &mut finance(&mut server)["approvals"];
    list["total"] = json!(5);
    list["truncated"] = json!(true);
    desk(&mut server, b"3");
    shows(&mut server, &["4 more not shown."]);
}

/// A time on the screen that no hint tells of asks once when it has passed.
#[test]
fn a_time_that_passed_is_asked_about_once() {
    let mut server = at_the_sample();
    row(&mut server, "approvals", |_| true)["expires_utc"] = json!(292_865 + 100);
    desk(&mut server, b"3");
    server.app.set_clock(|| 292_865 + 159);
    server.pass(ANSWERED);
    assert_eq!(server.asked.len(), 0);
    server.app.set_clock(|| 292_865 + 161);
    server.pass(ANSWERED * 3);
    assert_eq!(server.asked.len(), 1);
}

// ---- the Co-op and the license ----

#[test]
fn the_charter_says_why_its_acts_are_off() {
    let mut server = at_the_sample();
    let coop = finance(&mut server)["coop"].clone();
    desk(&mut server, b"1");
    let ship = format!(
        "{} ({}) — in force",
        text(&coop, "hull_name"),
        text(&coop, "mark")
    );
    let gap = format!("You still have to save {}.", text(&coop, "buyout_gap_text"));
    shows(&mut server, &[&ship, &gap, "Buy Her Out (off)"]);
    go_to(&mut server, "Buy Her Out");
    let why = format!("Buy Her Out: {}", text(&coop, "buy_out_blocked_text"));
    shows(&mut server, &[&why]);
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn the_buyout_asks_twice_asks_anew_for_another_price_and_goes_out_once() {
    let mut server = at_the_sample();
    let coop = &mut finance(&mut server)["coop"];
    coop["can_buy_out"] = json!(true);
    let price = text(coop, "buyout_text");
    desk(&mut server, b"1");
    go_to(&mut server, "Buy Her Out");
    server.press(b"\r");
    let asks = format!("Press Enter again to pay {price} and take the ship's title (+coop/buyout)");
    shows(&mut server, &[&asks]);
    finance(&mut server)["coop"]["buyout_text"] = json!("7.00cr");
    change(&mut server, "port.finance/coop");
    // The figures are not those of the first press.
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    shows(&mut server, &["to pay 7.00cr and take the ship's title"]);
    server.press(b"\r\r\r");
    assert_eq!(server.commands, ["+coop/buyout"]);
    shows(&mut server, &["Sent, waiting for the game."]);
}

#[test]
fn a_first_press_runs_out_after_eight_seconds() {
    let mut server = at_the_sample();
    finance(&mut server)["coop"]["can_buy_out"] = json!(true);
    desk(&mut server, b"1");
    go_to(&mut server, "Buy Her Out");
    server.press(b"\r");
    let asks = "Press Enter again to pay";
    server.app.set_clock(|| 292_872);
    server.pass(ANSWERED);
    shows(&mut server, &[asks]);
    // No key is pressed, and it leaves the screen.
    server.app.set_clock(|| 292_873);
    server.pass(ANSWERED);
    hides(&mut server, &[asks]);
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    server.press(b"\r");
    assert_eq!(server.commands, ["+coop/buyout"]);
}

#[test]
fn an_older_failure_or_another_tab_is_no_answer_to_a_payment() {
    let mut server = at_the_sample();
    finance(&mut server)["coop"]["can_buy_out"] = json!(true);
    desk(&mut server, b"1");
    go_to(&mut server, "Buy Her Out");
    server.refusal = Some("Busy.");
    server.press(b"r");
    server.pass(ANSWERED);
    server.press(b"\r\r\r\r2");
    assert_eq!(server.commands, ["+coop/buyout"]);
    server.pass(ANSWERED);
    server.press(b"1");
    go_to(&mut server, "Buy Her Out");
    server.press(b"\r\r");
    assert_eq!(server.commands, ["+coop/buyout"]);
    // The read that belongs to it fails too. Nobody waits any more.
    server.pass(ANSWERED);
    server.press(b"\r\r");
    assert_eq!(server.commands, ["+coop/buyout"; 2]);
}

#[test]
fn handing_her_back_names_what_is_given_up_and_is_off_where_nobody_can_read_it() {
    let mut server = at_the_sample();
    let coop = &mut finance(&mut server)["coop"];
    coop["can_release"] = json!(true);
    let left = coop["release_forfeits"].clone();
    desk(&mut server, b"1");
    go_to(&mut server, "Hand Her Back");
    let stores = format!(
        "with {} t of reaction mass and {} crew-days of stores",
        left["reaction_mass_t"], left["crew_days"]
    );
    shows(
        &mut server,
        &[&format!(
            "Enter: Give up the {}, {stores}",
            "Passenger Moth"
        )],
    );
    finance(&mut server)["coop"]["release_forfeits"]["crew_days"] = Value::Null;
    change(&mut server, "port.finance/coop");
    shows(
        &mut server,
        &["Hand Her Back: The server did not say all of its terms."],
    );
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_charter_is_called_what_it_is() {
    for (changes, words) in [
        (json!({ "in_force": false }), " — not in force"),
        (json!({ "in_force": null }), " — unknown"),
        (
            json!({ "status": "graduated", "title_is_own": true }),
            "and the ship is yours",
        ),
        (
            json!({ "record_unreadable": true }),
            "Your charter cannot be read.",
        ),
    ] {
        let mut server = at_the_sample();
        for (key, value) in changes.as_object().unwrap() {
            finance(&mut server)["coop"][key] = value.clone();
        }
        desk(&mut server, b"1");
        shows(&mut server, &[words]);
    }
    let mut server = at_the_sample();
    finance(&mut server)["coop"] = Value::Null;
    desk(&mut server, b"1");
    shows(&mut server, &["You hold no charter."]);
}

#[test]
fn a_term_of_the_license_is_bought_at_the_servers_price() {
    let mut server = at_the_sample();
    let license = server.frames[OPERATIONS_FEED]["license"].clone();
    desk(&mut server, b"1");
    go_to(&mut server, "Extend License");
    server.press(b"\r");
    let pays = format!(
        "Pay {} for {} IC days of the prospecting license",
        text(&license, "fee_text"),
        license["term_ic_days"]
    );
    shows(&mut server, &[&pays]);
    assert_eq!(server.commands, [""; 0], "the price is on the screen");
    server.press(b"\r");
    assert_eq!(server.commands, ["+license/buy go"]);
}

// ---- the treasury ----

#[test]
fn an_approver_sees_the_amount_and_the_payee_and_signs_on_the_second_press() {
    let mut server = at_the_sample();
    let request = row(&mut server, "approvals", |r| r["can_approve"] == true).clone();
    let (account, payee) = (&request["accounts"][0], &request["payees"][0]);
    desk(&mut server, b"3");
    go_to(&mut server, "Approve");
    let what = format!(
        "{} from account #{} to {}",
        text(account, "amount_text"),
        account["id"],
        text(payee, "name")
    );
    let is_to_pay = format!(
        "Account #{} is to pay {}: {} of {} signatures.",
        account["id"],
        text(account, "amount_text"),
        account["approved_count"],
        account["needed_count"]
    );
    shows(
        &mut server,
        &[&format!("Enter: Sign for {what}"), &is_to_pay],
    );
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    server.press(b"\r");
    assert_eq!(
        server.commands,
        [format!("@econ/approve #{}", request["id"])]
    );
}

#[test]
fn nobody_signs_for_what_was_not_kept() {
    let mut server = at_the_sample();
    let request = row(&mut server, "approvals", |_| true);
    request["accounts"][0]["amount_text"] = Value::Null;
    request["payees"] = json!([{ "kind": "account", "id": null, "name": null }]);
    desk(&mut server, b"3");
    go_to(&mut server, "Approve");
    shows(
        &mut server,
        &[
            "Approve (off)",
            "an amount that was not kept",
            "Who is paid: an account that you may not look at",
            "The server did not say all of its terms.",
        ],
    );
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_hold_is_released_with_its_amount_and_an_escrow_has_no_act() {
    let mut server = at_the_sample();
    let hold = row(&mut server, "holds", |r| r["can_release"] == true).clone();
    let mut escrow = hold.clone();
    escrow["purpose"] = json!("contract");
    escrow["contract_id"] = json!(14);
    only(&mut server, "holds", escrow);
    desk(&mut server, b"4");
    shows(
        &mut server,
        &["It is the escrow of contract #14, which alone pays it out or gives it back."],
    );
    hides(&mut server, &["Release", "Take It"]);
    only(&mut server, "holds", hold.clone());
    change(&mut server, "port.finance/holds");
    go_to(&mut server, "Release");
    let gives = format!(
        "Give {} back to account #{}",
        text(&hold, "amount_text"),
        hold["account_id"]
    );
    shows(&mut server, &[&gives]);
    server.press(b"\r\r");
    assert_eq!(server.commands, [format!("@hold/release #{}", hold["id"])]);
}

#[test]
fn a_hold_for_the_player_is_taken_whole_into_an_account_of_their_own() {
    let mut server = at_the_sample();
    let own = row(&mut server, "accounts", |r| r["is_personal"] == true)["id"].clone();
    let mut hold = row(&mut server, "holds", |_| true).clone();
    for (key, value) in [
        ("role", json!("payee")),
        ("account_id", Value::Null),
        ("can_capture", json!(true)),
    ] {
        hold[key] = value;
    }
    only(&mut server, "holds", hold.clone());
    desk(&mut server, b"4");
    go_to(&mut server, &format!("Take It into #{own}"));
    shows(
        &mut server,
        &[&format!(
            "Take {} into account #{own}",
            text(&hold, "amount_text")
        )],
    );
    server.press(b"\r\r");
    let takes = format!(
        "@hold/capture #{}=#{own} {}",
        hold["id"], hold["amount_minor"]
    );
    assert_eq!(server.commands, [takes]);
}

#[test]
fn the_acts_on_a_debt_are_for_the_one_who_is_owed() {
    let mut server = at_the_sample();
    let mut debt = row(&mut server, "obligations", |r| r["role"] == "debtor").clone();
    desk(&mut server, b"5");
    hides(&mut server, &["Forgive"]);
    debt["role"] = json!("creditor");
    debt["can_cancel"] = json!(true);
    only(&mut server, "obligations", debt.clone());
    change(&mut server, "port.finance/obligations");
    go_to(&mut server, "Forgive");
    shows(
        &mut server,
        &[
            "Advance (off)",
            &format!("Forgive the debt of {}", text(&debt, "amount_text")),
        ],
    );
    server.press(b"\r\r");
    assert_eq!(
        server.commands,
        [format!("@obligation/cancel #{}", debt["id"])]
    );
}

#[test]
fn a_contract_names_what_it_costs_and_its_first_condition_is_attested() {
    let mut server = at_the_sample();
    let mut offered = row(&mut server, "contracts", |r| r["can_accept"] == true).clone();
    let id = offered["id"].clone();
    only(&mut server, "contracts", offered.clone());
    desk(&mut server, b"6");
    go_to(&mut server, "Accept");
    let puts = format!(
        "Accept contract #{id} for yourself and put in {}",
        text(&offered, "you_pay_text")
    );
    let gets = format!("you get {}.", text(&offered["outcomes"][0], "you_get_text"));
    shows(&mut server, &[&puts, &gets]);
    assert_eq!(offered["conditions"][0]["number"], 0);
    offered["conditions"][0]["can_attest"] = json!(true);
    offered["you_pay_text"] = Value::Null;
    only(&mut server, "contracts", offered);
    change(&mut server, "port.finance/contracts");
    // The terms of a draft may not add up.
    shows(&mut server, &["Accept (off)"]);
    go_to(&mut server, "Attest 0");
    server.press(b"\r\r");
    assert_eq!(server.commands, [format!("@contract/attest #{id}=0")]);
}

#[test]
fn a_contract_is_accepted_for_the_party_that_the_press_names() {
    let mut server = at_the_sample();
    let mut offered = row(&mut server, "contracts", |r| r["can_accept"] == true).clone();
    let (id, own) = (offered["id"].clone(), text(&offered, "accept_as"));
    only(&mut server, "contracts", offered.clone());
    desk(&mut server, b"6");
    go_to(&mut server, "Accept");
    server.press(b"\r");
    // Their own side is done, and the row is of the organization that they speak for too.
    offered["is_personal"] = json!(false);
    offered["organization_name"] = json!("Blue Line");
    offered["accept_as"] = json!("org:5");
    only(&mut server, "contracts", offered.clone());
    change(&mut server, "port.finance/contracts");
    server.press(b"\r");
    assert!(server.commands.is_empty());
    shows(
        &mut server,
        &[&format!("Accept contract #{id} for Blue Line and put in")],
    );
    server.press(b"\r");
    assert_eq!(
        server.commands,
        [format!("@contract/accept #{id} as=org:5")]
    );
    for (key, unsaid) in [
        ("accept_as", Value::Null),
        ("organization_name", Value::Null),
    ] {
        let mut row = offered.clone();
        row[key] = unsaid;
        only(&mut server, "contracts", row);
        change(&mut server, "port.finance/contracts");
        shows(&mut server, &["Accept (off)"]);
    }
    offered["is_personal"] = json!(true);
    offered["accept_as"] = json!(own);
    only(&mut server, "contracts", offered);
    change(&mut server, "port.finance/contracts");
    go_to(&mut server, "Accept");
    server.press(b"\r\r");
    assert_eq!(
        server.commands.last(),
        Some(&format!("@contract/accept #{id} as={own}"))
    );
}

#[test]
fn a_contract_has_only_the_acts_of_its_state() {
    let mut server = at_the_sample();
    let mut live = row(&mut server, "contracts", |r| r["state"] == "active").clone();
    only(&mut server, "contracts", live.clone());
    desk(&mut server, b"6");
    shows(&mut server, &["Dispute"]);
    hides(&mut server, &["Accept", "Agree to"]);
    for (key, value) in [
        ("state", json!("disputed")),
        ("can_dispute", json!(false)),
        ("can_agree", json!(true)),
    ] {
        live[key] = value;
    }
    only(&mut server, "contracts", live);
    change(&mut server, "port.finance/contracts");
    shows(&mut server, &["Agree to Settle", "Agree to Refund"]);
    hides(&mut server, &["Dispute"]);
}

#[test]
fn a_payment_is_typed_in_the_input_box_and_only_for_an_account_that_the_player_may_use() {
    let mut server = at_the_sample();
    let other = row(&mut server, "accounts", |r| r["may_spend"] == false).clone();
    let own = row(&mut server, "accounts", |r| r["may_spend"] == true).clone();
    only(&mut server, "accounts", other);
    desk(&mut server, b"2");
    shows(&mut server, &["You may not pay from it."]);
    hides(&mut server, &["Pay From"]);
    only(&mut server, "accounts", own.clone());
    change(&mut server, "port.finance/accounts");
    go_to(&mut server, "Pay From");
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    shows(&mut server, &[&format!("@econ/pay #{}=#", own["id"])]);
}

// ---- the lots ----

#[test]
fn a_lot_is_merged_with_those_that_are_alike_and_dissolved() {
    let mut server = at_the_sample();
    let lots = finance(&mut server)["lots"]["rows"].clone();
    let (one, two) = (text(&lots[0], "lot"), text(&lots[1], "lot"));
    desk(&mut server, b"7");
    go_to(&mut server, "Merge with 1 Alike");
    server.press(b"\r\r");
    assert_eq!(server.commands, [format!("@inv/merge {one},{two}")]);
    server.pass(ANSWERED);
    go_to(&mut server, "Dissolve");
    let what = format!(
        "Turn {} × {}, grade {} into a mere quantity",
        lots[0]["quantity"],
        text(&lots[0], "good_label"),
        lots[0]["grade"]
    );
    shows(&mut server, &[&what]);
    server.press(b"\r\r");
    assert_eq!(
        server.commands.last(),
        Some(&format!("@inv/dissolve {one}"))
    );
    server.pass(ANSWERED);
    server.press(b"kkk");
    go_to(&mut server, "Split");
    server.press(b"\r");
    shows(&mut server, &[&format!("@inv/split {one}=")]);
}

#[test]
fn a_lot_that_a_listing_holds_says_why() {
    let mut server = at_the_sample();
    let mut held = row(&mut server, "lots", |r| r["is_listed"] == true).clone();
    only(&mut server, "lots", held.clone());
    desk(&mut server, b"7");
    go_to(&mut server, "Dissolve");
    let why = format!("Dissolve: {}", text(&held, "dissolve_blocked_text"));
    shows(&mut server, &["A listing that sells it holds it.", &why]);
    held.as_object_mut().unwrap().remove("is_listed");
    only(&mut server, "lots", held);
    change(&mut server, "port.finance/lots");
    shows(&mut server, &["Whether a listing holds it is unknown."]);
}

/// The desk keeps the game's answer, and takes nothing from it.
#[test]
fn an_answer_shows_in_the_desk() {
    let mut server = at_the_sample();
    desk(&mut server, b"3");
    server.deliver(&OutputEvent::Sys(RichText::plain(
        "Request #0 is approved.",
    )));
    shows(&mut server, &["Request #0 is approved."]);
}

#[test]
fn a_time_of_the_game_goes_by_the_rate_that_the_server_says() {
    let header = |rate: Value| json!({ "now_ic": 0, "now_utc": 0, "ic_rate": rate });
    assert_eq!(Clock::new(&header(Value::Null), 10).ic, Some(240));
    assert_eq!(Clock::new(&header(json!(48)), 10).ic, Some(480));

    let mut server = at_the_sample();
    let frame = finance(&mut server);
    frame["ic_rate"] = json!(48);
    frame["now_utc"] = json!(292_865);
    let ends = frame["now_ic"].as_i64().unwrap() + 100 * 48;
    let approval = row(&mut server, "approvals", |_| true);
    approval["expires_utc"] = Value::Null;
    approval["expires_ic"] = json!(ends);
    desk(&mut server, b"3");
    server.app.set_clock(|| 292_865 + 159);
    server.pass(ANSWERED);
    assert_eq!(server.asked.len(), 0);
    server.app.set_clock(|| 292_865 + 161);
    server.pass(ANSWERED * 3);
    assert_eq!(server.asked.len(), 1);
}
