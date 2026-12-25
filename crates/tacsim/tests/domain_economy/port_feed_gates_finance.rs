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
    Rig, drain, fire, land_all, land_quietly, read_lots_again, run, seed_lot, seed_pool,
    staff_hand, station_room, stocked, teleport,
};
use crate::ex1b_venue::{locker_vault, with_account};
use crate::in5_production::mint;

/// Every gate of these sections: where it is, its act, and the command that asks the same. An `{id}`
/// is the row's, and a `{number}` that of a condition in it. A capture is into `{to}`, an account that
/// the one who asks reads and that is not the payer's, and a dispute is agreed to end in a payment. A
/// `{lot}`, a `{vault}`, an `{object}` and a lost `{ship}` are the row's, and what is recovered or put
/// away goes `{into}` the first other vault of theirs.
pub(crate) const GATES: [(&str, &str, &str); 24] = [
    ("my_listings", "withdraw", "+market/withdraw {id}"),
    ("my_sales", "ask_again", "+market/accept {id}"),
    ("obligations", "pay", "+debts/pay {id}"),
    ("obligations", "advance", "@obligation/advance {id}"),
    ("obligations", "reinstate", "@obligation/reinstate {id}"),
    ("obligations", "cancel", "@obligation/cancel {id}"),
    (
        "contracts",
        "accept",
        "@contract/accept {id} as={accept_as}",
    ),
    ("contracts", "dispute", "@contract/dispute {id}"),
    ("contracts", "agree", "@contract/agree {id}=settle"),
    ("contracts", "cancel", "@contract/cancel {id}"),
    (CONDITIONS, "attest", "@contract/attest {id}={number}"),
    ("approvals", "approve", "@econ/approve {id}"),
    ("approvals", "deny", "@econ/deny {id}"),
    ("holds", "release", "@hold/release {id}"),
    ("holds", "capture", "@hold/capture {id}={to} 1"),
    // One unit is the least that comes off, and what is wrong with a lot is said of it alone.
    ("lots", "split", "@inv/split {lot}=1"),
    ("lots", "merge", "@inv/merge {lot},{lot}"),
    ("lots", "dissolve", "@inv/dissolve {lot}"),
    (
        "lots",
        "recover",
        "@salvage/recover {ship}/{vault}/{lot}={into}",
    ),
    // Staff own nothing here, so to them a thing can always be lent.
    ("assets", "assign", "@asset/assign {object}=#1"),
    ("assets", "unassign", "@asset/unassign {object}"),
    ("assets", "deposit", "@vault/deposit {object}={into}"),
    ("vaults", "close", "@vault/close {vault}"),
    (OBJECTS, "withdraw", "@vault/withdraw {object}={vault}"),
];
const OBJECTS: &str = "vaults/objects";
const CONDITIONS: &str = "contracts/conditions";

const SECTIONS: [&str; 10] = [
    "my_listings",
    "my_orders",
    "my_sales",
    "obligations",
    "contracts",
    "approvals",
    "holds",
    "assets",
    "vaults",
    "lots",
];
/// Those of the exchange and the debts, whose hints the stories of CL.28a read.
const OF_THE_EXCHANGE: [&str; 4] = ["my_listings", "my_orders", "my_sales", "obligations"];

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

/// `command` with the words of `row`, which lies in `around`, for one who has the vaults of `shown`.
fn filled(command: &str, shown: &Value, around: &Value, row: &Value) -> String {
    let word = |row: &Value, key: &str| match &row[key] {
        Value::String(word) => word.clone(),
        other => other.to_string(),
    };
    let vault = &around["vault_id"];
    let vaults = shown["vaults"]["rows"].as_array().into_iter().flatten();
    let into = vaults.map(|row| &row["vault_id"]).find(|id| *id != vault);
    [
        ("{id}", around["id"].to_string()),
        ("{number}", row["number"].to_string()),
        (
            "{accept_as}",
            row["accept_as"].as_str().unwrap_or_default().to_owned(),
        ),
        ("{lot}", word(row, "lot")),
        ("{object}", word(row, "object_id")),
        ("{ship}", word(row, "lost_ship_id")),
        ("{vault}", vault.to_string()),
        // Somebody with no other vault names one that is not there.
        ("{into}", into.map_or_else(|| "0".into(), Value::to_string)),
    ]
    .into_iter()
    .fold(command.to_owned(), |line, (name, value)| {
        line.replace(name, &value)
    })
}

