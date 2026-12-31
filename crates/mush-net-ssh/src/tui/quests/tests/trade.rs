//! What a quest has the player buy and sell, by the steps that the server sends.

#![cfg(test)]

use serde_json::json;

use super::*;

#[test]
fn a_trade_knows_whether_its_quest_has_a_step_for_the_purchase() {
    let step = |id: &str, kind: &str, commodity: &str, checked: bool| {
        let objective = json!({ "kind": kind, "commodity": commodity, "quantity": 20 });
        json!({ "id": id, "title": id, "checked": checked, "objective": objective })
    };
    let trade = step("return_parts", "trade", "industrial_parts", false);
    let missing = |steps: Vec<Value>| {
        let quest = json!({ "key": "q", "title": "A Return Load", "checkpoints": steps });
        let needs = parse_frame(&json!({ "active": [quest] })).active_trade_needs(None);
        needs.last().expect("the trade").buy_step_missing
    };
    assert!(missing(vec![trade.clone()]));
    // The purchase of another good says nothing of this one.
    let other = step("buy_metals", "market_purchase", "metals", true);
    assert!(missing(vec![other, trade.clone()]));
    for checked in [false, true] {
        let buy = step("buy_parts", "market_purchase", "industrial_parts", checked);
        assert!(!missing(vec![buy, trade.clone()]), "{checked}");
    }
}

#[test]
fn active_trade_needs_extracts_both_step2_items_and_advances_hold_readiness() {
    let snap = parse_frame(&json!({
        "schema": 1,
        "active": [{
            "key": GUIDED_TOUR_KEYS[5],
            "title": "Stock the Locker and Tanks",
            "checkpoints": [
                {
                    "id": "buy_provisions",
                    "title": "Buy at least 10 provisions at Ceres Co-op Chandlery",
                    "instructions": "Buy 10 provisions.",
                    "checked": false,
                    "live_ready": false
                },
                {
                    "id": "buy_propellant",
                    "title": "Buy at least 5 tonnes of propellant at Ceres Exchange Hall",
                    "instructions": "Buy 5 propellant.",
                    "checked": false,
                    "live_ready": false
                }
            ]
        }]
    }));
    let needs = snap.active_trade_needs(None);
    assert_eq!(needs.len(), 2);
    assert_eq!(needs[0].commodity_slug, "provisions");
    assert_eq!(needs[1].commodity_slug, "propellant");

    let (line, ready) = QuestsSnapshot::hold_readiness_line_for(
        &snap.active[0],
        &QuestStowageTelemetry {
            cargo_kg: 0,
            propellant_kg: 0,
            provisions_days: 10,
            passages: Passages::hops(0, 10),
            cargo_lots: Vec::new(),
            ..Default::default()
        },
    )
    .expect("hold readiness");
    assert!(!ready);
    assert!(line.contains("[HOLD] PROPELLANT: 0/5 t"), "{line}");
    assert!(line.contains("PROVISIONS 10/10d OK"), "{line}");
}
