//! **The reference data that the clients compute with, written from the server's own** (doc 53 unit
//! CL.6, Q-53-5): `web/src/lib/tacsim/reference.json`. The web imports the file, and Unity's builder
//! takes it into the player.
//!
//! Goods, recipes and hull bills, the ports with their posted prices, the routes, and the named
//! constants that a planner of a client reads. Every value comes from a content pack or from the
//! constant that decides it here, so a changed row fails the first test until the file is written
//! again with `TACSIM_BLESS=1`. A client that needs another figure of the server gets it from this
//! file, and types none of its own.
//!
//! The posted prices are the authored ones. The live price is in `port.trade`, and a client reads
//! these only where it has no live one.
//!
//! The second test reads `trade_twin_parity.json`, which holds the two clients to the same sums, and
//! holds it to the server's rules too, so that they cannot be wrong together.

#![cfg(test)]

use std::collections::BTreeMap;

use mush_economy::Amount;
use mush_market::fees;
use serde_json::{Value, json};

use crate::arena::core::{ClassTable, CoreClass};
use crate::definitions::Catalog;
use crate::port;
use crate::space::mining;
use crate::space::weapons::{LaserMode, LaserModes, LaserMount};
use crate::surface::{excursion, plan, tenure};

/// A content file as JSON.
macro_rules! content {
    ($path:literal) => {
        serde_json::from_str::<Value>(include_str!(concat!("../content/", $path)))
            .expect("the content file is JSON")
    };
}

/// Minor units in a credit: the packs write whole credits, and the clients count minor units.
const CREDIT: u64 = 100;

type Table = serde_json::Map<String, Value>;

/// The `kind` entries of a pack, by id, as their `def`.
fn defs<'a>(pack: &'a Value, kind: &'a str) -> impl Iterator<Item = (&'a str, &'a Value)> {
    pack.pointer("/entries")
        .and_then(Value::as_object)
        .expect("the pack has entries")
        .iter()
        .filter(move |(_, entry)| entry.get("kind").and_then(Value::as_str) == Some(kind))
        .map(|(id, entry)| (id.as_str(), entry.get("def").expect("the entry's def")))
}

fn at<'a>(value: &'a Value, path: &str) -> &'a Value {
    value
        .pointer(path)
        .unwrap_or_else(|| panic!("{path} in {value}"))
}

fn text<'a>(value: &'a Value, path: &str) -> &'a str {
    at(value, path).as_str().expect(path)
}

fn number(value: &Value, path: &str) -> u64 {
    at(value, path).as_u64().expect(path)
}

/// The rows of a list, none when the pack has no such list.
fn rows<'a>(value: &'a Value, path: &str) -> &'a [Value] {
    value
        .pointer(path)
        .and_then(Value::as_array)
        .map_or(&[], Vec::as_slice)
}

/// An authored price in whole credits, in minor units.
fn minor(value: &Value, path: &str) -> u64 {
    number(value, path) * CREDIT
}

/// The last word of a dotted id: `line_tank` of `tacsim.unit.line_tank`.
fn word(id: &str) -> &str {
    id.rsplit('.').next().unwrap_or(id)
}

/// The goods that a hold or a locker takes: all but the hull kits, which only a yard hands over.
fn goods() -> Table {
    content!("market/goods.json")["goods"]
        .as_array()
        .expect("the goods")
        .iter()
        .filter(|good| text(good, "/class") != "kit")
        .map(|good| {
            let row = json!({
                "label": good["label"],
                "class": good["class"],
                "unit": good["ledger_unit"],
                "mass_kg": good["measures"]["si.mass_kg"],
                "volume_l": good["measures"]["si.volume_l"],
                "stowage": good["stowage"],
                "consumable": good["consumable"].is_string(),
                "reference_minor": minor(good, "/reference_major"),
                "rounds_per_unit": good.pointer("/munitions/rounds_per_unit"),
            });
            (text(good, "/id").to_owned(), row)
        })
        .collect()
}

/// What one batch takes and makes. A hull recipe makes the hull of its own id.
fn recipes() -> Table {
    let packs = [
        content!("industry/recipes-v2.json"),
        content!("industry/hulls-v2.json"),
        content!("relays/manufacture-v1.json"),
    ];
    let mut table = Table::new();
    for pack in &packs {
        for (id, def) in defs(pack, "recipe") {
            let requires = rows(def, "/requires");
            let shop = if requires.contains(&json!("tacsim.yard.heavy")) {
                "heavy_yard"
            } else {
                requires[0].as_str().map_or("", word)
            };
            let [output] = rows(def, "/outputs") else {
                panic!("{id} makes one thing");
            };
            let made = text(output, "/commodity");
            let inputs: Vec<Value> = rows(def, "/inputs")
                .iter()
                .map(|input| json!({ "good": input["commodity"], "qty": input["units"] }))
                .collect();
            table.insert(
                id.to_owned(),
                json!({
                    "label": def["label"],
                    "shop": shop,
                    "work_units": def["work_units"],
                    "inputs": inputs,
                    "output": made.strip_prefix("tacsim.hull_kit.").unwrap_or(made),
                    "output_qty": output["units"],
                }),
            );
        }
    }
    table
}

