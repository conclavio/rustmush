#![cfg(test)]
//! What each picture is of, and the keys that a player presses to get there. The ids are those of
//! `docs/interface/screens.json`.

use serde_json::{Value, json};

use super::super::mind_workshop::tests::trace_data;
use super::super::recorded_server::sample;
use super::super::voyage_strip::tests::recorded;
use super::stage::{PARTS, Stage, event, fixture};

const TAB: &[u8] = b"\t";
const ENTER: &[u8] = b"\r";
/// The windows of the port, the squad desk and the avatar.
const CTRL_T: &[u8] = b"\x14";
const CTRL_B: &[u8] = b"\x02";
const CTRL_G: &[u8] = b"\x07";
const CTRL_F: &[u8] = b"\x06";
const CTRL_K: &[u8] = b"\x0b";
const F10: &[u8] = b"\x1b[21~";
const F11: &[u8] = b"\x1b[23~";
const F12: &[u8] = b"\x1b[24~";

const TRADE: &str = "port.trade";
const FLEET: &str = "port.fleet";
const INDUSTRY: &str = "port.industry";
const OPERATIONS: &str = "port.operations";
const NETWORK: &str = "port.network";

type Step = Box<dyn Fn(&mut Stage)>;

pub struct Capture {
    pub id: &'static str,
    /// Where the player stands, a room of `parts.json`.
    pub room: &'static str,
    /// The sample by whose clock the client goes: what it shows runs out by it.
    pub time: Option<&'static str>,
    /// What the recorded server is to answer. The player has not signed in yet.
    pub before: Step,
    /// From the main screen to the one that is wanted.
    pub go: Step,
    /// What the picture must show, or it is not the one that is wanted. The last step brings it.
    pub says: &'static str,
}

impl Capture {
    fn before(self, before: impl Fn(&mut Stage) + 'static) -> Capture {
        let before = Box::new(before);
        Capture { before, ..self }
    }

    fn at(self, time: &'static str) -> Capture {
        let time = Some(time);
        Capture { time, ..self }
    }

    fn room(self, room: &'static str) -> Capture {
        Capture { room, ..self }
    }
}

fn shot(id: &'static str, says: &'static str, go: impl Fn(&mut Stage) + 'static) -> Capture {
    let (before, go) = (Box::new(|_: &mut Stage| {}), Box::new(go));
    Capture {
        id,
        room: "exchange",
        time: None,
        before,
        go,
        says,
    }
}

/// The same, reached by keys alone.
fn keys(id: &'static str, says: &'static str, keys: &'static [&'static [u8]]) -> Capture {
    shot(id, says, |it| keys.iter().for_each(|keys| it.press(keys)))
}

/// A tab of the port drawer, which opens on Trade in a market.
fn drawer(it: &mut Stage, tab: usize) {
    it.press(CTRL_T);
    (0..tab).for_each(|_| it.press(TAB));
}

/// Tab `number` of the Exchange desk.
fn exchange(it: &mut Stage, number: &[u8]) {
    drawer(it, 0);
    it.press(b"e");
    it.press(number);
}

fn jobs(it: &mut Stage, number: &[u8]) {
    drawer(it, 1);
    it.press(ENTER);
    it.press(number);
}

fn treasury(it: &mut Stage, number: &[u8]) {
    drawer(it, 4);
    it.press(b"s");
    it.press(number);
}

fn ask(it: &mut Stage, kind: &str, words: &str) {
    it.send(&event(
        "request",
        &json!({ "epoch": "recorded", "id": 1, "kind": kind, "prompt": [{ "text": words }] }),
    ));
}

/// The ship of a sample of `port.fleet` is the player's, with the name that she has in the room.
fn hulls(it: &mut Stage, file: &str) {
    let text = fixture(&format!("port/{file}")).to_string();
    let text = text
        .replace("Passenger Moth", "Salt Moth")
        .replace("#449", "#200");
    let sample: Value = serde_json::from_str(&text).expect(file);
    let fleet = it.server.frames.get_mut(FLEET).expect(FLEET);
    for key in ["hulls", "now_ic", "now_utc"] {
        fleet[key] = sample[key].clone();
    }
}

