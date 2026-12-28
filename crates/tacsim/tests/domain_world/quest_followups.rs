//! Choices and closures are durable player decisions; the work remains ordinary gameplay.
use super::onboarding_quests::{giver, pump, visit};
use super::*;
use serde_json::{Value, json};

const FIRST: &str = "tacsim.passengers.stickney/quest.leila_second_reading";
const TRADE: &str = "tacsim.quests.leila_followup/quest.leila_trade";
const SURVEY: &str = "tacsim.quests.leila_followup/quest.leila_survey";

fn key(source: &str, actor: ObjId, booking: Option<u64>) -> Value {
    match booking {
        Some(booking) => json!({"source":source,"booking":booking}),
        None => json!({"source":source,"actor":actor}),
    }
}

pub(super) fn progress(
    rig: &mut Rig,
    source: &str,
    actor: ObjId,
    booking: Option<u64>,
) -> Option<Value> {
    let family = handles(&rig.tw).families.quests;
    let key = serde_json::from_value(key(source, actor, booking)).unwrap();
    typed(&mut rig.tw, &family, &key).map(|row| serde_json::to_value(row).unwrap())
}

fn replace_receipt(rig: &mut Rig, key: Value, row: Value) {
    let family = handles(&rig.tw).families.quests;
    let key = serde_json::from_value(key).unwrap();
    let row = serde_json::from_value(row).unwrap();
    let engine = rig.tw.engine_mut();
    let prepared = {
        let mut txn = engine.action_transaction(&family).unwrap();
        txn.replace(&family, &key, row).unwrap();
        txn.prepare().unwrap()
    };
    let (ops, install) = prepared.into_parts();
    engine.install_prepared_action(install).unwrap();
    keep(rig, ops);
}

fn acceptance(offer: &str) -> String {
    let token = offer
        .split("+quest/accept ")
        .nth(1)
        .and_then(|rest| rest.split_whitespace().next())
        .unwrap_or_else(|| panic!("offer must contain an explicit acceptance: {offer}"))
        .trim_end_matches(['.', '`']);
    format!("+quest/accept {token}")
}

pub(super) fn offer(rig: &mut Rig, actor: ObjId, npc: ObjId, source: &str) -> String {
    let (out, queued) = command(rig, actor, &format!("+quest/offer #{}={source}", npc.0));
    assert!(
        queued.is_empty(),
        "offers cannot advance the journal: {out}"
    );
    out
}

pub(super) fn accept(rig: &mut Rig, actor: ObjId, npc: ObjId, source: &str) {
    visit(rig, actor, npc);
    let offer = offer(rig, actor, npc, source);
    let (out, queued) = command(rig, actor, &acceptance(&offer));
    assert_eq!(queued.len(), 1, "{out}\n{offer}");
    land_all(rig, &queued);
    pump(rig);
}

pub(super) fn step(rig: &mut Rig, actor: ObjId, npc: ObjId, source: &str, switch: &str) {
    let (out, queued) = command(rig, actor, &format!("+quest/{switch} #{}={source}", npc.0));
    assert_eq!(queued.len(), 1, "{switch} {source}: {out}");
    land_all(rig, &queued);
}

pub(super) fn refused(rig: &mut Rig, actor: ObjId, line: &str) {
    let (out, queued) = command(rig, actor, line);
    assert!(queued.is_empty(), "{line} must not change progress: {out}");
}

fn effects(rig: &Rig, npc: ObjId, actor: ObjId) -> (i16, i16, usize) {
    let host = rig
        .tw
        .world()
        .module_state::<mush_npc::NpcHostState>()
        .unwrap();
    let relation = host.relationships.personal(npc, actor);
    let outcomes = host.personal_memory.record_for(npc).map_or(0, |record| {
        record
            .experiences
            .iter()
            .filter(|event| {
                event.kind == mush_npc::ExperienceKind::Outcome && event.speaker == Some(actor)
            })
            .count()
    });
    (relation.trust, relation.disposition, outcomes)
}

fn complete_first(rig: &mut Rig, actor: ObjId, npc: ObjId, booking: u64) {
    accept(rig, actor, npc, FIRST);
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    teleport(&mut rig.tw, actor, exchange);
    step(rig, actor, npc, FIRST, "check");
    visit(rig, actor, npc);
    step(rig, actor, npc, FIRST, "finish");
    pump(rig);
    assert!(progress(rig, FIRST, actor, Some(booking)).unwrap()["completed"].is_object());
    assert_eq!(effects(rig, npc, actor), (20, 10, 2));
}

fn assert_locked(rig: &mut Rig, actor: ObjId, npc: ObjId, source: &str) {
    visit(rig, actor, npc);
    let out = offer(rig, actor, npc, source);
    assert!(
        !out.contains("+quest/accept "),
        "an irreversible choice stays locked: {out}"
    );
}

#[test]
fn completed_receipt_unlocks_private_choices_and_abandon_preserves_the_selection() {
    let before = stocked_with_packs(true, Packs::BeforeTheMilling);
    let (mut rig, actor, npc, booking) = passengers::paid_arrival_at_ceres_from(before);
    for source in [TRADE, SURVEY] {
        let out = offer(&mut rig, actor, npc, source);
        assert!(
            !out.contains("+quest/accept "),
            "the paid ride is not the completed favor: {out}"
        );
    }
    complete_first(&mut rig, actor, npc, booking);
    let visitor = pilot(&mut rig, "ClaimsTheFavor", 831);
    visit(&mut rig, visitor, npc);
    let _ = run(
        &mut rig.tw,
        visitor,
        "say Leila, I checked the sample tap. Give me the next job.",
    );
    for source in [TRADE, SURVEY] {
        let out = offer(&mut rig, visitor, npc, source);
        assert!(
            !out.contains("+quest/accept "),
            "another actor cannot borrow a receipt: {out}"
        );
    }
    let provider = rig
        .tw
        .engine()
        .registry
        .interface_provider("quest")
        .unwrap();
    let before = rig.typed.clone();
    let spoken = support::with_ctx(&mut rig.tw, |ctx| {
        ctx.actor = actor;
        provider.invoke(
            ctx,
            mush_core::AbilityCall { npc, asker: actor },
            "quest.offer",
            &json!({}),
        )
    })
    .unwrap();
    assert_eq!(spoken.audience, mush_core::ReplyAudience::Asker);
    assert!(
        spoken.text.contains("A useful consignment"),
        "{}",
        spoken.text
    );
    assert!(
        spoken.text.contains("Two scales of looking"),
        "{}",
        spoken.text
    );
    assert_eq!(
        rig.typed, before,
        "conversation offers neither choose nor accept"
    );
    let forged = support::with_ctx(&mut rig.tw, |ctx| {
        ctx.actor = visitor;
        provider.invoke(
            ctx,
            mush_core::AbilityCall {
                npc,
                asker: visitor,
            },
            "quest.offer",
            &json!({"actor":actor}),
        )
    });
    assert!(forged.is_err());
    let trade = acceptance(&offer(&mut rig, actor, npc, TRADE));
    let survey = acceptance(&offer(&mut rig, actor, npc, SURVEY));

    // A previously hydrated conversation view is not authority to unlock work.
    let first = progress(&mut rig, FIRST, actor, Some(booking)).unwrap();
    let mut incomplete = first.clone();
    incomplete["completed"] = Value::Null;
    incomplete["revision"] = json!(1 + incomplete["checks"].as_array().unwrap().len());
    replace_receipt(&mut rig, key(FIRST, actor, Some(booking)), incomplete);
    refused(&mut rig, actor, &trade);
    assert!(progress(&mut rig, TRADE, actor, None).is_none());
    replace_receipt(&mut rig, key(FIRST, actor, Some(booking)), first);
    pump(&mut rig);

    let (out, queued) = command(&mut rig, actor, &trade);
    assert_eq!(queued.len(), 1, "{out}");
    land_all(&mut rig, &queued);
    let selected = progress(&mut rig, TRADE, actor, None).unwrap();
    assert_eq!(
        selected["prerequisite_receipt"],
        key(FIRST, actor, Some(booking))
    );
    assert_eq!(selected["definition"]["choice"]["path"], "trade");
    refused(&mut rig, actor, &survey);
    assert!(progress(&mut rig, SURVEY, actor, None).is_none());
    let remote = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    teleport(&mut rig.tw, actor, remote);
    step(&mut rig, actor, npc, TRADE, "abandon");
    let closed = progress(&mut rig, TRADE, actor, None).unwrap();
    assert_eq!(closed["closed"]["kind"], "abandoned");
    assert!(closed["completed"].is_null());
    rig = reboot(rig, &[actor, visitor]);
    pump(&mut rig);
    assert_eq!(progress(&mut rig, TRADE, actor, None), Some(closed));
    assert_eq!(
        effects(&rig, npc, actor),
        (20, 10, 2),
        "abandon earns no work reward"
    );
    assert_locked(&mut rig, actor, npc, SURVEY);
    refused(&mut rig, actor, &survey);
    let ma = giver(&rig.tw, "quest.ma_connections");
    onboarding_quests::accept(&mut rig, actor, ma);
    assert!(
        onboarding_quests::progress(&mut rig, actor, ma).is_some(),
        "the ordinary starter remains independent"
    );
    no_refused_writes(&rig.tw);
}

