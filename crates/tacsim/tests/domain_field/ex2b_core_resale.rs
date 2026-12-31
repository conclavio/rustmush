//! **Doc 48 unit EX.2b: a governed core resold to a player** (Q-48-47; Q-48-3's correction; the
//! core leg of Q-48-52), by the players' own registered verbs, on the launch world.
//!
//! A governed core's title is a managed title: it changes hands only by its seller's private
//! offer to one named player (`+core/offer`), and the buyer's acceptance (`+core/accept`) is one
//! union in which the buyer's money is taken and split (the seller's net, the venue's cut, the
//! Registry's levy), the title passes and the core moves into the buyer's hands, or nothing does.
//! A ship with a governed core fitted sells the same way, her core's title and hers and her hold
//! in the one union.
//!
//! What staff do: top up wallets from the world's faucet and open the buyers' credit accounts
//! (the M8 world's standing practice), and, in the second story, put a lien on the ship and
//! release it (a claim the sale must respect). Nothing else is staff's.

use mush_core::ObjId;
use mush_industry::core_production::DieClass;
use mush_org::PrincipalId;
use serde_json::json;
use tacsim::hardware::sale::resale as r;
use tacsim::launch::end_user::END_USER_DONE;

use crate::excursions::{economy, god, run};
use crate::m8_end_user::{credit, fund};
use crate::m8_world::{M8World, m8_world_field, title_of};
use crate::port_feed_gates_core::{shop_agrees, told};

/// The head of a template, before its first `{`.
fn head(template: &str) -> &str {
    template.split('{').next().expect("a head")
}

/// Where `thing` is.
fn place_of(world: &M8World, thing: ObjId) -> Option<ObjId> {
    world.rig.tw.world().get(thing).and_then(|o| o.location)
}

/// An account's posted balance.
fn balance(world: &M8World, account: mush_economy::AccountId) -> i64 {
    economy(&world.rig.tw)
        .snapshot()
        .account(account)
        .expect("the account")
        .posted_balance
        .minor()
}

/// A second character, with a gateway account and a credit account of their own.
fn player(world: &mut M8World, name: &str, seed: i64) -> ObjId {
    let who = world.rig.tw.spawn_player(name);
    crate::excursions::with_account(&mut world.rig, who, name, seed);
    god(
        &mut world.rig,
        &format!("@account/open #{}=tacsim.credit", who.0),
    );
    who
}

/// `who` types `line` and every submission it queues lands; what was said, and each landing's
/// receipt or refusal.
fn says(
    world: &mut M8World,
    who: ObjId,
    line: &str,
) -> (String, Vec<Result<Option<String>, String>>) {
    let (out, queued) = crate::excursions::command(&mut world.rig, who, line);
    let landed = queued
        .iter()
        .map(|submit| crate::excursions::land_announced(&mut world.rig, submit))
        .collect();
    (out, landed)
}

/// The one receipt a line's one landing gave.
fn landed_one(line: &str, landed: &[Result<Option<String>, String>]) -> String {
    match landed {
        [Ok(Some(receipt))] => receipt.clone(),
        other => panic!("{line}: one landing with a receipt, not {other:?}"),
    }
}

/// The resale's split at the provisional rates: (venue, levy, seller).
fn split(price: i64) -> (i64, i64, i64) {
    use mush_economy::registry_filing::core_sale::resale::{LEVY_PERMILLE, VENUE_PERMILLE};
    let venue = price * i64::from(VENUE_PERMILLE) / 1_000;
    let levy = price * i64::from(LEVY_PERMILLE) / 1_000;
    (venue, levy, price - venue - levy)
}