/// She lies at no port, so she can leave for none.
fn at_sea(it: &mut Stage, file: &str, refused: &str) {
    hulls(it, file);
    let passage = it.server.frames.get_mut("port.passage").expect("a passage");
    passage["from"] = json!({ "port": null, "port_name": null, "venue": null });
    passage["aboard_docked_port_name"] = Value::Null;
    passage["destinations"] = json!([]);
    passage["passage"] = Value::Null;
    passage["refused_text"] = json!(refused);
}

fn ship_is(it: &mut Stage, name: &str) {
    let trade = it.server.frames.get_mut(TRADE).expect(TRADE);
    for (key, value) in recorded(name).as_object().expect("a ship") {
        trade["ship"][key] = value.clone();
    }
    trade["ship"]["hull_id"] = json!("#200");
    trade["ship"]["hull_name"] = json!("Salt Moth");
}

/// What the mind of the seat decided last.
pub fn trace() -> Value {
    trace_data(101, 7)
}

/// Two rigs at work at a landing site: one drills, and the other unloads in the bay.
fn rigs_at_work(it: &mut Stage) {
    let mut bay = PARTS["rooms"]["bridge"].clone();
    bay["name"] = json!("Salt Moth — Vehicle Bay");
    bay["ambient"]["ic_time"] = json!({ "unix": 10_600, "hour": 14, "minute": 20, "season": "spring", "time_of_day": "day" });
    let ship = &mut bay["ambient"]["tacsim"];
    ship["unit"] = json!("tacsim.unit.dray_p");
    ship["room"] = json!("bay");
    ship["class"] = json!("Dray-P");
    ship["port"] = json!("ahuna_port");
    ship["settled_pad"] = json!(true);
    ship["rigs"] = json!([{ "slot": 1, "state": "out" }, { "slot": 2, "state": "bay" }]);
    it.send(&event("room", &bay));
    for (tv, slot, state, doing) in [
        (
            301,
            1,
            "out",
            json!({ "kind": "mine", "started_ic": 10_000, "due_ic": 12_400, "k": 2, "cycles": 4, "ore": "carbon ore" }),
        ),
        (
            302,
            2,
            "bay",
            json!({ "kind": "unload", "started_ic": 10_300, "due_ic": 10_900 }),
        ),
    ] {
        it.push(
            "tv.status",
            json!({ "rig": { "tv": tv, "slot": slot, "hull": 200, "operator": 7, "state": state, "doing": doing, "run": null } }),
        );
    }
}

fn seat(it: &mut Stage) {
    it.push("arena.map", fixture("cockpit/arena_map.json"));
    it.push("arena.cockpit", fixture("cockpit/cockpit_frame.json"));
}

fn replay(it: &mut Stage) {
    it.push("arena.replay", fixture("replay/replay_window.json"));
    let mut whole = fixture("replay/replay.json");
    whole["schema"] = json!({ "id": "arena.replay", "version": 1, "shape": "replay" });
    it.push("arena.replay", whole);
    it.push("arena.map", fixture("cockpit/arena_map.json"));
}

/// The helm beside a ship that is out of the fight, while the voyage waits.
fn helm_waits(it: &mut Stage) {
    let mut holotank = fixture("space/space_holotank.json");
    holotank["torpedoes"] = json!([]);
    for contact in holotank["contacts"].as_array_mut().expect("contacts") {
        if contact["you"] != true {
            contact["id"] = json!("raider.14.1");
            contact["kind"] = json!("derelict");
            contact["label"] = json!("Belt Raider");
            contact["locked"] = json!(false);
        }
    }
    let frames = &mut it.server.frames;
    frames.insert("space.holotank".into(), holotank);
    let cockpit = fixture("space/space_cockpit_waiting.json");
    frames.insert("space.cockpit".into(), cockpit);
}

fn helm(it: &mut Stage, names: &[&str]) {
    for name in names {
        let frame = fixture(&format!("space/space_{name}.json"));
        it.server.frames.insert(format!("space.{name}"), frame);
    }
}

pub fn captures() -> Vec<Capture> {
    let mut all = around();
    all.extend(screens());
    all.extend(trade());
    all.extend(sailing_and_coop());
    all.extend(desks());
    all
}

