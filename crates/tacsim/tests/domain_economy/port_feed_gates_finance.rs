//! **The reader's own business on the exchange and their debts in `port.finance`, held to the
//! commands** (doc 53 unit CL.28a): every gate of those sections at the turns of a listing, a purchase,
//! a bid and a debt, who reads which row, and whom a change is told to.
//!
//! **Seeds**: money by `@econ/mint`, the lots by staff, an organization by `@org`, and a debt by staff.

use std::collections::BTreeMap;

use mush_core::{Audience, GOD, ObjId};
use mush_economy::VaultId;
use mush_inventory::LotId;
use mush_proto::OutputEvent;
use serde_json::{Value, json};
use tacsim::port_finance_feed::PORT_FINANCE_FEED;

use crate::driving_rig::{
    Rig, drain, fire, land_all, land_quietly, run, seed_lot, seed_pool, staff_hand, station_room,
    stocked, teleport,
};
use crate::ex1b_venue::{locker_vault, with_account};
use crate::in5_production::mint;

/// Every gate of these sections: its section, its act, and the command that asks the same.
const GATES: [(&str, &str, &str); 2] = [
    ("my_listings", "withdraw", "+market/withdraw {id}"),
    ("obligations", "pay", "+debts/pay {id}"),
];

const SECTIONS: [&str; 3] = ["my_listings", "my_orders", "obligations"];

fn finance(rig: &mut Rig, who: ObjId, sections: &[&str]) -> Value {
    let asked = json!({ "sections": sections });
    crate::support::pull_feed(&mut rig.tw, who, PORT_FINANCE_FEED, asked)
}

fn rows<'a>(frame: &'a Value, section: &str) -> &'a [Value] {
    let rows = frame[section]["rows"].as_array();
    rows.unwrap_or_else(|| panic!("no {section}: {frame}"))
}

/// The one row of `section`.
fn only<'a>(frame: &'a Value, section: &str) -> &'a Value {
    let [row] = rows(frame, section) else {
        panic!("not one row of {section}: {frame}");
    };
    row
}

/// What `who` reads of these sections. **Every act that the feed says no to is refused with the text
/// beside it**, and none of the refusals changes the feed.
fn agree(rig: &mut Rig, who: ObjId) -> Value {
    let shown = finance(rig, who, &SECTIONS);
    for (section, act, command) in GATES {
        for row in rows(&shown, section) {
            let can = row[format!("can_{act}")].as_bool().expect("a gate");
            let blocked = row[format!("{act}_blocked_text")].as_str();
            assert_eq!(can, blocked.is_none(), "{section} {act}: {row}");
            let Some(blocked) = blocked else {
                continue;
            };
            let command = command.replace("{id}", &row["id"].to_string());
            let events = rig.tw.run(who, &command);
            let said = rig.tw.seen_by(&events, who).join("\n");
            assert_eq!(said.trim(), blocked, "{command}");
        }
    }
    let again = finance(rig, who, &SECTIONS);
    for section in SECTIONS {
        assert_eq!(
            again[section], shown[section],
            "a refusal changed something"
        );
    }
    shown
}

/// Press the button of the gate `act` on `row`, which must be open.
fn press(rig: &mut Rig, who: ObjId, row: &Value, act: &str) -> String {
    let gate = GATES.into_iter().find(|(_, of, _)| *of == act);
    let (_, _, command) = gate.expect("a gate");
    assert_eq!(row[format!("can_{act}")], true, "{row}");
    let out = run(
        &mut rig.tw,
        who,
        &command.replace("{id}", &row["id"].to_string()),
    );
    land(rig);
    out
}

fn land(rig: &mut Rig) {
    let queued = drain(&mut rig.tw);
    land_all(rig, &queued);
}

/// Some fires, for what the houses and the market settle by themselves.
fn settle(rig: &mut Rig) {
    for _ in 0..20 {
        let (_, queued) = fire(rig);
        land_quietly(rig, &queued);
    }
}

/// The number that `panel.changed` last gave each player for each section.
#[derive(Default)]
struct Heard(BTreeMap<(ObjId, String), u64>);