/// **A stored core is resold to the one player its seller names**, by their own verbs:
///
/// 1. the pilot offers the core in their hands to a buyer at a price: one offer record, and
///    nothing moves or is held;
/// 2. a third party is refused, by the verb and by the action itself (the provider reads the
///    offer's named buyer), nothing paid or moved;
/// 3. the buyer reads the offer and accepts it: in one union the buyer's account pays the price
///    (the pilot their net, the venue its cut, the Registry its levy), the core's title is the
///    buyer's and the core is in the buyer's hands; one economy receipt and one kernel record,
///    the offer gone, and the fitting shop's buy-back family untouched;
/// 4. a restart replays the resale and pairs the records; the pilot can no longer offer the
///    core, and the buyer can.
#[test]
fn ex2b_a_stored_core_is_resold_to_the_player_its_seller_names() {
    let mut world = m8_world_field(("ahuna", "ahuna_port"), 2);
    let pilot = world.pilot;
    fund(&mut world, pilot, 9_000_000);
    let (payer, _) = credit(&world, pilot);
    let done = run(&mut world.rig.tw, pilot, "+enduser/apply go");
    assert!(done.contains(head(END_USER_DONE)), "{done}");
    let (_, core) = world.integrate(pilot, payer, DieClass::I);
    assert_eq!(place_of(&world, core), Some(pilot), "in the pilot's hands");
    let buyer = player(&mut world, "Corvina", 9_101);
    let third = player(&mut world, "Tertia", 9_102);
    fund(&mut world, buyer, 1_000_000);
    fund(&mut world, third, 1_000_000);
    let venue = world.deployment.venue.recipient.account;
    let levy = world.deployment.registry.account;
    let price = 500_000;
    let (cut, tax, net) = split(price);
    let accounts = |world: &M8World| {
        [
            credit(world, pilot).1,
            credit(world, buyer).1,
            credit(world, third).1,
            balance(world, venue),
            balance(world, levy),
        ]
    };

    // 1. The offer: one record, nothing moved.
    let before = accounts(&world);
    let title = title_of(&world, core);
    let _ = told(&mut world);
    let shop = shop_agrees(&mut world, pilot);
    assert_eq!(shop["cores"][0]["can_offer"], true, "{shop}");
    assert_eq!(shop["offers"]["total"], 0, "{shop}");
    let line = format!("+core/offer #{}=#{} price={price}", core.0, buyer.0);
    let (out, landed) = says(&mut world, pilot, &line);
    let receipt = landed_one(&line, &landed);
    assert!(
        receipt.contains(head(r::RESALE_OFFERED)),
        "{out} / {receipt}"
    );
    assert_eq!(world.rows(r::OFFER_FAMILY).len(), 1);
    assert_eq!(accounts(&world), before, "an offer pays and holds nothing");
    assert_eq!(title_of(&world, core), title, "nor moves the title");
    assert_eq!(place_of(&world, core), Some(pilot));
    let listed = run(&mut world.rig.tw, buyer, "+core/offers");
    assert!(listed.contains(&format!("Core #{}", core.0)), "{listed}");
    // CL.0: the buyer's row offers the command that states the terms; the seller's offers none.
    for (who, offers) in [
        (buyer, vec![format!("+core/accept #{}", core.0)]),
        (pilot, Vec::new()),
    ] {
        let events = world.rig.tw.run(who, "+core/offers");
        assert_eq!(mush_testkit::offered(&events), offers);
    }
    // A client is shown the offer from either side with its own act (doc 53 unit CL.23), the two of
    // them are told that it was made, and nobody else hears of it.
    let mut named = vec![pilot, buyer];
    named.sort_unstable();
    assert_eq!(told(&mut world), named, "the offer is made");
    let theirs = shop_agrees(&mut world, pilot)["offers"]["rows"][0].clone();
    assert_eq!(theirs["role"], "seller", "{theirs}");
    assert_eq!(theirs["can_withdraw"], true, "{theirs}");
    assert!(theirs["can_accept"].is_null(), "{theirs}");
    assert_eq!(theirs["seller_net_minor"], net, "{theirs}");
    let made = shop_agrees(&mut world, buyer)["offers"]["rows"][0].clone();
    assert_eq!(made["role"], "buyer", "{made}");
    assert_eq!(made["counterparty"]["id"], pilot.to_string(), "{made}");
    assert_eq!(
        [
            &made["price_minor"],
            &made["venue_cut_minor"],
            &made["levy_minor"]
        ],
        [price, cut, tax],
        "{made}"
    );
    assert!(made["can_withdraw"].is_null(), "{made}");
    assert_eq!(shop_agrees(&mut world, third)["offers"]["total"], 0);
    // The same offer stands for the buyer in `panel.offers`, and points at the row (unit CL.10a).
    let offered = world.rig.tw.panel_offers(buyer);
    let [offer] = offered.as_slice() else {
        panic!("one offer: {offered:?}");
    };
    assert_eq!(offer["verb"], "buy_core");
    // Both have the command that names these terms.
    let bound = |made: &serde_json::Value| {
        let command = made["accept_command"].as_str().expect("the command");
        command.to_owned()
    };
    let line = bound(&made);
    let terms = format!("{price}.{}", made["made_ic"]);
    assert_eq!(line, format!("+core/accept #{}={terms} go", core.0));
    assert_eq!(offer["command"], line);
    assert!(theirs["accept_command"].is_null(), "{theirs}");
    assert_eq!(offer["ends"]["at"], made["lapses_ic"]);
    let row = crate::support::row_of_offer(&mut world.rig.tw, buyer, offer);
    assert_eq!(row["price_minor"], price);
    for nobody in [pilot, third] {
        let theirs = world.rig.tw.panel_offers(nobody);
        assert!(theirs.is_empty(), "{theirs:?}");
    }

    // 2. A third party: the verb answers there is no offer for them, and the action itself,
    // typed straight to the provider, is refused. Nothing paid or moved.
    for verb in [
        format!("+core/accept #{}", core.0),
        format!("+core/accept #{}=go", core.0),
        line.clone(),
    ] {
        let (out, landed) = says(&mut world, third, &verb);
        assert!(out.contains(r::RESALE_NO_OFFER), "{verb}: {out}");
        assert!(landed.is_empty(), "{verb}: nothing submitted");
    }
    let accepts = |made: &serde_json::Value| json!({"core": core.0, "price_minor": made["price_minor"], "made_ic": made["made_ic"]});
    let refused = world.try_perform("tacsim", r::RESALE_ACTION, third, accepts(&made));
    assert!(
        refused.is_err(),
        "the provider refuses a third party: {refused:?}"
    );
    assert_eq!(accounts(&world), before);
    assert_eq!(place_of(&world, core), Some(pilot));
    assert_eq!(title_of(&world, core), title);

    // Doc 48e (48d H-07): a stored core changes hands where buyer and seller both stand.
    let away = crate::driving_rig::station_room(&world.rig.tw, "ceres_port", "room.c07_exchange");
    crate::driving_rig::teleport(&mut world.rig.tw, buyer, away);
    let (out, landed) = says(&mut world, buyer, &line);
    assert!(
        out.contains(r::RESALE_APART),
        "apart, nothing changes hands: {out}"
    );
    assert!(landed.is_empty(), "nothing submitted apart");
    let apart = shop_agrees(&mut world, buyer)["offers"]["rows"][0].clone();
    assert_eq!(apart["can_accept"], false, "{apart}");
    let room = place_of(&world, pilot).expect("the seller's room");
    crate::driving_rig::teleport(&mut world.rig.tw, buyer, room);

    // Unit OE: a second later the seller asks another price, and then the first one again. The buyer
    // accepted neither: they read the price that stands, and nothing is paid.
    let before = accounts(&world);
    for asked in [price + 1_000, price] {
        let now = world.rig.tw.world().now().saturating_add(2);
        world.rig.tw.set_now(now);
        let again = format!("+core/offer #{}=#{} price={asked}", core.0, buyer.0);
        let (_, landed) = says(&mut world, pilot, &again);
        let _ = landed_one(&again, &landed);
        let (out, landed) = says(&mut world, buyer, &line);
        let now = shop_agrees(&mut world, buyer)["offers"]["rows"][0].clone();
        let told = r::RESALE_OTHER_TERMS
            .replace("{price}", now["price_text"].as_str().expect("a price"))
            .replace("{object}", &core.0.to_string());
        assert_eq!(out.trim(), told);
        assert!(landed.is_empty(), "nothing submitted");
        // And a change after the command was taken is caught by the act itself.
        let refused = world.try_perform("tacsim", r::RESALE_ACTION, buyer, accepts(&made));
        assert!(refused.is_err(), "{refused:?}");
        assert_eq!(accounts(&world), before);
        assert_eq!(place_of(&world, core), Some(pilot));
        // Without the terms, the command shows them.
        let (out, landed) = says(&mut world, buyer, &format!("+core/accept #{}=go", core.0));
        assert!(out.contains(&bound(&now)), "{out}");
        assert!(landed.is_empty(), "the terms submit nothing");
    }
    let _ = told(&mut world);

    // 3. The buyer reads the offer, then accepts: one union.
    let (quote, landed) = says(&mut world, buyer, &format!("+core/accept #{}", core.0));
    assert!(landed.is_empty(), "a quote submits nothing");
    assert!(quote.contains(&format!("core #{}", core.0)), "{quote}");
    assert!(quote.contains(head(r::RESALE_HOW)), "{quote}");
    let made = shop_agrees(&mut world, buyer)["offers"]["rows"][0].clone();
    let line = bound(&made);
    assert!(quote.contains(&line), "{quote}");
    assert_eq!(made["can_accept"], true, "{made}");
    for money in [
        "price_text",
        "seller_net_text",
        "venue_cut_text",
        "levy_text",
    ] {
        let money = made[money].as_str().expect("money");
        assert!(quote.contains(money), "{money}: {quote}");
    }
    // R1-02-06: nobody takes it while no money moves, nor from a seller who cannot be paid, and such
    // a seller makes no offer.
    let staff = |world: &mut M8World, act: &dyn Fn(&mut mush_core::Ctx<'_>) -> bool| {
        assert!(crate::support::with_ctx(&mut world.rig.tw, act));
    };
    staff(&mut world, &|ctx| {
        mush_economy::set_economy_frozen(ctx, true)
    });
    let made = shop_agrees(&mut world, buyer)["offers"]["rows"][0].clone();
    let stopped = tacsim::port::credit::MONEY_STOPPED;
    assert_eq!(made["accept_blocked_text"], stopped, "{made}");
    staff(&mut world, &|ctx| {
        mush_economy::set_economy_frozen(ctx, false)
    });
    use mush_economy::AccountStatus::{Active, Frozen};
    staff(&mut world, &|ctx| {
        mush_economy::set_account_status(ctx, payer, Frozen)
    });
    let made = shop_agrees(&mut world, buyer)["offers"]["rows"][0].clone();
    assert_eq!(made["accept_blocked_text"], r::RESALE_UNPAYABLE, "{made}");
    let theirs = shop_agrees(&mut world, pilot);
    let refused = &theirs["cores"][0]["offer_blocked_text"];
    assert_eq!(refused, r::RESALE_NO_PAYEE, "{theirs}");
    staff(&mut world, &|ctx| {
        mush_economy::set_account_status(ctx, payer, Active)
    });
    let _ = told(&mut world);
    let events = world
        .rig
        .tw
        .run(buyer, &format!("+core/accept #{}", core.0));
    assert_eq!(
        mush_testkit::offered(&events),
        Vec::<String>::new(),
        "the terms answer the marked command; marking them would make a button that repeats it"
    );
    let (out, landed) = says(&mut world, buyer, &line);
    assert!(out.contains(head(r::RESALE_ACCEPTING)), "{out}");
    let receipt = landed_one(&line, &landed);
    assert!(receipt.contains("are yours"), "{receipt}");
    let sold = title_of(&world, core);
    assert_eq!(
        sold.title_owner,
        PrincipalId::Object(buyer),
        "the buyer's title"
    );
    assert!(
        sold.encumbrances.is_empty() && sold.scope.is_none(),
        "{sold:?}"
    );
    assert_eq!(sold.revision, title.revision + 1);
    assert_eq!(place_of(&world, core), Some(buyer), "in the buyer's hands");
    assert_eq!(
        accounts(&world),
        [
            before[0] + net,
            before[1] - price,
            before[2],
            before[3] + cut,
            before[4] + tax,
        ],
        "the buyer paid; the seller, the venue and the Registry were paid"
    );
    let receipts: Vec<_> = economy(&world.rig.tw)
        .core_resale_receipts()
        .expect("the audit is complete")
        .cloned()
        .collect();
    assert_eq!(receipts.len(), 1, "{receipts:?}");
    assert_eq!(
        (
            receipts[0].seller,
            receipts[0].buyer,
            receipts[0].core,
            receipts[0].hull,
            receipts[0].price.minor()
        ),
        (pilot, buyer, core, None, price)
    );
    let records = world.rows("core_resales");
    assert_eq!(records.len(), 1, "{records:?}");
    assert_eq!(records[0].get("buyer"), Some(&json!(buyer)));
    assert!(world.rows(r::OFFER_FAMILY).is_empty(), "the offer is taken");
    assert_eq!(told(&mut world), named, "the offer is taken");
    for who in named {
        assert_eq!(shop_agrees(&mut world, who)["offers"]["total"], 0);
    }
    assert!(
        world.rows("core_sales").is_empty(),
        "the buy-back's family is untouched"
    );

    // 4. A restart replays it; the pilot cannot offer the core again, and the buyer can.
    let commit = receipts[0].commit;
    let mut world = world.reboot();
    assert_eq!(title_of(&world, core), sold);
    assert_eq!(place_of(&world, core), Some(buyer));
    assert_eq!(
        economy(&world.rig.tw)
            .core_resale_receipt(commit)
            .expect("the audit is complete")
            .map(|r| (r.core, r.buyer)),
        Some((core, buyer))
    );
    let (out, landed) = says(
        &mut world,
        pilot,
        &format!("+core/offer #{}=#{} price={price}", core.0, third.0),
    );
    assert!(out.contains(r::RESALE_NOT_HELD), "{out}");
    assert!(landed.is_empty());
    let line = format!("+core/offer #{}=#{} price={price}", core.0, third.0);
    let (out, landed) = says(&mut world, buyer, &line);
    assert!(
        landed_one(&line, &landed).contains(head(r::RESALE_OFFERED)),
        "{out}"
    );
    // An offer that stands over a restart is read back.
    let mut world = world.reboot();
    let made = shop_agrees(&mut world, third)["offers"]["rows"][0].clone();
    assert_eq!(made["core_id"], core.to_string(), "{made}");
    let listed = run(&mut world.rig.tw, third, "+core/offers");
    assert!(listed.contains(&format!("Core #{}", core.0)), "{listed}");
    crate::excursions::no_refused_writes(&world.rig.tw);
}

