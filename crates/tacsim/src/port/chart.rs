//! **`+chart` — the sky, read from where you stand** (doc 19 §5, cut A.3; D-19-16).
//!
//! Three reads, nothing written, on the one sky seam and the one planner:
//!
//! - **`+chart`**: the lane's bodies at this instant — heliocentric distance,
//!   ecliptic longitude and latitude, the distance from the port you stand at
//!   (or your hull is docked at) and the light lag — then, for each port this
//!   one clears for, the passage **now** at your hull's load and empty, and the
//!   direct chord's passage beside the listed route (the depot's detour, in
//!   hours and tonnes).
//! - **`+chart <port>`**: the **window** — the planner run once per IC day over
//!   the next IC year ([`WINDOW_DAYS`] evaluations, pure): the fastest day, the
//!   cheapest day and the worst, each against now, so a captain reads when a
//!   rotation is worth the fuel and when it is not (the owner's ask).
//! - **`+chart/body <id>`**: one body's row and the osculating elements it moves
//!   on.
//!
//! Without a charter the Dray of the port's programme is planned empty, so a
//! walker on the concourse reads the same sky a captain does. Figures are the
//! planner's and the sky's; none is authored here.

use std::collections::BTreeMap;
use std::sync::{LazyLock, Mutex};

use mush_core::{CanonicalId, CmdError, Ctx, DefinitionDigest, ObjId, World};

use crate::ephemeris::AU_KM;
use crate::kepler::ElementRow;
use crate::pack::{PackEntry, RulesPack};
use crate::port::burn::{HullSpec, hull_spec_of};
use crate::port::commission::design_label;
use crate::port::coop::{helm_of, port_name};
use crate::port::def::PortDef;
use crate::port::passage::{
    HullDrive, PassagePlan, PlanError, choose_route, choose_route_with_rev, leg_distance_km,
    leg_seconds, passage_burn,
};
use crate::port::price::{
    CachedSky, Reach, cached_sky, emergency_readings_with_sky, premium_permille, priced,
    reach_for_with_sky, reach_ratio_permille,
};
use crate::port::readiness::report_ports;
use crate::port::ship::{Berth, berth_of, hull_view};
use crate::port::voyage::{
    Basis, Destination, PassageOptions, basis_with, destinations, match_destination, occupants,
    real_span,
};
use crate::services::haul;
use crate::sky::{Sky, epoch_date};
use crate::store::TacsimStore;

/// The verb.
pub const CHART_VERB: &str = "+chart";
/// Its help.
pub const CHART_HELP: &str = "+chart                  the sky now, from the port where your ship is docked, else the port you stand at: every lane body's                    distance, longitude and latitude, how far it is from here and the light lag;                    then each port this one clears for, planned now at your hull's load and empty,                    and what the direct chord would cost beside the listed route.
                   +chart <port>           the window: the passage to that port planned on every                    IC day of the next year — the fastest day, the cheapest and the worst, against                    now. A season that is not worth the fuel is a season to wait out.
                   +chart/body <body>      one body's row and the elements it moves on.
                   Without a charter the port's Dray is planned empty. Nothing is written.
+chart/map              the sky as a flat map: the Sun, every orbit, the bodies by letter,                    the listed routes dotted, you at @ — the TUI's chart pane for a line player.
+chart/ground [<body>]  the Registry's survey of a body: its sites by letter, each with the survey's words, its tenure, the passage now and your own best reading.
+chart/ground map [<body>] [<family>]  the survey as a map: the body flat, 56 by 28, one family's wash, the port and the sites by letter.";

/// How many IC days `+chart <port>` scans (one IC year).
pub const WINDOW_DAYS: i64 = 365;
/// The days `+ship/plan`'s window line looks ahead.
pub const PLAN_WINDOW_DAYS: i64 = 30;
/// Seconds in an IC day.
const DAY: i64 = 86_400;
/// Quantization bucket for cached 365-day passage window scans (`P2-TSW-19`: 1 IC hour).
const WINDOW_CACHE_BUCKET_S: i64 = 3_600;
/// Maximum cached window summaries kept in RAM (`P2-TSW-19`).
const MAX_WINDOW_CACHE: usize = 256;
/// Rate-limit refusal for excessive `+chart <port>` / `sky.chart` queries (`P2-TSW-19`).
pub(crate) const CHART_RATE_LIMITED: &str =
    "You are charting passages too quickly; try again in a moment.";

/// Per-actor token-bucket rate limiter for expensive chart queries (`P2-TSW-19`), and for the forecasts
/// of a sailing plan in `port.fleet`: allows a short burst of queries, then refills 1 query every
/// [`Self::REFILL_SECS`] real seconds, bounded to [`Self::MAX_ACTORS`] tracked actors.
#[derive(Clone, Debug, Default)]
pub(crate) struct ChartRateLimiter {
    actors: BTreeMap<ObjId, ActorChartBucket>,
}

#[derive(Clone, Copy, Debug)]
struct ActorChartBucket {
    tokens: u32,
    last_at: i64,
}

impl ChartRateLimiter {
    /// Burst queries admitted per actor before throttling.
    pub(crate) const BURST: u32 = 8;
    /// Real seconds per refilled query token.
    pub(crate) const REFILL_SECS: i64 = 2;
    /// Hard cap on tracked actor buckets to keep memory bounded.
    const MAX_ACTORS: usize = 4_096;

    /// Consume one query token for `actor` at real UTC second `now_real`, returning `true` if
    /// admitted or `false` if rate-limited.
    pub(crate) fn admit(&mut self, actor: ObjId, now_real: i64) -> bool {
        if !self.actors.contains_key(&actor) && self.actors.len() >= Self::MAX_ACTORS {
            let oldest = self
                .actors
                .iter()
                .min_by_key(|(_, b)| b.last_at)
                .map(|(id, _)| *id);
            if let Some(id) = oldest {
                self.actors.remove(&id);
            }
        }
        let bucket = self.actors.entry(actor).or_insert(ActorChartBucket {
            tokens: Self::BURST,
            last_at: now_real,
        });
        if now_real > bucket.last_at {
            let elapsed = now_real.saturating_sub(bucket.last_at);
            let gained = u32::try_from(elapsed / Self::REFILL_SECS).unwrap_or(Self::BURST);
            if gained > 0 {
                bucket.tokens = bucket.tokens.saturating_add(gained).min(Self::BURST);
                bucket.last_at = bucket
                    .last_at
                    .saturating_add(i64::from(gained).saturating_mul(Self::REFILL_SECS));
            }
        }
        if bucket.tokens == 0 {
            return false;
        }
        bucket.tokens = bucket.tokens.saturating_sub(1);
        if bucket.tokens == Self::BURST.saturating_sub(1) && now_real > bucket.last_at {
            bucket.last_at = now_real;
        }
        true
    }

