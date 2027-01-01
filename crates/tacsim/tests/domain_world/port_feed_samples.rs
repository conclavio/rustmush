//! **The clients' samples of the five port feeds** (doc 53a, B-557): `port_industry.json`,
//! `port_finance.json`, `port_fleet.json`, `port_operations.json` and `port_network.json` in
//! `web/src/lib/fixtures/port/`, beside `port_trade.json`, `port_fleet_under_way.json` for the
//! same captain once she has left, `port_fleet_plan.json` for a plan of hers that has not begun,
//! `port_passage.json` and `port_passage_site.json` for a voyage before it is filed, `port_plan.json` and
//! `port_plan_refused.json` for the answers to a plan that is checked or filed whole,
//! `port_network_operator.json` for a reader who acts for the relays' operator,
//! `port_network_foundry.json` for an official of the relay foundry who owns pairs and commands the
//! relief cruiser,
//! `port_network_faction.json` for the one faction that she names, and `port_operations_ticket.json` for
//! the one ticket that a prospector names. The other files there are written by the feeds' own tests,
//! `port_operations_salvage.json` by `voyage`'s story of a hull under tow in space,
//! `port_fleet_stopped.json` by its story of a hull whose drive is shot out, and
//! `port_network_law.json` by `domain_economy`'s story of a private sale.
//!
//! One world with real business in it, and each feed's frame as the engine answers a client's
//! query there, with every section named. A client is written against these files, so a key that the
//! server renames, drops or gives another kind of value fails here first. Run with `TACSIM_BLESS=1` to rewrite the
//! files from the live frames.
//!
//! **Seeds**: the holds' goods; the pairs that the relay foundry made; the prospector's seat, their claim and the
//! salvage they know of; the voice of the captain's faction and what the captain did for it, one order of theirs in
//! flight, one they are under and a report to them. The rest is reached by commands.

use super::*;
use crate::driving_rig::read_lots_again;
use mush_propagation::{Envelope, EnvelopeState, PropagationStore};
use serde_json::{Value, json};
use tacsim::surface::claims::{BlockClaim, BlockKey, BlockTenure};
use tacsim::surface::salvage::SalvageCustody;
use tacsim::surface::site_record::{
    KnownItem, KnownSalvage, KnownWhat, PromotedBy, Promotion, SiteKey, SiteRecord,
};

#[path = "../support/port_sample.rs"]
pub(crate) mod port_sample;
use port_sample::hold_sample;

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
pub(super) fn put<K, V>(
    rig: &mut Rig,
    family: &mush_core::StateFamilyHandle<K, V>,
    key: &K,
    value: V,
) where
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
    let blocks = &port_map(&rig.tw, AHUNA).site.expect("a site").blocks;
    let place = ObjId(blocks["C"]);
    let mut tenure = BlockTenure::new(cid(AHUNA), 'C', place);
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

    let wreck = rig
        .tw
        .world_mut()
        .create(mush_core::ObjKind::Thing, "Grey Tern", digger, None)
        .expect("a wreck");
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
        hull: wreck,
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
/// faction with an enemy and a contract, an order on its way to the mate, who is returned, and an order
/// and a report from the mate. The relays' operator has throttled her service.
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
    let line =
        format!("+relay/policy luna_ceres/{captain}=throttled,operator.berth,an unpaid berth");
    let out = say(rig, GOD, &line);
    assert!(out.contains("policy recorded"), "{line}: {out}");
    let member = format!("@faction/add Dock Guild={captain}/level:2/vis:public/title:Agent");
    for line in [
        "@faction/create Dock Guild",
        "@faction/desc Dock Guild=The crews of the crater berths.",
        "@faction/set Dock Guild=aliases:guild",
        "@faction/edge Dock Guild=contracted/Freeport/vis:public",
        member.as_str(),
        "@faction/create Night Lines",
        "@faction/stance Dock Guild=Night Lines/hostile",
        "@faction/resource Dock Guild=influence.docks/4",
        "@region/atlas Ceres station=OOC Area",
    ] {
        rig.tw.exec_ok(GOD, line);
    }
    let npc = mush_core::ObjKind::Npc;
    let voice = rig.tw.world_mut().create(npc, "Old Marrow", GOD, None);
    let voice = voice.expect("the voice of the Guild");
    let line = format!("@faction/principal Dock Guild={voice}");
    rig.tw.exec_ok(GOD, &line);
    let factions = rig.tw.world().module_state::<mush_faction::FactionState>();
    let guild = factions.and_then(|st| st.faction_by_name("Dock Guild"));
    let helped = mush_faction::StandingEffect {
        faction: guild.expect("the Guild").id,
        delta: 6,
    };
    support::with_ctx(&mut rig.tw, |ctx| {
        mush_faction::record_standing(ctx, "haul:4001", captain, &[helped], "A haul delivered.")
            .expect("the receipt");
    });
    let mate = pilot(rig, "Mate", 303);
    let sent = rig.tw.world().world_ic_now();
    let order = |id, from, to, text: &str| {
        Envelope::issue(id, from, to, text.to_owned(), 1, sent.clone()).expect("an order")
    };
    let contact = mush_core::ContactId::from_bytes([0xd1; 16]);
    let report = Envelope::report(3, mate, captain, contact, 1, sent.clone()).expect("a report");
    let book = rig
        .tw
        .world_mut()
        .module_state_mut::<PropagationStore>()
        .expect("propagation");
    for envelope in [
        order(1, captain, mate, "Hold the berth.")
            .in_state(EnvelopeState::Transmitted, sent.clone()),
        order(2, mate, captain, "Load the passengers first.")
            .in_state(EnvelopeState::Delivered, sent.clone()),
        report.in_state(EnvelopeState::Delivered, sent.clone()),
    ] {
        book.put_envelope(envelope).expect("the envelope is kept");
    }
    mate
}

