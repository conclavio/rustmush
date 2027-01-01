//! **The drive in free flight**: a timed burn, and the throttle that holds until it is changed
//! (owner, 2026-12-29).
//!
//! Fuel is paid for before it is burned. A held throttle is one paid minute after another
//! ([`pay_for_held_throttle`], on each space tick), and none of them goes into the reserve that takes
//! her to a port. The tank is kept in kilograms, so what a burn is rounded up by is a credit for the
//! next one.

use mush_core::{CmdError, Ctx, ObjId, World};

use super::commands::{
    compute_hull_return_reserve, ensure_hull_can_maneuver, ensure_space_burn_capacity,
    helm_crew_aboard, live_hull_basis_and_propellant_kg, refuse_while_docking,
    submit_space_burn_if_needed, towed_mass_kg,
};
use super::tick::{HeldThrottle, SpaceBubbleBook, SpaceFreeFlightRecord};

/// How long one paid burn of a throttle lasts in free flight. A held throttle is paid for by one
/// after another, so this is also the most fuel that is spent ahead of its time.
pub(super) const THROTTLE_BURN_IC_S: u32 = 60;

/// The longest burn that is taken in free flight.
pub(super) const MAX_BURN_IC_S: u32 = 86_400;

/// A burn in free flight that is asked for.
pub(super) struct FreeFlightBurn {
    pub(super) asked_mmps2: [i64; 3],
    /// The seconds to pay for now.
    pub(super) dur_ic_s: u32,
    /// The seconds of the burn before it that are paid and not flown. They are flown with it.
    pub(super) paid_ic_s: u32,
    pub(super) force_into_reserve: bool,
    /// Whether she pays by herself, for a throttle that nobody is asked about again. Then she also
    /// stops where her reserve cannot be told, as when no port is in reach.
    pub(super) unasked: bool,
}

/// Why a burn in free flight is refused.
pub(super) enum BurnRefusal {
    /// It would leave her less than she needs to make `port`.
    Reserve {
        words: String,
        port: String,
    },
    Other(CmdError),
}

impl From<CmdError> for BurnRefusal {
    fn from(error: CmdError) -> Self {
        Self::Other(error)
    }
}

impl From<BurnRefusal> for CmdError {
    fn from(refusal: BurnRefusal) -> Self {
        match refusal {
            BurnRefusal::Reserve { words, .. } => Self::msg(words),
            BurnRefusal::Other(error) => error,
        }
    }
}

/// What her drive gives `throttle` at the mass she has now.
pub(super) fn throttle_mmps2(
    ctx: &mut Ctx<'_>,
    hull: ObjId,
    throttle: HeldThrottle,
) -> Result<[i64; 3], CmdError> {
    let (basis, live_kg) = live_hull_basis_and_propellant_kg(ctx, hull)?;
    let non_prop_payload = basis
        .payload
        .saturating_sub(basis.tank.saturating_mul(1_000))
        .saturating_add(towed_mass_kg(ctx.w, hull));
    let max_accel_mmps2 = crate::port::passage::flip_accel_mps2(
        &basis.spec.drive,
        basis.spec.dry_kg,
        non_prop_payload.saturating_add(live_kg),
    )
    .map_or(1, |a| ((a * 1_000.0).round() as i64).max(1));
    let scale = i64::from(throttle.permille);
    let length = super::weapons::isqrt_i128(
        throttle
            .way
            .iter()
            .map(|&part| i128::from(part).pow(2))
            .sum(),
    )
    .max(1) as i64;
    Ok(throttle
        .way
        .map(|part| (max_accel_mmps2 * scale * i64::from(part)) / (1_000 * length)))
}

