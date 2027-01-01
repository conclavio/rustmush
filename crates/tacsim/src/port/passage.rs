//! **The passage planner** (doc 18 cut IC9; doc 18 §4.4 "Passage: the planner
//! over the sky at departure", "The fuel function is the planner's output",
//! §4.8 "The seams the slice builds"; D-18-11, D-18-30, D-18-44 … D-18-47; doc 19
//! cut A.2 §4, D-19-8 … D-19-13).
//!
//! Pure: no `World`, no `Ctx`, checked integer arithmetic throughout except the
//! laws' own physics (D-19-8: the brachistochrone's square root, the rocket
//! equation's exponential and the keep-out's arc, each in `f64` and rounded once
//! to a whole second, tonne or kilometre; a committed passage is frozen, T1, so a
//! platform's last-place difference is harmless). One planner, asked once, at
//! departure:
//!
//! - [`plan_passage`] walks a lane route's legs as **body pairs** and, per leg,
//!   finds the intercept by a fixed number of passes ([`intercept_passes`],
//!   [`INTERCEPT_PASSES`]): the chord from the origin body at the leg's start to
//!   the target body at the leg's end — or, when that chord passes inside the
//!   solar keep-out, the shortest path around it ([`leg_distance_km`],
//!   [`KEEP_OUT_AU`]; a cost, never a closure, D-19-12) — the law's seconds for
//!   that distance at the hull's load ([`leg_seconds`]), and the end instant fed
//!   back. A leg between two places on one body uses its authored `base_s`
//!   through mush-sim's laden step under either law.
//! - [`leg_seconds`] is the law (D-19-8): **Coast** takes `ceil(dist / kms)`
//!   unladen seconds and lades them through mush-sim's one step
//!   ([`mush_sim::laden_leg_durations`], `route_duration`'s floor arithmetic,
//!   lead ruling L1); **Flip** is the brachistochrone `t = 2√(d / a)` at the
//!   hull's acceleration for its load ([`flip_accel_mps2`]: thrust-limited, so
//!   `accel_mg` is the acceleration at the rated maximum departure mass and a
//!   lighter hull is faster) scaled by the passage's throttle
//!   ([`HullDrive::throttle_permille`], D-19-9).
//! - [`passage_burn`] is the law's fuel function: Coast a fraction of departure
//!   mass, distance-free (§4.4, lead ruling L19); Flip the rocket equation over
//!   the passage's whole `Δv = Σ a·t`, so fuel moves with the sky (D-19-8).
//!   Both in whole tonnes, rounded up. [`crew_days`] is D-18-30's one rule;
//!   [`payload_kg`] is the payload the planner, `+ship/plan`, `+ship/undock` and
//!   the burn's prepare all sum the same way (lead ruling L12).
//! - [`choose_route_aimed`] is the coast (doc 54 unit DP.2): a flip leg given more time than it
//!   needs burns, coasts and brakes, and `Δv` counts the burning seconds alone. A captain who names
//!   no hour and no fuel never comes here.
//! - [`choose_route`] plans every route a port lists for a destination, keeps
//!   the best under a [`RoutePolicy`] — the fastest (`total_s`, the queue's) or
//!   the cheapest (`burn_t`), ties to the earlier listing (D-18-47, D-19-13) —
//!   and honours `via`, a waypoint place the route must call at; a listed route
//!   that cannot be planned refuses (lead ruling L22).
//!
//! The plan is frozen in the burn's ticket (D-18-46): nothing after the burn
//! re-reads the sky, and the journey flies the plan's own seconds. **No slice
//! indexing** anywhere in this file (tacsim's restriction census, reviewer F4):
//! legs are walked with iterators, `.first()` and `.last()`.

use mush_core::{CanonicalId, DefinitionDigest};
use mush_sim::{DistanceLaw, DriveProfile, RouteDefError};
use serde::{Deserialize, Serialize};

use crate::definitions::GoodsTable;
use crate::ephemeris::AU_KM;
use crate::pack::{PackEntry, RouteEntry, RulesPack};
use crate::sky::{PosKm, Sky};

pub use crate::definitions::logistics::DriveLaw;
pub use crate::port::families::{AskedPassage, LegPlan, PassagePlan};

/// How many fixed-point passes [`plan_passage`] makes per leg (§4.4; five since
/// doc 19 cut A.2, D-19-11: a flip leg's seconds grow with the square root of
/// its distance, a weaker contraction than coast's).
pub const INTERCEPT_PASSES: usize = 5;

/// Seconds in one IC day: the crew-day rule's divisor (D-18-30).
pub const DAY_SECS: u32 = 86_400;

/// **The fuel that a departure keeps aboard for maneuvers, tonnes** (doc 55 repair R1): no burn of a
/// passage may take it, so a ship that is stopped on the way can slow down. What nobody used is still aboard
/// when she arrives. A place that sells no fuel does not ask for it
/// ([`PortDef::maneuver_t`](crate::port::PortDef::maneuver_t)).
pub const MANEUVER_T: u64 = 1;

/// The latest arrival that a search for the fuel at hand tries, IC seconds after the departure
/// (doc 54 unit DP.2): 24 IC days, which are 24 real hours at the live rate.
pub const MAX_COAST_SEARCH_S: i64 = 24 * DAY_SECS as i64;
/// The step of that search.
const COAST_STEP_S: i64 = 6 * 3_600;
/// How often a coasting passage of several legs shares its time out again, while it searches.
const SEARCH_PASSES: usize = 4;
/// And for the passage that she flies.
const FINAL_PASSES: usize = 16;

/// Standard gravity, metres per second squared: what a milli-g is a thousandth of.
pub const G0_MPS2: f64 = 9.806_65;

/// **The solar keep-out** (doc 19 D-19-12; doc 18 Q-18-40): a leg whose chord
/// passes inside this radius of the Sun is planned along the shortest path
/// around it. Mercury's orbit is 0.39 AU.
pub const KEEP_OUT_AU: f64 = 0.3;

/// The slowest a passage may be flown, permille of the hull's thrust (D-19-9,
/// Q-19-4: at most twice its full-thrust length).
pub const MIN_THROTTLE_PERMILLE: u32 = 250;
/// Deep-space cruise throttle floor (`180‰`) for outer-system free-flight expeditions
/// (`plan_passage_from`) so an 80 t `Dray`/`Dray-P` tank can reach Neptune (`30.07 AU`)
/// without exceeding its rated propellant capacity (`SF.R17`).
pub const MIN_EXPEDITION_THROTTLE_PERMILLE: u32 = 180;
/// Full thrust.
pub const MAX_THROTTLE_PERMILLE: u32 = 1_000;
/// The throttle a passage is flown at unless the captain says otherwise.
pub const DEFAULT_THROTTLE_PERMILLE: u32 = MAX_THROTTLE_PERMILLE;

/// **A hull's drive, as the planner reads it** (§4.8): its class, the law the
/// class flies under, the payload rail (`route_duration`'s laden denominator and
/// the flip law's rated maximum load) and, since doc 19 cut A.2, the throttle
/// this passage is flown at.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct HullDrive {
    /// The drive class a route's `drive_class` names (`coast_hauler`).
    pub class: CanonicalId,
    /// The law (`flip {accel_mg 50, exhaust_kms 6000}` for the Dray since A.2;
    /// `coast {kms 226, burn_permille 105}` in the slice).
    pub law: DriveLaw,
    /// The payload rail, kilograms.
    pub payload_ceiling_kg: u64,
    /// The throttle, permille of the hull's thrust;
    /// `MIN_THROTTLE_PERMILLE..=MAX_THROTTLE_PERMILLE`. Read by the flip law
    /// only (a coast hull cruises at its one speed).
    pub throttle_permille: u32,
}

impl HullDrive {
    /// The same drive at `permille` of its thrust.
    #[must_use]
    pub fn at_throttle(mut self, permille: u32) -> HullDrive {
        self.throttle_permille = permille;
        self
    }
}

/// **Which listed route `choose_route` keeps** (D-19-13).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum RoutePolicy {
    /// The least `total_s`; the queue's and the default.
    #[default]
    Fastest,
    /// The least `burn_t`, ties to the faster.
    Cheapest,
}

impl RoutePolicy {
    /// The policy's word (`fastest`, `cheapest`).
    #[must_use]
    pub fn word(self) -> &'static str {
        match self {
            RoutePolicy::Fastest => "fastest",
            RoutePolicy::Cheapest => "cheapest",
        }
    }

    /// The word's policy.
    #[must_use]
    pub fn parse(word: &str) -> Option<RoutePolicy> {
        match word.trim().to_ascii_lowercase().as_str() {
            "fastest" | "fast" => Some(RoutePolicy::Fastest),
            "cheapest" | "cheap" | "thrifty" => Some(RoutePolicy::Cheapest),
            _ => None,
        }
    }
}

/// **Why a passage could not be planned** (§4.8's six, plus `SkyUnavailable`,
/// lead ruling L10, plus `Unreadable` — the payload's own read; doc 19 cut A.2
/// adds `Throttle` and `NoRouteVia` and retires `ViaReserved`).
#[derive(Clone, Debug, PartialEq, Eq, thiserror::Error)]
pub enum PlanError {
    /// The pack has no route entry by that id.
    #[error("route {route} is not a route of the lane")]
    UnknownRoute {
        /// The id asked for.
        route: String,
    },
    /// The route is flown by another drive class.
    #[error("route {route} is flown by drive class {expected}, not {actual}")]
    UnknownDriveClass {
        /// The route.
        route: String,
        /// The class the route declares.
        expected: String,
        /// The hull's class.
        actual: String,
    },
    /// A place's body the sky does not answer for.
    #[error("{place}'s body is not in the sky")]
    UnknownBody {
        /// The place.
        place: String,
    },
    /// A place with no body: the sky cannot place it.
    #[error("{place} is on no body, so no leg to or from it can be planned")]
    NoSkyLeg {
        /// The place.
        place: String,
    },
    /// The payload is over the hull's rail.
    #[error("payload {payload_kg} kg is over the rated {ceiling_kg} kg")]
    Overloaded {
        /// The payload, kilograms.
        payload_kg: u64,
        /// The rail, kilograms.
        ceiling_kg: u64,
    },
    /// The arithmetic left its type (or produced a plan that fails its own
    /// check): never a wrap, never a panic.
    #[error("the passage arithmetic overflowed")]
    Overflow,
    /// The throttle is outside its band.
    #[error(
        "a passage is flown at {MIN_THROTTLE_PERMILLE} to {MAX_THROTTLE_PERMILLE} permille of thrust; {permille} is not"
    )]
    Throttle {
        /// The throttle asked for.
        permille: u32,
    },
    /// No listed route calls at the waypoint asked for.
    #[error("no listed route to that port calls at {via}")]
    NoRouteVia {
        /// The waypoint.
        via: String,
    },
    /// Doc 54 unit DP.2: no route is there by the hour that was named.
    #[error("the soonest arrival is at IC second {soonest_ic}, after the one named")]
    TooSoon {
        /// The arrival asked for, IC seconds.
        arrive_ic: i64,
        /// The soonest one.
        soonest_ic: i64,
        /// What that one burns, tonnes.
        burn_t: u64,
    },
    /// The hour that was named takes more fuel than was named with it.
    #[error("the hour named takes {burn_t} t, more than the {fuel_t} t named")]
    OverFuel {
        /// The arrival asked for, IC seconds.
        arrive_ic: i64,
        /// What it burns, tonnes.
        burn_t: u64,
        /// The most that she may burn.
        fuel_t: u64,
    },
    /// No arrival within [`MAX_COAST_SEARCH_S`] burns so little.
    #[error("{fuel_t} t is too little; the least is {least_t} t")]
    FuelTooLittle {
        /// The most that she may burn, tonnes.
        fuel_t: u64,
        /// The least that a passage of the search burned.
        least_t: u64,
    },
    /// There is fuel for a passage, and it outlasts the stores.
    #[error("the passage needs {crew_days} crew-days; there are {have}")]
    StoresTooFew {
        /// What the soonest passage on the fuel needs.
        crew_days: u32,
        /// What there is.
        have: u64,
    },
    /// A hop between two places on one body takes one time, so no hour or fuel can be named for it.
    #[error("the hop has one time, {total_s} s")]
    OneTime {
        /// The time, IC seconds.
        total_s: i64,
    },
    /// The sky could not state its revision.
    #[error("the sky cannot state its revision")]
    SkyUnavailable,
    /// **Doc 20 cut SM.2 (D-20-3)** — the hull cannot land at (or lift from) a
    /// site at this load and throttle: its thrust-to-weight on the site's body is
    /// under [`LANDING_TWR_PERMILLE`]. `body` is the body's id (for logs; a
    /// player sentence prints its display name).
    #[error(
        "{place} is on {body}'s surface: thrust-to-weight there is {twr_permille} permille at this load and throttle, under the 1200 a landing needs"
    )]
    Landing {
        /// The site place.
        place: String,
        /// The site's body, by id.
        body: String,
        /// The thrust-to-weight there, permille (0 for a drive with no thrust figure).
        twr_permille: u64,
    },
    /// A quantity the payload sums could not be read: a pool, or a good the
    /// goods table does not weigh.
    #[error("{what} could not be read")]
    Unreadable {
        /// What.
        what: String,
    },
}

impl PlanError {
    /// Whether the passage is there and only the hour or the fuel that was named stands against it.
    pub(crate) fn is_of_what_was_asked(&self) -> bool {
        matches!(
            self,
            PlanError::TooSoon { .. }
                | PlanError::OverFuel { .. }
                | PlanError::FuelTooLittle { .. }
                | PlanError::StoresTooFew { .. }
                | PlanError::OneTime { .. }
        )
    }
}

/// **The least thrust-to-weight, permille, a leg to or from a site may fly**
/// (doc 20 cut SM.2, D-20-3): a hull that cannot lift 1.2 times its weight on a
/// body cannot land there, so no Dray lands on Luna, Mars or Titan.
pub const LANDING_TWR_PERMILLE: u64 = 1_200;

/// **The least a leg touching a site burns, tonnes** (doc 20 §3.3: a hop is
/// never free; the ascent's few kilograms round up to a tonne).
pub const SITE_MIN_BURN_T: u64 = 1;

/// **The hull's thrust-to-weight on a body of `surface_mg`**, permille, at
/// departure mass and the drive's throttle (doc 20 cut SM.2, D-20-3):
/// `⌊accel_mg × (dry + ceiling) × throttle / ((dry + payload) × surface_mg)⌋`, in
/// checked `u128` — the flip law's acceleration for the load ([`flip_accel_mps2`])
/// over the body's gravity, both in milli-g. `None` for a coast drive (no thrust
/// figure) or a zero divisor.
#[must_use]
pub fn landing_twr_permille(
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    surface_mg: u32,
) -> Option<u64> {
    let landing_mg = drive.law.landing_accel_mg()?;
    let rated = u128::from(dry_kg).checked_add(u128::from(drive.payload_ceiling_kg))?;
    let thrust = u128::from(landing_mg)
        .checked_mul(rated)?
        .checked_mul(u128::from(drive.throttle_permille))?;
    let weight = u128::from(dry_kg)
        .checked_add(u128::from(payload_kg))?
        .checked_mul(u128::from(surface_mg))?;
    if weight == 0 {
        return None;
    }
    u64::try_from(thrust / weight).ok()
}

