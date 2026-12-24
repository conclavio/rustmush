//! The market desk for an organization, and its renewals and forks (doc 53 unit CL.36). The sentences are
//! in `web/src/lib/fixtures/market/form_words.json`, which the tests of the web and of Unity read too.

#![cfg(test)]

use super::super::recorded_server::sample;
use super::*;

fn page(name: &str) -> Value {
    sample(&format!("../market/{name}.json"))
}

fn press(desk: &mut MarketDesk, action: LocalAction, holding: Option<&str>) -> String {
    desk.say("");
    let listing = desk.market.as_ref().and_then(|view| view.rows.first());
    let listing = listing.map(|row| row.code.clone());
    desk.local(action, MarketPane::Listings, listing.as_deref(), holding);
    desk.status().to_owned()
}

fn type_in(desk: &mut MarketDesk, text: &str) {
    desk.key(Key::Ctrl('u'));
    for c in text.chars() {
        desk.key(Key::Char(c));
    }
}

/// The one typed action that Enter sends, and whose answer never comes back to hold the next.
fn sent(desk: &mut MarketDesk) -> Value {
    desk.enter();
    desk.pending = None;
    let mut sent = desk.take_invokes().into_iter().map(|(_, invoke)| invoke);
    json!(sent.next())["request"]["action"].take()
}

fn rows(desk: &MarketDesk) -> (String, String) {
    let (title, rows) = desk.form_lines().expect("a form");
    (title, rows.join("\n"))
}

/// The pages of organization 30, whose rows have only the acts that take one.
fn for_organization() -> MarketDesk {
    let mut desk = MarketDesk::new();
    press(&mut desk, LocalAction::MarketOrganization, None);
    type_in(&mut desk, "30");
    desk.enter();
    let asks = json!(desk.take_queries());
    assert_eq!(
        asks,
        json!([
            [MARKET_FEED, { "after": null, "organization": 30 }],
            [HOLDINGS_FEED, { "after": null, "section": "owner", "organization": 30 }],
        ])
    );
    let mut market = page("market_page");
    market["organization"] = json!(30);
    assert!(desk.apply_keyframe(MARKET_FEED, &market));
    let mut owner = page("owner_page");
    owner["organization"] = json!(30);
    owner["rows"][0]["actions"] = json!(["attest"]);
    assert!(desk.apply_keyframe(HOLDINGS_FEED, &owner));
    desk
}

#[test]
fn the_screen_has_the_sentences_of_the_other_clients() {
    let words = page("form_words");
    let ours = json!({
        "NOT_FORKABLE": NOT_FORKABLE, "YOURS_ALONE": YOURS_ALONE, "NO_ORGANIZATION": NO_ORGANIZATION,
        "NO_QUOTE": NO_QUOTE, "NO_RENEWAL_PRICE": NO_RENEWAL_PRICE, "NO_FORK_NAME": NO_FORK_NAME,
        "RENEW_NOTE": RENEW_NOTE, "ATTEST_NOTE": ATTEST_NOTE, "FORK_NOTE": FORK_NOTE,
        "ORGANIZATION_NOTE": ORGANIZATION_NOTE, "MORE_OFFERS": MORE_OFFERS,
    });
    assert_eq!(ours, words["sentences"]);
    let offer = LicenseOffer {
        licence: 12,
        price_text: "9.00cr".to_owned(),
        expires_in_seconds: 60,
    };
    let (texts, titles) = (&words["texts"], &words["titles"]);
    assert_eq!(license_offer_text(&offer), texts["license_offer"]);
    assert_eq!(acts_for(Some(30)).unwrap(), texts["acts_for"]);

    let mut desk = for_organization();
    press(&mut desk, LocalAction::MarketRenew, Some("7"));
    assert_eq!(rows(&desk).0, titles["attest"]);
    press(&mut desk, LocalAction::MarketOrganization, None);
    assert_eq!(rows(&desk).0, titles["organization"]);
    press(&mut desk, LocalAction::MarketBuy, None);
    let pays = texts["buys_for"].as_str().unwrap();
    assert!(rows(&desk).1.contains(pays), "{:?}", rows(&desk));
}

