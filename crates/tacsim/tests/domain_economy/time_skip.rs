//! **`@tacsim/time skip`: staff let the clock run ahead**, over the composed lane (`driving_rig`'s keyed
//! world) at the live rate, second by second as the world loop spends them: the ticks of the second, the
//! production that came due, and everything staged landed.
//!
//! **Seeds**: the captains' money and the metal ore in one hold. Every other act is the command that a
//! player or staff type. The skip itself, its refusals at a fight and a restart in its middle are held
//! where they live: `mush_core::clock`, `tacsim::time_skip` and `mush_server`'s world task.

use mush_core::{GOD, ObjId};
use mush_economy::{EconomyStore, Obligation};
use tacsim::services::escort::{self, EscortStage};

use crate::driving_rig::{
    Rig, board, command, file_and_launch, hold_pool, hold_vault_of, ic_now, land_quietly,
    lease_one, load, prospector, run, seed_hold, set_rate, stocked, to_ic, world_rate,
};
use crate::ex4_charges::broke_owner;
use crate::pl2_producers::{contract, mint, order_of, produce, pump, works, works_fire};

const IC_DAY: i64 = 86_400;
const IC_HOUR: i64 = 3_600;

/// One real second, and what `who` heard in it. The clock never goes back.
fn second(rig: &mut Rig, who: ObjId) -> String {
    let (before, now) = (ic_now(&rig.tw), rig.tw.world().now() + 1);
    rig.tw.set_now(now);
    let events = rig.tw.fire_due(now * 1_000);
    let _ = pump(rig);
    produce(rig);
    assert!(ic_now(&rig.tw) > before, "the clock goes on");
    let calendar = rig.tw.world().game_clock().ic_unix(now);
    assert_eq!(calendar, ic_now(&rig.tw), "one clock for everybody");
    rig.tw.seen_by(&events, who).join("\n")
}

fn skips(rig: &Rig) -> bool {
    rig.tw.world().world_timeline().skip().is_some()
}

/// Skip `span`, watching each second: the seconds that it took.
fn skip(rig: &mut Rig, span: &str, mut each: impl FnMut(&mut Rig)) -> i64 {
    let said = run(&mut rig.tw, GOD, &format!("@tacsim/time skip={span} go"));
    assert!(said.contains("Staff move the game's clock ahead"), "{said}");
    let mut took = 0;
    while skips(rig) {
        let _ = second(rig, GOD);
        each(rig);
        took += 1;
    }
    took
}