/// **The least throttle, permille, at which [`landing_twr_permille`] reaches
/// [`LANDING_TWR_PERMILLE`]** (doc 20 cut SM.2): `max(MIN_THROTTLE_PERMILLE,
/// ⌈1200 × (dry + payload) × surface_mg / (landing_mg × (dry + ceiling))⌉)` in
/// checked `u128` — exact against the floored TWR (`⌊N·t/D⌋ ≥ 1200 ⇔ t ≥
/// ⌈1200·D/N⌉`). `None` for a coast drive, a zero divisor, or a floor above
/// [`MAX_THROTTLE_PERMILLE`] (the hull cannot land there at this load).
#[must_use]
pub fn least_landing_throttle(
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    surface_mg: u32,
) -> Option<u32> {
    let landing_mg = drive.law.landing_accel_mg()?;
    let per_throttle = u128::from(landing_mg)
        .checked_mul(u128::from(dry_kg).checked_add(u128::from(drive.payload_ceiling_kg))?)?;
    if per_throttle == 0 {
        return None;
    }
    let need = u128::from(LANDING_TWR_PERMILLE)
        .checked_mul(u128::from(dry_kg).checked_add(u128::from(payload_kg))?)?
        .checked_mul(u128::from(surface_mg))?;
    if need == 0 {
        return None;
    }
    let floor = u32::try_from(need.div_ceil(per_throttle)).ok()?;
    let floor = floor.max(MIN_THROTTLE_PERMILLE);
    (floor <= MAX_THROTTLE_PERMILLE).then_some(floor)
}

/// **The ascent Δv at one site end**, m/s (doc 20 cut SM.2, §3.3):
/// `√(surface_mg / 1000 × G0_MPS2 × radius_km × 1000)`, the circular speed at the
/// surface, ceiled to a whole m/s — the planner's one `f64` step here, frozen in
/// [`LegPlan::ascent_mps`]. Ceres 360, Vesta 254. `None` when it leaves `u32`.
#[must_use]
#[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
pub fn ascent_mps(surface_mg: u32, radius_km: u32) -> Option<u32> {
    let g = f64::from(surface_mg) / 1_000.0 * G0_MPS2;
    let r = f64::from(radius_km) * 1_000.0;
    let v = (g * r).sqrt().ceil();
    if !v.is_finite() || v < 0.0 || v > f64::from(u32::MAX) {
        return None;
    }
    Some(v as u32)
}

/// **A site end**: `Some((body, surface_mg, radius_km))` exactly when `place` is
/// a location of role [`crate::pack::SITE_ROLE`] whose body's entry carries both
/// surface figures (the validator guarantees it for a shipped site); a port end —
/// Ceres Freeport, every station — is `None` and pays nothing (the SM.2 brief's
/// decision 2).
pub(crate) fn site_end(pack: &RulesPack, place: &CanonicalId) -> Option<(CanonicalId, u32, u32)> {
    let Some(PackEntry::Location(location)) = pack.entry(place) else {
        return None;
    };
    if location.role.as_str() != crate::pack::SITE_ROLE {
        return None;
    }
    let body = location.body.clone()?;
    let Some(PackEntry::Body(def)) = pack.entry(&body) else {
        return None;
    };
    Some((body, def.surface_mg?, def.radius_km?))
}

/// The landing law at one site end: `Err(Landing)` under
/// [`LANDING_TWR_PERMILLE`], else the end's ascent Δv.
fn site_end_ascent(
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    place: &CanonicalId,
    (body, surface_mg, radius_km): (CanonicalId, u32, u32),
) -> Result<u32, PlanError> {
    let twr = landing_twr_permille(drive, dry_kg, payload_kg, surface_mg).unwrap_or(0);
    if twr < LANDING_TWR_PERMILLE {
        return Err(PlanError::Landing {
            place: place.to_string(),
            body: body.to_string(),
            twr_permille: twr,
        });
    }
    ascent_mps(surface_mg, radius_km).ok_or(PlanError::Overflow)
}

/// **The least throttle a listed route can fly under the landing law at this
/// load** (doc 20 cut SM.2): the largest [`least_landing_throttle`] over the
/// route's site ends (its `from` and every leg's `to` that is a site),
/// [`MIN_THROTTLE_PERMILLE`] when it has none — so a non-site route's floor is the
/// band's own.
///
/// # Errors
///
/// [`PlanError::Landing`] (with the TWR at full throttle) when some site end
/// cannot be reached anywhere in the band; [`PlanError::UnknownRoute`] as
/// [`plan_passage`].
pub fn route_landing_floor(
    pack: &RulesPack,
    route: &CanonicalId,
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
) -> Result<u32, PlanError> {
    let Some(PackEntry::Route(entry)) = pack.entry(route) else {
        return Err(PlanError::UnknownRoute {
            route: route.to_string(),
        });
    };
    let mut floor = MIN_THROTTLE_PERMILLE;
    let places = std::iter::once(&entry.from).chain(entry.legs.iter().map(|leg| &leg.to));
    for place in places {
        let Some((body, surface_mg, _)) = site_end(pack, place) else {
            continue;
        };
        let Some(least) = least_landing_throttle(drive, dry_kg, payload_kg, surface_mg) else {
            let full = drive.clone().at_throttle(MAX_THROTTLE_PERMILLE);
            return Err(PlanError::Landing {
                place: place.to_string(),
                body: body.to_string(),
                twr_permille: landing_twr_permille(&full, dry_kg, payload_kg, surface_mg)
                    .unwrap_or(0),
            });
        };
        floor = floor.max(least);
    }
    Ok(floor)
}

/// **The leg home a departure for a site holds back** (doc 20 cut SM.2, decision 7): the
/// largest burn and crew-days of the passage home over the window, planned at the least
/// throttle that lifts.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct HomeReserve {
    /// The home burn, tonnes (the most over the window).
    pub burn_t: u64,
    /// The home crew-days (the most over the window).
    pub crew_days: u32,
    /// The throttle it is planned at: the home routes' least landing floor.
    pub throttle: u32,
}

/// **The leg home over the window, pure** (doc 20 cut SM.2, decision 7; factored out of
/// `voyage.rs`'s `site_reserve` by the SM.2 fixer so the landing suite's year sweep reads the
/// production function): the throttle is the least [`route_landing_floor`] over the home
/// `routes` that answer at `home_payload_kg` (the least throttle that lifts, so the least burn
/// that can leave); the home routes are planned at `arrive_ic + k × DAY_SECS` for `k` in
/// `0..=window_days` when the first plan crosses bodies (a same-body hop does not move with
/// the sky, so `k = 0` alone), and the largest burn and crew-days are kept.
///
/// # Errors
///
/// [`PlanError::Landing`] when no home route lifts at `home_payload_kg` (the first route's
/// refusal), [`PlanError::Overflow`] on an instant past `i64`, and any other planner
/// refusal.
#[allow(clippy::too_many_arguments)] // the planner's inputs, kept whole
pub fn home_reserve(
    sky: &Sky,
    pack: &RulesPack,
    routes: &[CanonicalId],
    drive: &HullDrive,
    dry_kg: u64,
    home_payload_kg: u64,
    occupants: u32,
    arrive_ic: i64,
    window_days: i64,
) -> Result<HomeReserve, PlanError> {
    let sky_rev = sky.revision().map_err(|_| PlanError::SkyUnavailable)?;
    home_reserve_with_rev(
        sky,
        &sky_rev,
        pack,
        routes,
        drive,
        dry_kg,
        home_payload_kg,
        occupants,
        arrive_ic,
        window_days,
    )
}

/// [`home_reserve`] reusing a precomputed [`Sky::revision`] digest, as [`choose_route_with_rev`] does.
#[allow(clippy::too_many_arguments)]
pub(crate) fn home_reserve_with_rev(
    sky: &Sky,
    sky_rev: &DefinitionDigest,
    pack: &RulesPack,
    routes: &[CanonicalId],
    drive: &HullDrive,
    dry_kg: u64,
    home_payload_kg: u64,
    occupants: u32,
    arrive_ic: i64,
    window_days: i64,
) -> Result<HomeReserve, PlanError> {
    let mut floor: Option<u32> = None;
    let mut first_refusal: Option<PlanError> = None;
    for route in routes {
        match route_landing_floor(pack, route, drive, dry_kg, home_payload_kg) {
            Ok(least) => floor = Some(floor.map_or(least, |f| f.min(least))),
            Err(error) => {
                first_refusal.get_or_insert(error);
            }
        }
    }
    let Some(throttle) = floor else {
        return Err(first_refusal.unwrap_or(PlanError::UnknownRoute {
            route: "(none listed)".to_owned(),
        }));
    };
    let home_drive = drive.clone().at_throttle(throttle);
    let plan_at = |k: i64| -> Result<PassagePlan, PlanError> {
        let at = k
            .checked_mul(i64::from(DAY_SECS))
            .and_then(|offset| arrive_ic.checked_add(offset))
            .ok_or(PlanError::Overflow)?;
        choose_route_with_rev(
            sky,
            sky_rev,
            pack,
            routes,
            &home_drive,
            dry_kg,
            home_payload_kg,
            occupants,
            at,
            RoutePolicy::default(),
            None,
        )
    };
    let first = plan_at(0)?;
    let mut reserve = HomeReserve {
        burn_t: first.burn_t,
        crew_days: first.crew_days,
        throttle,
    };
    if first.legs.iter().any(|leg| leg.dist_km > 0) {
        for k in 1..=window_days {
            let plan = plan_at(k)?;
            reserve.burn_t = reserve.burn_t.max(plan.burn_t);
            reserve.crew_days = reserve.crew_days.max(plan.crew_days);
        }
    }
    Ok(reserve)
}

/// mush-sim's laden-step refusals as the planner's.
fn route_error(error: RouteDefError) -> PlanError {
    match error {
        RouteDefError::Overloaded { payload, capacity } => PlanError::Overloaded {
            payload_kg: payload,
            ceiling_kg: capacity,
        },
        RouteDefError::NoLegs
        | RouteDefError::TooManyLegs { .. }
        | RouteDefError::ZeroLeg
        | RouteDefError::HazardBand { .. }
        | RouteDefError::EndpointMismatch
        | RouteDefError::DegenerateRoute
        | RouteDefError::ZeroThrust
        | RouteDefError::ZeroCapacity
        | RouteDefError::UnknownDriveClass { .. }
        | RouteDefError::Overflow => PlanError::Overflow,
    }
}

/// One leg's laden seconds from its unladen seconds: mush-sim's one laden step
/// under a nominal-thrust profile of the hull's class and rail (§4.4, D-18-44).
/// The Coast law's every leg and either law's same-body legs.
fn laden(unladen: u32, drive: &HullDrive, payload_kg: u64) -> Result<u32, PlanError> {
    let profile = DriveProfile::new(drive.class.clone(), 1_000, drive.payload_ceiling_kg)
        .map_err(route_error)?
        .with_law(DistanceLaw::Coast);
    mush_sim::laden_leg_durations(&[unladen], &profile, payload_kg)
        .map_err(route_error)?
        .first()
        .copied()
        .ok_or(PlanError::Overflow)
}

/// The throttle, checked.
fn throttle(drive: &HullDrive) -> Result<u32, PlanError> {
    let permille = drive.throttle_permille;
    if !(MIN_THROTTLE_PERMILLE..=MAX_THROTTLE_PERMILLE).contains(&permille) {
        return Err(PlanError::Throttle { permille });
    }
    Ok(permille)
}

/// **The flip law's acceleration for a load**, metres per second squared
/// (D-19-8): `accel_mg` is the acceleration at the rated maximum departure mass
/// (`dry + payload_ceiling`), the drive is thrust-limited, so at `dry + payload`
/// it is `accel_mg · g₀ · (dry + ceiling) / (dry + payload)`, times the throttle.
/// `None` for a coast drive or an impossible mass.
#[must_use]
#[allow(clippy::cast_precision_loss)]
pub fn flip_accel_mps2(drive: &HullDrive, dry_kg: u64, payload_kg: u64) -> Option<f64> {
    let DriveLaw::Flip { accel_mg, .. } = drive.law else {
        return None;
    };
    let rated = dry_kg.checked_add(drive.payload_ceiling_kg)? as f64;
    let mass = dry_kg.checked_add(payload_kg)? as f64;
    if mass <= 0.0 || rated <= 0.0 {
        return None;
    }
    let full = f64::from(accel_mg) / 1_000.0 * G0_MPS2 * rated / mass;
    Some(full * f64::from(drive.throttle_permille) / 1_000.0)
}

/// **One leg's seconds under the law** (D-19-8): Coast lades `ceil(dist / kms)`
/// through mush-sim's step; Flip is the brachistochrone `ceil(2√(d / a))` at the
/// hull's acceleration for its load and throttle. A zero distance is a zero leg
/// (the caller uses the authored `base_s` for a same-body leg).
///
/// # Errors
///
/// [`PlanError::Overloaded`] past the rail, [`PlanError::Throttle`] outside the
/// band, [`PlanError::Overflow`] on any arithmetic that leaves its type.
#[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
pub fn leg_seconds(
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    dist_km: u64,
) -> Result<u32, PlanError> {
    if payload_kg > drive.payload_ceiling_kg {
        return Err(PlanError::Overloaded {
            payload_kg,
            ceiling_kg: drive.payload_ceiling_kg,
        });
    }
    match drive.law {
        DriveLaw::Coast { kms, .. } => {
            let kms = u64::from(kms);
            if kms == 0 {
                return Err(PlanError::Overflow);
            }
            let unladen = u32::try_from(dist_km.div_ceil(kms)).map_err(|_| PlanError::Overflow)?;
            laden(unladen, drive, payload_kg)
        }
        DriveLaw::Flip { .. } => {
            throttle(drive)?;
            let a = flip_accel_mps2(drive, dry_kg, payload_kg).ok_or(PlanError::Overflow)?;
            if a <= 0.0 || !a.is_finite() {
                return Err(PlanError::Overflow);
            }
            #[allow(clippy::cast_precision_loss)]
            let d_m = dist_km as f64 * 1_000.0;
            let secs = (2.0 * (d_m / a).sqrt()).ceil();
            if !secs.is_finite() || secs < 0.0 || secs > f64::from(u32::MAX) {
                return Err(PlanError::Overflow);
            }
            Ok(secs as u32)
        }
    }
}

/// **The shortest path around the solar keep-out** (D-19-12), kilometres,
/// rounded up: the chord from `a` to `b` when it clears a disc of `radius_km`
/// about the Sun (or when either end is inside it — a port that close plans its
/// chord); else tangent, arc, tangent: `√(|A|² − R²) + √(|B|² − R²) + R·θ`,
/// with `θ` the angle between the two tangent points, in the plane of the two
/// positions.
#[must_use]
#[allow(
    clippy::cast_precision_loss,
    clippy::cast_possible_truncation,
    clippy::cast_sign_loss
)]
pub fn detour_km(a: PosKm, b: PosKm, radius_km: f64) -> u64 {
    let chord = a.distance_km(b);
    let (ax, ay, az) = (a.x as f64, a.y as f64, a.z as f64);
    let (bx, by, bz) = (b.x as f64, b.y as f64, b.z as f64);
    let (dx, dy, dz) = (bx - ax, by - ay, bz - az);
    let len2 = dx * dx + dy * dy + dz * dz;
    if len2 <= 0.0 {
        return chord;
    }
    // The segment's closest approach to the Sun, strictly between its ends.
    let t = -(ax * dx + ay * dy + az * dz) / len2;
    if t <= 0.0 || t >= 1.0 {
        return chord;
    }
    let (px, py, pz) = (ax + t * dx, ay + t * dy, az + t * dz);
    let closest = (px * px + py * py + pz * pz).sqrt();
    if closest >= radius_km {
        return chord;
    }
    let ra = (ax * ax + ay * ay + az * az).sqrt();
    let rb = (bx * bx + by * by + bz * bz).sqrt();
    if ra <= radius_km || rb <= radius_km {
        return chord;
    }
    let cos_aob = ((ax * bx + ay * by + az * bz) / (ra * rb)).clamp(-1.0, 1.0);
    let theta = (cos_aob.acos() - (radius_km / ra).acos() - (radius_km / rb).acos()).max(0.0);
    let path = (ra * ra - radius_km * radius_km).sqrt()
        + (rb * rb - radius_km * radius_km).sqrt()
        + radius_km * theta;
    let path = path.ceil();
    if !path.is_finite() || path < chord as f64 {
        return chord;
    }
    path as u64
}

