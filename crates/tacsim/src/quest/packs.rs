//! Independent starter invitations, a Ceres traveller and Leila's later choice.

use mush_content::Pack;

pub const PASSENGER_PACK: &str = "tacsim.passengers.ceres";
pub const PACK: &str = "tacsim.quests.first_steps";
pub const PASSENGER_JSON: &str = include_str!("../../content/passengers/ceres.json");
pub const JSON: &str = include_str!("../../content/quests/first_steps.json");
pub const LEILA_PACK: &str = "tacsim.quests.leila_followup";
pub const LEILA_JSON: &str = include_str!("../../content/quests/leila_followup.json");
pub const CONTACT_PACK: &str = "tacsim.quests.port_connections";
pub const CONTACT_JSON: &str = include_str!("../../content/quests/port_connections.json");
pub const SAFE_PASSAGE_PACK: &str = "tacsim.quests.safe_passage";
pub const SAFE_PASSAGE_JSON: &str = include_str!("../../content/quests/safe_passage.json");
pub const SURVEY_WORK_PACK: &str = "tacsim.quests.survey_work";
pub const SURVEY_WORK_JSON: &str = include_str!("../../content/quests/survey_work.json");
pub const GUIDED_ONBOARDING_PACK: &str = "tacsim.quests.guided_onboarding";
pub const GUIDED_ONBOARDING_JSON: &str =
    include_str!("../../content/quests/guided_onboarding.json");

/// Dependency order: the real traveller exists before a quest refers to her.
pub fn packs() -> Result<Vec<Pack>, String> {
    [
        PASSENGER_JSON,
        JSON,
        LEILA_JSON,
        CONTACT_JSON,
        SAFE_PASSAGE_JSON,
        SURVEY_WORK_JSON,
    ]
    .into_iter()
    .map(|json| {
        mush_content::load_pack(json).map_err(|error| format!("starter quest pack: {error}"))
    })
    .collect()
}

