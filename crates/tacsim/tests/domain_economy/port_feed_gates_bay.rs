//! **The bay in `port.industry`, held to `+bay`** (doc 53 unit CL.22): the rows of the gate table
//! (`support/bay_gates.rs`) through every act of the bay, and whom a change of a hull is told to.
//!
//! A captain has a spare escort of their own in their Dray's bay at Ceres. She has lost her armor,
//! her cannon is jammed and empty, and her machine gun is gone. `domain_field` asks the same table
//! of a rig on lease, of a ship's magazines and of a bay away from port.
//!
//! **Seeds**: the title and the damage by staff, as `in8_mass_scrap`'s; the loose parts and the
//! goods in the hold.

use std::collections::BTreeMap;

use mush_core::{GOD, ObjId};
use mush_inventory::LotId;
use mush_tactics::field_ops::{ComponentCondition, ProvenanceLegalityStatus};
use mush_tactics::{CellAddr, ComponentId, TacticalUnit, UnitMutationOp};
use serde_json::{Value, json};

use crate::driving_rig::{
    Rig, fire, hold_vault_of, land_quietly, pilot, run, seed_hold, seed_part, staff_hand,
    station_room, stocked, to_ic,
};
use crate::in8_mass_scrap::{damage, put, record, settled, title_to, two_titled_hulls, unit};

use crate::bay_gates::{agree, hints, offered, offers, row};

/// Every facet of `u` with nothing left on it: her armor gone, and her structure whole.
fn bare(u: &TacticalUnit) -> Vec<UnitMutationOp> {
    u.cells()
        .filter(|(addr, cell)| matches!(addr, CellAddr::Facet { .. }) && cell.current > cell.min)
        .map(|(addr, cell)| UnitMutationOp::SetCell {
            addr: addr.clone(),
            value: cell.min,
        })
        .collect()
}

fn part(u: &TacticalUnit, local: &str) -> ComponentId {
    u.components()
        .map(|(id, _)| id.clone())
        .find(|id| id.as_str().rsplit('.').next() == Some(local))
        .unwrap_or_else(|| panic!("a {local} part"))
}

fn in_condition(part: &ComponentId, condition: ComponentCondition) -> UnitMutationOp {
    UnitMutationOp::SetComponentCondition {
        component: part.clone(),
        condition: condition.to_condition_id().expect("a condition"),
    }
}

fn empty(part: &ComponentId) -> UnitMutationOp {
    UnitMutationOp::SetCell {
        addr: CellAddr::Component {
            component: part.clone(),
            cell: mush_tactics::CellId::new("ammo").expect("the ammo cell"),
        },
        value: 0,
    }
}

/// The rows of `who`'s bay section.
fn bay(rig: &mut Rig, who: ObjId, mut args: Value) -> Value {
    args["sections"] = json!(["bay"]);
    let feed = tacsim::port_industry_feed::PORT_INDUSTRY_FEED;
    crate::support::pull_feed(&mut rig.tw, who, feed, args)
}

/// The row of `list` whose `key` is `word`.
fn of<'a>(list: &'a Value, key: &str, word: &str) -> &'a Value {
    let rows = list.as_array().expect("a list");
    let found = rows.iter().find(|row| row[key] == word);
    found.unwrap_or_else(|| panic!("no {word} in {list}"))
}

/// The lines of the acts that `row` says no to.
fn refusals(row: &Value) -> Vec<String> {
    let offers = offers(row).into_iter();
    offers.filter_map(|offer| offer.blocked).collect()
}

