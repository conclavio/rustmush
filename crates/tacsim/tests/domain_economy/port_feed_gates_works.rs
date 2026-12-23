//! **The works and the yard in `port.industry`, held to `+works` and `+yard`** (doc 53 unit CL.23): the
//! rows of the gate tables (`support/gate_table.rs`), and whom a change of an order is told to. The
//! stories of `in3_order_contract`, `pl5_escrow` and `yard_in9` ask the same tables at the turns of
//! an order's life.
//!
//! **Seeds**: the players' money and places, and the grant over the Co-op.

use std::collections::BTreeMap;

use mush_core::{GOD, ObjId};
use serde_json::{Value, json};

use crate::driving_rig::{Rig, cid, pilot, port_map, run, station_room, stocked, teleport};
use crate::gate_table::{self, FACILITY, ORDER, RECIPE, agree, offers};
use crate::pl5_escrow::{booked, buyer, fires_until};

const STICKNEY: &str = "stickney_port";

/// `who`'s `port.industry` with only `section` in it.
fn industry(tw: &mut mush_testkit::TestWorld, who: ObjId, section: &str, mut args: Value) -> Value {
    args["sections"] = json!([section]);
    let feed = tacsim::port_industry_feed::PORT_INDUSTRY_FEED;
    crate::support::pull_feed(tw, who, feed, args)[section].clone()
}

/// Order `id` in `who`'s feed, closed or not, with every gate held to its command.
pub(crate) fn order_agrees(rig: &mut Rig, who: ObjId, id: u64) -> Value {
    let read = |tw: &mut mush_testkit::TestWorld| {
        let list = industry(tw, who, "orders", json!({ "include_closed": true }));
        let rows = list["rows"].as_array().expect("the orders");
        let row = rows.iter().find(|row| row["id"] == id).cloned();
        row.unwrap_or_else(|| panic!("no order {id}: {list}"))
    };
    let verb = read(&mut rig.tw)["front"].as_str().map(|f| format!("+{f}"));
    let verb = verb.expect("a front");
    agree(&mut rig.tw, who, &ORDER, &[("verb", &verb)], read).0
}

/// The line of `good` in an order's bill.
pub(crate) fn line_of<'a>(order: &'a Value, good: &str) -> &'a Value {
    let bill = order["bill"].as_array().expect("the bill");
    let line = bill.iter().find(|line| line["good"] == good);
    line.unwrap_or_else(|| panic!("no {good} in {order}"))
}

/// The row of `recipe` at `front`, for an order of `quantity` runs, with its gates held to `+yard/fund`.
pub(crate) fn recipe_agrees(
    rig: &mut Rig,
    who: ObjId,
    front: &str,
    recipe: &str,
    quantity: u32,
) -> Value {
    let asked = json!({ "recipe": recipe, "quantity": quantity });
    let read = |tw: &mut mush_testkit::TestWorld| {
        let menu = industry(tw, who, "recipes", asked.clone());
        assert_eq!(menu[front]["total"], 1, "{recipe} alone: {menu}");
        menu[front]["rows"][0].clone()
    };
    agree(&mut rig.tw, who, &RECIPE, &[], read).0
}

/// Hold the clients' sample of one recipe with its quote, and its price for an organization.
pub(crate) fn recipe_sample(rig: &mut Rig, who: ObjId, recipe: &str) {
    let feed = tacsim::port_industry_feed::PORT_INDUSTRY_FEED;
    let asked = json!({ "sections": ["recipes"], "recipe": recipe, "quantity": 1 });
    let frame = crate::support::pull_feed(&mut rig.tw, who, feed, asked);
    let shown = [
        "/recipes/yard/rows/0/quote/bill",
        "/recipes/yard/rows/0/fund/organizations/rows",
    ];
    crate::port_feed_gates_bay::port_sample::hold_sample(
        "port_industry_recipe.json",
        &frame,
        &shown,
    )
    .expect("the sample");
}