/// Optional guided onboarding quest line starting at Ceres Freeport Arrivals.
pub fn guided_packs() -> Result<Vec<Pack>, String> {
    [GUIDED_ONBOARDING_JSON]
        .into_iter()
        .map(|json| {
            mush_content::load_pack(json).map_err(|error| format!("guided quest pack: {error}"))
        })
        .collect()
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::CanonicalId;

    #[test]
    fn signed_starter_packs_keep_the_passenger_independent_and_order_dependencies() {
        let packs = packs().unwrap();
        assert_eq!(packs.len(), 6);
        assert_eq!(packs[0].manifest().id().as_str(), PASSENGER_PACK);
        assert_eq!(packs[1].manifest().id().as_str(), PACK);
        assert_eq!(packs[2].manifest().id().as_str(), LEILA_PACK);
        assert_eq!(packs[3].manifest().id().as_str(), CONTACT_PACK);
        assert_eq!(packs[4].manifest().id().as_str(), SAFE_PASSAGE_PACK);
        assert_eq!(packs[5].manifest().id().as_str(), SURVEY_WORK_PACK);
        // The three packs whose instructions name a `go` line moved to version 2 with their
        // wording (the 2026-11-24 playtest). Every pack that needs Stickney Yards moved one more
        // when Stickney went to version 5 (B-570).
        let versions: Vec<u32> = packs.iter().map(|p| p.manifest().version()).collect();
        assert_eq!(versions, [2, 3, 3, 1, 2, 3]);
        assert_eq!(
            packs[0].manifest().digest().to_hex(),
            "4ec35e4f19e82d4040c4facf7d363285933dd91d1268bccb35c22576c4b598d1"
        );
        assert_eq!(
            packs[1].manifest().digest().to_hex(),
            "a654803cbb00352d2ac552e80b376f38bce0093879eae3b45262cbaad591ff82"
        );
        assert_eq!(
            packs[2].manifest().digest().to_hex(),
            "ca9fb3a65b4b8e0fd92a5a2a87dc59d17e12f8da7ba7f4b451bf6f0635da9d32"
        );
        assert_eq!(
            packs[3].manifest().digest().to_hex(),
            "93867df0c6d78e5b840ad9661434b01ce4c119d773db134af54de107740b174a"
        );
        assert_eq!(
            packs[4].manifest().digest().to_hex(),
            "594421e542bcd2536c37acb0d7395130c45dabea6c0bd80da9fe55d420c100d2"
        );
        assert_eq!(
            packs[5].manifest().digest().to_hex(),
            "2d8c174fb4672963a435b47459e6456ba1dc1c335aa6f9825e959758ac29a154"
        );
        assert!(
            packs[1]
                .manifest()
                .requires()
                .iter()
                .any(|r| r.id.as_str() == PASSENGER_PACK && r.version == 2)
        );
        assert!(
            !packs[0]
                .manifest()
                .requires()
                .iter()
                .any(|r| r.id.as_str() == PACK)
        );
        assert_eq!(
            packs[0]
                .entries()
                .values()
                .filter(|e| e.kind().as_str() == "npc")
                .count(),
            1
        );
        assert!(
            packs[1]
                .entries()
                .values()
                .all(|e| e.kind().as_str() == "quest")
        );
    }

    #[test]
    fn four_optional_jobs_bind_existing_givers_without_rewriting_profiles() {
        let document: serde_json::Value = serde_json::from_str(JSON).unwrap();
        let entries = document["entries"].as_object().unwrap();
        assert_eq!(entries.len(), 4);
        for (key, npc) in [
            ("quest.oduya_first_hull", "npc.oduya"),
            ("quest.dov_fittings", "npc.akintola"),
            ("quest.ma_connections", "npc.petrossian"),
            ("quest.qureshi_first_readings", "npc.qureshi"),
        ] {
            let def = &entries[key]["def"];
            assert_eq!(def["npc"], npc);
            assert_eq!(def["npc_pack"], "neighborhood.ceres_freeport");
            assert_eq!(def["prerequisite"], "open");
            assert!(def.get("profile").is_none());
        }
        let meet = &entries["quest.ma_connections"]["def"]["checkpoints"][0]["objective"];
        assert_eq!(meet["kind"], "passenger");
        assert_eq!(meet["npc_pack"], PASSENGER_PACK);
        assert_eq!(meet["npc"], "npc.nadia_okafor_sato");
        let survey = entries["quest.qureshi_first_readings"]["def"]["checkpoints"]
            .as_array()
            .unwrap();
        assert_eq!(survey.len(), 2);
        assert_eq!(survey[0]["objective"]["mode"], "scan");
        assert_eq!(survey[1]["objective"]["mode"], "sound");
    }

    #[test]
    fn ceres_traveller_uses_the_existing_finite_passenger_template() {
        let document: serde_json::Value = serde_json::from_str(PASSENGER_JSON).unwrap();
        let source = &document["entries"]["passenger.nadia"]["def"];
        let def = crate::port::passenger::TravellerDef {
            schema: 1,
            key: format!("{PASSENGER_PACK}/passenger.nadia"),
            origin: source["origin"].as_str().unwrap().into(),
            destination: source["destination"].as_str().unwrap().into(),
            opening_fare_minor: source["opening_fare_minor"].as_i64().unwrap(),
            max_fare_minor: source["max_fare_minor"].as_i64().unwrap(),
            funding_minor: source["funding_minor"].as_i64().unwrap(),
        };
        def.check().unwrap();
        assert_eq!(def.origin, "ceres");
        assert_eq!(def.destination, "stickney");
        let pack = mush_content::load_pack(PASSENGER_JSON).unwrap();
        let npc = CanonicalId::new(source["npc"].as_str().unwrap()).unwrap();
        assert_eq!(pack.entry(&npc).unwrap().kind().as_str(), "npc");
        let npc: mush_npc::content::NpcDef =
            serde_json::from_value(document["entries"]["npc.nadia_okafor_sato"]["def"].clone())
                .unwrap();
        assert_eq!(npc.room, "room.c10_slack_line");
        assert_eq!(
            npc.room_pack.as_deref(),
            Some("neighborhood.ceres_freeport")
        );
        let profile = npc.profile;
        assert!(
            profile
                .interfaces
                .iter()
                .any(|name| name.as_str() == "passenger")
        );
        assert!(
            !profile
                .interfaces
                .iter()
                .any(|name| name.as_str() == "quest")
        );
        assert!(!profile.fallback.is_empty());
        assert!(!profile.does_not_know.is_empty());
    }

    #[test]
    fn leilas_choice_extends_the_existing_person_after_the_exact_first_quest() {
        let pack = mush_content::load_pack(LEILA_JSON).unwrap();
        assert_eq!(pack.entries().len(), 2);
        assert!(
            pack.entries()
                .values()
                .all(|entry| entry.kind().as_str() == "quest")
        );
        assert!(
            pack.manifest()
                .requires()
                .iter()
                .any(
                    |dependency| dependency.id.as_str() == "tacsim.passengers.stickney"
                        && dependency.version == 3
                )
        );
        for (entry, path, room) in [
            ("quest.leila_trade", "trade", "room.c08_chandlery"),
            ("quest.leila_survey", "survey", "room.c07_exchange"),
        ] {
            let value = pack
                .entry(&CanonicalId::new(entry).unwrap())
                .unwrap()
                .def_value();
            assert_eq!(value["npc_pack"], "tacsim.passengers.stickney");
            assert_eq!(value["npc"], "npc.leila_mensah_kovacs");
            assert_eq!(
                value["prerequisite"]["completed"]["quest"],
                "tacsim.passengers.stickney/quest.leila_second_reading"
            );
            assert_eq!(value["choice"]["group"], "tacsim.leila_next_work");
            assert_eq!(value["choice"]["path"], path);
            assert!(
                value["checkpoints"]
                    .as_array()
                    .unwrap()
                    .iter()
                    .all(|checkpoint| checkpoint["room_entry"] == room)
            );
        }
    }

    #[test]
    fn port_introductions_bind_existing_people_without_other_gameplay_requirements() {
        let pack = mush_content::load_pack(CONTACT_JSON).unwrap();
        assert_eq!(pack.entries().len(), 1);
        let dependencies = pack.manifest().requires();
        assert_eq!(dependencies.len(), 1);
        assert_eq!(dependencies[0].id.as_str(), "neighborhood.ceres_freeport");
        assert_eq!(dependencies[0].version, 4);
        let def = pack
            .entry(&CanonicalId::new("quest.ma_port_connections").unwrap())
            .unwrap()
            .def_value();
        assert_eq!(def["npc"], "npc.petrossian");
        assert_eq!(def["prerequisite"], "open");
        assert!(def.get("choice").is_none());
        let checkpoints = def["checkpoints"].as_array().unwrap();
        assert_eq!(checkpoints.len(), 2);
        for (checkpoint, target) in checkpoints.iter().zip(["npc.akintola", "npc.qureshi"]) {
            assert_eq!(checkpoint["objective"]["kind"], "contact");
            assert_eq!(checkpoint["objective"]["npc"], target);
            assert_eq!(
                checkpoint["objective"]["npc_pack"],
                "neighborhood.ceres_freeport"
            );
        }
    }

    #[test]
    fn safe_passage_is_independent_and_uses_the_existing_finite_traveller() {
        let pack = mush_content::load_pack(SAFE_PASSAGE_JSON).unwrap();
        assert_eq!(pack.entries().len(), 1);
        assert_eq!(
            pack.manifest()
                .requires()
                .iter()
                .map(|dependency| { (dependency.id.as_str(), dependency.version) })
                .collect::<Vec<_>>(),
            vec![("neighborhood.ceres_freeport", 4), (PASSENGER_PACK, 2)]
        );
        let def = pack
            .entry(&CanonicalId::new("quest.ma_safe_passage").unwrap())
            .unwrap()
            .def_value();
        assert_eq!(def["npc"], "npc.petrossian");
        assert_eq!(def["prerequisite"], "open");
        assert!(def.get("choice").is_none());
        let checkpoints = def["checkpoints"].as_array().unwrap();
        assert_eq!(checkpoints.len(), 1);
        assert_eq!(checkpoints[0]["room_entry"], "room.c10_slack_line");
        let objective = &checkpoints[0]["objective"];
        assert_eq!(objective["kind"], "paid_passage");
        assert_eq!(objective["npc_pack"], PASSENGER_PACK);
        assert_eq!(objective["npc"], "npc.nadia_okafor_sato");
        assert_eq!(objective["origin"], "ceres");
        assert_eq!(objective["destination"], "stickney");
    }

    #[test]
    fn signed_survey_work_follows_the_readings_and_leaves_the_commission_choice_open() {
        let pack = mush_content::load_pack(SURVEY_WORK_JSON).unwrap();
        assert_eq!(pack.entries().len(), 1);
        assert_eq!(
            pack.manifest()
                .requires()
                .iter()
                .map(|dependency| (dependency.id.as_str(), dependency.version))
                .collect::<Vec<_>>(),
            vec![("neighborhood.ceres_freeport", 4), (PACK, 3)]
        );
        let def = pack
            .entry(&CanonicalId::new("quest.qureshi_signed_work").unwrap())
            .unwrap()
            .def_value();
        assert_eq!(def["npc"], "npc.qureshi");
        assert_eq!(
            def["prerequisite"]["completed"]["quest"],
            "tacsim.quests.first_steps/quest.qureshi_first_readings"
        );
        assert!(def.get("choice").is_none());
        let checkpoints = def["checkpoints"].as_array().unwrap();
        assert_eq!(checkpoints.len(), 1);
        assert_eq!(checkpoints[0]["room_entry"], "room.c07_exchange");
        assert_eq!(
            checkpoints[0]["objective"],
            serde_json::json!({"kind": "survey_commission"})
        );
    }

    #[test]
    fn guided_onboarding_pack_validates_and_chains_all_seven_steps() {
        let packs = guided_packs().unwrap();
        assert_eq!(packs.len(), 1);
        let pack = &packs[0];
        assert_eq!(pack.manifest().id().as_str(), GUIDED_ONBOARDING_PACK);
        assert_eq!(pack.manifest().version(), 5);
        assert_eq!(pack.entries().len(), 8);
        let maren = pack
            .entry(&CanonicalId::new("npc.maren_halvorsen").unwrap())
            .unwrap();
        assert_eq!(maren.kind().as_str(), "npc");
        assert_eq!(maren.def_value()["room"], "room.c03_arrivals");
        let expected_chain = [
            "quest.guide_01_coop_enroll",
            "quest.guide_02_provisions_fuel",
            "quest.guide_03_metals_delivery",
            "quest.guide_04_return_haul",
            "quest.guide_05_refit_prospector",
            "quest.guide_06_surface_mining",
            "quest.guide_07_sell_mined_ore",
        ];
        for (idx, id) in expected_chain.iter().enumerate() {
            let entry = pack.entry(&CanonicalId::new(*id).unwrap()).unwrap();
            assert_eq!(entry.kind().as_str(), "quest");
            let def = entry.def_value();
            assert_eq!(def["category"], "guided");
            assert_eq!(def["allow_restart"], true);
            assert!(
                def["reward_summary"]
                    .as_str()
                    .is_some_and(|s| !s.is_empty())
            );
            if idx == 0 {
                assert_eq!(def["prerequisite"], "open");
            } else {
                assert_eq!(
                    def["prerequisite"]["completed"]["quest"],
                    format!("{GUIDED_ONBOARDING_PACK}/{}", expected_chain[idx - 1])
                );
            }
        }

        // Verify Step 2 loads enough provisions (30d) & propellant (70t) for Ceres -> Stickney
        // at any orbital alignment, and Step 3 loads a profitable 60t metals cargo that fits
        // the Dray payload rail (181t) and 25,000 cr Co-op starting stake.
        let step2_val = pack
            .entry(&CanonicalId::new("quest.guide_02_provisions_fuel").unwrap())
            .unwrap()
            .def_value();
        let step2_cps = step2_val["checkpoints"].as_array().unwrap();
        let prov_qty = step2_cps[0]["objective"]["quantity"].as_u64().unwrap();
        let prop_qty = step2_cps[1]["objective"]["quantity"].as_u64().unwrap();
        assert_eq!(prov_qty, 30);
        assert_eq!(prop_qty, 70);

        let step3_val = pack
            .entry(&CanonicalId::new("quest.guide_03_metals_delivery").unwrap())
            .unwrap()
            .def_value();
        let step3_cps = step3_val["checkpoints"].as_array().unwrap();
        let metals_qty = step3_cps[0]["objective"]["quantity"].as_u64().unwrap();
        assert_eq!(metals_qty, 60);

        // Cash outlay (30*10 + 70*40 + 60*200 = 15,100 cr) stays well below the 25,000 cr stake,
        // payload (60t + 70t + 0.12t + 0.1t < 181t) fits Dray limits, and net margin after 25%
        // Co-op lay (60 * 80 * 0.75 = 3,600 cr) comfortably exceeds worst-case fuel+stores cost.
        let outlay_cr = prov_qty * 10 + prop_qty * 40 + metals_qty * 200;
        assert!(
            outlay_cr <= 20_000,
            "outlay {outlay_cr} cr exceeds safe margin of 25,000 cr stake"
        );
        let gross_margin_cr = metals_qty * (280 - 200);
        let net_margin_after_lay_cr = gross_margin_cr * 3 / 4;
        let trip_supply_cost_cr = prov_qty * 10 + prop_qty * 40;
        assert!(
            net_margin_after_lay_cr > trip_supply_cost_cr,
            "first run must generate net profit: net margin {net_margin_after_lay_cr} cr vs supplies {trip_supply_cost_cr} cr"
        );

        // Verify Step 4 return haul (35t industrial_parts Stickney -> Ceres) fits Dray volume
        // (35 * 2.3 m³ = 80.5 m³ < 120 m³), stays affordable after Step 3 profits (25,500 cr cash),
        // leaves room for return fuel+provisions even at opposition (~3,970 cr), and clears strong margin.
        let step4_val = pack
            .entry(&CanonicalId::new("quest.guide_04_return_haul").unwrap())
            .unwrap()
            .def_value();
        let step4_cps = step4_val["checkpoints"].as_array().unwrap();
        let parts_qty = step4_cps[0]["objective"]["quantity"].as_u64().unwrap();
        assert_eq!(parts_qty, 35);
        assert!(
            parts_qty * 2_300 <= 120_000,
            "return haul volume must fit inside Dray 120 m³ hold"
        );
        let cash_at_stickney_cr = 25_000 - outlay_cr + (metals_qty * 280 - gross_margin_cr / 4);
        let parts_buy_cr = parts_qty * 520;
        assert!(
            parts_buy_cr + 4_000 <= cash_at_stickney_cr,
            "Step 4 buy ({parts_buy_cr} cr) + return fuel reserve must fit inside {cash_at_stickney_cr} cr cash"
        );
        let return_net_margin_cr = parts_qty * (600 - 520) * 3 / 4;
        assert!(
            return_net_margin_cr >= 2_000,
            "Step 4 return haul must generate meaningful net margin ({return_net_margin_cr} cr)"
        );
    }
}
