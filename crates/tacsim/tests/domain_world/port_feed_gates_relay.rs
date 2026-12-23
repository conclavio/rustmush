//! **The relay foundry and the relief cruiser of `port.network`, held to `+relaypair` and `+relayfleet`** (doc 53 unit
//! CL.47a): what an official of the foundry, the owner of a pair and a stranger each read, and what each may do.
//!
//! **Seeds**: the foundry's receipts, as if each pair had been claimed; the halves, which a carrier brings to another
//! port; the mounts.

use super::port_feed_samples::put;
use super::*;
use mush_org::PrincipalId;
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
