//! The `crew_status` section of `port.fleet`: the reader's own condition, and who holds them.

use mush_core::{ObjId, World};
use serde_json::{Value, json};

use crate::field::crew::{self, CrewCondition, CrewLocation, CrewRecord, Hold};
use crate::port::coop::name_of;
use crate::port_feed_wire::{merged, port_of_venue_word, site_fields};

pub(super) fn condition_label(cond: CrewCondition) -> &'static str {
    match cond {
        CrewCondition::Fit => "fit",
        CrewCondition::Injured => "injured",
        CrewCondition::Incapacitated => "incapacitated",
    }
}

/// `fields` with the three names of `port`, which the crew book names by its market's word.
fn at_port(w: &World, port: &str, fields: Value) -> Value {
    merged(fields, port_of_venue_word(w, Some(port)))
}

/// Where somebody is, to a reader who may know.
pub(super) fn place_json(w: &World, now_ic: i64, place: &CrewLocation) -> Value {
    match place {
        CrewLocation::Unit { unit } => json!({
            "kind": "unit",
            "unit_id": unit.to_string(),
            "unit_name": name_of(w, *unit),
        }),
        CrewLocation::Carrier { hull } => json!({
            "kind": "carrier",
            "hull_id": hull.to_string(),
            "hull_name": name_of(w, *hull),
        }),
        CrewLocation::Stranded { site, unit } => merged(
            json!({
                "kind": "stranded",
                "unit_id": unit.to_string(),
                "unit_name": name_of(w, *unit),
            }),
            site_fields(w, Some(site)),
        ),
        CrewLocation::Port { port } => at_port(w, port, json!({ "kind": "port" })),
        CrewLocation::Captured {
            carrier,
            captor,
            since_ic,
        } => json!({
            "kind": "captured",
            "carrier_id": carrier.to_string(),
            "carrier_name": name_of(w, *carrier),
            "captor_id": captor.to_string(),
            "captor_name": name_of(w, *captor),
            "since_ic": since_ic,
            "extract_from_ic": crew::captive_bound_ic(w, *since_ic),
        }),
        CrewLocation::Processing {
            port,
            release_due_ic,
            charge,
        } => at_port(
            w,
            port,
            json!({
                "kind": "processing",
                "release_due_ic": release_due_ic,
                "remaining_ic_secs": release_due_ic.saturating_sub(now_ic).max(0),
                "charge_obligation_id": charge.map(|o| o.0),
            }),
        ),
    }
}

fn hold_json(w: &World, now_ic: i64, hold: &Hold) -> Value {
    match hold {
        Hold::Captured { carrier } => json!({
            "kind": "captured",
            "carrier_id": carrier.to_string(),
            "carrier_name": name_of(w, *carrier),
        }),
        Hold::Pickup => json!({ "kind": "pickup" }),
        Hold::Processing {
            port,
            release_due_ic,
        } => at_port(
            w,
            port,
            json!({
                "kind": "processing",
                "release_due_ic": release_due_ic,
                "remaining_ic_secs": release_due_ic.saturating_sub(now_ic).max(0),
            }),
        ),
    }
}

/// The `crew_status` section: the reader's own record. Somebody whom the field never touched has none,
/// and `+sortie/condition` calls them fit. Of one that cannot be read nothing is known.
pub(super) fn build_crew_status_section(w: &World, actor: ObjId, now_ic: i64) -> Value {
    let unreadable = crew::unread(w).contains(&actor);
    let record = crew::crew_of(w, actor);
    let condition = record.map_or(CrewCondition::Fit, |record| record.condition);
    // Where `+sortie/condition` puts them: a running field's carrier goes before the record.
    let place = record.and_then(|_| crew::crew_location(w, actor));

    let treatment = record.and_then(|record| record.treatment.as_ref());
    let treatment = treatment.map(|t| {
        let fields = json!({
            "started_ic": t.started_ic,
            "due_ic": t.due_ic,
            "remaining_ic_secs": t.due_ic.saturating_sub(now_ic).max(0),
            "medical": t.medical,
            "waiting_for_bed": crew::waiting_for_bed(w, t),
        });
        at_port(w, &t.port, fields)
    });
    let extraction = record.and_then(|record| record.extraction.as_ref());
    let extraction = extraction.map(|ex| {
        let fields = json!({
            "requested_ic": ex.requested_ic,
            "due_ic": ex.due_ic,
            "remaining_ic_secs": ex.due_ic.saturating_sub(now_ic).max(0),
            "abandoned": ex.abandoned,
            "forced": ex.forced,
        });
        at_port(w, &ex.port, fields)
    });

    let extract_blocked = crew::extraction_open(w, actor).err();
    let known = |value: Value| if unreadable { Value::Null } else { value };
    json!({
        "record_unreadable": unreadable,
        "condition": known(json!(condition_label(condition))),
        "at_ic": record.map(|record| record.at_ic),
        "in_custody": known(json!(record.is_some_and(CrewRecord::in_custody))),
        "awaiting_pickup": known(json!(record.is_some_and(CrewRecord::awaiting_pickup))),
        "can_extract": extract_blocked.is_none(),
        "extract_blocked_text": extract_blocked,
        "location": place.map(|place| place_json(w, now_ic, &place)),
        "hold": record.and_then(CrewRecord::hold).map(|hold| hold_json(w, now_ic, &hold)),
        "treatment": treatment,
        "extraction": extraction,
    })
}

