//! **What a run of a quest does not count, and what the player hears of it**: goods that were bought into
//! a locker, and trades with a person.

use super::onboarding_quests::{giver, pump, visit};
use super::quest_followups::{accept, amend, enrolled};
use super::*;
use mush_market::{ListingId, MarketStore, QuoteId};
use mush_org::PrincipalId;
use serde_json::{Value, json};

const METALS: &str = "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery";
const HULL: &str = "tacsim.quests.first_steps/quest.oduya_first_hull";

fn market(rig: &Rig) -> &MarketStore {
    rig.tw.world().module_state().expect("a market")
}

fn exchange(rig: &mut Rig, who: ObjId) {
    let room = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    teleport(&mut rig.tw, who, room);
}

/// Opens `who`'s locker at Ceres.
fn locker(rig: &mut Rig, who: ObjId) -> VaultId {
    exchange(rig, who);
    let out = run(&mut rig.tw, who, "+locker/open");
    let venue = mush_market::MarketId::new("ceres").unwrap();
    let locker = tacsim::port::locker::locker_of(rig.tw.world(), who, &venue);
    VaultId(locker.unwrap_or_else(|| panic!("{out}")).vault)
}

/// Lands what a trade queued and lets it settle. What `who` hears meanwhile.
fn settle(rig: &mut Rig, queued: &[AuthoritativeSubmit], who: ObjId) -> String {
    let mut heard = String::new();
    let mut queued = queued.to_vec();
    for _ in 0..6 {
        for submit in &queued {
            let events = land_announcing(rig, submit).unwrap_or_default();
            heard += &format!("{}\n", said(&rig.tw, &events, who));
        }
        let next = ic_now(&rig.tw) + 61;
        let (events, more) = advance_to(rig, next);
        heard += &format!("{}\n", said(&rig.tw, &events, who));
        queued = more;
    }
    heard
}

/// Buys `quantity` of `listing` into `vault`, else where a purchase goes by itself. What the buyer hears.
fn buy(
    rig: &mut Rig,
    who: ObjId,
    listing: ListingId,
    quantity: u64,
    vault: Option<VaultId>,
) -> String {
    let queued = take(rig, who, listing, quantity, vault);
    settle(rig, &queued, who)
}

fn take(
    rig: &mut Rig,
    who: ObjId,
    listing: ListingId,
    quantity: u64,
    vault: Option<VaultId>,
) -> Vec<AuthoritativeSubmit> {
    exchange(rig, who);
    let out = run(
        &mut rig.tw,
        who,
        &format!("+market/quote {listing}={quantity}"),
    );
    let own = PrincipalId::Object(who);
    let quote: Option<QuoteId> = market(rig).quotes_of_buyer(&own).map(|q| q.id).max();
    let quote = quote.unwrap_or_else(|| panic!("{out}"));
    let into = vault.map_or_else(String::new, |vault| format!("={}", vault.0));
    let (out, queued) = command(rig, who, &format!("+market/accept {quote}{into}"));
    assert_eq!(queued.len(), 1, "{out}");
    queued
}

fn metals(rig: &Rig) -> ListingId {
    let vault = port_map(&rig.tw, "ceres_port").vendors[&cid("freeport_exchange")].vault;
    let ask = market(rig).lot_listing_of(EndpointRef(VaultId(vault)), &cid("metals"));
    ask.expect("the exchange sells metals")
}

fn steps(rig: &mut Rig, actor: ObjId) -> Vec<Value> {
    let shown = support::pull_feed(&mut rig.tw, actor, "tacsim.quests", json!({}));
    let steps = shown["active"][0]["checkpoints"].as_array();
    steps.expect("a quest under way").clone()
}

fn numbers(step: &Value) -> Value {
    let progress = &step["progress"];
    json!([
        progress["have"],
        progress["need"],
        progress["pending"],
        progress["stage"]
    ])
}

/// What a check with the giver refuses with.
fn refused(rig: &mut Rig, actor: ObjId, npc: ObjId, quest: &str) -> String {
    visit(rig, actor, npc);
    let check = format!("+quest/check #{}={quest}", npc.0);
    let (out, queued) = command(rig, actor, &check);
    assert!(queued.is_empty(), "{out}");
    out
}

