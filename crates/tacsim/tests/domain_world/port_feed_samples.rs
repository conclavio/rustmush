//! **The clients' samples of the five port feeds** (doc 53a, B-557): `port_industry.json`,
//! `port_finance.json`, `port_fleet.json`, `port_operations.json` and `port_network.json` in
//! `web/src/lib/fixtures/port/`, beside `port_trade.json`.
//!
//! One world with real business in it, and each feed's frame as the engine answers a client's
//! query there. A client is written against these files, so a key that the server renames, drops
//! or gives another kind of value fails here first. Run with `TACSIM_BLESS=1` to rewrite the
//! files from the live frames.
//!
//! **Seeds**: the holds' goods; the prospector's claim and the salvage he knows of; the captain's
//! faction, its stance and one order of hers in flight. The rest is reached by commands.

use super::*;
use mush_faction::{Faction, FactionId, FactionMembership, FactionState, Visibility};
use mush_faction::{Stance, StanceRow, StanceSide};
use mush_propagation::{Envelope, EnvelopeState, PropagationStore};
use serde_json::{Value, json};
use tacsim::surface::claims::{BlockClaim, BlockKey, BlockTenure};
use tacsim::surface::salvage::SalvageCustody;
use tacsim::surface::site_record::{
    KnownItem, KnownSalvage, KnownWhat, PromotedBy, Promotion, SiteKey, SiteRecord,
};

/// The kinds of the values in a frame: every key, and of a list each kind of row once, so that the
/// numbers, the names and how many rows there are do not count.
fn shape(v: &Value) -> Value {
    match v {
        Value::Object(fields) => fields.iter().map(|(k, v)| (k.clone(), shape(v))).collect(),
        Value::Array(items) => {
            let mut kinds: Vec<Value> = items.iter().map(shape).collect();
            kinds.sort_by_key(Value::to_string);
            kinds.dedup();
            Value::Array(kinds)
        }
        Value::Null => json!("null"),
        Value::Bool(_) => json!("bool"),
        Value::Number(_) => json!("number"),
        Value::String(_) => json!("string"),
    }
}

/// Land everything that is staged, the industry's submissions too.
fn settle(rig: &mut Rig) {
    while let Some(submit) = rig.tw.engine_mut().take_authoritative_submit() {
        // A house's own errand may have become stale, and is no part of the story.
        let _ = land(rig, &submit);
    }
}

/// `line` as `who`, then two pulses, with everything staged landed.
fn say(rig: &mut Rig, who: ObjId, line: &str) -> String {
    let out = run(&mut rig.tw, who, line);
    settle(rig);
    for _ in 0..2 {
        let t = rig.tw.world().now().saturating_add(6);
        rig.tw.set_now(t);
        let _ = rig.tw.fire_due(t.saturating_mul(1_000));
        settle(rig);
    }
    out
}

/// Write one typed record, as an authoritative action would.
fn put<K, V>(rig: &mut Rig, family: &mush_core::StateFamilyHandle<K, V>, key: &K, value: V)
where
    K: Send + Sync + 'static,
    V: Clone + Send + Sync + 'static,
{
    let engine = rig.tw.engine_mut();
    let mut txn = engine.action_transaction(family).expect("a transaction");
    if txn.get(family, key).expect("the family reads").is_some() {
        txn.replace(family, key, value).expect("the record");
    } else {
        txn.insert(family, key, value).expect("the record");
    }
    let (_, install) = txn.prepare().expect("prepares").into_parts();
    engine.install_prepared_action(install).expect("installs");
}

