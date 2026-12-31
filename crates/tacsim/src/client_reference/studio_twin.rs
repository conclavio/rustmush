//! **What the studio works out by a rule of the server, held to that rule** (doc 53, Q-53-5):
//! `tests/support/studio_twin_parity.json`, which the tests of the web studio and of Unity's read
//! too. Every section of the file has a reader here. An answer of the studio that no rule of the
//! server decides is advice, and is in `web/src/lib/fixtures/studio_advice_parity.json`.

#![cfg(test)]

use mush_atlas::TerrainClass;
use mush_atlas::physics::{Opacity, props};
use mush_economy::core_integration::CoreClass;
use mush_tactics::field_ops::WorkshopFacilityTariff;
use serde::de::DeserializeOwned;
use serde_json::Value;

use super::{at, number, rows, text};
use crate::arena::damage::BEAM_ARMOR_PERMILLE;
use crate::arena::perception::{Eccm, FULL_SIGNATURE_PERMILLE, Jamming};
use crate::arena::resolution::{STOCK_GUNNERY, URAD_PER_MRAD};
use crate::definitions::resolution::ResolutionDef;
use crate::definitions::sensor::{JammingDef, SensorDef};
use crate::ephemeris::AU_KM;
use crate::hardware::HardwareCatalogueDef;
use crate::port::passage::{DEFAULT_THROTTLE_PERMILLE, DriveLaw, HullDrive};
use crate::port::passage::{burn_kg_for_dv, leg_seconds};
use crate::space::weapons::{LaserMode, LaserModes, LaserMount};

/// A JSON file of this crate.
fn file(path: &str) -> Value {
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join(path);
    let text = std::fs::read_to_string(&path).unwrap_or_else(|e| panic!("{path:?}: {e}"));
    serde_json::from_str(&text).unwrap_or_else(|e| panic!("{path:?}: {e}"))
}

fn read<T: DeserializeOwned>(value: &Value) -> T {
    serde_json::from_value(value.clone()).unwrap_or_else(|e| panic!("{e}: {value}"))
}

fn real(value: &Value, path: &str) -> f64 {
    at(value, path)
        .as_f64()
        .unwrap_or_else(|| panic!("{path} in {value} is no number"))
}

fn flag(value: &Value, path: &str) -> bool {
    at(value, path)
        .as_bool()
        .unwrap_or_else(|| panic!("{path} in {value} is no flag"))
}

/// The studio prints a figure with `places` decimals.
fn near(got: f64, value: &Value, path: &str, places: i32) {
    let want = real(value, path);
    let step = 10_f64.powi(-places);
    assert!(
        (got - want).abs() <= step * 0.5001,
        "{path}: the server has {got} and the file {want}"
    );
}

/// The curve, and the chance that a shot of so many milliradians hits a target of so many meters.
#[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
fn hit_curve(section: &Value) {
    let odds: ResolutionDef =
        read(&file("content/resolution.json")["entries"]["tacsim.resolution.stock"]["def"]);
    let cases = rows(section, "/permilleCases");
    assert!(!cases.is_empty());
    for case in cases {
        // The studio may ask below zero, where the server has no number: there the curve is at its start.
        let aim = u32::try_from(at(case, "/xPermille").as_i64().expect("the aim")).unwrap_or(0);
        assert_eq!(
            u64::from(odds.hit_permille(aim)),
            number(case, "/expected"),
            "{case}"
        );
    }
    let cases = rows(section, "/probCases");
    assert!(!cases.is_empty());
    for case in cases {
        // The width in microradians over the cone: the spread of the shot, and a stock gunner's.
        let angular_urad = (real(case, "/targetWidthM") * 1e6 / real(case, "/rangeM")) as u32;
        let cone_mrad = real(case, "/dispersionMrad") + f64::from(STOCK_GUNNERY);
        let aim = angular_urad * 1_000 / (cone_mrad * f64::from(URAD_PER_MRAD)) as u32;
        near(
            f64::from(odds.hit_permille(aim)) / 10.0,
            case,
            "/expectedPct",
            0,
        );
    }
}