/// The hulls and vehicles, from the catalog that fields them. A magazine is counted in the units of
/// the good that fills it.
fn units() -> Table {
    let catalog = Catalog::build_fielded(&[], "tacsim").expect("the catalog");
    let magazines = magazines();
    let packs = [
        content!("units/biped_mk1.json"),
        content!("units/biped_mk2.json"),
        content!("units/corvette.json"),
        content!("units/dray.json"),
        content!("units/dray_p.json"),
        content!("units/halcyon.json"),
        content!("units/heavy_mk1.json"),
        content!("units/line_tank.json"),
        content!("units/line_tank_laser.json"),
        content!("units/raider_heavy.json"),
        content!("units/scout_mk1.json"),
        content!("units/tv_escort.json"),
        content!("units/tv_prospector.json"),
        content!("units/tv_tender.json"),
        content!("units/tv_wrecker.json"),
        content!("units/tycho_crawler.json"),
        content!("units/tycho_lifter.json"),
    ];
    let mut table = Table::new();
    for pack in &packs {
        for (id, def) in defs(pack, "unit") {
            let key = mush_core::CanonicalId::new(id).expect("a unit's id");
            let spec = catalog.specs.get(&key).expect("the unit is fielded");
            let dry_kg = crate::field_ops::dry_mass_kg_for_spec(spec);
            let tow = crate::surface::tow::tow_cap_kg_of_spec(spec).unwrap_or_else(|| {
                crate::surface::tow::profile_of_spec(spec).max_casualty_mass_kg(dry_kg)
            });
            let hold = |name: &str, limit: &str| {
                def.pointer(&format!("/logistics/stowage/{name}/limits/{limit}"))
                    .and_then(Value::as_u64)
                    .unwrap_or(0)
            };
            let rooms = |kind: &str| {
                rows(def, "/interior/rooms")
                    .iter()
                    .filter(|room| text(room, "/kind") == kind)
                    .count()
            };
            let bay = rows(def, "/interior/rooms")
                .iter()
                .find(|room| text(room, "/kind") == "bay")
                .map(|_| bay_slot(def));
            let mut rounds = Table::new();
            for component in rows(def, "/components") {
                if text(component, "/role/kind") == "weapon"
                    && let Some((good, units)) = magazines.get(text(component, "/role/weapon"))
                {
                    let held = rounds.entry(good.clone()).or_insert(json!(0));
                    *held = json!(held.as_u64().unwrap_or(0) + units);
                }
            }
            table.insert(
                word(id).to_owned(),
                json!({
                    "label": def["label"],
                    "dry_mass_kg": dry_kg,
                    "tow_kg": tow,
                    "bay_volume_l": crate::field_ops::stowage_volume_l_for_spec(spec),
                    "berths": def.pointer("/logistics/berths").unwrap_or(&json!(0)),
                    "occupant_kg": def.pointer("/logistics/occupant_allowance_kg").unwrap_or(&json!(0)),
                    "payload_ceiling_kg": def.pointer("/logistics/payload_ceiling_kg").unwrap_or(&json!(0)),
                    "cargo_kg": hold("cargo", "si.mass_kg"),
                    "cargo_l": hold("cargo", "si.volume_l"),
                    "stores_kg": hold("stores", "si.mass_kg"),
                    "stores_l": hold("stores", "si.volume_l"),
                    "service_reach_cm": def.pointer("/logistics/tender/reach_cm").unwrap_or(&json!(0)),
                    "hopper_kg": hold("hopper", "si.mass_kg"),
                    "hopper_l": hold("hopper", "si.volume_l"),
                    "propellant_kg": hold("propellant", "si.mass_kg"),
                    "provisions_kg": hold("provisions", "si.mass_kg"),
                    "landing_accel_mg": def
                        .pointer("/logistics/drive/law/flip/landing_accel_mg")
                        .unwrap_or(&json!(0)),
                    "walkable_rooms": rooms("walkable"),
                    "bay": bay,
                    "rounds": rounds,
                }),
            );
        }
    }
    table
}

/// The slots of a carrier's vehicle bay and what they hold together.
fn bay_slot(def: &Value) -> Value {
    /// The one slot named `rigs` or the like: a slot with a mass limit, somewhere in the bay's room.
    fn find(value: &Value) -> Option<&Value> {
        if let Some(slot) = value.get("slot")
            && slot.pointer("/limits/si.mass_kg").is_some()
        {
            return Some(slot);
        }
        match value {
            Value::Object(fields) => fields.values().find_map(find),
            Value::Array(items) => items.iter().find_map(find),
            _ => None,
        }
    }
    let slot = find(def).expect("a bay has a slot with limits");
    json!({
        "slots": slot["maximum_items"],
        "mass_kg": slot["limits"]["si.mass_kg"],
        "volume_l": slot["limits"]["si.volume_l"],
    })
}

/// By the id of a gun: the good its magazine takes, and how many of the good's units fill it.
fn magazines() -> BTreeMap<String, (String, u64)> {
    let ammunition = ammunition();
    let mut table = BTreeMap::new();
    for pack in weapon_packs() {
        for (id, def) in defs(&pack, "weapon") {
            let feed = text(def, "/ammunition");
            let load = number(&ammunition[feed], "/count_per_load");
            for good in rows(&content!("market/goods.json"), "/goods") {
                if good.pointer("/munitions/ammunition") == Some(&json!(feed)) {
                    let rounds = number(good, "/munitions/rounds_per_unit");
                    let full = (text(good, "/id").to_owned(), load.div_ceil(rounds));
                    table.insert(id.to_owned(), full);
                }
            }
        }
    }
    table
}

fn weapon_packs() -> [Value; 5] {
    [
        content!("weapons/autocannon_30.json"),
        content!("weapons/cannon_105.json"),
        content!("weapons/laser_mk1.json"),
        content!("weapons/mg_coax.json"),
        content!("weapons/missile_lr.json"),
    ]
}

fn ammunition() -> BTreeMap<String, Value> {
    let packs = [
        content!("ammunition/ap_30.json"),
        content!("ammunition/ball_762.json"),
        content!("ammunition/he_105.json"),
        content!("ammunition/laser_charge.json"),
        content!("ammunition/missile_round.json"),
    ];
    packs
        .iter()
        .flat_map(|pack| defs(pack, "ammunition"))
        .map(|(id, def)| (id.to_owned(), def.clone()))
        .collect()
}

/// The guns of the ground units, by the last word of their id, which is their part's too.
fn weapons() -> Table {
    let ammunition = ammunition();
    let mut table = Table::new();
    for pack in weapon_packs() {
        for (id, def) in defs(&pack, "weapon") {
            let round = &ammunition[text(def, "/ammunition")];
            let range = rows(def, "/bands")
                .iter()
                .map(|band| number(band, "/max_range_cm"))
                .max();
            table.insert(
                word(id).to_owned(),
                json!({
                    "cycle_ms": def["cycle_ms"],
                    "burst_rounds": def["burst_rounds"],
                    "round_damage": round["damage"],
                    "magazine_rounds": round["count_per_load"],
                    "range_m": range.map(|cm| cm / 100),
                    "muzzle_mps": number(def, "/muzzle_speed_cms") / 100,
                    "heat_per_shot": def["heat_per_shot"],
                }),
            );
        }
    }
    table
}

