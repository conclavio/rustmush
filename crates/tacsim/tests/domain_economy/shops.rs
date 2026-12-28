//! **The shops of a port** ([`tacsim::port::shops`]): a view over its goods.
//!
//! 1. The shipped table covers the shipped lane and casts: every good that a port trades has one shop,
//!    and every shop has rooms, a keeper who stands in the first of them, and a row to show.
//! 2. In a stocked world `port.trade`, `+market/list` and `look` agree with the table, port by port.
//! 3. A shop refuses no trade, and the person who signs is the keeper of the shop where they sign for
//!    no house of their own.
//! 4. A world with the cast of before has the shops at once. Its cast then takes the armorer, and no
//!    money, stock or listing moves.

use std::collections::{BTreeMap, BTreeSet, HashMap};
use std::sync::Arc;

use mush_core::{GOD, LIMBO, ObjId};
use mush_economy::VaultId;
use mush_inventory::LotId;
use mush_market::{MarketId, MarketStore, VenueGate as _};
use mush_org::PrincipalId;
use mush_tactics::field_ops::{ComponentCondition, ProvenanceLegalityStatus};
use serde_json::{Value, json};
use tacsim::definitions::content::{CAST_CERES_PACK, CAST_SOURCES};
use tacsim::pack::PackEntry;
use tacsim::port::PortDef;
use tacsim::port::bay_work::INTACT_GRADE;
use tacsim::port::board::BOARD_HEADING;
use tacsim::port::shops::{SHOPS_JSON, Shop, shop_of, shops_of};

use crate::driving_rig::{
    MapOracle, Rig, Roster, cid, drain, hold_pool, hold_vault_of, install_oracle, land_all,
    land_quietly, lane, no_refused_writes, pilot, port_map, prospector, rig_config, run,
    seed_part_at, seed_pool, station_room, stock, stocked, store, sweep, teleport, with_offer_keys,
};
use crate::geology_keyed::{KEY_1, secret};
use crate::support::{self, pull_feed};

const CERES: &str = "ceres_port";
const ARMORER: &str = "npc.zabala_quinn";
/// The rows that each shop shows in a fresh world.
const ROWS: [(&str, &[(&str, usize)]); 6] = [
    (
        "ceres",
        &[
            ("metals", 7),
            ("ice", 3),
            ("stores", 2),
            ("arms", 17),
            ("assay", 22),
        ],
    ),
    (
        "stickney",
        &[("metals", 8), ("parts", 15), ("rounds", 8), ("stores", 1)],
    ),
    (
        "luna",
        &[("metals", 3), ("instruments", 2), ("ice", 2), ("stores", 3)],
    ),
    ("deimos", &[("reserve", 4), ("bonded", 2)]),
    ("isidis", &[("fuel", 1)]),
    ("titan", &[("company", 5), ("stores", 2), ("townships", 2)]),
];

/// The ports of the shipped lane that trade, by their entry.
fn ports() -> Vec<(String, PortDef)> {
    lane()
        .entries()
        .iter()
        .filter_map(|(entry, row)| match row {
            PackEntry::Port(def) if !def.vendors.is_empty() => {
                Some((entry.to_string(), def.clone()))
            }
            _ => None,
        })
        .collect()
}

/// The goods of a port's asks, then of its bids, as a board lists them.
fn authored(def: &PortDef) -> Vec<(bool, &str)> {
    let asks = def.vendors.iter().flat_map(|v| &v.asks);
    let bids = def.vendors.iter().flat_map(|v| &v.bids);
    asks.map(|ask| (false, ask.good.as_str()))
        .chain(bids.map(|bid| (true, bid.good.as_str())))
        .collect()
}

