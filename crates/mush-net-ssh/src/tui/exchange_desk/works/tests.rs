//! The Works tab of the Exchange desk (doc 53 unit CL.36): its words against the file that all three
//! clients read, and its keys against the recorded server.

#![cfg(test)]

use serde_json::json;

use super::super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::*;

/// The drawer on its Works tab, and from there the first of its rows.
const WORKS: &[u8] = b"\x14\t\r";

/// A line and its act as the file has them. The terminal takes two presses for every act, so it does not
/// say which of them the others take on one.
pub fn words(line: &BayLine) -> Vec<String> {
    let act = line.act.as_ref().map(|act| {
        let does = format!("{} -> {}", act.names, act.command);
        match &act.gate {
            Gate::Open => format!("  {does}"),
            Gate::Shut(why) => format!("  off: {does}: {why}"),
            Gate::NotOffered => panic!("{does} is not for the player"),
        }
    });
    std::iter::once(line.text.clone()).chain(act).collect()
}

/// Every case of `desk` in the file of words, as `desk_of` makes it from the whole answer.
pub fn says_the_same(desk: &str, desk_of: impl Fn(&Value, &Value) -> Vec<Group>) {
    says_the_same_in("works_desk_words.json", desk, desk_of);
}

/// The same for another file of words.
pub fn says_the_same_in(file: &str, desk: &str, desk_of: impl Fn(&Value, &Value) -> Vec<Group>) {
    let file = sample(&format!("../{file}"));
    let cases = file["cases"].as_array().unwrap().iter();
    let cases: Vec<_> = cases.filter(|case| case["desk"] == desk).collect();
    assert!(!cases.is_empty(), "{desk}");
    for case in cases {
        let frame = match case["sample"].as_str() {
            Some(name) => sample(name),
            None => case["frame"].clone(),
        };
        let groups = desk_of(&frame, case).into_iter();
        let said: Vec<String> = groups
            .flat_map(|(title, lines)| {
                let lines: Vec<_> = lines.iter().flat_map(words).collect();
                std::iter::once(format!("== {title}")).chain(lines)
            })
            .collect();
        let expected: Vec<String> = serde_json::from_value(case["words"].clone()).unwrap();
        let expected: Vec<String> = expected
            .iter()
            .map(|line| line.replace(" (one press)", ""))
            .collect();
        assert_eq!(said, expected, "{}", case["name"]);
    }
}

#[test]
fn the_desk_says_the_same_as_the_other_clients() {
    says_the_same("fronts", |frame, _| {
        vec![fronts_desk(&frame["facilities"], frame)]
    });
    says_the_same("orders", |frame, _| orders_desk(&frame["orders"]));
    says_the_same("quote", |frame, case| {
        let made = FRONTS.into_iter().find_map(|front| {
            let rows = list_of(&frame["recipes"][front])?;
            Some((rows.first()?, front))
        });
        let (row, front) = made.unzip();
        let front = front.unwrap_or("works");
        let whose = case["organization"].as_str().unwrap_or("");
        vec![quote_desk(row, front, &frame["facilities"][front], whose)]
    });
}

fn first_order(server: &mut RecordedServer) -> &mut Value {
    &mut server.frames.get_mut(INDUSTRY_FEED).unwrap()["orders"]["rows"][0]
}

fn open(change: impl FnOnce(&mut RecordedServer)) -> RecordedServer {
    let mut server = RecordedServer::new();
    server
        .named
        .insert("recipe", sample("port_industry_recipe.json"));
    change(&mut server);
    server.press(WORKS);
    server.pass(ANSWERED);
    server.commands.clear();
    server
}

fn shows(server: &mut RecordedServer, texts: &[&str]) {
    let screen = server.screen();
    for text in texts {
        assert!(screen.contains(text), "{text:?} is not on\n{screen}");
    }
}