/// **One leg's distance** (D-19-12): the chord from `a` at `ta` to `b` at `tb`
/// through the one sky query, or the keep-out detour when the chord passes
/// inside [`KEEP_OUT_AU`]. `None` for a body the sky does not know.
///
/// **Two moons of one parent are measured in the parent's frame** (doc 19 cut
/// A.8, D-19-21): each body less its primary at its own instant, no keep-out.
/// Both ride with the planet, so in the Sun's frame Mars's 24 km/s of orbital
/// motion would turn the 29,500 km Deimos–Phobos hop into a day and a half and
/// five tonnes; in Mars's frame it is the hours doc 10 1A gives a nearby moon.
/// A same-instant chord is frame-invariant, so every authored `base_s` stands.
#[must_use]
#[allow(clippy::cast_precision_loss)]
pub fn leg_distance_km(
    sky: &Sky,
    a: &CanonicalId,
    ta: i64,
    b: &CanonicalId,
    tb: i64,
) -> Option<u64> {
    #[cfg(test)]
    tests::MEASURED.with(|n| n.set(n.get() + 1));
    if let (Some(pa), Some(pb)) = (sky.parent_of(a), sky.parent_of(b))
        && pa == pb
    {
        let primary = pa.clone();
        let rel = |body: PosKm, parent: PosKm| PosKm {
            x: body.x.saturating_sub(parent.x),
            y: body.y.saturating_sub(parent.y),
            z: body.z.saturating_sub(parent.z),
        };
        let from = rel(sky.position_km(a, ta)?, sky.position_km(&primary, ta)?);
        let to = rel(sky.position_km(b, tb)?, sky.position_km(&primary, tb)?);
        return Some(from.distance_km(to));
    }
    let chord = sky.distance_km(a, ta, b, tb)?;
    let (pa, pb) = (sky.position_km(a, ta)?, sky.position_km(b, tb)?);
    let detour = detour_km(pa, pb, KEEP_OUT_AU * AU_KM as f64);
    Some(detour.max(chord))
}

/// **The fixed-point intercept, pass by pass** (§4.4): element `k` is
/// `(dist_km, secs)` after pass `k + 1`.
///
/// Before the first pass `t1 := t0`; each pass asks the sky for the leg's
/// distance from `a` at `t0` to `b` at `t1` ([`leg_distance_km`]), takes the
/// law's seconds for it ([`leg_seconds`]) and sets `t1 := t0 + secs`. The
/// planner stops at [`INTERCEPT_PASSES`]; a test asks for more to show the
/// contraction.
///
/// # Errors
///
/// [`PlanError::UnknownBody`] when the sky does not answer for `a` or `b`,
/// [`PlanError::Overloaded`] past the rail, [`PlanError::Throttle`] outside the
/// band, [`PlanError::Overflow`] on any arithmetic that leaves its type.
#[allow(clippy::too_many_arguments)] // the planner's own inputs, kept whole
pub fn intercept_passes(
    sky: &Sky,
    a: &CanonicalId,
    b: &CanonicalId,
    t0: i64,
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    passes: usize,
) -> Result<Vec<(u64, u32)>, PlanError> {
    let mut out: Vec<(u64, u32)> = Vec::with_capacity(passes);
    let mut t1 = t0;
    for _ in 0..passes {
        let dist = leg_distance_km(sky, a, t0, b, t1).ok_or_else(|| PlanError::UnknownBody {
            place: b.to_string(),
        })?;
        let secs = leg_seconds(drive, dry_kg, payload_kg, dist)?;
        t1 = t0.checked_add(i64::from(secs)).ok_or(PlanError::Overflow)?;
        out.push((dist, secs));
    }
    Ok(out)
}

/// The body a pack place sits on: `NoSkyLeg` for a place that is no location
/// or carries no body, `UnknownBody` for a body the sky does not answer for.
fn body_of(sky: &Sky, pack: &RulesPack, place: &CanonicalId) -> Result<CanonicalId, PlanError> {
    let body = match pack.entry(place) {
        Some(PackEntry::Location(location)) => location.body.clone(),
        _ => None,
    }
    .ok_or_else(|| PlanError::NoSkyLeg {
        place: place.to_string(),
    })?;
    if sky.epoch_of(&body).is_none() {
        return Err(PlanError::UnknownBody {
            place: place.to_string(),
        });
    }
    Ok(body)
}

/// **Plan one lane route at departure** (§4.4, §4.8; D-18-44, D-18-46; D-19-8).
///
/// The route entry by id in `pack`; the hull's drive class must be the route's;
/// the payload must be within the rail and the throttle within its band. Each
/// leg is walked as a body pair from the route's `from` place: a cross-body leg
/// by [`INTERCEPT_PASSES`] of [`intercept_passes`] (the last pass's figures), a
/// same-body leg by its authored `base_s` through mush-sim's laden step
/// (`dist_km` 0). The next leg starts where this one ends. Then the burn
/// ([`passage_burn`]), the crew-days ([`crew_days`]), the law's word and the
/// sky's revision; the plan's own check runs before it is returned.
///
/// # Errors
///
/// [`PlanError`], as its variants say; a plan that fails its own check is
/// [`PlanError::Overflow`].
#[allow(clippy::too_many_arguments)] // §4.8's signature, kept whole (the CarrierJourney::new precedent)
pub fn plan_passage(
    sky: &Sky,
    pack: &RulesPack,
    route: &CanonicalId,
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    occupants: u32,
    depart_ic: i64,
) -> Result<PassagePlan, PlanError> {
    let sky_rev = sky.revision().map_err(|_| PlanError::SkyUnavailable)?;
    plan_passage_with_rev(
        sky, &sky_rev, pack, route, drive, dry_kg, payload_kg, occupants, depart_ic,
    )
}

/// [`plan_passage`] reusing a caller-precomputed [`Sky::revision`] digest (`P2-TSW-19`) so
/// multi-route and multi-day window/reach scans avoid hashing the ephemeris on every iteration.
#[allow(clippy::too_many_arguments)]
pub(crate) fn plan_passage_with_rev(
    sky: &Sky,
    sky_rev: &DefinitionDigest,
    pack: &RulesPack,
    route: &CanonicalId,
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    occupants: u32,
    depart_ic: i64,
) -> Result<PassagePlan, PlanError> {
    let Some(PackEntry::Route(entry)) = pack.entry(route) else {
        return Err(PlanError::UnknownRoute {
            route: route.to_string(),
        });
    };
    let class_allowed = entry.drive_class == drive.class
        || (entry.drive_class.as_str() == "coast_hauler"
            && matches!(drive.class.as_str(), "relief_cruiser" | "patrol_corvette"));
    if !class_allowed {
        return Err(PlanError::UnknownDriveClass {
            route: route.to_string(),
            expected: entry.drive_class.to_string(),
            actual: drive.class.to_string(),
        });
    }
    if payload_kg > drive.payload_ceiling_kg {
        return Err(PlanError::Overloaded {
            payload_kg,
            ceiling_kg: drive.payload_ceiling_kg,
        });
    }
    if matches!(drive.law, DriveLaw::Flip { .. }) {
        throttle(drive)?;
    }
    let mut legs: Vec<LegPlan> = Vec::with_capacity(entry.legs.len());
    let mut from = body_of(sky, pack, &entry.from)?;
    let mut from_place = &entry.from;
    let mut t0 = depart_ic;
    for leg in &entry.legs {
        let to = body_of(sky, pack, &leg.to)?;
        // Doc 20 cut SM.2 (D-20-3; the SM.2 brief's lead rulings 3 and 4): only a
        // leg one of whose ends is a site meets the landing law, and only a site
        // end pays the ascent — one statement, no other end pays. The seconds are
        // unchanged: a same-body hop is its `base_s` through the laden step.
        let mut ascent: u32 = 0;
        for place in [from_place, &leg.to] {
            if let Some(end) = site_end(pack, place) {
                let paid = site_end_ascent(drive, dry_kg, payload_kg, place, end)?;
                ascent = ascent.checked_add(paid).ok_or(PlanError::Overflow)?;
            }
        }
        let (dist_km, secs) = if to == from {
            (0, laden(leg.base_s, drive, payload_kg)?)
        } else {
            intercept_passes(
                sky,
                &from,
                &to,
                t0,
                drive,
                dry_kg,
                payload_kg,
                INTERCEPT_PASSES,
            )?
            .last()
            .copied()
            .ok_or(PlanError::Overflow)?
        };
        let t1 = t0.checked_add(i64::from(secs)).ok_or(PlanError::Overflow)?;
        legs.push(LegPlan {
            to: leg.to.clone(),
            body: to.clone(),
            dist_km,
            secs,
            t0,
            t1,
            ascent_mps: ascent,
            coast_s: 0,
        });
        from = to;
        from_place = &leg.to;
        t0 = t1;
    }
    let total_s = legs
        .last()
        .map(|last| last.t1)
        .ok_or(PlanError::Overflow)?
        .checked_sub(depart_ic)
        .ok_or(PlanError::Overflow)?;
    let burn_t = passage_burn(drive, dry_kg, payload_kg, &legs)?;
    let crew = crew_days(occupants, &legs)?;
    let plan = PassagePlan {
        route: route.clone(),
        law: CanonicalId::new(drive.law.word()).map_err(|_| PlanError::Overflow)?,
        depart_ic,
        sky_rev: *sky_rev,
        legs,
        total_s,
        burn_t,
        crew_days: crew,
        throttle_permille: drive.throttle_permille,
        landed_crew_days: 0,
        asked: None,
    };
    plan.check().map_err(|_| PlanError::Overflow)?;
    Ok(plan)
}

/// Whether `plan` calls at the places of `route`, in order and on the same bodies.
pub(crate) fn follows(pack: &RulesPack, route: &RouteEntry, plan: &PassagePlan) -> bool {
    route.legs.len() == plan.legs.len()
        && route.legs.iter().zip(&plan.legs).all(|(authored, frozen)| {
            authored.to == frozen.to
                && matches!(pack.entry(&authored.to), Some(PackEntry::Location(location))
                    if location.body.as_ref() == Some(&frozen.body))
        })
}

/// The places that a listed route calls at before its destination.
pub(crate) fn waypoints_of<'p>(
    pack: &'p RulesPack,
    route: &CanonicalId,
) -> impl Iterator<Item = &'p CanonicalId> {
    let legs = match pack.entry(route) {
        Some(PackEntry::Route(entry)) => entry.legs.as_slice(),
        _ => &[],
    };
    let waypoints = legs.len().saturating_sub(1);
    legs.iter().take(waypoints).map(|leg| &leg.to)
}

/// Whether a listed route calls at `via` before its destination.
fn calls_at(pack: &RulesPack, route: &CanonicalId, via: &CanonicalId) -> bool {
    waypoints_of(pack, route).any(|place| place == via)
}

/// The listed `routes` that call at `via`, or all of them without one.
fn considered<'r>(
    pack: &RulesPack,
    routes: &'r [CanonicalId],
    via: Option<&CanonicalId>,
) -> Result<Vec<&'r CanonicalId>, PlanError> {
    let Some(via) = via else {
        return Ok(routes.iter().collect());
    };
    let calling: Vec<&CanonicalId> = routes
        .iter()
        .filter(|route| calls_at(pack, route, via))
        .collect();
    if calling.is_empty() {
        return Err(PlanError::NoRouteVia {
            via: via.to_string(),
        });
    }
    Ok(calling)
}

/// **Choose a route to a destination** (D-18-47; D-19-13): plan each listed
/// route in order — the first that cannot be planned refuses (a listed route
/// that cannot be planned is a content defect, never skipped; lead ruling L22) —
/// and keep the best under `policy`, ties to the earlier listing. With `via`,
/// only the listed routes that call at that place before their destination are
/// considered.
///
/// # Errors
///
/// [`PlanError::NoRouteVia`] when no listed route calls at `via`,
/// [`PlanError::UnknownRoute`] for an empty list, and the first route's own
/// refusal.
#[allow(clippy::too_many_arguments)] // §4.8's signature, kept whole
pub fn choose_route(
    sky: &Sky,
    pack: &RulesPack,
    routes: &[CanonicalId],
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    occupants: u32,
    depart_ic: i64,
    policy: RoutePolicy,
    via: Option<&CanonicalId>,
) -> Result<PassagePlan, PlanError> {
    let sky_rev = sky.revision().map_err(|_| PlanError::SkyUnavailable)?;
    choose_route_with_rev(
        sky, &sky_rev, pack, routes, drive, dry_kg, payload_kg, occupants, depart_ic, policy, via,
    )
}

/// [`choose_route`] reusing a precomputed [`Sky::revision`] digest (`P2-TSW-19`).
#[allow(clippy::too_many_arguments)]
pub(crate) fn choose_route_with_rev(
    sky: &Sky,
    sky_rev: &DefinitionDigest,
    pack: &RulesPack,
    routes: &[CanonicalId],
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    occupants: u32,
    depart_ic: i64,
    policy: RoutePolicy,
    via: Option<&CanonicalId>,
) -> Result<PassagePlan, PlanError> {
    let mut best: Option<PassagePlan> = None;
    for route in considered(pack, routes, via)? {
        let plan = plan_passage_with_rev(
            sky, sky_rev, pack, route, drive, dry_kg, payload_kg, occupants, depart_ic,
        )?;
        let better = best.as_ref().is_none_or(|current| match policy {
            RoutePolicy::Fastest => plan.total_s < current.total_s,
            RoutePolicy::Cheapest => {
                plan.burn_t < current.burn_t
                    || (plan.burn_t == current.burn_t && plan.total_s < current.total_s)
            }
        });
        if better {
            best = Some(plan);
        }
    }
    best.ok_or_else(|| PlanError::UnknownRoute {
        route: "(none listed)".to_owned(),
    })
}

/// **What a passage may spend** (doc 54 unit DP.2): given by the caller, since a `fill` may spend a
/// full tank and the departure what is aboard and free.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Spend {
    /// The most reaction mass, tonnes.
    pub burn_t: u64,
    /// The most stores, crew-days.
    pub crew_days: u64,
}