/// The sights and pods.
fn sensors() -> Table {
    let packs = [
        content!("sensors/visual_mk1.json"),
        content!("sensors/thermal_mk1.json"),
        content!("sensors/ecm_mk1.json"),
        content!("sensors/eccm_mk1.json"),
    ];
    packs
        .iter()
        .flat_map(|pack| defs(pack, "sensor"))
        .map(|(id, def)| {
            let woods = rows(def, "/signature")
                .iter()
                .find(|row| text(row, "/class") == "woods_heavy")
                .map(|row| row["stopped_permille"].clone());
            let row = json!({
                "range_cells": def["max_range_cells"],
                "attenuation": def["max_attenuation"],
                "classify_ms": def["classify_after_ms"],
                "heavy_woods_permille": woods,
                "jamming": def["jamming"],
                "recovery": def["emission"],
            });
            (word(id).to_owned(), row)
        })
        .collect()
}

/// One org's posted price at a port. `cap` and `per_ic_day` are what it takes in all and how fast its
/// intake comes back.
fn bid(port_org: &Value, vendor: &Value, bid: &Value) -> Value {
    json!({
        "org": vendor["org"],
        "buyer": bid.get("as").unwrap_or(&port_org["name"]),
        "good": bid["good"],
        "price_minor": minor(bid, "/price_major"),
        "cap": bid["intake"],
        "per_ic_day": bid.pointer("/refresh/per_ic_day").unwrap_or(&json!(0)),
    })
}

/// The ports and the mining sites, by the venue word that a command takes.
fn ports(lane: &Value) -> Table {
    let covered = relay_packs();
    let mut table = Table::new();
    for (_, def) in defs(lane, "port") {
        let place = at(lane, &format!("/entries/{}/def", text(def, "/location")));
        let org = |id: &str| {
            rows(def, "/orgs")
                .iter()
                .find(|org| text(org, "/id") == id)
                .unwrap_or_else(|| panic!("the org {id}"))
        };
        let mut asks = BTreeMap::new();
        let (mut bids, mut exports, mut mills) = (Vec::new(), Vec::new(), Vec::new());
        for vendor in rows(def, "/vendors") {
            let house = org(text(vendor, "/org"));
            for ask in rows(vendor, "/asks") {
                let price = minor(ask, "/price_major");
                let best = asks.entry(text(ask, "/good")).or_insert(price);
                *best = price.min(*best);
            }
            bids.extend(rows(vendor, "/bids").iter().map(|b| bid(house, vendor, b)));
            exports.extend(rows(vendor, "/consume").iter().map(|sink| {
                json!({
                    "org": vendor["org"],
                    "good": sink["good"],
                    "per_ic_day": sink["per_ic_day"],
                    "export_minor_per_ic_day": minor(sink, "/export_major_per_ic_day"),
                })
            }));
            mills.extend(rows(vendor, "/mill").iter().map(|mill| {
                json!({
                    "org": vendor["org"],
                    "takes": mill["ore"],
                    "makes": mill["into"],
                    "in_qty": mill["ratio"]["ore"],
                    "out_qty": mill["ratio"]["product"],
                    "with": mill.pointer("/with/good"),
                    "with_qty": mill.pointer("/with/per_ratio").unwrap_or(&json!(0)),
                    "batch_t": mill["batch_t"],
                    "per_ic_day": mill["per_ic_day_t"],
                })
            }));
        }
        let orgs: Vec<Value> = rows(def, "/orgs")
            .iter()
            .map(|org| {
                json!({ "id": org["id"], "name": org["name"], "capital_major": org["capital_major"] })
            })
            .collect();
        let mut facilities = Table::new();
        for kind in ["workshop", "refinery", "works", "yard", "recovery"] {
            if let Some(house) = def.get(kind) {
                let cost = &house["cost"];
                facilities.insert(
                    kind.to_owned(),
                    json!({
                        "operator": org(text(house, "/operator"))["name"],
                        "slots": house.get("berths").or(house.get("slots")).unwrap_or(&json!(1)),
                        "multiplier_permille": house.get("multiplier_permille"),
                        "capital_major": cost["capital_major"],
                        "lifetime_years": cost["lifetime_years"],
                        "upkeep_permille": cost["upkeep_permille"],
                        "staff": cost["staff"],
                        "wage_major": cost["wage_major"],
                        "margin_permille": cost["margin_permille"],
                    }),
                );
            }
        }
        let area = text(def, "/area");
        let site = def.get("site").map(|site| {
            let blocks = site.get("blocks").and_then(Value::as_object);
            let worked = blocks
                .into_iter()
                .flat_map(|blocks| blocks.values())
                .filter_map(|block| block.get("worked_permille")?.as_u64())
                .max();
            let paper = site
                .get("papers")
                .and_then(Value::as_object)
                .and_then(|papers| papers.iter().next());
            json!({
                "zone": site["zone"],
                "tenure": site["tenure"]["default"],
                "worked_permille": worked.unwrap_or(0),
                "paper": paper.map(|(id, _)| id),
                "paper_bond_minor": paper.map_or(0, |(_, terms)| minor(terms, "/bond_major")),
            })
        });
        table.insert(
            text(def, "/venue").to_owned(),
            json!({
                "name": place["label"],
                "role": place["role"],
                "body": place["body"],
                "authority": def.get("authority").and_then(Value::as_str).map(|id| &org(id)["name"]),
                "release_fee_minor": def.get("release_fee_cr").map(|_| minor(def, "/release_fee_cr")),
                "medical_beds": def.pointer("/medical/beds").unwrap_or(&json!(0)),
                "fixed_relay": covered
                    .pointer("/entries/network/def/nodes")
                    .and_then(Value::as_object)
                    .is_some_and(|nodes| nodes.values().any(|node| {
                        rows(node, "/coverage").iter().any(|room| text(room, "/pack") == area)
                    })),
                "orgs": orgs,
                "asks": asks,
                "bids": bids,
                "exports": exports,
                "mills": mills,
                "facilities": facilities,
                "premium": def.get("premium"),
                "emergency": def.get("emergency"),
                "site": site,
            }),
        );
    }
    table
}