/// What `who` reads of these sections. **Every act that the feed says no to is refused with the text
/// beside it**, and none of the refusals changes the feed.
fn agree(rig: &mut Rig, who: ObjId) -> Value {
    let shown = finance(rig, who, &SECTIONS);
    let accounts = finance(rig, who, &["accounts"]);
    for (section, act, command) in GATES {
        let mut gates = Vec::new();
        for row in rows(&shown, section.split('/').next().expect("a section")) {
            let inner = match section {
                CONDITIONS => &row["conditions"],
                OBJECTS => &row["objects"]["rows"],
                _ => {
                    gates.push((row, row));
                    continue;
                }
            };
            let inner = inner.as_array().expect("the rows in it");
            gates.extend(inner.iter().map(|inner| (row, inner)));
        }
        for (around, row) in gates {
            let blocked = row[format!("{act}_blocked_text")].as_str();
            let Some(can) = row[format!("can_{act}")].as_bool() else {
                // Nobody attests a fact or a time, one lot alone is not merged, only what is aboard a
                // lost ship is recovered, and what is lent to nobody is not taken back.
                assert!(
                    (section == CONDITIONS || ["merge", "recover", "unassign"].contains(&act))
                        && blocked.is_none(),
                    "{section}: {row}"
                );
                continue;
            };
            assert_eq!(can, blocked.is_none(), "{section} {act}: {row}");
            let Some(blocked) = blocked else {
                continue;
            };
            let mut others = rows(&accounts, "accounts").iter().map(|row| &row["id"]);
            // The command masks an account that they do not read, so a story gives them a second one.
            let to = others.find(|id| **id != row["account_id"]);
            let to = to.map_or_else(|| "0".into(), Value::to_string);
            let command = filled(command, &shown, around, row).replace("{to}", &to);
            let events = rig.tw.run(who, &command);
            let said = rig.tw.seen_by(&events, who).join("\n");
            let blocked = if act == "deposit" && rows(&shown, "vaults").is_empty() {
                // They have no vault to name, and the feed says what they need.
                "No such vault."
            } else {
                blocked
            };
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

/// Press the button of the gate `act` of `section` on `row`, which must be open.
fn press(rig: &mut Rig, who: ObjId, row: &Value, (section, act): (&str, &str)) -> String {
    let mut gates = GATES.into_iter();
    let gate = gates.find(|(path, of, _)| (*path, *of) == (section, act));
    let (_, _, command) = gate.expect("a gate");
    assert_eq!(row[format!("can_{act}")], true, "{row}");
    // One place that it can be brought to is as good as another.
    let into = if act == "deposit" {
        &row["deposit_into"]
    } else {
        &row["recover_into"]
    };
    let into = json!({ "vaults": { "rows": into } });
    let line = filled(command, &into, row, row);
    let out = run(&mut rig.tw, who, &line);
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
    /// Who is told of a change of the exchange or of a debt since the last time.
    fn news(&mut self, rig: &mut Rig) -> Vec<(ObjId, String)> {
        let mut news = self.all(rig);
        news.retain(|(_, section)| OF_THE_EXCHANGE.contains(&section.as_str()));
        news
    }

    /// Who is told of a change in which section of `port.finance` since the last time.
    fn all(&mut self, rig: &mut Rig) -> Vec<(ObjId, String)> {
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
    let out = press(&mut rig, seller, &mine, ("my_listings", "withdraw"));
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
    // Its buyer asks for those goods again, so the seller has no row of it.
    assert_eq!(seen["my_sales"]["total"], 0, "{seen}");
    land(&mut rig);
    settle(&mut rig);
    assert_eq!(of_the_exchange(heard.news(&mut rig)), both);
    let done = only(&agree(&mut rig, buyer), "my_orders").clone();
    assert_eq!(done["state"], "settled", "{done}");
    assert_eq!(done["contract_id"], paid["contract_id"]);
    assert!(done["settled_utc"].is_i64(), "{done}");
    assert_eq!(agree(&mut rig, seller)["my_listings"]["total"], 0);

    // ---- (4) A bid, which tells everybody what is left of it to the seller ----
    // The buyer reads a second account, into which they may not take what the bid holds either.
    for line in [
        "@org/create Lark".to_owned(),
        format!("@org/grant #{}=Lark economy.account.view", buyer.0),
        format!("@account/open org:Lark={}", tacsim::CREDIT),
    ] {
        let out = run(&mut rig.tw, GOD, &line);
        assert!(!out.contains("Permission denied"), "{line}: {out}");
    }
    let _ = heard.news(&mut rig);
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
        ("my_listings", "withdraw"),
    );
    // What a sale of ten into it pays is no less than that.
    let store = locker_vault(&rig, seller).expect("the locker");
    seed_pool(&mut rig, store, "metals", 10, LotId(0xe283));
    let _ = heard.news(&mut rig);
    let sell = format!("+market/sell {}=10 from={}", mine["id"], store.0);
    let out = run(&mut rig.tw, seller, &sell);
    assert!(out.contains("Sold "), "{out}");
    let news = heard.news(&mut rig);
    let of_both = [
        (buyer, "my_listings"),
        (buyer, "my_orders"),
        (seller, "my_sales"),
    ];
    assert_eq!(news, told(&of_both));
    // Unit OE: until the goods are there, the seller alone can ask for them again. No row says who buys.
    let row = only(&agree(&mut rig, seller), "my_sales").clone();
    for (key, value) in [
        ("good", json!("metals")),
        ("quantity", json!(10)),
        ("unit_price_minor", json!(33)),
        ("total_text", json!("3.30cr")),
        ("port", json!("ceres_port")),
        (
            "ask_again_command",
            json!(format!("+market/accept {}", row["id"])),
        ),
    ] {
        assert_eq!(row[key], value, "{key}: {row}");
    }
    assert!(!row.to_string().contains("Buyer"), "{row}");
    for other in [buyer, stranger, GOD] {
        let theirs = finance(&mut rig, other, &["my_sales"]);
        assert_eq!(theirs["my_sales"]["total"], 0, "#{}", other.0);
    }
    let _ = drain(&mut rig.tw);
    let command = row["ask_again_command"].as_str().expect("a command");
    let out = run(&mut rig.tw, seller, command);
    assert!(out.contains("Asking again for the hand-over"), "{out}");
    land(&mut rig);
    // They are there, and the sale settles soon: the row stays till then, with the reason.
    let seen = agree(&mut rig, seller);
    let row = only(&seen, "my_sales");
    assert_eq!(row["ask_again_blocked_text"], mush_market::DELIVER_LANDED);
    let _ = heard.news(&mut rig);
    settle(&mut rig);
    let news = of_the_exchange(heard.news(&mut rig));
    assert!(news.contains(&(seller, "my_sales".to_owned())), "{news:?}");
    assert_eq!(agree(&mut rig, seller)["my_sales"]["total"], 0);
    let seen = agree(&mut rig, buyer);
    assert_eq!(only(&seen, "my_listings")["quantity"], 990);
    let states: Vec<&Value> = rows(&seen, "my_orders")
        .iter()
        .map(|row| &row["state"])
        .collect();
    assert_eq!(states, ["settled", "settled"]);
    // Goods that never came, after the time for them.
    let sell = format!("+market/sell {}=1 from={}", mine["id"], store.0);
    seed_pool(&mut rig, store, "metals", 1, LotId(0xe284));
    let out = run(&mut rig.tw, seller, &sell);
    assert!(out.contains("Sold "), "{out}");
    let _ = drain(&mut rig.tw);
    let now = rig.tw.world().now();
    rig.tw.set_now(now + 3_600);
    let row = only(&agree(&mut rig, seller), "my_sales").clone();
    assert_eq!(row["ask_again_blocked_text"], mush_market::DELIVER_TOO_LATE);
    for _ in 0..2 {
        settle(&mut rig);
        let now = rig.tw.world().now();
        rig.tw.set_now(now + 62);
    }
    settle(&mut rig);
    assert_eq!(agree(&mut rig, seller)["my_sales"]["total"], 0);
    let out = press(&mut rig, buyer, &mine, ("my_listings", "withdraw"));
    assert!(out.contains("Withdrew bid #"), "{out}");
    let _ = heard.news(&mut rig);
}

/// **An organization's listing is told to all who act for it**, and says so. One of them who may not
/// take the goods back out of its stores reads the command's refusal. An offer to one
/// person names them to its seller, and nobody else learns of it.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn an_organizations_listing_is_its_officers_business() {
    let mut rig = stocked();
    let mut heard = Heard::default();
    let (officer, _) = trader(&mut rig, "Officer", 54);
    let (colleague, _) = trader(&mut rig, "Colleague", 55);
    let (stranger, _) = trader(&mut rig, "Stranger", 56);
    for line in [
        "@org/create Lark".to_owned(),
        format!("@org/grant #{}=Lark economy.account.post", officer.0),
        format!("@org/grant #{}=Lark vault.withdraw", officer.0),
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
    let root = {
        let orgs = rig.tw.world().module_state::<mush_org::OrgStore>();
        let mut orgs = orgs.expect("the organizations").state().orgs();
        orgs.find(|org| org.name == "Lark")
            .expect("Lark")
            .root_scope
    };
    let (_, stores) = chest_of(&mut rig, &format!("org:Lark scope=#{}", root.0));
    let _ = heard.news(&mut rig);

    post(
        &mut rig,
        officer,
        stores,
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
    let out = press(&mut rig, officer, &lark, ("my_listings", "withdraw"));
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
    let out = press(&mut rig, debtor, &small, ("obligations", "pay"));
    assert!(out.contains(" paid: 7.00cr to "), "{out}");
    assert_eq!(heard.news(&mut rig), both);

    // The locker's rent, by the day. It is told each time that it is taken, and when its rate goes up.
    seed_pool(&mut rig, locker, "metals", 3, LotId(0xe285));
    crate::in10_pools::days_on(&mut rig, 2);
    let rent_of = |seen: &Value| {
        let rows = rows(seen, "obligations").iter();
        let mut rents = rows.filter(|row| row["cause"] == "locker");
        rents
            .next()
            .cloned()
            .unwrap_or_else(|| panic!("the rent: {seen}"))
    };
    let before = rent_of(&agree(&mut rig, debtor));
    let of_the_debtor = (debtor, "obligations".to_owned());
    let _ = heard.news(&mut rig);
    crate::in10_pools::days_on(&mut rig, 1);
    let after = rent_of(&agree(&mut rig, debtor));
    assert_eq!(after["status"], "active", "{after}");
    assert!(after["due"]["at"].as_i64() > before["due"]["at"].as_i64());
    assert!(
        heard.news(&mut rig).contains(&of_the_debtor),
        "it was taken"
    );
    seed_pool(&mut rig, locker, "metals", 900, LotId(0xe286));
    crate::in10_pools::days_on(&mut rig, 1);
    let dearer = rent_of(&agree(&mut rig, debtor));
    assert!(dearer["amount_minor"].as_i64() > after["amount_minor"].as_i64());
    assert!(
        heard.news(&mut rig).contains(&of_the_debtor),
        "it is dearer"
    );
    let seen = agree(&mut rig, debtor);
    let rent = rent_of(&seen);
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

/// **A payment that waits for two signatures is told to those who sign** (doc 53c §3.11, part c): how
/// much, to whom, how many have signed and how many must. Nobody else reads of it, the one who asked
/// neither. The money that is set aside is told to both sides of it, and a contract to its parties
/// when one of them accepts, though its state stays.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)] // one story, in order
async fn a_treasury_tells_those_who_sign_for_it() {
    let mut rig = stocked();
    let mut heard = Heard::default();
    let [purser, first, second, payee, stranger] = [
        ("Purser", 61),
        ("First", 62),
        ("Second", 63),
        ("Payee", 64),
        ("Stranger", 65),
    ]
    .map(|(name, seed)| with_account(&mut rig, name, seed));
    mint(&mut rig, stranger);
    let own = |rig: &Rig, who| {
        let account = tacsim::port::credit::own_account(rig.tw.world(), who);
        account.expect("an account").id
    };
    let staff = |rig: &mut Rig, line: &str| {
        let out = run(&mut rig.tw, GOD, line);
        assert!(
            !out.contains("Permission denied") && !out.contains("Usage"),
            "{line}: {out}"
        );
    };
    staff(&mut rig, "@org/create Lark");
    for (who, right) in [
        (purser, "economy.account.post"),
        (purser, "economy.account.view"),
        (first, "economy.account.approve"),
        (second, "economy.account.approve"),
    ] {
        staff(&mut rig, &format!("@org/grant #{}=Lark {right}", who.0));
    }
    staff(
        &mut rig,
        &format!("@account/open org:Lark={}", tacsim::CREDIT),
    );
    let lark = {
        let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
        let accounts = economy.expect("the economy").snapshot().accounts();
        let of_orgs =
            accounts.filter(|a| matches!(a.owner, mush_org::PrincipalId::Organization(_)));
        of_orgs.map(|a| a.id).max().expect("Lark's account")
    };
    let treasury = crate::driving_rig::port_map(&rig.tw, "ceres_port").treasury;
    let mint = format!("@econ/mint {}={} 100000", treasury.expect("one"), lark.0);
    staff(&mut rig, &mint);
    staff(
        &mut rig,
        &format!("@account/approval {}=10000 threshold:2", lark.0),
    );
    let _ = heard.all(&mut rig);

    // ---- (1) Asked for ----
    let to = own(&rig, payee);
    let pay = format!("@econ/pay {}={} 40000", lark.0, to.0);
    let out = run(&mut rig.tw, purser, &pay);
    assert!(out.contains("Approval required"), "{out}");
    let signers = [
        (first, "accounts"),
        (first, "approvals"),
        (first, "holds"),
        (second, "accounts"),
        (second, "approvals"),
        (second, "holds"),
    ];
    assert_eq!(heard.all(&mut rig), told(&signers));
    let waits = only(&agree(&mut rig, first), "approvals").clone();
    let name =
        |who: ObjId, name: &str| json!({ "kind": "object", "id": who.to_string(), "name": name });
    for (key, value) in [
        ("requested_by", name(purser, "Purser")),
        ("requested_by_you", json!(false)),
        ("approved_by_you", json!(false)),
        ("is_personal", json!(false)),
        ("organization_name", json!("Lark")),
        // The one who asked gave a number, and nobody here may know whose it is.
        (
            "payees",
            json!([{ "kind": "account", "id": to.0, "name": null }]),
        ),
        (
            "accounts",
            json!([{
                "id": lark.0, "amount_minor": 40_000, "amount_text": "400.00cr",
                "approved_count": 0, "needed_count": 2,
            }]),
        ),
        ("can_approve", json!(true)),
        ("can_deny", json!(true)),
    ] {
        assert_eq!(waits[key], value, "{key}: {waits}");
    }
    assert!(waits["expires_utc"].as_i64() > waits["requested_utc"].as_i64());
    for other in [purser, payee, stranger, GOD] {
        let theirs = finance(&mut rig, other, &["approvals"]);
        assert_eq!(theirs["approvals"]["total"], 0, "#{}", other.0);
    }
    let every = json!({ "sections": ["approvals"], "include_every_organization": true });
    let all = crate::support::pull_feed(&mut rig.tw, GOD, PORT_FINANCE_FEED, every);
    assert_eq!(all["approvals"]["total"], 1);

    // ---- (2) Signed by one and by the other, and paid ----
    let _ = press(&mut rig, first, &waits, ("approvals", "approve"));
    assert_eq!(heard.all(&mut rig), told(&signers));
    let seen = agree(&mut rig, first);
    let mine = only(&seen, "approvals");
    assert_eq!(
        (&mine["approved_by_you"], &mine["can_approve"]),
        (&json!(true), &json!(false))
    );
    assert_eq!(mine["accounts"][0]["approved_count"], 1, "{mine}");
    let theirs = only(&agree(&mut rig, second), "approvals").clone();
    let _ = press(&mut rig, second, &theirs, ("approvals", "approve"));
    let _ = heard.all(&mut rig);
    let out = run(&mut rig.tw, purser, &pay);
    assert!(out.contains("Paid: transaction"), "{out}");
    let news = heard.all(&mut rig);
    let mut paid = signers.to_vec();
    paid.extend([(purser, "accounts"), (payee, "accounts"), (payee, "credit")]);
    assert_eq!(news, told(&paid));
    assert_eq!(
        finance(&mut rig, first, &["approvals"])["approvals"]["total"],
        0
    );

    // ---- (3) Set aside, and taken by the one it is for ----
    let place = format!(
        "@hold/place {}=5000 for=#{} the pilot's fee",
        lark.0, payee.0
    );
    let out = run(&mut rig.tw, purser, &place);
    assert!(out.contains("Reserved: hold #"), "{out}");
    let both = [(purser, "accounts"), (purser, "holds"), (payee, "holds")];
    assert_eq!(heard.all(&mut rig), told(&both));
    let lies = only(&agree(&mut rig, purser), "holds").clone();
    let comes = only(&agree(&mut rig, payee), "holds").clone();
    for (row, told) in [
        (
            &lies,
            [
                json!("payer"),
                json!(lark.0),
                json!("Lark"),
                json!(true),
                json!(false),
            ],
        ),
        (
            &comes,
            [
                json!("payee"),
                Value::Null,
                Value::Null,
                json!(true),
                json!(true),
            ],
        ),
    ] {
        let keys = [
            "role",
            "account_id",
            "organization_name",
            "can_release",
            "can_capture",
        ];
        assert_eq!(keys.map(|key| row[key].clone()), told, "{row}");
        assert_eq!(
            (&row["purpose"], &row["reason"]),
            (&json!("manual"), &json!("the pilot's fee"))
        );
        assert_eq!(row["beneficiary"], name(payee, "Payee"));
        assert_eq!(
            (&row["amount_minor"], &row["contract_id"]),
            (&json!(5_000), &Value::Null)
        );
    }
    let take = format!("@hold/capture {}={} 5000", comes["id"], to.0);
    let out = run(&mut rig.tw, payee, &take);
    assert!(out.contains("Captured"), "{out}");
    let mut taken = both.to_vec();
    taken.extend([(payee, "accounts"), (payee, "credit")]);
    assert_eq!(heard.all(&mut rig), told(&taken));
    assert_eq!(agree(&mut rig, payee)["holds"]["total"], 0);

    // ---- (3b) For an organization, by the name that @hold/show gives it ----
    staff(&mut rig, "@org/create Finch");
    let finch = {
        let orgs = rig.tw.world().module_state::<mush_org::OrgStore>();
        let mut orgs = orgs.expect("the organizations").state().orgs();
        orgs.find(|org| org.name == "Finch").expect("Finch").id
    };
    let finch = json!({ "kind": "organization", "id": finch.0, "name": "Finch" });
    let place = |minor| format!("@hold/place {}={minor} for=org:Finch dues", lark.0);
    let out = run(&mut rig.tw, purser, &place(4_000));
    assert!(out.contains("Reserved: hold #"), "{out}");
    let dues = only(&finance(&mut rig, purser, &["holds"]), "holds").clone();
    assert_eq!(dues["beneficiary"], finch);
    let show = format!("@hold/show {}", dues["id"]);
    let shown = run(&mut rig.tw, purser, &show);
    assert!(shown.contains("org:Finch"), "{shown}");
    let out = run(&mut rig.tw, purser, &place(20_000));
    assert!(out.contains("Approval required"), "{out}");
    let waits = only(&finance(&mut rig, first, &["approvals"]), "approvals").clone();
    assert_eq!(waits["payees"], json!([finch]));
    let _ = press(&mut rig, first, &waits, ("approvals", "deny"));

    // ---- (3c) A debt that falls due: the payer has not typed its creditor's account ----
    let owe = format!(
        "@obligation/create {}={} 20000 every=100 start=1",
        lark.0, to.0
    );
    staff(&mut rig, &owe);
    settle(&mut rig);
    let waits = only(&finance(&mut rig, first, &["approvals"]), "approvals").clone();
    assert_eq!(waits["accounts"][0]["amount_minor"], 20_000, "{waits}");
    let unnamed = json!([{ "kind": "account", "id": null, "name": null }]);
    assert_eq!(waits["payees"], unnamed);
    let every = json!({ "sections": ["approvals"], "include_every_organization": true });
    let all = crate::support::pull_feed(&mut rig.tw, GOD, PORT_FINANCE_FEED, every);
    let named = json!([{ "kind": "account", "id": to.0, "name": "Payee" }]);
    assert_eq!(only(&all, "approvals")["payees"], named);

    // ---- (4) A contract, with a condition that one of its parties attests ----
    let from = own(&rig, stranger);
    let out = run(&mut rig.tw, stranger, "@contract/draft Errand");
    let id = out.split_once('#').map(|(_, rest)| rest);
    let id = id.map(|rest| {
        rest.chars()
            .take_while(char::is_ascii_digit)
            .collect::<String>()
    });
    let id = id.unwrap_or_else(|| panic!("the contract: {out}"));
    for line in [
        format!("@contract/party {id}=#{}", payee.0),
        format!("@contract/pay {id}={} 300", from.0),
        format!("@contract/remainder {id}={}", to.0),
        format!("@contract/condition {id}=attest party:#{}", stranger.0),
        format!("@contract/condition {id}=before 86400"),
        format!("@contract/offer {id}"),
    ] {
        let out = run(&mut rig.tw, stranger, &line);
        assert!(
            !out.contains("Usage") && !out.contains("No such"),
            "{line}: {out}"
        );
    }
    let _ = heard.all(&mut rig);
    let offer = only(&agree(&mut rig, payee), "contracts").clone();
    assert_eq!(
        offer["conditions"][0]["text"],
        format!("attested by Stranger (#{})", stranger.0)
    );
    let read = |row: &Value, n: usize| {
        let keys = ["number", "is_met", "can_attest"];
        keys.map(|key| row["conditions"][n][key].clone())
    };
    assert_eq!(read(&offer, 0), [json!(0), json!(false), json!(false)]);
    assert_eq!(
        read(&offer, 1),
        [json!(1), json!(false), Value::Null],
        "a time is not attested"
    );
    let _ = press(&mut rig, payee, &offer, ("contracts", "accept"));
    let parties = [(payee, "contracts"), (stranger, "contracts")];
    assert_eq!(
        heard.all(&mut rig),
        told(&parties),
        "one of two has accepted"
    );
    let theirs = only(&agree(&mut rig, stranger), "contracts").clone();
    let _ = press(&mut rig, stranger, &theirs, ("contracts", "accept"));
    let theirs = only(&agree(&mut rig, stranger), "contracts").clone();
    assert_eq!(read(&theirs, 0), [json!(0), json!(false), json!(true)]);
    let escrow = only(&agree(&mut rig, stranger), "holds").clone();
    assert_eq!(
        (&escrow["purpose"], &escrow["can_release"]),
        (&json!("contract"), &json!(false))
    );
    assert_eq!(escrow["contract_id"], theirs["id"]);
    let out = run(&mut rig.tw, stranger, &format!("@contract/attest {id}=0"));
    assert!(out.contains("condition 0 attested"), "{out}");
    let news = heard.all(&mut rig);
    assert!(
        told(&parties).iter().all(|news_of| news.contains(news_of)),
        "{news:?}"
    );
    for who in [payee, stranger] {
        assert_eq!(
            agree(&mut rig, who)["contracts"]["total"],
            0,
            "it is settled"
        );
    }
}

/// **Somebody who is named to sign for another person's account follows it while a payment waits**, and
/// what is held on it: the lists have both as another's, and each change is told to them. When nothing
/// waits, they are told and shown nothing.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_signer_of_a_persons_account_follows_it_while_a_payment_waits() {
    let mut rig = stocked();
    let mut heard = Heard::default();
    let [ward, warden, payee] = [("Ward", 71), ("Warden", 72), ("Payee", 73)]
        .map(|(name, seed)| with_account(&mut rig, name, seed));
    mint(&mut rig, ward);
    let own = |rig: &Rig, who| {
        let account = tacsim::port::credit::own_account(rig.tw.world(), who);
        account.expect("an account").id.0
    };
    let (from, to) = (own(&rig, ward), own(&rig, payee));
    let place = format!("@hold/place {from}=700 a deposit");
    let rule = format!("@account/approval {from}=1000 named:1:#{}", warden.0);
    for (who, line) in [(ward, &place), (GOD, &rule)] {
        let out = run(&mut rig.tw, who, line);
        assert!(!out.contains("Usage") && !out.contains("No such"), "{out}");
    }
    let read = |rig: &mut Rig| {
        let shown = finance(rig, warden, &["accounts", "holds"]);
        let ids = |section, key: &str| -> Vec<(Value, Value)> {
            let of = |row: &Value| (row[key].clone(), row["is_personal"].clone());
            rows(&shown, section).iter().map(of).collect()
        };
        (ids("accounts", "id"), ids("holds", "account_id"))
    };
    let theirs = (json!(own(&rig, warden)), json!(true));
    let wards = (json!(from), json!(false));
    assert_eq!(read(&mut rig), (vec![theirs.clone()], vec![]));

    let out = run(&mut rig.tw, ward, &format!("@econ/pay {from}={to} 5000"));
    assert!(out.contains("Approval required"), "{out}");
    let both = (vec![theirs.clone(), wards.clone()], vec![wards]);
    assert_eq!(read(&mut rig), both);
    let _ = heard.all(&mut rig);
    let _ = run(&mut rig.tw, ward, &place);
    let news = heard.all(&mut rig);
    for section in ["accounts", "holds"] {
        assert!(news.contains(&(warden, section.to_owned())), "{news:?}");
    }

    let waits = only(&agree(&mut rig, warden), "approvals").clone();
    let _ = press(&mut rig, warden, &waits, ("approvals", "deny"));
    assert_eq!(read(&mut rig), (vec![theirs], vec![]));
    let _ = heard.all(&mut rig);
    let _ = run(&mut rig.tw, ward, &place);
    let news = heard.all(&mut rig);
    assert!(news.iter().all(|(who, _)| *who == ward), "{news:?}");
}

/// **A debt is written in the currency of the account it is taken from**, as `@obligation/list` does.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_debt_in_another_currency_reads_in_it() {
    let mut rig = stocked();
    let [debtor, creditor] =
        [("Debtor", 74), ("Creditor", 75)].map(|(name, seed)| with_account(&mut rig, name, seed));
    let mut lines = vec!["@instrument/register test.scrip=0 display=sc:suffix".to_owned()];
    lines.extend([debtor, creditor].map(|who| format!("@account/open #{}=test.scrip", who.0)));
    for line in lines {
        let out = run(&mut rig.tw, GOD, &line);
        assert!(!out.contains("Usage"), "{line}: {out}");
    }
    let account = |who| {
        let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
        let mut accounts = economy.expect("the economy").snapshot().accounts();
        let own = accounts.find(|a| {
            a.owner == mush_org::PrincipalId::Object(who) && a.instrument.as_str() == "test.scrip"
        });
        own.expect("the account").id
    };
    let (from, to) = (account(debtor), account(creditor));
    let owe = format!("@obligation/create {from}={to} 1234 every=ic:86400 start=86400");
    let out = run(&mut rig.tw, GOD, &owe);
    let shown = finance(&mut rig, debtor, &["obligations"]);
    let row = rows(&shown, "obligations")
        .iter()
        .find(|row| row["amount_minor"] == 1_234)
        .unwrap_or_else(|| panic!("{out}: {shown}"));
    assert_eq!(row["amount_text"], "1234sc");
    let listed = run(&mut rig.tw, debtor, "@obligation/list");
    assert!(listed.contains("1234sc"), "{listed}");
}

/// Every lot and every hold on one, by family and key.
type Lots = BTreeMap<(&'static str, String), Value>;

/// The lots and the holds on them as they are now. **What changed since `before` is announced**, as the
/// world task does with each commit: these rigs install without it.
fn announce_lots(rig: &mut Rig, before: &Lots) -> Lots {
    fn all<K: Send + Sync + 'static, V: Clone + serde::Serialize + Send + Sync + 'static>(
        rig: &Rig,
        family: &mush_core::StateFamilyHandle<K, V>,
    ) -> Vec<(String, Value)> {
        let (mut found, mut after) = (Vec::new(), None::<smol_str::SmolStr>);
        loop {
            let state = rig.tw.engine().action_state();
            let page = state.scan_family(family, after.as_deref(), 256);
            let page = page.expect("the family reads");
            found.extend(page.entries().iter().map(|entry| {
                let value = serde_json::to_value(entry.value()).expect("json");
                (entry.encoded_key().to_owned(), value)
            }));
            after = page.next_after().cloned();
            if after.is_none() {
                return found;
            }
        }
    }
    let inventory = rig
        .tw
        .world()
        .module_state::<mush_inventory::InventoryHandles>();
    let inventory = inventory.expect("the inventory").0.clone();
    let of = |name: &'static str| move |(key, value)| ((name, key), value);
    let lots = all(rig, &inventory.lots).into_iter().map(of("lots"));
    let holds = all(rig, &inventory.lot_holds).into_iter();
    let now: Lots = lots.chain(holds.map(of("holds"))).collect();
    for (name, id) in [
        ("lots", inventory.lots.descriptor().id()),
        ("holds", inventory.lot_holds.descriptor().id()),
    ] {
        let known: std::collections::BTreeSet<_> = before.keys().chain(now.keys()).collect();
        let changed = known
            .into_iter()
            .filter(|key| key.0 == name && before.get(*key) != now.get(*key));
        let keys: Vec<_> = changed.map(|key| key.1.as_str().into()).collect();
        if keys.is_empty() {
            continue;
        }
        let event = mush_core::WorldEvent::ActionStateChanged {
            owner: inventory.lots.owner().clone(),
            family: id.clone(),
            keys,
        };
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        let engine = rig.tw.engine_mut();
        engine.emit_world_event(&event, &mut out, &mut fx);
    }
    now
}

/// The row of `lot`.
fn lot_row(frame: &Value, lot: LotId) -> &Value {
    let mut rows = rows(frame, "lots").iter();
    let row = rows.find(|row| row["lot"] == lot.to_string());
    row.unwrap_or_else(|| panic!("no {lot}: {frame}"))
}

/// **What can be done to each lot in a vault is what `@inv` does** (doc 53c §3.11, part d): loose, alone
/// of its kind, a single unit, a part, and held for a listing. The rows are those that `@inv/lots`
/// prints. Each change is told to the vault's owner and to nobody else.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)] // one story, in order
async fn the_lots_of_a_vault_answer_as_their_commands_do() {
    let mut rig = stocked();
    let mut heard = Heard::default();
    let (owner, locker) = trader(&mut rig, "Owner", 71);
    let (stranger, _) = trader(&mut rig, "Stranger", 72);
    let _ = heard.all(&mut rig);
    let mut lots = announce_lots(&mut rig, &Lots::new());
    assert!(heard.all(&mut rig).is_empty(), "the houses' are nobody's");

    // ---- (1) Five lots come in ----
    let [first, second, single, part, gear] = [0xd1, 0xd2, 0xd3, 0xd4, 0xd5].map(LotId);
    for (lot, good, units) in [
        (first, "metals", 2),
        (second, "metals", 3),
        (single, "structural_alloys", 1),
        (part, "tacsim.part.sensor.visual_mk1", 1),
        (gear, "industrial_parts", 2),
    ] {
        seed_lot(&mut rig, locker, good, units, lot);
    }
    // Until the commit is told, what lies there is not known, and is not made up.
    let behind = finance(&mut rig, owner, &["lots"]);
    assert_eq!(behind["lots"]["record_unreadable"], true, "{behind}");
    assert_eq!(behind["lots"]["total"], Value::Null);
    lots = announce_lots(&mut rig, &lots);
    // Whether any goods are left there is news of the vault too.
    let of_the_owner = told(&[(owner, "lots"), (owner, "vaults")]);
    assert_eq!(heard.all(&mut rig), of_the_owner);
    let seen = agree(&mut rig, owner);
    assert_eq!(seen["lots"]["total"], 5, "{seen}");
    let gates = |frame: &Value, lot| {
        let row = lot_row(frame, lot);
        ["can_split", "can_merge", "can_dissolve"].map(|key| row[key].as_bool())
    };
    let (yes, no) = (Some(true), Some(false));
    for (lot, answers) in [
        (first, [yes, yes, yes]),
        (second, [yes, yes, yes]),
        (single, [no, None, yes]),
        (part, [no, no, no]),
        (gear, [yes, None, yes]),
    ] {
        assert_eq!(gates(&seen, lot), answers, "{lot}");
    }
    let row = lot_row(&seen, second);
    for (key, value) in [
        ("good", json!("metals")),
        ("quantity", json!(3)),
        ("vault_id", json!(locker.0)),
        ("vault_name", json!("locker at ceres")),
        ("is_listed", json!(false)),
        ("is_personal", json!(true)),
        ("organization_id", Value::Null),
    ] {
        assert_eq!(row[key], value, "{key}: {row}");
    }
    let printed = run(&mut rig.tw, owner, &format!("@inv/lots {}", locker.0));
    for row in rows(&seen, "lots") {
        let word = |key: &str| row[key].as_str().expect("a word").to_owned();
        let line = format!(
            "  {} — {} {} (grade {})",
            word("lot"),
            row["quantity"],
            word("good"),
            row["grade"]
        );
        assert!(printed.contains(&line), "{line}: {printed}");
    }
    assert_eq!(printed.matches("lot#").count(), 5, "{printed}");
    assert_eq!(agree(&mut rig, stranger)["lots"]["total"], 0);

    // ---- (2) Two made one, and one of that ----
    let line = format!("@inv/merge {first},{second}");
    let _ = run(&mut rig.tw, owner, &line);
    land(&mut rig);
    lots = announce_lots(&mut rig, &lots);
    assert_eq!(heard.all(&mut rig), of_the_owner);
    let metals = |frame: &Value| -> Vec<Value> {
        let rows = rows(frame, "lots").iter();
        rows.filter(|row| row["good"] == "metals")
            .cloned()
            .collect()
    };
    let [made] = &metals(&agree(&mut rig, owner))[..] else {
        panic!("one lot of metals");
    };
    assert_eq!(
        (&made["quantity"], &made["can_merge"]),
        (&json!(5), &Value::Null)
    );
    let _ = press(&mut rig, owner, made, ("lots", "split"));
    lots = announce_lots(&mut rig, &lots);
    assert_eq!(heard.all(&mut rig), of_the_owner);
    let mut left: Vec<_> = metals(&agree(&mut rig, owner))
        .iter()
        .map(|row| row["quantity"].as_u64())
        .collect();
    left.sort_unstable();
    assert_eq!(left, [Some(1), Some(4)]);

    // ---- (3) Held for a listing: every act is refused at once, and nothing is staged ----
    let seen = agree(&mut rig, owner);
    let gear_row = lot_row(&seen, gear).clone();
    let _ = run(
        &mut rig.tw,
        owner,
        &format!("+market/post {gear} price=500"),
    );
    land(&mut rig);
    lots = announce_lots(&mut rig, &lots);
    let news = heard.all(&mut rig);
    // The port took its fee for the listing too.
    let theirs = news.iter().all(|(who, _)| *who == owner);
    assert!(theirs && news.contains(&of_the_owner[0]), "{news:?}");
    let seen = agree(&mut rig, owner);
    let listed = lot_row(&seen, gear);
    assert_eq!(listed["is_listed"], true, "{listed}");
    assert_eq!(gates(&seen, gear), [no; 3], "{listed}");
    let why = "that lot is reserved or its identity is retired";
    assert_eq!(listed["split_blocked_text"], why);
    assert!(drain(&mut rig.tw).is_empty(), "a refusal stages nothing");
    let mine = only(&seen, "my_listings").clone();
    let _ = press(&mut rig, owner, &mine, ("my_listings", "withdraw"));
    settle(&mut rig);
    lots = announce_lots(&mut rig, &lots);
    assert!(heard.all(&mut rig).contains(&of_the_owner[0]));
    assert_eq!(lot_row(&agree(&mut rig, owner), gear), &gear_row);

    // ---- (4) Poured into the pool, it is no lot any more ----
    let _ = press(&mut rig, owner, &gear_row, ("lots", "dissolve"));
    let _ = announce_lots(&mut rig, &lots);
    assert!(heard.all(&mut rig).contains(&of_the_owner[0]));
    let seen = agree(&mut rig, owner);
    assert_eq!(seen["lots"]["total"], 4, "{seen}");
}

/// **Who reads the lots in a vault is who `@inv/lots` lists them to** (doc 53c §3.11, part d). What staff
/// may read for being staff is not in their list, and an organization's only when they ask. One who may
/// look and not take is told so by every gate. Of an act that the command's own list of vaults has no room
/// for, the feed says no as the command does.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn who_reads_the_lots_of_a_vault_is_who_the_command_lists_them_to() {
    let mut rig = stocked();
    let (owner, locker) = trader(&mut rig, "Owner", 73);
    let [keeper, viewer, purser, stranger] = [
        ("Keeper", 74),
        ("Viewer", 75),
        ("Purser", 76),
        ("Stranger", 77),
    ]
    .map(|(name, seed)| with_account(&mut rig, name, seed));
    for line in [
        "@org/create Lark".to_owned(),
        format!("@org/grant #{}=Lark vault.view", keeper.0),
        format!("@org/grant #{}=Lark vault.withdraw", keeper.0),
        format!("@org/grant #{}=Lark vault.view", viewer.0),
        format!("@org/grant #{}=Lark economy.account.post", purser.0),
        // An officer of theirs is staff too, with no right to look into the store.
        format!("@org/grant #{}=Lark economy.account.post", GOD.0),
    ] {
        let out = run(&mut rig.tw, GOD, &line);
        assert!(!out.contains("Permission denied"), "{line}: {out}");
    }
    let orgs = rig.tw.world().module_state::<mush_org::OrgStore>();
    let mut orgs = orgs.expect("the organizations").state().orgs();
    let lark = orgs.find(|org| org.name == "Lark").expect("Lark");
    let scope = lark.root_scope;
    drop(orgs);
    let vault = |rig: &mut Rig, name: &str, owner: &str| {
        let thing = mush_core::ObjKind::Thing;
        let chest = rig.tw.world_mut().create(thing, name, GOD, None);
        let chest = chest.expect("a chest");
        let line = format!("@vault/create {name}=container:#{} owner={owner}", chest.0);
        let out = run(&mut rig.tw, GOD, &line);
        let backing = mush_economy::CustodyRef::Container(chest);
        let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
        let made = economy.expect("the economy").snapshot();
        let made = made.vault_by_backing(&backing).map(|vault| vault.id);
        made.unwrap_or_else(|| panic!("{line}: {out}"))
    };
    let of_lark = format!("org:Lark scope={}", scope.0);
    let store = vault(&mut rig, "Lark store", &of_lark);
    // Staff may take from every vault, and a command names the first 64 of them.
    for _ in 0..=mush_inventory::MAX_ENDPOINT_CHOICES {
        let _ = vault(&mut rig, "Chest", &format!("#{}", stranger.0));
    }
    let staffs = vault(&mut rig, "Staff chest", &format!("#{}", GOD.0));
    let places = [
        (locker, LotId(0xe1)),
        (store, LotId(0xe2)),
        (staffs, LotId(0xe3)),
    ];
    for (vault, lot) in places {
        seed_lot(&mut rig, vault, "metals", 4, lot);
    }
    read_lots_again(&mut rig.tw);

    let word = |lot: &LotId| json!(lot.to_string());
    for (who, theirs, can) in [
        (owner, Some(0xe1), true),
        (keeper, Some(0xe2), true),
        (viewer, Some(0xe2), false),
        (purser, None, false),
        (stranger, None, false),
        (GOD, Some(0xe3), false),
    ] {
        let seen = agree(&mut rig, who);
        let read: Vec<_> = rows(&seen, "lots")
            .iter()
            .map(|row| row["lot"].clone())
            .collect();
        let theirs: Vec<_> = theirs.iter().map(|lot| word(&LotId(*lot))).collect();
        assert_eq!(read, theirs, "#{}: {seen}", who.0);
        assert_eq!(seen["lots"]["total"], theirs.len(), "#{}", who.0);
        for row in rows(&seen, "lots") {
            assert_eq!(row["can_dissolve"], can, "#{}: {row}", who.0);
        }
        // Staff are answered of every vault. Their list has their own.
        if who != GOD {
            for (vault, lot) in places {
                let out = run(&mut rig.tw, who, &format!("@inv/lots {}", vault.0));
                assert_eq!(
                    out.contains(&lot.to_string()),
                    read.contains(&word(&lot)),
                    "{out}"
                );
            }
        }
    }
    let row = finance(&mut rig, viewer, &["lots"]);
    let row = only(&row, "lots");
    assert_eq!(
        (
            &row["is_personal"],
            &row["organization_name"],
            &row["vault_name"]
        ),
        (&json!(false), &json!("Lark"), &json!("Lark store"))
    );
    let every = json!({ "sections": ["lots"], "include_every_organization": true });
    let all = crate::support::pull_feed(&mut rig.tw, GOD, PORT_FINANCE_FEED, every);
    let read: Vec<_> = rows(&all, "lots").iter().map(|row| &row["lot"]).collect();
    assert!(read.contains(&&word(&LotId(0xe2))), "{all}");
    assert!(
        !read.contains(&&word(&LotId(0xe1))),
        "a person's stays theirs"
    );
}

/// An organization with an account of its own, which has 10,000.00cr.
fn organization(rig: &mut Rig, name: &str) -> mush_economy::AccountId {
    let treasury = crate::driving_rig::port_map(&rig.tw, "ceres_port").treasury;
    let _ = rig.tw.exec_ok(GOD, &format!("@org/create {name}"));
    let open = format!("@account/open org:{name}={}", tacsim::CREDIT);
    let _ = rig.tw.exec_ok(GOD, &open);
    let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
    let accounts = economy.expect("the economy").snapshot().accounts();
    let of_orgs = accounts.filter(|a| matches!(a.owner, mush_org::PrincipalId::Organization(_)));
    let account = of_orgs.map(|a| a.id).max().expect("its account");
    let mint = format!(
        "@econ/mint {}={} 1000000",
        treasury.expect("one"),
        account.0
    );
    let _ = rig.tw.exec_ok(GOD, &mint);
    account
}

/// The right to `right` in `org`, for `who`.
fn grant(rig: &mut Rig, who: ObjId, org: &str, right: &str) {
    let line = format!("@org/grant #{}={org} {right}", who.0);
    let _ = rig.tw.exec_ok(GOD, &line);
}

/// A contract that `issuer` offers to `parties`, into which `pays` are to be paid.
fn offered(
    rig: &mut Rig,
    issuer: ObjId,
    scope: &str,
    parties: &[&str],
    pays: &[(ObjId, mush_economy::AccountId, i64)],
) -> u64 {
    let out = run(
        &mut rig.tw,
        issuer,
        &format!("@contract/draft Joint{scope}"),
    );
    let id = out.split_once('#').map(|(_, rest)| rest);
    let id = id.and_then(|rest| {
        rest.split(|c: char| !c.is_ascii_digit())
            .next()?
            .parse()
            .ok()
    });
    let id: u64 = id.unwrap_or_else(|| panic!("the contract: {out}"));
    let party = |party: &&str| (issuer, format!("@contract/party {id}={party}"));
    let mut lines: Vec<(ObjId, String)> = parties.iter().map(party).collect();
    // A party adds what they pay from an account that the issuer may not see.
    let pay = |(who, from, minor): &(ObjId, mush_economy::AccountId, i64)| {
        (*who, format!("@contract/pay {id}={} {minor}", from.0))
    };
    lines.extend(pays.iter().map(pay));
    for line in [
        format!("@contract/remainder {id}={}", pays[0].1.0),
        format!("@contract/condition {id}=attest staff"),
        format!("@contract/offer {id}"),
    ] {
        lines.push((issuer, line));
    }
    for (who, line) in lines {
        let _ = rig.tw.exec_ok(who, &line);
    }
    id
}

/// The row of contract `id` as `who` reads it.
fn contract_row(rig: &mut Rig, who: ObjId, id: u64) -> Value {
    let seen = finance(rig, who, &["contracts"]);
    let row = rows(&seen, "contracts").iter().find(|row| row["id"] == id);
    row.unwrap_or_else(|| panic!("no contract {id}: {seen}"))
        .clone()
}

fn held_on(rig: &Rig, account: mush_economy::AccountId) -> i64 {
    let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
    let economy = economy.expect("the economy").snapshot();
    economy
        .account(account)
        .expect("the account")
        .held_amount
        .minor()
}

/// **The money that a row of `contracts` names is what the command takes, from the one that it names**,
/// for a reader who could accept for more than one party: whichever came first into the contract, in the
/// compartment of one of them, for a person beside their organization, and for staff, who may act for
/// every organization and are an officer of the second only.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_contract_is_accepted_for_the_party_in_its_row() {
    let mut rig = stocked();
    let purser = with_account(&mut rig, "Purser", 81);
    let officer = with_account(&mut rig, "Officer", 82);
    mint(&mut rig, officer);
    let own = tacsim::port::credit::own_account(rig.tw.world(), officer);
    let own = own.expect("an account").id;
    let a = organization(&mut rig, "Albatross");
    let b = organization(&mut rig, "Bluebird");
    for org in ["Albatross", "Bluebird"] {
        for who in [purser, officer] {
            grant(&mut rig, who, org, "economy.account.post");
        }
        grant(&mut rig, purser, org, "economy.account.view");
    }
    grant(&mut rig, purser, "Bluebird", "contract.draft");
    grant(&mut rig, officer, "Bluebird", "contract.accept");
    grant(&mut rig, GOD, "Bluebird", "economy.account.post");
    let of_bluebird = {
        let orgs = rig.tw.world().module_state::<mush_org::OrgStore>();
        let mut orgs = orgs.expect("the organizations").state().orgs();
        let bluebird = orgs.find(|org| org.name == "Bluebird");
        format!(" scope=#{}", bluebird.expect("Bluebird").root_scope.0)
    };
    let (alba, blue) = ("org:Albatross", "org:Bluebird");
    let person = format!("#{}", officer.0);
    let god = format!("#{}", GOD.0);
    // The parties that the reader speaks for, in the order in which the row names them.
    let (of_a, of_b, own_part) = (
        (Some("Albatross"), [40_000, 0, 0]),
        (Some("Bluebird"), [0, 100, 0]),
        (None, [0, 0, 700]),
    );
    for (case, who, scope, parties, turns) in [
        (
            "Bluebird first",
            officer,
            "",
            vec![blue, alba],
            vec![of_a, of_b],
        ),
        (
            "Albatross first",
            officer,
            "",
            vec![alba, blue],
            vec![of_a, of_b],
        ),
        (
            "scoped",
            officer,
            &*of_bluebird,
            vec![alba],
            vec![of_b, of_a],
        ),
        (
            "a person too",
            officer,
            "",
            vec![alba, &person, blue],
            vec![own_part, of_a, of_b],
        ),
        ("staff", GOD, "", vec![blue, alba], vec![of_a, of_b]),
        // Albatross is no business of theirs, and they are not asked to accept for it.
        (
            "staff too",
            GOD,
            "",
            vec![alba, &god],
            vec![(None, [0, 0, 0])],
        ),
    ] {
        let mut pays = vec![(purser, a, 40_000)];
        pays.extend((turns.contains(&of_b)).then_some((purser, b, 100)));
        pays.extend((turns.len() == 3).then_some((officer, own, 700)));
        let id = offered(&mut rig, purser, scope, &parties, &pays);
        let held = |rig: &Rig| [a, b, own].map(|account| held_on(rig, account));
        let plain = format!("@contract/accept {id}");
        for (turn, (named, stake)) in turns.iter().enumerate() {
            let row = contract_row(&mut rig, who, id);
            assert_eq!(row["organization_name"].as_str(), *named, "{case}: {row}");
            assert_eq!(row["is_personal"], named.is_none(), "{case}: {row}");
            assert_eq!(row["accepted_by_you"], false, "{case}: {row}");
            assert_eq!(
                row["you_pay_minor"],
                stake.iter().sum::<i64>(),
                "{case}: {row}"
            );
            let before = held(&rig);
            if turn == 0 {
                // Who names nobody accepts for the party in the row.
                let out = run(&mut rig.tw, who, &plain);
                assert!(out.contains("accepted"), "{case}: {out}");
            } else {
                // Typed again, it commits nobody else, and says how to.
                let out = run(&mut rig.tw, who, &plain);
                let word = format!("{plain} as={}", row["accept_as"].as_str().expect("a word"));
                assert!(out.contains(&word), "{case}: {out}");
                assert_eq!(held(&rig), before, "{case}: {out}");
                let _ = press(&mut rig, who, &row, ("contracts", "accept"));
            }
            let after = held(&rig);
            let taken = [0, 1, 2].map(|n| after[n] - before[n]);
            assert_eq!(taken, *stake, "{case}: {row}");
        }
        let row = contract_row(&mut rig, who, id);
        assert_eq!(
            row["organization_name"].as_str(),
            turns[0].0,
            "{case}: {row}"
        );
        assert_eq!(
            (&row["accepted_by_you"], &row["can_accept"]),
            (&json!(true), &json!(false)),
            "{case}: {row}"
        );
    }
}

/// **Another rule for an account is told to those who signed and to those who sign now**, while a payment
/// waits (doc 53c §4): the account, what is held on it and the payment go from the lists of the one and
/// come into those of the other. So it is when nobody signs any more, and for the account of a person too,
/// on which nothing is held here.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn those_who_signed_and_those_who_sign_hear_of_another_rule() {
    let mut rig = stocked();
    let mut heard = Heard::default();
    let [payer, old, new, payee] = [("Payer", 91), ("Previous", 92), ("Next", 93), ("Payee", 94)]
        .map(|(name, seed)| with_account(&mut rig, name, seed));
    mint(&mut rig, payer);
    let own = |rig: &Rig, who| {
        let account = tacsim::port::credit::own_account(rig.tw.world(), who);
        account.expect("an account").id
    };
    let (own, to) = (own(&rig, payer), own(&rig, payee));
    let lark = organization(&mut rig, "Lark");
    for (who, right) in [
        (payer, "economy.account.post"),
        // They have the organization in reach, and no right to look into its account.
        (old, "vault.view"),
        (new, "vault.view"),
    ] {
        grant(&mut rig, who, "Lark", right);
    }
    let place = format!("@hold/place {}=5000 for=#{} the fee", lark.0, payee.0);
    let _ = rig.tw.exec_ok(payer, &place);
    let lists = |rig: &mut Rig, who, account: mush_economy::AccountId| {
        let seen = finance(rig, who, &["accounts", "approvals", "holds"]);
        let accounts = rows(&seen, "accounts").iter();
        let follows = accounts.filter(|row| row["id"] == account.0).count();
        [
            follows,
            rows(&seen, "approvals").len(),
            rows(&seen, "holds").len(),
        ]
    };
    for (account, reads) in [(lark, [1, 1, 1]), (own, [1, 1, 0])] {
        let rule = |policy: &str| format!("@account/approval {}={policy}", account.0);
        let named = |who: ObjId| rule(&format!("10 named:1:#{}", who.0));
        let _ = rig.tw.exec_ok(GOD, &named(old));
        let pay = format!("@econ/pay {}={} 20", account.0, to.0);
        let out = run(&mut rig.tw, payer, &pay);
        assert!(out.contains("Approval required"), "{out}");
        let of_all = |who: ObjId| ["accounts", "approvals", "holds"].map(|section| (who, section));
        let with_the_payer = |mut news: Vec<(ObjId, &'static str)>| {
            // A person hears of their own account. In Lark's the payer may only spend.
            if account == own {
                news.extend([(payer, "accounts"), (payer, "credit")]);
            }
            told(&news)
        };
        let _ = heard.all(&mut rig);
        assert_eq!(lists(&mut rig, old, account), reads);
        assert_eq!(lists(&mut rig, new, account), [0; 3]);

        let _ = rig.tw.exec_ok(GOD, &named(new));
        assert_eq!(lists(&mut rig, old, account), [0; 3]);
        assert_eq!(lists(&mut rig, new, account), reads);
        let both = [of_all(old), of_all(new)].concat();
        assert_eq!(heard.all(&mut rig), with_the_payer(both));

        let _ = rig.tw.exec_ok(GOD, &rule("none"));
        assert_eq!(lists(&mut rig, new, account), [0; 3]);
        let last = of_all(new).to_vec();
        assert_eq!(heard.all(&mut rig), with_the_payer(last));
    }
}

/// **Who sold for an organization passes the money on** with one command (doc 48 cut EX.1b, ruled 2026-12-24).
/// They need no right over its account for that.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_player_pays_their_own_money_into_an_organizations_account() {
    let mut rig = stocked();
    let officer = with_account(&mut rig, "Officer", 91);
    mint(&mut rig, officer);
    let own = tacsim::port::credit::own_account(rig.tw.world(), officer);
    let own = own.expect("an account").id;
    let lark = organization(&mut rig, "Lark");
    let balances = |rig: &Rig| {
        let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
        let economy = economy.expect("the economy").snapshot();
        [own, lark].map(|id| {
            economy
                .account(id)
                .expect("an account")
                .posted_balance
                .minor()
        })
    };
    let before = balances(&rig);
    let _ = rig
        .tw
        .exec_ok(officer, &format!("@econ/pay {}={} 5000", own.0, lark.0));
    assert_eq!(balances(&rig), [before[0] - 5_000, before[1] + 5_000]);
}