/// **The passage that a captain asked for** (doc 54 unit DP.2): [`choose_route`] with an hour or a
/// limit of fuel `asked`. The plan records what was asked.
///
/// - **An hour**: of the routes that are there by it, the one that burns least at that very second,
///   ties to the fewer crew-days and then to the earlier listing.
/// - **Fuel alone**: the soonest arrival that burns no more.
///
/// Without `spend` the hour stands, and what does not keep it is refused. With it, for a queued
/// departure, the hour gives way: the latest arrival at or before it that both stores allow, else the
/// soonest that both allow. She is refused only when none does.
///
/// # Errors
///
/// [`choose_route`]'s, and [`PlanError::TooSoon`], [`PlanError::OverFuel`],
/// [`PlanError::FuelTooLittle`], [`PlanError::StoresTooFew`] and [`PlanError::OneTime`].
#[allow(clippy::too_many_arguments)] // the planner's inputs, kept whole
pub fn choose_route_aimed(
    sky: &Sky,
    sky_rev: &DefinitionDigest,
    pack: &RulesPack,
    routes: &[CanonicalId],
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    occupants: u32,
    depart_ic: i64,
    via: Option<&CanonicalId>,
    asked: AskedPassage,
    spend: Option<Spend>,
) -> Result<PassagePlan, PlanError> {
    let mut ways: Vec<Way<'_>> = Vec::new();
    for route in considered(pack, routes, via)? {
        let soonest = plan_passage_with_rev(
            sky, sky_rev, pack, route, drive, dry_kg, payload_kg, occupants, depart_ic,
        )?;
        let from = match pack.entry(route) {
            Some(PackEntry::Route(entry)) => body_of(sky, pack, &entry.from)?,
            _ => return Err(PlanError::Overflow),
        };
        ways.push(Way {
            sky,
            drive,
            dry_kg,
            payload_kg,
            occupants,
            from,
            soonest,
        });
    }
    let plan = aimed(&ways, asked, spend)?;
    Ok(PassagePlan {
        asked: Some(asked),
        ..plan
    })
}

/// [`choose_route_aimed`] over the ways that are considered.
fn aimed(
    ways: &[Way<'_>],
    asked: AskedPassage,
    spend: Option<Spend>,
) -> Result<PassagePlan, PlanError> {
    let soonest = ways
        .iter()
        .map(|way| &way.soonest)
        .min_by_key(|plan| plan.total_s)
        .ok_or_else(|| PlanError::UnknownRoute {
            route: "(none listed)".to_owned(),
        })?;
    if !ways.iter().any(Way::can_coast) {
        return match spend {
            Some(_) => Ok(soonest.clone()),
            None => Err(PlanError::OneTime {
                total_s: soonest.total_s,
            }),
        };
    }
    let fits = |plan: &PassagePlan| {
        spend.is_none_or(|most| {
            plan.burn_t <= most.burn_t && u64::from(plan.crew_days) <= most.crew_days
        })
    };
    if let Some(arrive_ic) = asked.arrive_ic {
        let total_s = arrive_ic.saturating_sub(soonest.depart_ic);
        let mut by_hour: Vec<PassagePlan> = Vec::new();
        for way in ways {
            by_hour.extend(way.at(total_s, FINAL_PASSES)?);
        }
        let least = by_hour
            .iter()
            .filter(|plan| fits(plan))
            .min_by_key(|plan| (plan.burn_t, plan.crew_days));
        match (least, spend) {
            (Some(plan), Some(_)) => return Ok(plan.clone()),
            (Some(plan), None) => {
                return match asked.fuel_t {
                    Some(fuel_t) if plan.burn_t > fuel_t => Err(PlanError::OverFuel {
                        arrive_ic,
                        burn_t: plan.burn_t,
                        fuel_t,
                    }),
                    _ => Ok(plan.clone()),
                };
            }
            (None, None) => {
                return Err(PlanError::TooSoon {
                    arrive_ic,
                    soonest_ic: soonest.depart_ic.saturating_add(soonest.total_s),
                    burn_t: soonest.burn_t,
                });
            }
            (None, Some(most)) => {
                // An earlier arrival takes fewer stores and more fuel, so it is looked for only where
                // the fuel is there.
                let mut best: Option<PassagePlan> = None;
                if by_hour.iter().any(|plan| plan.burn_t <= most.burn_t) {
                    for way in ways {
                        if let Some(plan) = way.latest_within(total_s, &fits)?
                            && best.as_ref().is_none_or(|b| plan.total_s > b.total_s)
                        {
                            best = Some(plan);
                        }
                    }
                }
                if let Some(plan) = best {
                    return Ok(plan);
                }
            }
        }
    }
    soonest_within(
        ways,
        spend.unwrap_or(Spend {
            burn_t: asked.fuel_t.unwrap_or(u64::MAX),
            crew_days: u64::MAX,
        }),
    )
}

/// The soonest arrival over `ways` that spends no more than `most`. The burn need not fall with every
/// later hour, since the bodies move, so steps of [`COAST_STEP_S`] look for the first hour that is
/// cheap enough, and the last step is then halved.
fn soonest_within(ways: &[Way<'_>], most: Spend) -> Result<PassagePlan, PlanError> {
    let mut best: Option<PassagePlan> = None;
    let mut least_t = u64::MAX;
    let mut days: Option<u32> = None;
    for way in ways {
        let sooner = |total_s: i64| best.as_ref().is_none_or(|plan| total_s < plan.total_s);
        let mut found = (way.soonest.burn_t <= most.burn_t).then(|| way.soonest.clone());
        least_t = least_t.min(way.soonest.burn_t);
        let mut low = way.soonest.total_s;
        while found.is_none() && sooner(low) {
            let step = low.saturating_add(COAST_STEP_S);
            if step > MAX_COAST_SEARCH_S {
                break;
            }
            let burn = way.at(step, SEARCH_PASSES)?.map(|plan| plan.burn_t);
            least_t = least_t.min(burn.unwrap_or(u64::MAX));
            if burn.is_some_and(|burn_t| burn_t <= most.burn_t) {
                let cheap = |plan: &PassagePlan| plan.burn_t <= most.burn_t;
                found = way.edge(step, low, &cheap)?;
            }
            low = step;
        }
        let Some(plan) = found else {
            continue;
        };
        if u64::from(plan.crew_days) > most.crew_days {
            days = Some(days.map_or(plan.crew_days, |least| least.min(plan.crew_days)));
        } else if sooner(plan.total_s) {
            best = Some(plan);
        }
    }
    best.ok_or(match days {
        Some(crew_days) => PlanError::StoresTooFew {
            crew_days,
            have: most.crew_days,
        },
        None => PlanError::FuelTooLittle {
            fuel_t: most.burn_t,
            least_t,
        },
    })
}

/// One listed route for one load and departure, with its soonest passage.
struct Way<'a> {
    sky: &'a Sky,
    drive: &'a HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    occupants: u32,
    /// The body that she leaves.
    from: CanonicalId,
    soonest: PassagePlan,
}

impl Way<'_> {
    /// Whether some leg has a distance to coast over.
    fn can_coast(&self) -> bool {
        matches!(self.drive.law, DriveLaw::Flip { .. })
            && self.soonest.legs.iter().any(|leg| leg.dist_km > 0)
    }

    /// **The passage that takes `total_s` exactly, on the least fuel**: every leg with a distance is
    /// stretched by one factor, and the distances are measured again at the new instants, at most
    /// `passes` times. `None` when it cannot be flown so fast. The soonest passage is itself.
    ///
    /// A leg of `T` seconds that needs `Tmin = 2√(d / a)` coasts `⌊√(T² − Tmin²)⌋` of them, frozen here.
    #[allow(
        clippy::cast_precision_loss,
        clippy::cast_possible_truncation,
        clippy::cast_sign_loss
    )]
    fn at(&self, total_s: i64, passes: usize) -> Result<Option<PassagePlan>, PlanError> {
        if total_s == self.soonest.total_s {
            return Ok(Some(self.soonest.clone()));
        }
        if total_s < self.soonest.total_s || !self.can_coast() {
            return Ok(None);
        }
        let accel = flip_accel_mps2(self.drive, self.dry_kg, self.payload_kg)
            .filter(|a| *a > 0.0 && a.is_finite())
            .ok_or(PlanError::Overflow)?;
        let least_s = |dist_km: u64| 2.0 * (dist_km as f64 * 1_000.0 / accel).sqrt();
        let mut legs = self.soonest.legs.clone();
        let hops_s: i64 = legs
            .iter()
            .filter(|leg| leg.dist_km == 0)
            .map(|leg| i64::from(leg.secs))
            .sum();
        let shared_s = total_s.saturating_sub(hops_s);
        let mut seen: Vec<u32> = Vec::new();
        for _ in 0..passes {
            let sum_s: f64 = legs.iter().map(|leg| least_s(leg.dist_km)).sum();
            let mut rest_s = shared_s;
            let mut t0 = self.soonest.depart_ic;
            let last = legs.iter().rposition(|leg| leg.dist_km > 0);
            for (index, leg) in legs.iter_mut().enumerate() {
                if leg.dist_km > 0 {
                    let share = shared_s as f64 * least_s(leg.dist_km) / sum_s;
                    let secs = if Some(index) == last {
                        rest_s
                    } else {
                        share.floor() as i64
                    };
                    rest_s = rest_s.saturating_sub(secs);
                    leg.secs = u32::try_from(secs).map_err(|_| PlanError::Overflow)?;
                }
                leg.t0 = t0;
                leg.t1 = t0
                    .checked_add(i64::from(leg.secs))
                    .ok_or(PlanError::Overflow)?;
                t0 = leg.t1;
            }
            let secs: Vec<u32> = legs.iter().map(|leg| leg.secs).collect();
            if secs == seen {
                break;
            }
            seen = secs;
            let mut from = &self.from;
            for leg in &mut legs {
                if leg.dist_km > 0 {
                    leg.dist_km = leg_distance_km(self.sky, from, leg.t0, &leg.body, leg.t1)
                        .ok_or_else(|| PlanError::UnknownBody {
                            place: leg.to.to_string(),
                        })?
                        .max(1);
                }
                from = &leg.body;
            }
        }
        for leg in legs.iter_mut().filter(|leg| leg.dist_km > 0) {
            let (secs, least_s) = (f64::from(leg.secs), least_s(leg.dist_km));
            if secs < least_s {
                return Ok(None);
            }
            let coast_s = (secs * secs - least_s * least_s).sqrt().floor() as u32;
            leg.coast_s = coast_s.min(leg.secs.saturating_sub(1));
        }
        let plan = PassagePlan {
            total_s,
            burn_t: passage_burn(self.drive, self.dry_kg, self.payload_kg, &legs)?,
            crew_days: crew_days(self.occupants, &legs)?,
            legs,
            ..self.soonest.clone()
        };
        plan.check().map_err(|_| PlanError::Overflow)?;
        Ok(Some(plan))
    }

    /// The last passage that `fits` between `good`, which does, and `bad`, which does not: halved to
    /// one second, and flown with every pass. Where those tell another tale, the next that `fits`
    /// towards `good`.
    fn edge(
        &self,
        good: i64,
        bad: i64,
        fits: &dyn Fn(&PassagePlan) -> bool,
    ) -> Result<Option<PassagePlan>, PlanError> {
        let (mut near, mut far) = (good, bad);
        while near.abs_diff(far) > 1 {
            let mid = near.midpoint(far);
            if self.at(mid, SEARCH_PASSES)?.as_ref().is_some_and(fits) {
                near = mid;
            } else {
                far = mid;
            }
        }
        let back = (good - bad).signum();
        let mut off = 0_i64;
        loop {
            let total_s = near.saturating_add(back.saturating_mul(off));
            let plan = self.at(total_s, FINAL_PASSES)?;
            if plan.as_ref().is_some_and(fits) {
                return Ok(plan);
            }
            if off > COAST_STEP_S {
                return Ok(None);
            }
            off = off.saturating_mul(2).max(1);
        }
    }

    /// The latest passage of less than `total_s` that `fits`, in steps back from it.
    fn latest_within(
        &self,
        total_s: i64,
        fits: &dyn Fn(&PassagePlan) -> bool,
    ) -> Result<Option<PassagePlan>, PlanError> {
        let mut high = total_s;
        while high > self.soonest.total_s {
            let step = high.saturating_sub(COAST_STEP_S).max(self.soonest.total_s);
            if self.at(step, SEARCH_PASSES)?.as_ref().is_some_and(fits) {
                return self.edge(step, high, fits);
            }
            high = step;
        }
        Ok(None)
    }
}

/// Resolve a pack location's body or a sky body id directly (`SF.R4`, `D-35-6`).
pub fn body_or_place_of(
    sky: &Sky,
    pack: &RulesPack,
    place: &CanonicalId,
) -> Result<CanonicalId, PlanError> {
    if let Ok(body) = body_of(sky, pack, place) {
        return Ok(body);
    }
    if sky.epoch_of(place).is_some() {
        return Ok(place.clone());
    }
    Err(PlanError::NoSkyLeg {
        place: place.to_string(),
    })
}

/// Velocity-matching Δv penalty (m/s) for a free-flight ship at `(pos_km, vel_mps)` intercepting
/// `target_pos_km` moving at `target_vel_mps` (`SF.R4`, `D-35-6`).
///
/// Accounts for both relative speed `|v_ship - v_target|` and recession rate along the line of
/// sight (`max(0, -(v_rel · d_hat))`), so a hull moving away from a port requires strictly more
/// Δv and reaction mass than one co-moving or closing with it.
#[allow(
    clippy::cast_precision_loss,
    clippy::cast_possible_truncation,
    clippy::cast_sign_loss
)]
pub fn free_flight_velocity_dv_mps(
    pos_km: PosKm,
    target_pos_km: PosKm,
    vel_mps: [i32; 3],
    target_vel_mps: [i32; 3],
) -> Result<u32, PlanError> {
    let [vx, vy, vz] = vel_mps;
    let [tvx, tvy, tvz] = target_vel_mps;
    let rvx = f64::from(vx) - f64::from(tvx);
    let rvy = f64::from(vy) - f64::from(tvy);
    let rvz = f64::from(vz) - f64::from(tvz);
    let rel_speed = (rvx * rvx + rvy * rvy + rvz * rvz).sqrt();

    let dx = (target_pos_km.x as f64) - (pos_km.x as f64);
    let dy = (target_pos_km.y as f64) - (pos_km.y as f64);
    let dz = (target_pos_km.z as f64) - (pos_km.z as f64);
    let chord_km = (dx * dx + dy * dy + dz * dz).sqrt();
    let recession_mps = if chord_km > 0.0 {
        let closing_mps = (rvx * dx + rvy * dy + rvz * dz) / chord_km;
        (-closing_mps).max(0.0)
    } else {
        0.0
    };

    let dv = (rel_speed + recession_mps).ceil();
    if !dv.is_finite() || dv < 0.0 || dv > f64::from(u32::MAX) {
        return Err(PlanError::Overflow);
    }
    Ok(dv as u32)
}

/// **Plan a passage from arbitrary 3D heliocentric coordinates `(pos_km, vel_mps)` to a port or
/// body `target_place`** (`SF.R4`, `D-35-6`, `docs/design/35a-space-flight-review.md` §8.3).
///
/// Reuses [`detour_km`] (solar keep-out), [`leg_seconds`], [`passage_burn`] (rocket equation),
/// and [`crew_days`] over [`INTERCEPT_PASSES`] fixed-point intercept passes, folding the ship's
/// live 3D velocity vector `vel_mps` relative to the target body's orbital velocity at arrival
/// into the leg's Δv (`ascent_mps`) so [`passage_burn`] and `BurnProvider` agree to the tonne.
///
/// # Errors
///
/// Returns [`PlanError`] if `target_place` has no sky body, `payload_kg` exceeds the drive's
/// ceiling, the throttle is out of bounds, or arithmetic overflows.
#[allow(clippy::too_many_arguments, clippy::cast_precision_loss)]
pub fn plan_passage_from(
    sky: &Sky,
    pack: &RulesPack,
    pos_km: PosKm,
    vel_mps: [i32; 3],
    target_place: &CanonicalId,
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    occupants: u32,
    depart_ic: i64,
) -> Result<PassagePlan, PlanError> {
    plan_passage_from_place(
        sky,
        pack,
        None,
        pos_km,
        vel_mps,
        target_place,
        drive,
        dry_kg,
        payload_kg,
        occupants,
        depart_ic,
    )
}