/// **Every gate of a `bay` row is the answer of its command** (doc 53c §3), at each turn of a hull's
/// stay: the act it says no to is refused in the same words, and the one it offers is taken. And the
/// money that a scrap and a bale's return show before the press is what the command then says.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)]
async fn port_feed_gates_match_the_commands() {
    let mut rig = stocked();
    let (captain, dray, escort, heavy) = two_titled_hulls(&mut rig);
    let ship = ObjId(dray.hull);
    let hold = hold_vault_of(&rig.tw, &dray);
    let workshop = station_room(&rig.tw, "ceres_port", "room.c14_dockmaster");

    // ---- (1) B-529: armor gone, a mount jammed, every section's structure whole ----
    let u = unit(&rig, escort);
    let [cannon, gun] = ["cannon", "machine_gun"].map(|local| part(&u, local));
    let mut shot_up = bare(&u);
    assert!(!shot_up.is_empty(), "the escort has armor");
    shot_up.push(in_condition(&cannon, ComponentCondition::Jammed));
    shot_up.push(empty(&cannon));
    shot_up.push(in_condition(&gun, ComponentCondition::Destroyed));
    damage(&mut rig, escort, shot_up);
    let armor = bare(&unit(&rig, ship));
    assert!(!armor.is_empty(), "the Dray has armor");
    damage(&mut rig, ship, armor);

    let list = bay(&mut rig, captain, json!({}));
    let rows = list["bay"]["rows"].as_array().expect("the bay");
    let [first, second] = &rows[..] else {
        panic!("the ship and her escort: {list}");
    };
    for (seen, hull) in [(first, ship), (second, escort)] {
        assert_eq!(seen["hull_id"], hull.to_string());
        assert_eq!(seen["structure_damage"], Value::Null, "{seen}");
        assert_eq!(seen["needs_repair"], true, "{seen}");
        assert!(seen["condition"].is_string(), "{seen}");
        assert!(seen["facility"].is_object(), "{seen}");
    }
    // The ship is worked on in the port's workshop, which has a name and a place. Her escort is in
    // her bay, which is no room of the port.
    let office = [json!("Dockmaster's Office"), json!("room.c14_dockmaster")];
    let at =
        |seen: &Value| ["workshop_name", "room_entry"].map(|key| seen["facility"][key].clone());
    assert_eq!(at(first), office);
    assert_eq!(first["berthed"], Value::Null, "{first}");
    assert_eq!(at(second), [Value::Null, Value::Null]);
    // The dear parts are the first row's alone.
    assert!(first["sections"].is_array() && first["quote"].is_object());
    for dear in [
        "sections",
        "components",
        "magazines",
        "quote",
        "can_order",
        "scrap",
    ] {
        assert!(second[dear].is_null(), "{dear}: {second}");
    }
    let (_, refused) = agree(&mut rig.tw, captain, ship);
    assert!(refused > 5, "{refused}");

    // ---- (2) In the bay, asked from the wrong room ----
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    assert_eq!(seen["right"]["kind"], "title");
    assert_eq!(seen["facility"]["class"], "carrier bay", "{seen}");
    assert_eq!(seen["can_berth"], false);
    assert_eq!(seen["stow_targets"], Value::Null, "she is stowed: {seen}");
    let mount = of(&seen["components"], "component", cannon.as_str());
    assert_eq!(mount["condition"], "jammed", "{mount}");
    assert_eq!(mount["rounds"], 0);
    assert!(mount["rounds_max"].as_i64() > Some(0), "{mount}");
    assert_eq!(mount["part"]["good"], "tacsim.part.weapon.cannon_105");
    assert!(mount["part"]["price_minor"].as_i64() > Some(0), "{mount}");
    // A part that is gone is a workshop's to replace.
    let replace = of(&seen["quote"]["jobs"], "target", gun.as_str());
    assert_eq!(replace["job"]["kind"], "replace");
    assert_eq!(replace["can_order"], false);

    // ---- (3) Berthed ----
    put(&mut rig, captain, workshop, false);
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    assert_eq!(seen["can_order"], false, "she is not in this room: {seen}");
    let berth = offered(&mut rig.tw, captain, escort, "berth");
    let said = run(&mut rig.tw, captain, &berth);
    assert!(said.contains("berthed in the workshop"), "{said}");
    // Back and forth again.
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    assert_eq!(at(&seen), office);
    assert_eq!(seen["stow_targets"][0]["hull_id"], ship.to_string());
    let stow = offered(&mut rig.tw, captain, escort, "stow");
    let said = run(&mut rig.tw, captain, &stow);
    assert!(said.contains("is stowed in the"), "{said}");
    let said = run(&mut rig.tw, captain, &berth);
    assert!(said.contains("berthed in the workshop"), "{said}");

    // Two loose guns in the hold, one of them worn.
    let good = "tacsim.part.weapon.mg_coax";
    let (sound, worn) = (LotId(9_801), LotId(9_802));
    for (lot, condition) in [
        (sound, ComponentCondition::Intact),
        (worn, ComponentCondition::Damaged),
    ] {
        let clean = ProvenanceLegalityStatus::CleanTitle;
        seed_part(&mut rig, hold, good, lot, condition, clean);
    }
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    let quote = &seen["quote"];
    let replace = of(&quote["jobs"], "target", gun.as_str());
    assert_eq!(replace["fits"]["total"], 2, "{replace}");
    for (lot, condition) in [(sound, "intact"), (worn, "damaged")] {
        let fit = of(
            &replace["fits"]["rows"],
            "selector",
            &format!("{gun} {lot}"),
        );
        assert_eq!(fit["can_fit"], true, "{fit}");
        assert_eq!(fit["condition"], condition, "{fit}");
        assert_eq!(fit["duration_ic_secs"], replace["duration_ic_secs"]);
    }
    // The armor draws on a hold that carries no alloys, and says how much of what.
    let armor = quote["jobs"].as_array().expect("the jobs").iter();
    let armor: Vec<&Value> = armor.filter(|job| job["job"]["kind"] == "armor").collect();
    assert!(!armor.is_empty(), "{quote}");
    for job in &armor {
        let why = job["order_blocked_text"].as_str().expect("a refusal");
        assert!(why.contains("from the carrier's hold"), "{why}");
        assert_eq!(job["part_minor"], 0, "{job}");
    }
    let alloys = of(&quote["draws"], "good", "structural_alloys");
    assert_eq!(alloys["source"], "hold");
    assert!(quote["bale_after"].is_object() && quote["berth_cost_minor"].is_i64());
    // `+bay` prints the same work for all of it.
    let told = run(&mut rig.tw, captain, &format!("+bay {escort}"));
    let line = told
        .lines()
        .find(|line| line.trim_start().starts_with("all "));
    let fee = quote["total"]["fee_text"].as_str().expect("a fee");
    assert!(line.is_some_and(|line| line.contains(fee)), "{fee}: {told}");

    let frame = bay(&mut rig, captain, json!({ "hull_id": escort.to_string() }));
    let shown = [
        "/bay/rows/0/quote/jobs",
        "/bay/rows/0/quote/draws",
        "/bay/rows/0/quote/total/fee_text",
        "/bay/rows/0/components/0/part",
        "/bay/rows/0/stow_targets",
        "/bay/rows/0/scrap/credit_text",
    ];
    crate::port_sample::hold_sample("port_industry_workshop.json", &frame, &shown)
        .expect("the sample");
    let parts = frame["bay"]["rows"][0]["components"].as_array();
    assert!(
        parts.expect("her parts").iter().any(|part| {
            part["strip_blocked_text"]
                == "The machine_gun is destroyed: there is nothing left to take off."
        }),
        "{frame}"
    );

    // ---- (4) Two jobs on one mount, ordered apart ----
    let on_the_cannon: Vec<&str> = quote["jobs"]
        .as_array()
        .expect("the jobs")
        .iter()
        .filter(|job| job["target"] == cannon.as_str())
        .filter_map(|job| job["selector"].as_str())
        .collect();
    let unjam = format!("unjam:{cannon}");
    assert_eq!(on_the_cannon, [unjam.clone(), format!("rearm:{cannon}")]);
    let line = format!("+bay/order {escort}={unjam}");
    let said = run(&mut rig.tw, captain, &line);
    assert!(said.contains("taken in the workshop"), "{said}");
    let order = record(&rig, escort).order.expect("the order");
    let ordered: Vec<String> = order.jobs.iter().map(|job| job.job.selector()).collect();
    assert_eq!(ordered, [unjam]);

    // B-528: the last order stays, open or not, and says which.
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    assert_eq!(seen["last_order"]["status"], "open");
    let held = tacsim::port::bay_work::HELD_OPEN;
    assert_eq!(seen["order_blocked_text"], held);
    assert_eq!(seen["scrap"]["scrap_blocked_text"], held);
    assert_eq!(seen["scrap"]["credit_minor"], Value::Null, "{seen}");

    // One who only stands by her reads what `+bay` prints of her, and no gate at all.
    let bystander = rig.tw.spawn_player("Bystander");
    put(&mut rig, bystander, workshop, false);
    let beside = row(&mut rig.tw, bystander, escort);
    assert!(offers(&beside).is_empty(), "{beside}");
    for told in ["condition", "needs_repair", "sections"] {
        assert_eq!(beside[told], seen[told], "{told}");
        assert!(!beside[told].is_null(), "{told}");
    }
    let mount = of(&beside["components"], "component", cannon.as_str());
    assert_eq!(mount["condition"], "jammed");
    assert_eq!(mount["rounds"], 0);
    for kept in ["part", "can_strip", "strip_blocked_text"] {
        assert!(mount[kept].is_null(), "{kept}: {mount}");
    }
    for kept in [
        "right",
        "quote",
        "facility",
        "magazines",
        "scrap",
        "stow_targets",
    ] {
        assert!(beside[kept].is_null(), "{kept}: {beside}");
    }
    // R1-02-01: the command tells them the same, and no price, no hold and no bale.
    let look = format!("+bay #{}", escort.0);
    let own = run(&mut rig.tw, captain, &look);
    let told = run(&mut rig.tw, bystander, &look);
    for shown in ["Condition:", cannon.as_str(), "jammed"] {
        assert!(told.contains(shown), "{shown}: {told}");
    }
    for kept in [
        "stands in a",
        "floor",
        "  all ",
        "carrier's hold",
        "Her bale",
    ] {
        assert!(own.contains(kept), "{kept}: {own}");
        assert!(!told.contains(kept), "{kept}: {told}");
    }
    // A hull that they cannot see in the room is not told to them, by her number or by her name.
    let flags = |rig: &mut Rig, dark: bool| {
        let hull = rig.tw.world_mut().get_mut(escort).expect("the escort");
        hull.flags.set(mush_core::Flags::DARK, dark);
    };
    let name = rig.tw.world().get(escort).expect("her").name.to_string();
    flags(&mut rig, true);
    let named = json!({ "hull_id": escort.to_string() });
    let hidden = bay(&mut rig, bystander, named);
    assert_eq!(hidden["bay"]["total"], 0, "{hidden}");
    for word in [format!("#{}", escort.0), name] {
        let said = run(&mut rig.tw, bystander, &format!("+bay {word}"));
        assert!(said.contains(tacsim::port::bay_work::NO_RIGHT), "{said}");
        assert!(!said.contains("Condition:"), "{said}");
    }
    // Nor does an act tell of her: she has an order open. It answers as for a number that is no hull.
    let acts = [
        "order #{}=all",
        "fit #{}=gun part",
        "strip #{}=gun",
        "scrap #{}",
        "return #{}",
        "cancel #{}",
        "berth #{}",
        "stow #{}",
    ];
    for act in acts {
        for id in [escort.0, u32::MAX] {
            let line = format!("+bay/{}", act.replace("{}", &id.to_string()));
            let said = run(&mut rig.tw, bystander, &line);
            assert!(
                said.contains(tacsim::port::bay_work::NO_RIGHT),
                "{line}: {said}"
            );
        }
    }
    assert_eq!(row(&mut rig.tw, captain, escort)["right"]["kind"], "title");
    assert_eq!(run(&mut rig.tw, captain, &look), own);
    // The one who booked the order may cancel it, also when the hull is another's by now.
    let cancel = offered(&mut rig.tw, captain, escort, "cancel");
    let give = |rig: &mut Rig, to: ObjId| {
        let _ = run(
            &mut rig.tw,
            GOD,
            &format!("@asset/transfer {escort}=#{}", to.0),
        );
    };
    give(&mut rig, bystander);
    let said = run(&mut rig.tw, captain, &look);
    assert!(said.contains(tacsim::port::bay_work::NO_RIGHT), "{said}");
    let _ = run(&mut rig.tw, captain, &cancel);
    give(&mut rig, captain);
    flags(&mut rig, false);
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    assert_eq!(seen["last_order"]["status"], "canceled");
    assert_eq!(seen["can_cancel"], false);
    assert_eq!(seen["can_order"], true, "{seen}");

    // ---- (5) A part from the hold, and one into it ----
    let fit = format!("+bay/fit {escort}={gun} {sound}");
    let said = run(&mut rig.tw, captain, &fit);
    assert!(said.contains("taken in the workshop"), "{said}");
    // Its hold on the lot is still settling, so not even a cancel is taken.
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    let settling = tacsim::port::bay_work::SETTLING;
    assert_eq!(seen["cancel_blocked_text"], settling, "{seen}");
    let due = record(&rig, escort).order.expect("the order").due_ic;
    for later in [60, 600, 1_200] {
        let _ = to_ic(&mut rig, due + later);
    }
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    assert_eq!(seen["last_order"]["status"], "done", "{seen}");
    let mount = of(&seen["components"], "component", gun.as_str());
    assert_eq!(mount["can_strip"], true, "{mount}");
    let strip = format!("+bay/strip {escort}={gun}");
    let said = run(&mut rig.tw, captain, &strip);
    assert!(said.contains("goes to the carrier's hold"), "{said}");
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    assert_eq!(seen["order_blocked_text"], settling, "{seen}");
    for _ in 0..6 {
        let (_, queued) = fire(&mut rig);
        land_quietly(&mut rig, &queued);
    }

    // ---- (6) A repair opens her bale, and what is left of it goes back for the money shown ----
    seed_hold(&mut rig, &dray, "structural_alloys", 9, 9_811);
    seed_hold(&mut rig, &dray, "industrial_parts", 9, 9_812);
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    assert_eq!(seen["bale_return"]["can_return"], false, "{seen}");
    let said = run(&mut rig.tw, captain, &format!("+bay/order {escort}=armor"));
    assert!(said.contains("taken in the workshop"), "{said}");
    let due = record(&rig, escort).order.expect("the order").due_ic;
    for later in [60, 600] {
        let _ = to_ic(&mut rig, due + later);
    }
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    assert!(seen["bale"]["alloys_kg"].as_i64() > Some(0), "{seen}");
    let credit = seen["bale_return"]["credit_text"].as_str().expect("money");
    let give_back = offered(&mut rig.tw, captain, escort, "return");
    let said = settled(&mut rig, captain, &give_back, escort);
    assert!(said.contains(credit), "{credit}: {said}");
    crate::in8_mass_scrap::sold_out(&mut rig, escort, captain);

    // ---- (7) Broken up, for the money shown ----
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    let credit = seen["scrap"]["credit_text"].as_str().expect("money");
    let break_up = offered(&mut rig.tw, captain, escort, "scrap");
    let said = settled(&mut rig, captain, &break_up, escort);
    assert!(said.contains(credit), "{credit}: {said}");
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    assert!(refusals(&seen).contains(&"That hull has been scrapped.".to_owned()));

    // ---- (8) A title holder who cannot pay ----
    put(
        &mut rig,
        heavy,
        ObjId(dray.rooms[&crate::driving_rig::cid("bay")]),
        true,
    );
    let berth = offered(&mut rig.tw, captain, heavy, "berth");
    let _ = run(&mut rig.tw, captain, &berth);
    let u = unit(&rig, heavy);
    let jams: Vec<UnitMutationOp> = u
        .components()
        .map(|(id, _)| in_condition(id, ComponentCondition::Jammed))
        .collect();
    damage(&mut rig, heavy, jams);
    let poor = pilot(&mut rig, "Poor", 2);
    title_to(&mut rig, heavy, poor);
    put(&mut rig, poor, workshop, false);
    for why in ["You hold no credit account", "You cannot cover the fee of"] {
        let (seen, _) = agree(&mut rig.tw, poor, heavy);
        assert_eq!(seen["can_order"], true, "{seen}");
        let refusals = refusals(&seen);
        assert!(
            refusals.iter().any(|line| line.contains(why)),
            "{refusals:?}"
        );
        // Staff open an account for them, with nothing in it.
        let open = format!("@account/open {poor}={}", tacsim::CREDIT);
        let _ = run(&mut rig.tw, GOD, &open);
    }
}

