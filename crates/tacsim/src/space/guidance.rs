//! **`intercept` and `match` against the lock** (doc 53 Q-53-15; unit CL.8b): in an encounter
//! the server steers a ship for her pilot.
//!
//! `+helm/guidance intercept` closes on the contact that her crew have locked and stops beside
//! it. `+helm/guidance match` takes off her speed against it. Each step of the bubble asks for
//! one burn, as intents, and the one applier flies it ([`super::applier::apply_intents`]), as it
//! does for the minds of the house. So a burn is held to what her drive gives, it stands on the
//! bubble's tape, and it never goes into her return reserve ([`Seat::GUIDANCE`]).
//!
//! **What it reads.** The lock, while her own sensors hold it ([`super::view::held_lock`]), and
//! of that contact the place and the velocity which `space.holotank` shows her crew.
//!
//! **What ends it** (`GuidanceEnd`): each end cuts the drive, unless the pilot has given a
//! burn of their own, and is told to the bridge in one line. While her crew have no link she
//! coasts and the order waits; it ends when the backup mind takes the helm.

use std::collections::BTreeMap;

use mush_core::{Ctx, ObjId, World};

use super::applier::{Seat, apply_intents};
use super::bubble::{
    BubbleInputCommand, HullStatus, LocalSpaceBubble, SpaceCombatEvent, SpaceShipState,
};
use super::tick::{
    APPROACH_ARRIVED_M, ActiveInterdictionBubble, FreeFlightGuidanceMode, GUIDANCE_DRIFT_MPS,
    SpaceBubbleBook,
};
use super::view::{closing_cms, drive_mmps2, held_lock, helm_word_of};
use super::weapons::isqrt_i128;
use crate::arena::intents::IntentKind;

/// Why a guidance order is over.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum GuidanceEnd {
    /// Her crew hold no lock now. It does not say why: the contact may be dark, gone or let go.
    LockLost,
    /// The next burn would go into the reserve she needs to make a port.
    Reserve,
    /// To fly to her lock and stop beside it takes more than she has above that reserve.
    OutOfReach,
    /// The pilot has steered her by an order of their own.
    Pilot,
    /// She is out of the fight.
    Disabled,
}

impl GuidanceEnd {
    const fn why(self) -> &'static str {
        match self {
            Self::LockLost => "the lock is lost",
            Self::Reserve => "the return reserve is reached",
            Self::OutOfReach => {
                "she cannot fly to the lock, stop there and keep her return reserve"
            }
            Self::Pilot => "the pilot has the helm",
            Self::Disabled => "the ship is disabled",
        }
    }
}

/// `hull`'s own ship in her encounter.
fn own_ship(active: &ActiveInterdictionBubble, hull: ObjId) -> Option<&SpaceShipState> {
    active.bubble.ships.get(active.carrier_ship_id_for(hull))
}

/// End `hull`'s guidance and say so in one line. `None` when she had none.
fn end(
    active: &mut ActiveInterdictionBubble,
    hull: ObjId,
    why: GuidanceEnd,
    cut_drive: bool,
) -> Option<String> {
    let mode = active.guidance_for(hull);
    if mode == FreeFlightGuidanceMode::Manual {
        return None;
    }
    active.set_guidance_for(hull, FreeFlightGuidanceMode::Manual);
    if cut_drive && own_ship(active, hull).is_some_and(|ship| ship.thrust_mmps2 != [0, 0, 0]) {
        let ship_id = active.carrier_ship_id_for(hull).to_owned();
        let _ = active.tape.record_and_apply(
            &mut active.bubble,
            BubbleInputCommand::CommandBurnMmps2 {
                ship_id,
                thrust_mmps2: [0, 0, 0],
                force_into_reserve: false,
            },
        );
    }
    Some(format!(
        "[HELM] Guidance `{}` has ended: {}.{}",
        mode.token(),
        why.why(),
        if cut_drive { " The drive is cut." } else { "" }
    ))
}