#[test]
fn the_shipped_shops_cover_every_good_and_each_has_a_room_and_a_keeper() {
    let table: Value = serde_json::from_str(SHOPS_JSON).expect("JSON");
    let venues: BTreeSet<&str> = table["ports"]
        .as_object()
        .expect("ports")
        .keys()
        .map(String::as_str)
        .collect();
    let ports = ports();
    let of_the_lane: BTreeSet<&str> = ports.iter().map(|(_, def)| def.venue.as_str()).collect();
    assert_eq!(venues, of_the_lane);
    let casts: Vec<Value> = CAST_SOURCES
        .iter()
        .map(|(_, json)| serde_json::from_str(json).expect("JSON"))
        .collect();
    for (venue, rows) in ROWS {
        let (_, def) = ports
            .iter()
            .find(|(_, def)| def.venue.as_str() == venue)
            .expect("a port of the lane");
        let goods = authored(def);
        let emergency = def.emergency.iter().flat_map(|bid| &bid.goods);
        for good in goods
            .iter()
            .map(|(_, good)| *good)
            .chain(emergency.map(|g| g.as_str()))
        {
            assert!(
                shop_of(def, good).is_some(),
                "{venue}: no shop deals in {good}"
            );
        }
        let boards: BTreeSet<_> = def
            .vendors
            .iter()
            .flat_map(|v| {
                let asks = v.asks.iter().flat_map(|ask| &ask.boards);
                asks.chain(v.bids.iter().flat_map(|bid| &bid.boards))
            })
            .collect();
        let shops: Vec<(&str, usize)> = shops_of(def)
            .iter()
            .map(|shop| {
                let traded = goods.iter().filter(|(_, good)| shop.takes(good)).count();
                (shop.id.as_str(), traded)
            })
            .collect();
        assert_eq!(shops, rows, "{venue}");
        // The port's map records the room of a role that an ask or a bid names, and each of those rooms
        // keeps a board.
        let counters: BTreeSet<_> = shops_of(def).iter().flat_map(|s| &s.rooms).collect();
        assert_eq!(counters, boards, "{venue}");
        for shop in shops_of(def) {
            let keeper = casts
                .iter()
                .map(|cast| &cast["entries"][shop.keeper.as_str()]["def"])
                .find(|npc| npc["room_pack"] == def.area.as_str())
                .unwrap_or_else(|| panic!("{venue} {}: {} is in no cast", shop.id, shop.keeper));
            let first = format!("{}.{}", def.area, keeper["room"].as_str().expect("a room"));
            assert_eq!(def.rooms[&shop.rooms[0]], first, "{venue} {}", shop.id);
        }
    }
}

/// Every page of what `who` may trade where they stand, and the shops there.
fn board(rig: &mut Rig, who: ObjId) -> (Vec<Value>, Value) {
    let (mut rows, mut asked) = (Vec::new(), json!({ "sections": ["listings"] }));
    loop {
        let frame = pull_feed(&mut rig.tw, who, "port.trade", asked.clone());
        rows.extend(frame["listings"].as_array().expect("rows").clone());
        if frame["next_after"].is_null() {
            return (rows, frame["shops"].clone());
        }
        asked["after"] = frame["next_after"].clone();
    }
}

fn texts<'a>(rows: &'a Value, key: &str) -> Vec<&'a str> {
    let rows = rows.as_array().expect("rows").iter();
    rows.map(|row| row[key].as_str().unwrap_or("nobody"))
        .collect()
}

/// The lines of a room's board, without those of what a house has to pay with.
fn look(rig: &mut Rig, who: ObjId) -> Vec<String> {
    run(&mut rig.tw, who, "look")
        .lines()
        .skip_while(|line| *line != BOARD_HEADING)
        .skip(1)
        .take_while(|line| line.starts_with("  "))
        .filter(|line| !line.ends_with("on hand to pay for what it buys."))
        .map(str::to_owned)
        .collect()
}

fn market(rig: &Rig) -> &MarketStore {
    let market = rig.tw.world().module_state::<MarketStore>();
    market.expect("the market")
}