/// Plan a direct free-flight passage from an optional departure place `from_place` (e.g. a
/// surface extraction pad's `def.location`) at `(pos_km, vel_mps)` to `target_place` (M7).
///
/// Enforces [`site_end_ascent`] (1.20 TWR floor + surface ascent Δv) on both `from_place` (when
/// it is a surface site) and `target_place` (when it is a surface site).
///
/// # Errors
///
/// Returns [`PlanError`] if `target_place` has no sky body, `payload_kg` exceeds the drive's
/// ceiling, the throttle is out of bounds, a surface site end fails the 1.20 TWR law, or
/// arithmetic overflows.
#[allow(clippy::too_many_arguments, clippy::cast_precision_loss)]
pub(crate) fn plan_passage_from_place(
    sky: &Sky,
    pack: &RulesPack,
    from_place: Option<&CanonicalId>,
    pos_km: PosKm,
    vel_mps: [i32; 3],
    target_place: &CanonicalId,
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    occupants: u32,
    depart_ic: i64,
) -> Result<PassagePlan, PlanError> {
    if payload_kg > drive.payload_ceiling_kg {
        return Err(PlanError::Overloaded {
            payload_kg,
            ceiling_kg: drive.payload_ceiling_kg,
        });
    }
    if matches!(drive.law, DriveLaw::Flip { .. })
        && !(MIN_EXPEDITION_THROTTLE_PERMILLE..=MAX_THROTTLE_PERMILLE)
            .contains(&drive.throttle_permille)
    {
        return Err(PlanError::Throttle {
            permille: drive.throttle_permille,
        });
    }
    let to_body = body_or_place_of(sky, pack, target_place)?;
    let from_ascent =
        match from_place.and_then(|place| site_end(pack, place).map(|end| (place, end))) {
            Some((place, end)) => site_end_ascent(drive, dry_kg, payload_kg, place, end)?,
            None => 0,
        };
    let target_ascent = match site_end(pack, target_place) {
        Some(end) => site_end_ascent(drive, dry_kg, payload_kg, target_place, end)?,
        None => 0,
    };
    let site_ascent = from_ascent
        .checked_add(target_ascent)
        .ok_or(PlanError::Overflow)?;

    let mut t1 = depart_ic;
    let mut dist_km: u64 = 0;
    let mut secs: u32 = 1;
    let mut vel_dv_mps: u32 = 0;
    for _ in 0..INTERCEPT_PASSES {
        let pb = sky
            .position_km(&to_body, t1)
            .ok_or_else(|| PlanError::UnknownBody {
                place: target_place.to_string(),
            })?;
        let vb = sky.velocity_mps(&to_body, t1).unwrap_or([0, 0, 0]);
        let chord = pos_km.distance_km(pb);
        let detour = detour_km(pos_km, pb, KEEP_OUT_AU * AU_KM as f64);
        dist_km = detour.max(chord);
        vel_dv_mps = free_flight_velocity_dv_mps(pos_km, pb, vel_mps, vb)?;
        let base_secs = if drive.throttle_permille < MIN_THROTTLE_PERMILLE {
            let a = flip_accel_mps2(drive, dry_kg, payload_kg).ok_or(PlanError::Overflow)?;
            if a <= 0.0 || !a.is_finite() {
                return Err(PlanError::Overflow);
            }
            let d_m = dist_km as f64 * 1_000.0;
            let s = (2.0 * (d_m / a).sqrt()).ceil();
            if !s.is_finite() || s < 0.0 || s > f64::from(u32::MAX) {
                return Err(PlanError::Overflow);
            }
            #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
            let s_u32 = s as u32;
            s_u32
        } else {
            leg_seconds(drive, dry_kg, payload_kg, dist_km)?
        };
        let vel_extra_secs = match flip_accel_mps2(drive, dry_kg, payload_kg) {
            Some(a) if a > 0.0 && a.is_finite() => {
                #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
                let extra = (f64::from(vel_dv_mps) / a).ceil() as u32;
                extra
            }
            _ => 0,
        };
        secs = base_secs.saturating_add(vel_extra_secs).max(60);
        t1 = depart_ic
            .checked_add(i64::from(secs))
            .ok_or(PlanError::Overflow)?;
        if dist_km == 0 {
            break;
        }
    }

    let ascent_mps = site_ascent
        .checked_add(vel_dv_mps)
        .ok_or(PlanError::Overflow)?
        .max(1);
    let leg = LegPlan {
        to: target_place.clone(),
        body: to_body,
        dist_km,
        secs,
        t0: depart_ic,
        t1,
        ascent_mps,
        coast_s: 0,
    };
    let legs = vec![leg];
    let total_s = i64::from(secs);
    let burn_t = passage_burn(drive, dry_kg, payload_kg, &legs)?;
    let crew = crew_days(occupants, &legs)?;
    let route_id = CanonicalId::new(format!("free_flight_{}", target_place.as_str()))
        .or_else(|_| CanonicalId::new("free_flight"))
        .map_err(|_| PlanError::Overflow)?;
    let plan = PassagePlan {
        route: route_id,
        law: CanonicalId::new(drive.law.word()).map_err(|_| PlanError::Overflow)?,
        depart_ic,
        sky_rev: sky.revision().map_err(|_| PlanError::SkyUnavailable)?,
        legs,
        total_s,
        burn_t,
        crew_days: crew,
        throttle_permille: drive.throttle_permille,
        landed_crew_days: 0,
        asked: None,
    };
    plan.check().map_err(|_| PlanError::Overflow)?;
    Ok(plan)
}

/// **The soonest passage in free flight that burns no more than `most_t` tonnes** (doc 54 unit DP.2):
/// [`plan_passage_from`], or, where that burns more, one with the drive off on a part of the way. Without
/// it a ship that left her passage in mid-coast, with fuel for the brake alone, would drift for good.
///
/// # Errors
///
/// [`plan_passage_from`]'s, and [`PlanError::FuelTooLittle`] when none of up to
/// [`MAX_COAST_SEARCH_S`] burns so little.
#[allow(
    clippy::too_many_arguments,
    clippy::cast_precision_loss,
    clippy::cast_possible_truncation,
    clippy::cast_sign_loss
)]
pub fn plan_passage_from_on(
    sky: &Sky,
    pack: &RulesPack,
    pos_km: PosKm,
    vel_mps: [i32; 3],
    target_place: &CanonicalId,
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    occupants: u32,
    depart_ic: i64,
    most_t: u64,
) -> Result<PassagePlan, PlanError> {
    let soonest = plan_passage_from(
        sky,
        pack,
        pos_km,
        vel_mps,
        target_place,
        drive,
        dry_kg,
        payload_kg,
        occupants,
        depart_ic,
    )?;
    if soonest.burn_t <= most_t {
        return Ok(soonest);
    }
    let leg = soonest.legs.first().ok_or(PlanError::Overflow)?;
    let accel = flip_accel_mps2(drive, dry_kg, payload_kg)
        .filter(|a| *a > 0.0 && a.is_finite())
        .ok_or(PlanError::Overflow)?;
    let ascent_mps = match site_end(pack, target_place) {
        Some(end) => site_end_ascent(drive, dry_kg, payload_kg, target_place, end)?,
        None => 0,
    };
    let coasting = |total_s: i64| -> Result<Option<PassagePlan>, PlanError> {
        let t1 = depart_ic.checked_add(total_s).ok_or(PlanError::Overflow)?;
        let to_km = sky
            .position_km(&leg.body, t1)
            .ok_or_else(|| PlanError::UnknownBody {
                place: target_place.to_string(),
            })?;
        let to_mps = sky.velocity_mps(&leg.body, t1).unwrap_or([0, 0, 0]);
        let shed_mps = free_flight_velocity_dv_mps(pos_km, to_km, vel_mps, to_mps)?;
        let detour = detour_km(pos_km, to_km, KEEP_OUT_AU * AU_KM as f64);
        let dist_km = detour.max(pos_km.distance_km(to_km));
        // As the plan at full burn counts it: the speed that she sheds takes time, and then her way.
        let way_s = total_s as f64 - (f64::from(shed_mps) / accel).ceil();
        let least_s = 2.0 * (dist_km as f64 * 1_000.0 / accel).sqrt();
        if dist_km == 0 || way_s < least_s {
            return Ok(None);
        }
        let secs = u32::try_from(total_s).map_err(|_| PlanError::Overflow)?;
        let coast_s = (way_s * way_s - least_s * least_s).sqrt().floor() as u32;
        let legs = vec![LegPlan {
            dist_km,
            secs,
            t1,
            ascent_mps: ascent_mps
                .checked_add(shed_mps)
                .ok_or(PlanError::Overflow)?
                .max(1),
            coast_s: coast_s.min(secs.saturating_sub(1)),
            ..leg.clone()
        }];
        let plan = PassagePlan {
            total_s,
            burn_t: passage_burn(drive, dry_kg, payload_kg, &legs)?,
            crew_days: crew_days(occupants, &legs)?,
            legs,
            ..soonest.clone()
        };
        plan.check().map_err(|_| PlanError::Overflow)?;
        Ok(Some(plan))
    };
    let mut least_t = soonest.burn_t;
    let mut high = soonest.total_s;
    let mut found = loop {
        high = high.saturating_add(COAST_STEP_S);
        if high > MAX_COAST_SEARCH_S {
            return Err(PlanError::FuelTooLittle {
                fuel_t: most_t,
                least_t,
            });
        }
        if let Some(plan) = coasting(high)? {
            if plan.burn_t <= most_t {
                break plan;
            }
            least_t = least_t.min(plan.burn_t);
        }
    };
    let mut low = high.saturating_sub(COAST_STEP_S);
    while high.saturating_sub(low) > 1 {
        let mid = low.midpoint(high);
        match coasting(mid)? {
            Some(plan) if plan.burn_t <= most_t => (high, found) = (mid, plan),
            _ => low = mid,
        }
    }
    Ok(found)
}

/// **Computed return-reserve figure (`RETURN_RESERVE`, `SF.R4`, `D-35-6`)**: the cheapest passage
/// from the ship's live `(pos_km, vel_mps)` to any open port in `open_ports`.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ReturnReserve {
    /// Nearest/cheapest open port place id.
    pub port: CanonicalId,
    /// Full [`PassagePlan`] back to `port`.
    pub plan: PassagePlan,
    /// Required reaction mass in kilograms (`plan.burn_t * 1_000`).
    pub reserve_kg: u64,
    /// Required Δv in m/s (`flip_profile`'s `dv_mps` ceiled).
    pub reserve_dv_mps: u32,
}

/// Compute [`ReturnReserve`] (`RETURN_RESERVE`, `D-35-6`) from `(pos_km, vel_mps)` across
/// `open_ports` using [`plan_passage_from`].
///
/// # Errors
///
/// Returns [`PlanError`] if `open_ports` is empty or no port can be planned.
#[allow(
    clippy::too_many_arguments,
    clippy::cast_possible_truncation,
    clippy::cast_sign_loss
)]
pub fn return_reserve_from(
    sky: &Sky,
    pack: &RulesPack,
    pos_km: PosKm,
    vel_mps: [i32; 3],
    open_ports: &[CanonicalId],
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    occupants: u32,
    depart_ic: i64,
) -> Result<ReturnReserve, PlanError> {
    let mut best: Option<(CanonicalId, PassagePlan)> = None;
    let mut first_err: Option<PlanError> = None;
    for port in open_ports {
        match plan_passage_from(
            sky, pack, pos_km, vel_mps, port, drive, dry_kg, payload_kg, occupants, depart_ic,
        ) {
            Ok(plan) => {
                let take = best.as_ref().is_none_or(|(_, cur)| {
                    plan.burn_t < cur.burn_t
                        || (plan.burn_t == cur.burn_t && plan.total_s < cur.total_s)
                });
                if take {
                    best = Some((port.clone(), plan));
                }
            }
            Err(err) => {
                first_err.get_or_insert(err);
            }
        }
    }
    let Some((port, plan)) = best else {
        return Err(first_err.unwrap_or_else(|| PlanError::UnknownRoute {
            route: "(no open ports)".to_owned(),
        }));
    };
    let reserve_kg = plan.burn_t.checked_mul(1_000).ok_or(PlanError::Overflow)?;
    let reserve_dv_mps = flip_profile(drive, dry_kg, payload_kg, &plan.legs).map_or(0, |prof| {
        prof.dv_mps.ceil().clamp(0.0, f64::from(u32::MAX)) as u32
    });
    Ok(ReturnReserve {
        port,
        plan,
        reserve_kg,
        reserve_dv_mps,
    })
}

/// Reaction mass in kilograms burned by a free-flight maneuver of `dv_mps` m/s under the
/// rocket equation (`m_total * (1 - exp(-dv / v_e))`, ceiled to whole kg; `SF.R4`, `D-35-6`).
///
/// # Errors
///
/// Returns [`PlanError::Overflow`] if the mass or exponential overflows.
#[allow(
    clippy::cast_precision_loss,
    clippy::cast_possible_truncation,
    clippy::cast_sign_loss
)]
pub fn burn_kg_for_dv(
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    dv_mps: u32,
) -> Result<u64, PlanError> {
    burn_kg_for_law_dv(&drive.law, dry_kg, payload_kg, dv_mps)
}

/// Reaction mass in kilograms burned by a maneuver of `dv_mps` m/s under `law` (`SF.R4`, `SF.R11`, `D-35-6`).
///
/// # Errors
///
/// Returns [`PlanError::Overflow`] if the mass or exponential overflows.
#[allow(
    clippy::cast_precision_loss,
    clippy::cast_possible_truncation,
    clippy::cast_sign_loss
)]
pub fn burn_kg_for_law_dv(
    law: &DriveLaw,
    dry_kg: u64,
    payload_kg: u64,
    dv_mps: u32,
) -> Result<u64, PlanError> {
    if dv_mps == 0 {
        return Ok(0);
    }
    let mass_kg = dry_kg.checked_add(payload_kg).ok_or(PlanError::Overflow)?;
    match *law {
        DriveLaw::Coast { burn_permille, .. } => {
            let grams = u128::from(mass_kg)
                .checked_mul(u128::from(burn_permille))
                .ok_or(PlanError::Overflow)?;
            u64::try_from(grams.div_ceil(1_000)).map_err(|_| PlanError::Overflow)
        }
        DriveLaw::Flip { exhaust_kms, .. } => {
            let ve_mps = f64::from(exhaust_kms) * 1_000.0;
            if ve_mps <= 0.0 {
                return Err(PlanError::Overflow);
            }
            let frac = 1.0 - (-f64::from(dv_mps) / ve_mps).exp();
            let burned = ((mass_kg as f64) * frac).ceil();
            if !burned.is_finite() || burned < 0.0 || burned > (u64::MAX as f64) {
                return Err(PlanError::Overflow);
            }
            Ok((burned as u64).max(1))
        }
    }
}