/// The row of `vault`.
fn vault_row(frame: &Value, vault: VaultId) -> &Value {
    let mut rows = rows(frame, "vaults").iter();
    let row = rows.find(|row| row["vault_id"] == vault.0);
    row.unwrap_or_else(|| panic!("no vault {}: {frame}", vault.0))
}

/// A thing on Ceres' exchange that backs a vault of `owner`'s, made by staff.
fn chest(rig: &mut Rig, owner: ObjId) -> (ObjId, VaultId) {
    chest_of(rig, &format!("#{}", owner.0))
}

/// [`chest`], for the owner that `@vault/create` reads in `owner`.
fn chest_of(rig: &mut Rig, owner: &str) -> (ObjId, VaultId) {
    let room = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    let thing = mush_core::ObjKind::Thing;
    let made = rig.tw.world_mut().create(thing, "chest", GOD, Some(room));
    let made = made.expect("a chest");
    let line = format!("@vault/create chest=container:#{} owner={owner}", made.0);
    let out = run(&mut rig.tw, GOD, &line);
    let backing = mush_economy::CustodyRef::Container(made);
    let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
    let vault = economy
        .expect("the economy")
        .snapshot()
        .vault_by_backing(&backing);
    let vault = vault.unwrap_or_else(|| panic!("{out}")).id;
    (made, vault)
}