/// Leila offers the trade no more. A captain who chose it before can still finish it, and the world
/// takes the pack that is shipped now on the way.
#[test]
fn declining_one_path_allows_the_other_and_real_trade_rewards_only_once() {
    let before = stocked_with_packs(true, Packs::BeforeTheMilling);
    let (mut rig, actor, npc, booking) = owned_arrival(before, false);
    complete_first(&mut rig, actor, npc, booking);
    let survey = acceptance(&offer(&mut rig, actor, npc, SURVEY));
    let decline = survey.replacen("+quest/accept", "+quest/decline", 1);
    let (out, queued) = command(&mut rig, actor, &decline);
    assert_eq!(queued.len(), 1, "{out}");
    land_all(&mut rig, &queued);
    let declined = progress(&mut rig, SURVEY, actor, None).unwrap();
    assert_eq!(declined["closed"]["kind"], "declined");
    assert!(declined["completed"].is_null());
    rig = reboot(rig, &[actor]);
    pump(&mut rig);
    refused(&mut rig, actor, &survey);
    accept(&mut rig, actor, npc, TRADE);
    quest_milling::take_shipped(&mut rig, tacsim::quest::packs::LEILA_PACK, (0, 1, 1));
    let kept = definition_of(&rig, npc, "quest.leila_survey");
    assert!(kept.get("choice").is_none(), "{kept}");
    let offered = rig.tw.world().attr(npc, "quest:definition").unwrap();
    let offered = offered.as_json().unwrap().to_string();
    assert!(!offered.contains("quest.leila_trade"), "{offered}");
    assert_eq!(effects(&rig, npc, actor), (20, 10, 2));
    let hull = tacsim::port::coop::helm_of(rig.tw.world(), actor)
        .expect("the purchased hull stays under its owner's command after restart")
        .hull;
    board(&mut rig, actor);
    let outbound = file_and_launch(&mut rig, actor, hull, "+ship/undock stickney");
    passengers::arrive(&mut rig, &outbound, "stickney_port");
    let out = run(&mut rig.tw, actor, "+ship/leave");
    assert!(out.contains("You cycle the lock out into"), "{out}");
    let purchase = onboarding_trade::buy(
        &mut rig,
        actor,
        "stickney_port",
        "stickney_yards",
        "industrial_parts",
    );
    assert!(purchase.settled.is_some());
    // This is the fourth interplanetary leg after the passenger journey.
    // Buy and draw real propellant at Kasei's local exchange before returning.
    let fuel =
        onboarding_trade::buy_quantity(&mut rig, actor, "stickney_port", "kasei", "propellant", 45);
    assert!(fuel.drawn_at.is_some() && fuel.settled.is_some());
    rig = reboot(rig, &[actor]);
    pump(&mut rig);
    let gallery = station_room(&rig.tw, "stickney_port", "room.p01_berth_gallery");
    teleport(&mut rig.tw, actor, gallery);
    let out = run(&mut rig.tw, actor, "+ship/board");
    assert!(out.contains("You cycle the lock into"), "{out}");
    let inbound = file_and_launch(&mut rig, actor, hull, "+ship/undock ceres");
    passengers::arrive(&mut rig, &inbound, "ceres_port");
    let out = run(&mut rig.tw, actor, "+ship/leave");
    assert!(out.contains("You cycle the lock out into"), "{out}");
    let (sale, queued) = onboarding_trade::offer_sale(&mut rig, actor, "coop", "industrial_parts");
    refused(&mut rig, actor, &format!("+quest/check #{}={TRADE}", npc.0));
    land_all(&mut rig, &queued);
    refused(&mut rig, actor, &format!("+quest/check #{}={TRADE}", npc.0));
    onboarding_trade::settle_trade(&mut rig, sale.id);
    step(&mut rig, actor, npc, TRADE, "check");
    let row = progress(&mut rig, TRADE, actor, None).unwrap();
    assert_eq!(row["checks"][0]["proof"]["kind"], "trade");
    refused(
        &mut rig,
        actor,
        &format!("+quest/finish #{}={TRADE}", npc.0),
    );
    visit(&mut rig, actor, npc);
    step(&mut rig, actor, npc, TRADE, "finish");
    assert_eq!(
        effects(&rig, npc, actor),
        (20, 10, 2),
        "completion precedes reward reconciliation"
    );
    rig = reboot(rig, &[actor]);
    pump(&mut rig);
    assert_eq!(effects(&rig, npc, actor), (30, 15, 3));
    let memories = rig
        .tw
        .world()
        .module_state::<mush_npc::NpcHostState>()
        .unwrap()
        .personal_memory
        .record_for(npc)
        .unwrap()
        .clone();
    let _ = run(
        &mut rig.tw,
        GOD,
        &format!("@name #{}=Renamed Trader", actor.0),
    );
    refused(
        &mut rig,
        actor,
        &format!("+quest/finish #{}={TRADE}", npc.0),
    );
    pump(&mut rig);
    assert_eq!(effects(&rig, npc, actor), (30, 15, 3));
    assert_eq!(
        rig.tw
            .world()
            .module_state::<mush_npc::NpcHostState>()
            .unwrap()
            .personal_memory
            .record_for(npc),
        Some(&memories)
    );
    assert_eq!(progress(&mut rig, SURVEY, actor, None), Some(declined));
    assert_locked(&mut rig, actor, npc, SURVEY);
    no_refused_writes(&rig.tw);
}