/// Remaining Δv budget in m/s for `propellant_kg` of reaction mass aboard (`v_e * ln(m_total / m_dry_without_prop)`,
/// `SF.R4`, `D-35-6`).
///
/// # Errors
///
/// Returns [`PlanError::Overflow`] if mass arithmetic overflows.
#[allow(
    clippy::cast_precision_loss,
    clippy::cast_possible_truncation,
    clippy::cast_sign_loss
)]
pub fn remaining_dv_mps_for_propellant(
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    propellant_kg: u64,
) -> Result<u32, PlanError> {
    if propellant_kg == 0 {
        return Ok(0);
    }
    let DriveLaw::Flip { exhaust_kms, .. } = drive.law else {
        return Ok(0);
    };
    let total_kg = dry_kg.checked_add(payload_kg).ok_or(PlanError::Overflow)?;
    let empty_kg = total_kg.saturating_sub(propellant_kg).max(dry_kg.max(1));
    if total_kg <= empty_kg {
        return Ok(0);
    }
    let ve_mps = f64::from(exhaust_kms) * 1_000.0;
    let dv = (ve_mps * ((total_kg as f64) / (empty_kg as f64)).ln()).floor();
    if !dv.is_finite() || dv < 0.0 {
        return Ok(0);
    }
    Ok(dv.min(f64::from(u32::MAX)) as u32)
}

/// **The flip law's figures for a planned passage** (D-19-8), for `+ship/plan`
/// and the chart: the acceleration flown (m/s²), the whole passage's `Δv` and
/// the peak velocity of its longest leg (both m/s). `None` under the coast law.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct FlipProfile {
    /// The acceleration at this load and throttle, m/s².
    pub accel_mps2: f64,
    /// `Σ a·t` over the seconds of the legs that she burns, m/s.
    pub dv_mps: f64,
    /// The highest speed on any leg, m/s: `√(d·a)`, or half its burn at `a` where she coasts.
    pub peak_mps: f64,
}

/// [`FlipProfile`] of `legs` under `drive` at a load.
#[must_use]
#[allow(clippy::cast_precision_loss)]
pub fn flip_profile(
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    legs: &[LegPlan],
) -> Option<FlipProfile> {
    let a = flip_accel_mps2(drive, dry_kg, payload_kg)?;
    let mut dv = 0.0_f64;
    let mut peak = 0.0_f64;
    for leg in legs {
        // Doc 20 cut SM.2 (§3.3): a site end's ascent is Δv the leg pays whatever
        // its distance (a same-body hop is `dist_km` 0 and pays only this).
        dv += f64::from(leg.ascent_mps);
        if leg.dist_km == 0 {
            continue;
        }
        let burn_s = f64::from(leg.secs.saturating_sub(leg.coast_s));
        dv += a * burn_s;
        peak = peak.max(if leg.coast_s > 0 {
            a * burn_s / 2.0
        } else {
            (leg.dist_km as f64 * 1_000.0 * a).sqrt()
        });
    }
    Some(FlipProfile {
        accel_mps2: a,
        dv_mps: dv,
        peak_mps: peak,
    })
}

/// **Where a ship is on her passage, and how fast** ([`motion_at`]).
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct PassageMotion {
    /// Her speed along the leg, m/s. 0 on a leg to a place on the same body, for which the plan
    /// has no distance.
    pub speed_mps: f64,
    /// Which leg of the plan she is on.
    pub leg: usize,
    /// How much of that leg she has made, `0.0..=1.0`.
    pub made: f64,
    /// What her drive gives, permille: the throttle of the plan while she burns, and 0 while she
    /// coasts.
    pub thrust_permille: u32,
}

/// **The motion of `plan`, `elapsed_s` after its departure**: [`leg_seconds`] read the other way.
/// That law makes a flip leg `T = 2√(d / a)` long, so she gains `a = 4d / T²` until `T / 2` and loses
/// it again after, and has made all of `d` just as the leg ends. Where the leg coasts, the two burns stand
/// at its ends with one speed between them. A leg under the coast law has one speed. `None`
/// for a plan without a leg.
#[must_use]
#[allow(clippy::cast_precision_loss)]
pub fn motion_at(plan: &PassagePlan, elapsed_s: i64) -> Option<PassageMotion> {
    let elapsed_s = elapsed_s.clamp(0, plan.total_s);
    let at = plan.depart_ic.saturating_add(elapsed_s);
    let last = plan.legs.len().checked_sub(1)?;
    let index = plan.legs.iter().position(|leg| at < leg.t1).unwrap_or(last);
    let leg = plan.legs.get(index)?;
    let span = f64::from(leg.secs.max(1));
    let flown = (at.saturating_sub(leg.t0) as f64 / span).clamp(0.0, 1.0);
    let mean_mps = leg.dist_km as f64 * 1_000.0 / span;
    let left = 1.0 - flown;
    let (speed_mps, made, thrust_permille) = if plan.law.as_str() == "flip" && leg.coast_s > 0 {
        let burn_s = f64::from(leg.secs.saturating_sub(leg.coast_s)) / 2.0;
        let cruise_s = span - burn_s;
        // Her share of the way from the nearer end, with `s` seconds flown from it.
        let ramp = |s: f64| s * s / (2.0 * burn_s) / cruise_s;
        let (from_start_s, to_end_s) = (flown * span, left * span);
        let cruise_mps = leg.dist_km as f64 * 1_000.0 / cruise_s;
        if from_start_s < burn_s {
            let speed_mps = cruise_mps * from_start_s / burn_s;
            (speed_mps, ramp(from_start_s), plan.throttle_permille)
        } else if to_end_s <= burn_s {
            let speed_mps = cruise_mps * to_end_s / burn_s;
            (speed_mps, 1.0 - ramp(to_end_s), plan.throttle_permille)
        } else {
            (cruise_mps, (from_start_s - burn_s / 2.0) / cruise_s, 0)
        }
    } else if plan.law.as_str() == "flip" {
        let made = if flown <= 0.5 {
            2.0 * flown * flown
        } else {
            1.0 - 2.0 * left * left
        };
        let speed_mps = 4.0 * mean_mps * flown.min(left);
        (speed_mps, made, plan.throttle_permille)
    } else {
        (mean_mps, flown, 0)
    };
    Some(PassageMotion {
        speed_mps,
        leg: index,
        made,
        thrust_permille,
    })
}

/// **The burns and the coasts of `plan`** (doc 54 unit DP.2), over all its legs in order: `burn`,
/// `coast` or `brake`, and the IC second after the departure at which each is over. A leg that burns
/// all the way turns in its middle.
#[must_use]
pub fn phases(plan: &PassagePlan) -> Vec<(&'static str, i64)> {
    let mut rows = Vec::with_capacity(plan.legs.len().saturating_mul(3));
    for leg in &plan.legs {
        let start = leg.t0.saturating_sub(plan.depart_ic);
        let end = leg.t1.saturating_sub(plan.depart_ic);
        if plan.law.as_str() != "flip" {
            rows.push(("coast", end));
            continue;
        }
        let burn_s = i64::from(leg.secs.saturating_sub(leg.coast_s)) / 2;
        let cut = start.saturating_add(burn_s);
        rows.push(("burn", cut));
        if leg.coast_s > 0 {
            rows.push(("coast", cut.saturating_add(i64::from(leg.coast_s))));
        }
        rows.push(("brake", end));
    }
    rows
}

/// **What she does `elapsed_s` after the departure of `plan`**: the phase of [`phases`] that she is in, the
/// IC second at which it is over, and the phase after it.
#[must_use]
pub fn phase_at(
    plan: &PassagePlan,
    elapsed_s: i64,
) -> Option<(&'static str, i64, Option<&'static str>)> {
    let rows = phases(plan);
    let index = rows.iter().position(|(_, until)| elapsed_s < *until)?;
    let (kind, until) = *rows.get(index)?;
    let next = rows.get(index.saturating_add(1)).map(|(kind, _)| *kind);
    Some((kind, until, next))
}

/// **The seconds that `plan` burns**: all of them, and those behind her `elapsed_s` after the
/// departure.
#[must_use]
pub fn burn_seconds(plan: &PassagePlan, elapsed_s: i64) -> (i64, i64) {
    let (mut all, mut flown, mut from) = (0_i64, 0_i64, 0_i64);
    for (kind, until) in phases(plan) {
        if kind != "coast" {
            all = all.saturating_add(until.saturating_sub(from));
            flown = flown.saturating_add(elapsed_s.clamp(from, until).saturating_sub(from));
        }
        from = until;
    }
    (all, flown)
}

/// **The drive law's fuel function** (§4.4 "The fuel function is the planner's
/// output"; lead ruling L19; D-19-8): Coast burns a fraction of departure mass
/// per departure, distance-free, so it ignores `legs` — `ceil((dry + payload) ×
/// burn_permille / 1 000 000)` **whole tonnes**, in checked `u128` (105‰ of
/// 382,184 kg is 41 t); Flip burns the rocket equation over the passage,
/// `ceil((dry + payload) · (1 − e^(−Δv / vₑ)))` whole tonnes, with `Δv = Σ a·t`
/// over the legs it flew.
///
/// # Errors
///
/// [`PlanError::Overflow`] when the arithmetic leaves its type.
#[allow(
    clippy::cast_precision_loss,
    clippy::cast_possible_truncation,
    clippy::cast_sign_loss
)]
pub fn passage_burn(
    drive: &HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    legs: &[LegPlan],
) -> Result<u64, PlanError> {
    match drive.law {
        DriveLaw::Coast { burn_permille, .. } => {
            let mass = u128::from(dry_kg)
                .checked_add(u128::from(payload_kg))
                .ok_or(PlanError::Overflow)?;
            let grams = mass
                .checked_mul(u128::from(burn_permille))
                .ok_or(PlanError::Overflow)?;
            u64::try_from(grams.div_ceil(1_000_000)).map_err(|_| PlanError::Overflow)
        }
        DriveLaw::Flip { exhaust_kms, .. } => {
            let profile =
                flip_profile(drive, dry_kg, payload_kg, legs).ok_or(PlanError::Overflow)?;
            let exhaust_mps = f64::from(exhaust_kms) * 1_000.0;
            if exhaust_mps <= 0.0 {
                return Err(PlanError::Overflow);
            }
            let mass = dry_kg.checked_add(payload_kg).ok_or(PlanError::Overflow)? as f64;
            let fraction = 1.0 - (-profile.dv_mps / exhaust_mps).exp();
            let tonnes = (mass * fraction / 1_000.0).ceil();
            if !tonnes.is_finite() || tonnes < 0.0 || tonnes > u64::MAX as f64 {
                return Err(PlanError::Overflow);
            }
            let tonnes = tonnes as u64;
            // Doc 20 cut SM.2 (§3.3): a leg touching a site burns at least a
            // tonne, after the ceil.
            if legs.iter().any(|leg| leg.ascent_mps > 0) {
                return Ok(tonnes.max(SITE_MIN_BURN_T));
            }
            Ok(tonnes)
        }
    }
}

/// **Crew-days** (D-18-30, the one rule): `occupants × Σ ceil(secs / 86 400)`,
/// each leg's whole IC days, checked.
///
/// # Errors
///
/// [`PlanError::Overflow`] when the arithmetic leaves `u32`.
pub fn crew_days(occupants: u32, legs: &[LegPlan]) -> Result<u32, PlanError> {
    let mut days: u32 = 0;
    for leg in legs {
        days = days
            .checked_add(leg.secs.div_ceil(DAY_SECS))
            .ok_or(PlanError::Overflow)?;
    }
    occupants.checked_mul(days).ok_or(PlanError::Overflow)
}

/// **The payload** (§4.2/§4.4; lead ruling L12): Σ over `accepted` goods of
/// `read(good) × mass_kg_per_unit`, plus `occupants × allowance_kg`, checked.
/// One function for `+ship/plan`, `+ship/undock` and the burn's prepare, so the
/// three can never disagree on what the hull weighs.
///
/// # Errors
///
/// [`PlanError::Unreadable`] for a good the table does not weigh, `read`'s own
/// refusal, and [`PlanError::Overflow`].
pub fn payload_kg(
    goods: &GoodsTable,
    accepted: &[CanonicalId],
    mut read: impl FnMut(&CanonicalId) -> Result<u64, PlanError>,
    occupants: u32,
    allowance_kg: u32,
) -> Result<u64, PlanError> {
    let mut total = u64::from(occupants)
        .checked_mul(u64::from(allowance_kg))
        .ok_or(PlanError::Overflow)?;
    for good in accepted {
        let per_unit = goods
            .good(good)
            .and_then(crate::definitions::GoodDef::mass_kg_per_unit)
            .ok_or_else(|| PlanError::Unreadable {
                what: format!("the mass of {good}"),
            })?;
        let qty = read(good)?;
        total = qty
            .checked_mul(per_unit)
            .and_then(|kg| total.checked_add(kg))
            .ok_or(PlanError::Overflow)?;
    }
    Ok(total)
}

/// **One rig in a hull's bay, as the payload counts it** (doc 20 §4.3, D-20-7;
/// cut SM.3a): the terrain vehicle, its dry mass (its spec's `dry_mass_t` ×
/// 1,000), its hopper vault and every good its hopper accepts. Frozen into the
/// filed passage (`PendingVoyage.carried`) because the burn's prepare cannot
/// read a placement, which is a legacy slot an `ActionTxn` cannot reach
/// (`mush-sim/src/journey.rs`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct CarriedRig {
    /// The terrain vehicle, `ObjId.0`.
    pub tv: u32,
    /// Its dry mass, kilograms.
    pub dry_kg: u64,
    /// Its hopper vault, `VaultId.0`; `None` reads as an empty hopper.
    pub hopper: Option<u64>,
    /// The goods its hopper accepts, in goods-table order.
    pub goods: Vec<CanonicalId>,
}

/// **What a bay's rigs weigh** (doc 20 §4.3, D-20-7; cut SM.3a): Σ of every
/// rig's `dry_kg`, plus — for a rig with a hopper — Σ over its `goods` of
/// `read(hopper, good) × mass_kg_per_unit`, checked. Added to [`payload_kg`] by
/// `+ship/plan`, `+ship/undock` and the burn's prepare, so a Dray-P with two
/// rigs aboard plans exactly as a Dray at equal total payload. A rig is placed
/// in the bay space, never the airlock, so it is never counted among the souls
/// aboard.
///
/// # Errors
///
/// [`PlanError::Unreadable`] for a good the table does not weigh, `read`'s own
/// refusal, and [`PlanError::Overflow`].
pub fn carried_kg(
    goods: &GoodsTable,
    rigs: &[CarriedRig],
    mut read: impl FnMut(u64, &CanonicalId) -> Result<u64, PlanError>,
) -> Result<u64, PlanError> {
    let mut total: u64 = 0;
    for rig in rigs {
        total = total.checked_add(rig.dry_kg).ok_or(PlanError::Overflow)?;
        let Some(hopper) = rig.hopper else {
            continue;
        };
        for good in &rig.goods {
            let per_unit = goods
                .good(good)
                .and_then(crate::definitions::GoodDef::mass_kg_per_unit)
                .ok_or_else(|| PlanError::Unreadable {
                    what: format!("the mass of {good}"),
                })?;
            let qty = read(hopper, good)?;
            total = qty
                .checked_mul(per_unit)
                .and_then(|kg| total.checked_add(kg))
                .ok_or(PlanError::Overflow)?;
        }
    }
    Ok(total)
}

