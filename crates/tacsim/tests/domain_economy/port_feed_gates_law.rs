//! **The receipts of `port.network`, held to `+law`** (doc 53 unit CL.29b): what the two sides of a
//! private sale of a restricted good read of it, whether each may report the other, and whom a
//! change is told to.
//!
//! **Seeds**: beside the receipt of the real sale, the trader's book holds copies of it that differ in
//! one thing, edited in between two boots; and the port loses its authority the same way.

use std::collections::BTreeMap;

use mush_core::{Audience, GOD, ObjId};
use mush_inventory::LotId;
use mush_proto::OutputEvent;
use serde_json::{Value, json};
use tacsim::port::law_report::{
    REPORT_ALREADY, REPORT_HANDOVER, REPORT_NOT_HERE, REPORT_NOTHING, REPORT_TOO_OLD,
    REPORT_WINDOW_IC_S, ReceiptBook, SaleReceipt, receipts_key, receipts_of,
};
use tacsim::port_network_feed::PORT_NETWORK_FEED;

use crate::driving_rig::{
    Rig, cid, command, hold_vault_of, land_all, pilot, port_map, prospector, reboot_editing, run,
    seed_lot, station_room, teleport, to_ic,
};

#[path = "../support/port_sample.rs"]
mod port_sample;

const CERES: &str = "ceres_port";

fn pull(rig: &mut Rig, who: ObjId) -> Value {
    let asked = json!({ "sections": ["law_receipts"] });
    crate::support::pull_feed(&mut rig.tw, who, PORT_NETWORK_FEED, asked)
}

fn rows(rig: &mut Rig, who: ObjId) -> Vec<Value> {
    let frame = pull(rig, who);
    let list = &frame["law_receipts"];
    let rows = list["rows"].as_array().expect("the receipts").clone();
    assert_eq!(
        (&list["total"], &list["truncated"]),
        (&json!(rows.len()), &json!(false))
    );
    rows
}

/// **Every row of `who`'s is what `+law` and `+law/report` say of it**, and each report that it says no
/// to is refused with the text beside it and changes nothing. The rows, by quote.
fn agree(rig: &mut Rig, who: ObjId) -> BTreeMap<u64, Value> {
    let shown = rows(rig, who);
    let list = run(&mut rig.tw, who, "+law");
    let printed: Vec<&str> = list.lines().skip(1).collect();
    assert_eq!(printed.len(), shown.len(), "{list}");
    // The command prints the oldest first.
    for (line, row) in printed.into_iter().rev().zip(&shown) {
        let side = match row["role"].as_str() {
            Some("buyer") => "bought",
            Some("seller") => "sold",
            _ => panic!("no role: {row}"),
        };
        let word = |key: &str| row[key].as_str().expect("a word").to_owned();
        let reported = row["is_reported"] == json!(true);
        let said = format!(
            "  sale {}: {side} {} {} at {}{}",
            row["quote_id"],
            row["quantity"],
            word("good"),
            word("venue"),
            if reported { " (reported)" } else { "" }
        );
        assert_eq!(line, said);
        assert_eq!(row["port"], CERES, "{row}");

        let quote = &row["quote_id"];
        let preview = run(&mut rig.tw, who, &format!("+law/report {quote}"));
        let blocked = row["report_blocked_text"].as_str();
        assert_eq!(row["can_report"], json!(blocked.is_none()), "{row}");
        // A name is here exactly when the preview gives it.
        match row["counterparty"]["name"].as_str() {
            Some(name) => {
                assert!(
                    preview.starts_with(&format!("Report {name} for that sale.")),
                    "{preview}"
                );
                let hands_over = preview.contains(REPORT_HANDOVER);
                assert_eq!(row["hands_over_goods"], json!(hands_over), "{row}");
            }
            None => {
                assert_eq!(Some(preview.as_str()), blocked, "{row}");
                assert_eq!(row["counterparty"], Value::Null, "{row}");
                assert_eq!(row["hands_over_goods"], Value::Null, "{row}");
            }
        }
        if let Some(blocked) = blocked {
            let (said, queued) = command(rig, who, &format!("+law/report {quote} go"));
            assert_eq!((said.as_str(), queued.len()), (blocked, 0), "{row}");
        }
    }
    assert_eq!(rows(rig, who), shown, "a refusal changed something");
    let by_quote = shown
        .into_iter()
        .map(|row| (row["quote_id"].as_u64().expect("a quote"), row));
    by_quote.collect()
}

