//! **Dov Akintola's job after the tour** (playtest of 2026-12-28): the player's own ore, milled and refined
//! at the Freeport Works and sold, by the commands that the quest prints. And the way of a world that runs
//! to the quests of that day.

use super::onboarding_quests::{giver, pump, visit};
use super::quest_followups::{accept, enrolled, log_off, progress};
use super::*;
use crate::works_rig::{ic_to, works, works_fire};
use serde_json::{Value, json};
use support::mark_over;

const MILLING: &str = "tacsim.quests.guided_onboarding/quest.dov_milling";

/// Staff plan and apply the shipped version of `pack`, which creates, updates and retires so many
/// entries.
pub(super) fn take_shipped(rig: &mut Rig, pack: &str, changes: (usize, usize, usize)) {
    let plan = run(&mut rig.tw, GOD, &format!("@atlas/pack plan {pack}"));
    let fingerprint = plan
        .split("@atlas/pack apply ")
        .nth(1)
        .and_then(|rest| rest.split_whitespace().next())
        .unwrap_or_else(|| panic!("{plan}"));
    let line = format!("@atlas/pack apply {fingerprint}");
    let applied = run(&mut rig.tw, GOD, &line);
    let (created, updated, retired) = changes;
    let done = format!(": {created} created, {updated} updated, {retired} retired");
    assert!(
        applied.contains(&format!("Applied {pack}@")) && applied.contains(&done),
        "{plan}\n{applied}"
    );
}

/// What `npc` offers, by its key.
fn offered(rig: &Rig, npc: ObjId) -> Vec<String> {
    let quests = rig.tw.world().attr(npc, "quest:definition").unwrap();
    let quests = quests.as_json().unwrap();
    let each = quests
        .as_array()
        .map_or(std::slice::from_ref(quests), |all| all);
    each.iter()
        .map(|quest| quest["key"].as_str().unwrap().to_owned())
        .collect()
}

/// **A world that runs takes the quests of 2026-12-28**: a restart changes nothing, and staff apply the
/// four packs. Dov has his new job and not the fittings, and Leila her one follow-up. What a captain has
/// accepted is in `onboarding_trade` and `quest_followups`: they finish it on the old terms.
#[test]
fn a_running_world_takes_the_job_after_the_tour() {
    let mut rig = stocked_with_packs(true, Packs::BeforeTheMilling);
    let dov = giver(&rig.tw, "quest.dov_fittings");
    let leila = passengers::leila(&rig.tw);
    let people = rig.tw.world().iter().count();
    let old = offered(&rig, dov);
    assert_eq!(old, ["tacsim.quests.first_steps/quest.dov_fittings"]);
    rig = reboot(rig, &[]);
    assert_eq!(offered(&rig, dov), old, "the boot upgrades nothing");

    for (pack, changes) in [
        ("tacsim.quests.first_steps", (0, 1, 1)),
        ("tacsim.quests.leila_followup", (0, 1, 1)),
        ("tacsim.quests.survey_work", (0, 1, 0)),
        ("tacsim.quests.guided_onboarding", (1, 1, 0)),
    ] {
        take_shipped(&mut rig, pack, changes);
    }
    for _ in 0..2 {
        assert_eq!(offered(&rig, dov), [MILLING]);
        assert_eq!(
            offered(&rig, leila),
            [
                "tacsim.passengers.stickney/quest.leila_second_reading",
                "tacsim.quests.leila_followup/quest.leila_survey"
            ]
        );
        assert_eq!(rig.tw.world().iter().count(), people);
        rig = reboot(rig, &[]);
    }
    no_refused_writes(&rig.tw);
}

fn shown(rig: &mut Rig, actor: ObjId) -> Value {
    support::pull_feed(&mut rig.tw, actor, "tacsim.quests", json!({}))["active"][0].clone()
}