    /// The real UTC second from which `actor`, whom [`Self::admit`] has just refused, is admitted again.
    pub(crate) fn admits_from(&self, actor: ObjId) -> Option<i64> {
        let bucket = self.actors.get(&actor)?;
        Some(bucket.last_at.saturating_add(Self::REFILL_SECS))
    }
}

/// Single-day entry produced by a `0..=WINDOW_DAYS` passage scan.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) struct WindowDay {
    pub(crate) offset: i64,
    pub(crate) total_s: i64,
    pub(crate) burn_t: u64,
}

/// Summary of the `0..=WINDOW_DAYS` scan for one destination (`P2-TSW-19`: shared by `+chart`
/// and `sky.chart` and cached by quantized `(sky_epoch, route_pair)`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) struct WindowSummary {
    pub(crate) fastest: WindowDay,
    pub(crate) cheapest: WindowDay,
    pub(crate) worst: WindowDay,
}

#[derive(Clone, Debug, PartialEq, Eq)]
struct WindowCacheKey {
    pack_digest: DefinitionDigest,
    ephemeris_epoch: i64,
    ephemeris_rate: u32,
    from_venue: CanonicalId,
    dest_venue: CanonicalId,
    routes: Vec<CanonicalId>,
    drive: HullDrive,
    dry_kg: u64,
    payload_kg: u64,
    occupants: u32,
    ic_bucket: i64,
}

type WindowCacheEntry = (WindowCacheKey, Option<WindowSummary>);

static WINDOW_CACHE: LazyLock<Mutex<Vec<WindowCacheEntry>>> =
    LazyLock::new(|| Mutex::new(Vec::new()));

pub(crate) fn summarize_window_days(days: &[WindowDay]) -> Option<WindowSummary> {
    let fastest = *days.iter().min_by_key(|d| (d.total_s, d.offset))?;
    let cheapest = days
        .iter()
        .copied()
        .min_by_key(|d| (d.burn_t, d.total_s, d.offset))
        .unwrap_or(fastest);
    let worst = days
        .iter()
        .copied()
        .max_by_key(|d| (d.total_s, d.burn_t))
        .unwrap_or(fastest);
    Some(WindowSummary {
        fastest,
        cheapest,
        worst,
    })
}

/// Cached `0..=WINDOW_DAYS` window summary for `(v, dest)` at `now` (`P2-TSW-19`): `today` is
/// computed live at exact `now`, while the `1..=WINDOW_DAYS` future sweep is cached per
/// quantized `(pack, ephemeris, route_pair, hull_drive, payload, occupants, ic_hour_bucket)`.
pub(crate) fn cached_window_summary(
    v: &Vantage<'_>,
    dest: &Destination,
    now: i64,
    today: &PassagePlan,
) -> Option<WindowSummary> {
    let today_day = WindowDay {
        offset: 0,
        total_s: today.total_s,
        burn_t: today.burn_t,
    };
    let rate = v.sky().ephemeris().rate_permille();
    if rate == 0 {
        return Some(WindowSummary {
            fastest: today_day,
            cheapest: today_day,
            worst: today_day,
        });
    }
    let ic_bucket = now.div_euclid(WINDOW_CACHE_BUCKET_S);
    let anchor = ic_bucket.saturating_mul(WINDOW_CACHE_BUCKET_S);
    let key = WindowCacheKey {
        pack_digest: v.pack.manifest().digest(),
        ephemeris_epoch: v.sky().config_epoch(),
        ephemeris_rate: rate,
        from_venue: v.def.venue.clone(),
        dest_venue: dest.venue.clone(),
        routes: dest.routes.clone(),
        drive: v.spec.drive.clone(),
        dry_kg: v.spec.dry_kg,
        payload_kg: v.payload_kg,
        occupants: v.occupants,
        ic_bucket,
    };
    let future = {
        let cache = WINDOW_CACHE
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        cache.iter().find(|(k, _)| *k == key).map(|(_, s)| *s)
    };
    let future_summary = match future {
        Some(cached) => cached,
        None => {
            let mut days = Vec::with_capacity(usize::try_from(WINDOW_DAYS).unwrap_or(0));
            for offset in 1..=WINDOW_DAYS {
                let depart = anchor.saturating_add(offset.saturating_mul(DAY));
                if let Ok(plan) = plan_at(v, dest, v.payload_kg, depart) {
                    days.push(WindowDay {
                        offset,
                        total_s: plan.total_s,
                        burn_t: plan.burn_t,
                    });
                }
            }
            let computed = summarize_window_days(&days);
            let mut cache = WINDOW_CACHE
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            if !cache.iter().any(|(k, _)| *k == key) {
                if cache.len() >= MAX_WINDOW_CACHE {
                    cache.remove(0);
                }
                cache.push((key, computed));
            }
            computed
        }
    };
    match future_summary {
        Some(f) => summarize_window_days(&[today_day, f.fastest, f.cheapest, f.worst]),
        None => Some(WindowSummary {
            fastest: today_day,
            cheapest: today_day,
            worst: today_day,
        }),
    }
}

/// Not at a port, aboard nothing: the chart has no vantage.
pub const CHART_NOWHERE: &str =
    "+chart reads the sky from a port: stand in one, or aboard a hull docked at one.";
/// No lane is loaded.
pub const CHART_NO_LANE: &str = "No lane is loaded on this server, so there is no sky to chart.";
/// `+chart <port>` named no destination: `{here}`, `{list}`.
pub const CHART_NO_ROUTE: &str =
    "No passage leaves {here} for that port; {here} clears for {list}.";