impl Heard {
    /// Who is told of a change in which section of `port.finance` since the last time.
    fn news(&mut self, rig: &mut Rig) -> Vec<(ObjId, String)> {
        let now = rig.tw.world().now().saturating_add(2);
        rig.tw.set_now(now);
        let mut out = mush_core::Outbox::new();
        let engine = rig.tw.engine_mut();
        mush_core::panel_changes::send_due(&mut engine.world, &engine.registry, &mut out);
        let mut news = Vec::new();
        for (audience, event) in out.events() {
            let (Audience::Actor(who), OutputEvent::Panel { feed, data, .. }) = (audience, event)
            else {
                continue;
            };
            let revisions = data["revisions"]
                .as_object()
                .filter(|_| feed == "panel.changed");
            for (section, number) in revisions.into_iter().flatten() {
                let Some(section) = section.strip_prefix("port.finance/") else {
                    continue;
                };
                let number = number.as_u64().expect("a number");
                let key = (*who, section.to_owned());
                if self.0.insert(key.clone(), number) != Some(number) {
                    news.push(key);
                }
            }
        }
        news.sort();
        news
    }
}

/// `news` without the lockers' rent, which begins when goods come into one.
fn of_the_exchange(mut news: Vec<(ObjId, String)>) -> Vec<(ObjId, String)> {
    news.retain(|(_, section)| section != "obligations");
    news
}

fn told(news: &[(ObjId, &str)]) -> Vec<(ObjId, String)> {
    let mut news: Vec<_> = news
        .iter()
        .map(|(who, section)| (*who, (*section).to_owned()))
        .collect();
    news.sort();
    news
}

/// A player at the Exchange at Ceres with money and an open locker.
fn trader(rig: &mut Rig, name: &str, seed: i64) -> (ObjId, VaultId) {
    let who = with_account(rig, name, seed);
    mint(rig, who);
    at_the_exchange(rig, who);
    let out = run(&mut rig.tw, who, "+locker/open");
    let locker = locker_vault(rig, who).unwrap_or_else(|| panic!("a locker: {out}"));
    (who, locker)
}

fn at_the_exchange(rig: &mut Rig, who: ObjId) {
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    teleport(&mut rig.tw, who, exchange);
}

/// Two tonnes of metals in `locker` posted by `who` at 5.00cr, with `more` words.
fn post(rig: &mut Rig, who: ObjId, locker: VaultId, lot: u64, more: &str) {
    seed_lot(rig, locker, "metals", 2, LotId(lot));
    let line = format!("+market/post {} price=500{more}", LotId(lot));
    let out = run(&mut rig.tw, who, &line);
    assert!(out.contains("Listed for sale as #"), "{out}");
    land(rig);
}

/// **A gate of the feed without a row in the table fails here**: every one that the clients' sample
/// shows, wherever it stands.
#[test]
fn every_gate_of_the_sample_is_in_the_table() {
    fn gates(at: &str, v: &Value, found: &mut Vec<String>) {
        match v {
            Value::Array(items) => items.iter().for_each(|item| gates(at, item, found)),
            Value::Object(fields) => {
                for (key, v) in fields {
                    if key.starts_with("can_") || key.starts_with("may_") {
                        found.push(format!("{at} {key}"));
                    }
                    gates(at, v, found);
                }
            }
            _ => {}
        }
    }
    let sample = concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../web/src/lib/fixtures/port/port_finance.json"
    );
    let sample = std::fs::read_to_string(sample).expect("the sample");
    let sample: Value = serde_json::from_str(&sample).expect("JSON");
    let mut found = Vec::new();
    for (section, v) in sample.as_object().expect("a frame") {
        gates(section, v, &mut found);
    }
    found.sort();
    found.dedup();
    let known = GATES.map(|(section, act, _)| format!("{section} can_{act}"));
    assert_eq!(found, known);
}