/// The command `line` of the text `told`, for the order `number`.
fn printed(told: &str, line: &str, number: u64) -> String {
    assert!(told.contains(line), "{line}: {told}");
    line.replace("<order>", &number.to_string())
        .replace("<number>", &number.to_string())
}

/// The credits after `words` in `said`, in hundredths.
fn credits(said: &str, words: &str) -> i64 {
    let figure: String = said
        .split(words)
        .nth(1)
        .unwrap_or_else(|| panic!("{words}: {said}"))
        .trim_start()
        .chars()
        .take_while(|c| c.is_ascii_digit() || matches!(c, '.' | ','))
        .filter(char::is_ascii_digit)
        .collect();
    figure.parse().unwrap()
}

fn balance(rig: &Rig, actor: ObjId) -> i64 {
    let account = tacsim::port::credit::own_account(rig.tw.world(), actor).unwrap();
    survey_money(&rig.tw, account.id.0).0
}

/// What the sale of `line` says, with the goods delivered.
fn sell(rig: &mut Rig, actor: ObjId, line: &str) -> String {
    let (out, queued) = command(rig, actor, line);
    assert_eq!(queued.len(), 1, "{out}");
    land_all(rig, &queued);
    out
}

/// Has the works make what the step `index` asks: orders with the line `book` of its text, brings the
/// goods in with `bring`, logs off, and collects. The step says what to do at each point.
fn made(
    rig: &mut Rig,
    actor: ObjId,
    index: usize,
    book: &str,
    (fee, booking, minutes): (i64, i64, std::ops::RangeInclusive<i64>),
    bring: impl FnOnce(&mut Rig, &str),
) {
    let step = |rig: &mut Rig| shown(rig, actor)["checkpoints"][index].clone();
    let runs = step(rig)["objective"]["runs"].as_u64().unwrap();
    let told = step(rig)["instructions"].as_str().unwrap().to_owned();
    let says = |rig: &mut Rig, have: u64, pending: u64, stage: &str| {
        let stage = Some(stage).filter(|stage| !stage.is_empty());
        let expected = json!({"have": have, "need": runs, "pending": pending, "stage": stage});
        assert_eq!(step(rig)["progress"], expected);
    };
    says(rig, 0, 0, "order");
    let cash = balance(rig, actor);
    let out = works(rig, actor, &printed(&told, book, 0), 2);
    assert!(out.contains(&format!("Booking fee {booking}.00")), "{out}");
    let order: u64 = out
        .split("Order ")
        .nth(1)
        .unwrap()
        .split(' ')
        .next()
        .unwrap()
        .parse()
        .unwrap();
    says(rig, 0, runs, "supply");
    bring(rig, &printed(&told, "+works/deliver <order>=all", order));
    says(rig, 0, runs, "working");

    // The work goes on with nobody there.
    log_off(rig, actor);
    let contract = |rig: &Rig| {
        let all = store(&rig.tw).works_contracts();
        all.into_iter().find(|c| c.id == order).unwrap()
    };
    let started = ic_now(&rig.tw);
    let delivered = (0..400)
        .find_map(|_| {
            let next = ic_now(&rig.tw) + 600;
            ic_to(rig, next);
            let _ = works_fire(rig);
            contract(rig).delivered_ic
        })
        .expect("the works makes it");
    // A real second is 24 of the game.
    let took = (delivered - started) / 24 / 60;
    assert!(minutes.contains(&took), "{took} real minutes");
    for _ in 0..4 {
        let _ = works_fire(rig);
    }
    let _ = rig.tw.connect(actor);
    says(rig, 0, runs, "collect");
    let collect = printed(&told, "+works/collect <order>", order);
    let out = works(rig, actor, &collect, 2);
    assert!(out.contains("into your hold"), "{out}");
    says(rig, runs, 0, "");
    assert_eq!(step(rig)["live_ready"], true);

    // The fee is what the step says, the booking fee came back, and the berth goes on.
    assert!(
        told.contains(&format!("costs {} cr", grouped(fee))),
        "{told}"
    );
    assert!(told.contains(&storage_terms(booking)), "{told}");
    let berth = cash - balance(rig, actor) - fee * 100;
    let a_day = i64::try_from(tacsim::port::berth::BERTH_CR_PER_DAY).unwrap() * 100;
    assert!((0..=3 * a_day).contains(&berth), "{berth}");
}