/// **What waits for the clock comes due inside a skip, at its own instant**: a work order that runs goes
/// on through it and can be collected, a voyage docks, and the Co-op enrolls right after.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_work_order_and_a_voyage_come_due_inside_a_skip() {
    let mut rig = stocked();
    let (captain, row) = prospector(&mut rig, "Okafor", 1, "Slag Wren");
    mint(&mut rig, captain);
    set_rate(&mut rig.tw, 24);
    let generations = rig.tw.world().world_timeline().epochs().len();
    let hold = hold_vault_of(&rig.tw, &row);
    seed_hold(&mut rig, &row, "metal_ore", 50, 7_901);

    let booked = works(&mut rig, captain, "+works/order metals 5", 1);
    let id = crate::pl5_escrow::booked(&booked);
    let line = format!("+works/deliver {id}=metal_ore 50");
    let _ = works(&mut rig, captain, &line, 1);
    let state = |rig: &mut Rig| *order_of(rig, id).expect("the order").state();
    for _ in 0..20 {
        if state(&mut rig) == mush_industry::WorkOrderState::Running {
            break;
        }
        let _ = works_fire(&mut rig);
    }
    let order = order_of(&mut rig, id).expect("the order");
    let schedule = order.schedule().expect("it runs");
    let units = i64::try_from(schedule.total_units()).expect("units");
    let done = schedule.started().at + units * IC_HOUR;
    assert!(ic_now(&rig.tw) < done, "it still runs");

    let preview = run(&mut rig.tw, GOD, "@tacsim/time skip=1h");
    assert!(
        preview
            .contains("A skip of 1.0 IC days saves 1 h 0 min of waiting and takes under a minute"),
        "{preview}"
    );
    assert!(preview.contains("Comes due: 1 work order;"), "{preview}");
    assert!(!skips(&rig), "a preview moves nothing");
    let from = ic_now(&rig.tw);
    let mut delivered = None;
    let took = skip(&mut rig, "1h", |rig| {
        delivered = delivered.or(contract(rig, id).delivered_ic);
    });
    assert_eq!(took, 24, "an IC hour a second");
    assert_eq!(ic_now(&rig.tw), from + IC_DAY, "to the second");
    let delivered = delivered.expect("delivered while the clock ran ahead");
    // The works' arm looks at an order on the port's tick, every five seconds.
    let late = delivered - done;
    assert!((0..=12 * IC_HOUR).contains(&late), "{late} IC seconds late");
    let preview = run(&mut rig.tw, GOD, "@tacsim/time skip=30 ic days");
    assert!(
        preview.contains("Runs out for players: 1 free storage; the first (free storage) in 27."),
        "{preview}"
    );
    let mut collected = String::new();
    for _ in 0..12 {
        collected = works(&mut rig, captain, &format!("+works/collect {id}"), 2);
        if collected.contains(tacsim::port::works::INTO_HOLD) {
            break;
        }
    }
    assert!(
        collected.contains(tacsim::port::works::INTO_HOLD),
        "{collected}"
    );
    assert_eq!(hold_pool(&mut rig.tw, hold, "metals"), 20);

    // The voyage, by the ticket that the pilot was given.
    load(&mut rig, &row, 60, 40, 9_301);
    board(&mut rig, captain);
    let hull = ObjId(row.hull);
    let ticket = file_and_launch(&mut rig, captain, hull, "+ship/undock luna");
    let arrival = ticket.plan.depart_ic + ticket.plan.total_s;
    let left = arrival - ic_now(&rig.tw);
    assert!(left > IC_DAY, "a voyage of days: {left}");
    let span = format!("{} ic days", left / IC_DAY + 1);
    let preview = run(&mut rig.tw, GOD, &format!("@tacsim/time skip={span}"));
    assert!(preview.contains("the first (voyage) in "), "{preview}");
    let docked = |rig: &Rig| {
        let berth = tacsim::port::ship::berth_of(rig.tw.world(), hull);
        matches!(berth, tacsim::port::ship::Berth::Docked { .. })
    };
    let mut at = None;
    let _ = skip(&mut rig, &span, |rig| {
        if at.is_none() && docked(rig) {
            at = Some(ic_now(&rig.tw));
        }
    });
    let at = at.expect("she docked while the clock ran ahead");
    assert!((0..IC_HOUR).contains(&(at - arrival)), "{arrival} {at}");

    // The rate and the generation are what they were, so the desk is open.
    let timeline = rig.tw.world().world_timeline();
    assert_eq!((world_rate(&rig.tw), timeline.pace()), (24, 24));
    assert_eq!(timeline.epochs().len(), generations);
    let _ = prospector(&mut rig, "Rook", 2, "Tin Lark");
}

/// **What a player loses while they are away is counted before the skip**: a haul that they took, their
/// license and their rig lease.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn the_preview_counts_what_runs_out_for_players() {
    let mut rig = stocked();
    let (captain, _) = prospector(&mut rig, "Okafor", 1, "Slag Wren");
    lease_one(&mut rig, captain);
    set_rate(&mut rig.tw, 24);
    let quiet = "No player's goods to collect, haul, license or rig lease runs out.";
    let preview = run(&mut rig.tw, GOD, "@tacsim/time skip=30 ic days");
    assert!(preview.contains(quiet), "{preview}");

    // The license and the lease run 168 IC days.
    let near = ic_now(&rig.tw) + 150 * IC_DAY;
    let _ = to_ic(&mut rig, near);
    let shipper = crate::ex6_haul::shipper(&mut rig);
    let job = crate::ex6_haul::post(&mut rig, shipper).contract;
    let line = format!("+haul/accept {job} go");
    let account = crate::ex6_haul::account(&rig, captain);
    crate::ex6_haul::mint(&mut rig, account, 10_000_000);
    let taken = run(&mut rig.tw, captain, &line);
    assert!(taken.contains("You take haul"), "{taken}");
    let _ = pump(&mut rig);
    let preview = run(&mut rig.tw, GOD, "@tacsim/time skip=30 ic days");
    let counted = "Runs out for players: 1 haul, 1 license, 1 rig lease; the first (";
    assert!(preview.contains(counted), "{preview}");
}

