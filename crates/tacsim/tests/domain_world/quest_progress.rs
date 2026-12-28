//! **How far a step of a quest is**, as the player's own client is told: what counts, what is on its way
//! and what to do next, and the other rooms where the step can be done.

use super::onboarding_quests::{giver, pump, visit};
use super::quest_followups::{accept, amend, progress, step};
use super::*;
use crate::works_rig::{ic_to, works, works_fire};
use serde_json::{Value, json};

const HULL: &str = "tacsim.quests.first_steps/quest.oduya_first_hull";

/// Ilse's first quest, which asks for `objective` instead, taken by a captain at Ceres.
fn asked_for(rig: &mut Rig, npc: ObjId, objective: &Value) {
    amend(rig, npc, HULL, |terms| {
        terms["checkpoints"][0]["objective"] = objective.clone();
    });
}

fn shown(rig: &mut Rig, actor: ObjId) -> Value {
    support::pull_feed(&mut rig.tw, actor, "tacsim.quests", json!({}))["active"][0]["checkpoints"]
        [0]
    .clone()
}

fn told(have: u64, need: u64, pending: u64, stage: Value) -> Value {
    json!({"have": have, "need": need, "pending": pending, "stage": stage})
}

/// The progress of the first step in each frame that the server sent `reader` when `submit` landed.
fn sent(rig: &mut Rig, submit: &AuthoritativeSubmit, reader: ObjId) -> Vec<Value> {
    land_announcing(rig, submit)
        .expect("the goods go")
        .into_iter()
        .filter_map(|(audience, event)| match event {
            OutputEvent::Panel { feed, data, .. }
                if feed == "tacsim.quests" && audience == Audience::Actor(reader) =>
            {
                Some(data["active"][0]["checkpoints"][0]["progress"].clone())
            }
            _ => None,
        })
        .collect()
}

/// **A sale that is agreed is on its way, and never nothing** (playtest of 2026-12-28): the player's
/// client is told when the goods go, and counts them when they are paid. A counter anywhere in the port
/// takes the goods, and only the player reads any of it.
#[test]
fn a_sale_is_on_its_way_until_it_is_paid() {
    let mut rig = stocked();
    let (actor, hull) = passengers::charter(&mut rig, "OreSeller", 871, "Slow Clerk");
    let ilse = giver(&rig.tw, "quest.oduya_first_hull");
    let sale =
        json!({"kind": "market_sale", "market": "ceres", "commodity": "metal_ore", "quantity": 20});
    asked_for(&mut rig, ilse, &sale);
    let hold = crate::voyage::hold_vault(&rig.tw, &hull);
    seed_pool(&mut rig, hold, "metal_ore", 30, LotId(98_710));
    accept(&mut rig, actor, ilse, HULL);
    let step = shown(&mut rig, actor);
    assert_eq!(step["progress"], told(0, 20, 0, Value::Null));

    let rooms: Vec<&str> = step["also_rooms"]
        .as_array()
        .unwrap()
        .iter()
        .map(|room| room.as_str().unwrap())
        .collect();
    let room = |local: &str| station_room(&rig.tw, "ceres_port", local);
    for local in ["room.c07_exchange", "room.c08_chandlery"] {
        assert!(rooms.contains(&room(local).to_string().as_str()), "{local}");
    }
    for local in [
        "room.c05_registry",
        "room.c10_slack_line",
        "room.c15_maintenance",
    ] {
        assert!(
            !rooms.contains(&room(local).to_string().as_str()),
            "{local}"
        );
    }

    let chandlery = room("room.c08_chandlery");
    teleport(&mut rig.tw, actor, chandlery);
    pump(&mut rig);
    let bids = &port_map(&rig.tw, "ceres_port").vendors[&cid("freeport_exchange")].bids;
    let bid = bids[&cid("metal_ore")].listing;
    for (tonnes, before) in [(12, 0), (8, 12)] {
        let line = format!("+market/sell {bid}={tonnes}");
        let (out, queued) = command(&mut rig, actor, &line);
        assert_eq!(queued.len(), 1, "sold at the Chandlery: {out}");
        let on_its_way = told(before, 20, tonnes, Value::Null);
        assert_eq!(shown(&mut rig, actor)["progress"], on_its_way);
        assert_eq!(
            sent(&mut rig, &queued[0], actor),
            [on_its_way],
            "with the goods"
        );
        for _ in 0..12 {
            if shown(&mut rig, actor)["progress"]["pending"] == 0 {
                break;
            }
            let next = ic_now(&rig.tw) + 61;
            let (_, queued) = advance_to(&mut rig, next);
            land_quietly(&mut rig, &queued);
        }
        let paid = shown(&mut rig, actor);
        assert_eq!(paid["progress"], told(before + tonnes, 20, 0, Value::Null));
        assert_eq!(paid["live_ready"], before + tonnes == 20);
    }

    // More than was asked, and a player who has nothing to do with it.
    let (_, queued) = command(&mut rig, actor, &format!("+market/sell {bid}=5"));
    assert_eq!(
        shown(&mut rig, actor)["progress"],
        told(20, 20, 0, Value::Null)
    );
    land_quietly(&mut rig, &queued);
    let other = pilot(&mut rig, "Bystander", 872);
    let theirs = support::pull_feed(&mut rig.tw, other, "tacsim.quests", json!({}));
    assert_eq!(theirs["active"], json!([]));
}

/// The number of the order that `said` books.
fn booked(said: &str) -> u64 {
    said.split("Order ")
        .nth(1)
        .and_then(|rest| rest.split(' ').next())
        .and_then(|number| number.parse().ok())
        .unwrap_or_else(|| panic!("{said}"))
}