#[test]
fn an_open_license_is_forked_and_an_owners_renewed() {
    let mut desk = MarketDesk::new();
    let mut owner = page("owner_page");
    owner["rows"][0]["actions"] = json!(["publish", "attest"]);
    desk.apply_keyframe(HOLDINGS_FEED, &owner);
    press(&mut desk, LocalAction::MarketRenew, Some("7"));
    assert_eq!(sent(&mut desk), json!({ "act": "attest", "filed": 7 }));

    let mut paid = page("paid_page");
    let offer = json!({ "licence": 12, "price_text": "9.00cr", "expires_in_seconds": 60 });
    paid["offers"] = json!([offer]);
    desk.apply_keyframe(HOLDINGS_FEED, &paid);
    desk.form = None;
    let said = press(&mut desk, LocalAction::MarketFork, Some("42"));
    assert_eq!((said.as_str(), desk.form_open()), (NOT_FORKABLE, false));
    press(&mut desk, LocalAction::MarketFork, Some("41"));
    assert_eq!(rows(&desk).0, page("form_words")["titles"]["fork"]);
    assert_eq!(sent(&mut desk), Value::Null);
    assert_eq!(desk.status(), NO_FORK_NAME);
    type_in(&mut desk, " Kestrel Two ");
    let fork = json!({ "act": "fork", "licence": 41, "name": "Kestrel Two" });
    assert_eq!(sent(&mut desk), fork);
    // The first offer that names the player stands in the form.
    press(&mut desk, LocalAction::MarketAccept, None);
    let accept = json!({ "act": "resell_accept", "licence": 12, "price": null });
    assert_eq!(sent(&mut desk), accept);
}

#[test]
fn it_acts_for_an_organization_only_where_the_server_takes_one() {
    let mut desk = for_organization();
    press(&mut desk, LocalAction::MarketBuy, None);
    assert_eq!(sent(&mut desk)["organization"], 30);
    desk.form = None;
    for action in [
        LocalAction::MarketOffer,
        LocalAction::MarketPublish,
        LocalAction::MarketWithdraw,
        LocalAction::MarketAccept,
        LocalAction::MarketFork,
    ] {
        let said = press(&mut desk, action, Some("7"));
        assert_eq!((said.as_str(), desk.form_open()), (YOURS_ALONE, false));
    }
    // A page that was asked for before the choice is not taken, and the next character starts alone.
    assert!(!desk.apply_keyframe(MARKET_FEED, &page("market_page")));
    press(&mut desk, LocalAction::MarketOrganization, None);
    type_in(&mut desk, "99999999999999999999");
    desk.enter();
    assert_eq!(
        (desk.status(), desk.organization()),
        (NO_ORGANIZATION, Some(30))
    );
    desk.reset();
    assert_eq!(desk.organization(), None);
}

#[test]
fn nothing_is_paid_whose_price_is_not_on_the_screen() {
    let mut desk = MarketDesk::new();
    let mut market = page("market_page");
    market["own"]["quotes"][0]["expired"] = json!(true);
    desk.apply_keyframe(MARKET_FEED, &market);
    press(&mut desk, LocalAction::MarketBuy, None);
    desk.key(Key::Right);
    assert_eq!(sent(&mut desk), Value::Null);
    assert_eq!(desk.status(), NO_QUOTE);

    let mut paid = page("paid_page");
    desk.apply_keyframe(HOLDINGS_FEED, &paid);
    press(&mut desk, LocalAction::MarketRenew, Some("41"));
    assert!(rows(&desk).1.contains(RENEW_NOTE));
    assert_eq!(sent(&mut desk), Value::Null);
    assert_eq!(desk.status(), NO_RENEWAL_PRICE);
    paid["rows"][0]["renewal_offer"] =
        json!({ "price_text": "21.00cr", "term_days": 90, "expires_in_ic_seconds": 100_000 });
    desk.apply_keyframe(HOLDINGS_FEED, &paid);
    press(&mut desk, LocalAction::MarketRenew, Some("41"));
    let price = page("form_words")["texts"]["renewal_offer"].take();
    assert!(rows(&desk).1.contains(price.as_str().unwrap()));
    assert_eq!(
        sent(&mut desk),
        json!({ "act": "renew_pay", "licence": 41 })
    );
}