/// The main screen and what lies over it.
fn around() -> Vec<Capture> {
    vec![
        keys("main-log", "Exchange Hall", &[]),
        keys("main-bridge", "Bridge", &[]).room("bridge"),
        keys("main-under-way", "Take Helm", &[])
            .room("underWay")
            .before(|it| ship_is(it, "on the first leg")),
        shot(
            "rig-progress",
            "Rig 2: Unloading into the hold",
            rigs_at_work,
        ),
        keys("main-simulator", "Simulator Lobby", &[]).room("simulator"),
        shot("main-3d-station", "Stowage & Wallet", |it| {
            it.can_draw_pictures();
            it.press(CTRL_G);
        }),
        keys(
            "main-input",
            "say The berth is paid",
            &[
                ENTER,
                b"say The berth is paid until Friday. Load the ore first, and then the crates.",
            ],
        ),
        keys("main-palette", "/quests", &[CTRL_K]),
        keys("main-palette-search", "+market", &[CTRL_K, b"market"]),
        keys("main-key-help", "Esc closes", &[b"?"]),
        shot("main-ask-confirm", "Seal the outcome", |it| {
            ask(it, "confirm", "Seal the outcome of this scene?");
        }),
        shot("main-ask-text", "Name this scene.", |it| {
            ask(it, "text", "Name this scene.")
        }),
        keys("quests-log", "Objectives:", &[F11]),
        keys("quests-offer", "Someone at the next table", &[F11, TAB]),
    ]
}

