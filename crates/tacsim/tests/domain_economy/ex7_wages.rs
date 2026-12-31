//! **Doc 48 cut EX.7 — crew wages and crew for hire** (Q-48-14, -33, -54), over the composed
//! lane (`driving`'s rig) at the live rate, 24:1, where an IC day is one real hour.
//!
//! 1. **A wage paid:** a captain hires Ceres' rating and officer through `+sortie/crew`; each
//!    hire owes 10 cr or 20 cr an IC day to the hiring port's authority, paid from her account
//!    day by day, and `+sortie/contract` shows it.
//! 2. **A wage missed under grace:** a broke captain's hire misses its days. They accrue as
//!    arrears and the wage stays in grace, the contract standing; once she is funded the
//!    arrears are paid.
//! 3. **A player lists themselves for crew hire:** `+sortie/available` puts them on the port's
//!    job board, as a technician among their duties, until they withdraw.
//! 4. **The short accept:** `+sortie/hire #<npc>` hires at the terms `+sortie/crew` last showed
//!    the captain; unread, or changed by staff since she read them, it is refused and nothing
//!    is queued, so she still accepts exactly the terms she read.
//!
//! **What is a fixture.** The captains' money (minted by staff); the hires, the wages and the
//! board are the production path, and the clock runs at the live rate.

use mush_core::ObjId;
use mush_economy::{AccountId, Obligation, ObligationStatus};
use mush_org::PrincipalId;

use crate::driving_rig::{
    Rig, command, land_composed, pilot, port_map, run, set_rate, stocked, sweep, teleport,
};
use crate::hull_resale_ex2::{account_of, balance, captain, mint};

/// **A captain at Ceres with her own credit account**: a Co-op charter (her enrolment opens the
/// account), so she also pays her charter's berth, which [`berth_paid`] reads.
pub(crate) fn employer(rig: &mut Rig, name: &str, seed: i64, hull: &str) -> ObjId {
    captain(rig, name, seed, hull).0
}

/// What `who` has paid in berth so far, minor units.
pub(crate) fn berth_paid(rig: &Rig, who: ObjId) -> i64 {
    crate::driving_rig::berth_paid(rig.tw.world(), &PrincipalId::Object(who))
}

/// Staff take `who`'s whole balance away: a captain who cannot pay.
pub(crate) fn broke(rig: &mut Rig, who: ObjId) {
    let account = account_of(rig, who);
    let left = balance(rig, account);
    let sink = port_map(&rig.tw, "ceres_port")
        .treasury
        .expect("a treasury");
    if left > 0 {
        let out = run(
            &mut rig.tw,
            mush_core::GOD,
            &format!("@econ/pay {}={sink} {left}", account.0),
        );
        assert!(!out.contains("Usage"), "{out}");
    }
    assert_eq!(balance(rig, account), 0);
}

/// An IC day at 24:1, real seconds.
pub(crate) const IC_DAY_REAL: i64 = 3_600;
/// The shipped rating, a unit operator.
pub(crate) const MENDES: &str = "Ilya Mendes";
/// The shipped officer, a detachment commander.
pub(crate) const OKONKWO: &str = "Sana Okonkwo";

/// The NPC named `name`.
pub(crate) fn npc(rig: &Rig, name: &str) -> ObjId {
    rig.tw
        .world()
        .iter()
        .find(|o| o.kind == mush_core::ObjKind::Npc && o.name.as_str() == name)
        .map(|o| o.id)
        .unwrap_or_else(|| panic!("{name} stands in the world"))
}

/// The port authority's account at Ceres, which keeps the hiring hall.
pub(crate) fn authority(rig: &Rig) -> AccountId {
    let map = port_map(&rig.tw, "ceres_port");
    let row = map
        .orgs
        .iter()
        .find(|(id, _)| id.as_str() == "freeport_registry")
        .map(|(_, row)| row.clone())
        .expect("Ceres' authority");
    AccountId(row.account.expect("its account"))
}

/// **Hire `who`'s `npc`** where the NPC stands, through the line `+sortie/crew` prints; what the
/// offers said.
pub(crate) fn hire(rig: &mut Rig, who: ObjId, npc: ObjId) -> String {
    let room = rig
        .tw
        .world()
        .get(npc)
        .and_then(|o| o.location)
        .expect("the crew member stands in a room");
    teleport(&mut rig.tw, who, room);
    let offers = run(&mut rig.tw, who, "+sortie/crew");
    let accept = offers
        .lines()
        .find_map(|line| {
            line.trim()
                .strip_prefix("Accept: ")
                .filter(|line| *line == format!("+sortie/hire #{}", npc.0))
        })
        .unwrap_or_else(|| panic!("#{} is on offer: {offers}", npc.0))
        .to_owned();
    let (said, queued) = command(rig, who, &accept);
    assert_eq!(queued.len(), 1, "one hire: {said}");
    land_composed(rig, &queued[0]).expect("the hire lands");
    offers
}