/// Two ships at Ceres, and an escort of the first to Stickney that the second has taken: poster, ship,
/// guard, escort and the job. Both are loaded and manned.
fn escorted(rig: &mut Rig) -> (ObjId, ObjId, ObjId, ObjId, u64) {
    let (poster, row) = prospector(rig, "Poster", 91, "Ward");
    let (guard, guard_row) = prospector(rig, "Guard", 92, "Sentry");
    let (hull, with) = (ObjId(row.hull), ObjId(guard_row.hull));
    let line = format!("+escort/post #{} to=stickney fee=300 go", hull.0);
    let posted = run(&mut rig.tw, poster, &line);
    assert!(posted.contains("posted"), "{posted}");
    let jobs = escort::escorts(rig.tw.world());
    let contract = jobs.iter().find(|j| j.poster == poster).expect("the job");
    let contract = contract.contract;
    let line = format!("+escort/accept {contract} with=#{} go", with.0);
    let took = run(&mut rig.tw, guard, &line);
    assert!(took.contains("You take escort"), "{took}");
    let _ = pump(rig);
    set_rate(&mut rig.tw, 24);
    load(rig, &row, 60, 40, 9_401);
    load(rig, &guard_row, 60, 40, 9_501);
    board(rig, poster);
    board(rig, guard);
    (poster, hull, guard, with, contract)
}

/// `who` clears for Stickney. The port launches the ship within some seconds.
fn clear(rig: &mut Rig, who: ObjId) {
    let (said, queued) = command(rig, who, "+ship/undock stickney");
    assert!(said.contains("Clearance filed for "), "{said}");
    land_quietly(rig, &queued);
}

fn under_way(rig: &Rig, hull: ObjId) -> bool {
    let berth = tacsim::port::ship::berth_of(rig.tw.world(), hull);
    matches!(berth, tacsim::port::ship::Berth::UnderWay)
}

const REFUSED: &str = "The clock cannot skip now. The escort of the Ward is under way.";

fn preview(rig: &mut Rig) -> String {
    run(&mut rig.tw, GOD, "@tacsim/time skip=6h")
}

/// **A skip and an escort under way exclude each other.** One that waits at the berth holds up no skip.
/// When the ship launches, the skip ends before another hour goes by, so the escort that sets out some
/// seconds after her flies with her and is paid. Once it is judged the clock may skip again.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_skip_ends_when_an_escorted_ship_launches_and_waits_until_the_escort_is_judged() {
    let mut rig = stocked();
    let (poster, hull, guard, with, contract) = escorted(&mut rig);
    let said = run(&mut rig.tw, GOD, "@tacsim/time skip=20 ic days go");
    assert!(said.contains("Staff move the game's clock ahead"), "{said}");
    for _ in 0..3 {
        let _ = second(&mut rig, GOD);
    }
    assert!(skips(&rig), "both lie at the berth");

    clear(&mut rig, poster);
    let hers = ic_now(&rig.tw);
    let told = second(&mut rig, GOD);
    assert!(!skips(&rig));
    assert_eq!(ic_now(&rig.tw), hers + 24, "no hour went by");
    assert!(
        told.contains("It ended early. The escort of the Ward is under way."),
        "{told}"
    );
    for _ in 0..12 {
        let _ = second(&mut rig, GOD);
    }
    assert!(under_way(&rig, hull) && !under_way(&rig, with));
    let said = preview(&mut rig);
    assert!(said.contains(REFUSED), "{said}");
    clear(&mut rig, guard);
    for _ in 0..12 {
        let _ = second(&mut rig, GOD);
    }
    assert!(under_way(&rig, with));

    let job = |rig: &Rig| escort::escort_of(rig.tw.world(), contract).expect("the job");
    for _ in 0..400 {
        let next = ic_now(&rig.tw) + IC_HOUR;
        let _ = to_ic(&mut rig, next);
        if job(&rig).stage != EscortStage::Watching {
            break;
        }
        let said = preview(&mut rig);
        assert!(said.contains(REFUSED), "{said}");
    }
    let ended = job(&rig);
    let kept = matches!(ended.stage, EscortStage::Kept | EscortStage::Closed);
    assert!(kept && ended.why.is_none(), "{ended:?}");
    let said = preview(&mut rig);
    assert!(said.contains("saves 6 h 0 min"), "{said}");
}