/// These follow-ups make several long voyages and wait ashore for receipts.
/// Buy out the hull through the real settlement path before sailing, so the
/// Co-op's ordinary seven-day dormancy recall is not this fixture's clock.
/// Refit before loading cargo (provisions and propellant may stay aboard during refit).
fn owned_arrival(mut rig: Rig, prospecting: bool) -> (Rig, ObjId, ObjId, u64) {
    let (actor, hull) = if prospecting {
        prospector(&mut rig, "SurveyingCaptain", 832, "Survey Passage")
    } else {
        passengers::charter(&mut rig, "TradingCaptain", 836, "Trade Passage")
    };
    let account = tacsim::port::credit::own_account(rig.tw.world(), actor)
        .expect("the captain's credit account")
        .id;
    let treasury = port_map(&rig.tw, "ceres_port").treasury.unwrap();
    let funded = run(
        &mut rig.tw,
        GOD,
        &format!("@econ/mint {treasury}={} 10000000", account.0),
    );
    assert!(!funded.contains("Usage"), "{funded}");
    let registry = station_room(&rig.tw, "ceres_port", "room.c05_registry");
    teleport(&mut rig.tw, actor, registry);
    let bought = run(&mut rig.tw, actor, "+coop/buyout");
    assert!(
        bought.contains("The Registry writes the title transfer"),
        "{bought}"
    );
    survey_sweep(&mut rig);
    assert_eq!(
        tacsim::port::coop::helm_of(rig.tw.world(), actor),
        Some(tacsim::port::coop::Helm {
            hull: ObjId(hull.hull),
            standing: tacsim::port::coop::Standing::Title,
        })
    );
    load(&mut rig, &hull, 150, 200, 98_200);
    board(&mut rig, actor);
    let outbound = file_and_launch(&mut rig, actor, ObjId(hull.hull), "+ship/undock stickney");
    passengers::arrive(&mut rig, &outbound, "stickney_port");
    let out = run(&mut rig.tw, actor, "+ship/leave");
    assert!(out.contains("You cycle the lock out into"), "{out}");
    let npc = mush_atlas::travel::latched_object(
        rig.tw.world(),
        &mush_atlas::RecordKey::new(
            cid("tacsim.passengers.stickney"),
            cid("npc.leila_mensah_kovacs"),
        ),
    )
    .unwrap();
    visit(&mut rig, actor, npc);
    let (booking, _) = passengers::book(&mut rig, actor, npc, "350");
    passengers::invite(&mut rig, actor, npc, booking);
    let gallery = station_room(&rig.tw, "stickney_port", "room.p01_berth_gallery");
    teleport(&mut rig.tw, actor, gallery);
    let out = run(&mut rig.tw, actor, "+ship/board");
    assert!(out.contains("You cycle the lock into"), "{out}");
    let inbound = file_and_launch(&mut rig, actor, ObjId(hull.hull), "+ship/undock ceres");
    passengers::arrive(&mut rig, &inbound, "ceres_port");
    let out = run(&mut rig.tw, actor, "+ship/leave");
    assert!(out.contains("You cycle the lock out into"), "{out}");
    for _ in 0..8 {
        survey_sweep(&mut rig);
        if matches!(
            survey_contract(&rig.tw, booking),
            mush_economy::ContractState::Settled { .. }
        ) {
            break;
        }
    }
    pump(&mut rig);
    assert!(matches!(
        survey_contract(&rig.tw, booking),
        mush_economy::ContractState::Settled { .. }
    ));
    visit(&mut rig, actor, npc);
    (rig, actor, npc, booking)
}

#[test]
fn survey_path_uses_fresh_real_readings_and_keeps_qureshis_starter_independent() {
    let (mut rig, actor, npc, booking) = owned_arrival(stocked(), true);
    complete_first(&mut rig, actor, npc, booking);
    accept(&mut rig, actor, npc, SURVEY);
    let qureshi = giver(&rig.tw, "quest.qureshi_first_readings");
    onboarding_quests::accept(&mut rig, actor, qureshi);
    refused(
        &mut rig,
        actor,
        &format!("+quest/check #{}={SURVEY}", npc.0),
    );
    lease_one(&mut rig, actor);
    let tv = rigs_of(&rig.tw, actor)[0];
    let hull = tacsim::port::coop::helm_of(rig.tw.world(), actor)
        .expect("the paid title permits a later survey voyage")
        .hull;
    board(&mut rig, actor);
    open_ahuna(&mut rig);
    let ticket = file_and_launch(&mut rig, actor, hull, "+ship/undock ahuna");
    let _ = to_ic(&mut rig, ticket.plan.depart_ic + ticket.plan.total_s);
    warm(&mut rig);
    for line in ["+tv/1 scan go", "+tv/1 sound go", "+tv/1 recover go"] {
        act_go(&mut rig, actor, line);
        finish(&mut rig, tv, actor);
        assert_eq!(
            record_of(&mut rig.tw, tv).unwrap().last.unwrap().result,
            ActResult::Done
        );
    }
    let ticket = file_and_launch(&mut rig, actor, hull, "+ship/undock ceres");
    let _ = to_ic(&mut rig, ticket.plan.depart_ic + ticket.plan.total_s);
    pump(&mut rig);
    let out = run(&mut rig.tw, actor, "+ship/leave");
    assert!(out.contains("You cycle the lock out into"), "{out}");
    visit(&mut rig, actor, qureshi);
    rig = reboot(rig, &[actor]);
    pump(&mut rig);
    step(&mut rig, actor, npc, SURVEY, "check");
    let row = progress(&mut rig, SURVEY, actor, None).unwrap();
    assert_eq!(row["checks"].as_array().unwrap().len(), 2);
    assert!(row["definition"].get("choice").is_none(), "{row}");
    onboarding_quests::step(&mut rig, actor, qureshi, "check");
    onboarding_quests::step(&mut rig, actor, qureshi, "finish");
    visit(&mut rig, actor, npc);
    step(&mut rig, actor, npc, SURVEY, "finish");
    rig = reboot(rig, &[actor]);
    pump(&mut rig);
    assert_eq!(effects(&rig, npc, actor), (30, 15, 3));
    assert_eq!(effects(&rig, qureshi, actor), (10, 5, 1));
    assert!(progress(&mut rig, SURVEY, actor, None).unwrap()["completed"].is_object());
    assert_locked(&mut rig, actor, npc, TRADE);
    refused(
        &mut rig,
        actor,
        &format!("+quest/finish #{}={SURVEY}", npc.0),
    );
    pump(&mut rig);
    assert_eq!(effects(&rig, npc, actor), (30, 15, 3));
    no_refused_writes(&rig.tw);
}