fn relay_packs() -> Value {
    content!("relays/luna_ceres.json")
}

/// The routes that a ship flies, between two venues. How long a passage takes and what it burns is not
/// here: the planner works that out for the day (`sky.chart`), and reads no leg's authored `base_s`
/// but for a hop on one body.
fn routes(lane: &Value) -> Table {
    let venue = |place: &str| {
        defs(lane, "port")
            .find(|(_, port)| text(port, "/location") == place)
            .map(|(_, port)| port["venue"].clone())
    };
    defs(lane, "route")
        .map(|(id, def)| {
            let legs = rows(def, "/legs");
            let worst = |key: &str| legs.iter().filter_map(|leg| leg.get(key)?.as_u64()).max();
            let row = json!({
                "from": venue(text(def, "/from")),
                "to": venue(text(def, "/to")),
                "legs": legs.len(),
                "hazard": worst("hazard").unwrap_or(0),
                "interdiction": worst("interdiction").unwrap_or(0),
            });
            (id.to_owned(), row)
        })
        .collect()
}

/// The bodies of the lane and of the outer sky.
fn bodies(lane: &Value) -> Table {
    let outer = content!("sky/outer_bodies.json");
    defs(lane, "body")
        .chain(defs(&outer, "body"))
        .map(|(id, def)| {
            let surface = def.get("surface_mg").and_then(Value::as_u64);
            let radius = def.get("radius_km").and_then(Value::as_u64);
            let ascent = surface.zip(radius).and_then(|(mg, km)| {
                port::passage::ascent_mps(u32::try_from(mg).ok()?, u32::try_from(km).ok()?)
            });
            let row = json!({
                "parent": def.get("parent"),
                "orbit_au": def["orbit_au"],
                "period_days": def["period_days"],
                "surface_mg": surface,
                "radius_km": radius,
                "ascent_mps": ascent,
                "outer_kind": def.get("outer_kind"),
                "zone": def.get("zone"),
                "ore_goods": def.get("ore_families"),
            });
            (id.to_owned(), row)
        })
        .collect()
}

/// Occator's vehicles for rent.
fn leases(lane: &Value) -> Vec<Value> {
    let desk = at(lane, "/entries/ceres_port/def/vehicles");
    let row = |word_: &str, design: &Value| {
        json!({
            "word": word_,
            "unit": word(text(design, "/unit")),
            "pool": design["pool"],
            "fee_minor": minor(design, "/fee_major"),
            "deposit_minor": minor(design, "/deposit_major"),
            "term_ic_days": design["term_ic_days"],
            "needs_escort_job": design.get("gate").is_some(),
        })
    };
    std::iter::once(row("prospector", desk))
        .chain(
            rows(desk, "/designs")
                .iter()
                .map(|design| row(text(design, "/word"), design)),
        )
        .collect()
}

/// A programme's terms, with the reference price of each good that the Co-op's share is measured by
/// (`port::proceeds`): the fixed one first, else the ask of the house that the programme names.
fn programme(lane: &Value, port: &str) -> Value {
    let terms = at(lane, &format!("/entries/{port}/def/programme"));
    let mut reference = Table::new();
    for (good, named) in at(terms, "/reference").as_object().expect("the reference") {
        let (entry, org) = named
            .as_str()
            .and_then(|named| named.split_once('/'))
            .expect("a port and an org");
        let ask = rows(lane, &format!("/entries/{entry}/def/vendors"))
            .iter()
            .filter(|vendor| text(vendor, "/org") == org)
            .flat_map(|vendor| rows(vendor, "/asks"))
            .find(|ask| text(ask, "/good") == good)
            .unwrap_or_else(|| panic!("{named} asks for {good}"));
        reference.insert(good.clone(), json!(minor(ask, "/price_major")));
    }
    for (good, fixed) in terms
        .get("reference_minor")
        .and_then(Value::as_object)
        .into_iter()
        .flatten()
    {
        reference.insert(good.clone(), fixed.clone());
    }
    json!({
        "unit": word(text(terms, "/unit")),
        "registry_prefix": terms["registry_prefix"],
        "hull_names": terms["hull_names"],
        "stake_minor": minor(terms, "/stake_major"),
        "buyout_minor": minor(terms, "/buyout_major"),
        "share_permille": terms["share_permille"],
        "dormancy_real_days": terms["dormancy_real_days"],
        "fixed_reference_minor": terms.get("reference_minor").unwrap_or(&json!({})),
        "reference_minor": reference,
    })
}

/// The governed cores: the catalogue's price and stock, and what a mind on one may do.
fn cores() -> Table {
    let hardware = content!("hardware/governed_hardware.json");
    let catalogue = at(&hardware, "/entries/tacsim.hardware.catalogue/def");
    let classes = [
        ("I", CoreClass::I),
        ("II", CoreClass::II),
        ("III", CoreClass::III),
    ];
    classes
        .into_iter()
        .enumerate()
        .map(|(i, (name, class))| {
            let row = ClassTable::STOCK.row(class);
            let value = json!({
                "price_minor": catalogue["core_minor"][i],
                "monthly_dies": catalogue["monthly_dies"][i],
                "integrate_work_units": at(&hardware, "/entries/core_integrate/def/work_units")[i],
                "refit_work_units": at(&hardware, "/entries/core_refit/def/work_units")[i],
                "think_ms": row.think_ms,
                "ops_per_think": row.ops,
                "contact_rows": row.rows,
                "odds_rows": row.odds_rows,
                "condition_slots": row.slots,
                "memory_keys": row.memory_keys,
            });
            (name.to_owned(), value)
        })
        .collect()
}