/// An official of the relay foundry who stands there, and has what the foundry and the cruiser can show: a pair to
/// collect, one with a half put up in the room, and one that fits the cruiser, whom they command.
fn foundry_business(rig: &mut Rig) -> ObjId {
    let wright = pilot(rig, "Wright", 305);
    let f = tacsim::relay_foundry::current(rig.tw.world());
    let f = f.expect("the foundry").clone();
    let program = tacsim::relay_mobile::current(rig.tw.world());
    let (hull, fleet) = program.map(|p| (p.hull, p.fleet)).expect("the program");
    for (org, power) in [
        (f.owner, "economy.account.post"),
        (f.owner, "vault.withdraw"),
        (fleet, "economy.account.post"),
    ] {
        let line = format!("@org/grant {wright}={org} {power}");
        let out = say(rig, GOD, &line);
        assert!(out.contains("Granted "), "{line}: {out}");
    }
    let out = say(
        rig,
        GOD,
        &format!("@asset/assign {hull}={wright} Fleet command"),
    );
    assert!(out.contains("Assigned"), "{out}");
    let orders = [0xd1_u64, 0xd2, 0xd3];
    let receipts = orders.map(|order| {
        let receipt = tacsim::relay_foundry::Receipt {
            order,
            lot: LotId(90_100 + order),
            owner: mush_org::PrincipalId::Object(wright),
            actor: wright,
        };
        (order, receipt)
    });
    let book = tacsim::relay_foundry::Fabrications {
        facility: f.facility,
        stocked: true,
        receipts: receipts.into(),
        blanks: BTreeMap::new(),
    };
    let books = handles(&rig.tw).families.relay_fabrications;
    put(rig, &books, &f.facility, book);
    teleport(&mut rig.tw, wright, f.place);
    for order in &orders[1..] {
        let out = say(rig, wright, &format!("+relaypair/collect {order:016x}"));
        assert!(out.contains("titled halves"), "{out}");
    }
    let made = tacsim::relay_foundry::current(rig.tw.world()).expect("the foundry");
    let [half, _] = made.machines[&orders[1]].halves;
    let mast = mush_core::ObjKind::Thing;
    let mast = rig
        .tw
        .world_mut()
        .create(mast, "Gallery mast", wright, Some(f.place));
    let mast = mast.expect("a mount");
    let line = format!("+relaypair/install {half}={mast} org:{}", fleet.0);
    let out = say(rig, wright, &line);
    assert!(out.contains("installed at"), "{line}: {out}");
    wright
}