/// **What lies in a hold, and which carrier a hull came off, are told to those whom they serve.** That
/// is one who may order there, on a berth that still stands. The new holder of a hull that was sold in
/// the workshop is told of neither, nor of the place where the seller had her worked on. The seller,
/// whose order was her last, is told of that order alone, and all that they may do is to cancel it.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_hold_is_told_to_those_whom_it_serves() {
    let mut rig = stocked();
    let (captain, dray, escort, _) = two_titled_hulls(&mut rig);
    let hold = hold_vault_of(&rig.tw, &dray);
    let [workshop, exchange] = ["room.c14_dockmaster", "room.c07_exchange"]
        .map(|at| station_room(&rig.tw, "ceres_port", at));
    let u = unit(&rig, escort);
    let [cannon, gun] = ["cannon", "machine_gun"].map(|local| part(&u, local));
    let shot_up = vec![
        in_condition(&cannon, ComponentCondition::Jammed),
        in_condition(&gun, ComponentCondition::Destroyed),
    ];
    damage(&mut rig, escort, shot_up);
    put(&mut rig, captain, workshop, false);
    let said = run(&mut rig.tw, captain, &format!("+bay/berth {escort}"));
    assert!(said.contains("berthed in the workshop"), "{said}");
    // More loose parts of another kind lie before the one that fits than a move takes.
    let (mg, cannon_good) = (
        "tacsim.part.weapon.mg_coax",
        "tacsim.part.weapon.cannon_105",
    );
    let most = u64::try_from(tacsim::port::works::MAX_MOVE_LOTS).expect("a count");
    let loose = LotId(9_801 + most);
    let others = (9_801..loose.0).map(|lot| (LotId(lot), cannon_good));
    for (lot, good) in others.chain([(loose, mg)]) {
        let clean = ProvenanceLegalityStatus::CleanTitle;
        seed_part(&mut rig, hold, good, lot, ComponentCondition::Intact, clean);
    }
    let fits = |row: &Value| of(&row["quote"]["jobs"], "target", gun.as_str())["fits"].clone();
    let by_good = |good: &str| format!("+bay/fit {escort}={gun} {good}");
    let came_off = |row: &Value| {
        let berthed = &row["berthed"];
        assert_eq!(berthed["workshop_id"], workshop.to_string(), "{row}");
        [&berthed["carrier_id"], &berthed["bay_room_id"]].map(Clone::clone)
    };

    // From another room nothing can be fitted, and nothing is said of the hold.
    put(&mut rig, captain, exchange, false);
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    assert_eq!(fits(&seen), Value::Null, "{seen}");
    let said = run(&mut rig.tw, captain, &by_good("structural_alloys"));
    assert_eq!(seen["order_blocked_text"], said.trim(), "{seen}");

    put(&mut rig, captain, workshop, false);
    let (seen, _) = agree(&mut rig.tw, captain, escort);
    let found = fits(&seen);
    assert_eq!(
        (&found["total"], &found["truncated"]),
        (&json!(1), &json!(false))
    );
    assert_eq!(found["rows"][0]["selector"], format!("{gun} {loose}"));
    assert_eq!(
        seen["stow_targets"][0]["hull_id"],
        ObjId(dray.hull).to_string()
    );
    let home = [dray.hull, dray.rooms[&crate::driving_rig::cid("bay")]];
    assert_eq!(came_off(&seen), home.map(|id| json!(ObjId(id).to_string())));
    let said = run(&mut rig.tw, captain, &by_good(mg));
    assert!(said.contains("taken in the workshop"), "{said}");
    let settle = |rig: &mut Rig| {
        for _ in 0..6 {
            let (_, queued) = fire(rig);
            land_quietly(rig, &queued);
        }
    };
    settle(&mut rig);
    let cancel = offered(&mut rig.tw, captain, escort, "cancel");
    let _ = run(&mut rig.tw, captain, &cancel);
    settle(&mut rig);

    let buyer = rig.tw.spawn_player("Buyer");
    title_to(&mut rig, escort, buyer);
    put(&mut rig, buyer, workshop, false);
    let (seen, _) = agree(&mut rig.tw, buyer, escort);
    assert_eq!(seen["can_order"], true, "{seen}");
    assert_eq!(fits(&seen), Value::Null, "{seen}");
    assert_eq!(seen["stow_targets"], json!([]), "{seen}");
    assert_eq!(came_off(&seen), [Value::Null, Value::Null]);
    let last = &seen["last_order"];
    assert_eq!(last["facility_class"], "workshop", "{last}");
    assert_eq!(last["facility_id"], Value::Null, "{last}");
    for good in [mg, "structural_alloys"] {
        let said = run(&mut rig.tw, buyer, &by_good(good));
        assert!(
            said.contains("carrier is not yours to use"),
            "{good}: {said}"
        );
    }

    let beside = row(&mut rig.tw, captain, escort);
    assert!(beside["last_order"]["jobs"].is_array(), "{beside}");
    assert_eq!(beside["last_order"]["facility_id"], workshop.to_string());
    let acts = offers(&beside).into_iter().map(|offer| offer.command);
    assert_eq!(acts.collect::<Vec<_>>(), [cancel]);
    for kept in ["right", "quote", "facility", "magazines", "stow_targets"] {
        assert!(beside[kept].is_null(), "{kept}: {beside}");
    }
}