#[test]
fn the_works_tab_opens_the_desk_and_asks_for_its_sections_once() {
    let mut server = open(|_| {});
    let asked = server.asked.iter().filter(|r| r.feed == INDUSTRY_FEED);
    let asked: Vec<_> = asked.map(|r| r.params.clone()).collect();
    assert_eq!(
        asked,
        [
            json!({ "include_closed": true, "sections": ["orders"] }),
            json!({ "sections": ["facilities", "recipes"] }),
        ]
    );
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &[
            "The works: Yard Maintenance Spine, 2 of 2 slots free, booking fee 847.00cr.",
            "Order 169: fittings x1 at the works",
        ],
    );
}

/// The done test of CL.36: what the bill costs stands on the screen before the press, and it goes out once.
#[test]
fn a_bill_names_the_seller_and_the_price_before_it_is_paid() {
    let mut server = open(|server| {
        first_order(server)["bill"][1]["next_purchase"]["offer"] = json!("open");
    });
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &[
            "carbon ore, run-of-mine: 0 of 1 delivered. Next: 1 from Stickney Yards for 60.00cr",
            "Press Enter again to buy 1 of carbon ore, run-of-mine from Stickney Yards for 60.00cr",
        ],
    );
    server.press(b"\r\r\r");
    assert_eq!(server.commands, ["+works/buy 169=carbon_ore"]);
    server.pass(ANSWERED);
    server.press(b"\r");
    shows(&mut server, &["Press Enter again to buy 1 of"]);
}

#[test]
fn a_price_that_has_changed_under_the_first_press_asks_anew() {
    let mut server = open(|server| {
        first_order(server)["bill"][1]["next_purchase"]["offer"] = json!("open");
    });
    server.press(b"\r");
    let next = &mut first_order(&mut server)["bill"][1]["next_purchase"];
    next["total_minor"] = json!(9_000);
    next["total_text"] = json!("90.00cr");
    server.change(&["port.industry/orders"]);
    server.pass(ANSWERED);
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &["Press Enter again to buy 1 of", "for 90.00cr"],
    );
}

/// B-531: three units are one order, with the fee and the days that the order then takes.
#[test]
fn a_recipe_shows_what_so_many_runs_take_and_books_them() {
    let mut server = open(|server| {
        let frame = server.frames.get_mut(INDUSTRY_FEED).unwrap();
        frame["orders"] = json!({ "rows": [], "total": 0, "truncated": false });
        let recipes = &mut frame["recipes"];
        let rows = recipes["works"]["rows"].as_array_mut().unwrap();
        rows.retain(|row| row["recipe"] == "fittings");
        recipes["yard"] = Value::Null;
        let answer = server.named.get_mut("recipe").unwrap();
        let mut row = answer["recipes"]["yard"]["rows"][0].take();
        row["recipe"] = json!("fittings");
        row["fund"] = Value::Null;
        row["quote"]["quantity"] = json!(3);
        row["quote"]["ic_days"] = json!(1);
        row["quote"]["fee_minor"] = json!(79_400);
        row["quote"]["fee_text"] = json!("794.00cr");
        row["quote"]["booking_fee_text"] = json!("847.00cr");
        answer["recipes"] =
            json!({ "works": { "rows": [row], "total": 1, "truncated": false }, "yard": null });
    });
    let asked = |server: &mut RecordedServer| {
        let last = server.asked.last().unwrap();
        last.params.clone()
    };
    server.press(b"\r");
    server.pass(ANSWERED);
    let one = json!({ "recipe": "fittings", "quantity": 1, "sections": ["recipes"] });
    assert_eq!(asked(&mut server), one);
    // The rows below: the order, one run more, ten, and the same for an organization.
    server.press(b"jj\r");
    server.pass(ANSWERED);
    server.press(b"\r");
    server.pass(ANSWERED);
    let three = json!({ "recipe": "fittings", "quantity": 3, "sections": ["recipes"] });
    assert_eq!(asked(&mut server), three);
    server.press(b"k\r");
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &[
            "Fee 794.00cr, booking fee 847.00cr, 1 IC day",
            "Press Enter again to book fittings x3: a booking fee of 847.00cr now",
        ],
    );
    server.press(b"\r");
    assert_eq!(server.commands, ["+works/order fittings 3"]);
    // For an organization the player writes its name.
    server.pass(ANSWERED);
    server.press(b"jjjj\r");
    assert_eq!(server.app.input_text(), "+works/order fittings 3=org:");
}