/// **A run counts what went into the hold of a ship, and a purchase alone what went into a locker too.**
/// The player hears of it when the payment settles, once, also over a restart, and a check says why.
#[test]
fn a_run_counts_no_goods_in_a_locker_and_says_so_once() {
    const SAID: &str = "Your 20 t of metal concentrate went to your locker at Ceres Freeport, so they do not count for the delivery to Stickney Yards. For that, buy into the hold of a ship docked at Ceres Freeport.";
    const WHY: &str = "Your 20 t of metal concentrate do not count: they went to your locker. Buy 20 t of metal concentrate into the hold of a ship docked at Ceres Freeport.";
    let (mut rig, actor, _, ilse) = enrolled("LockerBuyer", 851, METALS);
    let stored = locker(&mut rig, actor);
    let ask = metals(&rig);
    let early = buy(&mut rig, actor, ask, 1, Some(stored));
    assert!(!early.contains("do not count"), "no run is open: {early}");
    let hold = {
        let row = tacsim::port::live_charter(rig.tw.world(), actor).unwrap();
        let hulls = port_map(&rig.tw, "ceres_port").hulls;
        let row = hulls.into_iter().find(|hull| hull.hull == row.hull.0);
        crate::voyage::hold_vault(&rig.tw, &row.unwrap())
    };
    visit(&mut rig, actor, ilse);
    accept(&mut rig, actor, ilse, METALS);
    pump(&mut rig);

    // The locker has 1 t already and takes 20.
    let out_of_it = format!("@inv/move {}/metals:1={}", stored.0, hold.0);
    let (_, queued) = command(&mut rig, actor, &out_of_it);
    land_quietly(&mut rig, &queued);
    let queued = take(&mut rig, actor, ask, 20, Some(stored));
    let agreed = steps(&mut rig, actor);
    assert_eq!(numbers(&agreed[0]), json!([0, 60, 20, null]));
    assert_eq!(numbers(&agreed[1]), json!([0, 60, 0, "buy"]), "agreed");
    let heard = settle(&mut rig, &queued, actor);
    assert_eq!(heard.matches(SAID).count(), 1, "{heard}");
    let few = steps(&mut rig, actor);
    assert_eq!(numbers(&few[1]), json!([0, 60, 0, "buy"]), "paid");
    assert!(
        !few[1].to_string().contains("your locker"),
        "far from enough"
    );

    let heard = buy(&mut rig, actor, ask, 40, Some(hold));
    assert!(!heard.contains("your locker"), "{heard}");
    let paid = steps(&mut rig, actor);
    assert_eq!(numbers(&paid[0]), json!([60, 60, 0, null]));
    assert_eq!(numbers(&paid[1]), json!([40, 60, 0, "buy"]), "paid");
    assert!(
        paid[1]["instructions"].as_str().unwrap().starts_with(WHY),
        "{paid:?}"
    );
    assert!(!paid[0].to_string().contains("do not count"), "{paid:?}");

    rig = reboot(rig, &[actor]);
    let heard = settle(&mut rig, &[], actor);
    assert!(!heard.contains("your locker"), "said again: {heard}");
    assert_eq!(steps(&mut rig, actor), paid);
    visit(&mut rig, actor, ilse);
    let (_, queued) = command(
        &mut rig,
        actor,
        &format!("+quest/check #{}={METALS}", ilse.0),
    );
    land_all(&mut rig, &queued);
    assert!(refused(&mut rig, actor, ilse, METALS).contains(WHY));

    let heard = buy(&mut rig, actor, ask, 20, Some(hold));
    assert!(!heard.contains("do not count"), "{heard}");
    let bought = steps(&mut rig, actor);
    assert_eq!(numbers(&bought[1]), json!([0, 60, 0, "sell"]));
    assert!(!bought[1].to_string().contains("do not count"));
    // The run wants no more of them, so a later purchase for the locker is not its business.
    let away = format!("@inv/move {}/metals:20={}", stored.0, hold.0);
    let (_, queued) = command(&mut rig, actor, &away);
    land_quietly(&mut rig, &queued);
    let heard = buy(&mut rig, actor, ask, 2, Some(stored));
    assert!(!heard.contains("do not count"), "{heard}");
    no_refused_writes(&rig.tw);
}