#[test]
fn the_feed_the_list_and_the_boards_agree_with_the_table() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 1);
    for (entry, def) in ports() {
        let venue = def.venue.as_str();
        let rooms: BTreeMap<_, _> = def
            .rooms
            .iter()
            .map(|(role, room)| {
                let local = room.strip_prefix(&format!("{}.", def.area)).expect("local");
                (role, (local, station_room(&rig.tw, &entry, local)))
            })
            .collect();
        let mut rows = Vec::new();
        for (role, (local, room)) in &rooms {
            if role.as_str() == "spine" {
                continue;
            }
            teleport(&mut rig.tw, reader, *room);
            let (page, shops) = board(&mut rig, reader);
            rows = page;
            let has_counter = |shop: &Shop| shop.rooms.contains(role);
            for (shop, sent) in shops_of(&def).iter().zip(shops.as_array().expect("shops")) {
                assert_eq!(sent["id"], shop.id.as_str());
                assert_eq!(sent["name"], shop.name);
                assert_eq!(sent["own_list"], shop.id.as_str() == "assay");
                assert_eq!(
                    sent["is_here"],
                    has_counter(shop),
                    "{venue} {local} {}",
                    shop.id
                );
                assert!(sent["keeper_name"].is_string(), "{sent}");
                let want: Vec<Value> = shop
                    .rooms
                    .iter()
                    .map(|role| {
                        let (local, room) = rooms[role];
                        let name = rig.tw.world().get(room).map(|o| o.name.as_str());
                        json!({ "room_id": room.to_string(), "room_entry": local, "room_name": name })
                    })
                    .collect();
                assert_eq!(sent["rooms"], json!(want));
            }
            // The board of a room is that of the shops with a counter there, asks before bids.
            let table = store(&rig.tw).goods().expect("the goods");
            let want: Vec<String> = authored(&def)
                .into_iter()
                .filter(|(_, good)| shop_of(&def, good).is_some_and(has_counter))
                .map(|(is_bid, good)| {
                    let label = &table.good(&cid(good)).expect("a good").label;
                    format!("  {}{label}: ", if is_bid { "wanted, " } else { "" })
                })
                .collect();
            let lines = look(&mut rig, reader);
            assert_eq!(lines.len(), want.len(), "{venue} {local}: {lines:#?}");
            for (line, want) in lines.iter().zip(&want) {
                assert!(line.starts_with(want), "{venue} {local}: {want}{line}");
            }
        }
        let (_, want) = ROWS.iter().find(|(port, _)| *port == venue).expect("rows");
        let rows_of = |id: &str| rows.iter().filter(|row| row["shop"] == id).count();
        let got: Vec<(&str, usize)> = want.iter().map(|(id, _)| (*id, rows_of(id))).collect();
        assert_eq!(got, *want, "{venue}");
        let all: usize = want.iter().map(|(_, count)| count).sum();
        assert_eq!(rows.len(), all, "{venue}: every row has its shop");
    }

    // A keeper who signs for their own house signs for no other: the Yard's row at Kasei's counter has
    // the Yard's person.
    let receiving = station_room(&rig.tw, "stickney_port", "room.p07_receiving");
    teleport(&mut rig.tw, reader, receiving);
    let lines = look(&mut rig, reader);
    for (row, signs) in [
        (
            "  wanted, carbon ore",
            "(Stickney Yards; signed Wren Castillo-Haugen).",
        ),
        (
            "  wanted, water ice",
            "(Kasei Metals; signed Jonas Achterberg-Nkemelu).",
        ),
    ] {
        let line = lines.iter().find(|line| line.starts_with(row)).expect(row);
        assert!(line.ends_with(signs), "{line}");
    }

    // Ceres by name: who keeps what, and the list by hand.
    let exchange = station_room(&rig.tw, CERES, "room.c07_exchange");
    teleport(&mut rig.tw, reader, exchange);
    let (_, shops) = board(&mut rig, reader);
    assert_eq!(
        texts(&shops, "keeper_name"),
        [
            "Margit Søndergaard-Achebe",
            "Rosalind Qureshi-Mbeki",
            "Dov Akintola",
            "Ines Zabala-Quinn",
            "Matthias Kalu"
        ]
    );
    let shops_line = "Shops here: metals, ice (Exchange Hall), stores (Co-op Chandlery), arms \
                      (Dockmaster's Office), assay (Registry & Co-op Desk). One shop: +market/list \
                      shop=arms. Minerals and finds are not on this list: +market/list shop=assay";
    let whole = run(&mut rig.tw, reader, "+market/list");
    assert_eq!(whole.lines().last(), Some(shops_line), "{whole}");
    assert!(whole.contains("(more: +market/list after="), "{whole}");
    let numbers = |said: &str| -> Vec<u64> {
        let listed = said.lines().filter_map(|line| line.strip_prefix('#'));
        listed
            .filter_map(|line| line.split_whitespace().next()?.parse().ok())
            .collect()
    };
    let (rows, _) = board(&mut rig, reader);
    let arms: Vec<u64> = rows
        .iter()
        .filter(|row| row["shop"] == "arms")
        .filter_map(|row| row["id"].as_u64())
        .collect();
    let said = run(&mut rig.tw, reader, "+market/list shop=arms");
    assert_eq!(numbers(&said), arms, "{said}");
    assert!(!said.contains("Shops here"), "{said}");
    // A page further on has the rest of that shop and nothing else.
    let said = run(
        &mut rig.tw,
        reader,
        &format!("+market/list shop=arms after={}", arms[9]),
    );
    assert_eq!(numbers(&said), arms[10..], "{said}");
    let wrong = run(&mut rig.tw, reader, "+market/list shop=nowhere");
    assert_eq!(wrong, "Nothing is for sale.");

    // Away from every port there is no shop.
    teleport(&mut rig.tw, reader, LIMBO);
    let (rows, shops) = board(&mut rig, reader);
    assert_eq!((rows.len(), shops), (0, json!([])));
    let nowhere = run(&mut rig.tw, reader, "+market/list shop=arms");
    assert_eq!(nowhere, "Nothing is for sale.");
}