/// **An escort that sets out ahead of its ship** ends a skip as well, or she could not leave together
/// with it any more. When it is too late for that, the clock may skip.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_skip_ends_when_an_escort_sets_out_ahead_of_its_ship() {
    let mut rig = stocked();
    let (_, _, guard, with, contract) = escorted(&mut rig);
    let _ = run(&mut rig.tw, GOD, "@tacsim/time skip=20 ic days go");
    let _ = second(&mut rig, GOD);
    clear(&mut rig, guard);
    let its = ic_now(&rig.tw);
    for _ in 0..12 {
        let _ = second(&mut rig, GOD);
        assert!(!skips(&rig));
        let said = preview(&mut rig);
        assert!(said.contains(REFUSED), "{said}");
    }
    assert!(under_way(&rig, with));
    let _ = to_ic(&mut rig, its + escort::TOGETHER_IC + 60);
    let job = escort::escort_of(rig.tw.world(), contract).expect("the job");
    assert_eq!(job.stage, EscortStage::Taken);
    let said = preview(&mut rig);
    assert!(said.contains("saves 6 h 0 min"), "{said}");
}

/// **An escort posted for a haul** is bound to the hauler's ship only at the port's next fire after the
/// goods are aboard. If she or the escort clears before that, the skip ends all the same.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_skip_ends_when_a_ship_clears_before_a_hauls_escort_is_bound_to_her() {
    for escort_first in [false, true] {
        let mut rig = stocked();
        let shipper = crate::ex6_haul::shipper(&mut rig);
        let haul = crate::ex6_haul::post(&mut rig, shipper).contract;
        let line = format!("+escort/post haul={haul} fee=300 go");
        let posted = run(&mut rig.tw, shipper, &line);
        assert!(posted.contains("posted"), "{posted}");
        let jobs = escort::escorts(rig.tw.world());
        let contract = jobs.iter().find(|j| j.haul == Some(haul)).expect("the job");
        let contract = contract.contract;
        let (guard, guard_row) = prospector(&mut rig, "Guard", 92, "Sentry");
        let (hauler, row) = prospector(&mut rig, "Hauler", 93, "Ward");
        let line = format!("+escort/accept {contract} with=#{} go", guard_row.hull);
        let took = run(&mut rig.tw, guard, &line);
        assert!(took.contains("You take escort"), "{took}");
        let _ = pump(&mut rig);
        let account = crate::ex6_haul::account(&rig, hauler);
        crate::ex6_haul::mint(&mut rig, account, 10_000_000);
        set_rate(&mut rig.tw, 24);
        load(&mut rig, &row, 60, 40, 9_601);
        load(&mut rig, &guard_row, 60, 40, 9_701);
        board(&mut rig, hauler);
        board(&mut rig, guard);

        let _ = run(&mut rig.tw, GOD, "@tacsim/time skip=20 ic days go");
        let _ = second(&mut rig, GOD);
        let took = run(&mut rig.tw, hauler, &format!("+haul/accept {haul} go"));
        assert!(took.contains("You take haul"), "{took}");
        let _ = pump(&mut rig);
        clear(&mut rig, if escort_first { guard } else { hauler });
        let job = |rig: &Rig| escort::escort_of(rig.tw.world(), contract).expect("the job");
        assert_eq!(job(&rig).protected, escort::UNBOUND);
        assert!(skips(&rig));
        let cleared = ic_now(&rig.tw);
        let told = second(&mut rig, GOD);
        assert!(!skips(&rig), "escort first: {escort_first}");
        assert_eq!(ic_now(&rig.tw), cleared + 24, "no hour went by");
        assert!(
            told.contains("It ended early. The escort of the Ward is under way."),
            "{told}"
        );

        clear(&mut rig, if escort_first { hauler } else { guard });
        for _ in 0..12 {
            let _ = second(&mut rig, GOD);
        }
        let job = job(&rig);
        assert_eq!(job.protected, ObjId(row.hull));
        assert_eq!(job.stage, EscortStage::Watching);
        assert!(job.watch.is_some_and(|watch| watch.was_near), "together");
    }
}