/// The space fits, with what each one's mounts add up to.
fn space_fits() -> Table {
    let mounts = content!("space/mounts.json");
    let family = |fit_mount: &Value, name: &str| {
        mounts
            .pointer(&format!(
                "/entries/{}/def/family/{name}",
                text(fit_mount, "/mount")
            ))
            .cloned()
    };
    defs(&content!("space/fits.json"), "space_fit")
        .map(|(id, def)| {
            let of = |name: &str| -> Vec<(&Value, Value)> {
                rows(def, "/mounts")
                    .iter()
                    .filter_map(|mount| Some((mount, family(mount, name)?)))
                    .collect()
            };
            let rounds = |name: &str| -> u64 {
                of(name)
                    .iter()
                    .map(|(mount, _)| number(mount, "/magazine"))
                    .sum()
            };
            let lasers = of("laser");
            let defending = lasers
                .iter()
                .filter(|(mount, _)| text(mount, "/mode") == "defence")
                .count();
            let muzzle = of("spinal")
                .first()
                .map_or(0, |(_, gun)| number(gun, "/muzzle_mps"));
            let row = json!({
                "label": def["label"],
                "decoys": def["decoys"],
                "torpedoes": rounds("tubes"),
                "spinal_rounds": rounds("spinal"),
                "spinal_mps": muzzle,
                "pd_mounts": of("point_defence").len(),
                "pd_rounds": rounds("point_defence"),
                "lasers": lasers.len(),
                "defending_lasers": defending,
                "trans_mmps": def["rcs"]["trans_dv_mmps_per_frame"],
                "closure_mmps": def["rcs"]["closure_dv_mmps_per_frame"],
                "attitude_mdeg": def["rcs"]["attitude_rate_mdeg_s_per_frame"],
                "roll_mdeg": def["rcs"]["roll_rate_mdeg_s_per_frame"],
                "kg_per_pulse": def["rcs"]["kg_per_pulse_batch"],
            });
            (word(id).to_owned(), row)
        })
        .collect()
}

/// The space mounts that a planner speaks of.
fn space_mounts() -> Value {
    let mounts = content!("space/mounts.json");
    let family = |mount: &str, name: &str| {
        at(
            &mounts,
            &format!("/entries/tacsim.space_mount.{mount}/def/family/{name}"),
        )
        .clone()
    };
    json!({
        "tubes": family("twin_tubes", "tubes"),
        "laser": family("turret_laser", "laser"),
        "laser_short": family("turret_laser_short", "laser"),
        "rotary": family("rotary_pd", "point_defence"),
        "spinal": family("spinal_gun", "spinal"),
        "spinal_slow": family("spinal_gun_slow", "spinal"),
    })
}

/// The rock clusters of the open belt.
fn clusters(lane: &Value) -> Vec<Value> {
    rows(lane, "/entries/kirkwood_depot/def/clusters")
        .iter()
        .map(|cluster| {
            let rocks: Vec<Value> = rows(cluster, "/rocks")
                .iter()
                .map(|rock| {
                    json!({
                        "letter": rock["letter"],
                        "spectral": rock["spectral"],
                        "tenure": rock["tenure"],
                    })
                })
                .collect();
            json!({
                "id": cluster["id"],
                "label": cluster["label"],
                "zone": cluster["zone"],
                "anchor_body": cluster["anchor_body"],
                "rocks": rocks,
            })
        })
        .collect()
}

/// The travelers and the people for hire, with the room where each one is.
fn people() -> (Vec<Value>, Vec<Value>) {
    let person = |pack: &Value, def: &Value| {
        let npc = at(pack, &format!("/entries/{}/def", text(def, "/npc"))).clone();
        (npc["name"].clone(), npc["room"].clone())
    };
    let travelers = [
        content!("passengers/ceres.json"),
        content!("passengers/stickney.json"),
    ];
    let travelers = travelers
        .iter()
        .flat_map(|pack| defs(pack, "passenger").map(move |(id, def)| (pack, id, def)))
        .map(|(pack, id, def)| {
            let (name, room) = person(pack, def);
            json!({
                "id": id,
                "name": name,
                "room": room,
                "from": def["origin"],
                "to": def["destination"],
                "opening_fare_minor": def["opening_fare_minor"],
                "max_fare_minor": def["max_fare_minor"],
            })
        })
        .collect();
    let pack = content!("crew/ceres.json");
    let crew = defs(&pack, "crew_offer")
        .map(|(id, def)| {
            let (name, room) = person(&pack, def);
            json!({
                "id": word(id),
                "name": name,
                "room": room,
                "port": def["terms"]["port"],
                "scope": def["terms"]["mission_scope"],
                "duties": def["terms"]["duties"],
            })
        })
        .collect();
    (travelers, crew)
}

/// The raiders of the frontier sites, and what draws them.
fn raiders(lane: &Value) -> Vec<Value> {
    rows(&content!("field/raiders.json"), "/raiders")
        .iter()
        .map(|raider| {
            let site = at(lane, &format!("/entries/{}/def", text(raider, "/site")));
            json!({
                "id": raider["id"],
                "site": site["venue"],
                "organization": raider["organization"],
                "leader": raider["leader"],
                "resolve_permille": raider["resolve_permille"],
                "carrier": raider["carrier"]["name"],
                "hulls": rows(raider, "/units").len(),
                "hull_unit": word(text(raider, "/units/0/unit")),
                "presence_flights": raider["director"]["presence_flights"],
                "ore_kg": raider["director"]["ore_kg"],
                "cooldown_ic_secs": raider["director"]["cooldown_ic_s"],
            })
        })
        .collect()
}

/// Who may meet a ship at Kirkwood, and from how far.
fn pickets() -> Table {
    let cast = content!("space/picket_cast.json");
    ["corvette", "raider", "interdictor"]
        .into_iter()
        .map(|id| {
            let member = &cast[id];
            let row = json!({
                "hull_name": member["hull_name"],
                "commander": member["commander"],
                "organization": member["organization"],
                "fit": word(text(member, "/overlay")),
                "range_m": at(member, "/pos_m/0").as_i64().map(i64::abs),
            });
            (id.to_owned(), row)
        })
        .collect()
}