/// A beam spends armor at a fraction of its damage, and a round point for point.
fn beam_damage(section: &Value) {
    let cases = section.as_array().expect("the cases");
    assert!(!cases.is_empty());
    let share = u64::from(BEAM_ARMOR_PERMILLE);
    for case in cases {
        let (armor, damage) = (number(case, "/armor"), number(case, "/damage"));
        let share = if flag(case, "/isBeam") { share } else { 1_000 };
        let against = damage * share / 1_000;
        let expected = if against < armor {
            (against, 0)
        } else {
            (
                armor,
                damage.saturating_sub((armor * 1_000).div_ceil(share)),
            )
        };
        assert_eq!(
            (
                number(case, "/armorSpent"),
                number(case, "/internalOverflow")
            ),
            expected,
            "{case}"
        );
    }
}

/// The damage of a ship's laser by range.
fn laser(section: &Value) {
    let def = read(at(section, "/mountDef/family/laser"));
    let mount = LaserMount::from_def("laser", &def, LaserModes::BOTH, LaserMode::Offense);
    let points = rows(section, "/expectedPoints");
    assert!(!points.is_empty());
    for point in points {
        let range_m = number(point, "/rangeKm").cast_signed() * 1_000;
        assert_eq!(
            u64::from(mount.damage_at_range(range_m)),
            number(point, "/damage"),
            "{point}"
        );
    }
}

/// A sensor of the game by the end of its id.
fn sensor(id: &str) -> SensorDef {
    let pack = file(&format!("content/sensors/{id}.json"));
    read(&pack["entries"][format!("tacsim.sensor.{id}")]["def"])
}

/// What `pods` jammers leave to a sight with or without the shipped filter, as the arena folds it.
fn jam(pod: &JammingDef, pods: u32, filter: bool) -> Jamming {
    let mut fold = Jamming {
        attenuation_cost: 0,
        signature_permille: FULL_SIGNATURE_PERMILLE,
    };
    for _ in 0..pods {
        fold.attenuation_cost += u32::from(pod.attenuation_cost);
        fold.signature_permille =
            u32::try_from(fold.scale(u64::from(pod.signature_permille))).expect("a permille");
    }
    let filter_def = sensor("eccm_mk1");
    let hook = filter_def.eccm().expect("the filter's block");
    fold.recovered(filter.then_some(Eccm {
        attenuation_recovery: hook.attenuation_recovery,
        signature_recovery_permille: hook.signature_recovery_permille,
    }))
}

/// How far a sight holds a stopped target on that ground, in meters.
fn stopped_m(sight: &SensorDef, ground: TerrainClass, jam: Jamming) -> u64 {
    let row = sight.signature.iter().find(|row| row.class == ground);
    let reach = u64::from(sight.max_range_cells) * 10;
    let reach = reach * u64::from(row.expect("the ground's row").stopped_permille) / 1_000;
    jam.scale(reach)
}

fn pierces(sight: &SensorDef, ground: TerrainClass, jam: Jamming) -> bool {
    match props(ground).opacity {
        Opacity::Clear => true,
        Opacity::Partial(cost) => jam.budget(sight.max_attenuation) >= cost,
        Opacity::Opaque => false,
    }
}

/// One jammer and two against the shipped sight behind the shipped filter.
fn burn_through(section: &Value) {
    let sight = sensor("visual_mk1");
    let pod: JammingDef = read(at(section, "/jammerDef/jamming"));
    let expected = at(section, "/expected");
    assert_eq!(
        u64::from(pod.check("the pod").is_err()),
        number(expected, "/errorCount")
    );
    for (pods, key) in [
        (1, "/burnThroughSinglePodRangeM"),
        (2, "/burnThroughTwoPodsRangeM"),
    ] {
        assert_eq!(
            stopped_m(&sight, TerrainClass::Ground, jam(&pod, pods, true)),
            number(expected, key)
        );
    }
    assert_eq!(
        pierces(&sight, TerrainClass::WoodsLight, jam(&pod, 2, true)),
        flag(expected, "/jam2LightWoodsPierced")
    );
}