/// **What can be done with a vault, and with the things in it, is what its commands do** (doc 53c §3.19,
/// part a). A vault that is opened, frozen, handed over or closed is told to who has it and who had it,
/// and so is a thing that is taken out of it.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)] // one story, in order
async fn the_vaults_of_a_player_answer_as_their_commands_do() {
    let mut rig = stocked();
    let mut heard = Heard::default();
    let owner = with_account(&mut rig, "Owner", 91);
    let heir = with_account(&mut rig, "Heir", 92);
    at_the_exchange(&mut rig, owner);
    let _ = heard.all(&mut rig);
    assert_eq!(agree(&mut rig, owner)["vaults"]["total"], 0);

    // ---- (1) A locker, which stays ----
    let _ = run(&mut rig.tw, owner, "+locker/open");
    let locker = locker_vault(&rig, owner).expect("a locker");
    let of = |who| told(&[(who, "vaults"), (who, "lots")]);
    assert_eq!(heard.all(&mut rig), of(owner));
    let seen = agree(&mut rig, owner);
    let row = only(&seen, "vaults");
    for (key, value) in [
        ("vault_id", json!(locker.0)),
        ("vault_name", json!("locker at ceres")),
        ("kind", json!("locker")),
        ("hull_id", Value::Null),
        ("last_seen", Value::Null),
        ("status", json!("active")),
        ("has_goods", json!(false)),
        ("can_close", json!(false)),
        (
            "close_blocked_text",
            json!(tacsim::port::vault_use::CLOSE_LOCKER),
        ),
        ("is_personal", json!(true)),
    ] {
        assert_eq!(row[key], value, "{key}: {row}");
    }
    seed_pool(&mut rig, locker, "metals", 3, LotId(0xa1));
    let seen = agree(&mut rig, owner);
    assert_eq!(only(&seen, "vaults")["has_goods"], true, "{seen}");

    // ---- (2) A chest with a thing in it, and somebody who hides there with a purse ----
    let (made, vault) = chest(&mut rig, owner);
    assert_eq!(heard.all(&mut rig), of(owner));
    let thing = mush_core::ObjKind::Thing;
    let world = rig.tw.world_mut();
    let ring = world.create(thing, "ring", owner, Some(made));
    let ring = ring.expect("a ring");
    world.move_to(heir, made).expect("into the chest");
    let purse = world.create(thing, "purse", heir, Some(heir));
    let purse = purse.expect("a purse");
    let seen = agree(&mut rig, owner);
    assert_eq!(seen["vaults"]["total"], 2);
    let row = vault_row(&seen, vault).clone();
    assert_eq!(
        (&row["kind"], &row["can_close"]),
        (&json!("other"), &json!(false))
    );
    let [object] = &row["objects"]["rows"].as_array().expect("the things")[..] else {
        panic!("neither a person nor what they carry is a thing in a vault: {row}");
    };
    assert_eq!(object["object_id"], ring.to_string());
    assert_eq!(object["object_name"], "ring");
    let shown = run(&mut rig.tw, owner, &format!("@vault/show {}", vault.0));
    assert!(
        shown.contains("ring") && !shown.contains("purse"),
        "{shown}"
    );
    let line = format!("@vault/withdraw {purse}={}", vault.0);
    let _ = run(&mut rig.tw, owner, &line);
    let held_by = rig.tw.world().get(purse).and_then(|o| o.location);
    assert_eq!(held_by, Some(heir), "nobody takes it out of their hands");
    at_the_exchange(&mut rig, heir);

    // ---- (3) Frozen by staff: nothing comes out ----
    let _ = run(&mut rig.tw, GOD, &format!("@vault/freeze {}", vault.0));
    assert_eq!(heard.all(&mut rig), of(owner));
    let seen = agree(&mut rig, owner);
    let frozen = vault_row(&seen, vault);
    assert_eq!(frozen["status"], "frozen");
    assert_eq!(frozen["objects"]["rows"][0]["can_withdraw"], false);
    let _ = run(&mut rig.tw, GOD, &format!("@vault/unfreeze {}", vault.0));
    assert_eq!(heard.all(&mut rig), of(owner));

    // ---- (4) Handed to somebody else, and back ----
    for (to, from) in [(heir, owner), (owner, heir)] {
        let to = mush_org::PrincipalId::Object(to);
        assert!(staff_hand(&mut rig, |ctx| {
            mush_economy::rehome_vault(ctx, vault, to, None, "chest".into())
        }));
        let mut both = [of(owner), of(heir)].concat();
        both.sort();
        assert_eq!(heard.all(&mut rig), both, "who had it is told too");
        assert_eq!(
            agree(&mut rig, from)["vaults"]["total"],
            usize::from(from == owner)
        );
    }

    // ---- (5) Taken out, and the empty chest closed ----
    let mut inside = object.clone();
    inside["vault_id"] = row["vault_id"].clone();
    let _ = press(&mut rig, owner, &inside, (OBJECTS, "withdraw"));
    assert_eq!(
        rig.tw.world().get(ring).and_then(|o| o.location),
        Some(owner)
    );
    assert_eq!(heard.all(&mut rig), of(owner));
    let seen = agree(&mut rig, owner);
    let row = vault_row(&seen, vault).clone();
    assert_eq!(row["objects"]["total"], 0);
    let _ = press(&mut rig, owner, &row, ("vaults", "close"));
    assert_eq!(heard.all(&mut rig), of(owner));
    assert_eq!(agree(&mut rig, owner)["vaults"]["total"], 1);
    assert_eq!(agree(&mut rig, heir)["vaults"]["total"], 0);
}

