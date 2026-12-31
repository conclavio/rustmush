//! **`unit_grants` of `port.fleet`, held to `@unitgrant`** (doc 53 unit CL.48c): what the two sides of a
//! grant read of it, which of them may take it back, and what somebody may lend.
//!
//! **Seeds**: the titles that staff hand over by `@asset/transfer`, of a rig out of Occator's pool and
//! of a yard ship.

use std::collections::BTreeSet;

use mush_core::{GOD, ObjId, ObjKind};
use mush_org::unit_authority::{MAX_ACTIVE_GRANTS_PER_UNIT, REQUEST_REFUSED};
use serde_json::{Value, json};
use tacsim::port_fleet_feed::PORT_FLEET_FEED;

use crate::driving_rig::{Rig, land_composed, lease_one, pilot, prospector, run, stocked, store};
use crate::operations_gates::refusal;

/// What the feed offers to lend. The command knows one more, which nothing in the game reads.
const LENDABLE: [&str; 5] = [
    "unit.operate_crew",
    "unit.deploy",
    "unit.command_assigned_ai",
    "unit.recover_load",
    "unit.maintain_refit",
];

/// Land the unit grants that are asked for, and answer how many.
fn land_grants(rig: &mut Rig) -> usize {
    let mut queued = Vec::new();
    while let Some(submit) = rig.tw.engine_mut().take_authoritative_submit() {
        if submit.action.key().id.as_str().starts_with("unitgrant_") {
            queued.push(*submit);
        }
    }
    for submit in &queued {
        land_composed(rig, submit).expect("the grant lands");
    }
    queued.len()
}

/// `line` as `who`, which is taken.
fn done(rig: &mut Rig, who: ObjId, line: &str) {
    assert_eq!(refusal(&mut rig.tw, who, line), None, "{line}");
    assert_eq!(land_grants(rig), 1, "{line}");
}

/// `line` as `who`, which is refused in the words of the command.
fn refused(rig: &mut Rig, who: ObjId, line: &str) {
    let said = refusal(&mut rig.tw, who, line);
    assert_eq!(said.as_deref(), Some(REQUEST_REFUSED), "{line}");
    assert_eq!(land_grants(rig), 0, "{line}");
}

fn rows(list: &Value) -> Vec<Value> {
    let rows = list["rows"].as_array().expect("a list").clone();
    let whole = (&list["total"], &list["truncated"]);
    assert_eq!(whole, (&json!(rows.len()), &json!(false)));
    rows
}

/// `who`'s section, with every row held to `@unitgrant/list` and every grant that they cannot revoke
/// held to `@unitgrant/revoke`.
fn agree(rig: &mut Rig, who: ObjId) -> Value {
    let asked = json!({ "sections": ["unit_grants"] });
    let frame = crate::support::pull_feed(&mut rig.tw, who, PORT_FLEET_FEED, asked);
    let shown = frame["unit_grants"].clone();
    assert_eq!(shown["record_unreadable"], false);

    let mut printed = Vec::new();
    let mut after = 0;
    loop {
        let list = run(&mut rig.tw, who, &format!("@unitgrant/list {after}"));
        let page = list.lines().filter(|line| line.starts_with('{'));
        printed.extend(page.map(|line| serde_json::from_str::<Value>(line).expect("json")));
        if !list.contains("More: @unitgrant/list") {
            break;
        }
        after = printed.last().expect("a row")["id"]
            .as_u64()
            .expect("an id");
    }
    printed.retain(|grant| grant["status"] == "active");
    let told = rows(&shown);
    assert_eq!(told.len(), printed.len(), "{shown}");
    for row in &told {
        let grant = printed.iter().find(|grant| grant["id"] == row["grant_id"]);
        let grant = grant.unwrap_or_else(|| panic!("a row of nobody's: {row}"));
        assert_eq!(row["given_by"]["id"], format!("#{}", grant["grantor"]));
        assert_eq!(row["until_utc"], grant["valid_until"]);
        assert_eq!(row["is_delegable"], grant["delegable"]);
        let line = format!("@unitgrant/revoke {}", row["grant_id"]);
        let own = grant["grantor"] == json!(who.0);
        assert_eq!(row["can_revoke"], json!(own), "{row}");
        if own {
            assert_eq!(row["revoke_blocked_text"], Value::Null);
        } else {
            assert_eq!(row["revoke_blocked_text"], REQUEST_REFUSED);
            refused(rig, who, &line);
        }
    }
    shown
}