/// The shipped sights, clear and jammed. The studio's presets are the shipped sensors.
fn sights(section: &Value) {
    let (visual, thermal) = (sensor("visual_mk1"), sensor("thermal_mk1"));
    let pod = sensor("ecm_mk1").jamming.expect("the jammer's block");
    for (name, sight, pods, filter) in [
        ("visualClear", &visual, 0, false),
        ("visualJam1", &visual, 1, false),
        ("visualJam1Filter", &visual, 1, true),
        ("thermalClear", &thermal, 0, false),
        ("thermalJam1", &thermal, 1, false),
        ("ecmJam2Filter", &visual, 2, true),
        ("eccmJam1Filter", &visual, 1, true),
    ] {
        let fold = jam(&pod, pods, filter);
        for (key, value) in at(section, &format!("/{name}")).as_object().expect("a row") {
            let ranges = |ground| Value::from(stopped_m(sight, ground, fold));
            let covers = |ground| Value::from(pierces(sight, ground, fold));
            let got = match key.as_str() {
                "effectiveSigPermille" => Value::from(fold.signature_permille),
                "attenuationBudget" => Value::from(fold.budget(sight.max_attenuation)),
                "groundStoppedM" => ranges(TerrainClass::Ground),
                "heavyWoodsStoppedM" => ranges(TerrainClass::WoodsHeavy),
                "lightWoodsPierced" => covers(TerrainClass::WoodsLight),
                "rubblePierced" => covers(TerrainClass::Rubble),
                "piercedCoverCount" => [
                    TerrainClass::Road,
                    TerrainClass::Ground,
                    TerrainClass::Grass,
                    TerrainClass::Rubble,
                    TerrainClass::WoodsLight,
                    TerrainClass::WoodsHeavy,
                ]
                .iter()
                .filter(|ground| pierces(sight, **ground, fold))
                .count()
                .into(),
                _ => panic!("{name}: {key} has no reader"),
            };
            assert_eq!(&got, value, "{name}: {key}");
        }
    }
}

/// The document of the relay service breaks one rule, and the server refuses it for that one.
fn relay_service(section: &Value) {
    let doc = at(section, "/doc");
    let policy: mush_propagation::service::Config = read(at(doc, "/policy"));
    let retail: mush_propagation::commerce::Tariff = read(at(doc, "/retail"));
    let billing: crate::relay_billing::Seed = read(at(doc, "/billing"));
    let refused = [policy.validate(), retail.validate(), billing.validate()];
    assert_eq!(
        refused.iter().filter(|part| part.is_err()).count() as u64,
        number(section, "/expected/errorCount"),
        "{refused:?}"
    );
}

/// The price of a refit at the operators' highest rate, against the most that a bay may charge.
#[allow(clippy::cast_precision_loss)]
fn workshop(section: &Value) {
    let tariff: WorkshopFacilityTariff = read(at(section, "/doc/tariff"));
    let dear = tariff
        .with_multiplier_permille(tariff.max_multiplier_permille)
        .expect("the highest rate");
    let refit = dear.labor_cost_replace_component;
    let expected = at(section, "/expected");
    near(refit as f64 / 100.0, expected, "/refitMaxCr", 2);
    let over = refit > crate::hardware::BAY_MAX_FEE_MINOR.unsigned_abs();
    assert_eq!(over, flag(expected, "/exceedsBayCeiling"));
}

/// What a core costs, what of it is the integration, and what its die consumes.
#[allow(clippy::cast_precision_loss)]
fn governed_hardware(section: &Value) {
    let def: HardwareCatalogueDef = read(at(section, "/catalogueDef"));
    let expected = at(section, "/expected");
    let credits = |minor: i64| minor as f64 / 100.0;
    let fee = def.integration_minor(CoreClass::I).expect("the fee");
    near(credits(fee), expected, "/tier0IntegrationFeeCr", 2);
    let chain = def.chain().expect("the chain");
    let material: u64 = chain[0]
        .iter()
        .map(|line| {
            let good = rows(section, "/goods")
                .iter()
                .find(|good| text(good, "/id") == line.commodity.as_str())
                .expect("the good");
            line.units * number(good, "/reference_major")
        })
        .sum();
    assert_eq!(material, number(expected, "/tier0MaterialCostCr"));
    near(
        credits(def.finished_minor(CoreClass::I)) - material as f64,
        expected,
        "/tier0GrossMarginCr",
        2,
    );
    near(
        credits(def.finished_minor(CoreClass::III)) * f64::from(def.monthly_dies()[2]),
        expected,
        "/tier2MonthlyCapValueCr",
        2,
    );
}