mod coast_tests;

#[cfg(test)]
mod tests {
    use super::*;

    thread_local! {
        /// How often [`leg_distance_km`] was asked on this thread.
        pub(super) static MEASURED: std::cell::Cell<usize> = const { std::cell::Cell::new(0) };
    }

    fn cid(s: &str) -> CanonicalId {
        CanonicalId::new(s).expect("a canonical id")
    }

    fn leg(secs: u32) -> LegPlan {
        LegPlan {
            to: cid("x"),
            body: cid("x"),
            dist_km: 0,
            secs,
            t0: 0,
            t1: i64::from(secs),
            ascent_mps: 0,
            coast_s: 0,
        }
    }

    fn coast() -> HullDrive {
        HullDrive {
            class: cid("coast_hauler"),
            law: DriveLaw::Coast {
                kms: 226,
                burn_permille: 105,
            },
            payload_ceiling_kg: 181_000,
            throttle_permille: DEFAULT_THROTTLE_PERMILLE,
        }
    }

    /// The Dray's flip law since doc 19 cut A.2: a twentieth of a gravity at
    /// 421 t, exhaust at 2 % of c.
    fn flip() -> HullDrive {
        HullDrive {
            class: cid("coast_hauler"),
            law: DriveLaw::Flip {
                accel_mg: 50,
                exhaust_kms: 6_000,
                landing_accel_mg: None,
            },
            payload_ceiling_kg: 181_000,
            throttle_permille: DEFAULT_THROTTLE_PERMILLE,
        }
    }

    #[test]
    fn ic9_the_coast_burn_is_whole_tonnes_of_departure_mass() {
        let drive = coast();
        assert_eq!(passage_burn(&drive, 240_000, 142_184, &[]), Ok(41));
        assert_eq!(passage_burn(&drive, 240_000, 106_176, &[]), Ok(37));
        // L27: the full cargo with 40 t aboard burns exactly 40 t; with 39 t, 40 t.
        assert_eq!(passage_burn(&drive, 240_000, 140_184, &[]), Ok(40));
        assert_eq!(passage_burn(&drive, 240_000, 139_184, &[]), Ok(40));
        assert_eq!(passage_burn(&drive, u64::MAX, u64::MAX, &[]), {
            let grams = (u128::from(u64::MAX) * 2) * 105;
            u64::try_from(grams.div_ceil(1_000_000)).map_err(|_| PlanError::Overflow)
        });
    }

    #[test]
    fn ic9_crew_days_are_whole_days_per_leg_times_occupants() {
        assert_eq!(crew_days(1, &[leg(959_361), leg(735_600)]), Ok(21));
        assert_eq!(crew_days(1, &[leg(653_642), leg(852_473)]), Ok(18));
        assert_eq!(crew_days(2, &[leg(86_400), leg(1)]), Ok(4));
        assert_eq!(
            crew_days(u32::MAX, &[leg(86_401)]),
            Err(PlanError::Overflow)
        );
    }

    #[test]
    fn a2_the_flip_acceleration_is_thrust_limited_and_throttled() {
        let drive = flip();
        // At the rated maximum mass the acceleration is the authored 50 mg.
        let rated = flip_accel_mps2(&drive, 240_000, 181_000).expect("a flip drive");
        assert!((rated - 0.050 * G0_MPS2).abs() < 1e-9, "{rated}");
        // Lighter is faster: an empty hull (240 t) at 421/240 of it.
        let empty = flip_accel_mps2(&drive, 240_000, 0).expect("a flip drive");
        assert!((empty - rated * 421.0 / 240.0).abs() < 1e-9, "{empty}");
        // Half throttle halves it.
        let half = flip_accel_mps2(&drive.clone().at_throttle(500), 240_000, 181_000)
            .expect("a flip drive");
        assert!((half - rated / 2.0).abs() < 1e-9, "{half}");
        assert_eq!(flip_accel_mps2(&coast(), 240_000, 0), None);
    }

    #[test]
    fn a2_the_flip_leg_is_the_brachistochrone() {
        let drive = flip();
        // 1 AU at the rated load: t = 2 sqrt(d / a).
        let d_km = AU_KM;
        let a = 0.050 * G0_MPS2;
        #[allow(clippy::cast_precision_loss)]
        let want = (2.0 * ((d_km as f64 * 1_000.0) / a).sqrt()).ceil();
        let secs = leg_seconds(&drive, 240_000, 181_000, d_km).expect("plans");
        #[allow(clippy::cast_precision_loss)]
        let got = f64::from(secs);
        assert!((got - want).abs() < 1.0, "{got} against {want}");
        // Four times the distance is twice the time; half the throttle is sqrt 2 longer.
        let far = leg_seconds(&drive, 240_000, 181_000, d_km * 4).expect("plans");
        assert!((f64::from(far) - 2.0 * got).abs() <= 2.0);
        let slow =
            leg_seconds(&drive.clone().at_throttle(500), 240_000, 181_000, d_km).expect("plans");
        assert!((f64::from(slow) - got * 2.0_f64.sqrt()).abs() <= 2.0);
        // The band.
        assert_eq!(
            leg_seconds(&drive.clone().at_throttle(100), 240_000, 0, d_km),
            Err(PlanError::Throttle { permille: 100 })
        );
        assert_eq!(
            leg_seconds(&drive, 240_000, 181_001, d_km),
            Err(PlanError::Overloaded {
                payload_kg: 181_001,
                ceiling_kg: 181_000
            })
        );
        // The coast law is unchanged: ceil(d / kms), laden.
        assert_eq!(leg_seconds(&coast(), 240_000, 0, 226_000), Ok(1_000));
    }

    /// **The speed and the time of arrival are one law**: the speed is `a·t` up to the turn, where it
    /// is the peak that `+ship/plan` prints, and it falls as it rose. She comes to rest as the leg
    /// ends, and what she flew on the way is the whole distance.
    #[test]
    fn a_ship_under_way_moves_as_her_time_of_arrival_says() {
        let drive = flip().at_throttle(700);
        let dist_km = 414_000_000;
        let secs = leg_seconds(&drive, 240_000, 100_000, dist_km).expect("a leg");
        let flown = |to: i64, dist_km: u64| LegPlan {
            dist_km,
            t0: to - i64::from(secs),
            t1: to,
            ..leg(secs)
        };
        let total_s = 2 * i64::from(secs);
        let mut plan = PassagePlan {
            route: cid("r"),
            law: cid(drive.law.word()),
            depart_ic: 500,
            sky_rev: DefinitionDigest::from_bytes([7; 32]),
            legs: vec![flown(500 + total_s / 2, dist_km), flown(500 + total_s, 0)],
            total_s,
            burn_t: 1,
            crew_days: 1,
            throttle_permille: 700,
            landed_crew_days: 0,
            asked: None,
        };
        plan.check().expect("a plan");
        let at = |plan: &PassagePlan, t: i64| motion_at(plan, t).expect("a motion");
        let profile = flip_profile(&drive, 240_000, 100_000, &plan.legs).expect("a flip");
        let near = |got: f64, want: f64| (got / want - 1.0).abs() < 1e-3;

        let leg_s = i64::from(secs);
        for t in [leg_s / 10, leg_s / 4, leg_s / 2] {
            let speed = at(&plan, t).speed_mps;
            assert!(near(speed, profile.accel_mps2 * t as f64), "{t}: {speed}");
            assert!(near(at(&plan, leg_s - t).speed_mps, speed), "{t}");
        }
        assert!(near(at(&plan, leg_s / 2).speed_mps, profile.peak_mps));
        assert!((at(&plan, leg_s / 2).made - 0.5).abs() < 1e-3);
        let flown_m: f64 = (0..leg_s)
            .step_by(60)
            .map(|t| at(&plan, t).speed_mps * 60.0)
            .sum();
        assert!(near(flown_m, dist_km as f64 * 1_000.0), "{flown_m}");
        assert_eq!(at(&plan, 0).speed_mps, 0.0);
        assert_eq!((at(&plan, 0).leg, at(&plan, 0).made), (0, 0.0));
        assert_eq!(at(&plan, 0).thrust_permille, 700);
        // The second leg is a hop at one body: it has a time and no distance.
        assert_eq!(at(&plan, leg_s + 9).speed_mps, 0.0);
        let landed = at(&plan, total_s + 9);
        assert_eq!((landed.leg, landed.made), (1, 1.0));

        // A coast has one speed all the way, and its drive rests.
        plan.law = cid(coast().law.word());
        let coasting = at(&plan, leg_s / 4);
        assert!(near(
            coasting.speed_mps,
            dist_km as f64 * 1_000.0 / leg_s as f64
        ));
        assert!((coasting.made - 0.25).abs() < 1e-3);
        assert_eq!(coasting.thrust_permille, 0);
    }

    #[test]
    fn a2_the_flip_burn_is_the_rocket_equation_and_grows_with_distance() {
        let drive = flip();
        let plan = |d_km: u64| -> (u32, u64) {
            let secs = leg_seconds(&drive, 240_000, 142_188, d_km).expect("plans");
            let legs = [LegPlan {
                to: cid("x"),
                body: cid("x"),
                dist_km: d_km,
                secs,
                t0: 0,
                t1: i64::from(secs),
                ascent_mps: 0,
                coast_s: 0,
            }];
            (
                secs,
                passage_burn(&drive, 240_000, 142_188, &legs).expect("burns"),
            )
        };
        let (near_s, near_t) = plan(AU_KM);
        let (far_s, far_t) = plan(AU_KM * 4);
        assert!(
            far_s > near_s && far_t > near_t,
            "farther is longer and costlier"
        );
        // Δv = a·t; the fraction is 1 − e^(−Δv/vₑ); whole tonnes up.
        let a = flip_accel_mps2(&drive, 240_000, 142_188).expect("a");
        let dv = a * f64::from(near_s);
        #[allow(clippy::cast_precision_loss)]
        let want = ((240_000.0 + 142_188.0) * (1.0 - (-dv / 6_000_000.0).exp()) / 1_000.0).ceil();
        #[allow(clippy::cast_precision_loss)]
        let got = near_t as f64;
        assert!((got - want).abs() < 0.5, "{got} against {want}");
        // A half-throttle passage burns less (Δv ∝ √a) and takes longer.
        let slow = drive.clone().at_throttle(500);
        let secs = leg_seconds(&slow, 240_000, 142_188, AU_KM).expect("plans");
        let legs = [LegPlan {
            to: cid("x"),
            body: cid("x"),
            dist_km: AU_KM,
            secs,
            t0: 0,
            t1: i64::from(secs),
            ascent_mps: 0,
            coast_s: 0,
        }];
        let thrifty = passage_burn(&slow, 240_000, 142_188, &legs).expect("burns");
        assert!(thrifty < near_t && secs > near_s, "{thrifty} t in {secs} s");
        // No legs flown, nothing burned.
        assert_eq!(passage_burn(&drive, 240_000, 142_188, &[]), Ok(0));
    }

    #[test]
    fn a2_the_keep_out_detours_a_chord_through_the_sun_and_leaves_others_alone() {
        let au = AU_KM as f64;
        let r = KEEP_OUT_AU * au;
        let at = |x: f64, y: f64| PosKm {
            #[allow(clippy::cast_possible_truncation)]
            x: (x * au).round() as i64,
            #[allow(clippy::cast_possible_truncation)]
            y: (y * au).round() as i64,
            z: 0,
        };
        // Opposite sides of the Sun: the chord runs through it; the detour is the
        // two tangents plus the arc, longer than the chord by about 2R(π/2 − 1)...
        let (a, b) = (at(1.0, 0.0), at(-1.0, 0.0));
        let chord = a.distance_km(b);
        let detour = detour_km(a, b, r);
        assert!(detour > chord, "{detour} over {chord}");
        // ...exactly: 2·sqrt(1 − R²) + R·(π − 2·acos(R)).
        let want = 2.0 * (1.0 - KEEP_OUT_AU * KEEP_OUT_AU).sqrt()
            + KEEP_OUT_AU * (std::f64::consts::PI - 2.0 * KEEP_OUT_AU.acos());
        #[allow(clippy::cast_precision_loss)]
        let got = detour as f64 / au;
        assert!((got - want).abs() < 1e-6, "{got} against {want}");
        // A chord that clears the disc is the chord.
        let (c, d) = (at(1.0, 0.0), at(0.0, 1.0));
        assert_eq!(detour_km(c, d, r), c.distance_km(d));
        // Ceres to Mars at the lane's epoch clears it by a wide margin.
        let (ceres, mars) = (at(2.866, 0.0), at(1.4454, 0.1));
        assert_eq!(detour_km(ceres, mars, r), ceres.distance_km(mars));
        // An end inside the disc plans its chord.
        let (inside, out) = (at(0.1, 0.0), at(-1.0, 0.0));
        assert_eq!(detour_km(inside, out, r), inside.distance_km(out));
    }

    #[test]
    fn a2_the_route_policy_words_round_trip() {
        for policy in [RoutePolicy::Fastest, RoutePolicy::Cheapest] {
            assert_eq!(RoutePolicy::parse(policy.word()), Some(policy));
        }
        assert_eq!(RoutePolicy::parse("thrifty"), Some(RoutePolicy::Cheapest));
        assert_eq!(RoutePolicy::parse("slow"), None);
        assert_eq!(RoutePolicy::default(), RoutePolicy::Fastest);
    }

    /// **Doc 20 cut SM.2 (D-20-3)**: the thrust-to-weight is an integer permille,
    /// floored, exact either side of the line; the least landing throttle is the
    /// exact ceiling against it; the ascent is the one `f64` step, ceiled; a coast
    /// drive has no thrust figure; a site hop burns at least a tonne.
    #[test]
    fn sm2_landing_twr_and_ascent_are_integers_where_they_can_be() {
        let drive = flip();
        // Ceres laden (the rail): 50 / 28 of a g, 1,785 permille.
        assert_eq!(
            landing_twr_permille(&drive, 240_000, 181_000, 28),
            Some(1_785)
        );
        assert_eq!(
            landing_twr_permille(&drive.clone().at_throttle(672), 240_000, 181_000, 28),
            Some(1_200)
        );
        assert_eq!(
            landing_twr_permille(&drive.clone().at_throttle(671), 240_000, 181_000, 28),
            Some(1_198)
        );
        assert_eq!(
            least_landing_throttle(&drive, 240_000, 181_000, 28),
            Some(672)
        );
        assert_eq!(
            least_landing_throttle(&drive, 240_000, 181_000, 25),
            Some(600)
        );
        // Luna at the rail: under the line at full thrust, so no throttle lands.
        assert_eq!(
            landing_twr_permille(&drive, 240_000, 181_000, 165),
            Some(303)
        );
        assert_eq!(least_landing_throttle(&drive, 240_000, 181_000, 165), None);
        // A tiny body is floored at the band's own least throttle.
        assert_eq!(
            least_landing_throttle(&drive, 240_000, 0, 1),
            Some(MIN_THROTTLE_PERMILLE)
        );
        // A coast drive has no thrust figure; a zero gravity has no weight.
        assert_eq!(landing_twr_permille(&coast(), 240_000, 0, 28), None);
        assert_eq!(least_landing_throttle(&coast(), 240_000, 0, 28), None);
        assert_eq!(landing_twr_permille(&drive, 240_000, 0, 0), None);
        // The ascent: Ceres sqrt(129,055.5) = 359.24 → 360; Vesta 253.93 → 254.
        assert_eq!(ascent_mps(28, 470), Some(360));
        assert_eq!(ascent_mps(25, 263), Some(254));
        assert_eq!(ascent_mps(0, 470), Some(0));
        // A same-body hop with one site end: Δv is the ascent alone, a few
        // kilograms, burned as a whole tonne; without the ascent it burns nothing.
        let hop = |ascent: u32| LegPlan {
            ascent_mps: ascent,
            coast_s: 0,
            ..leg(5_322)
        };
        assert_eq!(passage_burn(&drive, 240_000, 86_580, &[hop(360)]), Ok(1));
        assert_eq!(passage_burn(&drive, 240_000, 86_580, &[hop(0)]), Ok(0));
        let profile = flip_profile(&drive, 240_000, 86_580, &[hop(360)]).expect("a profile");
        assert!((profile.dv_mps - 360.0).abs() < 1e-9, "{}", profile.dv_mps);
    }