/// What every account holds, and where every debt stands.
fn books(rig: &Rig) -> (Vec<(u64, i64)>, Vec<Obligation>) {
    let economy = rig.tw.world().module_state::<EconomyStore>();
    let books = economy.expect("the economy").snapshot();
    let accounts = books.accounts().map(|a| (a.id.0, a.posted_balance.minor()));
    (accounts.collect(), books.obligations().cloned().collect())
}

/// **Six days of a skip are six days**: every daily charge falls once a day, none is lost and none is
/// taken twice, and the ports' daily rounds leave the same money in every account as in a world whose
/// clock ran those days at an hour a second.
#[test]
fn six_days_of_a_skip_charge_what_six_days_do() {
    let world = |days: &dyn Fn(&mut Rig)| {
        let mut rig = stocked();
        let (who, hull, _) = broke_owner(&mut rig);
        let berth = |rig: &Rig| {
            let ns = tacsim::port::berth::berth_namespace("ceres_port", hull);
            let whose = mush_org::PrincipalId::Object(who);
            let debts = mush_economy::player_obligations_of(rig.tw.world(), &whose, &ns);
            let mut debts = debts.into_iter().filter(|o| o.schedule.cadence.is_some());
            debts.next().expect("her berth")
        };
        let (before, from) = (berth(&rig), ic_now(&rig.tw));
        days(&mut rig);
        assert_eq!(ic_now(&rig.tw), from + 6 * IC_DAY);
        // The sweep runs every half minute and lays one missed day to a debt each time, so the last of
        // them come a little after the skip.
        for _ in 0..90 {
            let _ = second(&mut rig, GOD);
        }
        let after = berth(&rig);
        assert_eq!(after.missed_total, before.missed_total + 6, "once a day");
        assert_eq!(
            after.schedule.next_due,
            before.schedule.next_due + 6 * IC_DAY
        );
        rig
    };
    let skipped = world(&|rig| assert_eq!(skip(rig, "6h", |_| {}), 144));
    let fast = world(&|rig| {
        set_rate(&mut rig.tw, 3_600);
        for _ in 0..144 {
            let _ = second(rig, GOD);
        }
        set_rate(&mut rig.tw, 24);
    });
    let ((money, debts), (fast_money, fast_debts)) = (books(&skipped), books(&fast));
    assert_eq!(money, fast_money);
    assert_eq!(debts.len(), fast_debts.len());
    for (debt, fast) in debts.iter().zip(&fast_debts) {
        assert_eq!(debt.schedule, fast.schedule, "{debt:?}");
        assert_eq!(debt.periods_settled, fast.periods_settled, "{debt:?}");
        assert_eq!(debt.missed_total, fast.missed_total, "{debt:?}");
    }
}

/// `who` leaves the game and logs in again: what they hear then.
fn back_again(rig: &mut Rig, who: ObjId) -> String {
    crate::orders::disconnect(&mut rig.tw, who);
    let events = rig.tw.connect(who);
    rig.tw.seen_by(&events, who).join("\n")
}

