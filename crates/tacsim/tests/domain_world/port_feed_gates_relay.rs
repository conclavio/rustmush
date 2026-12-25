//! **The relay foundry and the relief cruiser of `port.network`, held to `+relaypair` and `+relayfleet`** (doc 53 unit
//! CL.47a): what an official of the foundry, the owner of a pair and a stranger each read, and what each may do.
//!
//! **Seeds**: the foundry's receipts, as if each pair had been claimed; the halves, which a carrier brings to another
//! port; the mounts.

use super::port_feed_gates_people::{refusal, told};
use super::port_feed_samples::put;
use super::*;
use crate::gate_table::{RELAY, agree, offers};
use mush_org::PrincipalId;
use serde_json::{Value, json};
use tacsim::port_network_feed::PORT_NETWORK_FEED;
use tacsim::relay_foundry::{Fabrications, Foundry, Machines, Receipt};

const CERES: &str = "ceres_port";

/// A ready foundry, and an organization to operate private relays.
struct Story {
    rig: Rig,
    f: Foundry,
    operator: u64,
}

impl Story {
    fn new() -> Self {
        let mut rig = stocked();
        let f = tacsim::relay_foundry::current(rig.tw.world());
        let f = f.expect("the foundry is commissioned").clone();
        let made = run(&mut rig.tw, GOD, "@org/create Night Lines");
        assert!(made.contains("Night Lines"), "{made}");
        let orgs = rig.tw.world().module_state::<mush_org::OrgStore>();
        let orgs = orgs.expect("the organizations").state();
        let operator = orgs.orgs().map(|org| org.id.0).max().expect("one");
        Self { rig, f, operator }
    }

    fn say(&mut self, who: ObjId, line: &str) -> String {
        run(&mut self.rig.tw, who, line)
    }

    fn go(&mut self, who: ObjId, room: ObjId) {
        teleport(&mut self.rig.tw, who, room);
    }

    fn room(&self, local: &str) -> ObjId {
        station_room(&self.rig.tw, CERES, local)
    }

    fn grant(&mut self, who: ObjId, org: u64, power: &str) {
        let out = self.say(GOD, &format!("@org/grant {who}={org} {power}"));
        assert!(out.contains("Granted "), "{power}: {out}");
    }

    /// The pairs that were made and claimed, each with its order and its owner.
    fn claimed(&mut self, pairs: &[(u64, ObjId)]) {
        let receipts = pairs.iter().map(|(order, owner)| {
            let receipt = Receipt {
                order: *order,
                lot: LotId(0xf0_0000 + *order),
                owner: PrincipalId::Object(*owner),
                actor: *owner,
            };
            (*order, receipt)
        });
        let book = Fabrications {
            facility: self.f.facility,
            stocked: true,
            receipts: receipts.collect(),
            blanks: BTreeMap::new(),
        };
        let books = handles(&self.rig.tw).families.relay_fabrications;
        put(&mut self.rig, &books, &self.f.facility, book);
    }

    fn machines(&self, order: u64) -> Machines {
        let f = tacsim::relay_foundry::current(self.rig.tw.world());
        f.expect("the foundry").machines[&order].clone()
    }

    /// `who` fetches the pair of `order` at the foundry: its halves.
    fn collect(&mut self, who: ObjId, order: u64) -> [ObjId; 2] {
        self.go(who, self.f.place);
        let out = self.say(who, &format!("+relaypair/collect {order:016x}"));
        assert!(out.contains("titled halves"), "{out}");
        self.machines(order).halves
    }

    /// `half` brought to `room`, where `who` puts it on a new mount of theirs, which this answers.
    fn install(&mut self, who: ObjId, half: ObjId, room: ObjId) -> ObjId {
        let w = self.rig.tw.world_mut();
        w.move_to(half, room).expect("the half is carried there");
        let mount = w.create(mush_core::ObjKind::Thing, "Bare mast", who, Some(room));
        let mount = mount.expect("a mount");
        self.go(who, room);
        let line = format!("+relaypair/install {half}={mount} org:{}", self.operator);
        let out = self.say(who, &line);
        assert!(out.contains("installed at"), "{line}: {out}");
        mount
    }
}