/// **B-531: the quote of an order is for the whole order**, by the one function that `/quote` prints
/// from. The days and the fee are rounded once, so ten runs are not ten times one; and what the
/// command refuses, the feed refuses with the same words.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_quote_is_for_the_whole_order() {
    let mut rig = stocked();
    let (who, _) = buyer(&mut rig, "Quill", 1);
    let one = recipe_agrees(&mut rig, who, "works", "metals", 1)["quote"].clone();
    let ten = recipe_agrees(&mut rig, who, "works", "metals", 10)["quote"].clone();
    let units = |quote: &Value| quote["work_units"].as_u64().expect("work units");
    assert_eq!(units(&ten), 10 * units(&one));
    for rounded in ["ic_days", "fee_minor"] {
        let of = |quote: &Value| quote[rounded].as_u64().expect("a number");
        assert!(of(&one) > 0, "{one}");
        assert!(of(&ten) < 10 * of(&one), "{rounded}: {one} {ten}");
    }
    assert_eq!(ten["booking_fee_minor"], one["booking_fee_minor"]);
    for quote in [&one, &ten] {
        let said = run(
            &mut rig.tw,
            who,
            &format!("+works/quote metals {}", quote["quantity"]),
        );
        let bill = quote["bill"].as_array().expect("the bill").iter();
        let bill: Vec<String> = bill
            .map(|line| {
                format!(
                    "{} {}",
                    line["units"],
                    line["good"].as_str().expect("a good")
                )
            })
            .collect();
        for told in [
            format!("bill {}", bill.join(", ")),
            format!("{} IC days ({} work units)", quote["ic_days"], units(quote)),
            format!("fee {}", quote["fee_text"].as_str().expect("a fee")),
            format!(
                "booking fee {}",
                quote["booking_fee_text"].as_str().expect("a fee")
            ),
        ] {
            assert!(said.contains(&told), "{told}: {said}");
        }
    }
    for (front, recipe, quantity) in [
        ("works", "metals", 0),
        ("works", "metals", 101),
        ("yard", "dray", 2),
    ] {
        let row = recipe_agrees(&mut rig, who, front, recipe, quantity);
        assert_eq!(row["quote"], Value::Null);
        let line = format!("+{front}/quote {recipe} {quantity}");
        let said = run(&mut rig.tw, who, &line);
        assert_eq!(row["quote_blocked_text"], said.trim(), "{line}");
    }
    // The whole menu quotes nothing, and has no parameter to answer to.
    let menu = industry(&mut rig.tw, who, "recipes", json!({}));
    let rows = menu["works"]["rows"].as_array().expect("the menu");
    assert!(rows.len() > 1);
    for row in rows {
        for asked in ["quote", "quote_blocked_text", "fund"] {
            assert_eq!(row[asked], Value::Null, "{row}");
        }
    }
}

/// **A buyer who is short of credit is told that**, and not that nobody sells the good.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_buyer_short_of_credit_is_told_so() {
    let mut rig = stocked();
    crate::in10_pools::settle(&mut rig, 40);
    let poor = pilot(&mut rig, "Poor", 2);
    let line = format!("@account/open #{}={}", poor.0, tacsim::CREDIT);
    let _ = run(&mut rig.tw, GOD, &line);
    let account = tacsim::port::credit::own_account(rig.tw.world(), poor).expect("an account");
    let mint = port_map(&rig.tw, "ceres_port")
        .treasury
        .expect("a treasury");
    // The booking fee and a little more.
    let line = format!("@econ/mint {mint}={} 85000", account.id.0);
    let _ = run(&mut rig.tw, GOD, &line);
    let exchange = station_room(&rig.tw, STICKNEY, "room.p08_exchange");
    teleport(&mut rig.tw, poor, exchange);
    let id = booked(&run(&mut rig.tw, poor, "+works/order fittings"));
    crate::in10_pools::settle(&mut rig, 2);
    let seen = order_agrees(&mut rig, poor, id);
    assert_eq!(seen["can_buy"], false, "{seen}");
    for good in ["structural_alloys", "carbon_ore"] {
        let line = line_of(&seen, good);
        let why = line["buy_blocked_text"].as_str().expect("a reason");
        assert!(why.contains("enough available credit"), "{why}");
        assert_eq!(line["next_purchase"], Value::Null, "{line}");
    }
}