/// **A few early goods do not hide the reason for the rest.** Loading the goods out of the locker does not make
/// them count either, for the run is of what was bought into the hold.
#[test]
fn an_early_tonne_does_not_hide_what_went_into_the_locker() {
    const EARLY: &str = "Your 1 t of metal concentrate do not count: you bought them before you took this job. Buy 60 t again into the hold of a ship docked at Ceres Freeport.";
    const WHY: &str = "Your 20 t of metal concentrate do not count: they went to your locker. Buy 20 t of metal concentrate into the hold of a ship docked at Ceres Freeport.";
    let (mut rig, actor, _, ilse) = enrolled("EarlyTonne", 852, METALS);
    let stored = locker(&mut rig, actor);
    let ask = metals(&rig);
    let hold = {
        let row = tacsim::port::live_charter(rig.tw.world(), actor).unwrap();
        let hulls = port_map(&rig.tw, "ceres_port").hulls;
        let row = hulls.into_iter().find(|hull| hull.hull == row.hull.0);
        crate::voyage::hold_vault(&rig.tw, &row.unwrap())
    };
    let _ = buy(&mut rig, actor, ask, 1, Some(hold));
    visit(&mut rig, actor, ilse);
    accept(&mut rig, actor, ilse, METALS);
    pump(&mut rig);
    let told = |rig: &mut Rig| {
        steps(rig, actor)[1]["instructions"]
            .as_str()
            .unwrap()
            .to_owned()
    };
    let first = told(&mut rig);
    assert!(first.starts_with(EARLY), "{first}");
    let _ = buy(&mut rig, actor, ask, 20, Some(stored));
    let few = told(&mut rig);
    assert!(
        few.starts_with(EARLY),
        "20 t are not all that is missing: {few}"
    );

    let _ = buy(&mut rig, actor, ask, 40, Some(hold));
    let run = &steps(&mut rig, actor)[1];
    assert_eq!(numbers(run), json!([40, 60, 0, "buy"]));
    let why = told(&mut rig);
    assert!(why.starts_with(WHY), "{why}");
    let load = format!("@inv/move {}/metals:20={}", stored.0, hold.0);
    let (_, queued) = command(&mut rig, actor, &load);
    land_quietly(&mut rig, &queued);
    let run = &steps(&mut rig, actor)[1];
    assert_eq!(numbers(run), json!([40, 60, 0, "buy"]), "61 t are aboard");
    let why = told(&mut rig);
    assert!(why.starts_with(WHY), "{why}");
    no_refused_writes(&rig.tw);
}

/// Money on the account of `who`.
fn funded(rig: &mut Rig, who: ObjId) {
    let account = tacsim::port::credit::own_account(rig.tw.world(), who)
        .expect("an account")
        .id;
    let treasury = port_map(&rig.tw, "ceres_port").treasury.unwrap();
    let _ = run(
        &mut rig.tw,
        GOD,
        &format!("@econ/mint {treasury}={} 1000000", account.0),
    );
}

/// A person at the exchange of Ceres with money and a locker.
fn person(rig: &mut Rig, name: &str, seed: i64) -> (ObjId, VaultId) {
    let who = pilot(rig, name, seed);
    let _ = run(
        &mut rig.tw,
        GOD,
        &format!("@account/open #{}=tacsim.credit", who.0),
    );
    funded(rig, who);
    let stored = locker(rig, who);
    (who, stored)
}

/// The number of the listing that `line` posts.
fn posts(rig: &mut Rig, who: ObjId, line: &str) -> ListingId {
    let (out, queued) = command(rig, who, line);
    land_all(rig, &queued);
    let own = PrincipalId::Object(who);
    let listed = market(rig).personal_listings_of(&own).map(|l| l.id).max();
    listed.unwrap_or_else(|| panic!("{out}"))
}