/// **Every gate is the answer of its command** (doc 53c §3), from the listing to the sale; the seller
/// reads their listing from any port, and the buyer their order until its goods are in. Each change is
/// told to the one whose it is and to nobody else.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)] // one story, in order
async fn port_feed_gates_match_the_commands() {
    let mut rig = stocked();
    let mut heard = Heard::default();
    let (seller, theirs) = trader(&mut rig, "Seller", 51);
    let (buyer, locker) = trader(&mut rig, "Buyer", 52);
    let (stranger, _) = trader(&mut rig, "Stranger", 53);
    let seen = agree(&mut rig, seller);
    assert_eq!(seen["my_listings"]["total"], 0);
    assert_eq!(seen["my_listings"]["open_listing_count"], 0);
    assert_eq!(seen["my_listings"]["max_listings"], 32);
    assert_eq!(seen["my_orders"]["total"], 0);
    let _ = heard.news(&mut rig);

    // ---- (1) An ask, posted and taken down again from another port ----
    post(&mut rig, seller, theirs, 0xe281, "");
    assert_eq!(heard.news(&mut rig), told(&[(seller, "my_listings")]));
    let gallery = station_room(&rig.tw, "stickney_port", "room.p01_berth_gallery");
    teleport(&mut rig.tw, seller, gallery);
    let seen = agree(&mut rig, seller);
    let mine = only(&seen, "my_listings").clone();
    for (key, value) in [
        ("side", json!("ask")),
        ("good", json!("metals")),
        ("quantity", json!(2)),
        ("unit_price_minor", json!(500)),
        ("price_text", json!("5.00cr")),
        ("object_id", Value::Null),
        ("private_to", Value::Null),
        ("is_open", json!(true)),
        ("is_personal", json!(true)),
        ("port", json!("ceres_port")),
        ("venue", json!("ceres")),
    ] {
        assert_eq!(mine[key], value, "{key}: {mine}");
    }
    assert!(
        mine["expires_utc"].as_i64() > seen["now_utc"].as_i64(),
        "{mine}"
    );
    assert_eq!(seen["my_listings"]["open_listing_count"], 1);
    for other in [buyer, stranger, GOD] {
        let theirs = finance(&mut rig, other, &SECTIONS);
        assert_eq!(theirs["my_listings"]["total"], 0, "#{}", other.0);
    }

    // ---- (2) A buyer asks its price, and the seller takes it down ----
    let quote = format!("+market/quote {}=2", mine["id"]);
    let out = run(&mut rig.tw, buyer, &quote);
    assert!(out.contains("Quote #"), "{out}");
    assert_eq!(heard.news(&mut rig), told(&[(buyer, "my_orders")]));
    let order = only(&agree(&mut rig, buyer), "my_orders").clone();
    for (key, value) in [
        ("state", json!("open")),
        ("listing_id", mine["id"].clone()),
        ("contract_id", Value::Null),
        ("good", json!("metals")),
        ("quantity", json!(2)),
        ("unit_price_minor", json!(500)),
        ("total_minor", json!(1_000)),
        ("total_text", json!("10.00cr")),
        ("settled_utc", Value::Null),
        ("port", json!("ceres_port")),
    ] {
        assert_eq!(order[key], value, "{key}: {order}");
    }
    assert!(order["expires_utc"].is_i64(), "{order}");
    let out = press(&mut rig, seller, &mine, "withdraw");
    assert!(out.contains("Withdrew #"), "{out}");
    // Nothing can come of the quote any more, and its holder hears of that too.
    let both = told(&[(seller, "my_listings"), (buyer, "my_orders")]);
    assert_eq!(heard.news(&mut rig), both);
    assert_eq!(agree(&mut rig, seller)["my_listings"]["total"], 0);
    assert_eq!(agree(&mut rig, buyer)["my_orders"]["total"], 0);

    // ---- (3) Sold: paid for until the goods land, and then settled ----
    at_the_exchange(&mut rig, seller);
    post(&mut rig, seller, theirs, 0xe282, "");
    let mine = only(&agree(&mut rig, seller), "my_listings").clone();
    let out = run(
        &mut rig.tw,
        buyer,
        &format!("+market/quote {}=2", mine["id"]),
    );
    let order = only(&agree(&mut rig, buyer), "my_orders").clone();
    let _ = heard.news(&mut rig);
    let accept = format!("+market/accept {} to={}", order["id"], locker.0);
    let agreed = run(&mut rig.tw, buyer, &accept);
    assert!(agreed.contains("Agreed. Contract #"), "{out} {agreed}");
    assert_eq!(heard.news(&mut rig), both);
    let paid = only(&agree(&mut rig, buyer), "my_orders").clone();
    assert_eq!(paid["state"], "paid", "{paid}");
    assert!(
        paid["contract_id"].is_u64() && paid["expires_utc"].is_null(),
        "{paid}"
    );
    let seen = agree(&mut rig, seller);
    let sold = only(&seen, "my_listings");
    assert_eq!(sold["is_open"], false, "{sold}");
    let why = sold["withdraw_blocked_text"].as_str().expect("a reason");
    assert!(why.contains("is sold and on its way"), "{why}");
    assert_eq!(seen["my_listings"]["open_listing_count"], 0, "{seen}");
    land(&mut rig);
    settle(&mut rig);
    assert_eq!(of_the_exchange(heard.news(&mut rig)), both);
    let done = only(&agree(&mut rig, buyer), "my_orders").clone();
    assert_eq!(done["state"], "settled", "{done}");
    assert_eq!(done["contract_id"], paid["contract_id"]);
    assert!(done["settled_utc"].is_i64(), "{done}");
    assert_eq!(agree(&mut rig, seller)["my_listings"]["total"], 0);

    // ---- (4) A bid, which tells everybody what is left of it to the seller ----
    let bid = format!(
        "+market/bid tacsim:metals qty=1000 price=33 into={}",
        locker.0
    );
    let out = run(&mut rig.tw, buyer, &bid);
    assert!(out.contains(" is held from your account."), "{out}");
    land(&mut rig);
    let news = heard.news(&mut rig);
    assert_eq!(news, told(&[(buyer, "my_listings")]));
    let seen = agree(&mut rig, buyer);
    let mine = only(&seen, "my_listings").clone();
    assert_eq!(
        (&mine["side"], &mine["quantity"]),
        (&json!("bid"), &json!(1_000))
    );
    let book = finance(&mut rig, stranger, &["order_depth"]);
    let metals = rows(&book, "order_depth")
        .iter()
        .find(|row| row["good"] == "metals");
    let metals = metals.expect("the metals");
    let bids = metals["bids"]["rows"].as_array().expect("the bids");
    let row = bids.iter().find(|row| row["unit_price_minor"] == 33);
    // The port takes 3% and 1% of a person's bid, 1.32 of 33, so 31.68 is left.
    assert_eq!(row.expect("the bid")["net_unit_minor"], 31, "{metals}");
    let page = crate::support::pull_feed(
        &mut rig.tw,
        stranger,
        tacsim::client_sync::PORT_TRADE_FEED,
        json!({ "sections": ["listings"] }),
    );
    let page = page["listings"].as_array().expect("a page");
    let row = page.iter().find(|row| row["id"] == mine["id"]);
    assert_eq!(row.expect("the bid")["net_unit_minor"], 31);
    let ask = page
        .iter()
        .find(|row| row["side"] == "ask")
        .expect("an ask");
    assert_eq!(ask["net_unit_minor"], Value::Null, "{ask}");
    let house = page
        .iter()
        .find(|row| row["side"] == "bid" && row["is_personal"] == false);
    let house = house.expect("a house's bid");
    assert_eq!(
        house["net_unit_minor"], house["unit_price_minor"],
        "{house}"
    );
    // At the price of a house's bid a person's is worth less to the seller, and is a row of its own.
    let bids = |rig: &mut Rig| -> Vec<(i64, i64)> {
        let book = finance(rig, stranger, &["order_depth"]);
        let rows = rows(&book, "order_depth").iter();
        let parts = rows.clone().find(|row| row["good"] == "industrial_parts");
        let bids = parts.and_then(|row| row["bids"]["rows"].as_array().cloned());
        let of = |row: &Value, key: &str| row[key].as_i64().expect("money");
        bids.iter()
            .flatten()
            .map(|row| (of(row, "unit_price_minor"), of(row, "net_unit_minor")))
            .collect()
    };
    let houses = bids(&mut rig);
    let (price, net) = houses[0];
    assert_eq!(price, net, "a house takes nothing off");
    let bid = format!(
        "+market/bid tacsim:industrial_parts qty=1 price={price} into={}",
        locker.0
    );
    let out = run(&mut rig.tw, buyer, &bid);
    assert!(out.contains(" is held from your account."), "{out}");
    land(&mut rig);
    let both_bids = bids(&mut rig);
    assert_eq!(both_bids[..2], [(price, net), (price, price * 96 / 100)]);
    assert_eq!(both_bids.len(), houses.len() + 1);
    let seen = agree(&mut rig, buyer);
    let parts = rows(&seen, "my_listings").iter();
    let parts = parts.clone().find(|row| row["good"] == "industrial_parts");
    let _ = press(
        &mut rig,
        buyer,
        &parts.expect("the bid").clone(),
        "withdraw",
    );
    // What a sale of ten into it pays is no less than that.
    let store = locker_vault(&rig, seller).expect("the locker");
    seed_pool(&mut rig, store, "metals", 10, LotId(0xe283));
    let _ = heard.news(&mut rig);
    let sell = format!("+market/sell {}=10 from={}", mine["id"], store.0);
    let out = run(&mut rig.tw, seller, &sell);
    assert!(out.contains("Sold "), "{out}");
    let news = heard.news(&mut rig);
    assert_eq!(news, told(&[(buyer, "my_listings"), (buyer, "my_orders")]));
    land(&mut rig);
    settle(&mut rig);
    let seen = agree(&mut rig, buyer);
    assert_eq!(only(&seen, "my_listings")["quantity"], 990);
    let states: Vec<&Value> = rows(&seen, "my_orders")
        .iter()
        .map(|row| &row["state"])
        .collect();
    assert_eq!(states, ["settled", "settled"]);
    let out = press(&mut rig, buyer, &mine, "withdraw");
    assert!(out.contains("Withdrew bid #"), "{out}");
    let _ = heard.news(&mut rig);
}