/// The screens with a number or a letter, and the workshop.
fn screens() -> Vec<Capture> {
    vec![
        keys("sheet-pilot", "Ann Marchetti", &[b"2"]),
        keys("mail-inbox", "Your berth runs out", &[b"3"]),
        shot("mail-sent", "sent", |it| {
            it.press(b"3");
            it.push("mail", fixture("port/mail_letter.json"));
        }),
        // Quests have the lower part of the list's window while there are any.
        keys("who-list", "Dee  ", &[]).before(|it| {
            it.server.frames.remove("tacsim.quests");
        }),
        keys("channels-list", "Since this morning", &[b"4", b"b"]),
        shot("rolls-recent", "14 against 12", |it| {
            it.push("tacsim.roll", PARTS["roll"].clone());
            it.press(b"5");
        }),
        keys(
            "actions-list",
            "Adopt a stance until your next turn.",
            &[b"7"],
        ),
        keys("actions-form", "This action takes no inputs", &[b"7", b"a"]),
        keys("intel-records", "Intel", &[b"6"]).at("port_operations.json"),
        shot("unit-damage", "destroyed", |it| {
            let hit = json!({
                "object": { "id": "#7", "name": "Atlas" },
                "from_revision": 3, "to_revision": 4, "now": 1_797_967_230, "cause": "gauss",
                "entries": [
                    { "kind": "cell", "addr": "facet/center_torso/rear/armor", "from": 6, "to": 1 },
                    { "kind": "section", "section": "center_torso", "from": "ok", "to": "damaged" },
                    { "kind": "component", "component": "gauss", "from": "ok", "to": "destroyed" },
                ],
            });
            it.press(b"8");
            let hit = json!({ "feed": "tactics.unit", "kind": "delta", "data": hit });
            it.send(&event("panel", &hit));
        }),
        shot("unit-doll", "ARMOR  |", |it| {
            it.can_draw_pictures();
            seat(it);
            it.press(b"8");
            it.press(CTRL_G);
        }),
        keys("unit-sections", "gauss", &[b"9"]),
        keys("chart-sky", "The sky on", &[b"\x1bc"]),
        keys("chart-under-way", "Under way for", &[b"\x1bc"])
            .room("underWay")
            .before(|it| ship_is(it, "on the first leg")),
        shot("chart-orbits", "SKY CHART", |it| {
            it.can_draw_pictures();
            it.press(b"\x1bc");
            it.press(CTRL_G);
        }),
        keys("quarry-site", "rigs", &[b"\x1bq"]),
        keys(
            "quarry-ground",
            "the Registry's survey",
            &[b"\x1bq", b"z", b"z"],
        ),
        keys("mind-market", "holdings", &[b"\x1bm"]),
        keys(
            "mind-market-closed",
            "The mind market is not open here",
            &[b"\x1bm"],
        )
        .before(|it| {
            for (feed, file) in [("mind.market", "market"), ("mind.holdings", "holdings")] {
                let frame = fixture(&format!("market/closed_{file}.json"));
                it.server.frames.insert(feed.to_owned(), frame);
            }
        }),
        shot("mind-holdings-paid", "paid section", |it| {
            it.press(b"\x1bm");
            let frame = fixture("market/paid_page.json");
            it.server.frames.insert("mind.holdings".to_owned(), frame);
            it.press(b"h");
        }),
        keys("mind-buy", "Buy listing", &[b"\x1bm", b"b"]),
        keys("mind-workshop", "night watch", &[F10]),
        keys("mind-workshop-draft", "Line", &[F10, ENTER]),
        keys("mind-workshop-rules", "[Rules]", &[F10, ENTER, TAB]),
        keys("mind-workshop-source", "fn think", &[F10, ENTER, TAB, TAB]),
        shot("mind-workshop-flight", "Sealed flight mind", |it| {
            seat(it);
            it.press(F10);
            it.press(ENTER);
            it.press(b"\t\t");
            it.press(TAB);
        }),
        shot("mind-workshop-report", "Check complete", |it| {
            it.press(F10);
            it.press(ENTER);
            it.press(b"c");
            it.press(ENTER);
        }),
        shot("mind-trace", "waiting for the gun", |it| {
            seat(it);
            it.press(F10);
            it.press(ENTER);
            it.press(b"f");
            it.press(ENTER);
        }),
        shot("cockpit-seat", "Lock BA", seat),
        shot("cockpit-picture", "Lock BA blue", |it| {
            it.can_draw_pictures();
            seat(it);
        }),
        shot("replay-match", "The Ford", replay),
        shot("replay-picture", "REPLAY", |it| {
            it.can_draw_pictures();
            replay(it);
            it.press(CTRL_G);
        }),
        shot("space-tactical", "Holo-Tank", |it| {
            it.can_draw_pictures();
            it.press(b"\x1bc");
            it.press(b"v");
        })
        .room("underWay")
        .before(|it| helm(it, &["cockpit", "holotank"])),
        // The chart, the tactical view, and the view out of the bridge.
        shot("space-bridge", "Bridge Canopy", |it| {
            it.can_draw_pictures();
            it.press(b"\x1bc");
            it.press(b"v");
            it.press(b"v");
        })
        .room("underWay")
        .before(|it| helm(it, &["cockpit", "holotank"])),
        shot("space-waiting", "The voyage goes on in", |it| {
            it.can_draw_pictures();
            it.press(b"\x1bc");
            it.press(b"v");
            it.press(b"v");
        })
        .room("underWay")
        .before(helm_waits),
        shot("space-docking", "Docking", |it| {
            it.can_draw_pictures();
            it.press(b"\x1bc");
            it.press(b"v");
            it.push("space.docking", fixture("space/space_docking.json"));
        })
        .room("bridge")
        .before(|it| helm(it, &["cockpit", "holotank"])),
    ]
}