/// `+chart/body` named no body: `{list}`.
pub const CHART_NO_BODY: &str = "No lane body is called that; the sky holds {list}.";

/// Where the chart is read from and what it plans with.
pub(crate) struct Vantage<'w> {
    /// The port stood at or docked at.
    pub(crate) def: &'w PortDef,
    /// Its body.
    pub(crate) body: CanonicalId,
    /// The hull planned: the actor's charter, or the port's Dray.
    pub(crate) spec: HullSpec,
    /// Its name for the lines.
    pub(crate) hull: String,
    /// The payload planned, kilograms.
    pub(crate) payload_kg: u64,
    /// Souls aboard.
    pub(crate) occupants: u32,
    /// The lane pack.
    pub(crate) pack: &'w RulesPack,
    /// Cached sky and precomputed revision digest (`P2-TSW-19`).
    pub(crate) sky_entry: CachedSky,
    /// **Planned at the hull's load** (doc 20 cut SM.9; decision D5): `true` for the actor's
    /// docked charter at its load, `false` for a port's programme hull planned empty.
    pub(crate) loaded: bool,
}

impl Vantage<'_> {
    /// Borrow the cached sky.
    #[must_use]
    pub(crate) fn sky(&self) -> &Sky {
        &self.sky_entry.0
    }

    /// Borrow the precomputed sky revision digest, when available.
    #[must_use]
    pub(crate) fn sky_rev(&self) -> Option<&DefinitionDigest> {
        self.sky_entry.1.as_ref()
    }
}

/// The body a lane place stands on.
pub(crate) fn body_of(pack: &RulesPack, place: &CanonicalId) -> Option<CanonicalId> {
    match pack.entry(place) {
        Some(PackEntry::Location(def)) => def.body.clone(),
        _ => None,
    }
}

/// Kilometres as AU to three decimals, half up in integer arithmetic.
pub(crate) fn au3(km: u64) -> String {
    let milli = (u128::from(km) * 1_000 + u128::from(AU_KM) / 2) / u128::from(AU_KM);
    format!("{}.{:03}", milli / 1_000, milli % 1_000)
}

/// Seconds as hours at the world rate (`h.h h`), or IC days when the clock is
/// stopped.
pub(crate) fn hours_text(w: &World, secs: i64) -> String {
    let rate = i64::from(w.world_timeline().current().rate);
    if rate == 0 {
        return format!("{} IC days", crate::port::voyage::ic_days(secs));
    }
    real_span(secs.saturating_add(rate - 1) / rate)
}

/// Light seconds as minutes and seconds.
pub(crate) fn lag_text(secs: u64) -> String {
    format!("{}m {:02}s light", secs / 60, secs % 60)
}

/// **The vantage** (see the module doc): the actor's docked charter and its
/// load, else the port whose room the actor stands in (the first lane port when
/// the actor is nowhere the lane knows is refused), planned with the programme's
/// Dray empty.
fn vantage<'w>(ctx: &'w Ctx<'_>) -> Result<Vantage<'w>, CmdError> {
    vantage_reading(ctx.w, ctx, ctx.actor).map_err(CmdError::msg)
}

/// **The vantage from a `World` and any typed reader** (doc 20 cut SM.9; the brief's 3.5.0,
/// decision D5): [`vantage`]'s rule — the actor's docked charter planned at its load (its hold
/// and its rigs' hoppers read through `reads`, `crate::port::voyage::basis_with`), else
/// [`vantage_for_world`] — so `+chart/ground` (a command's `Ctx`) and the `body.ground` feed (a
/// query's `HookReadContext`) plan one passage for one viewer. The refusals and their order are
/// [`vantage`]'s.
///
/// # Errors
///
/// No lane, nowhere the lane knows, or the charter's basis refusal.
pub(crate) fn vantage_reading<'w>(
    w: &'w World,
    reads: &dyn crate::port::site_map::SurfaceReads,
    actor: mush_core::ObjId,
) -> Result<Vantage<'w>, String> {
    let store = w
        .module_state::<TacsimStore>()
        .ok_or_else(|| CHART_NO_LANE.to_owned())?;
    let (pack, _) = report_ports(store, w);
    let pack = pack.ok_or_else(|| CHART_NO_LANE.to_owned())?;
    let sky_entry = cached_sky(pack, &store.config().time.ephemeris);
    // A docked charter: its port, its load.
    if let Some(charter) = helm_of(w, actor)
        && let Some(view) = hull_view(w, charter.hull)
        && let Berth::Docked { def, .. } = berth_of(w, charter.hull)
    {
        let souls = view
            .airlock()
            .map_or(0, |airlock| occupants(w, airlock))
            .max(1);
        // Doc 48e (48c #6): the planner weighs what the hold holds, lots and all.
        let basis = basis_with(w, &view, souls, &|endpoint, good| {
            reads.held(endpoint, good)
        })?;
        let body = body_of(pack, &def.location).ok_or_else(|| CHART_NOWHERE.to_owned())?;
        return Ok(Vantage {
            def,
            body,
            spec: basis.spec.clone(),
            hull: crate::port::coop::name_of(w, charter.hull),
            payload_kg: basis.payload,
            occupants: souls,
            pack,
            sky_entry,
            loaded: true,
        });
    }
    vantage_for_world(w, actor)
}

/// **The port that `actor` stands in** (B-562): the one whose domain their room hosts, else the
/// one that owns the room, a corridor or an observation deck as much as a counter.
pub(crate) fn port_stood_in(w: &World, actor: ObjId) -> Option<&PortDef> {
    let here = w.get(actor)?.location?;
    crate::port::voyage::lane_ports(w)
        .into_iter()
        .find(|(_, map)| map.is_some_and(|map| map.host == Some(here.0)))
        .map(|(def, _)| def)
        .or_else(|| crate::port::market::port_of_room(w, here))
}