/// The number of the row of `good` on `side` where `who` stands.
fn row(rig: &mut Rig, who: ObjId, side: &str, good: &str) -> u64 {
    let (rows, _) = board(rig, who);
    rows.iter()
        .find(|row| row["side"] == side && row["good"] == good && row["is_personal"] == false)
        .and_then(|row| row["id"].as_u64())
        .unwrap_or_else(|| panic!("no {side} of {good}"))
}

/// Land what a command staged, and give the port time to answer.
fn settle(rig: &mut Rig, fires: usize) {
    let queued = drain(&mut rig.tw);
    land_all(rig, &queued);
    for _ in 0..fires {
        sweep(&mut rig.tw, 31);
        let queued = drain(&mut rig.tw);
        land_quietly(rig, &queued);
    }
}

/// Buy one unit of `good` where `who` stands: what the accept says.
fn buy(rig: &mut Rig, who: ObjId, good: &str) -> String {
    let ask = row(rig, who, "ask", good);
    let quoted = run(&mut rig.tw, who, &format!("+market/quote {ask}=1"));
    assert!(quoted.contains("Quote #"), "{quoted}");
    let quote = market(rig)
        .quotes_of_buyer(&PrincipalId::Object(who))
        .map(|quote| quote.id)
        .max()
        .expect("a quote");
    let said = run(&mut rig.tw, who, &format!("+market/accept {quote}"));
    settle(rig, 6);
    said
}

/// Sell one unit of `good` into the bid for it where `who` stands: what the sale says.
fn sell(rig: &mut Rig, who: ObjId, good: &str) -> String {
    let bid = row(rig, who, "bid", good);
    let said = run(&mut rig.tw, who, &format!("+market/sell {bid}=1"));
    settle(rig, 12);
    said
}

/// **The minerals push nothing off a first page.** The whole list prints none of them, and its last line
/// says where they are. The first page of the feed has the rows of the other goods that it would have
/// without them, the minerals beside those. No row is lost: the shop's own list has all 22.
#[test]
fn the_minerals_push_no_other_good_off_the_first_page() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 1);
    let exchange = station_room(&rig.tw, CERES, "room.c07_exchange");
    teleport(&mut rig.tw, reader, exchange);
    let numbers = |said: &str| -> Vec<u64> {
        let listed = said.lines().filter_map(|line| line.strip_prefix('#'));
        listed
            .filter_map(|line| line.split_whitespace().next()?.parse().ok())
            .collect()
    };
    let (rows, _) = board(&mut rig, reader);
    let of = |mineral: bool| -> Vec<u64> {
        rows.iter()
            .filter(|row| (row["shop"] == "assay") == mineral)
            .filter_map(|row| row["id"].as_u64())
            .collect()
    };
    let (minerals, others) = (of(true), of(false));
    assert_eq!((minerals.len(), others.len()), (22, 29));
    let ids: BTreeSet<_> = rows.iter().map(|row| row["id"].as_u64()).collect();
    assert_eq!(ids.len(), rows.len(), "no row comes twice");

    let page = pull_feed(
        &mut rig.tw,
        reader,
        "port.trade",
        json!({ "sections": ["listings"] }),
    );
    let first: Vec<u64> = page["listings"]
        .as_array()
        .expect("rows")
        .iter()
        .filter(|row| row["shop"] != "assay")
        .filter_map(|row| row["id"].as_u64())
        .collect();
    assert_eq!(first, others[..mush_market::MARKET_PAGE]);
    assert_eq!(page["next_after"].as_u64(), first.last().copied());

    let list = run(&mut rig.tw, reader, "+market/list");
    assert_eq!(numbers(&list), others[..mush_market::MARKET_PAGE], "{list}");
    let mut own = Vec::new();
    let mut line = "+market/list shop=assay".to_owned();
    loop {
        let said = run(&mut rig.tw, reader, &line);
        own.extend(numbers(&said));
        let Some(more) = said.lines().find_map(|line| line.strip_prefix("(more: ")) else {
            break;
        };
        line = more.trim_end_matches(')').to_owned();
    }
    assert_eq!(own, minerals);

    let registry = station_room(&rig.tw, CERES, "room.c05_registry");
    teleport(&mut rig.tw, reader, registry);
    let lines = look(&mut rig, reader);
    assert_eq!(lines.len(), 22);
    let copper = "  wanted, penny copper: 17.00cr/case, 200 cases more (Freeport Exchange; signed \
                  Matthias Kalu).";
    assert!(lines.iter().any(|line| line == copper), "{lines:#?}");
}