/// **A change of an order is told to those who read its row** (doc 53c §4): the one who booked it and
/// one who acts for the organization that it is for, and nobody else, not even staff. It is told
/// what no write of the contract says too: that bought goods have come, and that the work has begun.
/// Nothing is told of what was refused, or while the work goes on.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_change_of_an_order_is_told_to_those_who_read_it() {
    let mut rig = stocked();
    crate::in10_pools::settle(&mut rig, 40);
    let (captain, _) = buyer(&mut rig, "Quill", 1);
    let (mate, _) = buyer(&mut rig, "Rook", 2);
    let (stranger, _) = buyer(&mut rig, "Sable", 3);
    let coop = port_map(&rig.tw, "ceres_port").orgs[&cid("coop")].org;
    for who in [captain, mate] {
        let line = format!("@org/grant #{}=#{coop} economy.account.post", who.0);
        let _ = run(&mut rig.tw, GOD, &line);
    }
    let hints = |rig: &mut Rig| gate_table::hints(&mut rig.tw, "port.industry/orders");
    assert!(hints(&mut rig).contains_key(&stranger));
    assert_eq!(hints(&mut rig), BTreeMap::new());

    let said = run(
        &mut rig.tw,
        captain,
        &format!("+works/order fittings=org:{coop}"),
    );
    let id = booked(&said);
    let told = |rig: &mut Rig, what: &str| {
        let told: Vec<ObjId> = hints(rig).into_keys().collect();
        let mut readers = vec![captain, mate];
        readers.sort_unstable();
        assert_eq!(told, readers, "{what}");
    };
    told(&mut rig, "booked");
    crate::in10_pools::settle(&mut rig, 2);
    told(&mut rig, "the draft has landed");

    let refused = run(&mut rig.tw, mate, &format!("+works/buy {id}"));
    assert!(refused.contains("no such order"), "{refused}");
    assert_eq!(hints(&mut rig), BTreeMap::new());

    // What the escrow is short of, as the feed says it.
    let short = |rig: &mut Rig| -> Vec<Value> {
        let seen = order_agrees(rig, captain, id);
        let bill = seen["bill"].as_array().expect("the bill");
        bill.iter().map(|line| line["shortfall"].clone()).collect()
    };
    let before = short(&mut rig);
    let said = run(&mut rig.tw, captain, &format!("+works/buy {id}"));
    assert!(said.contains("You buy 5 structural_alloys"), "{said}");
    assert!(fires_until(&mut rig, 200, |rig| short(rig) != before));
    crate::in10_pools::settle(&mut rig, 1);
    told(&mut rig, "the bought alloys have come");

    let running = |rig: &mut Rig| order_agrees(rig, captain, id)["phase"] == "running";
    let started = fires_until(&mut rig, 400, |rig| {
        let _ = run(&mut rig.tw, captain, &format!("+works/buy {id}"));
        running(rig)
    });
    assert!(started, "{}", run(&mut rig.tw, captain, "+works"));
    crate::in10_pools::settle(&mut rig, 1);
    told(&mut rig, "the work has begun");
    crate::in10_pools::settle(&mut rig, 5);
    assert!(running(&mut rig));
    assert_eq!(hints(&mut rig), BTreeMap::new(), "the work goes on");
}

/// The gates in the clients' samples of the works, the yard and their orders are all in the tables
/// (doc 53c §3).
#[test]
fn every_gate_of_a_works_sample_is_in_the_tables() {
    let samples =
        std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("../../web/src/lib/fixtures/port");
    let mut shown = [0; 3];
    for file in std::fs::read_dir(samples).expect("the samples") {
        let file = file.expect("a sample");
        let text = std::fs::read_to_string(file.path()).expect("the sample");
        let sample: Value = serde_json::from_str(&text).expect("json");
        if sample["schema"]["id"] != "port.industry" {
            continue;
        }
        let rows = |list: &Value| list["rows"].as_array().cloned().unwrap_or_default();
        for front in ["works", "yard"] {
            let facility = &sample["facilities"][front];
            if facility.is_object() {
                shown[0] += offers(&FACILITY, facility, &[]).len();
            }
            for recipe in rows(&sample["recipes"][front]) {
                shown[1] += offers(&RECIPE, &recipe, &[]).len();
            }
        }
        for order in rows(&sample["orders"]) {
            shown[2] += offers(&ORDER, &order, &[]).len();
        }
    }
    assert!(shown.iter().all(|gates| *gates > 0), "{shown:?}");
}
