//! Independent starter invitations, a Ceres traveller and Leila's later choice.

use mush_content::Pack;

pub use crate::definitions::content::shipped::QUEST_SOURCES;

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
pub const AHUNA_MINERALS_PACK: &str = "tacsim.quests.ahuna_minerals";
pub const AHUNA_MINERALS_JSON: &str = include_str!("../../content/quests/ahuna_minerals.json");

/// Dependency order: the real traveller exists before a quest refers to her.
pub fn packs() -> Result<Vec<Pack>, String> {
    QUEST_SOURCES
        .iter()
        .map(|(name, json)| {
            mush_content::load_pack(json).map_err(|error| format!("{name}: {error}"))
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

/// The favors that ask for a mineral of the lode test. They are on the shelf and in no boot list: staff
/// apply them with the trial (`docs/ops.md`), for without it nobody can mine a case.
pub fn trial_packs() -> Result<Vec<Pack>, String> {
    mush_content::load_pack(AHUNA_MINERALS_JSON)
        .map(|pack| vec![pack])
        .map_err(|error| format!("trial quest pack: {error}"))
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::CanonicalId;

    #[test]
    fn signed_starter_packs_keep_the_passenger_independent_and_order_dependencies() {
        let packs = packs().unwrap();
        assert_eq!(packs[0].manifest().id().as_str(), PASSENGER_PACK);
        assert_eq!(packs[1].manifest().id().as_str(), PACK);
        assert_eq!(packs[2].manifest().id().as_str(), LEILA_PACK);
        assert_eq!(packs[3].manifest().id().as_str(), CONTACT_PACK);
        assert_eq!(packs[4].manifest().id().as_str(), SAFE_PASSAGE_PACK);
        assert_eq!(packs[5].manifest().id().as_str(), SURVEY_WORK_PACK);
        assert!(
            packs[1]
                .manifest()
                .requires()
                .iter()
                .any(|r| r.id.as_str() == PASSENGER_PACK)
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
    fn three_optional_jobs_bind_existing_givers_without_rewriting_profiles() {
        let document: serde_json::Value = serde_json::from_str(JSON).unwrap();
        let entries = document["entries"].as_object().unwrap();
        assert_eq!(entries.len(), 3);
        let without_the_tour = serde_json::json!({
            "not_completed": {"quest": format!("{GUIDED_ONBOARDING_PACK}/quest.guide_06_surface_mining")}
        });
        for (key, npc, prerequisite) in [
            ("quest.oduya_first_hull", "npc.oduya", &"open".into()),
            ("quest.ma_connections", "npc.petrossian", &"open".into()),
            (
                "quest.qureshi_first_readings",
                "npc.qureshi",
                &without_the_tour,
            ),
        ] {
            let def = &entries[key]["def"];
            assert_eq!(def["npc"], npc);
            assert_eq!(def["npc_pack"], "neighborhood.ceres_freeport");
            assert_eq!(&def["prerequisite"], prerequisite);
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
    fn leilas_followup_extends_the_existing_person_after_the_exact_first_quest() {
        let pack = mush_content::load_pack(LEILA_JSON).unwrap();
        assert_eq!(pack.entries().len(), 1);
        assert!(
            pack.entries()
                .values()
                .all(|entry| entry.kind().as_str() == "quest")
        );
        assert!(
            pack.manifest()
                .requires()
                .iter()
                .any(|dependency| dependency.id.as_str() == "tacsim.passengers.stickney")
        );
        let value = pack
            .entry(&CanonicalId::new("quest.leila_survey").unwrap())
            .unwrap()
            .def_value();
        assert_eq!(value["npc_pack"], "tacsim.passengers.stickney");
        assert_eq!(value["npc"], "npc.leila_mensah_kovacs");
        assert_eq!(
            value["prerequisite"]["completed"]["quest"],
            "tacsim.passengers.stickney/quest.leila_second_reading"
        );
        assert!(value.get("choice").is_none());
        for words in ["fittings", "alternative", "either", "Neither"] {
            assert!(
                !value["introduction"].to_string().contains(words),
                "{words}"
            );
        }
        assert!(
            value["checkpoints"]
                .as_array()
                .unwrap()
                .iter()
                .all(|checkpoint| checkpoint["room_entry"] == "room.c07_exchange")
        );
    }

    #[test]
    fn port_introductions_bind_existing_people_without_other_gameplay_requirements() {
        let pack = mush_content::load_pack(CONTACT_JSON).unwrap();
        assert_eq!(pack.entries().len(), 1);
        let dependencies = pack.manifest().requires();
        assert_eq!(dependencies.len(), 1);
        assert_eq!(dependencies[0].id.as_str(), "neighborhood.ceres_freeport");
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
                .map(|dependency| dependency.id.as_str())
                .collect::<Vec<_>>(),
            ["neighborhood.ceres_freeport", PASSENGER_PACK]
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
                .map(|dependency| dependency.id.as_str())
                .collect::<Vec<_>>(),
            ["neighborhood.ceres_freeport", PACK]
        );
        let def = pack
            .entry(&CanonicalId::new("quest.qureshi_signed_work").unwrap())
            .unwrap()
            .def_value();
        assert_eq!(def["npc"], "npc.qureshi");
        assert_eq!(
            def["prerequisite"]["any_of"]["quests"],
            serde_json::json!([
                "tacsim.quests.first_steps/quest.qureshi_first_readings",
                format!("{GUIDED_ONBOARDING_PACK}/quest.guide_06_surface_mining"),
            ])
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

    /// **Nobody is asked for a mineral while the trial is off**: no boot applies the pack that asks. What it
    /// asks for is sold at the counter that its text names, and lies in the ground that its text names.
    #[test]
    fn the_favors_for_minerals_wait_for_the_trial() {
        let boot = crate::composition::boot_pack_list(true, true).unwrap();
        assert!(
            boot.iter()
                .all(|pack| pack.manifest().id().as_str() != AHUNA_MINERALS_PACK)
        );
        let [pack] = trial_packs().unwrap().try_into().unwrap();
        assert_eq!(pack.entries().len(), 2);
        let table: serde_json::Value =
            serde_json::from_str(include_str!("../../content/surface/lode_ahuna.json")).unwrap();
        for (key, npc, ground, name, cases) in [
            (
                "quest.dov_smelling_salt",
                "npc.akintola",
                "briny",
                "five cases",
                5,
            ),
            (
                "quest.ma_bone_phosphate",
                "npc.petrossian",
                "dark",
                "three cases",
                3,
            ),
        ] {
            let def = pack
                .entry(&CanonicalId::new(key).unwrap())
                .unwrap()
                .def_value();
            assert_eq!(def["npc"], npc);
            assert_eq!(
                def["prerequisite"]["completed"]["quest"],
                format!("{GUIDED_ONBOARDING_PACK}/quest.guide_06_surface_mining")
            );
            let objective = &def["checkpoints"][0]["objective"];
            assert_eq!(
                (
                    &objective["kind"],
                    &objective["market"],
                    &objective["quantity"]
                ),
                (&"market_sale".into(), &"ceres".into(), &cases.into())
            );
            assert!(
                table["groups"][ground]
                    .as_array()
                    .unwrap()
                    .contains(&objective["commodity"]),
                "{key}"
            );
            let told = def["introduction"].as_str().unwrap();
            for words in [
                ground,
                name,
                "Ahuna Flank",
                "Matthias Kalu",
                "Registry & Co-op Desk",
            ] {
                assert!(told.contains(words), "{key}: {words}: {told}");
            }
            let shops =
                crate::port::shops::ShopTable::load("shops", crate::port::shops::SHOPS_JSON);
            let shops = shops.unwrap();
            let good = objective["commodity"].as_str().unwrap();
            let shop = shops
                .at("ceres")
                .iter()
                .find(|shop| shop.takes(good))
                .unwrap();
            let steps = def["checkpoints"][0]["instructions"].as_str().unwrap();
            assert!(steps.contains(&format!("shop={}", shop.id)) && steps.contains(&shop.name));
        }
    }

    #[test]
    fn guided_onboarding_pack_validates_and_chains_all_eight_steps() {
        let packs = guided_packs().unwrap();
        assert_eq!(packs.len(), 1);
        let pack = &packs[0];
        assert_eq!(pack.manifest().id().as_str(), GUIDED_ONBOARDING_PACK);
        assert_eq!(pack.entries().len(), 10);
        let maren = pack
            .entry(&CanonicalId::new("npc.maren_halvorsen").unwrap())
            .unwrap();
        assert_eq!(maren.kind().as_str(), "npc");
        assert_eq!(maren.def_value()["room"], "room.c03_arrivals");
        let expected_chain = [
            "quest.guide_01_coop_enroll",
            "quest.guide_05_refit_prospector",
            "quest.guide_08_preflight",
            "quest.guide_06_surface_mining",
            "quest.guide_07_sell_mined_ore",
            "quest.guide_02_provisions_fuel",
            "quest.guide_03_metals_delivery",
            "quest.guide_04_return_haul",
        ];
        for (idx, id) in expected_chain.iter().enumerate() {
            let entry = pack.entry(&CanonicalId::new(*id).unwrap()).unwrap();
            assert_eq!(entry.kind().as_str(), "quest");
            let def = entry.def_value();
            assert_eq!(def["category"], "guided");
            assert_eq!(def["allow_restart"], true);
            let step = format!("{}/8", idx + 1);
            assert!(
                def["reward_summary"]
                    .as_str()
                    .is_some_and(|s| s.contains(&step)),
                "{id}"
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
        // And one job after it, which is no step of the tour.
        let dov = quest("quest.dov_milling");
        assert_eq!(dov["npc"], "npc.akintola");
        assert!(dov.get("category").is_none());
        assert_eq!(
            dov["prerequisite"]["completed"]["quest"],
            format!("{GUIDED_ONBOARDING_PACK}/{}", expected_chain[7])
        );
    }

    fn quest(id: &str) -> serde_json::Value {
        let pack = mush_content::load_pack(GUIDED_ONBOARDING_JSON).unwrap();
        pack.entry(&CanonicalId::new(id).unwrap())
            .unwrap()
            .def_value()
            .clone()
    }

    /// **The words that a client reads for its next button**: an older client finds the next command
    /// in the text of a step, so a step names no command that belongs to another one.
    #[test]
    fn text_traps() {
        let texts = |id: &str| -> Vec<String> {
            let def = quest(id);
            def["checkpoints"]
                .as_array()
                .unwrap()
                .iter()
                .map(|step| format!("{} {}", step["title"], step["instructions"]).to_lowercase())
                .collect()
        };
        let mining = texts("quest.guide_06_surface_mining");
        assert!(mining[0].contains("scan go"));
        for step in &mining {
            assert!(step.contains("+ship/plan ahuna"), "names the site: {step}");
        }
        for step in &mining[1..] {
            for words in ["scan go", "surface scan"] {
                assert!(!step.contains(words), "{words}: {step}");
            }
        }
        let fit_out = texts("quest.guide_08_preflight");
        for step in &fit_out {
            for words in [
                "scan go",
                "sound go",
                "mine go",
                "mine at least",
                "ahuna",
                "ceres",
                "freeport",
                "stickney",
            ] {
                assert!(!step.contains(words), "{words}: {step}");
            }
        }
        for step in &fit_out[..2] {
            for good in ["provisions", "propellant", "metals", "carbon", "industrial"] {
                assert!(!step.contains(good), "{good}: {step}");
            }
        }
    }

    /// **A step says at which shop, and with whom, its good is bought or sold.** The words are those of
    /// `content/market/shops.json` and of the cast, so neither can change alone.
    #[test]
    fn a_step_names_the_shop_of_its_good_and_the_keeper() {
        use crate::port::shops::{SHOPS_JSON, ShopTable};

        let table = ShopTable::load("shops", SHOPS_JSON).unwrap();
        let casts = [
            include_str!("../../content/cast/ceres_freeport.json"),
            include_str!("../../content/cast/stickney_yards.json"),
        ]
        .map(|cast| mush_content::load_pack(cast).unwrap());
        for (step, checkpoint, venue, good) in [
            ("quest.guide_08_preflight", 2, "ceres", "provisions"),
            ("quest.guide_08_preflight", 3, "ceres", "propellant"),
            ("quest.guide_07_sell_mined_ore", 0, "ceres", "carbon_ore"),
            ("quest.guide_07_sell_mined_ore", 0, "ceres", "metal_ore"),
            ("quest.guide_07_sell_mined_ore", 0, "ceres", "ice_ore"),
            ("quest.guide_02_provisions_fuel", 0, "ceres", "provisions"),
            ("quest.guide_02_provisions_fuel", 1, "ceres", "propellant"),
            ("quest.guide_03_metals_delivery", 0, "ceres", "metals"),
            ("quest.guide_03_metals_delivery", 1, "stickney", "metals"),
            (
                "quest.guide_04_return_haul",
                0,
                "stickney",
                "industrial_parts",
            ),
            ("quest.guide_04_return_haul", 0, "ceres", "industrial_parts"),
            ("quest.dov_milling", 2, "ceres", "structural_alloys"),
        ] {
            let def = quest(step);
            let told = def["checkpoints"][checkpoint]["instructions"]
                .as_str()
                .unwrap();
            let shop = table.at(venue).iter().find(|shop| shop.takes(good));
            let shop = shop.unwrap();
            let keeper = casts.iter().find_map(|cast| cast.entry(&shop.keeper));
            let keeper = keeper.unwrap().def_value();
            let keeper = keeper["name"].as_str().unwrap();
            let first = keeper.split(' ').next().unwrap();
            for words in [shop.name.as_str(), first] {
                assert!(told.contains(words), "{step} {good}: {words}: {told}");
            }
        }
        for step in [
            "quest.guide_08_preflight",
            "quest.guide_02_provisions_fuel",
            "quest.guide_03_metals_delivery",
            "quest.guide_04_return_haul",
            "quest.dov_milling",
        ] {
            assert!(quest(step).to_string().contains("WHOLE PORT"), "{step}");
        }
        assert!(
            quest("quest.guide_07_sell_mined_ore")
                .to_string()
                .contains("SELL ALL, in either shop, sells all three ores at once.")
        );
    }

    /// **Purchases and sales add up**, and the text of a step says nothing else.
    #[test]
    fn no_step_of_the_tour_asks_for_one_purchase_or_one_sale() {
        for words in [
            "one purchase",
            "one sale",
            "do not count",
            "carbon_ore ",
            "carbon_ore,",
        ] {
            assert!(!GUIDED_ONBOARDING_JSON.contains(words), "{words}");
        }
    }

    /// **The tour can be paid and flown to its end** by a pilot who does what its text says, with
    /// the rig handed back and with the rig kept: at the prices, fees and holds of the content, on
    /// every tenth day of the sky table.
    #[test]
    fn the_tour_can_be_paid_and_flown_to_its_end() {
        use crate::definitions::content::{DRAY_P, LANE_JSON, TV_PROSPECTOR};
        use crate::pack::PackEntry;
        use crate::port::passage::{MANEUVER_T, PassagePlan, plan_passage};
        use mush_economy::Amount;

        let lane = crate::pack::load_pack(LANE_JSON).unwrap();
        let id = |text: &str| CanonicalId::new(text).unwrap();
        let port = |entry: &str| match lane.entry(&id(entry)) {
            Some(PackEntry::Port(def)) => def,
            _ => panic!("{entry} is no port"),
        };
        let (ceres, stickney) = (port("ceres_port"), port("stickney_port"));
        let sells = |at: &crate::port::PortDef, good: &str| {
            let mut asks = at.vendors.iter().flat_map(|v| &v.asks);
            asks.find(|a| a.good.as_str() == good).unwrap().price_major
        };
        let buys = |at: &crate::port::PortDef, good: &str| {
            let mut bids = at.vendors.iter().flat_map(|v| &v.bids);
            bids.find(|b| b.good.as_str() == good).unwrap().price_major
        };
        let asked = |quest_id: &str, checkpoint: usize| {
            quest(quest_id)["checkpoints"][checkpoint]["objective"]["quantity"]
                .as_u64()
                .unwrap()
        };
        let tells = |quest_id: &str, words: &str| {
            let told = quest(quest_id)["introduction"].as_str().unwrap().to_owned();
            assert!(told.contains(words), "{quest_id} says {words}: {told}");
        };
        let stores_first = asked("quest.guide_08_preflight", 2);
        let fuel_first = asked("quest.guide_08_preflight", 3);
        let ore = asked("quest.guide_07_sell_mined_ore", 0);
        let stores = asked("quest.guide_02_provisions_fuel", 0);
        let fuel = asked("quest.guide_02_provisions_fuel", 1);
        let metals = asked("quest.guide_03_metals_delivery", 0);
        assert_eq!(metals, asked("quest.guide_03_metals_delivery", 1));
        let parts = asked("quest.guide_04_return_haul", 0);

        let catalog = crate::definitions::Catalog::build_fielded(&[], crate::NS).unwrap();
        let goods = crate::definitions::goods::goods_table().unwrap();
        let (_, hull) = crate::port::burn::hull_spec_of(&catalog, &goods, &id(DRAY_P)).unwrap();
        let logistics = catalog.specs[&id(DRAY_P)].logistics.as_ref().unwrap();
        let limit = |compartment: &str, measure: &str| {
            logistics.stowage[&id(compartment)].limits[&id(measure)]
        };
        let tank = limit("propellant", "si.mass_kg") / 1_000;
        let good = |name: &str| goods.good(&id(name)).unwrap();
        for (load, tonnes) in [("metals", metals), ("industrial_parts", parts)] {
            assert!(tonnes * 1_000 <= limit("cargo", "si.mass_kg"));
            assert!(
                tonnes * good(load).measures[&id("si.volume_l")] <= limit("cargo", "si.volume_l")
            );
        }
        let larder = good("provisions").measures[&id("si.mass_kg")];
        assert!((stores_first + stores) * larder <= limit("provisions", "si.mass_kg"));
        let tv = catalog.specs[&id(TV_PROSPECTOR)]
            .logistics
            .as_ref()
            .unwrap();
        let rig_kg = u64::from(tv.dry_mass_t) * 1_000;
        // The rest of one hopper's ore stays aboard.
        let hopper = tv.stowage[&id("hopper")].limits[&id("si.mass_kg")] / 1_000;
        let unsold = hopper - ore;
        assert!((metals + unsold) * 1_000 <= limit("cargo", "si.mass_kg"));

        // The sky moves as it does in the live world.
        let moving = crate::config::EphemerisConfig {
            rate: 1_000,
            ..Default::default()
        };
        let sky = crate::sky::Sky::from_pack(&lane, &moving);
        let fly = |route: &CanonicalId, day: i64, tank_t: u64, cargo_t: u64, rig: bool| {
            let payload = (tank_t + cargo_t) * 1_000
                + (stores_first + stores) * larder
                + u64::from(hull.allowance_kg)
                + if rig { rig_kg } else { 0 };
            let plan: PassagePlan = plan_passage(
                &sky,
                &lane,
                route,
                &hull.drive,
                hull.dry_kg,
                payload,
                1,
                day,
            )
            .unwrap();
            assert!(
                plan.burn_t + MANEUVER_T <= tank_t,
                "{route} burns {} of {tank_t} t",
                plan.burn_t
            );
            plan
        };
        let (first, last) = sky_span();

        // A hop to a site and home, with the hopper full: what the first fuel leaves in the tank.
        let mut left = fuel_first;
        for routes in ceres.routes.values() {
            let route = &routes[0];
            let Some(PackEntry::Route(def)) = lane.entry(route) else {
                panic!("{route} is no route");
            };
            let hop = def.legs.iter().all(|leg| {
                matches!(lane.entry(&leg.to), Some(PackEntry::Location(place))
                    if place.body.as_ref().is_some_and(|body| body.as_str() == "ceres"))
            });
            if hop {
                let out = fly(route, first, fuel_first, 0, true).burn_t;
                left = left.min(fuel_first - 2 * out - 1);
            }
        }
        assert!(left < fuel_first, "a hop burns fuel");
        // Even with none of the first fuel burned there is room to buy the whole amount.
        assert!(fuel_first + fuel <= tank, "the step can be met by buying");

        let programme = ceres.programme.as_ref().unwrap();
        let (rig, license) = (
            ceres.vehicles.as_ref().unwrap(),
            ceres.licence.as_ref().unwrap(),
        );
        let fit_out = license.fee_major
            + rig.fee_major
            + rig.deposit_major
            + stores_first * sells(ceres, "provisions")
            + fuel_first * sells(ceres, "propellant");
        assert_eq!(fit_out, 9_200);
        tells("quest.guide_08_preflight", "about 9,200 cr");
        tells("quest.guide_08_preflight", "5,000 cr of that is a deposit");
        assert_eq!(rig.deposit_major, 5_000);
        // Berths and small dues for a week of the game.
        let dues = 7 * crate::port::berth::BERTH_CR_PER_DAY;
        let share = |good: &str, price: u64, quantity: u64| {
            let owner = &programme.reference[&id(good)];
            let (entry, _) = owner.split_once('/').unwrap();
            let reference = sells(port(entry), good);
            let major = |n: u64| Amount::from_minor(i64::try_from(n * 100).unwrap());
            let (_, cut) = crate::port::proceeds::share_of(
                major(price),
                major(reference),
                quantity,
                programme.share_permille,
            )
            .unwrap();
            u64::try_from(cut.minor()).unwrap().div_ceil(100)
        };
        let (out, home) = (id("ceres_stickney_direct"), id("stickney_ceres_direct"));
        let (mut quickest, mut slowest) = (i64::MAX, 0);
        for kept in [false, true] {
            let pay = |cash: &mut u64, bill: u64, what: &str| {
                *cash = cash.checked_sub(bill).unwrap_or_else(|| {
                    panic!("{what} costs {bill} of {cash} cr, rig kept: {kept}")
                });
            };
            let mut cash = programme.stake_major;
            pay(&mut cash, dues, "the berth");
            pay(&mut cash, license.fee_major, "the license");
            pay(&mut cash, rig.fee_major + rig.deposit_major, "the lease");
            let supplies = |at, fuel_t, days| {
                fuel_t * sells(at, "propellant") + days * sells(at, "provisions")
            };
            pay(
                &mut cash,
                supplies(ceres, fuel_first, stores_first),
                "the first supplies",
            );
            let bid = buys(ceres, "carbon_ore");
            cash += ore * bid - share("carbon_ore", bid, ore);
            if !kept {
                cash += rig.deposit_major;
            }
            // Dearest: nothing of the first fuel is left.
            pay(&mut cash, supplies(ceres, fuel, stores), "stores and fuel");
            // Who buys what each step asks for and no more has the money for the first cargo.
            assert_eq!(cash, if kept { 12_555 } else { 17_555 }, "rig kept: {kept}");
            let cost = metals * sells(ceres, "metals");
            assert_eq!(cost, 12_000);
            pay(&mut cash, cost, "the metals");
            let bid = buys(stickney, "metals");
            let paid = metals * bid - share("metals", bid, metals);
            cash += paid;
            let after_parts = cash
                .checked_sub(parts * sells(stickney, "industrial_parts"))
                .expect("the parts");

            let mut day = first;
            while day < last {
                let there = fly(&out, day, fuel, metals + unsold, kept);
                assert!(paid > cost + supplies(ceres, there.burn_t, there.crew_days.into()));
                quickest = quickest.min(there.total_s);
                slowest = slowest.max(there.total_s);
                // Home on a full tank: the most that the way back can burn.
                let back = fly(&home, day + there.total_s, tank, parts + unsold, kept);
                assert!(u64::from(there.crew_days + back.crew_days) <= stores);
                let mut cash = after_parts;
                let short = (back.burn_t + MANEUVER_T).saturating_sub(fuel - there.burn_t);
                pay(&mut cash, supplies(stickney, short, 0), "the fuel home");
                day += 10 * 86_400;
            }
        }
        tells(
            "quest.guide_02_provisions_fuel",
            "first cargo costs 12,000 cr",
        );
        tells("quest.guide_03_metals_delivery", "60 tonnes free");
        // The way home needs fuel of its own, and a load that was bought too early does not count. The
        // board has the parts under the label of the goods table.
        let haul = quest("quest.guide_04_return_haul");
        let told = haul["checkpoints"][0]["instructions"].as_str().unwrap();
        let label = good("industrial_parts").label.as_str();
        for words in [
            label,
            "Accept this quest first",
            "+ship/order file buy propellant fill; depart ceres; sell industrial_parts all.",
        ] {
            assert!(told.contains(words), "{words}: {told}");
        }
        tells("quest.guide_04_return_haul", "Accept this first");
        // What the text says of the long haul, at the 24 game seconds of a real second.
        let hours = |ic: i64| ic / 24 / 360;
        tells("quest.guide_03_metals_delivery", "about 3 to 6 real hours");
        assert!((25..=60).contains(&hours(quickest)), "{}", hours(quickest));
        assert!((55..=64).contains(&hours(slowest)), "{}", hours(slowest));
    }

    /// The first and the last instant of the sky table.
    fn sky_span() -> (i64, i64) {
        let lane: serde_json::Value =
            serde_json::from_str(crate::definitions::content::LANE_JSON).unwrap();
        let rows = lane["entries"]["ceres"]["def"]["elements"]
            .as_array()
            .unwrap();
        let at = |row: &serde_json::Value| row[0].as_i64().unwrap();
        (at(&rows[0]), at(rows.last().unwrap()))
    }
}
