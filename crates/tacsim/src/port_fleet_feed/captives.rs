//! The `captives` section of `port.fleet`: whom the reader holds, as `+ship/captives` lists them.

use mush_core::{ObjId, World};
use serde_json::{Value, json};
use smol_str::SmolStr;

use super::crew_status::{condition_label, place_json};
use crate::field::crew::{self, CrewLocation, CrewRecord, Gate};
use crate::port::coop::name_of;
use crate::port::ship::Sails;
use crate::port_feed_wire::{NO_CAP, capped, marked};

/// One captive, with what `+ship/release` would do.
fn captive_json(w: &World, now_ic: i64, record: &CrewRecord) -> Value {
    let CrewLocation::Captured {
        carrier, since_ic, ..
    } = record.location
    else {
        return Value::Null;
    };
    let landing = crew::release_open(w, record.character, carrier);
    let release_blocked = landing.as_ref().err();
    let released_to = landing.as_ref().ok().map(|port| match port {
        Some((port, _)) => CrewLocation::Port {
            port: SmolStr::new(port.id),
        },
        None => CrewLocation::Carrier { hull: carrier },
    });
    json!({
        "person_id": record.character.to_string(),
        "person_name": name_of(w, record.character),
        "carrier_id": carrier.to_string(),
        "carrier_name": name_of(w, carrier),
        "condition": condition_label(record.condition),
        "since_ic": since_ic,
        "can_release": release_blocked.is_none(),
        "release_blocked_text": release_blocked,
        "released_to": released_to.map(|place| place_json(w, now_ic, &place)),
    })
}

/// The captives of the reader, by their number. Null for somebody who is held themselves: `+ship/captives`
/// refuses them.
pub(super) fn build_captives_section(w: &World, sails: &Sails, now_ic: i64) -> Value {
    let actor = sails.actor;
    if crew::refusal(w, actor, Gate::Operate).is_some() {
        return Value::Null;
    }
    let held = crew::captives_with(w, actor, sails.helm);
    let list = capped(held, NO_CAP, |record| captive_json(w, now_ic, &record));
    // Nobody can tell whose captive a person with a lost record is.
    marked(list, !crew::unread(w).is_empty())
}