/// The passages between the bodies of the presets: the server's time and burn over the distance in
/// the file, for a Dray that arrives with a full hold.
#[allow(
    clippy::cast_precision_loss,
    clippy::cast_possible_truncation,
    clippy::cast_sign_loss
)]
fn transfers(section: &Value) {
    const TANK_T: f64 = 80.0;
    let dray = &file("content/units/dray.json")["entries"]["tacsim.unit.dray"]["def"]["logistics"];
    let dry_kg = number(dray, "/dry_mass_t") * 1_000;
    let cargo_kg = 100_000;
    let law = at(dray, "/drive/law/flip");
    let accel_mg = u32::try_from(number(section, "/accelMg")).expect("the acceleration");
    let expected = at(section, "/expected");
    let legs = rows(expected, "/rows");
    assert!(!legs.is_empty());
    for leg in legs {
        let need_kg = real(leg, "/drayPropellantNeedT") * 1_000.0;
        let load_kg = cargo_kg + need_kg as u64;
        // The rated load is the load here, so the hull has the acceleration that the file asks.
        let drive = HullDrive {
            class: mush_core::CanonicalId::new("coast_hauler").expect("an id"),
            law: DriveLaw::Flip {
                accel_mg,
                exhaust_kms: u32::try_from(number(law, "/exhaust_kms")).expect("the exhaust"),
                landing_accel_mg: None,
            },
            payload_ceiling_kg: load_kg,
            throttle_permille: DEFAULT_THROTTLE_PERMILLE,
        };
        let km = (real(leg, "/distanceAu") * AU_KM as f64) as u64;
        let secs = f64::from(leg_seconds(&drive, dry_kg, load_kg, km).expect("the time"));
        near(secs / 86_400.0, leg, "/durationDays", 2);
        let dv_kms = f64::from(accel_mg) / 1_000.0 * 9.806_65 * secs / 1_000.0;
        assert!((dv_kms - real(leg, "/totalDeltaVKms")).abs() < 1.0, "{leg}");
        let burn = burn_kg_for_dv(&drive, dry_kg, load_kg, (dv_kms * 1_000.0) as u32);
        let burn_kg = burn.expect("the burn") as f64;
        assert!((burn_kg - need_kg).abs() < 100.0, "{burn_kg} kg: {leg}");
        assert_eq!(need_kg > TANK_T * 1_000.0, flag(leg, "/exceedsDrayTankage"));
    }
    let beyond = legs
        .iter()
        .filter(|leg| flag(leg, "/exceedsDrayTankage"))
        .count();
    for (key, count) in [
        ("/totalDestinations", legs.len()),
        ("/withinDrayTankCount", legs.len() - beyond),
        ("/exceedsDrayTankCount", beyond),
    ] {
        assert_eq!(number(expected, key), count as u64, "{key}");
    }
    let (first, last) = (&legs[0], &legs[legs.len() - 1]);
    for (leg, id, days) in [
        (first, "/nearestBodyId", "/nearestDurationDays"),
        (last, "/farthestBodyId", "/farthestDurationDays"),
    ] {
        assert_eq!(text(leg, "/toId"), text(expected, id));
        near(real(leg, "/durationDays"), expected, days, 2);
    }
}

/// A section that is new fails here until it has a reader.
#[test]
fn every_section_of_the_studios_shared_file_follows_the_servers_rules() {
    let golden = file("tests/support/studio_twin_parity.json");
    let mut read = 0;
    for (name, section) in golden.as_object().expect("the sections") {
        match name.as_str() {
            "description" => continue,
            "hitCurve" => hit_curve(section),
            "beamDamage" => beam_damage(section),
            "laserBallistics" => laser(section),
            "sensorEw" => burn_through(section),
            "sensorEwPresetsAndEnvelope" => sights(section),
            "relayServiceSla" => relay_service(section),
            "workshopTariff" => workshop(section),
            "governedHardware" => governed_hardware(section),
            "outerBodiesPresetsAndMatrix" => transfers(section),
            _ => panic!(
                "{name} has no reader in this test. Add one if the server has a rule for it, and \
                 else put it into web/src/lib/fixtures/studio_advice_parity.json"
            ),
        }
        read += 1;
    }
    assert_eq!(read, 9, "a section with a reader here has gone");
}