/// What the prospector has on the ground: a claimed block, and at another site a wreck he knows
/// of and one he took.
fn ground_business(rig: &mut Rig, digger: ObjId, hull: ObjId) {
    let families = handles(&rig.tw).families;
    let now = ic_now(&rig.tw);
    let mut tenure = BlockTenure::new(cid(AHUNA), 'C', hull);
    tenure.claim = Some(BlockClaim {
        holder: mush_org::PrincipalId::Object(digger),
        account: Some(AccountId::mint("DiggerAcct", 302).expect("an account id")),
        epoch: 0,
        opened_ic: None,
        registered_ic: now - 100,
        term_start_ic: now - 100,
        term_end_ic: now + 7 * 86_400,
        worked_at_term_start: 0,
        discovered_ic: Some(now - 200),
        declared: None,
        fee: Some(4),
        refund: None,
        lapsed_ic: None,
    });
    let key = BlockKey {
        site: cid(AHUNA),
        letter: 'C',
    };
    put(rig, &families.claims, &key, tenure);

    let site = cid("occator_port");
    let mut record = SiteRecord::new(site.clone());
    record.ordinal = 1;
    record.promoted = Some(Promotion {
        ordinal: 1,
        at_ic: now - 500,
        by: PromotedBy::Fire {
            pilot: digger,
            shooter: hull,
            target: hull,
        },
        settled: Vec::new(),
        exits: Vec::new(),
    });
    record.known.push(KnownSalvage {
        principal: digger,
        seen_ic: now - 400,
        items: vec![KnownItem(KnownWhat::Wreck, 10, 20)],
    });
    record.custody.push(SalvageCustody {
        hull: ObjId(hull.0 + 1),
        holder: digger,
        carrier: hull,
        recovered_by: digger,
        recovered_ic: now - 300,
        left_ic: Some(now - 450),
        claim: tacsim::surface::salvage::ClaimSeam::Owed,
        operation: None,
        pin: None,
        file: None,
        told: Vec::new(),
        evidence: Vec::new(),
        at_risk: Vec::new(),
    });
    put(rig, &families.sites, &SiteKey(site), record);
}

/// What the captain has in the network: one private relay link to use and one only to know of, a
/// faction with an enemy, and an order on its way to the mate, who is returned.
fn network_business(rig: &mut Rig, captain: ObjId) -> ObjId {
    // Two of the shipped links in private hands: an Exchange link is public, and needs no grant.
    support::with_ctx(&mut rig.tw, |ctx| {
        let links = mush_propagation::routing::registry(ctx.w);
        let mut links = links.cloned().expect("the relay registry");
        for pair in ["luna_ceres", "luna_mercury"] {
            let link = links.pairs.get_mut(&cid(pair)).expect("a shipped link");
            link.class_policy = mush_sim::relay::ClassPolicy::Private;
        }
        mush_sim::relay::install(ctx, links).expect("the links");
    });
    for (pair, rights) in [("luna_ceres", "discover,use"), ("luna_mercury", "discover")] {
        let line = format!("+relay/access {pair}/{captain}={rights}");
        let out = say(rig, GOD, &line);
        assert!(out.contains("access policy recorded"), "{line}: {out}");
    }
    let state = rig
        .tw
        .world_mut()
        .module_state_mut::<FactionState>()
        .expect("factions");
    let (guild, rival) = (FactionId(9_001), FactionId(9_002));
    let mut row = Faction::new(guild, "Dock Guild");
    row.charter = "The crews of the crater berths.".to_owned();
    row.aliases.push(SmolStr::new("guild"));
    state.factions.insert(guild, row);
    state
        .factions
        .insert(rival, Faction::new(rival, "Night Lines"));
    state.members.insert(
        (captain, guild),
        FactionMembership {
            character: captain,
            faction: guild,
            title: SmolStr::new("Agent"),
            level: 2,
            visibility: Visibility::Public,
            since: 100,
        },
    );
    let (from, to) = (StanceSide::Faction(guild), StanceSide::Faction(rival));
    state.stances.insert(
        (from, to),
        StanceRow {
            from,
            to,
            stance: Stance::Hostile,
            declared_by: captain,
            at: 500,
        },
    );
    let mate = pilot(rig, "Mate", 303);
    let sent = rig.tw.world().world_ic_now();
    let order = Envelope::issue(
        1,
        captain,
        mate,
        "Hold the berth.".to_owned(),
        1,
        sent.clone(),
    )
    .expect("an order")
    .in_state(EnvelopeState::Transmitted, sent);
    rig.tw
        .world_mut()
        .module_state_mut::<PropagationStore>()
        .expect("propagation")
        .put_envelope(order)
        .expect("the order is kept");
    mate
}