/// **Runs at a works count when the player ordered them for themselves after the quest and collected
/// them.** Orders add up. One from before the quest, a canceled one and one for an organization count for
/// nothing. The step says what the player can do next, and the record names each order once.
#[test]
fn runs_at_a_works_count_once_they_are_collected() {
    let mut rig = stocked();
    let (actor, hull) = passengers::charter(&mut rig, "MillHand", 873, "Patient Ox");
    let ilse = giver(&rig.tw, "quest.oduya_first_hull");
    let milling = json!({"kind": "works_order", "market": "ceres", "recipe": "metals", "runs": 5});
    asked_for(&mut rig, ilse, &milling);
    let hold = crate::voyage::hold_vault(&rig.tw, &hull);
    seed_pool(&mut rig, hold, "metal_ore", 100, LotId(98_730));
    let chandlery = station_room(&rig.tw, "ceres_port", "room.c08_chandlery");
    teleport(&mut rig.tw, actor, chandlery);
    let order = |rig: &mut Rig, runs: u64| {
        booked(&works(
            rig,
            actor,
            &format!("+works/order metals {runs}"),
            2,
        ))
    };
    let deliver = |rig: &mut Rig, order: u64| {
        let out = works(rig, actor, &format!("+works/deliver {order}=all"), 3);
        assert!(out.contains("into order"), "{out}");
    };

    let early = order(&mut rig, 5);
    accept(&mut rig, actor, ilse, HULL);
    let asked = shown(&mut rig, actor);
    assert_eq!(asked["objective"], milling);
    assert_eq!(asked["progress"], told(0, 5, 0, json!("order")));
    assert!(asked["also_rooms"].as_array().unwrap().len() > 3);
    let said = command(&mut rig, actor, &format!("+quest/check #{}={HULL}", ilse.0)).0;
    let wanted =
        "Have 5 runs of metals made at the works of Ceres Freeport after accepting this quest";
    assert!(said.contains(wanted), "{said}");

    teleport(&mut rig.tw, actor, chandlery);
    let first = order(&mut rig, 2);
    assert_eq!(
        shown(&mut rig, actor)["progress"],
        told(0, 5, 2, json!("supply"))
    );
    deliver(&mut rig, first);
    assert_eq!(
        shown(&mut rig, actor)["progress"],
        told(0, 5, 2, json!("order")),
        "three runs are still to be ordered while two are made"
    );
    let off = order(&mut rig, 3);
    assert_eq!(shown(&mut rig, actor)["progress"]["pending"], 5);
    let out = works(&mut rig, actor, &format!("+works/cancel {off}"), 3);
    assert!(out.contains("canceled"), "{out}");
    assert_eq!(shown(&mut rig, actor)["progress"]["pending"], 2);
    let second = order(&mut rig, 3);
    deliver(&mut rig, second);
    assert_eq!(
        shown(&mut rig, actor)["progress"],
        told(0, 5, 5, json!("working"))
    );
    deliver(&mut rig, early);

    let mut ready = false;
    for _ in 0..80 {
        let next = ic_now(&rig.tw) + 3_600;
        ic_to(&mut rig, next);
        for _ in 0..3 {
            let _ = works_fire(&mut rig);
        }
        let open = store(&rig.tw).works_contracts();
        ready = [early, first, second].iter().all(|id| {
            let order = open.iter().find(|order| order.id == *id).unwrap();
            order.delivered_ic.is_some() && order.owed.is_none()
        });
        if ready {
            break;
        }
    }
    assert!(ready, "the works makes all three");
    let collect = |rig: &mut Rig, order: u64| {
        let out = works(rig, actor, &format!("+works/collect {order}"), 2);
        assert!(out.contains("into your hold"), "{out}");
    };
    assert_eq!(
        shown(&mut rig, actor)["progress"],
        told(0, 5, 5, json!("collect"))
    );
    collect(&mut rig, early);
    assert_eq!(shown(&mut rig, actor)["progress"]["have"], 0);
    collect(&mut rig, first);
    assert_eq!(
        shown(&mut rig, actor)["progress"],
        told(2, 5, 3, json!("collect"))
    );
    collect(&mut rig, second);
    let done = shown(&mut rig, actor);
    assert_eq!(done["progress"], told(5, 5, 0, Value::Null));
    assert_eq!(done["live_ready"], true);

    // The same order, had it been for an organization of theirs.
    let mut own = Value::Null;
    let key = format!("tacsim:works:{first}");
    let theirs = serde_json::to_value(mush_org::PrincipalId::Organization(mush_org::OrgId(1)));
    rig = reboot_editing(rig, &key, &[actor], |order| {
        own = std::mem::replace(&mut order["beneficiary"], theirs.unwrap());
    });
    assert_eq!(shown(&mut rig, actor)["progress"]["have"], 3);
    rig = reboot_editing(rig, &key, &[actor], |order| order["beneficiary"] = own);
    pump(&mut rig);

    visit(&mut rig, actor, ilse);
    step(&mut rig, actor, ilse, HULL, "check");
    let row = progress(&mut rig, HULL, actor, None).unwrap();
    let proof = &row["checks"][0]["proof"];
    assert_eq!(proof["kind"], "works_order");
    let mut orders: Vec<u64> = proof["orders"]
        .as_array()
        .unwrap()
        .iter()
        .map(|order| order["order"].as_u64().unwrap())
        .collect();
    orders.sort_unstable();
    assert_eq!(orders, [first, second]);
    assert_eq!(
        row["checks"][0]["detail_text"],
        "You had 5 runs of metals made at the works of Ceres Freeport and collected them."
    );
    step(&mut rig, actor, ilse, HULL, "finish");
    no_refused_writes(&rig.tw);
}