/// **Who may, when not, and who hears of it.** A refusal changes nothing. Whoever logs in on the way is
/// told what is left.
#[test]
fn a_skip_is_for_staff_and_is_told_to_everybody_once_at_each_end() {
    let mut rig = stocked();
    set_rate(&mut rig.tw, 24);
    let ann = rig.tw.spawn_player("Ann");
    let refused = |rig: &mut Rig, who, line: &str, why: &str| {
        let before = rig.tw.world().world_timeline().clone();
        let said = run(&mut rig.tw, who, line);
        assert!(said.contains(why), "{line}: {said}");
        assert_eq!(rig.tw.world().world_timeline(), &before, "{line}");
    };
    refused(&mut rig, ann, "@tacsim/time skip=6h go", "Only staff");
    refused(&mut rig, ann, "@tacsim/time skip=stop", "Only staff");
    for line in ["skip", "skip=", "skip=six", "skip=go", "skip=0h go"] {
        let line = format!("@tacsim/time {line}");
        refused(&mut rig, GOD, &line, "Usage: @tacsim/time skip=");
    }
    let long = "@tacsim/time skip=31 ic days go";
    refused(&mut rig, GOD, long, "at most 30.0 IC days");
    refused(&mut rig, GOD, "@tacsim/time skip=stop", "no skip runs");
    let preview = run(&mut rig.tw, GOD, "@tacsim/time skip=6 IC days");
    assert!(preview.contains("saves 6 h 0 min"), "{preview}");
    assert!(
        preview.contains("Online besides you (1): Ann."),
        "{preview}"
    );

    let _ = run(&mut rig.tw, GOD, "@tacsim/time freeze");
    refused(&mut rig, GOD, "@tacsim/time skip=6h go", "is frozen");
    let _ = run(&mut rig.tw, GOD, "@tacsim/time resume");

    let events = rig.tw.run(GOD, "@tacsim/time skip=6h go");
    let mut heard = vec![rig.tw.seen_by(&events, ann).join("\n")];
    for line in ["skip=1h go", "freeze", "rate=48"] {
        let line = format!("@tacsim/time {line}");
        refused(&mut rig, GOD, &line, "is skipping ahead");
    }
    heard.push(second(&mut rig, ann));
    let shown = run(&mut rig.tw, GOD, "@tacsim/time show");
    assert!(shown.contains("skip: the clock runs ahead to "), "{shown}");
    assert!(shown.contains("; 5.9 IC days left"), "{shown}");
    let said = back_again(&mut rig, ann);
    let line = "clock ahead: 5.9 IC days are left, which takes 2 min.";
    assert!(said.contains(line), "{said}");
    let here = ic_now(&rig.tw);
    let events = rig.tw.run(GOD, "@tacsim/time skip=stop");
    heard.push(rig.tw.seen_by(&events, ann).join("\n"));
    let said = rig.tw.seen_by(&events, GOD).join("\n");
    assert!(
        said.contains("Your skip is over: 1.0 IC hours have passed."),
        "{said}"
    );
    assert_eq!(ic_now(&rig.tw), here, "it stands where it was stopped");
    let _ = second(&mut rig, ann);
    assert_eq!(ic_now(&rig.tw), here + 24);
    let said = back_again(&mut rig, ann);
    assert!(!said.contains("clock ahead"), "{said}");

    // And one that runs to its end by itself.
    let events = rig.tw.run(GOD, "@tacsim/time skip=2 ic hours go");
    heard.push(rig.tw.seen_by(&events, ann).join("\n"));
    let mut told = String::new();
    for _ in 0..4 {
        let now = rig.tw.world().now() + 1;
        rig.tw.set_now(now);
        let events = rig.tw.fire_due(now * 1_000);
        heard.push(rig.tw.seen_by(&events, ann).join("\n"));
        told += &rig.tw.seen_by(&events, GOD).join("\n");
    }
    assert!(told.contains("Your skip is over: 2.0 IC hours"), "{told}");
    let heard = heard.join("\n");
    for (line, times) in [
        ("GAME: Staff move the game's clock ahead", 2),
        ("GAME: The game's clock runs at its usual pace again.", 2),
        ("Your skip is over", 0),
    ] {
        assert_eq!(heard.matches(line).count(), times, "{line}: {heard}");
    }
}