#[cfg(test)]
pub(super) mod tests {
    use super::*;
    use mush_core::CanonicalId;
    use smol_str::SmolStr;

    use crate::field::crew::{CREW_FORMAT, Treatment};
    use crate::port_feed_wire::Sections;
    use crate::port_feed_wire::test_rig::{name_faults, stage_lane};
    use crate::port_fleet_feed::tests::{TestResult, enabled_world};
    use crate::port_fleet_feed::{PortFleetParams, build_port_fleet_frame};

    #[test]
    fn isolates_crew_status_and_projects_medical_treatment_countdown() -> TestResult {
        let mut tw = enabled_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");

        let rec = CrewRecord {
            format: CREW_FORMAT,
            character: alice,
            location: CrewLocation::Port {
                port: SmolStr::new("ceres"),
            },
            condition: CrewCondition::Injured,
            at_ic: 500,
            organizer: None,
            extraction: None,
            treatment: Some(Treatment {
                port: SmolStr::new("ceres"),
                started_ic: 500,
                due_ic: 4_100,
                medical: true,
            }),
            resolve_permille: None,
        };
        let stranded = CrewRecord {
            location: CrewLocation::Stranded {
                site: CanonicalId::new("occator_port")?,
                unit: ObjId(12),
            },
            ..rec.clone()
        };
        crew::hold_for_tests(tw.world_mut(), rec);

        let w = &tw.engine().world;
        let crew_status = PortFleetParams {
            sections: Sections::default().or_all(&["crew_status"]),
            ..Default::default()
        };
        let alice_frame = build_port_fleet_frame(None, w, alice, &crew_status);
        check_eq!(alice_frame["enabled"], json!(true));
        check_eq!(alice_frame["crew_status"]["condition"], json!("injured"));
        check_eq!(alice_frame["crew_status"]["in_custody"], json!(false));
        check_eq!(
            alice_frame["crew_status"]["treatment"]["medical"],
            json!(true)
        );

        // The crew book has the market's word; the frame gives the port its three names.
        let treatment = &alice_frame["crew_status"]["treatment"];
        check_eq!(treatment["port"], json!("ceres_port"));
        check_eq!(treatment["venue"], json!("ceres"));
        check!(treatment["port_name"].is_string(), "{treatment}");
        check_eq!(name_faults(&alice_frame), Vec::<String>::new());

        // Bob must never see Alice's crew/medical record. Bob has none of their own, which is no null.
        let bob_frame = build_port_fleet_frame(None, w, bob, &crew_status);
        check_eq!(
            bob_frame["crew_status"],
            json!({
                "record_unreadable": false,
                "condition": "fit",
                "at_ic": null,
                "in_custody": false,
                "awaiting_pickup": false,
                "can_extract": false,
                "extract_blocked_text": crew::NOT_STRANDED,
                "location": null,
                "hold": null,
                "treatment": null,
                "extraction": null,
            })
        );

        crew::hold_for_tests(tw.world_mut(), stranded);
        let stranded = build_crew_status_section(tw.world(), alice, 600);
        check!(stranded["location"]["port_name"].is_string(), "{stranded}");
        Ok(())
    }

    pub(crate) fn crew_record(character: ObjId, location: CrewLocation) -> CrewRecord {
        CrewRecord {
            format: CREW_FORMAT,
            character,
            location,
            condition: CrewCondition::Fit,
            at_ic: 0,
            organizer: None,
            extraction: None,
            treatment: None,
            resolve_permille: None,
        }
    }
}