/// The pilot has given an order that steers her, so a guidance order ends. `cut_drive` unless
/// their own order is a burn, which stands in its place.
pub(super) fn pilot_takes_helm(ctx: &mut Ctx<'_>, hull: ObjId, cut_drive: bool) {
    let line = ctx
        .w
        .module_state_mut::<SpaceBubbleBook>()
        .and_then(|book| book.active_for_hull_mut(hull))
        .and_then(|active| end(active, hull, GuidanceEnd::Pilot, cut_drive));
    if let Some(line) = line {
        tell_bridge(ctx, hull, &line);
    }
}

/// Say `line` to everybody with a station on `hull`: the frame tells nobody else of her guidance.
pub(super) fn tell_bridge(ctx: &mut Ctx<'_>, hull: ObjId, line: &str) {
    for actor in super::commands::helm_crew_aboard(ctx.w, hull) {
        if super::commands::seat_role_for_actor(ctx.w, hull, actor).is_some() {
            ctx.out.sys_to_actor(actor, "tacsim.space", line.to_owned());
        }
    }
}

/// Her crew have their link back while a guidance order waits: say that it steers her again.
pub(super) fn tell_it_goes_on(ctx: &mut Ctx<'_>, hull: ObjId) {
    let mode = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .and_then(|book| book.active_for_hull(hull))
        .map_or(FreeFlightGuidanceMode::Manual, |active| {
            active.guidance_for(hull)
        });
    if !mode.is_manual() {
        let line = format!(
            "[HELM] Guidance `{}` goes on; `+helm/guidance manual` ends it.",
            mode.token()
        );
        tell_bridge(ctx, hull, &line);
    }
}

/// Why an encounter does not take guidance `mode` for `hull` now, or `None` when it does.
pub(super) fn encounter_refusal(
    w: &World,
    hull: ObjId,
    mode: FreeFlightGuidanceMode,
) -> Option<String> {
    let active = w.module_state::<SpaceBubbleBook>()?.active_for_hull(hull)?;
    refusal(active, hull, mode)
}

/// [`encounter_refusal`] in her encounter. It asks the steering itself, for the bubble's step of
/// one second, so an order that would end at once is refused.
fn refusal(
    active: &ActiveInterdictionBubble,
    hull: ObjId,
    mode: FreeFlightGuidanceMode,
) -> Option<String> {
    let ship = own_ship(active, hull)?;
    let kept = |why: &str| {
        format!(
            "{why}: Δv {} m/s, reserve {} m/s.",
            ship.delta_v_mps, ship.return_reserve_dv_mps
        )
    };
    match asked_burn(&active.bubble, ship, mode, 1_000).err()? {
        GuidanceEnd::LockLost => Some(
            "Guidance needs a locked contact that your sensors hold (`+tac/lock <contact>`)."
                .to_owned(),
        ),
        GuidanceEnd::Reserve => Some(kept("Guidance keeps the return reserve, and it is reached")),
        GuidanceEnd::OutOfReach => Some(kept(
            "She cannot fly to the lock, stop there and keep her return reserve",
        )),
        why @ (GuidanceEnd::Pilot | GuidanceEnd::Disabled) => {
            Some(format!("Guidance is not possible: {}.", why.why()))
        }
    }
}

/// **One step's burn of `hull`'s guidance order**, at the head of the step that flies it for
/// `step_ms`. Answers the line for her bridge when the order ends here.
pub(super) fn steer(
    active: &mut ActiveInterdictionBubble,
    hull: ObjId,
    step_ms: u32,
    events: &mut Vec<SpaceCombatEvent>,
) -> Option<String> {
    let mode = active.guidance_for(hull);
    let asked = own_ship(active, hull)
        .ok_or(GuidanceEnd::Disabled)
        .and_then(|ship| asked_burn(&active.bubble, ship, mode, step_ms));
    match asked {
        Ok(intents) => {
            let ship_id = active.carrier_ship_id_for(hull).to_owned();
            let _ = apply_intents(
                &mut active.bubble,
                &mut active.tape,
                &ship_id,
                Seat::GUIDANCE,
                &BTreeMap::new(),
                &intents,
                events,
            );
            None
        }
        Err(why) => end(active, hull, why, true),
    }
}