/// Ilse's first quest, which asks for `objective` instead, taken by a new captain with money.
fn asked(rig: &mut Rig, name: &str, seed: i64, objective: &Value) -> (ObjId, VaultId, ObjId) {
    let (actor, hull) = passengers::charter(rig, name, seed, &format!("Ship of {name}"));
    funded(rig, actor);
    let ilse = giver(&rig.tw, "quest.oduya_first_hull");
    amend(rig, ilse, HULL, |terms| {
        terms["checkpoints"][0]["objective"] = objective.clone();
    });
    accept(rig, actor, ilse, HULL);
    pump(rig);
    (actor, crate::voyage::hold_vault(&rig.tw, &hull), ilse)
}

/// The check and the panel both say `why` to `actor`.
fn says(rig: &mut Rig, actor: ObjId, ilse: ObjId, why: &str) {
    let step = steps(rig, actor).remove(0);
    assert_eq!(step["progress"]["have"], 0, "{step}");
    let told = step["instructions"].as_str().unwrap();
    assert!(told.starts_with(why), "{step}");
    let out = refused(rig, actor, ilse, HULL);
    assert!(out.contains(why), "{out}");
}

/// **A purchase from a person counts for no quest, and the check says who the other side has to be.** The
/// feed says who posted a row, so a client can leave a person's row unmarked.
#[test]
fn a_purchase_from_a_person_says_who_counts() {
    const WHY: &str = "Your 3 t of metal concentrate do not count: a person sold them to you. Buy 3 t of metal concentrate from a port house or an organization at Ceres Freeport.";
    let mut rig = stocked();
    let (seller, theirs) = person(&mut rig, "Neighbor", 853);
    let buys = [
        json!({"kind": "market_purchase", "market": "ceres", "commodity": "metals", "quantity": 3}),
        json!({"kind": "trade", "origin": "ceres", "destination": "stickney", "commodity": "metals", "quantity": 3}),
    ];
    for ((n, name), objective) in (0_u32..).zip(["Hana", "Ravi"]).zip(buys) {
        let seed = 854 + i64::from(n);
        let (actor, hold, ilse) = asked(&mut rig, name, seed, &objective);
        assert!(!refused(&mut rig, actor, ilse, HULL).contains("a person"));
        let lot = LotId(0x851 + u64::from(n));
        seed_lot(&mut rig, theirs, "metals", 3, lot);
        exchange(&mut rig, seller);
        let ask = posts(&mut rig, seller, &format!("+market/post {lot} price=500"));
        exchange(&mut rig, actor);
        let frame = support::pull_feed(&mut rig.tw, actor, "port.trade", json!({}));
        let rows = frame["listings"].as_array().unwrap();
        let party = |id: ListingId| {
            let mut rows = rows.iter();
            rows.find(|row| row["id"] == id.0).map(|row| &row["party"])
        };
        assert_eq!(party(ask), Some(&json!("person")));
        assert_eq!(party(metals(&rig)), Some(&json!("house")));

        let _ = buy(&mut rig, actor, ask, 3, Some(hold));
        says(&mut rig, actor, ilse, WHY);
    }
    no_refused_writes(&rig.tw);
}

/// The stores of the organization Lark at the exchange of Ceres. `officer` may sell out of them for it.
fn stores_of_lark(rig: &mut Rig, officer: ObjId) -> VaultId {
    let room = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    let world = rig.tw.world_mut();
    let stores = world
        .create(mush_core::ObjKind::Thing, "Lark stores", GOD, Some(room))
        .expect("a container");
    let god = |rig: &mut Rig, line: String| {
        let out = run(&mut rig.tw, GOD, &line);
        let refused = ["Permission denied", "Usage"].map(|word| out.contains(word));
        assert_eq!(refused, [false; 2], "{line}: {out}");
    };
    god(rig, "@org/create Lark".to_owned());
    for right in ["economy.account.post", "vault.withdraw"] {
        god(rig, format!("@org/grant #{}=Lark {right}", officer.0));
    }
    god(rig, "@account/open org:Lark=tacsim.credit".to_owned());
    let orgs: &mush_org::OrgStore = rig.tw.world().module_state().expect("organizations");
    let lark = orgs.state().orgs().find(|org| org.name.as_str() == "Lark");
    let (owner, scope) = lark
        .map(|org| (PrincipalId::Organization(org.id), org.root_scope))
        .expect("Lark");
    god(
        rig,
        format!(
            "@vault/create Lark=container:#{} owner=org:Lark scope=#{}",
            stores.0, scope.0
        ),
    );
    let economy: &mush_economy::EconomyStore = rig.tw.world().module_state().expect("an economy");
    let account = economy.snapshot().accounts_of(&owner).next().expect("one");
    let account = account.id;
    let vault = economy.snapshot().vaults().find(|it| it.owner == owner);
    let vault = vault.expect("Lark's stores").id;
    // It pays the fee of its listing.
    let treasury = port_map(&rig.tw, "ceres_port").treasury.unwrap();
    god(rig, format!("@econ/mint {treasury}={} 100000", account.0));
    vault
}