/// `npc`'s wage, as `who` owes it.
pub(crate) fn wage(rig: &Rig, who: ObjId, npc: ObjId) -> Option<Obligation> {
    let ns = tacsim::detachment::crew::wages::wage_namespace(npc);
    mush_economy::player_obligations_of(rig.tw.world(), &PrincipalId::Object(who), &ns)
        .into_iter()
        .find(|o| o.schedule.cadence.is_some())
}

/// One IC day at 24:1: every tick fires once.
pub(crate) fn day(rig: &mut Rig) {
    sweep(&mut rig.tw, IC_DAY_REAL);
}

/// **A wage paid**: the rating's 10 cr and the officer's 20 cr an IC day go from the captain to
/// Ceres' authority, day by day, and her contract shows it.
#[test]
fn ex7_a_hire_is_paid_its_wage_by_the_ic_day() {
    let mut rig = stocked();
    let who = employer(&mut rig, "Employer", 1, "Salt Moth");
    mint(&mut rig, who, 100_000);
    set_rate(&mut rig.tw, 24);
    let (mendes, okonkwo) = (npc(&rig, MENDES), npc(&rig, OKONKWO));
    let offers = hire(&mut rig, who, mendes);
    assert!(offers.contains("; wage 10.00cr an IC day"), "{offers}");
    assert!(
        offers.contains(
            "A hire's wage is 10.00cr an IC day for a rating and 20.00cr for an officer, paid to the hiring port."
        ),
        "{offers}"
    );
    let _ = hire(&mut rig, who, okonkwo);
    sweep(&mut rig.tw, 60);

    let rating = wage(&rig, who, mendes).expect("the rating's wage is charged");
    let officer = wage(&rig, who, okonkwo).expect("the officer's wage is charged");
    assert_eq!(rating.amount.minor(), 1_000, "10 cr an IC day");
    assert_eq!(officer.amount.minor(), 2_000, "20 cr an IC day");
    let hall = authority(&rig);
    for o in [&rating, &officer] {
        assert_eq!(
            o.credit_account, hall,
            "paid to the hiring port's authority"
        );
        assert_eq!(
            o.debit_account,
            account_of(&rig, who),
            "from her own account"
        );
        assert!(
            o.grace.allowance() >= mush_economy::PLAYER_OWED_MIN_GRACE,
            "EX.4's grace: at least 28 periods"
        );
    }

    let (mine, theirs) = (balance(&rig, account_of(&rig, who)), balance(&rig, hall));
    let berthed = berth_paid(&rig, who);
    for _ in 0..3 {
        day(&mut rig);
    }
    let rating = wage(&rig, who, mendes).expect("the rating's wage");
    let officer = wage(&rig, who, okonkwo).expect("the officer's wage");
    assert_eq!(rating.settled_total, 3, "three IC days paid: {rating:?}");
    assert_eq!(officer.settled_total, 3, "three IC days paid: {officer:?}");
    assert_eq!(rating.missed_total + officer.missed_total, 0);
    // Her charter's berth at Ceres is paid to the same authority over the same days.
    let berth = berth_paid(&rig, who) - berthed;
    assert_eq!(
        balance(&rig, account_of(&rig, who)),
        mine - 3 * 3_000 - berth,
        "30 cr a day for the two, beside her berth"
    );
    assert_eq!(
        balance(&rig, hall),
        theirs + 3 * 3_000 + berth,
        "the hall is paid"
    );

    let contract = run(
        &mut rig.tw,
        who,
        &format!("+sortie/contract #{}", okonkwo.0),
    );
    assert!(
        contract.contains("Wage: 20.00cr an IC day to ")
            && contract.contains("; 0.00cr in arrears."),
        "{contract}"
    );
}

