//! The `crew_status` section of `port.fleet`: the reader's own condition, and who holds them.

use mush_core::{ObjId, World};
use serde_json::{Value, json};

use crate::field::crew::{self, CrewCondition, CrewLocation, CrewRecord, Hold};
use crate::port::coop::name_of;
use crate::port_feed_wire::{merged, port_of_venue_word, site_fields};

fn condition_label(cond: CrewCondition) -> &'static str {
    match cond {
        CrewCondition::Fit => "fit",
        CrewCondition::Injured => "injured",
        CrewCondition::Incapacitated => "incapacitated",
    }
}

fn build_crew_status_json(w: &World, now_ic: i64, rec: &CrewRecord) -> Value {
    // The crew book names a port by its market's word.
    let at_port = |port: &str, fields: Value| merged(fields, port_of_venue_word(w, Some(port)));
    // Where `+sortie/condition` puts them: a running field's carrier goes before the record.
    let place = crew::crew_location(w, rec.character).unwrap_or_else(|| rec.location.clone());
    let location_json = match &place {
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
        CrewLocation::Port { port } => at_port(port, json!({ "kind": "port" })),
        CrewLocation::Captured {
            carrier,
            captor,
            since_ic,
        } => json!({
            "kind": "captured",
            "carrier_id": carrier.to_string(),
            "captor_id": captor.to_string(),
            "since_ic": since_ic,
            "extract_from_ic": crew::captive_bound_ic(w, *since_ic),
        }),
        CrewLocation::Processing {
            port,
            release_due_ic,
            charge,
        } => at_port(
            port,
            json!({
                "kind": "processing",
                "release_due_ic": release_due_ic,
                "remaining_ic_secs": release_due_ic.saturating_sub(now_ic).max(0),
                "charge_obligation_id": charge.map(|o| o.0),
            }),
        ),
    };

    let hold_json = rec.hold().map(|h| match h {
        Hold::Captured { carrier } => json!({
            "kind": "captured",
            "carrier_id": carrier.to_string(),
        }),
        Hold::Pickup => json!({
            "kind": "pickup",
        }),
        Hold::Processing {
            port,
            release_due_ic,
        } => at_port(
            &port,
            json!({
                "kind": "processing",
                "release_due_ic": release_due_ic,
                "remaining_ic_secs": release_due_ic.saturating_sub(now_ic).max(0),
            }),
        ),
    });

    let treatment_json = rec.treatment.as_ref().map(|t| {
        let treatment = json!({
            "started_ic": t.started_ic,
            "due_ic": t.due_ic,
            "remaining_ic_secs": t.due_ic.saturating_sub(now_ic).max(0),
            "medical": t.medical,
        });
        at_port(&t.port, treatment)
    });

    let extraction_json = rec.extraction.as_ref().map(|ex| {
        let extraction = json!({
            "requested_ic": ex.requested_ic,
            "due_ic": ex.due_ic,
            "remaining_ic_secs": ex.due_ic.saturating_sub(now_ic).max(0),
            "abandoned": ex.abandoned,
            "forced": ex.forced,
        });
        at_port(&ex.port, extraction)
    });

    let extract_blocked = crew::extraction_open(w, rec.character).err();
    json!({
        "condition": condition_label(rec.condition),
        "at_ic": rec.at_ic,
        "in_custody": rec.in_custody(),
        "awaiting_pickup": rec.awaiting_pickup(),
        "can_extract": extract_blocked.is_none(),
        "extract_blocked_text": extract_blocked,
        "location": location_json,
        "hold": hold_json,
        "treatment": treatment_json,
        "extraction": extraction_json,
    })
}

/// The `crew_status` section: the reader's own record.
pub(super) fn build_crew_status_section(w: &World, actor: ObjId, now_ic: i64) -> Value {
    json!(crew::crew_of(w, actor).map(|rec| build_crew_status_json(w, now_ic, rec)))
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
        if !alice_frame["crew_status"].is_null() {
            check_eq!(alice_frame["crew_status"]["condition"], json!("injured"));
            check_eq!(alice_frame["crew_status"]["in_custody"], json!(false));
            check_eq!(
                alice_frame["crew_status"]["treatment"]["medical"],
                json!(true)
            );
        }

        // The crew book has the market's word; the frame gives the port its three names.
        let treatment = &alice_frame["crew_status"]["treatment"];
        check_eq!(treatment["port"], json!("ceres_port"));
        check_eq!(treatment["venue"], json!("ceres"));
        check!(treatment["port_name"].is_string(), "{treatment}");
        check_eq!(name_faults(&alice_frame), Vec::<String>::new());

        // Bob must never see Alice's crew/medical record.
        let bob_frame = build_port_fleet_frame(None, w, bob, &crew_status);
        check_eq!(bob_frame.get("crew_status"), Some(&Value::Null));

        crew::hold_for_tests(tw.world_mut(), stranded.clone());
        let stranded = build_crew_status_json(tw.world(), 600, &stranded);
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