/// Twenty of the captain's alloys posted at Stickney as one lot, which is sold only whole; the
/// command that takes it down again.
fn posted_lot(rig: &mut Rig, captain: ObjId, hold: mush_economy::VaultId) -> String {
    seed_pool(rig, hold, "structural_alloys", 20, LotId(90_011));
    let _ = say(
        rig,
        captain,
        &format!("@inv/crystallize #{}/structural_alloys=20/4", hold.0),
    );
    let lots = say(
        rig,
        captain,
        &format!("@inv/lots #{} structural_alloys", hold.0),
    );
    let lot = lots.lines().find_map(|line| line.trim().split_once(" — "));
    let (lot, _) = lot.unwrap_or_else(|| panic!("the lot: {lots}"));
    let out = say(rig, captain, &format!("+market/post {lot} price=30000"));
    let listing = out.split_once("Listed for sale as #").map(|(_, rest)| {
        rest.chars()
            .take_while(char::is_ascii_digit)
            .collect::<String>()
    });
    let listing = listing.unwrap_or_else(|| panic!("the listing: {out}"));
    format!("+market/withdraw {listing}")
}

/// The frame that answers a plan which `who` files or checks whole.
fn plan_frame(rig: &mut Rig, who: ObjId, line: &str) -> Value {
    let events = rig.tw.run(who, &format!("+ship/order {line}"));
    let frame = events.into_iter().find_map(|(_, event)| match event {
        OutputEvent::Panel { feed, data, .. } if feed == tacsim::port::draft::PLAN_FEED => {
            Some(data)
        }
        _ => None,
    });
    frame.unwrap_or_else(|| panic!("an answer to {line}"))
}

/// A unit of a house's goods that the captain bought at Stickney, and the price of another that they
/// asked and can still take.
fn orders(rig: &mut Rig, captain: ObjId) {
    let market = rig.tw.world().module_state::<mush_market::MarketStore>();
    let mut listings = market.expect("the market").live_listings();
    let ask = listings.find(|l| {
        l.market.as_str() == "stickney" && matches!(l.source, mush_market::Supply::Stock { .. })
    });
    let ask = ask.expect("a house's ask").id;
    drop(listings);
    let quote = format!("+market/quote {ask}=1");
    let asked = say(rig, captain, &quote);
    let id = asked
        .split_once("Quote #")
        .and_then(|(_, rest)| rest.split_once(':'));
    let (id, _) = id.unwrap_or_else(|| panic!("a price: {asked}"));
    let out = say(rig, captain, &format!("+market/accept {id}"));
    assert!(out.contains("Agreed. Contract #"), "{out}");
    let asked = say(rig, captain, &quote);
    assert!(asked.contains("Quote #"), "{asked}");
}