fn definition_of(rig: &Rig, npc: ObjId, entry: &str) -> Value {
    let raw = rig
        .tw
        .world()
        .attr(npc, "quest:definition")
        .unwrap()
        .as_json()
        .unwrap()
        .clone();
    match raw {
        Value::Array(items) => items
            .into_iter()
            .find(|item| {
                item["key"]
                    .as_str()
                    .is_some_and(|key| key.ends_with(&format!("/{entry}")))
            })
            .unwrap(),
        other => other,
    }
}

/// Change the terms that `npc` offers under `source`, as an applied pack does.
pub(super) fn amend(rig: &mut Rig, npc: ObjId, source: &str, change: impl FnOnce(&mut Value)) {
    let mut attr = rig
        .tw
        .world()
        .attr(npc, "quest:definition")
        .unwrap()
        .clone();
    let mut terms = attr.as_json().unwrap().clone();
    match &mut terms {
        Value::Array(items) => {
            change(items.iter_mut().find(|item| item["key"] == source).unwrap());
        }
        only => change(only),
    }
    attr.value = mush_core::Attr::json(terms, GOD).value;
    rig.tw
        .world_mut()
        .set_attr(npc, "quest:definition", attr)
        .unwrap();
}

#[test]
fn independent_quests_on_one_giver_require_explicit_selection() {
    let mut rig = stocked();
    let actor = pilot(&mut rig, "TwoFavors", 833);
    let npc = giver(&rig.tw, "quest.oduya_first_hull");
    let first = definition_of(&rig, npc, "quest.oduya_first_hull");
    let first_key = first["key"].as_str().unwrap().to_owned();
    let mut second = first.clone();
    let second_key = "test.quests/another_hull_review";
    second["key"] = json!(second_key);
    second["title"] = json!("A separate hull review");
    rig.tw
        .world_mut()
        .set_attr(
            npc,
            "quest:definition",
            mush_core::Attr::json(json!([first, second]), GOD),
        )
        .unwrap();
    visit(&mut rig, actor, npc);
    let (offers, queued) = command(&mut rig, actor, &format!("+quest/offer #{}", npc.0));
    assert!(queued.is_empty());
    assert_eq!(offers.matches("+quest/accept ").count(), 2, "{offers}");
    accept(&mut rig, actor, npc, &first_key);
    accept(&mut rig, actor, npc, second_key);
    let out = run(&mut rig.tw, actor, "+coop/enroll Two Reviews");
    assert!(out.contains("now the Two Reviews"), "{out}");
    for switch in ["check", "finish", "abandon"] {
        let (out, queued) = command(&mut rig, actor, &format!("+quest/{switch} #{}", npc.0));
        assert!(
            queued.is_empty(),
            "ambiguous {switch} must not choose for the player: {out}"
        );
        assert!(
            out.contains(&first_key) && out.contains(second_key),
            "give usable selectors: {out}"
        );
    }
    step(&mut rig, actor, npc, &first_key, "check");
    assert!(
        progress(&mut rig, second_key, actor, None).unwrap()["checks"]
            .as_array()
            .unwrap()
            .is_empty()
    );
    step(&mut rig, actor, npc, &first_key, "finish");
    // Asked about a closed quest, they tell of that one alone, and never that they have no errand.
    let (out, _) = command(&mut rig, actor, &format!("+quest #{}={first_key}", npc.0));
    assert!(
        out.contains("completed with") && !out.contains("no errand") && !out.contains(second_key),
        "{out}"
    );
    let (out, queued) = command(&mut rig, actor, &format!("+quest/abandon #{}", npc.0));
    assert_eq!(
        queued.len(),
        1,
        "the sole remaining active favor is unambiguous: {out}"
    );
    land_all(&mut rig, &queued);
    rig = reboot(rig, &[actor]);
    pump(&mut rig);
    assert!(progress(&mut rig, &first_key, actor, None).unwrap()["completed"].is_object());
    assert_eq!(
        progress(&mut rig, second_key, actor, None).unwrap()["closed"]["kind"],
        "abandoned"
    );
    assert_eq!(effects(&rig, npc, actor), (10, 5, 1));
    no_refused_writes(&rig.tw);
}

#[test]
fn unavailable_traveller_and_absent_giver_do_not_trap_an_accepted_quest() {
    let mut rig = stocked();
    let actor = pilot(&mut rig, "ChangesPlans", 834);
    let ma = giver(&rig.tw, "quest.ma_connections");
    let source = "tacsim.quests.first_steps/quest.ma_connections";
    onboarding_quests::accept(&mut rig, actor, ma);
    let nadia = mush_atlas::travel::latched_object(
        rig.tw.world(),
        &mush_atlas::RecordKey::new(cid("tacsim.passengers.ceres"), cid("npc.nadia_okafor_sato")),
    )
    .unwrap();
    let remote = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    teleport(&mut rig.tw, nadia, remote);
    teleport(&mut rig.tw, ma, remote);
    refused(&mut rig, actor, &format!("+quest/check #{}={source}", ma.0));
    step(&mut rig, actor, ma, source, "abandon");
    let abandoned = progress(&mut rig, source, actor, None).unwrap();
    assert_eq!(abandoned["closed"]["kind"], "abandoned");
    rig = reboot(rig, &[actor]);
    pump(&mut rig);
    assert_eq!(progress(&mut rig, source, actor, None), Some(abandoned));
    assert_eq!(effects(&rig, ma, actor), (0, 0, 0));
    for switch in ["check", "finish", "abandon"] {
        refused(
            &mut rig,
            actor,
            &format!("+quest/{switch} #{}={source}", ma.0),
        );
    }
    no_refused_writes(&rig.tw);
}