/// How often `panel.changed` has told each player who is on of their receipts.
fn told(rig: &mut Rig) -> BTreeMap<ObjId, u64> {
    let people: Vec<ObjId> = rig.tw.world().connected().collect();
    for who in people {
        // A new connection brings a frame with the numbers as they stand.
        rig.tw.connect(who);
    }
    let now = rig.tw.world().now().saturating_add(2);
    rig.tw.set_now(now);
    let mut out = mush_core::Outbox::new();
    let engine = rig.tw.engine_mut();
    mush_core::panel_changes::send_due(&mut engine.world, &engine.registry, &mut out);
    let frames = out.events().iter();
    let numbers = frames.filter_map(|(audience, event)| match (audience, event) {
        (Audience::Actor(who), OutputEvent::Panel { feed, data, .. })
            if feed.as_str() == "panel.changed" =>
        {
            Some((
                *who,
                data["revisions"]["port.network/law_receipts"].as_u64()?,
            ))
        }
        _ => None,
    });
    numbers.collect()
}

fn party(id: impl Into<Value>, kind: &str, name: &str) -> Value {
    json!({ "kind": kind, "id": id.into(), "name": name })
}

/// **Whether a sale can be reported is the answer of `+law/report`** (doc 53c §3), for the buyer, for the
/// seller and for the reasons why not, and the other party is named exactly where its preview names them.
/// Both sides are told when the sale settles and when a report lands, and nobody else reads or hears of it.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)]
async fn port_feed_gates_match_the_commands() {
    let mut rig = crate::driving_rig::stocked();
    // Long enough for a receipt that is too old.
    let _ = to_ic(&mut rig, 2 * REPORT_WINDOW_IC_S);
    let (seller, row) = prospector(&mut rig, "Smuggler", 62, "Tern");
    let stranger = pilot(&mut rig, "Stranger", 64);
    let hold = hold_vault_of(&rig.tw, &row);
    seed_lot(&mut rig, hold, "strategic_ore", 2, LotId(0x50b2));
    let _ = crate::in5_production::mint(&mut rig, seller);
    assert_eq!(rows(&mut rig, seller), Vec::<Value>::new());
    let (trader, quote, _) =
        crate::lw3_law_audit::sell_privately(&mut rig, seller, LotId(0x50b2), 2, ("Trader", 63));
    let settled = BTreeMap::from([(seller, 1), (trader, 1)]);
    assert_eq!(told(&mut rig), settled);

    // ---- The two sides of the sale, and everybody else, staff too ----
    let receipt = receipts_of(rig.tw.world(), trader)
        .expect("a book")
        .receipts[0]
        .clone();
    let bought = agree(&mut rig, trader)[&quote].clone();
    assert_eq!(bought["role"], "buyer");
    assert_eq!(bought["good"], "strategic_ore");
    assert_eq!(bought["at_ic"], receipt.at_ic);
    assert_eq!(bought["can_report"], true, "{bought}");
    assert_eq!(bought["hands_over_goods"], true);
    assert_eq!(
        bought["counterparty"],
        party(seller.to_string(), "object", "Smuggler")
    );
    let sold = agree(&mut rig, seller)[&quote].clone();
    assert_eq!(sold["role"], "seller");
    assert_eq!(sold["can_report"], true, "{sold}");
    assert_eq!(sold["hands_over_goods"], false);
    assert_eq!(
        sold["counterparty"],
        party(trader.to_string(), "object", "Trader")
    );
    for who in [stranger, GOD] {
        assert_eq!(rows(&mut rig, who), Vec::<Value>::new());
        let guess = run(&mut rig.tw, who, &format!("+law/report {quote}"));
        assert!(guess.contains("You hold no receipt"), "{guess}");
    }

    // ---- The receipt's own reasons why not, and a House that sold ----
    let made = run(&mut rig.tw, GOD, "@org/create Unrelated Holdings");
    let orgs = rig
        .tw
        .world()
        .module_state::<mush_org::OrgStore>()
        .expect("the lane's");
    let house = orgs
        .state()
        .orgs()
        .map(|org| org.id)
        .max()
        .expect("a House");
    assert!(made.contains("Unrelated Holdings"), "{made}");
    let key = receipts_key(trader);
    let mut rig = reboot_editing(rig, &key, &[seller, trader, stranger], |doc| {
        let mut book: ReceiptBook = serde_json::from_value(doc.clone()).expect("the book");
        let copy = |quote| SaleReceipt {
            quote,
            ..receipt.clone()
        };
        book.receipts = vec![
            SaleReceipt {
                at_ic: receipt.at_ic - REPORT_WINDOW_IC_S - 3_600,
                ..copy(9_001)
            },
            SaleReceipt {
                seller_papers: true,
                ..copy(9_002)
            },
            SaleReceipt {
                reported: true,
                ..copy(9_003)
            },
            SaleReceipt {
                seller: ObjId(u32::MAX),
                seller_org: Some(house),
                ..copy(9_004)
            },
            receipt.clone(),
        ];
        *doc = serde_json::to_value(&book).expect("a document");
    });
    let mine = agree(&mut rig, trader);
    let reasons = |rows: &BTreeMap<u64, Value>| -> Vec<Option<String>> {
        let text = |row: &Value| row["report_blocked_text"].as_str().map(str::to_owned);
        rows.values().map(text).collect()
    };
    let why = |line: &str| Some(line.to_owned());
    assert!(quote < 9_001, "the real sale comes first by number");
    assert_eq!(
        reasons(&mine),
        [
            None,
            why(REPORT_TOO_OLD),
            why(REPORT_NOTHING),
            why(REPORT_ALREADY),
            None
        ]
    );
    assert_eq!(
        mine[&9_004]["counterparty"],
        party(house.0, "organization", "Unrelated Holdings")
    );
    port_sample::hold_sample(
        "port_network_law.json",
        &pull(&mut rig, trader),
        &["/law_receipts/rows/0/counterparty"],
    )
    .expect("the sample");

    // ---- At another port nothing can be reported, and nobody is named ----
    let here = rig
        .tw
        .world()
        .get(trader)
        .and_then(|o| o.location)
        .expect("a room");
    let away = station_room(&rig.tw, "stickney_port", "room.p08_exchange");
    teleport(&mut rig.tw, trader, away);
    let far = agree(&mut rig, trader);
    assert_eq!(reasons(&far)[0], why(REPORT_NOT_HERE));
    assert!(
        far.values().all(|row| row["counterparty"].is_null()),
        "{far:?}"
    );
    teleport(&mut rig.tw, trader, here);

    // ---- The report: both sides read that it was made, and neither whose it was ----
    let (said, queued) = command(&mut rig, trader, &format!("+law/report {quote} go"));
    assert!(said.contains("report is filed"), "{said}");
    assert_eq!(told(&mut rig), settled, "it has not landed");
    land_all(&mut rig, &queued);
    crate::in10_pools::settle(&mut rig, 3);
    let landed = BTreeMap::from([(seller, 2), (trader, 2)]);
    assert_eq!(told(&mut rig), landed);
    for who in [trader, seller] {
        let row = agree(&mut rig, who)[&quote].clone();
        assert_eq!(row["is_reported"], true, "{row}");
        assert_eq!(row["report_blocked_text"], REPORT_ALREADY);
    }
    assert!(!pull(&mut rig, seller).to_string().contains("Trader"));

    // ---- A port that has lost its authority shows who would be reported, and takes no report ----
    let authority = tacsim::port::seized::port_authority(rig.tw.world(), &cid(CERES));
    let authority = authority.expect("the Ceres authority").org;
    let map = port_map(&rig.tw, CERES);
    let key = tacsim::port::port_map_key(&map.pack, &map.entry);
    let mut rig = reboot_editing(rig, &key, &[trader], |doc| {
        let orgs = doc["orgs"]
            .as_object_mut()
            .expect("the port's organizations");
        orgs.retain(|_, row| row["org"] != json!(authority.0));
    });
    let row = agree(&mut rig, trader)[&9_004].clone();
    assert_eq!(row["counterparty"]["name"], "Unrelated Holdings", "{row}");
    assert_eq!(
        row["report_blocked_text"],
        "The port has no authority to take your report."
    );
}