/// The fixed relays: what they cover, how fast they are and what a message costs.
fn relays() -> Value {
    let network = relay_packs();
    let network = at(&network, "/entries/network/def");
    let pairs = at(network, "/pairs").as_object().expect("the pairs");
    let mut nodes = Table::new();
    for (id, node) in at(network, "/nodes").as_object().expect("the nodes") {
        let mut rooms: BTreeMap<&str, u64> = BTreeMap::new();
        for room in rows(node, "/coverage") {
            *rooms.entry(word(text(room, "/pack"))).or_default() += 1;
        }
        nodes.insert(
            id.clone(),
            json!({ "label": node["label"], "rooms": rooms }),
        );
    }
    let trunks: Table = pairs
        .iter()
        .map(|(id, pair)| {
            let ends: Vec<&Value> = rows(pair, "/halves").iter().map(|h| &h["node"]).collect();
            let rate = &pair["capacity_units_per_ic_second"];
            (
                id.clone(),
                json!({ "ends": ends, "units_per_ic_sec": rate }),
            )
        })
        .collect();
    let service = content!("relays/service-v1.json");
    json!({
        "nodes": nodes,
        "trunks": trunks,
        "bytes_per_unit": service["policy"]["bytes_per_unit"],
        "standard_minor": service["retail"]["standard_minor"],
        "priority_minor": service["retail"]["priority_minor"],
        "standard_daily_minor": service["billing"]["tariff"]["standard_minor"],
        "priority_daily_minor": service["billing"]["tariff"]["priority_minor"],
        "sovereign_daily_minor": service["billing"]["tariff"]["sovereign_minor"],
        "governments": rows(&service, "/billing/governments").len(),
    })
}

/// The named constants, each from where the server keeps it.
fn constants(lane: &Value) -> Value {
    let licence = at(lane, "/entries/ceres_port/def/licence");
    json!({
        "max_sailing_orders": port::orders::MAX_ORDERS,
        "max_rig_slots": crate::definitions::logistics::MAX_BAY_ITEMS,
        "max_await_rig_ic_hours": plan::MAX_AWAIT_IC_HOURS,
        "min_throttle_permille": port::passage::MIN_THROTTLE_PERMILLE,
        "max_throttle_permille": port::passage::MAX_THROTTLE_PERMILLE,
        "landing_twr_permille": port::passage::LANDING_TWR_PERMILLE,
        "listing_fee_permille": mush_market::fees::LISTING_FEE_PERMILLE,
        "listing_fee_floor_minor": port::berth::LISTING_FLOOR_CR * CREDIT,
        "sale_cut_permille": mush_market::fees::SALE_CUT_PERMILLE,
        "sale_levy_permille": mush_market::fees::LEVY_PERMILLE,
        "haul_bond_permille": crate::services::haul::HAUL_BOND_PERMILLE,
        "locker_kg": port::locker::LOCKER_KG,
        "locker_l": port::locker::LOCKER_L,
        "locker_minor_per_t_day": port::locker::LOCKER_MINOR_PER_T_DAY,
        "license_fee_minor": minor(licence, "/fee_major"),
        "license_term_ic_days": licence["term_ic_days"],
        "claim_stake_minor": minor(licence, "/claim_stake_major"),
        "claim_term_minor": minor(licence, "/claim_term_major"),
        "claim_floor_t": tenure::WORKED_FLOOR_T,
        "claim_paper_floor_t": tenure::REGISTRAR_WORKED_T,
        "facility_idle_permille": port::upkeep::IDLE_PERMILLE,
        "facility_reopen_days": port::upkeep::REOPEN_DAYS,
        "work_units_per_day": mush_industry::cost::WORK_UNITS_PER_DAY,
        "days_per_year": mush_industry::cost::DAYS_PER_YEAR,
        "bay_max_fee_minor": crate::hardware::BAY_MAX_FEE_MINOR,
        "beam_armor_permille": crate::arena::damage::BEAM_ARMOR_PERMILLE,
        "unload_ic_secs": excursion::UNLOAD_S,
        "max_collector_drones": excursion::MAX_EXCURSIONS_PER_OPERATOR,
        "mining_laser_ic_secs": mining::LASER_CYCLE_IC_SECS,
        "mining_laser_t": mining::LASER_CYCLE_YIELD_T,
        "mining_laser_heat": mining::LASER_BASE_HEAT,
        "mining_laser_frontier_heat": mining::FRONTIER_LASER_BLOOM_HEAT,
    })
}

/// The file, from the packs and constants of this build.
fn reference() -> Value {
    let lane = content!("lane/ceres_phobos.json");
    let (travelers, crew) = people();
    let surveys: Vec<Value> = port::survey::offers()
        .iter()
        .map(|offer| json!({ "id": offer.id, "site_name": offer.site_name, "block": offer.block }))
        .collect();
    let region = |id: &str| {
        rows(&lane, "/entries/regions/def/rows")
            .iter()
            .find(|row| text(row, "/id") == id)
            .unwrap_or_else(|| panic!("the region {id}"))
            .clone()
    };
    let transit = region("kirkwood_approach");
    let import = region("isidis");
    let hauler = at(&lane, "/entries/ceres_port/def/hauler");
    let hardware = content!("hardware/governed_hardware.json");
    let catalogue = at(&hardware, "/entries/tacsim.hardware.catalogue/def");
    json!({
        "comment": "Written by crates/tacsim/src/client_reference.rs from the packs and constants of the server. \
                    Do not edit. To write it again: TACSIM_BLESS=1 cargo test -p tacsim --lib client_reference",
        "goods": goods(),
        "recipes": recipes(),
        "units": units(),
        "weapons": weapons(),
        "sensors": sensors(),
        "tools": {
            "battery": content!("tools/battery_mk1.json")["role"]["battery"],
            "drill": content!("tools/drill_core_mk1.json")["role"]["drill"],
            "mast": content!("tools/scanner_mk1.json")["role"]["scanner"],
        },
        "ports": ports(&lane),
        "routes": routes(&lane),
        "bodies": bodies(&lane),
        "leases": leases(&lane),
        "coop": programme(&lane, "ceres_port"),
        "relief": programme(&lane, "luna_port"),
        "cores": cores(),
        "core_integration_permille": catalogue["integration_permille"],
        "core_fitting_minor": catalogue["fitting_minor"],
        "tariff": content!("market/workshop_tariff.json")["tariff"],
        "space_fits": space_fits(),
        "space_mounts": space_mounts(),
        "clusters": clusters(&lane),
        "travelers": travelers,
        "crew": crew,
        "surveys": surveys,
        "raiders": raiders(&lane),
        "pickets": pickets(),
        "relays": relays(),
        "transit_duty": transit["terms"]["republic"],
        "import_duty": import["terms"]["republic"],
        "hauler": {
            "lot_t": hauler["lot"],
            "margin_permille": hauler["margin_permille"],
            "hulls": rows(hauler, "/hulls").len(),
            "goods": hauler["goods"],
        },
        "constants": constants(&lane),
    })
}