/// Pay for the burn that carries `hull`'s held throttle to `now_ic`, when the last one ends
/// before it. A throttle that cannot be paid for is over, and the bridge is told why.
pub(super) fn pay_for_held_throttle(ctx: &mut Ctx<'_>, hull: ObjId, now_ic: i64) {
    let Some(book) = ctx.w.module_state::<SpaceBubbleBook>() else {
        return;
    };
    let Some(flight) = book.free_flight_for_hull(hull) else {
        return;
    };
    let Some(throttle) = flight.held_throttle else {
        return;
    };
    let paid_ic_s = flight.burn_remaining_ic_s.unwrap_or(0);
    let short_ic_s = now_ic
        .saturating_sub(flight.last_ic_s)
        .saturating_sub(i64::from(paid_ic_s));
    // Nobody flies her by hand in these cases, and what ended it has its own line.
    if flight.cluster_arrival_ic_s.is_some()
        || book.active_for_hull(hull).is_some()
        || book.is_hull_paused_for_docking(hull)
    {
        let_go_of_throttle(ctx, hull);
        return;
    }
    let crew = helm_crew_aboard(ctx.w, hull);
    if !crew.iter().any(|&actor| ctx.w.has_live_conns(actor)) {
        // Just after a restart no session is attached again and no hook has told of a lost link.
        // She coasts until one is. [`end_throttle_of_an_empty_bridge`] ends it when they log in anew.
        let restarted = !crew.is_empty() && !book.linkdead_hulls.contains_key(&hull);
        if !restarted || crew.iter().any(|&actor| ctx.w.is_connected(actor)) {
            let_go_of_throttle(ctx, hull);
        }
        return;
    }
    // The next tick tries again. Without a paid burn she coasts until then.
    if short_ic_s <= 0 || ensure_space_burn_capacity(ctx.w, hull).is_err() {
        return;
    }
    let paid = u32::try_from(short_ic_s)
        .ok()
        .filter(|&short| short <= MAX_BURN_IC_S)
        .ok_or_else(|| CmdError::msg("too much time has passed since her last burn."))
        .and_then(|short| {
            ensure_hull_can_maneuver(ctx.w, hull)?;
            Ok(FreeFlightBurn {
                asked_mmps2: throttle_mmps2(ctx, hull, throttle)?,
                dur_ic_s: short.max(THROTTLE_BURN_IC_S),
                paid_ic_s,
                force_into_reserve: false,
                unasked: true,
            })
        })
        .map_err(BurnRefusal::from)
        .and_then(|burn| engage_free_flight_burn(ctx, hull, burn));
    let why = match paid {
        Ok(burn) => {
            if burn.flown_mag_mmps2 > 0
                && let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>()
                && let Some(flight) = book.free_flight_for_hull_mut(hull)
            {
                flight.held_throttle = Some(throttle);
            }
            return;
        }
        Err(BurnRefusal::Reserve { port, .. }) => {
            format!("she has come to her return reserve, which takes her to {port}.")
        }
        Err(BurnRefusal::Other(error)) => error.to_string(),
    };
    let_go_of_throttle(ctx, hull);
    super::guidance::tell_bridge(ctx, hull, &format!("[HELM] The throttle is at 0: {why}"));
}

/// End a held throttle. A burn that is paid for is flown to its end.
fn let_go_of_throttle(ctx: &mut Ctx<'_>, hull: ObjId) {
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>()
        && let Some(flight) = book.free_flight_for_hull_mut(hull)
    {
        flight.held_throttle = None;
    }
}

/// `player` has logged in while nobody else of the crew has a link. A throttle that stood through a
/// restart does not come back to life under them.
pub(super) fn end_throttle_of_an_empty_bridge(ctx: &mut Ctx<'_>, hull: ObjId, player: ObjId) {
    let held = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .and_then(|book| book.free_flight_for_hull(hull))
        .is_some_and(|flight| flight.held_throttle.is_some());
    if !held
        || helm_crew_aboard(ctx.w, hull)
            .into_iter()
            .any(|actor| actor != player && ctx.w.has_live_conns(actor))
    {
        return;
    }
    let_go_of_throttle(ctx, hull);
    super::guidance::tell_bridge(
        ctx,
        hull,
        "[HELM] The throttle is at 0: nobody was on the bridge while the server restarted.",
    );
}

/// Cut her drive in free flight. The fuel of a throttle that was paid for and not flown is hers.
pub(super) fn cut_free_flight_drive(ctx: &mut Ctx<'_>, hull: ObjId) {
    let owed_g = live_hull_basis_and_propellant_kg(ctx, hull)
        .ok()
        .and_then(|(basis, live_kg)| {
            let flight = ctx
                .w
                .module_state::<SpaceBubbleBook>()?
                .free_flight_for_hull(hull)?;
            Some(unflown_g(ctx.w, flight, &basis, live_kg))
        });
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>()
        && let Some(flight) = book.free_flight_for_hull_mut(hull)
    {
        flight.thrust_mmps2 = [0, 0, 0];
        flight.burn_remaining_ic_s = None;
        flight.held_throttle = None;
        flight.fuel_credit_g = flight.fuel_credit_g.saturating_add(owed_g.unwrap_or(0));
    }
}

/// The way she burns now, for an order that changes how hard and not which way. `None` when her
/// drive rests.
pub(super) fn present_way(w: &World, hull: ObjId) -> Option<[i32; 3]> {
    let book = w.module_state::<SpaceBubbleBook>()?;
    let thrust = if let Some(active) = book.active_for_hull(hull) {
        let ship = active.bubble.ships.get(active.carrier_ship_id_for(hull))?;
        if ship.thrust_mmps2 == [0, 0, 0] {
            ship.thrust_mps2.map(|part| part.saturating_mul(1_000))
        } else {
            ship.thrust_mmps2
        }
    } else {
        let flight = book.free_flight_for_hull(hull)?;
        if let Some(throttle) = flight.held_throttle {
            return Some(throttle.way);
        }
        flight.thrust_mmps2
    };
    (thrust != [0, 0, 0]).then(|| thrust.map(|part| i32::try_from(part).unwrap_or(0)))
}