/// **The cargo of a lost ship is brought in from a list** (doc 53c §3.19, part a, and Q-53-37): the feed
/// says where she was last seen, which lots can come in and where to. One who may look into her hold for
/// an organization knows that she is lost, and not where.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)] // one story, in order
async fn the_cargo_of_a_lost_ship_is_offered_as_its_command_takes_it() {
    use crate::salvage_recover_cl48::lose;
    let mut rig = stocked();
    let (owner, row) = crate::hull_resale_ex2::owner_of_her(&mut rig, "Owner", 93, "Grey Tern");
    let hold = crate::driving_rig::hold_vault_of(&rig.tw, &row);
    let hull = format!("#{}", row.hull);
    let [first, second] = [0xb1, 0xb2].map(LotId);
    for lot in [first, second] {
        seed_lot(&mut rig, hold, "metals", 2, lot);
    }
    read_lots_again(&mut rig.tw);
    let seen = agree(&mut rig, owner);
    let ship = vault_row(&seen, hold);
    assert_eq!(
        (&ship["kind"], &ship["hull_id"]),
        (&json!("hold"), &json!(hull))
    );
    assert_eq!(lot_row(&seen, first)["can_recover"], Value::Null);
    assert_eq!(lot_row(&seen, first)["recover_into"], Value::Null);

    // ---- (1) Lost, with no other vault to bring anything to ----
    lose(&mut rig, owner, &row, 9_200);
    read_lots_again(&mut rig.tw);
    let sections = ["vaults", "lots"];
    let seen = finance(&mut rig, owner, &sections);
    let ship = vault_row(&seen, hold);
    assert_eq!(ship["kind"], "lost_ship");
    assert_eq!(ship["hull_name"], "Grey Tern");
    let from = json!({ "site": null, "place_name": "Ceres Freeport" });
    assert_eq!(ship["last_seen"], from, "she had passed no waypoint");
    let lot = lot_row(&seen, first);
    assert_eq!(lot["lost_ship_id"], hull);
    assert_eq!(
        (&lot["can_recover"], &lot["recover_into"]),
        (&json!(false), &json!([]))
    );
    let why = lot["recover_blocked_text"]
        .as_str()
        .expect("why")
        .to_owned();
    assert!(why.contains("+locker/open"), "{why}");

    // ---- (2) From the port of the locker, and from nowhere else ----
    let _ = run(&mut rig.tw, owner, "+locker/open");
    let locker = locker_vault(&rig, owner).expect("a locker");
    teleport(&mut rig.tw, owner, mush_core::LIMBO);
    assert_eq!(
        lot_row(&agree(&mut rig, owner), first)["can_recover"],
        false
    );
    at_the_exchange(&mut rig, owner);
    let seen = agree(&mut rig, owner);
    let lot = lot_row(&seen, first).clone();
    let into = json!([{ "vault_id": locker.0, "vault_name": "locker at ceres" }]);
    assert_eq!(lot["recover_into"], into);
    // A thing in the locker shows a client what can be taken out of a vault.
    let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
    let kept_in = economy.and_then(|e| e.snapshot().vault(locker)?.backing.object());
    let thing = mush_core::ObjKind::Thing;
    let ring = rig.tw.world_mut().create(thing, "ring", owner, kept_in);
    let ring = ring.expect("a ring");
    let sample = finance(&mut rig, owner, &sections);
    let kept = &vault_row(&sample, locker)["objects"]["rows"][0];
    assert_eq!(kept["object_id"], ring.to_string());
    let shown = ["/lots/rows/0/recover_into", "/vaults/rows"];
    crate::port_sample::hold_sample("port_finance_lost_ship.json", &sample, &shown)
        .expect("the sample");
    let _ = press(&mut rig, owner, &lot, ("lots", "recover"));
    read_lots_again(&mut rig.tw);
    let seen = agree(&mut rig, owner);
    assert_eq!(lot_row(&seen, first)["vault_id"], locker.0);
    assert_eq!(lot_row(&seen, first)["can_recover"], Value::Null);

    // ---- (3) Frozen by staff: what lies there stays there ----
    let _ = run(&mut rig.tw, GOD, &format!("@vault/freeze {}", hold.0));
    let seen = agree(&mut rig, owner);
    assert_eq!(vault_row(&seen, hold)["kind"], "lost_ship");
    assert_eq!(
        lot_row(&seen, second)["recover_blocked_text"],
        mush_inventory::salvage::RECOVER_STOPPED
    );
    let _ = run(&mut rig.tw, GOD, &format!("@vault/unfreeze {}", hold.0));
    let stranded = lot_row(&agree(&mut rig, owner), second).clone();
    assert_eq!(stranded["can_recover"], true, "{stranded}");

    // ---- (4) Staff put her at a berth, where she is not lost, and take her away again ----
    let mut heard = Heard::default();
    let _ = heard.all(&mut rig);
    let berth = crate::driving_rig::port_map(&rig.tw, "ceres_port").domain;
    let berth = berth.expect("a domain");
    for (line, kind) in [
        (format!("@spatial/place/domain {hull}={berth}"), "hold"),
        (format!("@spatial/unplace {hull}"), "lost_ship"),
    ] {
        let out = run(&mut rig.tw, GOD, &line);
        let news = told(&[(owner, "vaults"), (owner, "lots")]);
        assert_eq!(heard.all(&mut rig), news, "{line}: {out}");
        let seen = agree(&mut rig, owner);
        assert_eq!(vault_row(&seen, hold)["kind"], kind, "{line}: {out}");
        let is_lost = kind == "lost_ship";
        let lot = lot_row(&seen, second);
        assert_eq!(lot["can_recover"].is_boolean(), is_lost, "{lot}");
        if !is_lost {
            let shown = json!({ "vaults": { "rows": stranded["recover_into"] } });
            let line = filled(
                "@salvage/recover {ship}/{vault}/{lot}={into}",
                &shown,
                &stranded,
                &stranded,
            );
            let out = run(&mut rig.tw, owner, &line);
            assert!(out.contains("There is no such wreck."), "{out}");
        }
    }

    // ---- (5) An order's escrow is no place for cargo, so it is no reason either ----
    assert!(staff_hand(&mut rig, |ctx| {
        let staff = mush_org::PrincipalId::Object(GOD);
        mush_economy::rehome_vault(ctx, locker, staff, None, "a locker".into())
    }));
    order_at_the_yard(&mut rig, owner);
    let seen = finance(&mut rig, owner, &sections);
    assert_eq!(seen["vaults"]["total"], 2, "{seen}");
    let lot = lot_row(&seen, second);
    assert_eq!(lot["recover_blocked_text"], why, "{lot}");

    // ---- (6) Who may look into her hold for an organization ----
    let viewer = with_account(&mut rig, "Viewer", 94);
    for line in [
        "@org/create Lark".to_owned(),
        format!("@org/grant #{}=Lark vault.view", viewer.0),
    ] {
        let _ = run(&mut rig.tw, GOD, &line);
    }
    let orgs = rig.tw.world().module_state::<mush_org::OrgStore>();
    let mut orgs = orgs.expect("the organizations").state().orgs();
    let lark = orgs.find(|org| org.name == "Lark").expect("Lark");
    let (lark, scope) = (
        mush_org::PrincipalId::Organization(lark.id),
        lark.root_scope,
    );
    drop(orgs);
    assert!(staff_hand(&mut rig, |ctx| {
        mush_economy::rehome_vault(ctx, hold, lark, Some(scope), "her hold".into())
    }));
    let seen = agree(&mut rig, viewer);
    let ship = only(&seen, "vaults");
    assert_eq!(
        (&ship["kind"], &ship["last_seen"]),
        (&json!("lost_ship"), &Value::Null)
    );
    assert_eq!(lot_row(&seen, second)["can_recover"], false);
    assert_eq!(finance(&mut rig, owner, &sections)["vaults"]["total"], 1);

    // ---- (7) Staff send her on: she is under way, and so not lost ----
    let _ = heard.all(&mut rig);
    let next = crate::driving_rig::port_map(&rig.tw, "stickney_port").host;
    let next = next.expect("a place");
    let line = format!("@journey/divert {hull}=on #{next}:900");
    let out = run(&mut rig.tw, GOD, &line);
    let news = told(&[(viewer, "vaults"), (viewer, "lots")]);
    assert_eq!(heard.all(&mut rig), news, "{out}");
    assert_eq!(only(&agree(&mut rig, viewer), "vaults")["kind"], "hold");
}