/// The change of speed she can still spend and keep her return reserve, m/s.
fn spare_mps(ship: &SpaceShipState) -> i64 {
    ship.delta_v_mps.saturating_sub(ship.return_reserve_dv_mps)
}

fn length(v: [i64; 3]) -> i64 {
    let sum = v
        .map(|part| i128::from(part) * i128::from(part))
        .iter()
        .sum();
    i64::try_from(isqrt_i128(sum)).unwrap_or(i64::MAX)
}

fn from_to(from: [i64; 3], to: [i64; 3]) -> [i64; 3] {
    [0, 1, 2].map(|axis| to[axis].saturating_sub(from[axis]))
}

/// The burn that `mode` wants of `ship` for a step of `step_ms`.
fn asked_burn(
    bubble: &LocalSpaceBubble,
    ship: &SpaceShipState,
    mode: FreeFlightGuidanceMode,
    step_ms: u32,
) -> Result<Vec<IntentKind>, GuidanceEnd> {
    if ship.status != HullStatus::Operational {
        return Err(GuidanceEnd::Disabled);
    }
    let target = held_lock(bubble, ship).ok_or(GuidanceEnd::LockLost)?;
    let mut want = from_to(ship.vel_mmps, target.vel_mmps);
    let mut left_alone_mmps = GUIDANCE_DRIFT_MPS * 1_000;
    if mode == FreeFlightGuidanceMode::Intercept {
        let offset_m = from_to(ship.pos_m, target.pos_m);
        let range_m = length(offset_m);
        if range_m > APPROACH_ARRIVED_M {
            let carry = i128::from(carry_mmps(ship, target, offset_m, range_m)?);
            want = [0, 1, 2].map(|axis| {
                let part = i128::from(offset_m[axis]) * carry / i128::from(range_m);
                want[axis].saturating_add(i64::try_from(part).unwrap_or(0))
            });
        } else {
            // She is there: a drift left alone would carry her through the contact.
            left_alone_mmps = 0;
        }
    }
    let want_mmps = length(want);
    let step_ms = i64::from(step_ms.max(1));
    let strength_mmps2 = want_mmps.saturating_mul(1_000) / step_ms;
    let strength_cms2 = i32::try_from(strength_mmps2 / 10).unwrap_or(i32::MAX);
    if want_mmps <= left_alone_mmps || strength_cms2 == 0 {
        return Ok(vec![IntentKind::Speed { cms: 0 }]);
    }
    // A standing burn is not asked about the reserve again, so what this step spends is.
    let spent_mmps = strength_mmps2
        .min(drive_mmps2(ship))
        .saturating_mul(step_ms.max(1_000))
        / 1_000;
    if spare_mps(ship) <= spent_mmps.saturating_add(999) / 1_000 {
        return Err(GuidanceEnd::Reserve);
    }
    Ok(vec![
        IntentKind::Heading {
            mdeg: helm_word_of(want),
        },
        IntentKind::Speed { cms: strength_cms2 },
    ])
}