/// **An organization's listing is told to all who act for it**, and says so. One of them who may not
/// take the goods back out of the lister's own locker reads the command's refusal. An offer to one
/// person names them to its seller, and nobody else learns of it.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn an_organizations_listing_is_its_officers_business() {
    let mut rig = stocked();
    let mut heard = Heard::default();
    let (officer, locker) = trader(&mut rig, "Officer", 54);
    let (colleague, _) = trader(&mut rig, "Colleague", 55);
    let (stranger, _) = trader(&mut rig, "Stranger", 56);
    for line in [
        "@org/create Lark".to_owned(),
        format!("@org/grant #{}=Lark economy.account.post", officer.0),
        format!("@org/grant #{}=Lark economy.account.post", colleague.0),
        format!("@account/open org:Lark={}", tacsim::CREDIT),
    ] {
        let out = run(&mut rig.tw, GOD, &line);
        assert!(!out.contains("Permission denied"), "{line}: {out}");
    }
    let account = {
        let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
        let accounts = economy.expect("the economy").snapshot().accounts();
        let of_orgs =
            accounts.filter(|a| matches!(a.owner, mush_org::PrincipalId::Organization(_)));
        of_orgs.map(|a| a.id).max().expect("Lark's account")
    };
    let treasury = crate::driving_rig::port_map(&rig.tw, "ceres_port").treasury;
    let line = format!(
        "@econ/mint {}={} 100000",
        treasury.expect("a treasury"),
        account.0
    );
    let _ = run(&mut rig.tw, GOD, &line);
    let _ = heard.news(&mut rig);

    post(
        &mut rig,
        officer,
        locker,
        0xe284,
        &format!(" to=#{} as=Lark", stranger.0),
    );
    let both = told(&[(officer, "my_listings"), (colleague, "my_listings")]);
    assert_eq!(heard.news(&mut rig), both);
    let seen = agree(&mut rig, officer);
    let lark = only(&seen, "my_listings").clone();
    assert_eq!(lark["is_personal"], false, "{lark}");
    assert_eq!(lark["organization_name"], "Lark");
    let to = json!({ "kind": "object", "id": stranger.to_string(), "name": "Stranger" });
    assert_eq!(lark["private_to"], to);
    // It is the organization's, and takes none of the officer's own places.
    assert_eq!(seen["my_listings"]["open_listing_count"], 0);
    let theirs = agree(&mut rig, colleague);
    let theirs = only(&theirs, "my_listings");
    assert_eq!(theirs["id"], lark["id"]);
    assert_eq!(theirs["withdraw_blocked_text"], "No such listing.");
    // The one it is offered to finds it on the board, and staff in their list when they ask.
    for (who, args, total) in [
        (stranger, json!({ "sections": ["my_listings"] }), 0),
        (GOD, json!({ "sections": ["my_listings"] }), 0),
        (
            GOD,
            json!({ "sections": ["my_listings"], "include_every_organization": true }),
            1,
        ),
    ] {
        let seen = crate::support::pull_feed(&mut rig.tw, who, PORT_FINANCE_FEED, args);
        assert_eq!(seen["my_listings"]["total"], total, "#{}: {seen}", who.0);
    }
    let out = press(&mut rig, officer, &lark, "withdraw");
    assert!(out.contains("Withdrew #"), "{out}");
    assert_eq!(heard.news(&mut rig), both);
}