/// **A sealed lot that an organization posted counts**, as a purchase from a house does, and its row says
/// who posted it.
#[test]
fn a_purchase_from_an_organization_counts() {
    let mut rig = stocked();
    let officer = pilot(&mut rig, "Officer", 861);
    let stores = stores_of_lark(&mut rig, officer);
    let purchase =
        json!({"kind": "market_purchase", "market": "ceres", "commodity": "metals", "quantity": 3});
    let (actor, hold, ilse) = asked(&mut rig, "Hana", 862, &purchase);
    let lot = LotId(0x861);
    seed_lot(&mut rig, stores, "metals", 3, lot);
    exchange(&mut rig, officer);
    let line = format!("+market/post {lot} price=500 as=Lark");
    let (listed, queued) = command(&mut rig, officer, &line);
    land_all(&mut rig, &queued);
    let id = listed.split("Listed for sale as #").nth(1);
    let id = id.and_then(|rest| {
        rest.split(|c: char| !c.is_ascii_digit())
            .next()?
            .parse()
            .ok()
    });
    let ask = ListingId(id.unwrap_or_else(|| panic!("{listed}")));
    exchange(&mut rig, actor);
    let frame = support::pull_feed(&mut rig.tw, actor, "port.trade", json!({}));
    let mut rows = frame["listings"].as_array().unwrap().iter();
    let row = rows
        .find(|row| row["id"] == ask.0)
        .expect("the row of Lark");
    assert_eq!(row["party"], "organization");

    let _ = buy(&mut rig, actor, ask, 3, Some(hold));
    let step = steps(&mut rig, actor).remove(0);
    assert_eq!(numbers(&step), json!([3, 3, 0, null]), "{step}");
    visit(&mut rig, actor, ilse);
    let check = format!("+quest/check #{}={HULL}", ilse.0);
    let (out, queued) = command(&mut rig, actor, &check);
    assert!(!queued.is_empty(), "{out}");
    no_refused_writes(&rig.tw);
}

/// A sale to a person counts for no quest either, and says so once it would have been enough.
#[test]
fn a_sale_to_a_person_says_who_counts() {
    const WHY: &str = "Your 4 t of metal ore do not count: you sold them to a person. Sell 4 t of metal ore to a port house or an organization at Ceres Freeport.";
    let mut rig = stocked();
    let (buyer, theirs) = person(&mut rig, "Neighbor", 856);
    let sale =
        json!({"kind": "market_sale", "market": "ceres", "commodity": "metal_ore", "quantity": 4});
    let (actor, hold, ilse) = asked(&mut rig, "Seller", 857, &sale);
    seed_pool(&mut rig, hold, "metal_ore", 8, LotId(0x859));
    exchange(&mut rig, buyer);
    let line = format!(
        "+market/bid tacsim:metal_ore qty=8 price=9000 into={}",
        theirs.0
    );
    let bid = posts(&mut rig, buyer, &line);
    let sell = |rig: &mut Rig, tonnes: u64| {
        exchange(rig, actor);
        let (out, queued) = command(rig, actor, &format!("+market/sell {bid}={tonnes}"));
        assert_eq!(queued.len(), 1, "{out}");
        let _ = settle(rig, &queued, actor);
    };
    sell(&mut rig, 3);
    let few = refused(&mut rig, actor, ilse, HULL);
    assert!(few.contains("Sell at least 4 t of"), "too few: {few}");
    sell(&mut rig, 1);
    says(&mut rig, actor, ilse, WHY);
    no_refused_writes(&rig.tw);
}