/// The first place where the two differ, as a path.
fn difference(at: &str, file: &Value, live: &Value) -> Option<String> {
    match (file, live) {
        (Value::Object(a), Value::Object(b)) => a.keys().chain(b.keys()).find_map(|key| {
            let (a, b) = (a.get(key), b.get(key));
            difference(
                &format!("{at}/{key}"),
                a.unwrap_or(&Value::Null),
                b.unwrap_or(&Value::Null),
            )
        }),
        (Value::Array(a), Value::Array(b)) if a.len() == b.len() => a
            .iter()
            .zip(b)
            .enumerate()
            .find_map(|(i, (a, b))| difference(&format!("{at}/{i}"), a, b)),
        _ => (file != live).then(|| format!("{at}: the file has {file}, the server {live}")),
    }
}

/// A changed row of a pack, or a changed constant, fails here until the file is written again.
#[test]
fn the_clients_reference_data_is_the_servers() {
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../web/src/lib/tacsim/reference.json");
    let live = reference();
    if std::env::var_os("TACSIM_BLESS").is_some() {
        let text = serde_json::to_string_pretty(&live).expect("the file's text");
        std::fs::write(&path, format!("{text}\n")).expect("the file is written");
    }
    let file: Value =
        serde_json::from_str(&std::fs::read_to_string(&path).expect("reference.json"))
            .expect("reference.json is JSON");
    assert_eq!(
        difference("", &file, &live),
        None,
        "web/src/lib/tacsim/reference.json is not what the server has. Write it again with \
         TACSIM_BLESS=1 cargo test -p tacsim --lib client_reference, and commit it"
    );
}

/// What a seller gets of one sale, by the rules of the server: `gross`, the Co-op's share, the
/// venue's cut, the levy, the duty, and what is left.
fn proceeds(
    (price, quantity): (i64, u64),
    (share_reference, duty_reference): (i64, i64),
    share_permille: u32,
    personal: bool,
    duty_permille: u16,
) -> [i64; 6] {
    let gross = Amount::from_minor(price * quantity.cast_signed());
    let (_, share) = port::proceeds::share_of(
        Amount::from_minor(price),
        Amount::from_minor(share_reference),
        quantity,
        share_permille,
    )
    .expect("the share");
    let fee = |permille| {
        if personal {
            fees::per_mille(gross, permille).minor()
        } else {
            0
        }
    };
    let (cut, levy) = (fee(fees::SALE_CUT_PERMILLE), fee(fees::LEVY_PERMILLE));
    let value = i128::from(duty_reference) * i128::from(quantity);
    let duty = port::import_duty::duty_on(value, duty_permille, gross).unwrap_or(0);
    let (gross, share) = (gross.minor(), share.minor());
    [
        gross,
        share,
        cut,
        levy,
        duty,
        gross - share - cut - levy - duty,
    ]
}