#[test]
fn every_room_trades_every_good_and_the_keeper_of_the_shop_signs() {
    const CANNON: &str = "tacsim.part.weapon.cannon_105";
    let mut rig = stocked();
    let (captain, hull) = prospector(&mut rig, "Captain", 1, "Salt Moth");
    let _ = crate::in5_production::mint(&mut rig, captain);
    let hold = hold_vault_of(&rig.tw, &hull);
    for (n, good) in [
        (1, "structural_alloys"),
        (2, "ice_ore"),
        (3, "amber_tar_ore"),
    ] {
        seed_pool(&mut rig, hold, good, 2, LotId(9_900 + n));
    }
    seed_part_at(
        &mut rig,
        hold,
        CANNON,
        LotId(9_910),
        (ComponentCondition::Intact, INTACT_GRADE),
        ProvenanceLegalityStatus::CleanTitle,
    );
    let chandlery = station_room(&rig.tw, CERES, "room.c08_chandlery");
    teleport(&mut rig.tw, captain, chandlery);
    for (good, signs) in [
        (
            "ammo_ap_30",
            "Ines Zabala-Quinn signs for Belt Carriers' Cooperative.",
        ),
        (
            "provisions",
            "Dov Akintola signs for Belt Carriers' Cooperative.",
        ),
        ("metals", "Margit Søndergaard-Achebe signs for "),
        ("propellant", "Rosalind Qureshi-Mbeki signs for "),
    ] {
        let said = buy(&mut rig, captain, good);
        assert!(said.contains(signs), "{good}: {said}");
    }
    for (good, signs) in [
        (
            "structural_alloys",
            "Margit Søndergaard-Achebe countersigns.",
        ),
        ("ice_ore", "Rosalind Qureshi-Mbeki countersigns."),
        ("amber_tar_ore", "Matthias Kalu countersigns."),
        (CANNON, "Ines Zabala-Quinn countersigns."),
    ] {
        let said = sell(&mut rig, captain, good);
        assert!(said.contains(signs), "{good}: {said}");
    }

    // The board names the same person.
    let office = station_room(&rig.tw, CERES, "room.c14_dockmaster");
    teleport(&mut rig.tw, captain, office);
    let lines = look(&mut rig, captain);
    for line in &lines {
        assert!(line.contains("signed Ines Zabala-Quinn"), "{line}");
    }

    // The workshop's used part and a captain's own ask are in the shop of their good. An ask of
    // theirs at another port is not on the list of a shop here.
    let own = |rig: &mut Rig, vault: VaultId, lot: u64| {
        crate::driving_rig::seed_lot(rig, vault, "ammo_ap_30", 1, LotId(lot));
        let posted = run(
            &mut rig.tw,
            captain,
            &format!("+market/post {} price=2000", LotId(lot)),
        );
        assert!(posted.contains("Listed for sale as #"), "{posted}");
        settle(rig, 1);
        let listing = market(rig)
            .live_listings()
            .find(|listing| listing.source.exact_lot() == Some(LotId(lot)));
        listing.expect("listed").id.0
    };
    let here = own(&mut rig, hold, 9_920);
    let commissary = station_room(&rig.tw, "stickney_port", "room.p09_commissary");
    teleport(&mut rig.tw, captain, commissary);
    let opened = run(&mut rig.tw, captain, "+locker/open");
    assert!(opened.contains("is open"), "{opened}");
    let stickney = MarketId::new("stickney").expect("a venue");
    let locker = tacsim::port::locker::locker_of(rig.tw.world(), captain, &stickney)
        .map(|locker| VaultId(locker.vault))
        .expect("a locker");
    let elsewhere = own(&mut rig, locker, 9_921);
    teleport(&mut rig.tw, captain, office);
    settle(&mut rig, 12);
    let (rows, _) = board(&mut rig, captain);
    let used = rows
        .iter()
        .find(|row| row["good"] == CANNON && row["side"] == "ask")
        .expect("the workshop lists the part");
    assert_eq!(used["shop"], "arms");
    let mine = rows
        .iter()
        .find(|row| row["id"] == here)
        .expect("on the board");
    assert_eq!(
        (&mine["shop"], &mine["is_personal"]),
        (&json!("arms"), &json!(true))
    );
    let listed = run(&mut rig.tw, captain, "+market/list shop=arms");
    assert!(listed.contains(&format!("#{here} ")), "{listed}");
    assert!(!listed.contains(&format!("#{elsewhere} ")), "{listed}");

    // Nobody signs for what the port's authority seized.
    let w = rig.tw.world();
    let registry = tacsim::port::seized::port_authority(w, &cid(CERES)).expect("the authority");
    let seller = PrincipalId::Organization(registry.org);
    let good = mush_economy::CatalogRef {
        ruleset: "tacsim".into(),
        code: "ammo_ap_30".into(),
    };
    let ceres = MarketId::new("ceres").expect("a venue");
    let signs = tacsim::port::PortVenueGate.signatory(w, &ceres, &seller, &good);
    assert_eq!(signs, None);
}