/// **The vantage for an empty hull** (doc 19 cut A.3b, for the `sky.chart` panel,
/// which answers from a `World` and an actor): the port where the actor's helm is
/// docked, which is the one `+ship/plan` plans from (53a B-063), else the port that they
/// stand in ([`port_stood_in`]), else the port where the ship they are aboard is docked
/// (B-562), else the lane's first
/// station (never a site, doc 20 cut SM.2), planned with the port's programme hull — else the game's Dray — empty.
/// `+chart` from a docked charter's helm plans the charter's load instead
/// ([`vantage`]); the panel never reads a hold.
///
/// # Errors
///
/// No lane loaded, or nowhere the lane knows.
pub(crate) fn vantage_for_world(w: &World, actor: mush_core::ObjId) -> Result<Vantage<'_>, String> {
    let store = w
        .module_state::<TacsimStore>()
        .ok_or_else(|| CHART_NO_LANE.to_owned())?;
    let (pack, ports) = report_ports(store, w);
    let pack = pack.ok_or_else(|| CHART_NO_LANE.to_owned())?;
    let goods = store.goods().ok_or_else(|| CHART_NO_LANE.to_owned())?;
    let sky_entry = cached_sky(pack, &store.config().time.ephemeris);
    let docked_at = |hull| match berth_of(w, hull) {
        Berth::Docked { def, .. } => Some(def),
        Berth::UnderWay | Berth::Elsewhere => None,
    };
    let standing = helm_of(w, actor)
        .and_then(|helm| docked_at(helm.hull))
        .or_else(|| port_stood_in(w, actor))
        .or_else(|| {
            let here = w.get(actor)?.location?;
            let (ship, _) = crate::port::ship::hull_of_room(w, here)?;
            docked_at(ship.hull())
        });
    // Doc 20 cut SM.2: the fallback is the lane's first **station** — the site ports'
    // ids sort before `ceres_port`, and a walker nowhere reads the sky from a port.
    let def = match standing {
        Some(def) => def,
        None => ports
            .iter()
            .find(|(_, def)| def.site.is_none())
            .map(|(_, def)| *def)
            .ok_or_else(|| CHART_NOWHERE.to_owned())?,
    };
    let body = body_of(pack, &def.location).ok_or_else(|| CHART_NOWHERE.to_owned())?;
    // The port's programme hull, else the game's Dray (a port without a programme).
    let unit = def
        .programme
        .as_ref()
        .map(|programme| programme.unit.clone())
        .or_else(|| CanonicalId::new(crate::definitions::content::DRAY).ok())
        .ok_or_else(|| CHART_NOWHERE.to_owned())?;
    let (_, spec) =
        hull_spec_of(store.definitions(), goods, &unit).map_err(|_| CHART_NOWHERE.to_owned())?;
    let payload_kg = u64::from(spec.allowance_kg);
    Ok(Vantage {
        def,
        body,
        hull: format!("an empty {}", design_label(w, &unit)),
        spec,
        payload_kg,
        occupants: 1,
        pack,
        sky_entry,
        loaded: false,
    })
}

/// Plan the listed routes to `dest` at `depart_ic` for the vantage's hull at
/// `payload_kg`.
pub(crate) fn plan_at(
    v: &Vantage<'_>,
    dest: &Destination,
    payload_kg: u64,
    depart_ic: i64,
) -> Result<PassagePlan, PlanError> {
    let options = PassageOptions::default();
    if let Some(sky_rev) = v.sky_rev() {
        choose_route_with_rev(
            v.sky(),
            sky_rev,
            v.pack,
            &dest.routes,
            &v.spec.drive,
            v.spec.dry_kg,
            payload_kg,
            v.occupants,
            depart_ic,
            options.policy,
            None,
        )
    } else {
        choose_route(
            v.sky(),
            v.pack,
            &dest.routes,
            &v.spec.drive,
            v.spec.dry_kg,
            payload_kg,
            v.occupants,
            depart_ic,
            options.policy,
            None,
        )
    }
}

/// The direct chord's passage from the vantage's body to `to` at `depart_ic`:
/// one leg, the law's seconds and burn.
pub(crate) fn direct_at(
    v: &Vantage<'_>,
    to: &CanonicalId,
    payload_kg: u64,
    depart_ic: i64,
) -> Option<(u64, u32, u64)> {
    let dist = leg_distance_km(v.sky(), &v.body, depart_ic, to, depart_ic)?;
    let secs = leg_seconds(&v.spec.drive, v.spec.dry_kg, payload_kg, dist).ok()?;
    let leg = crate::port::families::LegPlan {
        to: to.clone(),
        body: to.clone(),
        dist_km: dist,
        secs,
        t0: depart_ic,
        t1: depart_ic.checked_add(i64::from(secs))?,
        ascent_mps: 0,
        coast_s: 0,
    };
    let burn = passage_burn(&v.spec.drive, v.spec.dry_kg, payload_kg, &[leg]).ok()?;
    Some((dist, secs, burn))
}

/// `+chart`: the sky table and the passages now.
fn chart_sky(ctx: &mut Ctx<'_>) -> Result<Vec<String>, CmdError> {
    let v = vantage(ctx)?;
    let now = ctx.w.world_ic_now().at;
    Ok(sky_lines(ctx.w, Some(&*ctx), &v, now))
}