/// The reaction mass, in grams, of a burn of `dv_mps` at the mass she has with `live_kg` in her
/// tank and her tow on the line. The mass is what the law of a drive scales by, so in grams it
/// gives grams.
fn burn_g(
    w: &World,
    hull: ObjId,
    basis: &crate::port::voyage::Basis,
    live_kg: u64,
    dv_mps: u32,
) -> Result<u64, CmdError> {
    let payload_kg = basis
        .payload
        .saturating_sub(basis.tank.saturating_mul(1_000))
        .saturating_add(towed_mass_kg(w, hull))
        .saturating_add(live_kg);
    crate::port::passage::burn_kg_for_dv(
        &basis.spec.drive,
        basis.spec.dry_kg.saturating_mul(1_000),
        payload_kg.saturating_mul(1_000),
        dv_mps,
    )
    .map_err(|e| CmdError::msg(e.to_string()))
}

/// The change of speed of `mag_mmps2` for `seconds`, m/s.
fn dv_of(mag_mmps2: i64, seconds: u32) -> u32 {
    u32::try_from((i128::from(mag_mmps2) * i128::from(seconds) + 500) / 1_000).unwrap_or(u32::MAX)
}

/// The fuel, in grams, that a held throttle has paid for and not flown.
fn unflown_g(
    w: &World,
    flight: &SpaceFreeFlightRecord,
    basis: &crate::port::voyage::Basis,
    live_kg: u64,
) -> u64 {
    let Some(left) = flight
        .burn_remaining_ic_s
        .filter(|_| flight.held_throttle.is_some())
    else {
        return 0;
    };
    let mag_sq: i128 = flight
        .thrust_mmps2
        .iter()
        .map(|&part| i128::from(part).pow(2))
        .sum();
    let mag = i64::try_from(super::weapons::isqrt_i128(mag_sq)).unwrap_or(0);
    burn_g(w, flight.hull, basis, live_kg, dv_of(mag, left)).unwrap_or(0)
}

pub(super) struct EngagedFreeFlightBurn {
    pub(super) flown_mmps2: [i64; 3],
    pub(super) flown_mag_mmps2: i64,
    pub(super) asked_mag_mmps2: i64,
    pub(super) rated_mmps2: i64,
    pub(super) dv_mps: u32,
    pub(super) burn_kg: u64,
    pub(super) after_kg: u64,
}