/// The two clients' tests read the same inputs and results. Here the results are worked out by the
/// server's rules, so that the clients cannot be wrong together. What only a client decides (which
/// price it suggests, and the command that it offers) is in the file and is not checked here.
#[test]
fn the_clients_shared_sums_follow_the_servers_rules() {
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../web/src/lib/fixtures/trade_twin_parity.json");
    let golden: Value =
        serde_json::from_str(&std::fs::read_to_string(&path).expect("trade_twin_parity.json"))
            .expect("trade_twin_parity.json is JSON");
    let sections: Vec<&str> = golden
        .as_object()
        .expect("the sections")
        .keys()
        .map(String::as_str)
        .filter(|key| *key != "_comment")
        .collect();
    assert_eq!(
        sections,
        [
            "haul_locker_cap_cases",
            "mixed_cost_basis_and_bid_qty_cap",
            "reference_price_precedence_cases",
            "refining_cases",
            "rounding_half_up",
            "sale_proceeds_cases",
        ],
        "a section that this test does not read holds the clients to nothing but each other"
    );
    let live = reference();
    let signed = |value: &Value, path: &str| number(value, path).cast_signed();
    let duty_permille =
        |case: &Value| u16::try_from(number(case, "/import_duty_permille")).expect("permille");
    let flag = |value: &Value, path: &str| at(value, path).as_bool().expect("a flag");
    let share = u32::try_from(number(&live, "/coop/share_permille")).expect("permille");

    for case in rows(&golden, "/sale_proceeds_cases") {
        let reference = signed(case, "/reference_minor");
        let charter = if flag(case, "/charter_locked") {
            share
        } else {
            0
        };
        let expected = [
            "gross",
            "coop_share",
            "venue_cut",
            "venue_levy",
            "import_duty",
            "net_proceeds",
        ]
        .map(|part| signed(case, &format!("/expected_{part}_minor")));
        let sale = (signed(case, "/unit_price_minor"), number(case, "/quantity"));
        let duty = duty_permille(case);
        assert_eq!(
            expected,
            proceeds(
                sale,
                (reference, reference),
                charter,
                flag(case, "/is_personal"),
                duty
            ),
            "{}",
            text(case, "/name")
        );
    }

    let mixed = at(&golden, "/mixed_cost_basis_and_bid_qty_cap");
    let bid = signed(mixed, "/bid_minor");
    let sold = number(mixed, "/bid_qty")
        .min(number(mixed, "/costed_qty") + number(mixed, "/uncosted_qty"));
    // Only the tonnes whose cost is known count for the profit.
    let costed = sold.min(number(mixed, "/costed_qty"));
    let cost = signed(mixed, "/costed_avg_minor") * costed.cast_signed();
    let reference = signed(mixed, "/reference_minor");
    for (way, permille) in [("expected_unchartered", 0), ("expected_chartered", share)] {
        let expected = at(mixed, &format!("/{way}"));
        let [.., net] = proceeds((bid, costed), (reference, reference), permille, false, 0);
        assert_eq!(number(expected, "/total_tonnes"), sold, "{way}");
        assert_eq!(
            signed(expected, "/est_gross_minor"),
            bid * sold.cast_signed(),
            "{way}"
        );
        assert_eq!(signed(expected, "/matched_cost_basis_minor"), cost, "{way}");
        assert_eq!(signed(expected, "/net_pnl_minor"), net - cost, "{way}");
    }

    for case in rows(&golden, "/refining_cases") {
        let (good, qty) = (text(case, "/good"), number(case, "/qty"));
        let mill = at(&live, "/recipes")
            .as_object()
            .expect("the recipes")
            .values()
            .find(|recipe| {
                let inputs = rows(recipe, "/inputs");
                text(recipe, "/shop") == "works"
                    && inputs.len() == 1
                    && text(&inputs[0], "/good") == good
            });
        assert_eq!(flag(case, "/supported"), mill.is_some(), "{good}");
        let Some(mill) = mill else { continue };
        let (takes, makes) = (number(mill, "/inputs/0/qty"), number(mill, "/output_qty"));
        assert_eq!(text(case, "/output"), text(mill, "/output"), "{good}");
        assert_eq!(
            [
                "ratio_in",
                "ratio_out",
                "convertible_in",
                "refined_out",
                "needs_more"
            ]
            .map(|key| number(case, &format!("/{key}"))),
            [
                takes,
                makes,
                qty / takes * takes,
                qty / takes * makes,
                takes.saturating_sub(qty),
            ],
            "{qty} t of {good}"
        );
    }

    let tonne = number(&live, "/goods/metals/mass_kg");
    for case in rows(&golden, "/haul_locker_cap_cases") {
        let limit = number(case, "/locker_limit_kg");
        assert_eq!(limit, port::locker::LOCKER_KG);
        let after = number(case, "/locker_used_kg") + number(case, "/haul_qty") * tonne;
        assert_eq!(
            flag(case, "/expected_quick_fix_empty"),
            after > limit,
            "{}",
            text(case, "/name")
        );
    }

    for case in rows(&golden, "/reference_price_precedence_cases") {
        let (good, name) = (text(case, "/good"), text(case, "/name"));
        let catalog = signed(&live, &format!("/goods/{good}/reference_minor"));
        let programme = ["fixed_reference_minor", "reference_minor"]
            .iter()
            .find_map(|table| at(&live, &format!("/coop/{table}")).get(good)?.as_i64())
            .unwrap_or(catalog);
        assert_eq!(
            minor(case, "/goods_json_ref_cr").cast_signed(),
            catalog,
            "{name}"
        );
        assert_eq!(
            signed(case, "/expected_coop_ref_minor"),
            programme,
            "{name}"
        );
        assert_eq!(signed(case, "/expected_duty_ref_minor"), catalog, "{name}");
        let sale = (signed(case, "/sale_unit_minor"), number(case, "/quantity"));
        let duty = duty_permille(case);
        let [_, coop, _, _, duty, _] = proceeds(sale, (programme, catalog), share, false, duty);
        assert_eq!(signed(case, "/expected_coop_share_minor"), coop, "{name}");
        assert_eq!(signed(case, "/expected_import_duty_minor"), duty, "{name}");
    }

    // An ask at the best bid, after the fee to post it and what the sale costs.
    let ask = at(&golden, "/rounding_half_up");
    let sale = (signed(ask, "/best_bid_minor"), number(ask, "/hold_qty"));
    let [gross, .., net] = proceeds(sale, (0, 0), 0, true, 0);
    let floor = Amount::from_minor(signed(&live, "/constants/listing_fee_floor_minor"));
    let posting = fees::listing_fee(Amount::from_minor(gross), floor).minor();
    assert_eq!(
        signed(ask, "/expected_est_hold_proceeds_minor"),
        net - posting
    );
}

/// Two sections of the studio's shared file are rules of the server: how a shot's odds follow from its
/// aim, and how a ship's laser weakens with range. The others hold the two clients only to each other.
/// They are named in `studio_twin_unread.txt`, and that list may only get shorter (doc 53, CS.10): a
/// new section needs a reader here, and one that gets a reader or goes leaves the list.
#[test]
fn the_studios_shared_odds_and_laser_ranges_follow_the_servers_rules() {
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("tests/support/studio_twin_parity.json");
    let golden: Value = serde_json::from_str(&std::fs::read_to_string(&path).expect("the file"))
        .expect("studio_twin_parity.json is JSON");
    let unread: Vec<&str> = golden
        .as_object()
        .expect("the sections")
        .keys()
        .map(String::as_str)
        .filter(|key| !["description", "version", "hitCurve", "laserBallistics"].contains(key))
        .collect();
    let known: Vec<&str> = include_str!("../tests/support/studio_twin_unread.txt")
        .lines()
        .collect();
    assert_eq!(
        unread, known,
        "a new section of the studio's file needs a reader in this test; take a section that has \
         one, or that is gone, out of studio_twin_unread.txt"
    );

    let stock = content!("resolution.json")["entries"]["tacsim.resolution.stock"]["def"].take();
    let odds: crate::definitions::resolution::ResolutionDef =
        serde_json::from_value(stock).expect("the stock resolution");
    let cases = rows(&golden, "/hitCurve/permilleCases");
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

    let laser = at(&golden, "/laserBallistics");
    let def = serde_json::from_value(at(laser, "/mountDef/family/laser").clone()).expect("a laser");
    let mount = LaserMount::from_def("laser", &def, LaserModes::BOTH, LaserMode::Offense);
    let points = rows(laser, "/expectedPoints");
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