/// **A number that is no half and a half of somebody else's get one and the same answer**, from each command that takes
/// one, wherever the half is. So nobody can try numbers to learn how many pairs there are, or whose. The same goes for
/// the order of a pair, and for a half that is in the room and that `look` does not show.
#[test]
fn a_number_of_nobodys_and_a_half_of_somebody_elses_get_one_answer() {
    let mut story = Story::new();
    let owner = pilot(&mut story.rig, "Owner", 71);
    let stranger = pilot(&mut story.rig, "Stranger", 72);
    story.grant(owner, story.operator, "economy.account.post");
    let (loose, up, unclaimed) = (0xa1, 0xb2, 0xc3);
    story.claimed(&[(loose, owner), (up, owner)]);
    let at_luna = story.collect(owner, loose);
    let halves = story.collect(owner, up);
    let [north, south] = ["room.c01_berth_gallery", "room.c07_exchange"].map(|r| story.room(r));
    let mount = story.install(owner, halves[0], north);
    let _ = story.install(owner, halves[1], south);

    let nothing = ObjId(story.rig.tw.world().next_id() + 40);
    // Every line whose answer is another one, so that one failure does not hide the next.
    let mut told_apart = Vec::new();
    let own_mount = |story: &mut Story, room: ObjId| {
        let w = story.rig.tw.world_mut();
        let made = w.create(mush_core::ObjKind::Thing, "Mast", stranger, Some(room));
        made.expect("a mount")
    };
    for room in [story.f.place, north, story.room("room.c05_registry")] {
        story.go(stranger, room);
        let mast = own_mount(&mut story, room);
        for command in ["discover", "load", "unload", "install"] {
            let line = |half: ObjId| match command {
                "install" => format!("+relaypair/install {half}={mast} org:{}", story.operator),
                _ => format!("+relaypair/{command} {half}"),
            };
            let (none, lines) = (line(nothing), [at_luna[0], halves[0], halves[1]].map(line));
            let none = story.say(stranger, &none);
            assert!(!none.is_empty());
            for line in lines {
                // What stands in the room for all to see can be inspected.
                if line == format!("+relaypair/discover {}", halves[0]) && room == north {
                    continue;
                }
                let answer = story.say(stranger, &line);
                if answer != none {
                    told_apart.push((line, answer, none.clone()));
                }
            }
        }
        for command in ["+relaypair/collect", "+relayfleet/refit"] {
            let [none, theirs, installed] = [unclaimed, loose, up]
                .map(|order: u64| story.say(stranger, &format!("{command} {order:016x}")));
            if [&theirs, &installed] != [&none; 2] {
                told_apart.push((command.to_owned(), theirs, none));
            }
        }
    }

    // In the room, and hidden there.
    story.go(stranger, north);
    let discover = |half: ObjId| format!("+relaypair/discover {half}");
    let none = story.say(stranger, &discover(nothing));
    for flag in ["DARK", "OPAQUE"] {
        let out = story.say(owner, &format!("@set {mount}={flag}"));
        assert!(!out.contains("denied"), "{out}");
        let seen = story.say(stranger, "look bare mast");
        assert!(!seen.contains("Relay pair"), "{flag}: {seen}");
        let answer = story.say(stranger, &discover(halves[0]));
        if answer != none {
            told_apart.push((flag.to_owned(), answer, none.clone()));
        }
        let _ = story.say(owner, &format!("@set {mount}=!{flag}"));
    }
    let seen = story.say(stranger, "look bare mast");
    assert!(seen.contains("Relay pair"), "{seen}");
    assert_eq!(told_apart, []);
    let out = story.say(stranger, &discover(halves[0]));
    assert!(out.contains("Discovery filed"), "{out}");
}