/// `who` has an open order at the yard on Stickney, whose escrow is a vault of theirs, and is back.
fn order_at_the_yard(rig: &mut Rig, who: ObjId) {
    let yard = station_room(&rig.tw, "stickney_port", "room.p11_service");
    teleport(&mut rig.tw, who, yard);
    let out = crate::in3_order_contract::typed_in(rig, who, "+yard/order tv_escort", 1);
    at_the_exchange(rig, who);
    let seen = finance(rig, who, &["vaults"]);
    let mut kinds = rows(&seen, "vaults").iter().map(|row| &row["kind"]);
    assert!(kinds.any(|kind| kind == "order_escrow"), "{out}: {seen}");
}

/// The cargo of a ship under a charter of the Co-op is offered nowhere, in the words of the command,
/// also to a pilot whose first vault is the escrow of an order.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn the_cargo_of_a_lost_chartered_ship_is_not_offered() {
    let mut rig = stocked();
    let (pilot, row) = crate::hull_resale_ex2::captain(&mut rig, "Pilot", 95, "Salt Moth");
    let hold = crate::driving_rig::hold_vault_of(&rig.tw, &row);
    seed_lot(&mut rig, hold, "metals", 2, LotId(0xb3));
    crate::salvage_recover_cl48::lose(&mut rig, pilot, &row, 9_220);
    read_lots_again(&mut rig.tw);
    let line = tacsim::port::market::RECOVER_CHARTER_CARGO.replace("{name}", "Salt Moth");
    mint(&mut rig, pilot);
    order_at_the_yard(&mut rig, pilot);
    for vaults in [2, 3] {
        let seen = agree(&mut rig, pilot);
        assert_eq!(seen["vaults"]["total"], vaults, "{seen}");
        let lot = lot_row(&seen, LotId(0xb3));
        assert_eq!(lot["recover_blocked_text"], line);
        let _ = run(&mut rig.tw, pilot, "+locker/open");
    }
}