/// **A wage missed under grace**: a broke captain's rating accrues each missed IC day as arrears,
/// the wage stays in grace and the contract stands; funded, she pays the arrears.
#[test]
fn ex7_a_missed_wage_accrues_under_grace_and_is_paid_once_funded() {
    let mut rig = stocked();
    let who = employer(&mut rig, "Broke", 2, "Red Moth");
    broke(&mut rig, who);
    set_rate(&mut rig.tw, 24);
    let mendes = npc(&rig, MENDES);
    let _ = hire(&mut rig, who, mendes);
    sweep(&mut rig.tw, 60);
    assert_eq!(balance(&rig, account_of(&rig, who)), 0, "she cannot pay");
    assert!(wage(&rig, who, mendes).is_some(), "her wage is charged");

    for _ in 0..40 {
        if wage(&rig, who, mendes).is_some_and(|o| o.missed_total >= 5) {
            break;
        }
        day(&mut rig);
    }
    let o = wage(&rig, who, mendes).expect("the wage");
    assert_eq!(o.missed_total, 5, "five IC days missed");
    assert!(
        matches!(o.status, ObligationStatus::Grace { .. }),
        "in grace, not delinquent: {:?}",
        o.status
    );
    let arrears = tacsim::detachment::crew::wages::arrears_of(rig.tw.world(), who, mendes);
    assert_eq!(arrears, 5_000, "50 cr in arrears");
    // The contract stands: a missed wage never unhires.
    let contract = run(&mut rig.tw, who, &format!("+sortie/contract #{}", mendes.0));
    assert!(contract.contains("Crew contract"), "{contract}");
    assert!(contract.contains("; 50.00cr in arrears."), "{contract}");

    // Funded, she pays the arrears in the next fire, and the day's wage.
    mint(&mut rig, who, 100_000);
    day(&mut rig);
    assert_eq!(
        tacsim::detachment::crew::wages::arrears_of(rig.tw.world(), who, mendes),
        0,
        "the arrears are paid"
    );
    let o = wage(&rig, who, mendes).expect("the wage");
    assert_eq!(o.missed_total, 5, "nothing more missed");
    assert!(o.settled_total >= 1, "the day's wage is paid: {o:?}");
}

/// **A player lists themselves for crew hire**: on the port's board while they stand there, as a
/// technician among their duties; gone when they withdraw.
#[test]
fn ex7_a_player_lists_themselves_for_crew_hire_on_the_board() {
    let mut rig = stocked();
    let who = pilot(&mut rig, "Hand", 3);
    let listed = run(&mut rig.tw, who, "+sortie/available technician,mining");
    assert!(
        listed.contains("Listed for crew hire: rating (mining, technician) at ")
            && listed.contains(", asking 10.00cr an IC day."),
        "{listed}"
    );
    let board = run(&mut rig.tw, who, "+market/jobs crew market=ceres");
    assert!(
        board.contains("Crew: rating for hire (mining, technician). Pays 10.00cr to open."),
        "{board}"
    );
    assert!(
        board.contains("paid by the IC day; posted by Hand. Take it: page Hand"),
        "{board}"
    );
    let shown = run(&mut rig.tw, who, "+sortie/available");
    assert!(shown.contains("shown there on its board."), "{shown}");
    assert!(
        run(&mut rig.tw, who, "+sortie/available pilot").contains("Usage: +sortie/available"),
        "an unknown duty is refused"
    );

    // An officer's listing asks the officer's wage.
    let officer = run(&mut rig.tw, who, "+sortie/available combat officer");
    assert!(
        officer.contains("officer (combat)") && officer.contains("20.00cr"),
        "{officer}"
    );
    let board = run(&mut rig.tw, who, "+market/jobs crew market=ceres");
    assert!(
        board.contains("Crew: officer for hire (combat). Pays 20.00cr to open."),
        "{board}"
    );

    // Withdrawn, the board is empty of them.
    let gone = run(&mut rig.tw, who, "+sortie/unavailable");
    assert!(
        gone.contains("You are no longer listed for crew hire."),
        "{gone}"
    );
    let board = run(&mut rig.tw, who, "+market/jobs crew market=ceres");
    assert!(!board.contains("posted by Hand"), "{board}");
    assert!(
        run(&mut rig.tw, who, "+sortie/unavailable").contains("You are not listed for crew hire."),
        "nothing left to withdraw"
    );
}

/// **Review 53a B-222: the `#` mark is `+sortie/crew`'s own answer.** A person for hire has it for
/// everyone in the room; once hired, though they still stand there, nobody sees it and the list
/// leaves them out.
#[test]
fn ex7_a_hired_hand_loses_the_mark_over_them() {
    let mut rig = stocked();
    let who = employer(&mut rig, "Employer", 1, "Salt Moth");
    mint(&mut rig, who, 100_000);
    let other = employer(&mut rig, "Rival", 2, "Red Moth");
    let mendes = npc(&rig, MENDES);
    let room = rig
        .tw
        .world()
        .get(mendes)
        .and_then(|o| o.location)
        .expect("Mendes stands in the Slack Line");
    for captain in [who, other] {
        teleport(&mut rig.tw, captain, room);
        let mark = crate::support::mark_over(&mut rig.tw, captain, mendes).expect("a mark");
        assert_eq!(mark["marker"], "crew_hire", "{mark}");
        assert!(
            mark["title"]
                .as_str()
                .is_some_and(|line| line.starts_with("Available for crew (")),
            "{mark}"
        );
        let offers = run(
            &mut rig.tw,
            captain,
            mark["command"].as_str().expect("a command"),
        );
        assert!(offers.contains(MENDES), "{offers}");
    }

    hire(&mut rig, who, mendes);
    assert_eq!(
        rig.tw.world().get(mendes).and_then(|o| o.location),
        Some(room),
        "Mendes has not boarded yet"
    );
    for captain in [who, other] {
        assert_eq!(
            crate::support::mark_over(&mut rig.tw, captain, mendes),
            None
        );
        let offers = run(&mut rig.tw, captain, "+sortie/crew");
        assert!(!offers.contains(MENDES), "{offers}");
    }
}