/// Validate and debit a timed free-flight burn (`+helm/burn` and free-flight `+helm/thrust`)
/// against `hull`'s rated mass-adjusted drive acceleration, live propellant ledger, docking hold,
/// and post-burn `RETURN_RESERVE` (`D-35-6`, `SF.R4`, `SF.R28`).
pub(super) fn engage_free_flight_burn(
    ctx: &mut Ctx<'_>,
    hull: ObjId,
    FreeFlightBurn {
        asked_mmps2,
        dur_ic_s,
        paid_ic_s,
        force_into_reserve,
        unasked,
    }: FreeFlightBurn,
) -> Result<EngagedFreeFlightBurn, BurnRefusal> {
    let ff = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .and_then(|b| b.free_flight_for_hull(hull).cloned())
        .ok_or_else(|| {
            CmdError::msg(
                "Ship is not in free flight; use +helm/decouple first (or +helm/thrust inside a bubble).",
            )
        })?;

    let accel_sq = i128::from(asked_mmps2[0]).pow(2)
        + i128::from(asked_mmps2[1]).pow(2)
        + i128::from(asked_mmps2[2]).pow(2);
    let asked_mag_mmps2 = libm::sqrt(accel_sq as f64).round() as i64;

    if asked_mag_mmps2 > 0 {
        refuse_while_docking(ctx.w, hull)?;
    }

    let (basis, live_kg) = live_hull_basis_and_propellant_kg(ctx, hull)?;
    let non_prop_payload = basis
        .payload
        .saturating_sub(basis.tank.saturating_mul(1_000))
        .saturating_add(towed_mass_kg(ctx.w, hull));
    let effective_payload = non_prop_payload.saturating_add(live_kg);
    // `SF.R28` (doc 35d §6.4): the burn flies at the drive's rating for her mass, in mm/s², when
    // more is asked. The rating used to be rounded up to a whole m/s², which let a hull rated
    // under 1 m/s² burn at twice it.
    let rated_mmps2 = crate::port::passage::flip_accel_mps2(
        &basis.spec.drive,
        basis.spec.dry_kg,
        effective_payload,
    )
    .map_or(1, |a| ((a * 1_000.0).round() as i64).max(1));
    let flown_mmps2 = if asked_mag_mmps2 > rated_mmps2 && asked_mag_mmps2 > 0 {
        asked_mmps2.map(|a| {
            i64::try_from(i128::from(a) * i128::from(rated_mmps2) / i128::from(asked_mag_mmps2))
                .unwrap_or(0)
        })
    } else {
        asked_mmps2
    };
    let flown_mag_mmps2 = asked_mag_mmps2.min(rated_mmps2);

    // What she has paid for and not used: the part of a kilogram that the last burn was rounded up
    // by, and a throttle that this order takes the place of.
    let credit_g = ff.fuel_credit_g.saturating_add(if paid_ic_s == 0 {
        unflown_g(ctx.w, &ff, &basis, live_kg)
    } else {
        0
    });
    if flown_mag_mmps2 == 0 {
        if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>()
            && let Some(rec) = book.free_flight_for_hull_mut(hull)
        {
            rec.thrust_mmps2 = [0, 0, 0];
            rec.burn_remaining_ic_s = None;
            rec.held_throttle = None;
            rec.fuel_credit_g = credit_g;
        }
        return Ok(EngagedFreeFlightBurn {
            flown_mmps2: [0, 0, 0],
            flown_mag_mmps2: 0,
            asked_mag_mmps2: 0,
            rated_mmps2,
            dv_mps: 0,
            burn_kg: 0,
            after_kg: live_kg,
        });
    }

    let dv_mps = dv_of(flown_mag_mmps2, dur_ic_s);
    let need_g = burn_g(ctx.w, hull, &basis, live_kg, dv_mps.max(1))?;
    let burn_kg = need_g.saturating_sub(credit_g).div_ceil(1_000);
    let credit_g = credit_g
        .saturating_add(burn_kg.saturating_mul(1_000))
        .saturating_sub(need_g);

    if live_kg == 0 || burn_kg > live_kg {
        return Err(BurnRefusal::Other(CmdError::msg(format!(
            "Insufficient propellant: burn requires {burn_kg} kg ({dv_mps} m/s Δv), tank holds {live_kg} kg."
        ))));
    }

    let now_ic = ctx.w.world_ic_now().at;
    let remaining_after_burn_kg = live_kg.saturating_sub(burn_kg);
    let mut post_ff = ff;
    post_ff.thrust_mmps2 = flown_mmps2;
    let burn_ic_s = paid_ic_s.saturating_add(dur_ic_s);
    post_ff.burn_remaining_ic_s = Some(burn_ic_s);
    post_ff.step_ic_s(i64::from(burn_ic_s), None);
    let post_burn_ic = now_ic.saturating_add(i64::from(burn_ic_s));
    let reserve = compute_hull_return_reserve(
        ctx.w,
        &basis,
        remaining_after_burn_kg,
        post_ff.pos_km,
        post_ff.vel_mps,
        post_burn_ic,
    );
    if unasked && reserve.is_none() {
        return Err(BurnRefusal::Other(CmdError::msg(
            "no way to a port can be reckoned from here, so she keeps what is left in her tank.",
        )));
    }
    if let Some((reserve, nearest_port)) = reserve
        && remaining_after_burn_kg < reserve.reserve_kg
        && !force_into_reserve
    {
        return Err(BurnRefusal::Reserve {
            words: format!(
                "RETURN_RESERVE warning: burn requires {burn_kg} kg ({dv_mps} m/s Δv), leaving {remaining_after_burn_kg} kg below the {} kg ({} t, {} m/s Δv) return reserve to {nearest_port}. Pass `force` to override.",
                reserve.reserve_kg, reserve.plan.burn_t, reserve.reserve_dv_mps
            ),
            port: nearest_port,
        });
    }

    ensure_space_burn_capacity(ctx.w, hull)?;
    let whole_tonnes = {
        let book = ctx
            .w
            .module_state_mut::<SpaceBubbleBook>()
            .ok_or_else(|| CmdError::msg("Space bubble state is not registered."))?;
        let ledger = book.propellant_ledger_mut(hull);
        let tonnes = ledger.record_burn_kg(basis.tank, burn_kg);
        if let Some(rec) = book.free_flight_for_hull_mut(hull) {
            rec.thrust_mmps2 = flown_mmps2;
            rec.burn_remaining_ic_s = Some(burn_ic_s);
            rec.fuel_credit_g = credit_g;
            rec.is_at_body = false;
            // This burn takes the place of a throttle. The caller sets the one that it pays for.
            rec.held_throttle = None;
        }
        tonnes
    };

    let _ = submit_space_burn_if_needed(ctx, hull, basis.vault.0, whole_tonnes, 0)?;

    Ok(EngagedFreeFlightBurn {
        flown_mmps2,
        flown_mag_mmps2,
        asked_mag_mmps2,
        rated_mmps2,
        dv_mps,
        burn_kg,
        after_kg: remaining_after_burn_kg,
    })
}