/// A thing that staff made and titled to `owner`, who has it in hand.
fn titled(rig: &mut Rig, name: &str, holder: ObjId, owner: &str) -> ObjId {
    let thing = mush_core::ObjKind::Thing;
    let made = rig.tw.world_mut().create(thing, name, GOD, Some(holder));
    let made = made.expect("a thing");
    let out = run(&mut rig.tw, GOD, &format!("@asset/title {made}={owner}"));
    assert!(out.contains("Title recorded"), "{out}");
    made
}

/// The row of `object`, if `who` has one.
fn asset_row(frame: &Value, object: ObjId) -> Option<&Value> {
    let mut rows = rows(frame, "assets").iter();
    rows.find(|row| row["object_id"] == object.to_string())
}

/// `line` as `who`, which is taken.
fn done(rig: &mut Rig, who: ObjId, line: &str, says: &str) -> String {
    let out = run(&mut rig.tw, who, line);
    assert!(out.contains(says), "{line}: {out}");
    out
}

/// **What the owner of a thing reads of it, and what the one who has it on loan does** (doc 53c §3.19,
/// part b). What is owed on it is told to the owner and to staff, and the other reads how many claims
/// there are. Each change is told to those whose own row reads differently after it, so a covert theft
/// report is told to its owner alone, when it is made and when it is lifted.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)] // one story, in order
async fn the_assets_of_a_player_answer_as_their_commands_do() {
    let mut rig = stocked();
    let mut heard = Heard::default();
    let [owner, mate, stranger] = [("Owner", 101), ("Mate", 102), ("Stranger", 103)]
        .map(|(name, seed)| with_account(&mut rig, name, seed));
    at_the_exchange(&mut rig, owner);
    let _ = heard.all(&mut rig);
    let of = |who: &[ObjId]| told(&who.iter().map(|who| (*who, "assets")).collect::<Vec<_>>());

    // ---- (1) A thing of their own, in hand and with nowhere to put it ----
    let sextant = titled(&mut rig, "sextant", owner, &format!("#{}", owner.0));
    assert_eq!(heard.all(&mut rig), of(&[owner]));
    let seen = agree(&mut rig, owner);
    let row = only(&seen, "assets");
    let person =
        |who: ObjId, name: &str| json!({ "kind": "object", "id": who.to_string(), "name": name });
    for (key, value) in [
        ("object_name", json!("sextant")),
        ("kind", json!("other")),
        ("owner", person(owner, "Owner")),
        ("is_personal", json!(true)),
        ("lifecycle", json!("active")),
        ("is_frozen", json!(false)),
        ("assignment", Value::Null),
        ("stolen", Value::Null),
        ("encumbrance_count", json!(0)),
        ("encumbrances", json!([])),
        ("can_assign", json!(true)),
        ("can_unassign", Value::Null),
        ("can_deposit", json!(false)),
        ("deposit_into", json!([])),
    ] {
        assert_eq!(row[key], value, "{key}: {row}");
    }
    let why = row["deposit_blocked_text"].as_str().expect("why");
    assert!(why.contains("+locker/open"), "{why}");
    assert_eq!(agree(&mut rig, stranger)["assets"]["total"], 0);

    // ---- (2) Into a locker and out again ----
    let _ = run(&mut rig.tw, owner, "+locker/open");
    let locker = locker_vault(&rig, owner).expect("a locker");
    let row = only(&agree(&mut rig, owner), "assets").clone();
    let into = json!([{
        "vault_id": locker.0, "vault_name": "locker at ceres", "contract_id": null,
    }]);
    assert_eq!(row["deposit_into"], into);
    let _ = press(&mut rig, owner, &row, ("assets", "deposit"));
    let seen = agree(&mut rig, owner);
    assert_eq!(
        only(&seen, "assets")["can_deposit"],
        false,
        "it is there now"
    );
    let line = format!("@vault/withdraw {sextant}={}", locker.0);
    let _ = done(&mut rig, owner, &line, "Withdrawn");

    // ---- (3) Lent to somebody who owns nothing ----
    let _ = heard.all(&mut rig);
    let line = format!(
        "@asset/assign {sextant}=#{} the night watch until=1900000000",
        mate.0
    );
    let _ = done(&mut rig, owner, &line, "Assigned");
    assert_eq!(heard.all(&mut rig), of(&[owner, mate]));
    let seen = agree(&mut rig, mate);
    let row = only(&seen, "assets");
    for (key, value) in [
        ("owner", person(owner, "Owner")),
        ("is_personal", json!(false)),
        (
            "assignment",
            json!({ "to": person(mate, "Mate"), "purpose": "the night watch", "until_utc": 1_900_000_000 }),
        ),
        ("encumbrance_count", json!(0)),
        ("encumbrances", Value::Null),
        ("can_assign", json!(false)),
        ("can_unassign", json!(false)),
        ("can_deposit", json!(false)),
    ] {
        assert_eq!(row[key], value, "{key}: {row}");
    }
    let seen = agree(&mut rig, owner);
    assert_eq!(only(&seen, "assets")["can_unassign"], true, "{seen}");

    // ---- (4) A debt on it: the owner reads to whom, and the other that there is one ----
    let line = format!("@asset/lien {sextant}=#{} 12500 tacsim.credit", stranger.0);
    let _ = done(&mut rig, GOD, &line, "Lien recorded");
    assert_eq!(heard.all(&mut rig), of(&[owner, mate]));
    let lien = json!({
        "kind": "lien",
        "to": person(stranger, "Stranger"),
        "amount_minor": 12_500,
        "amount_text": "125.00cr",
        "contract_id": null,
        "reason": null,
    });
    let row = only(&agree(&mut rig, owner), "assets").clone();
    assert_eq!(row["encumbrances"], json!([lien]));
    let lent = only(&agree(&mut rig, mate), "assets").clone();
    assert_eq!(lent["encumbrance_count"], 1);
    assert_eq!(lent["encumbrances"], Value::Null);
    assert!(!lent.to_string().contains("Stranger"), "{lent}");
    // One who is owed on it does not see it for that.
    assert_eq!(agree(&mut rig, stranger)["assets"]["total"], 0);

    // ---- (5) A covert report, made and lifted: the owner alone hears of it ----
    let line = format!("@asset/stolen {sextant}=covert taken from the bridge");
    let _ = done(&mut rig, owner, &line, "Reported stolen");
    assert_eq!(heard.all(&mut rig), of(&[owner]));
    let row = only(&agree(&mut rig, owner), "assets").clone();
    assert_eq!(row["stolen"]["visibility"], "covert");
    assert_eq!(row["stolen"]["reason"], "taken from the bridge");
    assert_eq!(row["encumbrance_count"], 2);
    assert_eq!(only(&agree(&mut rig, mate), "assets"), &lent);
    let sample = finance(&mut rig, owner, &["assets"]);
    let _ = done(
        &mut rig,
        GOD,
        &format!("@asset/release {sextant}=2"),
        "Claim released",
    );
    assert_eq!(heard.all(&mut rig), of(&[owner]));
    assert_eq!(only(&agree(&mut rig, mate), "assets"), &lent);
    // One that is no secret is told to both.
    let line = format!("@asset/stolen {sextant}=restricted taken from the bridge");
    let _ = done(&mut rig, owner, &line, "Reported stolen");
    assert_eq!(heard.all(&mut rig), of(&[owner, mate]));
    let seen = agree(&mut rig, mate);
    assert_eq!(only(&seen, "assets")["stolen"]["visibility"], "restricted");
    for _ in 0..2 {
        let _ = done(
            &mut rig,
            GOD,
            &format!("@asset/release {sextant}=1"),
            "Claim released",
        );
    }

    // ---- (6) Stopped by staff and let go again ----
    for (frozen, line) in [(true, ""), (false, "@asset/unfreeze")] {
        let _ = heard.all(&mut rig);
        if frozen {
            assert!(staff_hand(&mut rig, |ctx| {
                mush_economy::set_asset_frozen(ctx, sextant, true, Some("under review".into()))
            }));
        } else {
            let _ = done(&mut rig, GOD, &format!("{line} {sextant}"), "unfrozen");
        }
        assert_eq!(heard.all(&mut rig), of(&[owner, mate]));
        let seen = agree(&mut rig, owner);
        let row = only(&seen, "assets");
        assert_eq!(row["is_frozen"], frozen);
        assert_eq!(row["can_assign"], !frozen, "{row}");
        // Why is for staff.
        assert!(!row.to_string().contains("under review"), "{row}");
    }

    // ---- (7) Taken back, and written off ----
    let row = only(&agree(&mut rig, owner), "assets").clone();
    let _ = press(&mut rig, owner, &row, ("assets", "unassign"));
    assert_eq!(heard.all(&mut rig), of(&[owner, mate]));
    assert_eq!(agree(&mut rig, mate)["assets"]["total"], 0);
    let line = format!("@asset/writeoff {sextant}=lost overboard");
    let _ = done(&mut rig, owner, &line, "Written off");
    assert_eq!(heard.all(&mut rig), of(&[owner]));
    assert_eq!(agree(&mut rig, owner)["assets"]["total"], 0);

    let shown = [
        "/assets/rows/0/assignment",
        "/assets/rows/0/stolen",
        "/assets/rows/0/encumbrances",
    ];
    crate::port_sample::hold_sample("port_finance_assets.json", &sample, &shown)
        .expect("the sample");
}