#[test]
fn adding_followups_preserves_a_completed_historical_single_quest_and_its_passenger() {
    let (mut rig, actor, npc, booking) =
        passengers::paid_arrival_at_ceres_from(stocked_with_packs(true, Packs::PassengerV1));
    // Load the current catalog, which must wait for the explicitly approved
    // passenger v1 -> v3 upgrade before it can seed the later quest pack.
    rig = reboot(rig, &[actor]);
    let plan = run(
        &mut rig.tw,
        GOD,
        "@atlas/pack plan tacsim.passengers.stickney",
    );
    let fingerprint = plan
        .split("@atlas/pack apply ")
        .nth(1)
        .and_then(|rest| rest.split_whitespace().next())
        .unwrap_or_else(|| panic!("passenger upgrade needs an explicit plan: {plan}"));
    let applied = run(
        &mut rig.tw,
        GOD,
        &format!("@atlas/pack apply {fingerprint}"),
    );
    let shipped = crate::support::version_of(tacsim::port::passenger::content::JSON);
    assert!(
        applied.contains(&format!("Applied tacsim.passengers.stickney@{shipped}:")),
        "{applied}"
    );
    assert!(
        rig.tw
            .world()
            .module_state::<mush_content::ContentState>()
            .unwrap()
            .latches
            .applied(&cid(tacsim::quest::packs::LEILA_PACK))
            .is_none()
    );
    assert!(
        rig.tw
            .world()
            .attr(npc, "quest:definition")
            .unwrap()
            .as_json()
            .unwrap()
            .is_object()
    );
    complete_first(&mut rig, actor, npc, booking);
    let historical = progress(&mut rig, FIRST, actor, Some(booking)).unwrap();
    assert!(historical.get("prerequisite_receipt").is_none());
    assert!(historical.get("closed").is_none());
    let passage = passengers::booking(&mut rig, booking);
    let location = rig.tw.world().get(npc).unwrap().location;
    let memories = rig
        .tw
        .world()
        .module_state::<mush_npc::NpcHostState>()
        .unwrap()
        .personal_memory
        .record_for(npc)
        .unwrap()
        .clone();
    let count = rig.tw.world().iter().count();
    rig = reboot(rig, &[actor]);
    pump(&mut rig);
    assert!(
        rig.tw
            .world()
            .module_state::<mush_content::ContentState>()
            .unwrap()
            .latches
            .applied(&cid(tacsim::quest::packs::LEILA_PACK))
            .is_some()
    );
    assert_eq!(
        rig.tw.world().iter().count(),
        count,
        "the new pack adds no replacement NPC"
    );
    assert_eq!(rig.tw.world().get(npc).unwrap().location, location);
    assert_eq!(passengers::booking(&mut rig, booking), passage);
    assert_eq!(
        progress(&mut rig, FIRST, actor, Some(booking)),
        Some(historical)
    );
    assert_eq!(
        rig.tw
            .world()
            .module_state::<mush_npc::NpcHostState>()
            .unwrap()
            .personal_memory
            .record_for(npc),
        Some(&memories)
    );
    assert_eq!(effects(&rig, npc, actor), (20, 10, 2));
    let offered = offer(&mut rig, actor, npc, SURVEY);
    assert!(
        offered.contains("+quest/accept "),
        "the old completion unlocks the new work: {offered}"
    );
    assert!(progress(&mut rig, SURVEY, actor, None).is_none());
    no_refused_writes(&rig.tw);
}

#[test]
fn large_npc_quest_catalog_returns_complete_private_commands_and_exact_selectors() {
    let mut rig = stocked();
    let actor = pilot(&mut rig, "ManyInvitations", 835);
    let npc = giver(&rig.tw, "quest.oduya_first_hull");
    let original = definition_of(&rig, npc, "quest.oduya_first_hull");
    let sources: Vec<_> = (0..8)
        .map(|n| format!("test.quests/catalog_favor_{n}"))
        .collect();
    let definitions: Vec<_> = sources
        .iter()
        .enumerate()
        .map(|(n, source)| {
            let mut definition = original.clone();
            definition["key"] = json!(source);
            definition["title"] = json!(format!("Registry favor {n}"));
            definition["introduction"] = json!("Explain the optional work carefully. ".repeat(50));
            definition["checkpoints"][0]["instructions"] =
                json!("Read the actual charter papers before returning. ".repeat(20));
            if n == 7 {
                // One valid individual offer also exceeds the tool budget.
                // It must link to complete terms, never truncate its token.
                let mut extra = definition["checkpoints"][0].clone();
                extra["id"] = json!("another_review");
                definition["checkpoints"]
                    .as_array_mut()
                    .unwrap()
                    .push(extra);
            }
            definition
        })
        .collect();
    rig.tw
        .world_mut()
        .set_attr(
            npc,
            "quest:definition",
            mush_core::Attr::json(json!(definitions), GOD),
        )
        .unwrap();
    visit(&mut rig, actor, npc);
    pump(&mut rig);
    let provider = rig
        .tw
        .engine()
        .registry
        .interface_provider("quest")
        .unwrap();
    let read = |rig: &mut Rig, ability: &str, input: Value| {
        support::with_ctx(&mut rig.tw, |ctx| {
            ctx.actor = actor;
            provider.invoke(
                ctx,
                mush_core::AbilityCall { npc, asker: actor },
                ability,
                &input,
            )
        })
        .unwrap()
    };
    let before = rig.typed.clone();
    let (full, queued) = command(&mut rig, actor, &format!("+quest/offer #{}", npc.0));
    assert!(queued.is_empty());
    assert!(full.len() > mush_core::MAX_INTERFACE_REPLY_BYTES);
    let summary = read(&mut rig, "quest.offer", json!({}));
    assert_eq!(summary.audience, mush_core::ReplyAudience::Asker);
    assert!(summary.text.len() <= mush_core::MAX_INTERFACE_REPLY_BYTES);
    assert!(
        !summary.text.contains("+quest/accept "),
        "summaries carry no partial consent token"
    );
    assert!(!summary.text.contains('…') && !summary.text.contains("..."));
    for source in &sources {
        assert!(
            summary
                .text
                .contains(&format!("+quest/offer #{}={source}\n", npc.0)),
            "complete source-specific command: {}",
            summary.text
        );
    }
    let selected = read(&mut rig, "quest.offer", json!({"quest":sources[0]}));
    assert_eq!(selected.audience, mush_core::ReplyAudience::Asker);
    assert!(selected.text.len() <= mush_core::MAX_INTERFACE_REPLY_BYTES);
    assert!(
        selected.text.starts_with("Registry favor 0\n"),
        "{}",
        selected.text
    );
    assert!(!selected.text.contains("Registry favor 1"));
    let consent = acceptance(&selected.text);
    let (oversized, queued) = command(
        &mut rig,
        actor,
        &format!("+quest/offer #{}={}", npc.0, sources[7]),
    );
    assert!(queued.is_empty());
    assert!(oversized.len() > mush_core::MAX_INTERFACE_REPLY_BYTES);
    let selected_large = read(&mut rig, "quest.offer", json!({"quest":sources[7]}));
    assert_eq!(selected_large.audience, mush_core::ReplyAudience::Asker);
    assert!(selected_large.text.len() <= mush_core::MAX_INTERFACE_REPLY_BYTES);
    assert!(
        selected_large
            .text
            .contains(&format!("+quest/offer #{}={}\n", npc.0, sources[7]))
    );
    assert!(!selected_large.text.contains("+quest/accept "));
    assert!(!selected_large.text.contains('…') && !selected_large.text.contains("..."));
    assert_eq!(
        rig.typed, before,
        "every tool read leaves the journal unchanged"
    );

    let (out, queued) = command(&mut rig, actor, &consent);
    assert_eq!(
        queued.len(),
        1,
        "the selected tool returned an intact acceptance token: {out}"
    );
    land_all(&mut rig, &queued);
    for source in &sources[1..] {
        accept(&mut rig, actor, npc, source);
    }
    let (full_journal, queued) = command(&mut rig, actor, &format!("+quest #{}", npc.0));
    assert!(queued.is_empty());
    assert!(full_journal.len() > mush_core::MAX_INTERFACE_REPLY_BYTES);
    // With nothing left to offer, an offer answers with the journal too.
    for ability in ["quest.status", "quest.offer"] {
        let journal = read(&mut rig, ability, json!({}));
        assert_eq!(journal.audience, mush_core::ReplyAudience::Asker);
        assert!(journal.text.len() <= mush_core::MAX_INTERFACE_REPLY_BYTES);
        assert!(!journal.text.contains('…') && !journal.text.contains("..."));
        for source in &sources {
            assert!(
                journal
                    .text
                    .contains(&format!("Read: +quest #{}={source}\n", npc.0)),
                "{}",
                journal.text
            );
        }
    }
    let single = read(&mut rig, "quest.status", json!({"quest":sources[0]}));
    assert_eq!(single.audience, mush_core::ReplyAudience::Asker);
    assert!(single.text.contains("Registry favor 0"));
    assert!(!single.text.contains("Registry favor 1"));
    assert_eq!(effects(&rig, npc, actor), (0, 0, 0));
    no_refused_writes(&rig.tw);
}