fn trade() -> Vec<Capture> {
    let silent = |it: &mut Stage| it.server.silent = true;
    let all = vec![
        // The tab opens on the shop with the quest's good, and `o` shows the whole port.
        shot("trade-exchange", "strategic ore", |it| {
            drawer(it, 0);
            it.press(b"o");
        }),
        shot("trade-exchange-loading", "(loading...)", |it| drawer(it, 0)).before(silent),
        shot(
            "trade-exchange-no-answer",
            "No answer from the game",
            |it| {
                drawer(it, 0);
                it.wait(60);
            },
        )
        .before(silent),
        shot("trade-exchange-empty", "No asks", |it| drawer(it, 0)).before(|it| {
            let trade = it.server.frames.get_mut(TRADE).expect(TRADE);
            for key in ["listings", "open_quotes", "market_bulletins"] {
                trade[key] = json!([]);
            }
            trade["ship"] = Value::Null;
        }),
        shot("trade-bids", "hold:0", |it| {
            drawer(it, 0);
            it.press(b"ol");
        }),
        shot("trade-other-ports", "Daily Bulletin Arbitrage", |it| {
            drawer(it, 0);
            it.press(b"a");
        }),
        shot("cargo-hold", "Pane: Ship Hold", |it| {
            drawer(it, 0);
            it.press(b"i");
        }),
        shot("trade-history", "House prices by IC week", |it| {
            drawer(it, 0);
            it.press(b"e");
        }),
        shot("trade-depth", "Public depth at", |it| exchange(it, b"2")),
        shot("trade-listings", "Withdraw", |it| exchange(it, b"3")),
        shot("trade-listings-confirm", "Press Enter again", |it| {
            exchange(it, b"3");
            it.press(ENTER);
        }),
        shot("trade-listings-refused", "Too many requests", |it| {
            drawer(it, 0);
            it.press(b"e");
            it.server.refusal = Some("Too many requests. Wait a moment.");
            it.press(b"3");
        }),
        shot("trade-orders", "Your orders", |it| exchange(it, b"4")),
        shot("trade-debts", "Credit Line", |it| exchange(it, b"5")),
        shot("trade-bay", "Her last order", |it| exchange(it, b"6"))
            .at("port_industry_bay.json")
            .before(|it| it.take(INDUSTRY, "port_industry_bay.json", &["bay", "orders"])),
        shot("trade-bay-workshop", "armor hull", |it| exchange(it, b"6"))
            .at("port_industry_workshop.json")
            .before(|it| {
                it.take(INDUSTRY, "port_industry_workshop.json", &["bay"]);
                let whole = fixture("port/port_industry_workshop.json");
                it.server.named.insert("hull_id", whole);
            }),
        shot("trade-works-menu", "Port Works & Orders", |it| {
            drawer(it, 2)
        }),
        shot("trade-works", "The works and the yard", |it| {
            exchange(it, b"7")
        })
        .at("port_industry.json"),
        shot("trade-works-quote", "Write the order", |it| {
            exchange(it, b"7");
            it.go_to("Dray hull kit ");
            it.press(ENTER);
            it.press(b"jjj");
        })
        .at("port_industry_recipe.json")
        .before(|it| {
            let whole = fixture("port/port_industry_recipe.json");
            it.server.named.insert("recipe", whole);
        }),
        shot("trade-cores", "Cores to order", |it| exchange(it, b"8"))
            .at("port_industry_core_shop.json")
            .before(|it| {
                it.take(INDUSTRY, "port_industry_core_shop.json", &["core_shop"]);
                it.take(OPERATIONS, "port_operations_end_user.json", &["end_user"]);
            }),
        shot("trade-jobs-menu", "All Open Port Jobs", |it| drawer(it, 1)),
        shot("trade-jobs", "Haul 19", |it| {
            drawer(it, 1);
            it.press(ENTER);
        })
        .at("port_jobs.json"),
        shot("trade-jobs-work", "you took it", |it| jobs(it, b"2")).at("port_jobs.json"),
        shot("trade-jobs-crew", "For hire in this room", |it| {
            jobs(it, b"3")
        })
        .at("port_jobs_crew.json")
        .before(|it| {
            it.take(
                "port.jobs",
                "port_jobs_crew.json",
                &["crew_for_hire", "crew"],
            )
        }),
        shot("trade-jobs-passengers", "The fare is", |it| jobs(it, b"4")).at("port_fleet.json"),
        shot("trade-jobs-salvage", "Restored hulls", |it| jobs(it, b"5"))
            .at("port_operations_salvage.json")
            .before(|it| {
                it.take(OPERATIONS, "port_operations_salvage.json", &["salvage"]);
                it.take(
                    OPERATIONS,
                    "port_operations_used_hulls.json",
                    &["used_hulls"],
                );
            }),
    ];
    at_the_finances(all)
}

/// Those that say no time of their own have that of `port.finance`.
fn at_the_finances(all: Vec<Capture>) -> Vec<Capture> {
    let with_time = |it: Capture| Capture {
        time: it.time.or(Some("port_finance.json")),
        ..it
    };
    all.into_iter().map(with_time).collect()
}