/// Until when a finished order waits for free, and what each hour costs after it.
fn storage_terms(booking: i64) -> String {
    // A real hour is a day of the game.
    let hours = tacsim::port::works::STORAGE_GRACE_SECS / 86_400;
    format!(
        "within {hours} real hours after it is ready: after that the works charges {} cr an hour",
        grouped(booking)
    )
}

/// A figure as the text writes it: `1,588`.
fn grouped(cr: i64) -> String {
    match cr / 1_000 {
        0 => cr.to_string(),
        thousands => format!("{thousands},{:03}", cr % 1_000),
    }
}

/// **The job from its first word to its last, by the commands that it prints.** The ore comes in two
/// loads, the pilot is logged off while the works has it, and the alloy is sold from the Chandlery. It
/// leaves what the text promises: nearly twice what the same ore brings as it is, which another captain
/// sells on the same day.
#[test]
fn ore_is_worth_more_milled_and_refined() {
    let (mut rig, actor, hull, _) = enrolled("OreMiller", 881, MILLING);
    let dov = giver(&rig.tw, "quest.dov_milling");
    visit(&mut rig, actor, dov);
    pump(&mut rig);
    let mark = mark_over(&mut rig.tw, actor, dov).expect("he has a job");
    assert_eq!(
        (&mark["marker"], &mark["quest_key"]),
        (&json!("available"), &json!(MILLING))
    );
    accept(&mut rig, actor, dov, MILLING);
    let quest = shown(&mut rig, actor);
    assert_eq!(quest["category"], "optional");
    assert_eq!(quest["giver_name"], "Dov Akintola");

    let hold = crate::voyage::hold_vault(&rig.tw, &hull);
    seed_pool(&mut rig, hold, "metal_ore", 30, LotId(98_810));
    made(
        &mut rig,
        actor,
        0,
        "+works/order metals 5",
        (441, 847, 20..=40),
        |rig, deliver| {
            let out = works(rig, actor, deliver, 3);
            assert!(out.contains("30 metal_ore"), "{out}");
            let step = &shown(rig, actor)["checkpoints"][0];
            assert_eq!(step["progress"]["stage"], "supply", "20 t are missing");
            seed_pool(rig, hold, "metal_ore", 20, LotId(98_811));
            let out = works(rig, actor, deliver, 3);
            assert!(out.contains("20 metal_ore"), "{out}");
        },
    );
    made(
        &mut rig,
        actor,
        1,
        "+works/order structural_alloys 4",
        (1_588, 847, 75..=105),
        |rig, deliver| {
            let out = works(rig, actor, deliver, 3);
            assert!(out.contains("20 metals"), "{out}");
        },
    );

    let step = shown(&mut rig, actor)["checkpoints"][2].clone();
    let told = step["instructions"].as_str().unwrap().to_owned();
    let mut board = run(&mut rig.tw, actor, "+market/list");
    while let Some((_, rest)) = board.split_once("(more: ") {
        let next = rest.split(')').next().unwrap().to_owned();
        board = run(&mut rig.tw, actor, &next);
    }
    assert!(told.contains("+market/list"), "{told}");
    let bid = board
        .lines()
        .find(|line| line.contains("structural alloy") && line.contains("wanted"));
    let bid = bid.unwrap_or_else(|| panic!("{board}"));
    let number = bid.trim_start().trim_start_matches('#').split(' ').next();
    let number: u64 = number.unwrap().parse().unwrap();
    assert_eq!(
        rig.tw.world().get(actor).unwrap().location,
        rig.tw.world().get(dov).unwrap().location
    );
    let sold = sell(
        &mut rig,
        actor,
        &printed(&told, "+market/sell <number>=16", number),
    );
    let progress_of = |rig: &mut Rig| shown(rig, actor)["checkpoints"][2]["progress"].clone();
    assert_eq!(
        progress_of(&mut rig),
        json!({"have": 0, "need": 16, "pending": 16, "stage": null})
    );
    for _ in 0..12 {
        let next = ic_now(&rig.tw) + 61;
        let (_, queued) = advance_to(&mut rig, next);
        land_quietly(&mut rig, &queued);
    }
    assert_eq!(progress_of(&mut rig)["have"], 16);

    for (printed, done) in [
        ("+quest/check Dov", "3 objectives submitted"),
        (
            "+quest/finish Dov",
            "the same works makes fittings and ship parts",
        ),
    ] {
        assert!(told.contains(printed), "{told}");
        let (out, queued) = command(&mut rig, actor, printed);
        assert_eq!(queued.len(), 1, "{out}");
        assert!(out.contains(done), "{out}");
        land_all(&mut rig, &queued);
    }
    let row = progress(&mut rig, MILLING, actor, None).unwrap();
    assert!(row["completed"].is_object());

    // The same ore, sold as it is.
    let (other, hull) = passengers::charter(&mut rig, "OreSeller", 882, "Quick Sale");
    let hold = crate::voyage::hold_vault(&rig.tw, &hull);
    seed_pool(&mut rig, hold, "metal_ore", 50, LotId(98_820));
    let chandlery = rig.tw.world().get(dov).unwrap().location.unwrap();
    teleport(&mut rig.tw, other, chandlery);
    let bids = &port_map(&rig.tw, "ceres_port").vendors[&cid("freeport_exchange")].bids;
    let bid = bids[&cid("metal_ore")].listing;
    let raw = sell(&mut rig, other, &format!("+market/sell {bid}=50"));
    let [raw, refined] = [&raw, &sold].map(|said| credits(said, "you receive"));
    let refined = refined - (441 + 1_588) * 100;
    println!(
        "50 t of metal ore: {raw} as it is, {refined} as 16 t of alloy (hundredths of a credit)"
    );
    assert_eq!(raw, 306_250);
    assert!((575_000..=620_000).contains(&refined), "{refined}");
    let intro = quest["introduction"].as_str().unwrap();
    for figure in ["about 3,060 cr", "about 5,800 cr", "about 2,030 cr"] {
        assert!(intro.contains(figure), "{figure}: {intro}");
    }
    // What a pilot pays who gave the rig back, and what a late one pays.
    let lane = lane();
    let Some(PackEntry::Port(port)) = lane.entry(&cid("ceres_port")) else {
        panic!("ceres_port is a port");
    };
    let rigs = port.vehicles.as_ref().unwrap();
    let license = port.licence.as_ref().unwrap();
    let [lease, deposit, license] = [rigs.fee_major, rigs.deposit_major, license.fee_major]
        .map(|cr| grouped(i64::try_from(cr).unwrap()));
    let hours = tacsim::port::works::STORAGE_GRACE_SECS / 86_400;
    for terms in [
        format!("{lease} cr, and a deposit of {deposit} cr that you get back"),
        format!("a new one costs {license} cr"),
        format!("free for {hours} real hours, and then costs 847 cr an hour"),
    ] {
        assert!(intro.contains(&terms), "{terms}: {intro}");
    }
    let help = include_str!("../../../../docs/help/quests.md");
    let help = help.split_whitespace().collect::<Vec<_>>().join(" ");
    let costs = format!("lease costs {lease} cr, and a deposit of {deposit} cr that you get back");
    for terms in [storage_terms(847).replace("it is", "an order is"), costs] {
        assert!(help.contains(&terms), "{terms}");
    }
    no_refused_writes(&rig.tw);
}