/// The keyed rig of a world that took the Ceres cast before the armorer, and whose server ships the
/// one with them.
fn stocked_on_the_old_cast() -> Rig {
    let mut packs = tacsim::composition::boot_pack_list(true, true).expect("the boot list");
    let slot = packs
        .iter_mut()
        .find(|pack| pack.manifest().id().as_str() == CAST_CERES_PACK)
        .expect("the cast boots");
    *slot = mush_content::load_pack(include_str!("../support/history/ceres_cast.json"))
        .expect("the published cast");
    let cfg = rig_config();
    let (world, registry) = mush_testkit::boot_world();
    let mut modules = Roster(cfg.clone()).modules();
    modules.pop();
    modules.extend(support::roster_booting(cfg.clone(), packs).pop());
    let mut engine =
        mush_core::Engine::with_modules(world, registry, modules).expect("the roster composes");
    let key = tacsim::surface::GeologyBoot::Key(secret(KEY_1));
    assert!(tacsim::surface::install_geology(&mut engine.world, key));
    let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
    engine
        .modules_loaded(HashMap::new(), &mut out, &mut fx)
        .expect("the world boots");
    let mut tw = mush_testkit::TestWorld::from_engine(engine);
    no_refused_writes(&tw);
    with_offer_keys(&mut tw);
    let oracle = Arc::new(MapOracle::default());
    install_oracle(&mut tw, &oracle);
    support::lay_up_haulers(&mut tw);
    let mut rig = Rig {
        tw,
        cfg,
        oracle,
        store: HashMap::new(),
        typed: BTreeMap::new(),
        commerce: None,
        announces: false,
    };
    sweep(&mut rig.tw, 120);
    stock(&mut rig);
    rig
}

/// What must not move: the maps of the ports, the accounts, the listings, and what lies in the
/// storefronts.
fn holdings(rig: &mut Rig) -> Vec<String> {
    let mut held = Vec::new();
    for (entry, def) in ports() {
        let map = port_map(&rig.tw, &entry);
        for (org, vendor) in &map.vendors {
            for good in authored(&def)
                .into_iter()
                .map(|(_, good)| good)
                .collect::<BTreeSet<_>>()
            {
                let units = hold_pool(&mut rig.tw, VaultId(vendor.vault), good);
                held.push(format!("{entry} {org} {good}: {units}"));
            }
        }
        held.push(format!("{map:?}"));
    }
    let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
    held.extend(
        economy
            .expect("the economy")
            .snapshot()
            .accounts()
            .map(|a| format!("{a:?}")),
    );
    held.extend(
        market(rig)
            .live_listings()
            .map(|listing| format!("{listing:?}")),
    );
    held
}