/// **Where the other half of a pair stands is no answer of an installation** to somebody who owns one half alone: they
/// read the same in that very room as in any other. The owner of both is told to find another place.
#[test]
fn an_owner_of_one_half_does_not_hear_where_the_other_stands() {
    let mut story = Story::new();
    let people = [("Owner", 78), ("Buyer", 79)];
    let [owner, buyer] = people.map(|(name, seed)| pilot(&mut story.rig, name, seed));
    for who in [owner, buyer] {
        story.grant(who, story.operator, "economy.account.post");
    }
    story.claimed(&[(0xf1, owner)]);
    let [up, sold] = story.collect(owner, 0xf1);
    let [north, south] = ["room.c01_berth_gallery", "room.c07_exchange"].map(|r| story.room(r));
    let _ = story.install(owner, up, north);
    let tried = |story: &mut Story, who: ObjId, room: ObjId| {
        story.carried(sold, room);
        story.go(who, room);
        let w = story.rig.tw.world_mut();
        let mast = w.create(mush_core::ObjKind::Thing, "Mast", who, Some(room));
        let mast = mast.expect("a mount");
        let operator = story.operator;
        story.say(
            who,
            &format!("+relaypair/install {sold}={mast} org:{operator}"),
        )
    };
    let own = tried(&mut story, owner, north);
    assert!(own.contains("need distinct places"), "{own}");

    let out = story.say(GOD, &format!("@asset/transfer {sold}={buyer}"));
    assert!(!out.contains("denied"), "{out}");
    let [with_it, elsewhere] = [north, south].map(|room| tried(&mut story, buyer, room));
    assert!(elsewhere.contains("unavailable"), "{elsewhere}");
    assert_eq!(with_it, elsewhere);
}

fn pull(tw: &mut mush_testkit::TestWorld, who: ObjId) -> Value {
    let args = json!({ "sections": ["relay_foundry", "relay_fleet"] });
    support::pull_feed(tw, who, PORT_NETWORK_FEED, args)
}

impl Story {
    /// **Every act that `who`'s frame says no to is refused with the text beside it**, and changes nothing. The frame.
    fn agree(&mut self, who: ObjId) -> Value {
        agree(&mut self.rig.tw, who, &RELAY, &[], |tw| pull(tw, who)).0
    }

    /// Do `command`, which `who`'s frame offers.
    fn take(&mut self, who: ObjId, command: &str) {
        let shown = self.agree(who);
        let offers = offers(&RELAY, &shown, &[]).into_iter();
        let blocked: Vec<_> = offers
            .filter(|offer| offer.command == command)
            .map(|offer| offer.blocked)
            .collect();
        assert_eq!(blocked, [None], "{command}: {shown}");
        assert_eq!(refusal(&mut self.rig, who, command), None, "{command}");
    }

    /// Tell who listens that the foundry's book was written, as the engine does once an action has landed.
    fn book_landed(&mut self) {
        let books = handles(&self.rig.tw).families.relay_fabrications;
        let event = mush_core::WorldEvent::ActionStateChanged {
            owner: books.owner().clone(),
            family: books.descriptor().id().clone(),
            keys: vec![self.f.facility.0.to_string().into()],
        };
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        let engine = self.rig.tw.engine_mut();
        engine.emit_world_event(&event, &mut out, &mut fx);
    }

    fn told(&mut self) -> BTreeMap<ObjId, u64> {
        told(&mut self.rig, "port.network/relay_foundry")
    }

    /// `half`, carried to `room` by nobody in this story.
    fn carried(&mut self, half: ObjId, room: ObjId) {
        let moved = self.rig.tw.world_mut().move_to(half, room);
        moved.expect("the half is carried there");
    }
}

/// The row of `half` among the pairs of `frame`.
fn half_of(frame: &Value, half: ObjId) -> Value {
    let pairs = frame["relay_foundry"]["pairs"]["rows"].as_array();
    let halves = pairs
        .into_iter()
        .flatten()
        .filter_map(|pair| pair["halves"].as_array());
    let row = halves.flatten().find(|row| row["id"] == half.to_string());
    row.cloned().unwrap_or_else(|| panic!("no {half}: {frame}"))
}

