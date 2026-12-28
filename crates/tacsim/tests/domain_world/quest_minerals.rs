//! **The two favors that ask for a mineral of the lode test** (PT13): staff apply them with the trial and
//! retire them with it. That the ground has what they ask for, and that its sale counts, is a story of
//! `domain_economy/mining_lode.rs`.

use super::onboarding_quests::{giver, pump, visit};
use super::quest_followups::{accept, amend, enrolled, offer, progress, step};
use super::quest_milling::take_shipped;
use super::*;
use serde_json::{Value, json};
use support::mark_over;
use tacsim::quest::packs::AHUNA_MINERALS_PACK;

const SALT: &str = "tacsim.quests.ahuna_minerals/quest.dov_smelling_salt";
const PHOSPHATE: &str = "tacsim.quests.ahuna_minerals/quest.ma_bone_phosphate";

/// Whether `npc` offers `quest` to `who`, and whether the mark over them is that quest's.
fn offered(rig: &mut Rig, who: ObjId, npc: ObjId, quest: &str) -> (bool, bool) {
    visit(rig, who, npc);
    pump(rig);
    let mark = mark_over(&mut rig.tw, who, npc).unwrap_or(Value::Null);
    let is_marked = mark["quest_key"] == quest;
    if is_marked {
        assert_eq!(mark["marker"], "available", "{mark}");
    }
    (
        offer(rig, who, npc, quest).contains("+quest/accept "),
        is_marked,
    )
}

/// **Nobody is asked before staff apply the pack, nor before they have done the mining step.** Then both
/// people ask. When staff retire the pack nobody new is asked, and whoever accepted a favor finishes it.
#[test]
fn the_favors_for_minerals_come_and_go_with_the_trial() {
    let trial = stocked_on(Roster { lode: true }, true, Packs::Shipped);
    let (mut rig, miner, hull) =
        super::tour_fit_out::the_mining_step(trial, "+tv/1 mine carbon 1 go");
    let newcomer = pilot(&mut rig, "Newcomer", 867);
    let dov = giver(&rig.tw, "quest.dov_milling");
    let ma = giver(&rig.tw, "quest.ma_connections");
    for (npc, quest) in [(dov, SALT), (ma, PHOSPHATE)] {
        assert_eq!(offered(&mut rig, miner, npc, quest), (false, false));
    }

    take_shipped(&mut rig, AHUNA_MINERALS_PACK, (2, 0, 0));
    rig = reboot(rig, &[miner, newcomer]);
    for (npc, quest) in [(dov, SALT), (ma, PHOSPHATE)] {
        assert_eq!(offered(&mut rig, newcomer, npc, quest), (false, false));
        assert!(offered(&mut rig, miner, npc, quest).0, "{quest}");
    }
    // Dov has nothing else for this pilot, who has not finished the tour.
    assert_eq!(offered(&mut rig, miner, dov, SALT), (true, true));
    accept(&mut rig, miner, dov, SALT);

    let line = format!("@atlas/pack retire {AHUNA_MINERALS_PACK} the trial is off");
    let retired = run(&mut rig.tw, GOD, &line);
    assert_eq!(
        offered(&mut rig, miner, ma, PHOSPHATE),
        (false, false),
        "{retired}"
    );

    let hold = crate::voyage::hold_vault(&rig.tw, &hull);
    seed_pool(&mut rig, hold, "smelling_salt_ore", 5, LotId(98_670));
    let bids = port_map(&rig.tw, "ceres_port").vendors.into_values();
    let mut bids = bids.flat_map(|vendor| vendor.bids);
    let (_, bid) = bids
        .find(|(good, _)| good.as_str() == "smelling_salt_ore")
        .unwrap();
    visit(&mut rig, miner, dov);
    let line = format!("+market/sell {}=5", bid.listing);
    let (out, queued) = command(&mut rig, miner, &line);
    assert_eq!(queued.len(), 1, "{out}");
    land_all(&mut rig, &queued);
    for _ in 0..12 {
        let next = ic_now(&rig.tw) + 61;
        let (_, queued) = advance_to(&mut rig, next);
        land_quietly(&mut rig, &queued);
    }
    let frame = support::pull_feed(&mut rig.tw, miner, "tacsim.quests", json!({}));
    let quests = frame["active"].as_array().unwrap();
    let quest = quests.iter().find(|quest| quest["key"] == SALT).unwrap();
    assert_eq!(quest["checkpoints"][0]["progress"]["have"], 5, "{quest}");
    step(&mut rig, miner, dov, SALT, "check");
    step(&mut rig, miner, dov, SALT, "finish");
    let row = progress(&mut rig, SALT, miner, None).unwrap();
    assert!(row["completed"].is_object());

    // The next trial: the same pack again.
    take_shipped(&mut rig, AHUNA_MINERALS_PACK, (2, 0, 0));
    assert!(offered(&mut rig, miner, ma, PHOSPHATE).0);
    assert!(!offered(&mut rig, miner, dov, SALT).0, "once is enough");
    no_refused_writes(&rig.tw);
}

/// **A favor of the trial stands behind what its giver has anyway.** The last step of the tour sends the
/// pilot to Dov for the milling: the mark over them and the first offer of the clients are that job.
#[test]
fn a_favor_for_the_trial_comes_after_the_other_offers_of_its_giver() {
    const MILLING: &str = "tacsim.quests.guided_onboarding/quest.dov_milling";
    const CONNECTIONS: &str = "tacsim.quests.first_steps/quest.ma_connections";
    const ENROLLED: &str = "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll";
    // Their first step stands for the whole tour, which the milling and both favors wait for.
    let (mut rig, actor, _, _) = enrolled("TourDone", 868, MILLING);
    take_shipped(&mut rig, AHUNA_MINERALS_PACK, (2, 0, 0));
    let dov = giver(&rig.tw, "quest.dov_milling");
    let ma = giver(&rig.tw, "quest.ma_connections");
    for (npc, favor, first, count) in [(dov, SALT, MILLING, 2), (ma, PHOSPHATE, CONNECTIONS, 4)] {
        amend(&mut rig, npc, favor, |terms| {
            terms["prerequisite"] = json!({"completed": {"quest": ENROLLED}});
        });
        visit(&mut rig, actor, npc);
        pump(&mut rig);
        let mark = mark_over(&mut rig.tw, actor, npc).expect("they have offers");
        assert_eq!(
            (&mark["marker"], &mark["quest_key"], &mark["count"]),
            (&json!("available"), &json!(first), &json!(count)),
            "{mark}"
        );
        let frame = support::pull_feed(&mut rig.tw, actor, "tacsim.quests", json!({}));
        let theirs: Vec<_> = frame["available"]
            .as_array()
            .unwrap()
            .iter()
            .filter(|quest| quest["giver_id"] == npc.to_string())
            .map(|quest| quest["key"].as_str().unwrap())
            .collect();
        assert_eq!(theirs.len(), count, "{theirs:?}");
        assert_eq!((theirs[0], theirs[count - 1]), (first, favor));
    }
    no_refused_writes(&rig.tw);
}