/// **A debt says whether `+debts` lists it, and why it cannot be paid** (doc 53c §1.3). A charge that
/// repeats is no debt, and is taken when it falls due.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_debt_is_in_debts_or_says_why_not() {
    let mut rig = stocked();
    let mut heard = Heard::default();
    let (debtor, locker) = trader(&mut rig, "Debtor", 57);
    let creditor = with_account(&mut rig, "Creditor", 58);
    let account = |rig: &Rig, who| {
        let account = tacsim::port::credit::own_account(rig.tw.world(), who);
        account
            .map(|a| (a.id, a.available().map_or(0, |left| left.minor())))
            .expect("an account")
    };
    let ((from, has), (to, _)) = (account(&rig, debtor), account(&rig, creditor));
    let _ = heard.news(&mut rig);
    // One the debtor can pay, and one beyond their means. Due in a year.
    for amount in [700, has * 2] {
        staff_hand(&mut rig, |ctx| {
            let due = ctx.w.world_ic_now().at + 365 * 86_400;
            let amount = mush_economy::Amount::from_minor(amount);
            mush_economy::create_debt_due(ctx, (from, to), amount, "tacsim.debt", due)
                .expect("the debt")
        });
    }
    let both = told(&[(debtor, "obligations"), (creditor, "obligations")]);
    assert_eq!(heard.news(&mut rig), both);
    let seen = agree(&mut rig, debtor);
    let debt = |amount: i64| {
        let rows = rows(&seen, "obligations").iter();
        let mut debts = rows.filter(|row| row["amount_minor"] == amount);
        debts
            .next()
            .cloned()
            .unwrap_or_else(|| panic!("{amount}: {seen}"))
    };
    assert_eq!(debt(has * 2)["in_debts"], true);
    let why = debt(has * 2)["pay_blocked_text"].to_string();
    assert!(why.contains("cannot cover"), "{why}");
    let small = debt(700);
    assert_eq!(small["in_debts"], true);
    // The creditor reads it as owed to them, and cannot pay it.
    for row in rows(&agree(&mut rig, creditor), "obligations") {
        assert_eq!(
            (&row["role"], &row["in_debts"]),
            (&json!("creditor"), &json!(false))
        );
    }
    let out = press(&mut rig, debtor, &small, "pay");
    assert!(out.contains(" paid: 7.00cr to "), "{out}");
    assert_eq!(heard.news(&mut rig), both);

    // The locker's rent, by the day.
    seed_pool(&mut rig, locker, "metals", 3, LotId(0xe285));
    crate::in10_pools::days_on(&mut rig, 2);
    let seen = agree(&mut rig, debtor);
    let rent = rows(&seen, "obligations")
        .iter()
        .find(|row| row["cause"] == "locker");
    let rent = rent.unwrap_or_else(|| panic!("the rent: {seen}"));
    assert_eq!(
        (&rent["repeats"], &rent["in_debts"]),
        (&json!(true), &json!(false))
    );
    let why = format!(
        "#{} is taken from your account when it falls due.",
        rent["id"]
    );
    assert_eq!(rent["pay_blocked_text"], why, "{rent}");
    let debts = run(&mut rig.tw, debtor, "+debts");
    for row in rows(&seen, "obligations") {
        let is_listed = debts.contains(&format!("#{} ", row["id"]));
        assert_eq!(row["in_debts"], is_listed, "{row}: {debts}");
    }
}