/// What `section` offers to lend: the unit, the capability, and the grant that it rests on.
fn offers(section: &Value) -> Vec<(ObjId, String, Option<u64>)> {
    let mut offers = Vec::new();
    for row in rows(&section["can_lend"]) {
        let unit = row["unit_id"].as_str().expect("a unit").parse();
        let unit: ObjId = unit.expect("an object");
        for capability in row["capabilities"].as_array().expect("the capabilities") {
            let word = capability.as_str().expect("a word").to_owned();
            offers.push((unit, word, row["parent_id"].as_u64()));
        }
    }
    offers
}

fn issue(unit: ObjId, whom: ObjId, capability: &str, parent: Option<u64>, more: &str) -> String {
    let parent = parent.map(|id| format!(" parent={id}")).unwrap_or_default();
    format!("@unitgrant/issue {unit}={whom} {capability}{parent}{more}")
}

/// **Every gate of `unit_grants` is the answer of `@unitgrant`** (doc 53c §3). What a rented rig's lessee
/// may lend is taken with the `parent_id` of the feed, and nothing else is.
#[test]
fn port_feed_gates_match_the_commands() {
    let mut rig = stocked();
    let stranger = pilot(&mut rig, "Stranger", 9);
    let mate = pilot(&mut rig, "Mate", 4);
    let npc = rig.tw.world_mut().create(ObjKind::Npc, "Ilya", GOD, None);
    let hired = npc.expect("a hired person");
    let (captain, _) = prospector(&mut rig, "Captain", 301, "Quiet Finch");

    // ---- (1) A rented rig before and after its lessee has signed for the loans ----
    lease_one(&mut rig, captain);
    let section = agree(&mut rig, captain);
    assert_eq!((rows(&section), offers(&section)), (Vec::new(), Vec::new()));
    let _ = run(&mut rig.tw, captain, "+tv/1/permissions go");
    assert_eq!(land_grants(&mut rig), 1, "four loans in one act");
    let tv = crate::driving_rig::rigs_of(&rig.tw, captain)[0];
    let section = agree(&mut rig, captain);
    let loans = rows(&section);
    assert_eq!(loans.len(), 4, "{section}");
    let loan_of = |capability: &str| -> u64 {
        let row = loans.iter().find(|row| row["capability"] == capability);
        row.expect("the loan")["grant_id"].as_u64().expect("an id")
    };
    for row in &loans {
        assert_eq!(row["given_to"]["id"], captain.to_string());
        assert_eq!(row["units"][0]["unit_id"], tv.to_string());
        assert_eq!(
            (&row["is_expired"], &row["is_return_only"]),
            (&json!(false), &json!(false))
        );
    }
    let offered = offers(&section);
    let passes = ["unit.operate_crew", "unit.command_assigned_ai"]
        .map(|word| (tv, word.to_owned(), Some(loan_of(word))));
    assert_eq!(offered, passes);

    // ---- (2) What the feed does not offer is refused, and what it offers is taken ----
    for word in LENDABLE {
        refused(&mut rig, captain, &issue(tv, hired, word, None, ""));
    }
    for word in ["unit.deploy", "unit.recover_load"] {
        let parent = Some(loan_of(word));
        refused(&mut rig, captain, &issue(tv, hired, word, parent, ""));
    }
    for (unit, word, parent) in &offered {
        done(&mut rig, captain, &issue(*unit, hired, word, *parent, ""));
    }
    let soon = rig.tw.world().now() + 100;
    let until = format!(" until={soon}");
    let (_, word, parent) = &offered[0];
    done(&mut rig, captain, &issue(tv, mate, word, *parent, &until));

    // ---- (3) The two sides read it, and nobody else ----
    let section = agree(&mut rig, captain);
    let given = rows(&section);
    assert_eq!(given.len(), 7);
    assert_eq!(given[0]["given_to"]["name"], "Mate", "the newest first");
    assert_eq!(
        offers(&section),
        offered,
        "to lend it again is no other question"
    );
    let sample = crate::support::pull_feed(
        &mut rig.tw,
        captain,
        PORT_FLEET_FEED,
        json!({ "sections": ["unit_grants"] }),
    );
    let shows = [
        "/unit_grants/rows/0/units",
        "/unit_grants/rows/0/until_utc",
        "/unit_grants/can_lend/rows/0/parent_id",
    ];
    crate::port_sample::hold_sample("port_fleet_grants.json", &sample, &shows).expect("the sample");
    let section = agree(&mut rig, mate);
    let got = rows(&section);
    assert_eq!(got.len(), 1);
    assert_eq!(got[0]["given_by"]["name"], "Captain");
    assert_eq!(got[0]["until_utc"], soon);
    assert_eq!(offers(&section), [], "they may not pass it on");
    refused(
        &mut rig,
        mate,
        &issue(tv, stranger, word, got[0]["grant_id"].as_u64(), ""),
    );
    let section = agree(&mut rig, stranger);
    assert_eq!((rows(&section), offers(&section)), (Vec::new(), Vec::new()));

    // ---- (4) Past its end the command still calls it active, and it can still be taken back ----
    rig.tw.set_now(soon);
    let section = agree(&mut rig, mate);
    assert_eq!(rows(&section)[0]["is_expired"], true);
    let section = agree(&mut rig, captain);
    let given = rows(&section);
    let last = given.last().expect("a row");
    assert_eq!(
        (&last["is_expired"], &last["given_to"]["name"]),
        (&json!(true), &json!("Mate"))
    );
    let own: Vec<Value> = given
        .into_iter()
        .filter(|row| row["can_revoke"] == true)
        .collect();
    assert_eq!(own.len(), 3);
    for row in &own {
        let line = format!("@unitgrant/revoke {}", row["grant_id"]);
        done(&mut rig, captain, &line);
        // The row is gone, so a client has no button for it. The command refuses it from now on.
        refused(&mut rig, captain, &line);
    }
    let section = agree(&mut rig, captain);
    assert_eq!(
        rows(&section).len(),
        4,
        "a grant that was taken back is not listed"
    );
    assert_eq!(rows(&agree(&mut rig, mate)).len(), 0);
}