/// **The sky table and the passages now** (`+chart`'s lines; doc 19 cut A.3b
/// factored them out for the `sky.chart` panel, which carries them too). A site's tenure line
/// reads its block records through `reads` (doc 20 cut SM.10, lead note 0a); `None` — a caller
/// with no typed-state reads — prints the authored tenure.
pub(crate) fn sky_lines(
    w: &World,
    reads: Option<&dyn crate::port::site_map::SurfaceReads>,
    v: &Vantage<'_>,
    now: i64,
) -> Vec<String> {
    let sky = v.sky();
    let motion = if sky.ephemeris().rate_permille() == 0 {
        "constant".to_owned()
    } else {
        format!("moving, rate {}", sky.ephemeris().rate_permille())
    };
    let mut lines = vec![format!(
        "The sky on {} ({}; {}), from {} on {}:",
        epoch_date(now),
        sky.model(),
        motion,
        port_name(v.def),
        v.body
    )];
    let mut bodies: Vec<(CanonicalId, f64, f64, f64)> = sky
        .ephemeris()
        .bodies()
        .filter_map(|(id, _)| {
            let (r, lon, lat) = sky.heliocentric(id, now)?;
            Some((id.clone(), r, lon, lat))
        })
        .collect();
    bodies.sort_by(|a, b| a.1.partial_cmp(&b.1).unwrap_or(std::cmp::Ordering::Equal));
    for (id, r, lon, lat) in &bodies {
        let from_here = if id == &v.body {
            "here".to_owned()
        } else {
            match (
                sky.distance_km(&v.body, now, id, now),
                sky.light_lag_s(&v.body, now, id, now),
            ) {
                (Some(km), Some(lag)) => format!("{} AU from here, {}", au3(km), lag_text(lag)),
                _ => "unplaced".to_owned(),
            }
        };
        // Doc 19 cut A.7: a moon says whose it is.
        let moon = sky
            .parent_of(id)
            .map_or_else(String::new, |parent| format!("  moon of {parent}"));
        #[allow(clippy::cast_precision_loss)]
        lines.push(format!(
            "  {id:<9} r {:>6.3} AU  lon {:>6.1}  lat {:>+5.1}  {from_here}{moon}",
            r / AU_KM as f64,
            lon,
            lat
        ));
    }
    // The passages now, listed route and direct chord, this load and empty.
    let dests = destinations(w, v.def);
    let empty = u64::from(v.spec.allowance_kg) * u64::from(v.occupants.max(1));
    for dest in &dests {
        let port_entry = v.pack.entries().iter().find_map(|(id, entry)| match entry {
            PackEntry::Port(port) if port.venue == dest.venue => Some((id, port)),
            _ => None,
        });
        let port_def = port_entry.map(|(_, port)| port);
        let Some(to) = port_def
            .and_then(|port| body_of(v.pack, &port.location))
            .or_else(|| {
                body_of(
                    v.pack,
                    &CanonicalId::new(format!("{}_yards", dest.venue)).ok()?,
                )
            })
        else {
            continue;
        };
        let loaded = plan_at(v, dest, v.payload_kg, now);
        let bare = plan_at(v, dest, empty, now);
        // Doc 20 cut SM.2: no direct chord on the vantage's own body (a dist-0 chord
        // would read "0.000 AU would be 0 h and 0 t"); every such destination — a site
        // from a station, or the Freeport from a pad — leaves the clause out.
        let direct = (to != v.body)
            .then(|| direct_at(v, &to, v.payload_kg, now))
            .flatten();
        let mut line = format!("  {}: ", dest.port);
        match loaded {
            Ok(plan) => line.push_str(&format!(
                "{} at this load ({} t aboard {}: burn {} t, {} crew-days)",
                hours_text(w, plan.total_s),
                v.payload_kg / 1_000,
                hull_words(v),
                plan.burn_t,
                plan.crew_days
            )),
            Err(error) => line.push_str(&format!("not plannable at this load ({error})")),
        }
        if let Ok(plan) = bare {
            line.push_str(&format!(
                "; empty {} and {} t",
                hours_text(w, plan.total_s),
                plan.burn_t
            ));
        }
        if let Some((km, secs, burn)) = direct {
            line.push_str(&format!(
                "; the direct chord {} AU would be {} and {} t",
                au3(km),
                hours_text(w, i64::from(secs)),
                burn
            ));
        }
        line.push('.');
        lines.push(line);
        // Doc 20 cut SM.2 (§1 beat 2): a site's Registry survey (R0) and its tenure — from its
        // block records when the caller can read them (doc 20 cut SM.10, lead note 0a), the
        // authored word without.
        if let Some((entry, port)) = port_entry
            && let Some(site) = &port.site
        {
            lines.push(
                crate::port::site::survey_words(w, v.pack, &port.location).map_or_else(
                    || crate::port::site::SURVEY_UNAVAILABLE.to_owned(),
                    |words| crate::port::site::SURVEY_LINE.replace("{words}", &words),
                ),
            );
            let tenure = match reads {
                Some(reads) => {
                    crate::port::claims::tenure_parts_now(w, reads, v.pack, entry, site, now)
                }
                None => crate::port::site::tenure_parts(v.pack, site),
            };
            lines.push(crate::port::site::TENURE_LINE.replace("{parts}", &tenure));
        }
    }
    lines
}

/// `+chart <port>`: the window over the next IC year (`P2-TSW-19`: rate-limited per actor and
/// backed by cached sky/window/reach scans).
fn chart_window(ctx: &mut Ctx<'_>, word: &str) -> Result<Vec<String>, CmdError> {
    let actor = ctx.actor;
    let now_real = ctx.w.now();
    if let Some(limiter) = ctx.w.module_state_mut::<ChartRateLimiter>()
        && !limiter.admit(actor, now_real)
    {
        return Err(CmdError::msg(CHART_RATE_LIMITED));
    }
    let v = vantage(ctx)?;
    let w: &World = ctx.w;
    let now = w.world_ic_now().at;
    let dests = destinations(w, v.def);
    let dest = match_destination(&dests, word).ok_or_else(|| {
        let list: Vec<String> = dests.iter().map(|d| d.port.clone()).collect();
        CmdError::msg(
            CHART_NO_ROUTE
                .replace("{here}", &port_name(v.def))
                .replace("{list}", &list.join(", ")),
        )
    })?;
    window_lines_for(w, &v, dest, now).map_err(CmdError::msg)
}

/// The hull planned, in a sentence: `the Salt Moth`, or `an empty Dray-class bulk hauler`.
fn hull_words(v: &Vantage<'_>) -> String {
    if v.loaded {
        format!("the {}", v.hull)
    } else {
        v.hull.clone()
    }
}