fn sailing_and_coop() -> Vec<Capture> {
    let (filed, held) = ("port_fleet_plan.json", "port_fleet_held.json");
    let (under_way, stopped) = ("port_fleet_under_way.json", "port_fleet_stopped.json");
    let all = vec![
        shot("sailing-route", "[READY TO LEAVE]", |it| drawer(it, 3)).at("port_passage.json"),
        shot("sailing-plan", "Filed sailing plan", |it| {
            exchange(it, b"9")
        })
        .at(filed)
        .before(move |it| hulls(it, filed)),
        shot("sailing-plan-held", "held: ", |it| exchange(it, b"9"))
            .at(held)
            .before(move |it| hulls(it, held)),
        shot("sailing-under-way", "Under way for", |it| it.press(CTRL_T))
            .room("underWay")
            .at(under_way)
            .before(move |it| {
                let refused = "The Salt Moth is under way; a passage is planned at a berth.";
                at_sea(it, under_way, refused);
                ship_is(it, "on the first leg");
                // Aboard, the player stands in no market.
                let trade = it.server.frames.get_mut(TRADE).expect(TRADE);
                for key in ["venue", "port_name", "locker", "berth"] {
                    trade[key] = Value::Null;
                }
            }),
        shot("sailing-stopped", "She can clear for no port", |it| {
            drawer(it, 3)
        })
        .at(stopped)
        .before(move |it| at_sea(it, stopped, "The Salt Moth is not at a berth.")),
        shot("trade-journeys", "Her passage stopped: ", |it| {
            drawer(it, 3)
        })
        .at(under_way)
        .before(move |it| {
            it.take(FLEET, under_way, &["hulls"]);
            let hulls = &mut it.server.frames.get_mut(FLEET).expect(FLEET)["hulls"];
            let rows = hulls["rows"].as_array_mut().expect("ships");
            rows.push(sample(stopped)["hulls"]["rows"][0].clone());
            hulls["total"] = json!(rows.len());
        }),
        shot("coop-sign-on", "Your charter", |it| drawer(it, 4)),
        shot("coop-charter", "Your Charter", |it| {
            drawer(it, 4);
            it.press(b"s");
        }),
        shot("coop-treasury", "to spend", |it| treasury(it, b"2")),
        shot("coop-approvals", "Approve", |it| treasury(it, b"3")),
        shot("coop-holds", "Money Set Aside", |it| treasury(it, b"4")),
        shot("coop-debts", "You owe it to", |it| treasury(it, b"5")),
        shot("coop-contracts", "Who is in it", |it| treasury(it, b"6")),
        shot("coop-lots", "Lots in Your Vaults", |it| treasury(it, b"7")),
        shot("person-vendor", "Quick address: [Ma]", |it| drawer(it, 6)),
        shot("simulator-lobby", "Drill: Gunnery", |it| it.press(CTRL_T)).room("simulator"),
        shot("simulator-matches", "Last matches", |it| {
            it.press(CTRL_T);
            it.press(b"H");
        })
        .room("simulator"),
    ];
    at_the_finances(all)
}