/// Hold `web/src/lib/fixtures/port/{name}` to `frame`, or write it under `TACSIM_BLESS=1`.
fn hold_sample(name: &str, frame: &Value) {
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../web/src/lib/fixtures/port")
        .join(name);
    if std::env::var_os("TACSIM_BLESS").is_some() {
        let text = serde_json::to_string_pretty(frame).expect("the frame encodes");
        std::fs::write(&path, format!("{text}\n")).expect("the sample is written");
    }
    let text = std::fs::read_to_string(&path).expect("the sample exists");
    let sample: Value = serde_json::from_str(&text).expect("the sample parses");
    assert_eq!(
        shape(&sample),
        shape(frame),
        "{name} no longer has the shape of the live frame: rerun with TACSIM_BLESS=1 and fix its \
         clients"
    );
}

/// The first row of the list at `path`, which must have one: an empty list shows a client nothing.
fn first<'a>(frame: &'a Value, path: &str) -> &'a Value {
    let row = frame.pointer(&format!("{path}/rows/0"));
    row.unwrap_or_else(|| panic!("the sample has a row in {path}: {frame}"))
}

#[test]
fn port_feed_samples_match_the_live_frames() {
    let mut rig = stocked();

    // ---- A prospector at Ahuna Flank with his rig out on a scan ----
    let (digger, digger_row, tvs) = on_pad_as(&mut rig, "Digger", 302, "Salt Moth", 1);
    launched(&mut rig, digger, tvs[0]);
    let out = say(&mut rig, digger, "+request Rig lamp=The mast lamp is out.");
    assert!(out.contains("Request filed"), "{out}");
    ground_business(&mut rig, digger, ObjId(digger_row.hull));
    // One pulse after its start a drive is in the rig's telemetry, and not yet at its end.
    let (out, queued) = command(&mut rig, digger, "+tv/1 drive 132,124 go");
    assert!(out.contains("drives for cell"), "{out}");
    land_all(&mut rig, &queued);
    let _ = fire(&mut rig);
    let operations = support::pull_feed(
        &mut rig.tw,
        digger,
        tacsim::port_operations_feed::PORT_OPERATIONS_FEED,
        json!({}),
    );
    let telemetry = &first(&operations, "/rigs")["telemetry"];
    assert_eq!(telemetry["state"], "out", "{telemetry}");
    assert!(telemetry["act"].is_object(), "{telemetry}");
    let _ = first(telemetry, "/recent_log");
    assert_eq!(first(&operations, "/claims")["claim"]["is_own"], true);
    for list in ["known_salvage", "custody", "promoted_sites"] {
        let _ = first(&operations, &format!("/salvage/{list}"));
    }
    let _ = first(&operations, "/jobs");

    // ---- A captain at Stickney Yards ----
    let (captain, row) = passengers::charter(&mut rig, "Captain", 301, "Passenger Moth");
    load(&mut rig, &row, 150, 150, 90_000);
    let hold = crate::voyage::hold_vault(&rig.tw, &row);
    seed_pool(&mut rig, hold, "structural_alloys", 5, LotId(90_010));
    board(&mut rig, captain);
    let outbound = file_and_launch(&mut rig, captain, ObjId(row.hull), "+ship/undock stickney");
    passengers::arrive(&mut rig, &outbound, "stickney_port");
    let out = run(&mut rig.tw, captain, "+ship/leave");
    assert!(out.contains("You cycle the lock out into"), "{out}");
    let traveler = passengers::leila(&rig.tw);
    let bar = station_room(&rig.tw, "stickney_port", "room.p10_shift_board");
    teleport(&mut rig.tw, captain, bar);
    let _ = say(&mut rig, captain, "+passage");
    let (booking, _) = passengers::book(&mut rig, captain, traveler, "350");
    let counter = station_room(&rig.tw, "stickney_port", "room.p11_service");
    teleport(&mut rig.tw, captain, counter);
    let out = say(&mut rig, captain, "+works/order fittings");
    assert!(out.contains("booked at the works"), "{out}");
    let order = store(&rig.tw).works_contracts()[0].id;
    let deliver = format!("+works/deliver {order}=structural_alloys 5");
    let out = say(&mut rig, captain, &deliver);
    assert!(out.contains("into order"), "{out}");
    let mate = network_business(&mut rig, captain);

    let mut pull = |feed| support::pull_feed(&mut rig.tw, captain, feed, json!({}));
    let industry = pull(tacsim::port_industry_feed::PORT_INDUSTRY_FEED);
    let finance = pull(tacsim::port_finance_feed::PORT_FINANCE_FEED);
    let network = pull(tacsim::port_network_feed::PORT_NETWORK_FEED);

    let bill = &first(&industry, "/orders")["bill"];
    let held = |line: usize| json!([bill[line]["delivered"], bill[line]["shortfall"]]);
    assert_eq!([held(0), held(1)], [json!([5, 0]), json!([0, 1])], "{bill}");
    let _ = first(&industry, "/facilities/works/recipes");
    assert!(industry["bay"].is_object(), "{industry}");

    for list in ["accounts", "obligations", "contracts", "market_history"] {
        let _ = first(&finance, &format!("/{list}"));
    }
    assert_eq!(finance["coop"]["status"], "active");
    let book = finance["order_depth"]["rows"].as_array().expect("the book");
    for side in ["asks", "bids"] {
        let priced = |row: &Value| row[side]["total"].as_u64() > Some(0);
        assert!(book.iter().any(priced), "{side} at Stickney");
    }

    assert_eq!(
        first(&network, "/relays/private_grants")["pair"],
        "luna_ceres"
    );
    assert_eq!(first(&network, "/envelopes")["state"], "transmitted");
    for list in [
        "relays/pairs",
        "factions",
        "my_memberships",
        "regions",
        "stances",
    ] {
        let _ = first(&network, &format!("/{list}"));
    }

    let mates = support::pull_feed(
        &mut rig.tw,
        mate,
        tacsim::port_network_feed::PORT_NETWORK_FEED,
        json!({}),
    );
    for (pair, hers) in [("luna_ceres", json!(true)), ("luna_mercury", json!(false))] {
        let can_use = |frame: &Value| {
            let rows = frame["relays"]["pairs"]["rows"].as_array().expect("pairs");
            let row = rows.iter().find(|row| row["pair"] == pair);
            row.map(|row| row["can_use"].clone())
        };
        assert_eq!(can_use(&network), Some(hers), "{pair}");
        assert_eq!(can_use(&mates), None, "{pair} is private");
    }

    // ---- Her passenger aboard and her sailing plan at work ----
    passengers::invite(&mut rig, captain, traveler, booking);
    passengers::captain_boards_at_stickney(&mut rig, captain);
    let out = run(&mut rig.tw, captain, "+ship/order depart ceres");
    assert!(out.contains("filed"), "{out}");
    // The burn is staged and not landed, so the step is in flight.
    let _ = fire(&mut rig);
    let fleet = support::pull_feed(
        &mut rig.tw,
        captain,
        tacsim::port_fleet_feed::PORT_FLEET_FEED,
        json!({}),
    );
    let hull = first(&fleet, "/hulls");
    assert!(hull["orders_plan"]["inflight"].is_object(), "{hull}");
    assert!(hull["voyage"]["pending"].is_object(), "{hull}");
    assert_eq!(first(&fleet, "/passengers")["phase"], "aboard");

    hold_sample("port_industry.json", &industry);
    hold_sample("port_finance.json", &finance);
    hold_sample("port_fleet.json", &fleet);
    hold_sample("port_operations.json", &operations);
    hold_sample("port_network.json", &network);
}