/// **One destination's window** (`+chart <port>`'s lines; doc 19 cut A.3b
/// factored them out for the `sky.chart` panel): now, then the fastest, the
/// cheapest and the worst day of the next [`WINDOW_DAYS`] against now, or
/// "every day is today" under a constant sky.
///
/// # Errors
///
/// The plan's refusal, in words.
pub(crate) fn window_lines_for(
    w: &World,
    v: &Vantage<'_>,
    dest: &Destination,
    now: i64,
) -> Result<Vec<String>, String> {
    let today = plan_at(v, dest, v.payload_kg, now).map_err(|e| e.to_string())?;
    let summary = (v.sky().ephemeris().rate_permille() != 0)
        .then(|| cached_window_summary(v, dest, now, &today))
        .flatten();
    Ok(format_window_lines_with(w, v, dest, now, &today, summary))
}

/// Format one destination's window text given a precomputed `today` plan and optional cached
/// [`WindowSummary`] (`P2-TSW-19`: shared by `+chart <port>` and `sky.chart`).
pub(crate) fn format_window_lines_with(
    w: &World,
    v: &Vantage<'_>,
    dest: &Destination,
    now: i64,
    today: &PassagePlan,
    summary: Option<WindowSummary>,
) -> Vec<String> {
    let mut lines = vec![format!(
        "The window for {} from {}, {} at {} t, scanned a day at a time over the next {} IC days:",
        dest.port,
        port_name(v.def),
        hull_words(v),
        v.payload_kg / 1_000,
        WINDOW_DAYS
    )];
    lines.push(format!(
        "  now ({}): {}, burn {} t, {} crew-days.",
        epoch_date(now),
        hours_text(w, today.total_s),
        today.burn_t,
        today.crew_days
    ));
    lines.extend(demand_lines_with_sky(w, v, &dest.venue));
    if v.sky().ephemeris().rate_permille() == 0 {
        lines.push("  The sky is constant on this server: every day is today.".to_owned());
        return lines;
    }
    let Some(summary) = summary else {
        return lines;
    };
    let describe = |label: &str, day: WindowDay| -> String {
        let date = epoch_date(now.saturating_add(day.offset.saturating_mul(DAY)));
        let dh = day.total_s - today.total_s;
        let sign = if dh < 0 { "-" } else { "+" };
        #[allow(clippy::cast_possible_wrap)]
        let dt = day.burn_t as i64 - today.burn_t as i64;
        let tsign = if dt < 0 { "-" } else { "+" };
        format!(
            "  {label}: {date} (in {} IC days): {}, burn {} t ({sign}{} and {tsign}{} t against now).",
            day.offset,
            hours_text(w, day.total_s),
            day.burn_t,
            hours_text(w, dh.abs()),
            dt.abs()
        )
    };
    lines.push(describe("fastest", summary.fastest));
    if summary.cheapest.offset != summary.fastest.offset {
        lines.push(describe("cheapest", summary.cheapest));
    }
    lines.push(describe("worst", summary.worst));
    lines
}

/// **The destination's demand side under its season** (doc 19 §6, cut A.4b; `P2-TSW-19`): reuses
/// `v`'s hoisted cached sky/revision and deduplicates goods across standing bids and emergency
/// readings.
pub(crate) fn demand_lines_with_sky(
    w: &World,
    v: &Vantage<'_>,
    venue: &CanonicalId,
) -> Vec<String> {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return Vec::new();
    };
    let (_, ports) = report_ports(store, w);
    let Some((_, def)) = ports.iter().find(|(_, def)| &def.venue == venue) else {
        return Vec::new();
    };
    // Doc 20 cut SM.2: a site's pad posts no prices at all — no vendor, no bid, no
    // season — so its window carries no demand line.
    if def.site.is_some() {
        return Vec::new();
    }
    let name = port_name(def);
    let mut lines = Vec::new();
    let Some(premium) = def.premium else {
        lines.push(format!(
            "  {name} posts its list prices whatever the season."
        ));
        return lines;
    };
    let org_name = |org: &CanonicalId| -> String {
        def.orgs
            .iter()
            .find(|o| &o.id == org)
            .map_or_else(|| org.to_string(), |o| o.name.clone())
    };
    let mut reaches: BTreeMap<CanonicalId, Option<Reach>> = BTreeMap::new();
    let sky = v.sky();
    let sky_rev = v.sky_rev();
    for vendor in &def.vendors {
        for bid in &vendor.bids {
            let reach = *reaches.entry(bid.good.clone()).or_insert_with(|| {
                sky_rev
                    .and_then(|rev| reach_for_with_sky(w, v.pack, &ports, sky, rev, def, &bid.good))
            });
            let line = match reach {
                Some(reach) => {
                    let p = premium_permille(premium.k_permille, premium.cap_permille, reach);
                    format!(
                        "  {} bids {}: list {}, posts {} (+{p} permille; reach {} now against a \
                         median of {}).",
                        org_name(&vendor.org),
                        haul::label(w, &bid.good),
                        bid.price_major,
                        priced(bid.price_major, p),
                        hours_text(w, reach.now_s),
                        hours_text(w, reach.median_s)
                    )
                }
                None => format!(
                    "  {} bids {}: list {}, posts {} (no port supplies it).",
                    org_name(&vendor.org),
                    haul::label(w, &bid.good),
                    bid.price_major,
                    bid.price_major
                ),
            };
            lines.push(line);
        }
    }
    if let Some(emergency) = &def.emergency {
        let readings = sky_rev.map_or_else(Vec::new, |rev| {
            emergency_readings_with_sky(w, v.pack, &ports, sky, rev, def, &mut reaches)
        });
        let ratio = readings
            .iter()
            .filter_map(|r| r.reach)
            .filter_map(reach_ratio_permille)
            .max();
        let where_it_stands = ratio.map_or_else(
            || "no port supplies them".to_owned(),
            |ratio| format!("reach is {ratio} permille of the median"),
        );
        let due: Vec<String> = readings
            .iter()
            .filter(|r| r.crossed)
            .map(|r| match r.price_major {
                Some(price) => format!("{} at {price}", r.good),
                None => r.good.to_string(),
            })
            .collect();
        if due.is_empty() {
            lines.push(format!(
                "  emergency bids (at {} permille of the median): none due; {where_it_stands}.",
                emergency.ratio_permille
            ));
        } else {
            lines.push(format!(
                "  emergency bids (at {} permille of the median; {where_it_stands}): {} — {} each, \
                 at the cap (+{} permille), posted by {}.",
                emergency.ratio_permille,
                due.join(", "),
                emergency.intake,
                premium.cap_permille,
                org_name(&emergency.org)
            ));
        }
    }
    lines
}