/// **A title lends all of it, and needs no `parent_id`.** What somebody lent to themselves does not
/// stop them, and a unit that is lent to as many as it can be is not offered.
#[test]
fn an_owner_may_lend_what_is_titled_to_them() {
    let mut rig = stocked();
    let owner = pilot(&mut rig, "Owner", 7);
    let mate = pilot(&mut rig, "Mate", 4);
    let port = tacsim::port::coop::programme_port(rig.tw.world()).expect("Ceres");
    let pool = port.map.vehicles.as_ref().expect("the pool");
    let tv = ObjId(pool.rigs[0].tv);
    let trinket = rig
        .tw
        .world_mut()
        .create(ObjKind::Thing, "Medal", owner, None);
    let trinket = trinket.expect("a thing");
    for line in [
        format!("@asset/transfer {tv}={owner}"),
        format!("@asset/title {trinket}={owner}"),
    ] {
        assert_eq!(refusal(&mut rig.tw, GOD, &line), None, "{line}");
    }
    assert!(store(&rig.tw).tv_leases_of(owner).next().is_none());

    let all = LENDABLE.map(|word| (tv, word.to_owned(), None));
    let section = agree(&mut rig, owner);
    assert_eq!(offers(&section), all, "and no medal: {section}");
    for word in LENDABLE {
        done(&mut rig, owner, &issue(tv, owner, word, None, ""));
        assert_eq!(offers(&agree(&mut rig, owner)), all, "{word}");
        done(
            &mut rig,
            owner,
            &issue(tv, mate, word, None, " delegate return-only"),
        );
    }
    let section = agree(&mut rig, mate);
    let got = rows(&section);
    assert_eq!(got.len(), LENDABLE.len());
    assert!(
        got.iter()
            .all(|row| row["is_return_only"] == true && row["is_delegable"] == true)
    );
    let passed: BTreeSet<_> = offers(&section).into_iter().collect();
    let want: BTreeSet<_> = got
        .iter()
        .map(|row| {
            let word = row["capability"].as_str().expect("a word").to_owned();
            (tv, word, row["grant_id"].as_u64())
        })
        .collect();
    assert_eq!(passed, want);

    // ---- As many as one unit takes ----
    let mut until = rig.tw.world().now() + 1_000;
    for _ in rows(&agree(&mut rig, owner)).len()..MAX_ACTIVE_GRANTS_PER_UNIT {
        assert_eq!(offers(&agree(&mut rig, owner)), all);
        until += 1;
        let more = format!(" until={until}");
        done(
            &mut rig,
            owner,
            &issue(tv, mate, "unit.deploy", None, &more),
        );
    }
    assert_eq!(offers(&agree(&mut rig, owner)), []);
    refused(&mut rig, owner, &issue(tv, mate, "unit.deploy", None, ""));

    // ---- The title goes, and with it what rests on it. The rows stay, and say nothing of that ----
    let line = format!("@asset/transfer {tv}={GOD}");
    assert_eq!(refusal(&mut rig.tw, GOD, &line), None);
    let section = agree(&mut rig, mate);
    assert!(!rows(&section).is_empty());
    assert_eq!(offers(&section), []);
}