#[test]
fn guided_onboarding_chain_booted_world_markers_panel_and_restart() {
    const STEP1: &str = "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll";
    const STEP2: &str = "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector";

    let mut rig = stocked();
    let actor = pilot(&mut rig, "FreshCaptain", 836);
    let maren = mush_atlas::travel::latched_object(
        rig.tw.world(),
        &mush_atlas::RecordKey::new(
            cid("tacsim.quests.guided_onboarding"),
            cid("npc.maren_halvorsen"),
        ),
    )
    .expect("Maren Halvorsen must be seeded by tacsim.quests.guided_onboarding");
    let ilse = giver(&rig.tw, "quest.oduya_first_hull");
    let arrivals = station_room(&rig.tw, "ceres_port", "room.c03_arrivals");
    assert_eq!(
        rig.tw.world().get(maren).and_then(|o| o.location),
        Some(arrivals),
        "Maren Halvorsen must stand in Port Watch Arrivals where new players spawn"
    );

    // 1. In Port Watch Arrivals Maren has the `!`, and its command prints her offer.
    teleport(&mut rig.tw, actor, arrivals);
    pump(&mut rig);
    let mark = support::mark_over(&mut rig.tw, actor, maren).expect("Maren has an offer");
    assert_eq!(mark["npc_name"], "Maren Halvorsen");
    assert_eq!(mark["marker"], "available");
    assert_eq!(mark["quest_key"], STEP1);
    let (said, _) = command(&mut rig, actor, mark["command"].as_str().unwrap());
    assert!(said.contains("+quest/accept "), "{said}");

    // 2. Querying `tacsim.quests` returns the signed `accept_cmd` for Maren's guided quest
    let query_quests = |rig: &mut Rig| -> Value {
        support::pull_feed(&mut rig.tw, actor, "tacsim.quests", json!({}))
    };
    let snap1 = query_quests(&mut rig);
    let accept_cmd = snap1["available"]
        .as_array()
        .unwrap()
        .iter()
        .find(|q| q["key"] == STEP1)
        .expect("Step 1 offer must appear in tacsim.quests available list")["accept_cmd"]
        .as_str()
        .unwrap()
        .to_owned();
    let (out, queued) = command(&mut rig, actor, &accept_cmd);
    assert_eq!(
        queued.len(),
        1,
        "signed accept_cmd must accept cleanly: {out}"
    );
    land_all(&mut rig, &queued);
    pump(&mut rig);

    // 3. Maren has nothing for the pilot while her quest is under way, and abandoning a guided quest lets the player restart it!
    assert_eq!(support::mark_over(&mut rig.tw, actor, maren), None);
    let snap_active = query_quests(&mut rig);
    assert_eq!(snap_active["active"].as_array().unwrap().len(), 1);
    let abandon_cmd = snap_active["active"][0]["abandon_cmd"]
        .as_str()
        .unwrap()
        .to_owned();
    let (out, queued) = command(&mut rig, actor, &abandon_cmd);
    assert_eq!(queued.len(), 1, "abandon_cmd must abandon cleanly: {out}");
    land_all(&mut rig, &queued);
    pump(&mut rig);

    let snap_reoffer = query_quests(&mut rig);
    let mark = support::mark_over(&mut rig.tw, actor, maren).expect("the offer is back");
    assert_eq!(mark["marker"], "available");
    assert_eq!(snap_reoffer["active"].as_array().unwrap().len(), 0);
    // Her terms have changed since the pilot left them. They start again on the new ones.
    let changed = "First Papers, Second Printing";
    amend(&mut rig, maren, STEP1, |terms| {
        terms["title"] = changed.into()
    });
    let snap_reoffer = query_quests(&mut rig);
    let restart_cmd = snap_reoffer["available"]
        .as_array()
        .unwrap()
        .iter()
        .find(|q| q["key"] == STEP1)
        .expect("abandoned guided quest must immediately be restartable")["accept_cmd"]
        .as_str()
        .unwrap()
        .to_owned();
    let (out, queued) = command(&mut rig, actor, &restart_cmd);
    assert_eq!(
        queued.len(),
        1,
        "restarting guided quest must succeed: {out}"
    );
    land_all(&mut rig, &queued);
    pump(&mut rig);
    assert_eq!(query_quests(&mut rig)["active"][0]["title"], changed);

    // 4. Enroll at Co-op Desk -> Ilse shows `turn_in` (`?`) -> verify & finish Step 1 -> Step 2 unlocks (`!`) on Ilse!
    visit(&mut rig, actor, ilse);
    let enroll_out = run(&mut rig.tw, actor, "+coop/enroll Guide Runner");
    assert!(enroll_out.contains("now the Guide Runner"), "{enroll_out}");
    pump(&mut rig);

    let snap_ready = query_quests(&mut rig);
    // A step of the tour that a receipt proves is recorded from anywhere; the panel leads to Ilse.
    assert_eq!(
        snap_ready["active"][0]["next_step"],
        "Record this step wherever you are (+quest/check)"
    );
    assert_eq!(
        snap_ready["active"][0]["next_room_entry"],
        "room.c05_registry"
    );

    // The mark leads to the check, then to the finish, and each does what the mark says.
    for switch in ["check", "finish"] {
        let mark = support::mark_over(&mut rig.tw, actor, ilse).expect("a quest to hand in");
        assert_eq!(mark["marker"], "turn_in", "{mark}");
        assert_eq!(
            mark["command"],
            format!("+quest/{switch} #{}={STEP1}", ilse.0)
        );
        step(&mut rig, actor, ilse, STEP1, switch);
    }
    pump(&mut rig);

    let snap_done = query_quests(&mut rig);
    assert!(
        snap_done["completed"]
            .as_array()
            .unwrap()
            .iter()
            .any(|c| c["key"] == STEP1),
        "Step 1 must appear in completed quests: {snap_done}"
    );
    assert!(
        snap_done["available"]
            .as_array()
            .unwrap()
            .iter()
            .any(|q| q["key"] == STEP2),
        "Finishing Step 1 must unlock Step 2 (the refit) on Ilse: {snap_done}"
    );
    no_refused_writes(&rig.tw);
}

/// The quest under way as the clients pull it.
fn shown_to(rig: &mut Rig, actor: ObjId) -> Value {
    support::pull_feed(&mut rig.tw, actor, "tacsim.quests", json!({}))["active"][0].clone()
}