    /// **Doc 20 cut SM.2**: a route's landing floor is the largest least landing
    /// throttle over its site ends, the band's floor with none, and a Landing
    /// refusal at full thrust's TWR when a site end cannot be reached.
    #[test]
    fn sm2_route_landing_floor() {
        let Ok(pack) = crate::pack::load_pack(crate::definitions::content::LANE_JSON) else {
            panic!("the shipped lane loads");
        };
        let drive = flip();
        let floor = |route: &str, payload: u64| {
            route_landing_floor(&pack, &cid(route), &drive, 240_000, payload)
        };
        // Ceres's hops at the rail: 672; Rheasilvia (Vesta): 600; a port-only route
        // and the inter-moon hop: the band's 250.
        assert_eq!(floor("ceres_ahuna", 181_000), Ok(672));
        assert_eq!(floor("ahuna_ceres", 181_000), Ok(672));
        assert_eq!(floor("ceres_rheasilvia", 181_000), Ok(600));
        assert_eq!(floor("ceres_stickney", 181_000), Ok(MIN_THROTTLE_PERMILLE));
        assert_eq!(
            floor("voltaire_stickney", 181_000),
            Ok(MIN_THROTTLE_PERMILLE)
        );
        // Empty, an empty hull on Ceres still needs 384 permille
        // (1200 x 240,000 x 28 / (50 x 421,000) = 383.09, ceiled).
        assert_eq!(floor("ceres_ahuna", 0), Ok(384));
        assert_eq!(
            floor("nowhere", 0),
            Err(PlanError::UnknownRoute {
                route: "nowhere".to_owned()
            })
        );
        // A coast drive cannot land anywhere: refused at TWR 0.
        assert_eq!(
            route_landing_floor(&pack, &cid("ceres_ahuna"), &coast(), 240_000, 0),
            Err(PlanError::Landing {
                place: "ahuna_flank".to_owned(),
                body: "ceres".to_owned(),
                twr_permille: 0,
            })
        );
    }

    /// **Doc 35 cut SF.R4 (`D-35-6`)**: `plan_passage_from` and `return_reserve_from` use both
    /// 3D position and 3D velocity, so a ship moving away from a port requires strictly more Δv,
    /// seconds, and propellant (`burn_t` / `reserve_kg`) than a ship at the same coordinates
    /// moving toward or co-moving with that port.
    #[test]
    fn sfr4_plan_passage_from_and_return_reserve_depend_on_position_and_velocity() {
        let Ok(pack) = crate::pack::load_pack(crate::definitions::content::LANE_JSON) else {
            panic!("the shipped lane loads");
        };
        let sky = Sky::from_pack(&pack, &crate::config::EphemerisConfig::default());
        let drive = flip();
        let epoch = 74_152_540_800_i64;
        let Some(ceres_pos) = sky.position_km(&cid("ceres"), epoch) else {
            panic!("ceres position");
        };
        let Some(ceres_vel) = sky.velocity_mps(&cid("ceres"), epoch) else {
            panic!("ceres velocity");
        };
        let [cvx, cvy, cvz] = ceres_vel;
        // Place the ship 500,000 km (+X) from Ceres.
        let ship_pos = PosKm {
            x: ceres_pos.x + 500_000,
            y: ceres_pos.y,
            z: ceres_pos.z,
        };
        // Case A: closing toward Ceres (-X relative to Ceres at 15 km/s).
        let vel_toward = [cvx - 15_000, cvy, cvz];
        // Case B: receding away from Ceres (+X relative to Ceres at 80 km/s).
        let vel_away = [cvx + 80_000, cvy, cvz];

        let Ok(plan_toward) = plan_passage_from(
            &sky,
            &pack,
            ship_pos,
            vel_toward,
            &cid("ceres_freeport"),
            &drive,
            240_000,
            80_000,
            1,
            epoch,
        ) else {
            panic!("plan_toward succeeds");
        };
        let Ok(plan_away) = plan_passage_from(
            &sky,
            &pack,
            ship_pos,
            vel_away,
            &cid("ceres_freeport"),
            &drive,
            240_000,
            80_000,
            1,
            epoch,
        ) else {
            panic!("plan_away succeeds");
        };
        let Some(prof_toward) = flip_profile(&drive, 240_000, 80_000, &plan_toward.legs) else {
            panic!("flip_profile toward");
        };
        let Some(prof_away) = flip_profile(&drive, 240_000, 80_000, &plan_away.legs) else {
            panic!("flip_profile away");
        };
        assert!(
            prof_away.dv_mps > prof_toward.dv_mps,
            "receding ship needs more dv ({} vs {})",
            prof_away.dv_mps,
            prof_toward.dv_mps
        );
        assert!(
            plan_away.total_s > plan_toward.total_s,
            "receding ship takes longer ({} vs {})",
            plan_away.total_s,
            plan_toward.total_s
        );
        assert!(
            plan_away.burn_t > plan_toward.burn_t,
            "receding ship burns more tonnes ({} vs {})",
            plan_away.burn_t,
            plan_toward.burn_t
        );

        let open_ports = [cid("ceres_freeport"), cid("stickney_yards")];
        let Ok(res_toward) = return_reserve_from(
            &sky,
            &pack,
            ship_pos,
            vel_toward,
            &open_ports,
            &drive,
            240_000,
            80_000,
            1,
            epoch,
        ) else {
            panic!("return_reserve toward");
        };
        let Ok(res_away) = return_reserve_from(
            &sky,
            &pack,
            ship_pos,
            vel_away,
            &open_ports,
            &drive,
            240_000,
            80_000,
            1,
            epoch,
        ) else {
            panic!("return_reserve away");
        };
        assert_eq!(res_toward.port, cid("ceres_freeport"));
        assert!(res_away.reserve_dv_mps > res_toward.reserve_dv_mps);
        assert!(res_away.reserve_kg > res_toward.reserve_kg);

        let Ok(burned_kg) = burn_kg_for_dv(&drive, 240_000, 80_000, 15_000) else {
            panic!("burn_kg_for_dv");
        };
        assert!(burned_kg > 0);
        let Ok(rem_dv) = remaining_dv_mps_for_propellant(&drive, 240_000, 80_000, 55_000) else {
            panic!("remaining_dv_mps");
        };
        assert!(rem_dv > 500_000);
    }

    /// **M7**: `plan_passage_from_place` enforces departure-site 1.20 TWR and surface ascent Δv
    /// when lifting from a surface extraction site (e.g. `occator_rim`), while allowing orbital
    /// ports resolved via `def.location` (e.g. `stickney_yards` -> `phobos`) with zero site ascent.
    #[test]
    fn m7_plan_passage_from_place_enforces_departure_site_twr_and_ascent() {
        let pack =
            crate::pack::load_pack(crate::definitions::content::LANE_JSON).expect("shipped lane");
        let sky = Sky::from_pack(&pack, &crate::config::EphemerisConfig::default());
        let epoch = 1_700_000_000_i64;
        let drive = flip();
        let occator = cid("occator_rim");
        let ceres = cid("ceres");
        let ceres_pos = sky.position_km(&ceres, epoch).expect("ceres pos");
        let ceres_vel = sky.velocity_mps(&ceres, epoch).unwrap_or([0, 0, 0]);

        // 1. Low throttle (200 permille) at Occator fails the 1.20 TWR landing law.
        let low_drive = drive.clone().at_throttle(200);
        let low = plan_passage_from_place(
            &sky,
            &pack,
            Some(&occator),
            ceres_pos,
            ceres_vel,
            &ceres,
            &low_drive,
            240_000,
            100_000,
            1,
            epoch,
        );
        assert!(
            matches!(low, Err(PlanError::Landing { ref place, .. }) if place == "occator_rim"),
            "low throttle lift off Occator must fail TWR: {low:?}"
        );

        // 2. Full throttle lift off Occator to Ceres halo succeeds and includes full surface ascent Δv.
        let ok = plan_passage_from_place(
            &sky,
            &pack,
            Some(&occator),
            ceres_pos,
            ceres_vel,
            &ceres,
            &drive,
            240_000,
            100_000,
            1,
            epoch,
        )
        .expect("full throttle lift off Occator succeeds");
        let (_, surface_mg, radius_km) = site_end(&pack, &occator).expect("occator is a site");
        let expected_ascent = ascent_mps(surface_mg, radius_km).expect("ascent");
        assert!(
            expected_ascent >= 300,
            "Ceres surface ascent is substantial: {expected_ascent}"
        );
        assert!(
            ok.legs[0].ascent_mps >= expected_ascent,
            "departure ascent must be charged: {:?}",
            ok.legs[0]
        );

        // 3. Stickney Yards (`def.location` = `stickney_yards`, not `def.venue` = `stickney`)
        // resolves to Phobos and plans a free-flight undock cleanly.
        let stickney = cid("stickney_yards");
        let phobos = body_or_place_of(&sky, &pack, &stickney).expect("stickney_yards resolves");
        assert_eq!(phobos.as_str(), "phobos");
        let phobos_pos = sky.position_km(&phobos, epoch).expect("phobos pos");
        let phobos_vel = sky.velocity_mps(&phobos, epoch).unwrap_or([0, 0, 0]);
        let stickney_plan = plan_passage_from_place(
            &sky,
            &pack,
            Some(&stickney),
            phobos_pos,
            phobos_vel,
            &ceres,
            &drive,
            240_000,
            80_000,
            1,
            epoch,
        )
        .expect("Stickney space undock plans cleanly");
        assert!(stickney_plan.burn_t > 0);
    }

    #[test]
    fn wave168_epstein_torch_landing_accel_mg_and_direct_ceres_stickney() {
        let pack = crate::pack::load_pack(crate::definitions::content::LANE_JSON)
            .expect("the shipped lane loads");
        let sky = Sky::from_pack(&pack, &crate::config::EphemerisConfig::default());
        let epoch = match pack.entry(&cid("ceres")) {
            Some(PackEntry::Body(def)) => def.epoch_ic.expect("epoch"),
            _ => panic!("ceres body"),
        };

        let dray_1g = HullDrive {
            class: cid("coast_hauler"),
            law: DriveLaw::Flip {
                accel_mg: 1_000,
                exhaust_kms: 26_833,
                landing_accel_mg: Some(50),
            },
            payload_ceiling_kg: 181_000,
            throttle_permille: DEFAULT_THROTTLE_PERMILLE,
        };
        let cruiser_2g = HullDrive {
            class: cid("relief_cruiser"),
            law: DriveLaw::Flip {
                accel_mg: 2_000,
                exhaust_kms: 37_947,
                landing_accel_mg: Some(50),
            },
            payload_ceiling_kg: 1_920_000,
            throttle_permille: DEFAULT_THROTTLE_PERMILLE,
        };
        let corvette_3g = HullDrive {
            class: cid("patrol_corvette"),
            law: DriveLaw::Flip {
                accel_mg: 3_000,
                exhaust_kms: 29_394,
                landing_accel_mg: Some(500),
            },
            payload_ceiling_kg: 181_000,
            throttle_permille: DEFAULT_THROTTLE_PERMILLE,
        };

        // 1. landing_accel_mg = 50 preserves gravity-well gating: lands on Ceres (28 mg),
        //    refused on Titan (138 mg), Luna (165 mg), and Mars (379 mg) even at 1g / 2g vacuum torch!
        assert!(least_landing_throttle(&dray_1g, 240_000, 181_000, 28).is_some());
        assert_eq!(
            least_landing_throttle(&dray_1g, 240_000, 181_000, 138),
            None
        );
        assert_eq!(
            least_landing_throttle(&dray_1g, 240_000, 181_000, 165),
            None
        );
        assert_eq!(
            least_landing_throttle(&dray_1g, 240_000, 181_000, 379),
            None
        );
        assert_eq!(
            least_landing_throttle(&cruiser_2g, 4_000_000, 1_920_000, 165),
            None
        );
        // Corvette landing_accel_mg = 500 still clears Mars (379 mg * 1.2 = 455 mg <= 500 mg)
        assert!(least_landing_throttle(&corvette_3g, 240_000, 181_000, 379).is_some());

        // 2. Direct Ceres <-> Stickney route is chosen by default over Kirkwood waypoint,
        //    cutting epoch transit to ~3.1 real hours (~270k IC s) while keeping fuel within 80 t tank.
        let routes = [cid("ceres_stickney_direct"), cid("ceres_stickney")];
        let direct = choose_route(
            &sky,
            &pack,
            &routes,
            &dray_1g,
            240_000,
            153_176,
            1,
            epoch,
            RoutePolicy::Fastest,
            None,
        )
        .expect("direct route plans");
        assert_eq!(direct.route.as_str(), "ceres_stickney_direct");
        assert_eq!(direct.legs.len(), 1);
        assert!(
            direct.total_s < 400_000,
            "1g direct Ceres->Stickney must take under ~4.6 real hrs (got {} IC s)",
            direct.total_s
        );
        assert!(
            direct.burn_t <= 60,
            "matched exhaust_kms=26833 must keep burn well inside 80 t tank (got {} t)",
            direct.burn_t
        );

        // 3. Explicit via=kirkwood_depot still flies the 2-leg Kirkwood route
        let via_kw = choose_route(
            &sky,
            &pack,
            &routes,
            &dray_1g,
            240_000,
            153_176,
            1,
            epoch,
            RoutePolicy::Fastest,
            Some(&cid("kirkwood_depot")),
        )
        .expect("via kirkwood plans");
        assert_eq!(via_kw.route.as_str(), "ceres_stickney");
        assert_eq!(via_kw.legs.len(), 2);
        assert!(via_kw.total_s > direct.total_s);

        // 4. Cruiser (2g) and Corvette (3g) also plan on the corridor and run strictly faster than Dray (1g)
        let cruiser_plan = plan_passage(
            &sky,
            &pack,
            &cid("ceres_stickney_direct"),
            &cruiser_2g,
            4_000_000,
            1_000_000,
            8,
            epoch,
        )
        .expect("2g Halcyon cruiser plans on corridor");
        let corvette_plan = plan_passage(
            &sky,
            &pack,
            &cid("ceres_stickney_direct"),
            &corvette_3g,
            240_000,
            80_000,
            2,
            epoch,
        )
        .expect("3g corvette plans on corridor");
        assert!(cruiser_plan.total_s < direct.total_s);
        assert!(corvette_plan.total_s < cruiser_plan.total_s);
    }
}