/// **A ship with a governed core fitted sells only with her core, both or neither** (Q-48-52's
/// core leg). After CO.6's route to a cored ship:
///
/// 1. the exchange routes her to the private offer, and the core alone is refused (it is fitted:
///    offer her with it);
/// 2. the captain offers her, with her core, to a buyer;
/// 3. staff lien her: the acceptance is refused whole (the offer's state moved), and neither
///    her title nor her core's moves, nothing paid; released, the captain offers her again;
/// 4. the buyer accepts: in one union her title, her core's title and her hold are the buyer's,
///    the money split as a stored core's; nothing physical moves (the core stays in her); one
///    receipt naming the hull, one record;
/// 5. a restart pairs them and reads the same.
#[test]
fn ex2b_a_cored_ship_sells_with_her_core_both_or_neither() {
    let mut world = crate::co6_cored_ship::world();
    let captain = world.pilot;
    let (core, hull) = crate::co6_cored_ship::core_her(&mut world);
    let buyer = player(&mut world, "Corvina", 9_101);
    fund(&mut world, buyer, 10_000_000);
    let hold = || {
        let w = world.rig.tw.world();
        tacsim::port::ship::hull_view(w, hull)
            .and_then(|view| tacsim::port::ship::hold_vault(w, &view))
            .expect("her hold")
    };
    let hold = hold();
    let vault_owner = |world: &M8World| {
        economy(&world.rig.tw)
            .snapshot()
            .vault(hold)
            .map(|v| v.owner.clone())
    };
    assert_eq!(vault_owner(&world), Some(PrincipalId::Object(captain)));

    // 1. The exchange routes her to the private offer; the core alone is fitted.
    let out = run(
        &mut world.rig.tw,
        captain,
        &format!("+market/post #{} price=5000000", hull.0),
    );
    assert!(
        out.contains(
            &tacsim::port::hull_sale::HULL_CORED
                .replace("{name}", "Salt Moth")
                .replace("{n}", &hull.0.to_string())
        ),
        "{out}"
    );
    let (out, landed) = says(
        &mut world,
        captain,
        &format!("+core/offer #{}=#{} price=5000000", core.0, buyer.0),
    );
    assert!(out.contains(head(r::RESALE_FITTED)), "{out}");
    assert!(landed.is_empty());

    // 2. Her, with her core.
    let price = 6_000_000;
    let offer = format!("+core/offer #{}=#{} price={price}", hull.0, buyer.0);
    let (out, landed) = says(&mut world, captain, &offer);
    assert!(
        landed_one(&offer, &landed).contains("You offer the Salt Moth with her core"),
        "{out}"
    );
    let (her, its) = (title_of(&world, hull), title_of(&world, core));
    // The commands take the ship and not the core that is in her.
    let theirs = shop_agrees(&mut world, captain)["offers"]["rows"][0].clone();
    assert_eq!(theirs["object_id"], hull.to_string(), "{theirs}");
    assert_eq!(theirs["core_id"], core.to_string(), "{theirs}");
    assert_eq!(theirs["can_withdraw"], true, "{theirs}");

    // 3. A lien on her: the acceptance is refused whole; nothing moves, nothing is paid.
    god(
        &mut world.rig,
        &format!("@asset/lien #{}=#{} 100 tacsim.credit", hull.0, captain.0),
    );
    let wallets = (credit(&world, captain).1, credit(&world, buyer).1);
    let made = shop_agrees(&mut world, buyer)["offers"]["rows"][0].clone();
    let line = made["accept_command"].as_str().expect("the command");
    let (out, landed) = says(&mut world, buyer, line);
    assert!(out.contains(r::RESALE_CHANGED), "{out}");
    assert!(landed.is_empty());
    assert_eq!(made["accept_blocked_text"], r::RESALE_CHANGED, "{made}");
    let terms =
        json!({"core": core.0, "price_minor": made["price_minor"], "made_ic": made["made_ic"]});
    let refused = world.try_perform("tacsim", r::RESALE_ACTION, buyer, terms);
    assert!(refused.is_err(), "{refused:?}");
    assert_eq!(
        title_of(&world, hull).title_owner,
        PrincipalId::Object(captain)
    );
    assert_eq!(
        title_of(&world, core),
        its,
        "her core's title stays with her"
    );
    assert_eq!(
        (credit(&world, captain).1, credit(&world, buyer).1),
        wallets
    );
    god(&mut world.rig, &format!("@asset/release #{}=1", hull.0));
    let (out, landed) = says(&mut world, captain, &offer);
    let _ = landed_one(&offer, &landed);
    assert!(!out.is_empty());

    // 4. Accepted: both titles and her hold, in one union.
    let venue = world.deployment.venue.recipient.account;
    let levy = world.deployment.registry.account;
    let (cut, tax, net) = split(price);
    let before = (
        credit(&world, captain).1,
        credit(&world, buyer).1,
        balance(&world, venue),
        balance(&world, levy),
    );
    let (quote, landed) = says(&mut world, buyer, &format!("+core/accept #{}", hull.0));
    assert!(landed.is_empty());
    assert!(quote.contains("Salt Moth"), "{quote}");
    let made = shop_agrees(&mut world, buyer)["offers"]["rows"][0].clone();
    let line = made["accept_command"].as_str().expect("the command");
    assert!(line.starts_with(&format!("+core/accept #{}=", hull.0)));
    assert!(quote.contains(line), "{quote}");
    let number = |world: &M8World, who| {
        ["port.finance/vaults", "port.finance/assets"]
            .map(|s| mush_core::panel_changes::revision(world.rig.tw.world(), who, s))
    };
    let numbers = [captain, buyer].map(|who| number(&world, who));
    let (out, landed) = says(&mut world, buyer, line);
    let receipt = landed_one(line, &landed);
    assert!(receipt.contains("both titles"), "{out} / {receipt}");
    let told = [captain, buyer].map(|who| number(&world, who));
    let mut news = told.iter().flatten().zip(numbers.iter().flatten());
    let news = news.all(|(told, before)| told > before);
    assert!(
        news,
        "both are told of her and of her hold: {numbers:?}, {told:?}"
    );
    for (object, was) in [(hull, &her), (core, &its)] {
        let now = title_of(&world, object);
        assert_eq!(now.title_owner, PrincipalId::Object(buyer), "#{}", object.0);
        assert!(now.encumbrances.is_empty(), "{now:?}");
        assert!(now.revision > was.revision);
    }
    assert_eq!(
        vault_owner(&world),
        Some(PrincipalId::Object(buyer)),
        "her hold"
    );
    assert_eq!(place_of(&world, core), Some(hull), "the core stays in her");
    assert_eq!(
        (
            credit(&world, captain).1,
            credit(&world, buyer).1,
            balance(&world, venue),
            balance(&world, levy),
        ),
        (
            before.0 + net,
            before.1 - price,
            before.2 + cut,
            before.3 + tax
        )
    );
    let receipts: Vec<_> = economy(&world.rig.tw)
        .core_resale_receipts()
        .expect("the audit is complete")
        .cloned()
        .collect();
    assert_eq!(receipts.len(), 1, "{receipts:?}");
    assert_eq!(
        (receipts[0].hull, receipts[0].hold, receipts[0].core),
        (Some(hull), Some(hold), core)
    );
    assert_eq!(world.rows("core_resales").len(), 1);

    // 5. A restart pairs and reads the same.
    let mut world = world.reboot();
    assert_eq!(
        title_of(&world, hull).title_owner,
        PrincipalId::Object(buyer)
    );
    assert_eq!(
        title_of(&world, core).title_owner,
        PrincipalId::Object(buyer)
    );
    assert_eq!(
        economy(&world.rig.tw)
            .snapshot()
            .vault(hold)
            .map(|v| v.owner.clone()),
        Some(PrincipalId::Object(buyer))
    );
    let (out, landed) = says(
        &mut world,
        captain,
        &format!("+core/offer #{}=#{} price={price}", hull.0, buyer.0),
    );
    assert!(out.contains(r::RESALE_NOT_CORE), "{out}");
    assert!(landed.is_empty());
    crate::excursions::no_refused_writes(&world.rig.tw);
}