/// **Whose `captives` are others now that `after` was written in the place of `before`**: those who hold
/// the person, or held them until now, when it is one of the things that a row shows. A captive who asks
/// for extraction changes no row, so the captor does not learn of it. And the person's own, when they
/// are held now or are no longer. With `all_read` every list loses its mark of a lost record.
pub(super) fn readers_of_change(
    w: &World,
    before: Option<&CrewRecord>,
    after: &CrewRecord,
    all_read: bool,
) -> Vec<ObjId> {
    let row = |record: &CrewRecord| match record.location {
        CrewLocation::Captured { .. } => Some((record.location.clone(), record.condition)),
        _ => None,
    };
    let mut readers = Vec::new();
    if all_read {
        let has_list = |who: &ObjId| crew::refusal(w, *who, Gate::Operate).is_none();
        readers.extend(w.connected().filter(has_list));
    } else if before.and_then(row) != row(after) {
        let records = || before.into_iter().chain([after]);
        readers.extend(
            w.connected()
                .filter(|who| crew::shows_captive(w, *who, records())),
        );
    }
    if before.and_then(CrewRecord::hold) != after.hold() {
        readers.push(after.character);
    }
    readers
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::field::crew::{CrewCondition, Extraction, Treatment};
    use crate::port_feed_wire::test_rig::{
        name_faults, port_map_at_ceres, pull, rows, wired_world, with_ctx, yard_ship,
    };
    use crate::port_fleet_feed::crew_status::tests::crew_record;
    use crate::port_fleet_feed::hulls::tests::seat_aboard;
    use crate::port_fleet_feed::tests::{TestResult, said};
    use crate::port_fleet_feed::{Counted, PORT_FLEET_FEED};
    use mush_org::PrincipalId;
    use mush_testkit::TestWorld;

    /// The people of the story. Alice is a mate of Eve's and is taken by Bob, who puts them aboard
    /// Carol's ship. Dave has nothing to do with it.
    struct Rig {
        tw: TestWorld,
        people: [ObjId; 5],
        carrier: ObjId,
    }

    impl Rig {
        fn new() -> Result<Self, Box<dyn std::error::Error>> {
            let mut tw = wired_world();
            port_map_at_ceres(&mut tw)?;
            let people = ["Alice", "Bob", "Carol", "Dave", "Eve"].map(|name| tw.spawn_player(name));
            let [alice, _, carol, _, eve] = people;
            let carrier = yard_ship(&mut tw, 1, "Grey Tern", PrincipalId::Object(carol))?;
            let home = yard_ship(&mut tw, 2, "Salt Moth", PrincipalId::Object(eve))?;
            seat_aboard(&mut tw, home, alice)?;
            Ok(Self {
                tw,
                people,
                carrier,
            })
        }

        fn write(&mut self, record: CrewRecord) {
            with_ctx(&mut self.tw, |ctx| crew::put(ctx, record));
        }

        fn frame(&mut self, who: ObjId) -> Result<Value, &'static str> {
            pull(&mut self.tw, who, PORT_FLEET_FEED, json!({})).ok_or("answers")
        }

        /// How many captives each of the five reads, and nothing for a null.
        fn listed(&mut self) -> Result<[Option<usize>; 5], String> {
            let mut counts = [None; 5];
            for (count, who) in counts.iter_mut().zip(self.people) {
                let list = self.frame(who)?["captives"].clone();
                if !list.is_null() {
                    *count = Some(rows(&list)?.len());
                }
            }
            Ok(counts)
        }

        /// What each of the five was told so far of `captives`, and of `crew_status`.
        fn told(&self) -> Result<[[u64; 5]; 2], &'static str> {
            let w = self.tw.world();
            let counted = w.module_state::<Counted>().ok_or("the counts")?;
            let of = |section: &mush_core::PanelSectionHandle| {
                self.people.map(|who| section.revision(w, who))
            };
            Ok([of(&counted.captives), of(&counted.crew_status)])
        }
    }

    /// **Who learns of a captive** (doc 53c §3.8): the captor and the captain of the ship that carries
    /// them. Not a stranger, not the captive's own captain, and the captive has no list. The hint goes
    /// where the row goes, and only when the row is another one: that the captive asked for extraction
    /// is not told to the captor.
    #[test]
    fn a_captive_is_told_of_to_those_who_hold_them() -> TestResult {
        let mut rig = Rig::new()?;
        let [alice, bob, ..] = rig.people;
        check_eq!(rig.listed()?, [Some(0); 5]);
        let captured = CrewLocation::Captured {
            carrier: rig.carrier,
            captor: bob,
            since_ic: 5,
        };
        let held = crew_record(alice, captured);
        rig.write(held.clone());
        let known = [None, Some(1), Some(1), Some(0), Some(0)];
        check_eq!(rig.listed()?, known);
        // The captive's own number goes up in both: their list is null now.
        check_eq!(rig.told()?, [[1, 1, 1, 0, 0], [1, 0, 0, 0, 0]]);

        let frame = rig.frame(bob)?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        let (alice_id, tern) = (alice.to_string(), rig.carrier.to_string());
        check_eq!(
            frame["captives"],
            json!({
                "rows": [{
                    "person_id": alice_id, "person_name": "Alice",
                    "carrier_id": tern, "carrier_name": "Grey Tern",
                    "condition": "fit", "since_ic": 5,
                    "can_release": true, "release_blocked_text": null,
                    "released_to": { "kind": "carrier", "hull_id": tern, "hull_name": "Grey Tern" },
                }],
                "total": 1, "truncated": false, "record_unreadable": false,
            })
        );
        // The captive knows who holds them, and where.
        let status = rig.frame(alice)?["crew_status"].clone();
        for (key, word) in [("carrier_name", "Grey Tern"), ("captor_name", "Bob")] {
            check_eq!(status["location"][key], json!(word));
        }
        check_eq!(status["hold"]["carrier_name"], json!("Grey Tern"));

        // Only the captive hears of their own extraction, and those who hold them of a wound.
        let coming = Extraction {
            port: "ceres".into(),
            requested_ic: 10,
            due_ic: 90_000,
            abandoned: false,
            forced: false,
            capture: None,
        };
        let asked = CrewRecord {
            extraction: Some(coming),
            ..held
        };
        rig.write(asked.clone());
        check_eq!(rig.told()?, [[1, 1, 1, 0, 0], [2, 0, 0, 0, 0]]);
        let hurt = CrewRecord {
            condition: CrewCondition::Injured,
            ..asked
        };
        rig.write(hurt.clone());
        check_eq!(rig.told()?, [[1, 2, 2, 0, 0], [3, 0, 0, 0, 0]]);
        check_eq!(
            rig.frame(bob)?["captives"]["rows"][0]["condition"],
            json!("injured")
        );

        // Let go aboard, they are a guest, whom nobody but themselves is told of.
        let line = format!("+ship/release {alice_id}");
        check!(said(&mut rig.tw, bob, &line).contains("You release Alice."));
        check_eq!(rig.listed()?, [Some(0); 5]);
        check_eq!(rig.told()?, [[2, 3, 3, 0, 0], [4, 0, 0, 0, 0]]);
        let status = rig.frame(alice)?["crew_status"].clone();
        check_eq!(status["location"]["kind"], json!("carrier"));
        check_eq!(status["location"]["hull_name"], json!("Grey Tern"));
        let guest = crew_record(alice, CrewLocation::Carrier { hull: rig.carrier });
        rig.write(guest);
        check_eq!(rig.told()?, [[2, 3, 3, 0, 0], [5, 0, 0, 0, 0]]);
        for who in rig.people.into_iter().filter(|who| *who != alice) {
            let status = rig.frame(who)?["crew_status"].clone();
            check_eq!((who, &status["location"]), (who, &Value::Null));
        }
        Ok(())
    }

    /// **A captor who is held themselves has no list**, as `+ship/captives` refuses them, and is told
    /// when that changes.
    #[test]
    fn a_captor_who_is_held_reads_no_captives() -> TestResult {
        let mut rig = Rig::new()?;
        let [alice, bob, carol, ..] = rig.people;
        let taken_by = |captor, rig: &Rig| CrewLocation::Captured {
            carrier: rig.carrier,
            captor,
            since_ic: 5,
        };
        let first = crew_record(alice, taken_by(bob, &rig));
        rig.write(first.clone());
        let second = crew_record(bob, taken_by(carol, &rig));
        rig.write(second);
        check_eq!(
            rig.listed()?,
            [None, None, Some(2), Some(0), Some(0)],
            "the captain of the carrier alone"
        );
        check_eq!(rig.told()?[0], [1, 2, 2, 0, 0]);
        let refused = said(&mut rig.tw, bob, "+ship/captives");
        check!(refused.contains("You are held aboard"), "{refused}");
        // What becomes of Alice is no longer Bob's to know.
        let hurt = CrewRecord {
            condition: CrewCondition::Injured,
            ..first
        };
        rig.write(hurt);
        check_eq!(rig.told()?[0], [1, 2, 3, 0, 0]);
        Ok(())
    }

    /// **A patient's condition is their own to read and to hear of**: neither the captain they serve
    /// under nor a stranger learns that they are hurt, or that they are treated.
    #[test]
    fn a_patient_is_told_of_to_nobody_else() -> TestResult {
        let mut rig = Rig::new()?;
        let [alice, ..] = rig.people;
        let place = CrewLocation::Port {
            port: "ceres".into(),
        };
        let patient = CrewRecord {
            condition: CrewCondition::Injured,
            treatment: Some(Treatment {
                port: "ceres".into(),
                started_ic: 500,
                due_ic: 4_100,
                medical: true,
            }),
            ..crew_record(alice, place)
        };
        rig.write(patient);
        for who in rig.people {
            let status = rig.frame(who)?["crew_status"].clone();
            let own = who == alice;
            let condition = if own { "injured" } else { "fit" };
            check_eq!((who, &status["condition"]), (who, &json!(condition)));
            check_eq!((who, status["treatment"].is_object()), (who, own));
        }
        check_eq!(rig.listed()?, [Some(0); 5]);
        check_eq!(rig.told()?, [[0; 5], [1, 0, 0, 0, 0]]);
        Ok(())
    }

    /// **When the last lost record is replaced, no list is marked any longer**, and everybody who has a
    /// list is told. While another is still lost, nobody is.
    #[test]
    fn everybody_is_told_when_no_record_is_lost_any_longer() -> TestResult {
        let mut rig = Rig::new()?;
        let [alice, bob, _, dave, eve] = rig.people;
        let taken = CrewLocation::Captured {
            carrier: rig.carrier,
            captor: bob,
            since_ic: 5,
        };
        rig.write(crew_record(eve, taken));
        with_ctx(&mut rig.tw, |ctx| {
            let lost = [alice, dave].map(|who| (crew::crew_key(who), json!({ "format": 9 })));
            crew::read(ctx, &lost);
        });
        for (who, marked, told) in [
            (dave, true, [0, 1, 1, 0, 1]),
            // Eve is held, and has no list.
            (alice, false, [1, 2, 2, 1, 1]),
        ] {
            let place = CrewLocation::Port {
                port: "ceres".into(),
            };
            rig.write(crew_record(who, place));
            let frame = rig.frame(bob)?;
            check_eq!(
                (who, &frame["captives"]["record_unreadable"], rig.told()?[0]),
                (who, &json!(marked), told)
            );
        }
        Ok(())
    }

    /// **A lost crew record is nobody's to place**: every list says that it may be short, and the
    /// person reads that theirs cannot be read, and not that they are fit.
    #[test]
    fn a_crew_record_that_cannot_be_read_is_marked() -> TestResult {
        let mut rig = Rig::new()?;
        let [alice, bob, ..] = rig.people;
        with_ctx(&mut rig.tw, |ctx| {
            crew::read(ctx, &[(crew::crew_key(alice), json!({ "format": 9 }))]);
        });
        for who in [alice, bob] {
            let frame = rig.frame(who)?;
            check_eq!(frame["captives"]["total"], Value::Null);
            check_eq!(frame["captives"]["record_unreadable"], json!(true));
            let status = &frame["crew_status"];
            let lost = who == alice;
            check_eq!(
                (who, &status["record_unreadable"], &status["condition"]),
                (
                    who,
                    &json!(lost),
                    &if lost { Value::Null } else { json!("fit") }
                )
            );
            check_eq!(status["in_custody"].is_null(), lost);
            let why = status["extract_blocked_text"].as_str().ok_or("a reason")?;
            let answer = said(&mut rig.tw, who, "+sortie/extract");
            check!(answer.contains(why), "{answer}, not {why}");
            let line = said(&mut rig.tw, who, "+sortie/condition");
            check_eq!(line.contains(why), lost, "{line}");
            check_eq!(line.contains("Crew: fit"), !lost, "{line}");
        }
        // The next one that is written takes its place.
        rig.write(crew_record(
            alice,
            CrewLocation::Port {
                port: "ceres".into(),
            },
        ));
        let frame = rig.frame(alice)?;
        check_eq!(frame["captives"]["record_unreadable"], json!(false));
        check_eq!(frame["crew_status"]["record_unreadable"], json!(false));
        check_eq!(frame["crew_status"]["condition"], json!("fit"));
        Ok(())
    }
}