/// `+chart/body <id>`: one body and its elements.
fn chart_body(ctx: &mut Ctx<'_>, word: &str) -> Result<Vec<String>, CmdError> {
    let v = vantage(ctx)?;
    let sky = v.sky();
    let w: &World = ctx.w;
    let now = w.world_ic_now().at;
    let wanted = word.trim().to_lowercase();
    let id = sky
        .ephemeris()
        .bodies()
        .map(|(id, _)| id.clone())
        .find(|id| id.as_str().eq_ignore_ascii_case(&wanted))
        .ok_or_else(|| {
            let list: Vec<String> = sky
                .ephemeris()
                .bodies()
                .map(|(id, _)| id.to_string())
                .collect();
            CmdError::msg(CHART_NO_BODY.replace("{list}", &list.join(", ")))
        })?;
    let (r, lon, lat) = sky
        .heliocentric(&id, now)
        .ok_or_else(|| CmdError::msg(CHART_NO_BODY.replace("{list}", "nothing")))?;
    #[allow(clippy::cast_precision_loss)]
    let mut lines = vec![format!(
        "{id} on {}: r {:.4} AU, ecliptic longitude {:.2}, latitude {:+.2}.",
        epoch_date(now),
        r / AU_KM as f64,
        lon,
        lat
    )];
    if id != v.body
        && let (Some(km), Some(lag)) = (
            sky.distance_km(&v.body, now, &id, now),
            sky.light_lag_s(&v.body, now, &id, now),
        )
    {
        lines.push(format!(
            "  From {} on {}: {} AU, {}.",
            port_name(v.def),
            v.body,
            au3(km),
            lag_text(lag)
        ));
    }
    match sky {
        Sky::Kepler(kepler) => match kepler.table(&id) {
            Some(rows) => {
                let row: &ElementRow = rows
                    .iter()
                    .rev()
                    .find(|row| row.epoch_ic <= now)
                    .or_else(|| rows.first())
                    .ok_or_else(|| CmdError::msg(CHART_NO_BODY.replace("{list}", "nothing")))?;
                let [_, a, e, i, node, peri, ma, n] = row.authored();
                lines.push(format!(
                    "  Elements at {} ({} rows, {}..{}): a {a:.4} AU, e {e:.4}, i {i:.2}, node {node:.2}, perihelion {peri:.2}, mean anomaly {ma:.2}, period {:.1} days.",
                    epoch_date(row.epoch_ic),
                    rows.len(),
                    rows.first().map_or_else(String::new, |r| epoch_date(r.epoch_ic)),
                    rows.last().map_or_else(String::new, |r| epoch_date(r.epoch_ic)),
                    360.0 / n
                ));
            }
            None => lines.push("  A circular body: an orbit, a period, a phase.".to_owned()),
        },
        Sky::Circular(_) => {
            lines.push("  A circular body: an orbit, a period, a phase.".to_owned());
        }
    }
    Ok(lines)
}

/// **The verb.**
///
/// # Errors
///
/// Every refusal is a [`CmdError`] line.
pub(crate) fn chart_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let enabled = ctx
        .w
        .module_state::<TacsimStore>()
        .is_some_and(TacsimStore::enabled);
    if !enabled {
        return Err(CmdError::msg(crate::commands::NOT_ENABLED));
    }
    let raw = ctx.args.raw().trim().to_owned();
    // Doc 20 cut SM.9 (§3.1, §10; D-20-13): the ground chart — its own printer, the frame the
    // `body.ground` feed answers.
    if ctx.switches.has("ground") {
        return crate::port::ground_chart::ground_cmd(ctx, &raw);
    }
    let lines = if ctx.switches.has("body") {
        chart_body(ctx, &raw)?
    } else if ctx.switches.has("map") {
        // Doc 19 cut A.3b: the flat render, the TUI's chart pane for a line player.
        crate::port::chart_panel::flat_lines_reading(ctx.w, Some(&*ctx), ctx.actor)
            .map_err(CmdError::msg)?
    } else if raw.is_empty() {
        chart_sky(ctx)?
    } else {
        chart_window(ctx, &raw)?
    };
    let actor = ctx.actor;
    for line in lines {
        ctx.out.sys_to_actor(actor, "tacsim", line);
    }
    Ok(())
}

/// **`+ship/plan`'s window line** (doc 19 §5): the best departure in the next
/// [`PLAN_WINDOW_DAYS`] IC days against this one, when the sky moves; `None`
/// under a constant sky (every day is today).
#[must_use]
pub(crate) fn plan_window_line(
    w: &World,
    basis: &Basis,
    routes: &[CanonicalId],
    today: &PassagePlan,
) -> Option<String> {
    let store = w.module_state::<TacsimStore>()?;
    if store.config().time.ephemeris.rate == 0 {
        return None;
    }
    // One sky for the window's thirty plans (SM2-FX-2), not one a day.
    let (sky, pack) = crate::port::voyage::lane_sky_of(w, basis.version).ok()?;
    let (offset, plan) = best_day(PLAN_WINDOW_DAYS, |offset| {
        let mut later = basis.clone();
        later.depart_ic = basis.depart_ic.saturating_add(offset.saturating_mul(DAY));
        crate::port::voyage::plan_on_sky((&sky, pack), &later, routes).ok()
    })?;
    let dh = today.total_s - plan.total_s;
    #[allow(clippy::cast_possible_wrap)]
    let dt = today.burn_t as i64 - plan.burn_t as i64;
    Some(if dh <= 0 && dt <= 0 {
        format!("Window: today is the best departure in the next {PLAN_WINDOW_DAYS} IC days.")
    } else {
        format!(
            "Window: the best departure in the next {PLAN_WINDOW_DAYS} IC days is {} (in {offset} IC days): {} and {} t, {} and {} t less than today.",
            epoch_date(plan.depart_ic),
            hours_text(w, plan.total_s),
            plan.burn_t,
            hours_text(w, dh.max(0)),
            dt.max(0)
        )
    })
}