#[test]
fn a_kept_world_has_the_shops_at_once_and_takes_the_armorer_without_moving_a_thing() {
    let mut rig = stocked_on_the_old_cast();
    let (captain, _) = prospector(&mut rig, "Captain", 1, "Salt Moth");
    let _ = crate::in5_production::mint(&mut rig, captain);
    let office = station_room(&rig.tw, CERES, "room.c14_dockmaster");
    teleport(&mut rig.tw, captain, office);
    let cast = |rig: &Rig| {
        let bundle = tacsim::client_sync::world_content_bundle(rig.tw.world(), captain);
        let cast = bundle.find("cast.ceres_freeport").expect("the cast");
        (
            cast.json.contains("npc.qureshi"),
            cast.json.contains(ARMORER),
        )
    };

    // Before: the shop is there, with nobody in it, and the house's own person signs.
    assert_eq!(
        cast(&rig),
        (true, false),
        "the people who are here, and no other"
    );
    let (rows, shops) = board(&mut rig, captain);
    assert_eq!(rows.iter().filter(|row| row["shop"] == "arms").count(), 17);
    let arms = &shops[3];
    assert_eq!(
        (
            &arms["id"],
            &arms["is_here"],
            &arms["keeper_id"],
            &arms["keeper_name"]
        ),
        (&json!("arms"), &json!(true), &Value::Null, &Value::Null)
    );
    let said = buy(&mut rig, captain, "ammo_ap_30");
    assert!(said.contains("Dov Akintola signs for"), "{said}");

    let before = holdings(&mut rig);
    let plan = run(
        &mut rig.tw,
        GOD,
        &format!("@atlas/pack plan {CAST_CERES_PACK}"),
    );
    // One new person, and a sentence more about the buyer of minerals.
    assert_eq!(plan.matches("npc.").count(), 2, "{plan}");
    for line in ["create   npc.zabala_quinn", "update   npc.kalu"] {
        assert!(plan.contains(line), "{plan}");
    }
    let fingerprint = plan
        .split("@atlas/pack apply ")
        .nth(1)
        .and_then(|rest| rest.split_whitespace().next())
        .unwrap_or_else(|| panic!("no fingerprint: {plan}"));
    let applied = run(
        &mut rig.tw,
        GOD,
        &format!("@atlas/pack apply {fingerprint}"),
    );
    assert!(
        applied.contains("1 created, 1 updated, 0 retired"),
        "{applied}"
    );
    assert!(drain(&mut rig.tw).is_empty(), "the apply stages nothing");
    assert_eq!(holdings(&mut rig), before);

    // After: the armorer stands at the counter, is shown to the clients, and signs.
    assert_eq!(cast(&rig), (true, true));
    let (_, shops) = board(&mut rig, captain);
    assert_eq!(shops[3]["keeper_name"], "Ines Zabala-Quinn");
    let keeper: ObjId = shops[3]["keeper_id"]
        .as_str()
        .and_then(|id| id.parse().ok())
        .expect("an id");
    assert_eq!(
        rig.tw.world().get(keeper).and_then(|o| o.location),
        Some(office)
    );
    let said = buy(&mut rig, captain, "ammo_ap_30");
    assert!(said.contains("Ines Zabala-Quinn signs for"), "{said}");

    // Staff can take the armorer out again: the shop stays, and the house's own person signs.
    let gone = run(&mut rig.tw, GOD, &format!("@destroy {keeper}"));
    let (rows, shops) = board(&mut rig, captain);
    assert_eq!(shops[3]["keeper_name"], Value::Null, "{gone}");
    assert_eq!(rows.iter().filter(|row| row["shop"] == "arms").count(), 17);
    let said = buy(&mut rig, captain, "ammo_ap_30");
    assert!(said.contains("Dov Akintola signs for"), "{said}");
}