/// **A change of a hull in the bay is told to those who read her row** (doc 53c §4): her title
/// holder wherever they are, one who stands by her when what `+bay` tells them is new, and one whose
/// room a berthing or a stow takes her out of. Nobody else is told, not even staff or somebody who had a right over her once, and nothing is told of what
/// was refused.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_change_in_the_bay_is_told_to_those_who_read_it() {
    let mut rig = stocked();
    let (captain, dray, escort, _) = two_titled_hulls(&mut rig);
    let bay = ObjId(dray.rooms[&crate::driving_rig::cid("bay")]);
    let workshop = station_room(&rig.tw, "ceres_port", "room.c14_dockmaster");
    let u = unit(&rig, escort);
    let jam = in_condition(&part(&u, "cannon"), ComponentCondition::Jammed);
    damage(&mut rig, escort, vec![jam]);
    let bystander = rig.tw.spawn_player("Bystander");
    let elsewhere = rig.tw.spawn_player("Elsewhere");
    let aboard = rig.tw.spawn_player("Aboard");
    for who in [captain, bystander] {
        put(&mut rig, who, workshop, false);
    }
    put(&mut rig, aboard, bay, true);
    // Everybody who is on gets a first frame, and then nobody one without a change.
    assert!(hints(&mut rig.tw).contains_key(&elsewhere));
    assert_eq!(hints(&mut rig.tw), BTreeMap::new());

    // She comes into the one room and leaves the other, whichever way she goes.
    for (turn, act) in (1..).zip(["berth", "stow", "berth"]) {
        let said = run(&mut rig.tw, captain, &format!("+bay/{act} {escort}"));
        let told = [captain, bystander, aboard].map(|who| (who, turn));
        assert_eq!(hints(&mut rig.tw), told.into(), "{act}: {said}");
    }
    let refused = run(
        &mut rig.tw,
        bystander,
        &format!("+bay/order {escort}=unjam"),
    );
    assert!(refused.contains("no right"), "{refused}");
    assert_eq!(hints(&mut rig.tw), BTreeMap::new());
    let said = run(&mut rig.tw, captain, &format!("+bay/order {escort}=unjam"));
    assert!(said.contains("taken"), "{said}");
    assert_eq!(hints(&mut rig.tw), [(captain, 4), (bystander, 4)].into());
    // What her record says of a claim is on no line of `+bay`.
    staff_hand(&mut rig, |ctx| {
        tacsim::port::bay_work::strip::list_under_claim(ctx, escort, LotId(1), 7).expect("listed");
    });
    assert_eq!(hints(&mut rig.tw), [(captain, 5)].into());
    // The holder is told wherever they are, and one who has left the room no more.
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    for who in [captain, bystander] {
        put(&mut rig, who, exchange, false);
    }
    let due = record(&rig, escort).order.expect("the order").due_ic;
    let _ = to_ic(&mut rig, due + 60);
    let _ = to_ic(&mut rig, due + 600);
    let told = hints(&mut rig.tw);
    assert_eq!(
        told.keys().copied().collect::<Vec<_>>(),
        [captain],
        "{told:?}"
    );
    let last = record(&rig, escort).order.expect("the order").status;
    assert_eq!(last, tacsim::port::bay_work::OrderStatus::Done);
    // Her last order is still the captain's, and she is not.
    title_to(&mut rig, escort, elsewhere);
    let _ = hints(&mut rig.tw);
    staff_hand(&mut rig, |ctx| {
        tacsim::port::bay_work::strip::list_under_claim(ctx, escort, LotId(2), 7).expect("listed");
    });
    assert_eq!(hints(&mut rig.tw), [(elsewhere, 1)].into());
}