/// **The fastest plan over days `1..=days`** (the window's core): `plan(offset)`
/// for each day; the least `total_s` wins, the earlier day on a tie; `None`
/// when no day plans.
pub(crate) fn best_day(
    days: i64,
    mut plan: impl FnMut(i64) -> Option<PassagePlan>,
) -> Option<(i64, PassagePlan)> {
    let mut best: Option<(i64, PassagePlan)> = None;
    for offset in 1..=days {
        if let Some(candidate) = plan(offset)
            && best
                .as_ref()
                .is_none_or(|(_, b)| candidate.total_s < b.total_s)
        {
            best = Some((offset, candidate));
        }
    }
    best
}

/// **The first day of `1..=days` that `fits`** (the window's scan, doc 20 cut SM.2's
/// reserve-aware `Throttle:` line, which walks [`WINDOW_DAYS`], the year `+chart <port>`
/// plans): the same days [`best_day`] walks, stopping at the first that answers; `None`
/// when none does. At most `days` evaluations.
pub(crate) fn first_day(days: i64, mut fits: impl FnMut(i64) -> bool) -> Option<i64> {
    (1..=days).find(|offset| fits(*offset))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port::families::LegPlan;

    fn plan(total_s: i64, burn_t: u64) -> PassagePlan {
        PassagePlan {
            route: CanonicalId::new("r").expect("id"),
            law: CanonicalId::new("flip").expect("id"),
            depart_ic: 0,
            sky_rev: mush_core::DefinitionDigest::for_canonical_value("t", &serde_json::json!(1))
                .expect("digest"),
            legs: vec![LegPlan {
                to: CanonicalId::new("x").expect("id"),
                body: CanonicalId::new("x").expect("id"),
                dist_km: 1,
                secs: u32::try_from(total_s).expect("fits"),
                t0: 0,
                t1: total_s,
                ascent_mps: 0,
                coast_s: 0,
            }],
            total_s,
            burn_t,
            crew_days: 1,
            throttle_permille: 1_000,
            landed_crew_days: 0,
            asked: None,
        }
    }

    #[test]
    fn a3_the_best_day_is_the_least_total_earliest_on_a_tie() {
        let totals = [0_i64, 900, 800, 700, 700, 950];
        let (offset, best) = best_day(5, |k| {
            totals
                .get(usize::try_from(k).expect("a day"))
                .map(|t| plan(*t, 10))
        })
        .expect("a day plans");
        assert_eq!((offset, best.total_s), (3, 700));
        assert!(best_day(3, |_| None).is_none());
        // A day that does not plan is skipped, not fatal.
        let (offset, _) = best_day(3, |k| (k == 2).then(|| plan(5, 1))).expect("one day plans");
        assert_eq!(offset, 2);
    }

    /// **The first fitting day** (the SM.2 fixer, the lead's item 2): days `1..=days`, the
    /// first that answers; today (day 0) is never asked; bounded at `days` evaluations.
    #[test]
    fn sm2_the_first_day_is_the_earliest_that_fits_and_is_bounded() {
        let mut asked = Vec::new();
        assert_eq!(
            first_day(30, |k| {
                asked.push(k);
                k >= 14
            }),
            Some(14)
        );
        assert_eq!(asked, (1..=14).collect::<Vec<i64>>());
        let mut count = 0;
        assert_eq!(
            first_day(WINDOW_DAYS, |_| {
                count += 1;
                false
            }),
            None
        );
        assert_eq!(count, WINDOW_DAYS);
        assert_eq!(first_day(0, |_| true), None);
    }

    #[test]
    fn a3_the_formatters_read_as_the_lines_do() {
        assert_eq!(au3(AU_KM), "1.000");
        assert_eq!(au3(AU_KM / 2), "0.500");
        assert_eq!(lag_text(125), "2m 05s light");
        assert_eq!(lag_text(59), "0m 59s light");
    }

    /// **P2-TSW-19**: `ChartRateLimiter` bounds rapid chart computations per actor with a burst
    /// of 8, refills 1 token per 2 real seconds, isolates actors from one another, and caps
    /// tracked actors cleanly.
    #[test]
    fn p2_tsw_19_chart_rate_limiter_enforces_burst_and_refill_per_actor() {
        let mut limiter = ChartRateLimiter::default();
        let alice = ObjId(10);
        let bob = ObjId(11);
        for i in 0..8 {
            assert!(limiter.admit(alice, 1_000), "burst call {i} must pass");
        }
        assert!(
            !limiter.admit(alice, 1_000),
            "9th immediate call must be rate-limited"
        );
        // Another actor has an independent bucket.
        assert!(
            limiter.admit(bob, 1_000),
            "bob must not be blocked by alice"
        );
        // 1 second later is still below the 2s refill interval.
        assert!(!limiter.admit(alice, 1_001));
        // 2 seconds later refills 1 token.
        assert!(limiter.admit(alice, 1_002));
        assert!(!limiter.admit(alice, 1_002));
    }

    /// **P2-TSW-19**: `price::cached_sky` returns the identical `Arc` across repeated lookups for
    /// the same `(pack_digest, epoch, rate)` so `Sky::from_pack` is not rebuilt per query.
    #[test]
    fn p2_tsw_19_cached_sky_reuses_arc_for_same_key() {
        let digest = mush_core::DefinitionDigest::for_canonical_value("t", &serde_json::json!(1))
            .expect("digest");
        let manifest = crate::pack::PackManifest::new(
            CanonicalId::new("test_sky_cache").expect("id"),
            1,
            crate::pack::PackKind::RulesDefinition,
            digest,
            Vec::new(),
        )
        .expect("manifest");
        let pack = crate::pack::RulesPack::new(manifest, BTreeMap::new()).expect("pack");
        let cfg = crate::config::EphemerisConfig::default();
        let first = crate::port::price::cached_sky(&pack, &cfg);
        let second = crate::port::price::cached_sky(&pack, &cfg);
        assert!(
            std::sync::Arc::ptr_eq(&first, &second),
            "repeated calls with the same lane/sky config must reuse the cached Arc"
        );
    }
}
