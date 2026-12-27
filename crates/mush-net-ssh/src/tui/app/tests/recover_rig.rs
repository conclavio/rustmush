//! The recover command names the rig that is out, and not always rig 1 (53a B-469). The twins are
//! `recoverRig.test.ts` and `TacSimRecoverRigTests`.
#![cfg(test)]

use super::super::super::quests::{QuestsSnapshot, parse_frame, recover_rig_command};
use super::*;

fn mined() -> QuestsSnapshot {
    parse_frame(&serde_json::json!({ "active": [{
        "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
        "title": "Mine",
        "checkpoints": [
            { "id": "scan_landing_site", "title": "Scan", "checked": true, "live_ready": true },
            { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true }
        ]
    }]}))
}

fn tell(snap: &mut QuestsSnapshot, slot: u8, state: &str) {
    let data = serde_json::json!({ "rig": { "slot": slot, "state": state } });
    snap.observe_ship(|it| it.observe_rig_status(&data));
}

#[test]
fn it_follows_the_rigs_as_they_go_out_and_come_home() {
    let mut snap = mined();
    assert_eq!(snap.recover_command(), "+tv/1 recover go");
    tell(&mut snap, 3, "parked");
    tell(&mut snap, 2, "out");
    assert_eq!(snap.recover_command(), "+tv/2 recover go");
    let mining = snap.surface_mining_status(None).expect("the mining step");
    assert!(mining.recover_rig);
    assert!(mining.prep_hint_line().contains("+tv/2 recover go"));
    tell(&mut snap, 1, "parked");
    let parked = "a parked rig cannot drive home";
    assert_eq!(snap.recover_command(), "+tv/2 recover go", "{parked}");
    tell(&mut snap, 1, "out");
    assert_eq!(snap.recover_command(), "+tv/1 recover go");
    tell(&mut snap, 1, "bay");
    tell(&mut snap, 2, "bay");
    assert_eq!(snap.active[0].rig_out, Some(3));
    tell(&mut snap, 3, "bay");
    assert_eq!(snap.active[0].rig_out, None);
    for slot in 1..=4 {
        let command = format!("+tv/{slot} recover go");
        assert_eq!(recover_rig_command(Some(slot)), command);
    }
}

#[test]
fn it_comes_before_a_step_that_is_verified_away_from_the_person_who_takes_the_quest_in() {
    for (here, recover) in [(false, true), (true, false)] {
        let mut snap = mined();
        snap.active[0].checkpoints[1].checked = false;
        snap.active[0].can_check_now = true;
        snap.active[0].turn_in_here = here;
        tell(&mut snap, 2, "out");
        let mining = snap.surface_mining_status(None).expect("the mining step");
        assert_eq!(mining.recover_rig, recover, "beside them: {here}");
        // With the rig home, the step can be verified.
        tell(&mut snap, 2, "bay");
        let mining = snap.surface_mining_status(None).expect("the mining step");
        assert!(!mining.recover_rig);
    }
}

#[test]
fn aboard_the_ship_the_action_bar_brings_that_rig_home() {
    let mut app = app();
    app.apply_event(&OutputEvent::Panel {
        feed: SmolStr::new_static(PORT_TRADE_FEED),
        kind: PanelFrameKind::Keyframe,
        data: serde_json::json!({ "enabled": true, "venue": "ceres", "ship": {
            "hull_id": "#99", "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
        }}),
    });
    app.quests_snap = mined();
    tell(&mut app.quests_snap, 2, "out");
    app.apply_event(&OutputEvent::Room(RoomView {
        id: "#10".into(),
        name: "Vehicle Bay".into(),
        desc: RichText::plain("The bay."),
        exits: vec![],
        contents: vec![],
        zone: None,
        ambient: std::collections::BTreeMap::from([(
            "tacsim".into(),
            serde_json::json!({ "mode": "interior", "unit": "dray", "room": "bay", "docked": false, "rigs": [{ "slot": 2, "state": "out" }] }),
        )]),
    }));
    app.switch_screen(1, &mut InputResult::default());
    let bar = app
        .context_action_bar()
        .expect("the bar of the ship's deck");
    assert_eq!(bar.context, ActionBarContext::ShipDeck);
    let sends: Vec<_> = bar.slots.iter().map(|slot| slot.command.clone()).collect();
    let recover = ActionSlotCommand::Prefill("+tv/2 recover go".into());
    assert!(sends.contains(&recover), "{sends:?}");
}