/// **What an organization owns is told to those whom it lets assign or transfer it** (doc 53c §3.19, part
/// b), and what it owes to those who may spend for it. Staff read what anybody would, and the rest when
/// they ask.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn an_officer_reads_the_assets_of_their_organization() {
    let mut rig = stocked();
    let mut heard = Heard::default();
    let [officer, member, purser] = [("Officer", 111), ("Member", 112), ("Purser", 113)]
        .map(|(name, seed)| with_account(&mut rig, name, seed));
    for line in [
        "@org/create Lark".to_owned(),
        format!("@org/grant #{}=Lark asset.assign", officer.0),
        format!("@org/grant #{}=Lark vault.view", member.0),
        format!("@org/grant #{}=Lark economy.account.post", purser.0),
    ] {
        let out = run(&mut rig.tw, GOD, &line);
        assert!(!out.contains("Permission denied"), "{line}: {out}");
    }
    let orgs = rig.tw.world().module_state::<mush_org::OrgStore>();
    let mut orgs = orgs.expect("the organizations").state().orgs();
    let lark = orgs.find(|org| org.name == "Lark").expect("Lark");
    let (lark, scope) = (lark.id, lark.root_scope);
    drop(orgs);
    let _ = heard.all(&mut rig);
    let owner = format!("org:Lark scope={}", scope.0);
    let lamp = titled(&mut rig, "lamp", officer, &owner);
    assert_eq!(heard.all(&mut rig), told(&[(officer, "assets")]));
    let thing = mush_core::ObjKind::Thing;
    let lender = rig.tw.world_mut().create(thing, "Lender", GOD, None);
    let lender = lender.expect("a lender");
    let line = format!("@asset/lien {lamp}={lender} 100 tacsim.credit");
    let _ = done(&mut rig, GOD, &line, "Lien recorded");

    let seen = agree(&mut rig, officer);
    let row = only(&seen, "assets");
    let of_lark = json!({ "kind": "organization", "id": lark.0, "name": "Lark" });
    for (key, value) in [
        ("owner", of_lark),
        ("is_personal", json!(false)),
        ("encumbrance_count", json!(1)),
        ("encumbrances", Value::Null),
        ("can_assign", json!(true)),
    ] {
        assert_eq!(row[key], value, "{key}: {row}");
    }
    // To see it takes a right over it, and to read what is owed one over the money. Neither is enough
    // for the other.
    for who in [member, purser, GOD] {
        assert_eq!(agree(&mut rig, who)["assets"]["total"], 0, "#{}", who.0);
    }
    let line = format!("@org/grant #{}=Lark economy.account.post", officer.0);
    let _ = run(&mut rig.tw, GOD, &line);
    let seen = agree(&mut rig, officer);
    assert_eq!(
        only(&seen, "assets")["encumbrances"][0]["amount_minor"],
        100
    );
    let every = json!({ "sections": ["assets"], "include_every_organization": true });
    let all = crate::support::pull_feed(&mut rig.tw, GOD, PORT_FINANCE_FEED, every);
    if all["assets"]["truncated"] == false {
        assert!(asset_row(&all, lamp).is_some(), "{all}");
    }

    // One who is owed on it is no more, so it is stopped, and its officer hears of that.
    let _ = heard.all(&mut rig);
    rig.tw.world_mut().destroy(lender).expect("gone");
    let gone = mush_core::WorldEvent::ObjDestroyed { obj: lender };
    let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
    rig.tw
        .engine_mut()
        .emit_world_event(&gone, &mut out, &mut fx);
    assert_eq!(heard.all(&mut rig), told(&[(officer, "assets")]));
    let seen = agree(&mut rig, officer);
    assert_eq!(only(&seen, "assets")["is_frozen"], true);
}

/// **A thing that a contract asks for goes into the vault of the other party** (doc 53c §3.19, part b),
/// while the contract is in force, and the feed does not say what they call that vault. **A pilot of the
/// Co-op reads the ship that they fly**, and does not lend her.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn what_a_contract_asks_for_goes_into_the_vault_of_the_other_party() {
    let mut rig = stocked();
    let (buyer, store) = trader(&mut rig, "Buyer", 121);
    let seller = with_account(&mut rig, "Seller", 122);
    let crate_ = titled(&mut rig, "crate", seller, &format!("#{}", seller.0));
    let into = |rig: &mut Rig| {
        let seen = agree(rig, seller);
        asset_row(&seen, crate_).expect("theirs")["deposit_into"].clone()
    };
    assert_eq!(into(&mut rig), json!([]));
    let [pays, gets] = [buyer, seller].map(|who| {
        tacsim::port::credit::own_account(rig.tw.world(), who)
            .expect("an account")
            .id
    });
    let out = run(&mut rig.tw, buyer, "@contract/draft Delivery");
    let id: String = out
        .split_once('#')
        .map(|(_, rest)| rest.chars().take_while(char::is_ascii_digit).collect())
        .unwrap_or_else(|| panic!("the contract: {out}"));
    for (who, line) in [
        (buyer, format!("party {id}=#{}", seller.0)),
        (buyer, format!("pay {id}={} 100", pays.0)),
        (buyer, format!("split {id}={} 100", gets.0)),
        (buyer, format!("remainder {id}={}", pays.0)),
        (
            buyer,
            format!("condition {id}=deposit {crate_} {}", store.0),
        ),
        (buyer, format!("offer {id}")),
        (buyer, format!("accept {id}")),
    ] {
        let _ = run(&mut rig.tw, who, &format!("@contract/{line}"));
    }
    assert_eq!(into(&mut rig), json!([]), "it is not in force yet");
    let _ = run(&mut rig.tw, seller, &format!("@contract/accept {id}"));
    let number: u64 = id.parse().expect("a number");
    let asked = json!([{ "vault_id": store.0, "vault_name": null, "contract_id": number }]);
    assert_eq!(into(&mut rig), asked);
    // Out of their hands it goes nowhere, and they read why.
    rig.tw
        .world_mut()
        .move_to(crate_, mush_core::LIMBO)
        .expect("away");
    let seen = agree(&mut rig, seller);
    let row = asset_row(&seen, crate_).expect("theirs");
    let why = row["deposit_blocked_text"].as_str().expect("why");
    assert!(why.contains("in your hands"), "{why}");
    rig.tw.world_mut().move_to(crate_, seller).expect("back");
    let row = asset_row(&agree(&mut rig, seller), crate_)
        .expect("theirs")
        .clone();
    let out = press(&mut rig, seller, &row, ("assets", "deposit"));
    assert!(out.contains("Deposited"), "{out}");
}

/// A ship is refused by every vault: she is placed, and not carried. **A pilot of the Co-op flies her by a
/// charter and not by an assignment**, so `@asset/show` does not know her for them, and there is no row.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_ship_is_put_into_no_vault() {
    let mut rig = stocked();
    let (pilot, row) = crate::hull_resale_ex2::captain(&mut rig, "Pilot", 132, "Salt Moth");
    assert_eq!(agree(&mut rig, pilot)["assets"]["total"], 0);
    let line = format!("@asset/show #{}", row.hull);
    let _ = done(&mut rig, pilot, &line, "No such asset.");
    let (owner, row) = crate::hull_resale_ex2::owner_of_her(&mut rig, "Owner", 131, "Grey Tern");
    let hull = ObjId(row.hull);
    let seen = agree(&mut rig, owner);
    let ship = asset_row(&seen, hull).expect("her ship");
    assert_eq!(
        (&ship["kind"], &ship["is_personal"], &ship["can_assign"]),
        (&json!("ship"), &json!(true), &json!(true))
    );
    assert_eq!(ship["can_deposit"], false, "{ship}");
    // Beside her too.
    let here = rig.tw.world().get(hull).and_then(|o| o.location);
    if let Some(here) = here {
        teleport(&mut rig.tw, owner, here);
        let seen = agree(&mut rig, owner);
        assert_eq!(asset_row(&seen, hull).expect("hers")["can_deposit"], false);
    }
}