/// A pilot with money whose ship is chartered, back from the first step of the tour with Ilse. Whoever
/// gives `next` offers it to them at once.
pub(super) fn enrolled(name: &str, seed: i64, next: &str) -> (Rig, ObjId, HullRow, ObjId) {
    const STEP1: &str = "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll";
    let mut rig = stocked();
    let (actor, hull) = passengers::charter(&mut rig, name, seed, "Full Tank");
    let account = tacsim::port::credit::own_account(rig.tw.world(), actor)
        .unwrap()
        .id;
    let treasury = port_map(&rig.tw, "ceres_port").treasury.unwrap();
    let _ = run(
        &mut rig.tw,
        GOD,
        &format!("@econ/mint {treasury}={} 10000000", account.0),
    );
    let maren = mush_atlas::travel::latched_object(
        rig.tw.world(),
        &mush_atlas::RecordKey::new(
            cid("tacsim.quests.guided_onboarding"),
            cid("npc.maren_halvorsen"),
        ),
    )
    .unwrap();
    let ilse = giver(&rig.tw, "quest.oduya_first_hull");
    let chandlery = station_room(&rig.tw, "ceres_port", "room.c08_chandlery");
    accept(&mut rig, actor, maren, STEP1);
    teleport(&mut rig.tw, actor, chandlery);
    step(&mut rig, actor, maren, STEP1, "check");
    visit(&mut rig, actor, ilse);
    step(&mut rig, actor, ilse, STEP1, "finish");
    pump(&mut rig);

    let (_, entry) = next.split_once('/').unwrap();
    let npc = giver(&rig.tw, entry);
    amend(&mut rig, npc, next, |terms| {
        terms["prerequisite"] = json!({"completed": {"quest": STEP1}});
    });
    (rig, actor, hull, ilse)
}

/// `actor` closes their client.
pub(super) fn log_off(rig: &mut Rig, actor: ObjId) {
    let theirs = (1..=64).find(|conn| rig.tw.engine().actor_of(*conn) == Some(actor));
    let down = mush_core::Inbound::ConnDown {
        conn: theirs.expect("the pilot's connection"),
        actor,
        reason: mush_core::DisconnectKind::Quit,
    };
    let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
    for inbound in [down, mush_core::Inbound::SessionGone { actor }] {
        rig.tw.engine_mut().step(inbound, &mut out, &mut fx);
    }
    assert!(!rig.tw.world().is_connected(actor), "logged off");
}

/// **A step of the tour that a receipt proves is recorded wherever the player stands** (playtest of
/// 2026-12-25). The reaction mass of the stores step is on sale in the Chandlery too, and neither
/// that room nor Ilse's desk has to be found to record it. The panel says so when the command does
/// it. Only the turn-in to Ilse is in person. What the tank held before the step counts: it takes 80 t,
/// so a pilot with some left could not buy the whole amount.
#[test]
fn a_paid_step_of_the_tour_is_recorded_where_it_was_bought() {
    const STEP2: &str = "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel";
    let (mut rig, actor, _, ilse) = enrolled("TankFiller", 838, STEP2);
    let chandlery = station_room(&rig.tw, "ceres_port", "room.c08_chandlery");
    let left = 9;
    let _ = onboarding_trade::buy_quantity(
        &mut rig,
        actor,
        "ceres_port",
        "occator",
        "propellant",
        left,
    );
    visit(&mut rig, actor, ilse);
    accept(&mut rig, actor, ilse, STEP2);
    pump(&mut rig);
    teleport(&mut rig.tw, actor, chandlery);
    let check = format!("+quest/check #{}={STEP2}", ilse.0);
    refused(&mut rig, actor, &check);
    let asked = definition_of(&rig, ilse, "quest.guide_02_provisions_fuel");
    let fuel = asked["checkpoints"][1]["objective"]["quantity"]
        .as_u64()
        .unwrap();
    for (recorded, vendor, good, tonnes) in [
        (0, "coop", "provisions", 30),
        (1, "occator", "propellant", 1),
    ] {
        if good == "propellant" {
            let most = fuel - left - 1;
            let _ =
                onboarding_trade::buy_quantity(&mut rig, actor, "ceres_port", vendor, good, most);
        }
        assert_eq!(shown_to(&mut rig, actor)["can_check_now"], false);
        let _ = onboarding_trade::buy_quantity(&mut rig, actor, "ceres_port", vendor, good, tonnes);
        assert_eq!(
            rig.tw.world().get(actor).unwrap().location,
            Some(chandlery),
            "it was bought here"
        );
        let shown = shown_to(&mut rig, actor);
        assert_eq!(shown["checkpoints"][recorded]["live_ready"], true);
        assert_eq!(shown["can_check_now"], true, "{shown}");
        assert_eq!(shown["check_cmd"], check);

        // A deployed character records nothing, and the panel does not say otherwise.
        let deployed = mush_sim::deployed::DeployedMark::new(1, "test");
        mush_sim::deployed::mark(rig.tw.world_mut(), actor, deployed);
        assert_eq!(shown_to(&mut rig, actor)["can_check_now"], false);
        let (out, queued) = command(&mut rig, actor, &check);
        assert!(
            queued.is_empty() && out.contains("You are deployed"),
            "{out}"
        );
        mush_sim::deployed::clear(rig.tw.world_mut(), actor);

        step(&mut rig, actor, ilse, STEP2, "check");
        pump(&mut rig);
        let row = progress(&mut rig, STEP2, actor, None).unwrap();
        assert_eq!(row["checks"].as_array().unwrap().len(), recorded + 1);
    }
    let shown = shown_to(&mut rig, actor);
    assert_eq!(shown["next_step"], "Turn in to Ilse Oduya-Brandt");
    assert_eq!(shown["can_finish_now"], false);
    refused(
        &mut rig,
        actor,
        &format!("+quest/finish #{}={STEP2}", ilse.0),
    );
    visit(&mut rig, actor, ilse);
    step(&mut rig, actor, ilse, STEP2, "finish");
    let row = progress(&mut rig, STEP2, actor, None).unwrap();
    assert!(row["completed"].is_object());
    assert_eq!(row["checks"][1]["proof"]["kind"], "stocked");
    assert_eq!(row["checks"][1]["proof"]["quantity"], fuel);
    no_refused_writes(&rig.tw);
}