/// The speed that an intercept may carry toward `target`, which lies `offset_m` from her, mm/s:
/// what half of her drive takes off again in the distance left, as the collector drone's doctrine
/// flies, and no more than she can gain and take off again inside her reserve, with her drift
/// across the line to it taken off as well.
fn carry_mmps(
    ship: &SpaceShipState,
    target: &SpaceShipState,
    offset_m: [i64; 3],
    range_m: i64,
) -> Result<i64, GuidanceEnd> {
    let left_m = range_m.saturating_sub(APPROACH_ARRIVED_M);
    let closing_mmps =
        closing_cms(offset_m.map(i128::from), ship.vel_mmps, target.vel_mmps).saturating_mul(10);
    let across = from_to(target.vel_mmps, ship.vel_mmps);
    let across_mmps = length([0, 1, 2].map(|axis| {
        let along = i128::from(offset_m[axis]) * i128::from(closing_mmps) / i128::from(range_m);
        across[axis].saturating_sub(i64::try_from(along).unwrap_or(0))
    }));
    let spare_mmps = spare_mps(ship).saturating_mul(1_000);
    let least_mmps = GUIDANCE_DRIFT_MPS * 1_000;
    let affordable_mmps = spare_mmps
        .saturating_sub(across_mmps)
        .saturating_add(closing_mmps)
        / 2;
    if affordable_mmps <= least_mmps {
        return Err(if spare_mmps <= 2 * least_mmps {
            GuidanceEnd::Reserve
        } else {
            GuidanceEnd::OutOfReach
        });
    }
    let stops_in_time = isqrt_i128(i128::from(left_m) * 1_000 * i128::from(drive_mmps2(ship)));
    Ok(i64::try_from(stops_in_time)
        .unwrap_or(i64::MAX)
        .min(affordable_mmps))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::space::bubble::EmconPosture;
    use crate::space::picket::{distance_3d_m, relative_speed_3d_mmps};
    use crate::space::tick::CARRIER_PARTY;
    use crate::space::tick::interdictor_tests::{INTERDICTOR, interdiction};

    const HULL: ObjId = ObjId(20);
    const OWN: &str = "hull.20";
    const SPARE_MPS: i64 = 4_000;

    /// A Dray under `mode`, at rest at the origin, with a lock on a lit ship at `at` that flies at
    /// `vel`, and `spare_mps` to spend above her reserve.
    fn under(
        mode: FreeFlightGuidanceMode,
        at: [i64; 3],
        vel: [i64; 3],
        spare_mps: i64,
    ) -> ActiveInterdictionBubble {
        let mut active = interdiction(&[(HULL, CARRIER_PARTY, [0, 0, 0], [0, 0, 0])]);
        let foe = active.bubble.ships.get_mut(INTERDICTOR).expect("the foe");
        foe.pos_m = at;
        foe.vel_mmps = vel;
        foe.emcon = EmconPosture::ActiveCombat;
        let ship = active.bubble.ships.get_mut(OWN).expect("the Dray");
        ship.locked_target_id = Some(INTERDICTOR.to_owned());
        ship.delta_v_mps = ship.return_reserve_dv_mps + spare_mps;
        active.tape = super::super::bubble::BubbleInputTape::new(&active.bubble);
        active.set_guidance_for(HULL, mode);
        active
    }

    fn own(active: &ActiveInterdictionBubble) -> &SpaceShipState {
        own_ship(active, HULL).expect("the Dray")
    }

    /// Her range to the foe, metres, and her speed against it, mm/s.
    fn against(active: &ActiveInterdictionBubble) -> (i64, i64) {
        let (ship, foe) = (own(active), &active.bubble.ships[INTERDICTOR]);
        (
            distance_3d_m(ship.pos_m, foe.pos_m),
            relative_speed_3d_mmps(ship.vel_mmps, foe.vel_mmps),
        )
    }

    /// One second under guidance, and the line of its end.
    fn second(active: &mut ActiveInterdictionBubble) -> Option<String> {
        let mut events = Vec::new();
        let line = if active.guidance_for(HULL).is_manual() {
            None
        } else {
            steer(active, HULL, 1_000, &mut events)
        };
        events.extend(active.tape.record_and_apply(
            &mut active.bubble,
            BubbleInputCommand::StepWall {
                dt_wall_ms: 1_000,
                ic_now_s: 1_000,
            },
        ));
        assert_eq!(events, Vec::new(), "no burn is refused");
        let ship = own(active);
        assert!(ship.delta_v_mps > ship.return_reserve_dv_mps);
        line
    }

    /// `match` takes her speed against the lock off, and follows the lock when it burns.
    #[test]
    fn match_follows_the_velocity_of_the_lock() {
        let mut active = under(
            FreeFlightGuidanceMode::MatchVelocity,
            [30_000, 9_000, -4_000],
            [60_000, -45_000, 20_000],
            SPARE_MPS,
        );
        for vel in [[60_000, -45_000, 20_000], [-20_000, 10_000, 0]] {
            let pos_m = active.bubble.ships[INTERDICTOR].pos_m;
            let _ = active.tape.record_and_apply(
                &mut active.bubble,
                BubbleInputCommand::PlaceShip {
                    ship_id: INTERDICTOR.to_owned(),
                    pos_m,
                    vel_mmps: vel,
                },
            );
            for _ in 0..15 {
                assert_eq!(second(&mut active), None);
            }
            let (_, drift) = against(&active);
            assert!(
                drift <= GUIDANCE_DRIFT_MPS * 1_000,
                "{drift} mm/s against {vel:?}"
            );
        }
        assert_eq!(
            own(&active).attitude_deg,
            (0, 0, 0),
            "her nose is the pilot's"
        );
        let (replayed, _) = active.tape.replay();
        assert_eq!(
            replayed.state_hash(),
            active.bubble.state_hash(),
            "every burn is on the tape"
        );
    }

    /// `intercept` closes on a lock that flies across, and stops beside it. With little to spend
    /// she flies it slower, and brakes before her reserve.
    #[test]
    fn intercept_stops_beside_the_lock_inside_the_reserve() {
        for (spare_mps, fastest_mps) in [(SPARE_MPS, 600), (260, 135)] {
            let mut active = under(
                FreeFlightGuidanceMode::Intercept,
                [20_000, -6_000, 3_000],
                [0, 15_000, 0],
                spare_mps,
            );
            let (mut top, mut nearest, mut last) = (0, i64::MAX, None);
            for _ in 0..600 {
                last = second(&mut active);
                let (range, drift) = against(&active);
                (top, nearest) = (top.max(drift), nearest.min(range));
                if last.is_some() {
                    break;
                }
            }
            let (range, drift) = against(&active);
            assert!(top <= fastest_mps * 1_000 && top >= 50_000, "{top} mm/s");
            assert!(drift <= 10_000, "{drift} mm/s at {range} m, {last:?}");
            assert!(nearest >= 200, "{nearest} m, then {range} m");
            assert!(
                range <= if last.is_none() { 260 } else { 1_500 },
                "{range} m"
            );
            assert!(last.is_none() || spare_mps < SPARE_MPS, "{last:?}");
        }
    }

    /// A ship that flies across the line to her lock pays for that as well: when the order ends for
    /// want of Δv she no longer flies at the lock.
    #[test]
    fn intercept_keeps_enough_to_brake_when_she_drifts_across() {
        for (drive_mmps2, spare_mps, across_mps) in [(2_000, 260, 200), (6_450, 500, 300)] {
            let mut active = under(
                FreeFlightGuidanceMode::Intercept,
                [21_000, 0, 0],
                [0, across_mps * 1_000, 0],
                spare_mps,
            );
            let ship = active.bubble.ships.get_mut(OWN).expect("the Dray");
            ship.max_accel_mmps2 = drive_mmps2;
            active.tape = super::super::bubble::BubbleInputTape::new(&active.bubble);
            let ended = (0..3_600).any(|_| second(&mut active).is_some());
            let (range, drift) = against(&active);
            assert!(
                drift <= 10_000,
                "{drift} mm/s at {range} m, ended {ended}, for {spare_mps}"
            );
        }
    }

    /// The gate is shut when the order would end at its first step, with the reason: when the lock
    /// opens too fast, and after an end by the reserve.
    #[test]
    fn an_order_that_would_end_at_once_is_refused() {
        use FreeFlightGuidanceMode::{Intercept, MatchVelocity};
        let opening = |spare_mps| under(Intercept, [12_000, 0, 0], [100_000, 0, 0], spare_mps);
        let mut active = opening(100);
        let told = refusal(&active, HULL, Intercept).expect("she cannot catch it");
        assert!(told.contains("cannot fly to the lock"), "{told}");
        assert_eq!(refusal(&active, HULL, MatchVelocity), None);
        let line = second(&mut active).expect("it ends");
        assert!(line.contains("cannot fly to the lock"), "{line}");
        assert_eq!(refusal(&opening(200), HULL, Intercept), None);

        for mode in [Intercept, MatchVelocity] {
            let mut active = under(mode, [12_000, 0, 0], [0, 0, 0], 60);
            active.bubble.ships.get_mut(OWN).expect("hers").vel_mmps = [90_000, 0, 0];
            assert_eq!(refusal(&active, HULL, mode), None);
            let line = (0..60).find_map(|_| second(&mut active)).expect("an end");
            assert!(line.contains("the return reserve is reached"), "{line}");
            let told = refusal(&active, HULL, mode).expect("the gate is shut");
            assert!(told.contains("return reserve"), "{told}");
        }
    }

    /// Each end says one line, cuts the drive and leaves the helm to the crew.
    #[test]
    fn an_order_ends_with_one_line_and_the_drive_cut() {
        type Change = fn(&mut ActiveInterdictionBubble);
        fn ship(active: &mut ActiveInterdictionBubble) -> &mut SpaceShipState {
            active.bubble.ships.get_mut(OWN).expect("the Dray")
        }
        let ends: [(Change, &str); 4] = [
            (
                |active| ship(active).locked_target_id = None,
                "the lock is lost",
            ),
            (
                |active| {
                    active.bubble.ships.remove(INTERDICTOR);
                },
                "the lock is lost",
            ),
            (
                |active| ship(active).delta_v_mps = ship(active).return_reserve_dv_mps + 6,
                "the return reserve is reached",
            ),
            (
                |active| {
                    ship(active).status = HullStatus::DisabledDerelict {
                        epoch_open: true,
                        life_support_remaining_s: 60,
                    }
                },
                "the ship is disabled",
            ),
        ];
        for mode in [
            FreeFlightGuidanceMode::Intercept,
            FreeFlightGuidanceMode::MatchVelocity,
        ] {
            for (change, why) in ends {
                let mut active = under(mode, [40_000, 0, 0], [300_000, 0, 0], SPARE_MPS);
                assert_eq!(second(&mut active), None);
                assert_ne!(own(&active).thrust_mmps2, [0, 0, 0], "she burns");
                change(&mut active);
                let line = steer(&mut active, HULL, 1_000, &mut Vec::new());
                assert_eq!(
                    line,
                    Some(format!(
                        "[HELM] Guidance `{}` has ended: {why}. The drive is cut.",
                        mode.token()
                    ))
                );
                assert_eq!(own(&active).thrust_mmps2, [0, 0, 0]);
                assert!(active.guidance_for(HULL).is_manual());
            }
        }
    }

    /// A lock that has gone dark steers nothing: wherever it flies, the ship and the line are the
    /// same.
    #[test]
    fn a_dark_lock_gives_nothing_away() {
        let [here, there] = [[90_000, 0, 0], [-70_000, 60_000, 5_000]].map(|gone_to| {
            let mut active = under(
                FreeFlightGuidanceMode::Intercept,
                [80_000, 0, 0],
                [0, 0, 0],
                SPARE_MPS,
            );
            assert_eq!(second(&mut active), None);
            let foe = active.bubble.ships.get_mut(INTERDICTOR).expect("the foe");
            foe.emcon = EmconPosture::Ghost;
            foe.pos_m = gone_to;
            foe.vel_mmps = [gone_to[1], gone_to[0], 0];
            assert!(
                held_lock(&active.bubble, own(&active)).is_none(),
                "it is dark"
            );
            let line = steer(&mut active, HULL, 1_000, &mut Vec::new());
            (line, own(&active).clone())
        });
        assert_eq!(here, there);
        assert!(here.0.is_some_and(|line| line.contains("the lock is lost")));
    }
}