/// The World Affairs desk, the Squad desk and the avatar.
fn desks() -> Vec<Capture> {
    let (isidis, foundry) = ("port_network_isidis.json", "port_network_foundry.json");
    let (network, field) = ("port_network.json", "port_operations_field.json");
    let row = |tab: &'static [u8], text: &'static str| {
        move |it: &mut Stage| {
            it.press(CTRL_B);
            it.press(tab);
            it.go_to(text);
        }
    };
    vec![
        keys("world-factions", "Factions & Standing", &[F12]).at(network),
        shot("world-factions-dossier", "Known members", |it| {
            it.press(F12);
            it.go_to("Dock Guild");
            it.press(ENTER);
        })
        .at(network),
        keys("world-territory", "Kirkwood approach", &[F12, b"2"]).at(network),
        shot("world-reading", "Stickney Yards reopened", |it| {
            it.press(F12);
            it.press(b"2");
            it.go_to("Corridor Chronicle");
            it.press(ENTER);
            let sent = it.server.commands.last();
            assert_eq!(sent.map(String::as_str), Some("+chronicle"));
            let lines = PARTS["chronicle"].as_array().expect("lines");
            let text = lines.iter().map(|line| json!({ "text": line }));
            text.for_each(|line| it.send(&event("sys", &json!([line]))));
        })
        .at(network),
        keys("world-isidis", "Work for It", &[F12, b"2"])
            .at(isidis)
            .before(move |it| it.take(NETWORK, isidis, &["isidis_operation"])),
        keys("world-compliance", "Support Tickets", &[F12, b"3"])
            .at("port_finance.json")
            .before(|it| it.take(OPERATIONS, "port_operations_end_user.json", &["end_user"])),
        shot("world-ticket", "Swap it at the Ceres yard", |it| {
            it.press(F12);
            it.press(b"3");
            it.go_to("Rig lamp");
            it.press(ENTER);
        })
        .at("port_operations_ticket.json"),
        keys("world-scene", "Participants", &[F12, b"4"]).at("port_operations.json"),
        shot("world-intel", "witnessed", |it| {
            it.press(F12);
            it.press(b"4");
            it.go_to("Trent");
        })
        .at("port_operations.json"),
        keys("world-site-builder", "Your Proposals", &[F12, b"5"]).at("build.json"),
        keys(
            "world-site-proposal",
            "The building agent asks",
            &[F12, b"5", ENTER],
        )
        .at("build.json"),
        keys("squad-party", "Long Haul", &[CTRL_B]).at("party.json"),
        shot("squad-party-confirm", "Press Enter again", |it| {
            it.press(CTRL_B);
            it.go_to("Disband");
            it.press(ENTER);
        })
        .at("party.json"),
        keys("squad-party-empty", "You are not in a party.", &[CTRL_B])
            .at("party.json")
            .before(|it| {
                let none = json!({ "rows": [], "total": 0, "truncated": false });
                let party = it.server.frames.get_mut("party").expect("party");
                party["parties"] = none.clone();
                party["invitations"] = none;
            }),
        keys("squad-law", "Receipts of Private Sales", &[CTRL_B, b"2"])
            .at("port_network_law.json")
            .before(|it| it.take(NETWORK, "port_network_law.json", &["law_receipts"])),
        keys("squad-relay", "Corridor Relay Status", &[CTRL_B, b"3"]).at(network),
        shot("squad-quarters", "Tenants: ", row(b"3", "Loft")).at("home.json"),
        shot("squad-billets", "role: pilot", row(b"3", "OWP-TV-01"))
            .at("port_operations.json")
            .before(|it| it.take(OPERATIONS, "port_operations_cab.json", &["stations"])),
        keys("squad-travel", "Checkpoint Watch", &[CTRL_B, b"4"]).at("atlas_travel.json"),
        shot("squad-seats", "Seat 1 of operation", row(b"4", "Tank")).at("campaign.json"),
        shot("squad-muster", "Muster of Operation #1", |it| {
            it.press(CTRL_B);
            it.press(b"5");
            it.go_to("Operation #1");
            it.press(ENTER);
        })
        .at("campaign.json"),
        shot(
            "squad-foundry",
            "Pairs made",
            row(b"5", "Lunar entanglement foundry"),
        )
        .at(foundry)
        .before(move |it| it.take(NETWORK, foundry, &["relay_foundry", "relay_fleet"])),
        shot("squad-field", "Void the friendly fire", |it| {
            it.server.change(&["port.operations/active_fields"]);
            it.wait(1);
            it.press(CTRL_B);
        })
        .at(field)
        .before(move |it| it.take(OPERATIONS, field, &["rigs", "active_fields", "claims"])),
        keys("avatar-hair", "Hair Color", &[CTRL_F]),
    ]
}

/// The words of a picture show that the last key still works.
#[test]
#[should_panic(expected = "was there before the last step")]
fn words_that_were_there_before_the_last_key_are_no_proof() {
    let _ = Stage::open(&keys("sheet-pilot", "Exchange Hall", &[b"2"]), 120, 36);
}