/// **Goods that were bought before the job do not count, and it says so** (tour of 2026-12-27): the
/// check and the panel name the reason and what to buy again, over a restart too, until enough is
/// bought. Aboard her docked ship the counter tells the pilot to step ashore.
#[test]
fn goods_bought_before_the_job_say_why_they_do_not_count() {
    const METALS: &str = "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery";
    let (mut rig, actor, _, ilse) = enrolled("EarlyBuyer", 842, METALS);
    let buy = |rig: &mut Rig, quantity| {
        let (port, vendor) = ("ceres_port", "freeport_exchange");
        onboarding_trade::buy_quantity(rig, actor, port, vendor, "metals", quantity);
    };
    buy(&mut rig, 20);
    visit(&mut rig, actor, ilse);
    accept(&mut rig, actor, ilse, METALS);
    pump(&mut rig);
    rig = reboot(rig, &[actor]);
    let check = format!("+quest/check #{}={METALS}", ilse.0);
    let told = |rig: &mut Rig, again: u64| {
        let why = format!(
            "Your 20 t of metal concentrate do not count: you bought them before you took this job. Buy {again} t again at Ceres Freeport."
        );
        let (out, queued) = command(rig, actor, &check);
        assert!(queued.is_empty() && out.contains(&why), "{out}");
        let shown = shown_to(rig, actor);
        for text in [
            &shown["next_instructions"],
            &shown["checkpoints"][0]["instructions"],
        ] {
            assert!(text.as_str().unwrap().starts_with(&why), "{shown}");
        }
        let journal = run(&mut rig.tw, actor, &format!("+quest #{}={METALS}", ilse.0));
        assert!(journal.contains(&why), "{journal}");
    };
    told(&mut rig, 60);
    buy(&mut rig, 40);
    told(&mut rig, 20);
    buy(&mut rig, 20);
    let shown = shown_to(&mut rig, actor);
    assert_eq!(shown["checkpoints"][0]["live_ready"], true, "{shown}");
    assert!(!shown.to_string().contains("you took this job"), "{shown}");

    let bid = |rig: &Rig, port: &str, vendor: &str, good: &str| {
        port_map(&rig.tw, port).vendors[&cid(vendor)].bids[&cid(good)].listing
    };
    let here = bid(&rig, "ceres_port", "coop", "industrial_parts");
    let there = bid(&rig, "stickney_port", "kasei", "metals");
    board(&mut rig, actor);
    let sell = |rig: &mut Rig, listing| command(rig, actor, &format!("+market/sell {listing}=1")).0;
    let out = sell(&mut rig, here);
    assert_eq!(
        out.trim(),
        "You are aboard. Step ashore first (+ship/leave)."
    );
    let out = sell(&mut rig, there);
    assert!(out.contains("you are not in Stickney Yards"), "{out}");
}

/// The trade receipts of `actor` as a server before 2026-12-27 kept them: a delivery refused every
/// purchase that was smaller than itself.
fn as_an_older_server_kept_it(rig: &mut Rig, actor: ObjId) {
    fold_module_ops_into(&mut rig.store, rig.tw.take_module_ops());
    let at = format!("tacsim:quest_trade:{}", actor.0);
    let mut books = rig.store.values_mut().flat_map(|data| &mut data.kv);
    let (_, book) = books.find(|(key, _)| *key == at).expect("their receipts");
    let watches = book["watches"].as_array_mut().unwrap();
    assert_eq!(watches[0]["candidates"], watches[1]["candidates"]);
    assert_eq!(watches[0]["candidates"][0]["quantity"], 35);
    watches[1]["candidates"] = json!([]);
}

/// **The metals run of the tour, with the pilot logged off** (playtests 12 and 31 of 2026-12-25). The
/// purchases add up (playtest of 2026-12-27: a hold with ore in it had room for 35 of the 60 t), over an
/// update of the server too, and show as progress of their own. The filed plan then sails, docks and
/// sells with nobody connected, and that sale ends the step.
#[test]
fn the_metals_run_shows_the_purchase_and_ends_while_the_pilot_is_away() {
    const METALS: &str = "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery";
    let (mut rig, actor, hull, ilse) = enrolled("NightHauler", 839, METALS);
    accept(&mut rig, actor, ilse, METALS);
    let buy = |rig: &mut Rig, vendor: &str, good: &str, quantity| {
        onboarding_trade::buy_quantity(rig, actor, "ceres_port", vendor, good, quantity);
    };
    buy(&mut rig, "freeport_exchange", "metals", 35);
    as_an_older_server_kept_it(&mut rig, actor);
    rig = reboot(rig, &[actor]);
    pump(&mut rig);
    let check = format!("+quest/check #{}={METALS}", ilse.0);
    let shown = shown_to(&mut rig, actor);
    assert_eq!(shown["checkpoints"][0]["live_ready"], false, "{shown}");
    // The step that buys and the one that carries both show the 35 t.
    let numbers = |shown: &Value| {
        [0, 1].map(|step| {
            let progress = &shown["checkpoints"][step]["progress"];
            ["have", "need", "pending", "stage"].map(|key| progress[key].clone())
        })
    };
    let of = |have: u64, stage: Value| [json!(have), json!(60), json!(0), stage];
    let (none, buy_stage, sell_stage) = (Value::Null, json!("buy"), json!("sell"));
    assert_eq!(numbers(&shown), [of(35, none.clone()), of(35, buy_stage)]);
    let (out, queued) = command(&mut rig, actor, &check);
    assert!(
        queued.is_empty()
            && out.contains("Buy at least 60 t of metal concentrate at Ceres Freeport"),
        "{out}"
    );

    buy(&mut rig, "freeport_exchange", "metals", 25);
    let shown = shown_to(&mut rig, actor);
    assert_eq!(shown["checkpoints"][0]["live_ready"], true, "{shown}");
    assert_eq!(shown["checkpoints"][1]["live_ready"], false, "{shown}");
    assert_eq!(shown["next_step"], shown["checkpoints"][1]["title"]);
    assert_eq!(numbers(&shown), [of(60, none.clone()), of(0, sell_stage)]);
    step(&mut rig, actor, ilse, METALS, "check");
    pump(&mut rig);

    buy(&mut rig, "coop", "provisions", 30);
    buy(&mut rig, "occator", "propellant", 74);
    board(&mut rig, actor);
    // The very line that the step prints.
    let told = shown["checkpoints"][1]["instructions"].as_str().unwrap();
    let line = told
        .split_once("+ship/order file ")
        .and_then(|(_, rest)| rest.split_once(". "))
        .unwrap()
        .0;
    let (out, queued) = command(&mut rig, actor, &format!("+ship/order file {line}"));
    assert!(out.contains("Filed together: orders 1 to 2."), "{out}");
    land_quietly(&mut rig, &queued);
    log_off(&mut rig, actor);

    let hull = ObjId(hull.hull);
    let sailed = (0..40).find_map(|_| {
        let (_, queued) = fire(&mut rig);
        land_quietly(&mut rig, &queued);
        ticket(&mut rig.tw, hull, 1)
    });
    passengers::arrive(&mut rig, &sailed.expect("she departs"), "stickney_port");
    for _ in 0..80 {
        let (_, queued) = fire(&mut rig);
        land_quietly(&mut rig, &queued);
    }
    assert!(!rig.tw.world().is_connected(actor), "still away");

    let _ = rig.tw.connect(actor);
    pump(&mut rig);
    let shown = shown_to(&mut rig, actor);
    assert_eq!(shown["checkpoints"][1]["live_ready"], true, "{shown}");
    assert_eq!(numbers(&shown), [of(60, none.clone()), of(60, none)]);
    step(&mut rig, actor, ilse, METALS, "check");
    pump(&mut rig);
    let jonas = mush_atlas::travel::latched_object(
        rig.tw.world(),
        &mush_atlas::RecordKey::new(cid("neighborhood.stickney_yards"), cid("npc.achterberg")),
    )
    .unwrap();
    let ashore = run(&mut rig.tw, actor, "+ship/leave");
    assert!(ashore.contains("You cycle the lock out into"), "{ashore}");
    visit(&mut rig, actor, jonas);
    step(&mut rig, actor, jonas, METALS, "finish");
    let row = progress(&mut rig, METALS, actor, None).unwrap();
    assert!(row["completed"].is_object());
    assert_eq!(
        row["checks"][0]["detail_text"],
        "Paid purchase of 60 t of metal concentrate at Ceres Freeport settled."
    );
    no_refused_writes(&rig.tw);
}