/// An organization whose treasury the captain signs for with `mate`, and which wants a payment that one
/// of them has signed. The captain has set money aside, and is offered a contract.
fn treasury(rig: &mut Rig, captain: ObjId, mate: ObjId) {
    let purser = pilot(rig, "Purser", 305);
    for line in [
        format!("@account/open #{}={}", purser.0, tacsim::CREDIT),
        "@org/create Larkline".to_owned(),
        format!("@org/grant #{}=Larkline economy.account.post", purser.0),
        format!("@org/grant #{}=Larkline economy.account.approve", captain.0),
        format!("@org/grant #{}=Larkline economy.account.view", captain.0),
        format!("@org/grant #{}=Larkline economy.account.approve", mate.0),
        format!("@account/open org:Larkline={}", tacsim::CREDIT),
    ] {
        let _ = say(rig, GOD, &line);
    }
    let own = |rig: &Rig, who| {
        let account = tacsim::port::credit::own_account(rig.tw.world(), who);
        account.expect("an account").id
    };
    let (theirs, hers) = (own(rig, captain), own(rig, purser));
    let lark = {
        let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
        let accounts = economy.expect("the economy").snapshot().accounts();
        accounts.map(|a| a.id).max().expect("the treasury")
    };
    let source = crate::driving_rig::port_map(&rig.tw, "ceres_port").treasury;
    for line in [
        format!("@econ/mint {}={} 5000000", source.expect("one"), lark.0),
        format!("@econ/mint {}={} 50000", source.expect("one"), hers.0),
        format!("@account/approval {}=100000 threshold:2", lark.0),
    ] {
        let _ = say(rig, GOD, &line);
    }
    let out = say(
        rig,
        purser,
        &format!("@econ/pay {}={} 1250000", lark.0, theirs.0),
    );
    assert!(out.contains("Approval required: request #"), "{out}");
    let request = {
        let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
        let mut waiting = economy.expect("the economy").snapshot().pending_approvals();
        waiting.next().expect("the request").id
    };
    let _ = say(rig, mate, &format!("@econ/approve {request}"));
    let place = format!(
        "@hold/place {}=15000 for=#{} the berth at Ceres",
        theirs.0, purser.0
    );
    let out = say(rig, captain, &place);
    assert!(out.contains("Reserved: hold #"), "{out}");
    let out = say(rig, purser, "@contract/draft Letters to Ceres");
    let id = out.split_once('#').map(|(_, rest)| rest);
    let id = id.map(|rest| {
        rest.chars()
            .take_while(char::is_ascii_digit)
            .collect::<String>()
    });
    let id = id.unwrap_or_else(|| panic!("the contract: {out}"));
    for line in [
        format!("@contract/party {id}=#{}", captain.0),
        format!("@contract/pay {id}={} 20000", hers.0),
        format!("@contract/remainder {id}={}", theirs.0),
        format!("@contract/condition {id}=attest party:#{}", captain.0),
        format!("@contract/condition {id}=before 604800"),
        format!("@contract/offer {id}"),
    ] {
        let _ = say(rig, purser, &line);
    }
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
    support::with_ctx(&mut rig.tw, |ctx| {
        let (hull, station) = (ObjId(digger_row.hull), mush_sim::StationId::new("mate"));
        let station = station.expect("a station id");
        let channels = [mush_core::ChannelId::new("comms").expect("a channel id")].into();
        mush_sim::declare_station(ctx, hull, &station, "mate", &channels, None, 1)
            .expect("the station");
        mush_sim::commands::assign_station(ctx, hull, &station, digger).expect("the seat");
    });
    let out = say(&mut rig, digger, "+request Rig lamp=The mast lamp is out.");
    assert!(out.contains("Request filed"), "{out}");
    let note = "+note me/route=Block C first, then home by way of Ceres.";
    let out = run(&mut rig.tw, digger, note);
    assert!(out.contains("Note 'route' set"), "{out}");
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
        json!({ "sections": [
            "license", "end_user", "rigs", "stations", "claims", "salvage", "used_hulls",
            "open_fields", "active_fields", "tickets", "notes",
        ] }),
    );
    let telemetry = &first(&operations, "/rigs")["telemetry"];
    assert_eq!(telemetry["state"], "out", "{telemetry}");
    assert!(telemetry["act"].is_object(), "{telemetry}");
    let _ = first(telemetry, "/recent_log");
    assert_eq!(first(&operations, "/claims")["claim"]["is_own"], true);
    for list in [
        "stations",
        "salvage/known_salvage",
        "salvage/custody",
        "open_fields",
        "tickets",
        "notes",
    ] {
        let _ = first(&operations, &format!("/{list}"));
    }

    // Staff answer him, and he reads the whole thread of the one that he names.
    let id = first(&operations, "/tickets")["id"].clone();
    let line = format!("+job/comment {id}=Swap it at the Ceres yard.");
    let out = say(&mut rig, GOD, &line);
    assert!(out.contains("Comment added"), "{out}");
    let ticket = support::pull_feed(
        &mut rig.tw,
        digger,
        tacsim::port_operations_feed::PORT_OPERATIONS_FEED,
        json!({ "sections": ["tickets"], "ticket_id": id }),
    );
    let thread = first(&ticket, "/tickets/rows/0/comments");
    assert_eq!(thread["text"], "The mast lamp is out.");

    // B-540: on a site's pad she is settled, and not docked.
    let settled = support::pull_feed(
        &mut rig.tw,
        digger,
        tacsim::port_fleet_feed::PORT_FLEET_FEED,
        json!({ "sections": ["hulls"] }),
    );
    let hull = first(&settled, "/hulls");
    assert_eq!(hull["berth_state"], "settled", "{hull}");
    assert_eq!(hull["port"], AHUNA, "{hull}");
    // So `port.trade` says to everybody aboard, a guest too.
    let guest = rig.tw.spawn_player("Guest");
    let airlock = ObjId(digger_row.rooms[&cid("airlock")]);
    teleport(&mut rig.tw, guest, airlock);
    for who in [digger, guest] {
        let trade = support::pull_feed(
            &mut rig.tw,
            who,
            tacsim::client_sync::PORT_TRADE_FEED,
            json!({ "sections": ["ship"] }),
        );
        for key in ["hull_id", "berth_state", "port", "port_name"] {
            assert_eq!(trade["ship"][key], hull[key], "{key}: {trade}");
        }
    }

    // ---- A prospector at Ceres who asks about a mining site ----
    let (scout, _) = prospector(&mut rig, "Scout", 305, "Dry Heron");
    let to_site = support::pull_feed(
        &mut rig.tw,
        scout,
        tacsim::port_passage_feed::PORT_PASSAGE_FEED,
        json!({ "to": "ahuna" }),
    );
    // The leg home is the one that `+ship/plan` prints, empty and with the hold full of ore.
    let plan = run(&mut rig.tw, scout, "+ship/plan ahuna");
    let home = &to_site["passage"]["home_leg"];
    for leg in [home, &home["laden"]] {
        let line = format!(
            "burn {} t, {} crew-days at throttle={}, the most",
            leg["burn_t"], leg["crew_days"], leg["throttle_permille"]
        );
        assert!(plan.contains(&line), "{line}: {plan}");
    }
    let laden = format!("with a full hold ({} t of ore)", home["laden"]["cargo_t"]);
    assert!(plan.contains(&laden), "{laden}: {plan}");
    let figure = |of: &Value, key: &str| of[key].as_u64().expect("a figure");
    let passage = &to_site["passage"];
    assert_eq!(
        figure(passage, "tank_needed_t"),
        figure(passage, "burn_t") + figure(home, "burn_t") + figure(passage, "maneuver_t"),
        "{passage}"
    );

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

    let every_network = json!({ "sections": [
        "relays", "envelopes", "factions", "my_memberships", "regions", "stances", "law_receipts",
        "relay_foundry", "relay_fleet", "isidis_operation",
    ] });
    let mut pull = |feed, asked| support::pull_feed(&mut rig.tw, captain, feed, asked);
    let industry = pull(
        tacsim::port_industry_feed::PORT_INDUSTRY_FEED,
        json!({ "sections": ["facilities", "recipes", "orders", "bay", "core_shop"] }),
    );
    let network = pull(
        tacsim::port_network_feed::PORT_NETWORK_FEED,
        every_network.clone(),
    );
    let dossier = pull(
        tacsim::port_network_feed::PORT_NETWORK_FEED,
        json!({ "sections": ["factions"], "faction": "guild" }),
    );
    orders(&mut rig, captain);
    // A region says where it lies as `+territory` does, and the prices of the relays are the board's.
    let at = &first(&network, "/regions")["footprint"];
    let word = |key: &str| at[key].as_str().expect("a word").to_owned();
    let meters = |key: &str| at[key].as_f64().expect("a length");
    let map = format!(
        "[map: {} {}, {:.0} m × {:.0} m at ({:.0}, {:.0})]",
        word("kind"),
        word("name"),
        meters("width_m"),
        meters("height_m"),
        meters("x_m"),
        meters("y_m"),
    );
    let territory = run(&mut rig.tw, captain, "+territory Ceres station");
    let board = run(&mut rig.tw, captain, "+relay");
    let tariff = &network["relays"]["tariff"];
    let [standard, priority, unit] =
        ["standard_minor", "priority_minor", "unit_bytes"].map(|key| &tariff[key]);
    let prices =
        format!("Standard {standard} / Priority {priority} minor credits per {unit}-byte unit");
    let said = [territory.contains(&map), board.contains(&prices)];
    assert_eq!(said, [true; 2], "{map} {territory}\n{prices} {board}");
    let pending = board.contains("paid purchases unavailable");
    assert_eq!(tariff["is_on_sale"], !pending, "{board}");
    let withdraw = posted_lot(&mut rig, captain, hold);
    treasury(&mut rig, captain, mate);
    // Two lots of metals beside the posted one, which can be made one.
    seed_pool(&mut rig, hold, "metals", 9, LotId(90_012));
    for _ in 0..2 {
        let line = format!("@inv/crystallize #{}/metals=4/4", hold.0);
        let _ = say(&mut rig, captain, &line);
    }
    read_lots_again(&mut rig.tw);
    // A thing of the captain's own, lent to nobody.
    let thing = mush_core::ObjKind::Thing;
    let lamp = rig
        .tw
        .world_mut()
        .create(thing, "Spare mast lamp", GOD, Some(captain));
    let line = format!("@asset/title {}={captain}", lamp.expect("a lamp"));
    let out = say(&mut rig, GOD, &line);
    assert!(out.contains("Title recorded"), "{out}");
    // One tonne sold, which has not left the hold yet.
    let kasei = mush_core::CanonicalId::new("kasei").expect("an id");
    let metals = mush_core::CanonicalId::new("metals").expect("an id");
    let vendors = &port_map(&rig.tw, "stickney_port").vendors;
    let sell = format!(
        "+market/sell {}=1 from={}",
        vendors[&kasei].bids[&metals].listing, hold.0
    );
    let out = run(&mut rig.tw, captain, &sell);
    assert!(out.contains("Sold "), "{out}");
    let finance = support::pull_feed(
        &mut rig.tw,
        captain,
        tacsim::port_finance_feed::PORT_FINANCE_FEED,
        json!({ "sections": [
            "credit", "accounts", "approvals", "holds", "assets", "vaults", "lots", "coop", "coop_offer",
            "obligations", "contracts", "my_listings", "my_orders", "my_sales", "market_history", "order_depth",
        ] }),
    );
    // The tonne lands, and the inventory's sweep sees it, so that the sale does not hold her at the berth.
    settle(&mut rig);
    let swept = rig.tw.world().now().saturating_add(62);
    rig.tw.set_now(swept);
    let _ = rig.tw.fire_due(swept.saturating_mul(1_000));
    let _ = say(&mut rig, captain, &withdraw);

    let bill = &first(&industry, "/orders")["bill"];
    let held = |line: usize| json!([bill[line]["delivered"], bill[line]["shortfall"]]);
    assert_eq!([held(0), held(1)], [json!([5, 0]), json!([0, 1])], "{bill}");
    assert!(industry["facilities"]["works"].is_object());
    let _ = first(&industry, "/recipes/works");
    let _ = first(&industry, "/bay");

    for list in [
        "accounts",
        "approvals",
        "holds",
        "assets",
        "vaults",
        "lots",
        "obligations",
        "contracts",
        "my_listings",
        "my_orders",
        "my_sales",
        "market_history",
    ] {
        let _ = first(&finance, &format!("/{list}"));
    }
    let lots = finance["lots"]["rows"].as_array().expect("the lots").iter();
    let lots: Vec<Value> = lots
        .map(|lot| json!([lot["good"], lot["is_listed"], lot["can_merge"]]))
        .collect();
    let posted = json!(["structural_alloys", true, false]);
    let loose = json!(["metals", false, true]);
    assert_eq!(lots, [loose.clone(), loose, posted]);
    assert_eq!(finance["coop"]["status"], "active");
    assert_eq!(finance["coop"]["in_force"], true);
    let request = &first(&finance, "/approvals")["accounts"][0];
    let signed = [&request["approved_count"], &request["needed_count"]];
    assert_eq!(signed, [&json!(1), &json!(2)], "{request}");
    let offer = &first(&finance, "/contracts")["conditions"][0];
    assert_eq!(offer["number"], 0, "{offer}");
    let states = finance["my_orders"]["rows"].as_array().expect("the orders");
    let states: Vec<&Value> = states.iter().map(|order| &order["state"]).collect();
    assert_eq!(states[0], "open", "{states:?}");
    assert_eq!(states.len(), 2, "{states:?}");
    let debt = first(&finance, "/obligations");
    assert!(debt["counterparty"].is_object() && debt["due"].is_object());
    let book = finance["order_depth"]["rows"].as_array().expect("the book");
    for side in ["asks", "bids", "whole_lots"] {
        let priced = |row: &Value| row[side]["total"].as_u64() > Some(0);
        assert!(book.iter().any(priced), "{side} at Stickney");
    }

    assert_eq!(
        first(&network, "/relays/private_grants")["pair"],
        "luna_ceres"
    );
    let order = first(&network, "/envelopes");
    assert_eq!(order["state"], "delivered");
    assert_eq!(order["player_text"], "Load the passengers first.");
    assert_eq!(first(&network, "/relays/pairs")["service"], "throttled");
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
        every_network,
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

    // ---- Another, who acts for the organization that operates the relays ----
    let official = pilot(&mut rig, "Official", 304);
    let operator = mush_propagation::routing::registry(rig.tw.world())
        .expect("the relay registry")
        .operator
        .0;
    for right in ["relay.speak", "relay.inspect"] {
        let line = format!("@org/grant {official}={operator} {right}");
        let out = say(&mut rig, GOD, &line);
        assert!(out.contains("Granted "), "{line}: {out}");
    }
    let represent = format!("+relay/represent org:{operator}");
    let out = say(&mut rig, official, &represent);
    assert!(out.contains("principal selected"), "{out}");
    let operator_view = support::pull_feed(
        &mut rig.tw,
        official,
        tacsim::port_network_feed::PORT_NETWORK_FEED,
        json!({ "sections": ["relays"] }),
    );

    // ---- An official of the relay foundry, who owns three pairs and commands the relief cruiser ----
    let wright = foundry_business(&mut rig);
    let foundry = support::pull_feed(
        &mut rig.tw,
        wright,
        tacsim::port_network_feed::PORT_NETWORK_FEED,
        json!({ "sections": ["relay_foundry", "relay_fleet"] }),
    );
    let can = |path: &str, key: &str| {
        let rows = foundry
            .pointer(path)
            .and_then(|list| list["rows"].as_array());
        let rows = rows.unwrap_or_else(|| panic!("{path}: {foundry}")).iter();
        rows.map(|row| row[key].clone()).collect::<Vec<_>>()
    };
    let collect = can("/relay_foundry/pairs", "can_collect");
    assert_eq!(collect, [json!(true), Value::Null, Value::Null]);
    let refit = can("/relay_fleet/refits", "can_refit");
    assert_eq!(refit, [json!(false), json!(true)]);

    // ---- Her passenger aboard and her sailing plan at work ----
    passengers::invite(&mut rig, captain, traveler, booking);
    passengers::captain_boards_at_stickney(&mut rig, captain);
    // The voyage home before it is filed.
    let home = support::pull_feed(
        &mut rig.tw,
        captain,
        tacsim::port_passage_feed::PORT_PASSAGE_FEED,
        json!({ "to": "ceres", "via": "kirkwood" }),
    );
    // Then a plan that has not begun, with what each trade would do as the board stands: checked as a
    // whole, once with two orders that cannot be filed, and then filed.
    let steps = [
        "buy structural_alloys 2 max=500",
        "sell instrument_boards all",
        "depart ceres at=+2h via=kirkwood",
    ];
    let checked = plan_frame(&mut rig, captain, &format!("check {}", steps.join("; ")));
    let bad = "file buy moonbeams 2; stop; depart titan";
    let refused = plan_frame(&mut rig, captain, bad);
    assert_eq!(refused["refused_count"], 2, "both are told: {refused}");
    for step in steps {
        let out = run(&mut rig.tw, captain, &format!("+ship/order {step}"));
        assert!(out.contains("filed"), "{step}: {out}");
    }
    let planned = support::pull_feed(
        &mut rig.tw,
        captain,
        tacsim::port_fleet_feed::PORT_FLEET_FEED,
        json!({ "sections": ["hulls"] }),
    );
    let _ = run(&mut rig.tw, captain, "+ship/order clear");
    let out = run(&mut rig.tw, captain, "+ship/order depart ceres");
    assert!(out.contains("filed"), "{out}");
    // The burn is staged and not landed, so the step is in flight.
    let (_, burn) = fire(&mut rig);
    let fleet = support::pull_feed(
        &mut rig.tw,
        captain,
        tacsim::port_fleet_feed::PORT_FLEET_FEED,
        json!({ "sections": ["hulls", "passengers", "captives", "crew_status", "unit_grants"] }),
    );
    let hull = first(&fleet, "/hulls");
    assert!(hull["orders_plan"]["inflight"].is_object(), "{hull}");
    assert!(hull["voyage"]["pending"].is_object(), "{hull}");
    assert_eq!(first(&fleet, "/passengers")["phase"], "aboard");

    // ---- The two of them on their way ----
    land_quietly(&mut rig, &burn);
    for _ in 0..2 {
        let (_, queued) = fire(&mut rig);
        land_quietly(&mut rig, &queued);
    }
    let under_way = support::pull_feed(
        &mut rig.tw,
        captain,
        tacsim::port_fleet_feed::PORT_FLEET_FEED,
        json!({ "sections": ["hulls"] }),
    );

    for (name, frame, shown) in [
        ("port_industry.json", &industry, &[][..]),
        ("port_finance.json", &finance, &[]),
        ("port_fleet.json", &fleet, &[]),
        (
            "port_fleet_plan.json",
            &planned,
            &[
                "/hulls/rows/0/orders_plan/steps/rows/0/forecast/vendor_name",
                "/hulls/rows/0/orders_plan/steps/rows/1/forecast/cut_by_text",
                "/hulls/rows/0/orders_plan/steps/rows/2/what/via_label",
            ],
        ),
        (
            "port_fleet_under_way.json",
            &under_way,
            &[
                "/hulls/rows/0/voyage/passage",
                "/hulls/rows/0/voyage/legs/0/due_ic",
                "/hulls/rows/0/voyage/departed",
                "/hulls/rows/0/orders_plan/recent_log/rows",
            ],
        ),
        (
            "port_passage.json",
            &home,
            &[
                "/destinations/0/via_options/0/via_label",
                "/passage/waypoints/0/via",
                "/passage/room/0/units",
            ],
        ),
        (
            "port_passage_site.json",
            &to_site,
            &[
                "/passage/home_leg/laden/burn_t",
                "/passage/depart_blocked_text",
            ],
        ),
        (
            "port_plan.json",
            &checked,
            &["/orders/0/forecast/vendor_name", "/most_text"],
        ),
        (
            "port_plan_refused.json",
            &refused,
            &["/orders/0/refused_text"],
        ),
        ("port_operations.json", &operations, &[]),
        (
            "port_operations_ticket.json",
            &ticket,
            &["/tickets/rows/0/comments/rows"],
        ),
        (
            "port_network.json",
            &network,
            &[
                "/factions/rows/0/edges",
                "/regions/rows/0/footprint",
                "/relays/tariff",
            ],
        ),
        (
            "port_network_faction.json",
            &dossier,
            &[
                "/factions/rows/0/standing/receipts/rows",
                "/factions/rows/0/members/rows",
                "/factions/rows/0/voices",
                "/factions/rows/0/resources",
            ],
        ),
        (
            "port_network_operator.json",
            &operator_view,
            &["/relays/representation", "/relays/pairs/rows/0/endpoints"],
        ),
        (
            "port_network_foundry.json",
            &foundry,
            &[
                "/relay_foundry/blanks",
                "/relay_foundry/pairs/rows/1/halves",
                "/relay_foundry/mounts_here/rows",
                "/relay_fleet/payments",
            ],
        ),
    ] {
        hold_sample(name, frame, shown).expect("the sample");
    }
}