/// **The short accept**: `+sortie/hire #<npc>` hires at the terms `+sortie/crew` last showed this
/// captain. Before she has read them it is refused; after staff change the offer it is refused
/// until she reads it again, and then it hires at the changed terms (here by the NPC's name). The
/// long form, `#<npc>=<terms hash>`, is not printed.
#[test]
fn ex7_the_short_accept_hires_only_the_terms_that_were_read() {
    use tacsim::detachment::crew::OFFER_ATTR;
    let mut rig = stocked();
    let who = employer(&mut rig, "Employer", 1, "Salt Moth");
    mint(&mut rig, who, 100_000);
    let mendes = npc(&rig, MENDES);
    let room = rig
        .tw
        .world()
        .get(mendes)
        .and_then(|o| o.location)
        .expect("Mendes stands in the Slack Line");
    teleport(&mut rig.tw, who, room);
    let short = format!("+sortie/hire #{}", mendes.0);
    // What stands in `panel.offers` of him (doc 53 unit CL.10a): the terms that she read, and only
    // while they are his.
    let standing = |rig: &mut Rig| -> Vec<String> {
        let offers = rig.tw.panel_offers(who).into_iter();
        let commands = offers.map(|offer| offer["command"].as_str().expect("a command").to_owned());
        commands.filter(|line| line.starts_with(&short)).collect()
    };

    let (said, queued) = command(&mut rig, who, &short);
    assert!(queued.is_empty(), "nothing hired unread: {said}");
    assert!(
        said.contains(
            "Read +sortie/crew first: +sortie/hire accepts the terms it last showed you."
        ),
        "{said}"
    );

    assert_eq!(standing(&mut rig), Vec::<String>::new());
    let offers = run(&mut rig.tw, who, "+sortie/crew");
    assert!(
        offers
            .lines()
            .any(|l| l.trim() == format!("Accept: {short}")),
        "{offers}"
    );
    assert!(!offers.contains(&format!("{short}=")), "no hash: {offers}");
    let first = standing(&mut rig);
    assert_eq!(first.len(), 1, "{first:?}");

    // Staff change the offer after she read it: Mendes no longer takes recovery work.
    let mut changed = rig
        .tw
        .world()
        .get(mendes)
        .and_then(|o| o.attrs.get(OFFER_ATTR))
        .and_then(|a| a.as_json())
        .cloned()
        .expect("Mendes' offer");
    assert_eq!(changed["duties"], serde_json::json!(["mining", "recovery"]));
    changed["duties"] = serde_json::json!(["mining"]);
    rig.tw
        .world_mut()
        .set_attr(
            mendes,
            OFFER_ATTR,
            mush_core::Attr::json(changed, mush_core::GOD),
        )
        .expect("staff rewrite the offer");
    assert_eq!(standing(&mut rig), Vec::<String>::new());

    let (said, queued) = command(&mut rig, who, &short);
    assert!(queued.is_empty(), "the changed terms are not hired: {said}");
    assert!(
        said.contains(
            "Those hiring terms have changed since you read them. Read +sortie/crew again."
        ),
        "{said}"
    );

    let offers = run(&mut rig.tw, who, "+sortie/crew");
    assert!(offers.contains("duties: mining; "), "{offers}");
    let second = standing(&mut rig);
    assert_eq!(second.len(), 1, "{second:?}");
    assert_ne!(first, second, "other terms");
    // By name this time: the short accept takes the NPC's name as well as their number.
    let (said, queued) = command(&mut rig, who, &format!("+sortie/hire {MENDES}"));
    assert_eq!(queued.len(), 1, "one hire: {said}");
    land_composed(&mut rig, &queued[0]).expect("the hire lands");
    assert_eq!(standing(&mut rig), Vec::<String>::new(), "hired");
    let contract = run(&mut rig.tw, who, &format!("+sortie/contract #{}", mendes.0));
    assert!(
        contract.contains("unit operator; duties: mining; hiring port: "),
        "hired at the terms read the second time: {contract}"
    );
}