/// **Each gate of the relay foundry and of the relief cruiser is the answer of its command** (doc 53c §3), for an
/// official, for the owner of a pair and for the cruiser's commander: what it says no to is refused in the same words
/// and changes nothing, and what it offers is taken.
#[test]
#[allow(clippy::too_many_lines)]
fn port_feed_gates_match_the_commands() {
    let mut story = Story::new();
    let (owner, _) = prospector(&mut story.rig, "Owner", 73, "Salt Moth");
    let [official, stranger] =
        [("Official", 74), ("Stranger", 75)].map(|(name, seed)| pilot(&mut story.rig, name, seed));
    let (luna, foundry_org) = (story.f.place, story.f.owner.0);
    for power in ["economy.account.post", "vault.withdraw"] {
        story.grant(official, foundry_org, power);
    }

    // ---- The counts and the stock: for an official who stands there ----
    for who in [official, stranger] {
        let frame = story.agree(who);
        let foundry = &frame["relay_foundry"];
        assert_eq!(
            [&foundry["is_commissioned"], &foundry["is_ready"]],
            [true; 2]
        );
        assert_eq!(foundry["place_id"], luna.to_string());
        let counts = [&foundry["blanks"], &foundry["can_issue_stock"]];
        assert_eq!(counts, [&Value::Null; 2], "away from the foundry");
    }
    for who in [official, stranger] {
        story.go(who, luna);
    }
    assert_eq!(
        story.agree(stranger)["relay_foundry"]["blanks"],
        Value::Null
    );
    let counts = |frame: &Value| {
        let blanks = &frame["relay_foundry"]["blanks"];
        ["stock_issued", "issued", "fabricated", "limit"].map(|key| blanks[key].clone())
    };
    assert_eq!(
        counts(&story.agree(official)),
        [json!(false), json!(0), json!(0), json!(13)]
    );
    story.take(official, "+relaypair/stock");
    let queued = drain(&mut story.rig.tw);
    land_all(&mut story.rig, &queued);
    assert_eq!(story.told(), BTreeMap::new());
    story.book_landed();
    assert_eq!(
        story.told(),
        BTreeMap::from([(official, 1)]),
        "nobody else reads the counts"
    );
    let frame = story.agree(official);
    assert_eq!(counts(&frame), [json!(true), json!(8), json!(0), json!(13)]);
    assert_eq!(frame["relay_foundry"]["can_issue_stock"], false);
    assert_eq!(
        frame["relay_foundry"]["issue_stock_blocked_text"],
        "The finite foundry stock was already issued."
    );

    // ---- A pair to collect ----
    let (first, second) = (0xd1, 0xd2);
    story.claimed(&[(first, owner), (second, owner)]);
    let state = |frame: &Value| {
        let row = &frame["relay_foundry"]["pairs"]["rows"][0];
        [row["state"].clone(), row["can_collect"].clone()]
    };
    let frame = story.agree(owner);
    assert_eq!(state(&frame), [json!("to_collect"), json!(false)]);
    story.go(owner, luna);
    assert_eq!(state(&story.agree(owner))[1], true);
    story.take(owner, &format!("+relaypair/collect wo#{first:016x}"));
    let [mine, other] = story.machines(first).halves;
    let _ = story.collect(owner, second);
    let third = story.machines(second).halves[0];
    let frame = story.agree(owner);
    assert_eq!(state(&frame), [json!("collected"), Value::Null]);
    assert_eq!(half_of(&frame, mine)["is_aboard"], false);
    for who in [official, stranger] {
        assert_eq!(story.agree(who)["relay_foundry"]["pairs"]["total"], 0);
    }
    // Each half is titled by itself, so the owner was told four times.
    assert_eq!(story.told(), BTreeMap::from([(official, 1), (owner, 4)]));

    // ---- Freight, between a dock and the bay ----
    let dock = story.room("room.c01_berth_gallery");
    for half in [mine, other] {
        story.carried(half, dock);
    }
    let flags = |frame: &Value, half| {
        let row = half_of(frame, half);
        ["is_aboard", "can_load", "can_unload"].map(|key| row[key] == true)
    };
    assert_eq!(flags(&story.agree(owner), mine), [false; 3]);
    story.go(owner, dock);
    let frame = story.agree(owner);
    assert_eq!(flags(&frame, mine), [false, true, false]);
    assert_eq!(flags(&frame, third), [false; 3], "it is at Luna");
    for half in [mine, other] {
        story.take(owner, &format!("+relaypair/load {half}"));
    }
    story.carried(third, dock);
    let frame = story.agree(owner);
    let row = half_of(&frame, mine);
    assert_eq!(flags(&frame, mine), [true, false, true]);
    assert_eq!(row["place_name"], "Salt Moth");
    let full = half_of(&frame, third)["load_blocked_text"].clone();
    assert_eq!(full, "The Salt Moth's bay is full.");
    story.take(owner, &format!("+relaypair/unload {mine}"));
    assert_eq!(flags(&story.agree(owner), mine), [false, true, false]);

    // ---- The cruiser: her program, to everybody, and what each may do for it ----
    let program = tacsim::relay_mobile::current(rig_world(&story)).expect("the program");
    let (hull, fleet) = (program.hull, program.fleet.0);
    let out = story.say(
        GOD,
        &format!("@asset/assign {hull}={official} Fleet command"),
    );
    assert!(out.contains("Assigned"), "{out}");
    for who in [official, stranger] {
        let frame = story.agree(who);
        let program = &frame["relay_fleet"];
        assert_eq!(program["steps_done"], 0);
        assert_eq!(program["is_relaying"], false);
        for act in ["can_fund", "can_consent", "can_remove"] {
            assert_eq!(program[act], false, "{act}");
        }
        assert_eq!(program["refits"]["total"], 0);
    }
    story.grant(official, fleet, "economy.account.post");
    let order = 0xd3;
    story.claimed(&[(first, owner), (second, owner), (order, official)]);
    let _ = story.collect(official, order);
    let refit = format!("+relayfleet/refit wo#{order:016x}");
    let program = |frame: &Value| {
        let program = &frame["relay_fleet"];
        let keys = ["is_refitted", "is_mounted", "is_relaying", "can_remove"];
        keys.map(|key| program[key].clone())
    };
    // Whose another pair is, and whether there is one, is not for the commander to try.
    let tried = |story: &mut Story, who: ObjId, orders: [u64; 2]| {
        orders.map(|order| story.say(who, &format!("+relayfleet/refit wo#{order:016x}")))
    };
    let [theirs, none] = tried(&mut story, official, [first, 0xff]);
    assert_eq!(theirs, none);
    story.take(official, &refit);
    let [aboard, told_nothing] = [official, stranger].map(|who| program(&story.agree(who)));
    assert_eq!(
        aboard,
        [json!(true), json!(true), json!(false), json!(true)]
    );
    assert_eq!(
        told_nothing,
        [json!(true), json!(true), Value::Null, json!(false)],
        "whether she relays is not for everybody"
    );
    story.take(official, "+relayfleet/remove");
    let ashore = program(&story.agree(official));
    assert_eq!(
        ashore,
        [json!(true), json!(false), json!(false), json!(false)]
    );
    // Nor, for anybody else, which order the cruiser's own pair has.
    let [hers, none] = tried(&mut story, stranger, [order, 0xff]);
    assert_eq!(hers, none);
    story.take(official, &refit);

    // Her own pair is no private pair: nobody is offered to discover either half, and nobody can.
    let Machines {
        halves, installed, ..
    } = story.machines(order);
    let nothing = ObjId(rig_world(&story).next_id() + 40);
    for (half, mount) in halves.into_iter().zip(installed) {
        let at = mount.and_then(|mount| rig_world(&story).get(mount)?.location);
        story.go(stranger, at.expect("it is mounted"));
        assert_eq!(
            story.agree(stranger)["relay_foundry"]["mounts_here"]["total"],
            0
        );
        let [hers, none] =
            [half, nothing].map(|half| story.say(stranger, &format!("+relaypair/discover {half}")));
        assert_eq!(hers, none);
    }
    assert_eq!(story.machines(order).discovery, None);
    story.go(stranger, luna);

    story.take(official, "+relayfleet/fund");
    let payments = |frame: &Value| frame["relay_fleet"]["payments"]["next_ic"].clone();
    assert!(payments(&story.agree(official)).is_i64());
    assert_eq!(payments(&story.agree(stranger)), Value::Null);
    story.take(GOD, "+relayfleet/consent yes");
    let frame = story.agree(GOD);
    assert_eq!(frame["relay_fleet"]["steps_done"], 2);
    assert_eq!(
        frame["relay_foundry"]["pairs"]["total"], 0,
        "staff own none"
    );

    // ---- A book that does not read: an official is told so, and nothing of what is wrong with it ----
    let books = handles(&story.rig.tw).families.relay_fabrications;
    let drifted = Fabrications {
        facility: luna,
        stocked: false,
        receipts: BTreeMap::new(),
        blanks: BTreeMap::new(),
    };
    put(&mut story.rig, &books, &story.f.facility, drifted);
    let frame = story.agree(official);
    assert_eq!(
        frame["relay_foundry"]["issue_stock_blocked_text"],
        "The foundry's book cannot be read right now."
    );
}

