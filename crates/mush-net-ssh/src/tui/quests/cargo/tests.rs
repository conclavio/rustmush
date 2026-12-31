#![cfg(test)]

use serde_json::json;

use super::*;

fn step(kind: &str, over: Value) -> Value {
    let mut objective = json!({ "kind": kind, "commodity": "metals", "quantity": 60 });
    let ports = match kind {
        "trade" => json!({ "origin": "ceres", "destination": "stickney" }),
        "works_order" => json!({ "market": "ceres", "recipe": "structural_alloys", "runs": 4 }),
        _ => json!({ "market": "ceres" }),
    };
    for (key, value) in ports.as_object().into_iter().flatten() {
        objective[key] = value.clone();
    }
    let mut step = json!({ "id": kind, "title": kind, "objective": objective });
    for (key, value) in over.as_object().into_iter().flatten() {
        step[key] = value.clone();
    }
    step
}

fn counts(have: i64, pending: i64, stage: &str) -> Value {
    json!({ "progress": { "have": have, "need": 60, "pending": pending, "stage": stage } })
}

fn snapshot(quests: &[(&str, Vec<Value>)]) -> QuestsSnapshot {
    let active: Vec<_> = quests
        .iter()
        .map(|(title, steps)| json!({ "key": title, "title": title, "checkpoints": steps }))
        .collect();
    parse_frame(&json!({ "active": active }))
}

/// `metals stickney`, or `metal_ore works`.
fn wants(quests: &[(&str, Vec<Value>)]) -> Vec<String> {
    let said = |want: CargoWant| {
        let to = want.sold_at.unwrap_or_else(|| "works".to_owned());
        format!("{} {to}", want.good)
    };
    let wants = snapshot(quests).cargo_wants();
    wants.into_iter().map(said).collect()
}

/// The twin of `CargoOfTheQuests` in Unity.
#[test]
fn the_quests_want_what_their_open_steps_sell_or_put_into_the_works() {
    for (step, wanted) in [
        (step("trade", json!({})), vec!["metals stickney"]),
        (step("market_sale", json!({})), vec!["metals ceres"]),
        (step("market_purchase", json!({})), vec![]),
        // Nothing of the load is bought yet, so what is aboard is not the quest's.
        (step("trade", counts(0, 0, "buy")), vec![]),
        (step("trade", counts(0, 5, "buy")), vec!["metals stickney"]),
        // All of it is bought, and none is sold.
        (step("trade", counts(60, 0, "buy")), vec!["metals stickney"]),
        (
            step("trade", counts(20, 0, "sell")),
            vec!["metals stickney"],
        ),
        (step("trade", counts(50, 10, "sell")), vec![]),
        (step("market_sale", counts(60, 0, "")), vec![]),
        (step("trade", json!({ "checked": true })), vec![]),
        (step("trade", json!({ "live_ready": true })), vec![]),
        // An order that is booked can still lack goods.
        (step("works_order", counts(0, 60, "working")), vec![]),
    ] {
        assert_eq!(wants(&[("one", vec![step.clone()])]), wanted, "{step}");
    }
    for stage in [counts(0, 0, "order"), counts(0, 60, "supply")] {
        let wants = wants(&[("one", vec![step("works_order", stage)])]);
        assert!(wants.contains(&"metals works".to_owned()), "{wants:?}");
    }
    // Every quest counts, and not only the tracked one.
    let two = [
        ("one", vec![step("market_purchase", json!({}))]),
        ("two", vec![step("trade", json!({}))]),
    ];
    assert_eq!(wants(&two), ["metals stickney"]);
}

/// The twin of `IsForRun` in Unity.
#[test]
fn only_the_load_of_a_run_has_to_go_into_the_hold() {
    let buying = || step("trade", counts(0, 0, "buy"));
    let needs = |steps: Vec<Value>| -> Vec<_> {
        let needs = snapshot(&[("one", steps)]).active_trade_needs(None);
        needs
            .into_iter()
            .map(|need| (need.into_hold, need.buy_port, need.left_to_buy))
            .collect()
    };
    let port = "ceres".to_owned();
    assert_eq!(
        needs(vec![step("trade", counts(10, 5, "buy"))]),
        [(true, port.clone(), Some(45))]
    );
    // A purchase alone counts into a locker too, and one from which a run starts does not help the run there.
    let purchase = || step("market_purchase", counts(0, 0, ""));
    assert_eq!(needs(vec![purchase()]), [(false, port.clone(), Some(60))]);
    assert_eq!(
        needs(vec![purchase(), buying()]),
        [
            (true, port.clone(), Some(60)),
            (true, port.clone(), Some(60))
        ]
    );
    let mut elsewhere = buying();
    elsewhere["objective"]["origin"] = "luna".into();
    assert!(!needs(vec![purchase(), elsewhere])[0].0);
    let mut other = buying();
    other["objective"]["commodity"] = "volatiles".into();
    assert!(!needs(vec![purchase(), other])[0].0);
    // An older server counts nothing, and names no port of a run then.
    assert_eq!(
        needs(vec![step("trade", json!({}))]),
        [(false, String::new(), None)]
    );
    // What is sold is bought already.
    assert_eq!(
        needs(vec![step("trade", counts(20, 0, "sell"))]),
        [(false, String::new(), None)]
    );
}

#[test]
fn a_run_is_open_while_some_of_its_load_is_to_be_bought() {
    let runs = |steps| {
        let runs = snapshot(&[("Down the Corridor", steps)]).open_runs();
        runs.into_iter()
            .map(|run| format!("{}: {}", run.quest_title, run.good))
            .collect::<Vec<_>>()
    };
    let one = ["Down the Corridor: metals"];
    assert_eq!(runs(vec![step("trade", counts(0, 0, "buy"))]), one);
    for step in [
        step("trade", counts(50, 10, "buy")),
        step("trade", counts(60, 0, "sell")),
        step("market_purchase", counts(0, 0, "buy")),
    ] {
        assert_eq!(runs(vec![step]), [""; 0]);
    }
}

#[test]
fn a_run_without_its_ship_is_not_told_to_buy_cargo() {
    let snapshot = snapshot(&[("one", vec![step("trade", counts(0, 0, "buy"))])]);
    let label = |buys_go_to_locker| {
        let hold = QuestStowageTelemetry {
            buys_go_to_locker,
            ..Default::default()
        };
        let act =
            QuestsSnapshot::suggested_action_for_with_stowage(&snapshot.active[0], Some(&hold));
        act.map(|act| act.label)
    };
    assert_eq!(label(false).as_deref(), Some("Buy Cargo (+market/list)"));
    assert_eq!(label(true), None);
}