/// **Somebody at one end of a private pair learns nothing of the other end** (doc 53c §3.18). A stranger stands at a half
/// while its owner puts up the other one, and then takes away what they had to hide it: their whole frame of
/// `port.network` stays as it was, and no hint comes. They can press Discover before and after, and only the answer
/// differs.
#[test]
fn a_stranger_at_one_end_of_a_pair_learns_nothing_of_the_other() {
    let mut story = Story::new();
    let [owner, stranger] =
        [("Owner", 76), ("Stranger", 77)].map(|(name, seed)| pilot(&mut story.rig, name, seed));
    story.grant(owner, story.operator, "economy.account.post");
    story.claimed(&[(0xe1, owner)]);
    let [here, there] = story.collect(owner, 0xe1);
    let [north, south] = ["room.c01_berth_gallery", "room.c07_exchange"].map(|r| story.room(r));
    let mount = story.install(owner, here, north);
    story.go(stranger, north);
    let every = json!({ "sections": [
        "relays", "envelopes", "factions", "my_memberships", "regions", "stances", "law_receipts",
        "relay_foundry", "relay_fleet", "isidis_operation",
    ] });
    let whole = |story: &mut Story| {
        let asked = every.clone();
        let mut frame = support::pull_feed(&mut story.rig.tw, stranger, PORT_NETWORK_FEED, asked);
        for clock in ["now_ic", "now_utc"] {
            frame[clock] = Value::Null;
        }
        frame
    };
    let before = whole(&mut story);
    let mounts = &before["relay_foundry"]["mounts_here"];
    assert_eq!(mounts["total"], 1, "{before}");
    let row = &mounts["rows"][0];
    assert_eq!(row["half_id"], here.to_string());
    assert_eq!(row["can_discover"], true);
    let discover = format!("+relaypair/discover {here}");
    let early = refusal(&mut story.rig, stranger, &discover);
    assert!(early.is_some(), "the pair is not complete");
    let told = story.told();
    assert!(!told.contains_key(&stranger), "{told:?}");

    let _ = story.install(owner, there, south);
    let after = whole(&mut story);
    assert_eq!(after, before);
    let place = rig_world(&story).get(south).expect("the room").name.clone();
    assert!(!after.to_string().contains(&place), "{place}: {after}");
    let now = story.told();
    assert_eq!(now.get(&stranger), None);
    assert_eq!(now[&owner], told[&owner] + 1);
    let hers = story.agree(owner);
    assert_eq!(half_of(&hers, there)["place_name"], place);
    assert_eq!(half_of(&hers, there)["is_installed"], true);

    // The discovery tells the owner nothing, and changes no frame of the stranger's either.
    assert_eq!(refusal(&mut story.rig, stranger, &discover), None);
    assert_eq!(whole(&mut story)["relay_foundry"], after["relay_foundry"]);
    assert_eq!(story.told(), now);

    // What `look` does not show is in no frame.
    let _ = story.say(owner, &format!("@set {mount}=OPAQUE"));
    assert_eq!(
        whole(&mut story)["relay_foundry"]["mounts_here"]["total"],
        0
    );
}

fn rig_world(story: &Story) -> &World {
    story.rig.tw.world()
}
