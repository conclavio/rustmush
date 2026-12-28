//! **What a voyage would take, before it is filed** (`port.passage`; doc 53c §3.4): the ports that the
//! reader's ship can clear for, and for the one that they ask for the route, the burn, the stores, the
//! time, what is short, and whether `+ship/undock` takes it now.
//!
//! The figures are those of `+ship/plan`, but for the weight that she leaves with (doc 54 unit DP.2):
//! what is aboard, or what the passage takes where that is more. So what a captain buys for an arrival
//! does not move it. The verdict is `voyage::prepare_departure`, which is the departure itself up to its first write. So the clients
//! hold no table of routes and no rule of their own. The query writes nothing.
//!
//! It answers for the one ship that `+ship` acts on, to the one whom `+ship/plan` answers. Of the other
//! port it says nothing that the daily bulletin does not (Q-53-10): which goods it deals in, and no
//! price.

use std::sync::{Arc, Mutex, PoisonError};

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, HookReadContext, ObjId, QueryHandler, World};
use mush_economy::Amount;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use crate::pack::RulesPack;
use crate::port::aim::{self, Aim};
use crate::port::board::{label_of, money};
use crate::port::bulletin;
use crate::port::chart::{CHART_RATE_LIMITED, ChartRateLimiter, PLAN_WINDOW_DAYS};
use crate::port::coop::name_of;
use crate::port::def::PortDef;
use crate::port::families::PassagePlan;
use crate::port::gauges::Reading;
use crate::port::passage::{HomeReserve, PlanError};
use crate::port::places::text_of_venue;
use crate::port::ship::{
    Berth, HullView, Sails, berth_of, command_refusal, hull_view, no_charter, readings_of,
};
use crate::port::voyage::{
    self, Basis, Bound, Leaving, NOT_DOCKED, NOTHING_BURNED, PLAN_DARK, PLAN_UNDER_WAY,
    PassageOptions, Queued, ThrottleFit,
};
use crate::port::when::MAX_WINDOW_SECS;
use crate::port_feed_wire::{
    Sections, disabled_frame, enabled_store, merged, open_port_frame, panel_reply,
    port_of_venue_word,
};
use crate::sky::Sky;
use crate::space::duty;
use crate::store::TacsimStore;
use mush_core::panel_wire::decode_closed_params;

/// The feed's name.
pub const PORT_PASSAGE_FEED: &str = "port.passage";
/// Its schema version.
pub const PORT_PASSAGE_SCHEMA_VERSION: u32 = 1;

/// What the client asks for. `to` and `via` are matched as `+ship/undock` matches them.
#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PassageParams {
    #[serde(default)]
    to: Option<String>,
    #[serde(default)]
    via: Option<String>,
    #[serde(default)]
    throttle: Option<u32>,
    /// As `arrive=` is typed.
    #[serde(default)]
    arrive: Option<String>,
    /// As `fuel=` is typed.
    #[serde(default)]
    fuel: Option<u64>,
}

/// Register `port.passage` and its query, and `port.plan`, which answers a plan that is filed whole and
/// is not asked for.
///
/// # Errors
///
/// [`ModError`] if a name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    drop(reg.panel_feed(PORT_PASSAGE_FEED)?);
    reg.query_handler(PORT_PASSAGE_FEED, Arc::new(PassageQuery::default()))?;
    drop(reg.panel_feed(crate::port::draft::PLAN_FEED)?);
    Ok(())
}

/// The query, with a limit as the sky chart has it: a passage to a mining site plans a month of
/// passages home, and one that does not fit looks for a day that does.
#[derive(Default)]
struct PassageQuery {
    limiter: Mutex<ChartRateLimiter>,
}

impl QueryHandler for PassageQuery {
    fn query(&self, _: &World, _: ObjId, _: &Value) -> Result<OutputEvent, RichText> {
        // What is aboard is read through the context alone.
        Err(RichText::plain("Invalid port passage query."))
    }

    fn query_with_context(
        &self,
        ctx: &HookReadContext<'_>,
        actor: ObjId,
        params: &Value,
    ) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid port passage query.";
        let w = ctx.world();
        let parsed: PassageParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
        let data = self.build_frame(ctx, actor, &parsed);
        panel_reply(
            PORT_PASSAGE_FEED,
            params,
            data,
            "Port passage payload too large.",
        )
    }
}

impl PassageQuery {
    fn build_frame(
        &self,
        ctx: &HookReadContext<'_>,
        actor: ObjId,
        params: &PassageParams,
    ) -> Value {
        let w = ctx.world();
        if enabled_store(w).is_none() {
            return disabled_frame(PORT_PASSAGE_FEED, PORT_PASSAGE_SCHEMA_VERSION);
        }
        let sections = Sections::default();
        let (mut frame, _) = open_port_frame(
            w,
            actor,
            PORT_PASSAGE_FEED,
            PORT_PASSAGE_SCHEMA_VERSION,
            &sections,
        );
        let sails = Sails::of(w, actor);
        let helm = sails.helm.map(|helm| helm.hull);
        frame.put("hull_id", json!(helm.map(|hull| hull.to_string())));
        frame.put("hull_name", json!(helm.map(|hull| name_of(w, hull))));
        let mut ask_again_utc = None;
        let berthed = berthed(w, &sails);
        let (from, destinations) = match &berthed {
            Ok((_, def)) => (Some(def.venue.as_str()), build_destinations_json(w, def)),
            Err(_) => (None, json!([])),
        };
        frame.put("from", place_of_venue_word(w, from));
        frame.put("destinations", destinations);
        let passage = berthed.and_then(|(view, def)| {
            let Some(to) = &params.to else {
                return Ok(None);
            };
            let voyage = Voyage::of(ctx, actor, (&view, def), to, params)?;
            let mut limiter = self.limiter.lock().unwrap_or_else(PoisonError::into_inner);
            if !limiter.admit(actor, w.now()) {
                ask_again_utc = limiter.admits_from(actor);
                return Err(CHART_RATE_LIMITED.to_owned());
            }
            drop(limiter);
            voyage.build_json().map(Some)
        });
        let (passage, refused) = match passage {
            Ok(passage) => (passage, None),
            Err(line) => (None, Some(line)),
        };
        frame.put("passage", json!(passage));
        frame.put("refused_text", json!(refused));
        frame.put("ask_again_utc", json!(ask_again_utc));
        frame.finish()
    }
}

/// The reader's ship and the port where she lies, or the line with which `+ship/plan` refuses.
fn berthed<'w>(w: &'w World, sails: &Sails) -> Result<(HullView<'w>, &'w PortDef), String> {
    let no_ship = || no_charter(w, sails.actor).to_string();
    let hull = sails.helm.map(|helm| helm.hull).ok_or_else(no_ship)?;
    if let Some(line) = command_refusal(w, sails, hull) {
        return Err(line);
    }
    let view = hull_view(w, hull).ok_or_else(no_ship)?;
    let named = |line: &str| line.replace("{name}", &name_of(w, hull));
    match berth_of(w, hull) {
        Berth::Docked { def, .. } => Ok((view, def)),
        Berth::UnderWay => Err(named(PLAN_UNDER_WAY)),
        Berth::Elsewhere => Err(named(NOT_DOCKED)),
    }
}

/// The places that `via` takes on the way to a port by one of `routes`.
fn build_places_json(w: &World, places: &[CanonicalId]) -> Value {
    let place = |via: &CanonicalId| json!({ "via": via.as_str(), "via_label": voyage::waypoint_label(w, via) });
    places.iter().map(place).collect()
}

/// [`port_of_venue_word`] with what the place is and why one goes there: null for one with no text.
fn place_of_venue_word(w: &World, venue: Option<&str>) -> Value {
    let about = venue.and_then(|venue| text_of_venue(w, venue));
    merged(port_of_venue_word(w, venue), json!({ "about": about }))
}

/// The ports that `def` clears for, in the order in which `+ship/plan` prints them.
fn build_destinations_json(w: &World, def: &PortDef) -> Value {
    voyage::destinations(w, def)
        .iter()
        .map(|dest| {
            let places = voyage::via_options(w, &dest.routes);
            merged(
                place_of_venue_word(w, Some(dest.venue.as_str())),
                json!({
                    "is_site": voyage::site_port(w, &dest.venue).is_some(),
                    "via_options": build_places_json(w, &places),
                }),
            )
        })
        .collect()
}

/// One voyage that is asked about.
struct Voyage<'a> {
    ctx: &'a HookReadContext<'a>,
    actor: ObjId,
    view: &'a HullView<'a>,
    def: &'a PortDef,
    to: &'a str,
    bound: Bound,
    options: PassageOptions,
}

/// The figures of a voyage that can be worked out.
struct Figures<'a> {
    leaving: Leaving,
    /// For a mining site, the site and the leg home that the departure holds back.
    home: Option<(&'a PortDef, HomeReserve)>,
}

impl<'a> Voyage<'a> {
    /// The voyage from `def` to the place that `to` names.
    fn of(
        ctx: &'a HookReadContext<'a>,
        actor: ObjId,
        (view, def): (&'a HullView<'a>, &'a PortDef),
        to: &'a str,
        params: &PassageParams,
    ) -> Result<Self, String> {
        let w = ctx.world();
        let throttle = params.throttle.map(|permille| permille.to_string());
        let throttle = throttle.map(|t| voyage::parse_throttle(&t)).transpose()?;
        let via = params.via.as_deref();
        let via = via.map(|via| voyage::match_waypoint(w, via)).transpose()?;
        let fuel = params.fuel.map(|tonnes| tonnes.to_string());
        let fuel = fuel.map(|t| aim::parse_fuel(&t)).transpose()?;
        let aim = Aim::parse(w, params.arrive.as_deref(), fuel, w.now())?;
        let bound = voyage::bound_for(w, def, to).map_err(|refused| refused.line)?;
        if bound.body.is_some() && aim != Aim::default() {
            return Err(aim::NOT_IN_SPACE.to_owned());
        }
        Ok(Self {
            ctx,
            actor,
            view,
            def,
            to,
            bound,
            options: PassageOptions::for_order(throttle, via, aim),
        })
    }

    fn world(&self) -> &'a World {
        self.ctx.world()
    }

    /// The ship at the load that she has. A captain ashore counts as aboard, as for `+ship/plan`.
    fn basis(&self) -> Result<Basis, String> {
        let (w, hull) = (self.world(), self.view.hull());
        let souls = self
            .view
            .airlock()
            .map_or(0, |airlock| voyage::occupants(w, airlock))
            .saturating_add(u32::from(!voyage::aboard(w, hull, self.actor)));
        match voyage::basis(self.ctx, self.view, souls) {
            Ok(basis) => Ok(voyage::apply_options(w, basis, &self.options, None)),
            Err(error) => {
                tracing::warn!(hull = hull.0, %error, "tacsim: port.passage could not read the passage's basis");
                Err(self.dark())
            }
        }
    }

    fn dark(&self) -> String {
        let name = name_of(self.world(), self.view.hull());
        PLAN_DARK
            .replace("{name}", &name)
            .replace(NOTHING_BURNED, "")
    }

    /// The passage on `basis`, with what a stay on a pad has cost.
    fn plan(&self, lane: (&Sky, &RulesPack), basis: &Basis) -> Result<PassagePlan, PlanError> {
        let (w, hull) = (self.world(), self.view.hull());
        let mut plan = voyage::plan_bound_on_sky(w, lane, basis, self.def, &self.bound)?;
        if let Berth::Docked { def, map } = berth_of(w, hull) {
            voyage::charge_stay(w, hull, (def, map), basis, &mut plan)?;
        }
        Ok(plan)
    }

    /// The mining site that she is bound for, if it is one, or the line that `+ship/plan` prints when it
    /// plans nothing.
    fn site(&self) -> Result<Option<&'a PortDef>, String> {
        let site = match self.bound.body {
            None => voyage::plan_gate(self.ctx, self.view, &self.bound.dest)?,
            Some(_) => None,
        };
        Ok(site.map(|(_, site)| site))
    }

    /// The figures, or the line that `+ship/plan` prints in their place.
    fn figures(
        &self,
        basis: &Basis,
        readings: &[Reading],
        site: Option<&'a PortDef>,
    ) -> Result<Figures<'a>, String> {
        let (w, hull) = (self.world(), self.view.hull());
        let refused = |error| {
            let name = name_of(w, hull);
            voyage::plan_refusal(w, &name, &self.bound.dest.port, error).map_or_else(
                |_| self.dark(),
                |refused| refused.line.replace(NOTHING_BURNED, ""),
            )
        };
        let from = &self.def.venue;
        let plan = |lane: (&Sky, &RulesPack), basis: &Basis| self.plan(lane, basis);
        let to_site = site.map(|site| (site, from));
        let leaving =
            voyage::passage_leaving(w, basis, readings, &plan, to_site).map_err(refused)?;
        let home = match site {
            None => None,
            Some(site) => {
                let days = PLAN_WINDOW_DAYS;
                let reserve = voyage::site_reserve(w, basis, &leaving.plan, site, from, days);
                Some((site, reserve.map_err(refused)?))
            }
        };
        Ok(Figures { leaving, home })
    }

    /// The soonest arrival, and each later one that a captain is offered; then, for one short of fuel
    /// or stores, the arrival that fits (doc 54 unit DP.2). They stay when the arrival that was asked for
    /// is refused.
    fn build_arrivals_json(
        &self,
        basis: &Basis,
        readings: &[Reading],
        site: Option<&PortDef>,
    ) -> (Value, Value) {
        let w = self.world();
        let plan = |lane: (&Sky, &RulesPack), basis: &Basis| self.plan(lane, basis);
        let to_site = site.map(|site| (site, &self.def.venue));
        let row = |after: Option<u32>, leaving: &Leaving, fits: bool| {
            let plan = &leaving.plan;
            let coast_s: i64 = plan.legs.iter().map(|leg| i64::from(leg.coast_s)).sum();
            let arrive = after.map(|secs| match (secs / 3_600, secs % 3_600) {
                (hours, 0) => format!("+{hours}h"),
                _ => format!("+{}m", secs / 60),
            });
            json!({
                "arrive": arrive,
                "fits": fits,
                "total_ic_secs": plan.total_s,
                "arrival_ic": plan.depart_ic.saturating_add(plan.total_s),
                "burn_t": plan.burn_t,
                "crew_days": plan.crew_days,
                "coast_ic_secs": coast_s,
                "tank_short_t": leaving.tank.saturating_sub(basis.tank),
                "stores_short_crew_days": leaving.locker.saturating_sub(basis.locker),
            })
        };
        let rows = voyage::arrivals(w, basis, readings, &plan, to_site);
        let soonest = rows.first().map(|(_, soonest)| {
            let plan = &soonest.plan;
            json!({ "total_ic_secs": plan.total_s, "burn_t": plan.burn_t })
        });
        let mut sent: Vec<Value> = rows
            .iter()
            .map(|(after, leaving)| row(*after, leaving, false))
            .collect();
        let goods = w.module_state::<TacsimStore>().and_then(TacsimStore::goods);
        if let (Some(goods), None, None, false) =
            (goods, site, &self.bound.body, aim::clock_is_stopped(w))
        {
            let (routes, on_pad) = (&self.bound.dest.routes, self.def.site.is_some());
            let fit = voyage::arrival_that_fits(w, goods, basis, readings, routes, on_pad);
            let fit = fit.and_then(|fit| {
                let least = fit.plan.ok()?;
                let real_s = voyage::real_until(w, least.depart_ic.saturating_add(least.total_s))?;
                // The next whole minute, which is what `arrive=` takes.
                let after = u32::try_from(real_s).ok()?.div_ceil(60).checked_mul(60)?;
                if after > MAX_WINDOW_SECS {
                    return None;
                }
                let leaving =
                    voyage::arrival_after(w, basis, readings, &plan, to_site, after).ok()?;
                Some(row(Some(after), &leaving, true))
            });
            sent.extend(fit);
        }
        (json!(soonest), json!(sent))
    }

    /// The leg home from a mining site: what the departure holds back, and what it takes with the hold
    /// full of ore. The figures of the second are null when she could not lift with it.
    fn build_home_json(&self, basis: &Basis, figures: &Figures<'_>) -> Value {
        let Some((site, home)) = &figures.home else {
            return Value::Null;
        };
        let leg = |leg: Option<&HomeReserve>| {
            json!({
                "burn_t": leg.map(|leg| leg.burn_t),
                "crew_days": leg.map(|leg| leg.crew_days),
                "throttle_permille": leg.map(|leg| leg.throttle),
            })
        };
        let from = &self.def.venue;
        let plan = &figures.leaving.plan;
        let laden = voyage::laden_home(self.ctx, self.view, basis, plan, site, from);
        let laden = laden.map(|(cargo_t, reserve)| {
            merged(leg(reserve.as_ref().ok()), json!({ "cargo_t": cargo_t }))
        });
        merged(leg(Some(home)), json!({ "laden": laden }))
    }

    /// For a mining site, whose leg home is held back at a throttle: the highest throttle at which the
    /// tank and the locker as they stand are enough, when they are not at the one asked for (B-575).
    /// Null for none, and for any other place: a later arrival takes less.
    fn build_throttle_json(&self, basis: &Basis, figures: &Figures<'_>) -> Value {
        let w = self.world();
        let goods = w.module_state::<TacsimStore>().and_then(TacsimStore::goods);
        let (Some(goods), Some((site, _))) = (goods, &figures.home) else {
            return Value::Null;
        };
        let site = (*site, &self.def.venue);
        let basis = &Basis {
            asked: None,
            ..basis.clone()
        };
        let routes = &self.bound.dest.routes;
        match voyage::throttle_fit(w, goods, basis, &[], routes, true, site, false) {
            Some(ThrottleFit::Today(throttle, (plan, _))) => json!({
                "throttle_permille": throttle,
                "burn_t": plan.burn_t,
                "crew_days": plan.crew_days,
                "total_ic_secs": plan.total_s,
            }),
            Some(ThrottleFit::Later(..) | ThrottleFit::Never(..)) | None => Value::Null,
        }
    }

    /// What still fits in her of each good that the other port deals in, by the daily bulletin.
    fn build_room_json(&self) -> Value {
        let w = self.world();
        let goods = w.module_state::<TacsimStore>().and_then(TacsimStore::goods);
        let (Some(goods), Ok(readings)) = (goods, readings_of(self.ctx, self.view)) else {
            return Value::Null;
        };
        bulletin::goods_at(w, self.bound.dest.venue.as_str())
            .into_iter()
            .filter_map(|good| {
                let good = CanonicalId::new(good.as_str()).ok()?;
                let (units, bound) = voyage::room_for(goods, &readings, &good).ok()??;
                Some(json!({
                    "good": good.as_str(),
                    "good_label": label_of(goods, &good),
                    "units": units,
                    "cut_by_text": voyage::measure_words(goods, &bound),
                }))
            })
            .collect()
    }

    /// Whether `+ship/undock` takes this voyage now, or why not.
    fn depart_blocked(&self) -> Option<String> {
        let (ctx, hull) = (self.ctx, self.view.hull());
        let refused =
            voyage::prepare_departure(ctx, self.actor, hull, self.to, &self.options, Queued::Live);
        refused.err().map(|refused| refused.line)
    }

    fn build_json(&self) -> Result<Value, String> {
        let w = self.world();
        let basis = self.basis()?;
        let readings = readings_of(self.ctx, self.view).unwrap_or_default();
        let site = self.site();
        let (soonest, arrivals) = match &site {
            Ok(site) => self.build_arrivals_json(&basis, &readings, *site),
            Err(_) => (Value::Null, json!([])),
        };
        let figures = site.and_then(|site| self.figures(&basis, &readings, site));
        let (figures, plan_blocked) = match figures {
            Ok(figures) => (Some(figures), None),
            Err(line) => (None, Some(line)),
        };
        let depart_blocked = self.depart_blocked();
        let leaving = figures.as_ref().map(|figures| &figures.leaving);
        let plan = leaving.map(|leaving| &leaving.plan);
        let home = figures.as_ref().and_then(|figures| figures.home.as_ref());
        let needs = |of_plan: Option<u64>, of_home: Option<u64>| {
            of_plan.map(|n| n.saturating_add(of_home.unwrap_or(0)))
        };
        let burn = plan.map(|plan| plan.burn_t);
        let days = plan.map(|plan| u64::from(plan.crew_days));
        let tank = needs(burn, home.map(|(_, home)| home.burn_t));
        let locker = needs(days, home.map(|(_, home)| u64::from(home.crew_days)));
        let locker = locker.zip(leaving).map(|(locker, leaving)| {
            if leaving.locker > basis.locker {
                leaving.locker
            } else {
                locker
            }
        });
        // Fuel that is still to be bought weighs too, so buying `tank_short_t` is enough. What a haul has
        // in the tank is not hers to burn.
        let tank = tank.zip(leaving).map(|(tank, leaving)| {
            if leaving.tank > basis.tank {
                leaving.tank
            } else {
                tank.saturating_add(basis.held)
            }
        });
        let asked = basis.asked.map(|asked| {
            json!({
                "arrive_ic": asked.arrive_ic,
                "fuel_t": asked.fuel_t,
                "is_met": plan.is_some(),
            })
        });
        let coast: Option<i64> =
            plan.map(|plan| plan.legs.iter().map(|leg| i64::from(leg.coast_s)).sum());
        let short = |needed: Option<u64>, aboard: u64| needed.map(|n| n.saturating_sub(aboard));
        let duty = plan.and_then(|plan| {
            let terms = duty::live_terms(w)?;
            duty::estimate(self.ctx, self.view.hull(), &plan.route, &terms)
        });
        let duty = duty.map(|duty| duty.duty_minor);
        let waypoints: Option<Vec<CanonicalId>> = plan.map(|plan| {
            let (_, before) = plan.legs.split_last().unzip();
            let legs = before.unwrap_or_default();
            legs.iter().map(|leg| leg.to.clone()).collect()
        });
        let to = self.bound.dest.venue.as_str();
        Ok(json!({
            "to": port_of_venue_word(w, Some(to)),
            "route": plan.map(|plan| plan.route.as_str()),
            "waypoints": waypoints.map(|places| build_places_json(w, &places)),
            "throttle_permille": plan.map(|plan| plan.throttle_permille),
            "plan_blocked_text": plan_blocked,
            "burn_t": burn,
            "crew_days": days,
            "total_ic_secs": plan.map(|plan| plan.total_s),
            "arrival_ic": plan.map(|plan| plan.depart_ic.saturating_add(plan.total_s)),
            "coast_ic_secs": coast,
            "asked": asked,
            "soonest": soonest,
            "arrivals": arrivals,
            "home_leg": figures.as_ref().map(|figures| self.build_home_json(&basis, figures)),
            "payload_kg": basis.payload,
            "max_payload_kg": basis.spec.drive.payload_ceiling_kg,
            "tank_t": basis.tank,
            "tank_needed_t": tank,
            "tank_short_t": short(tank, basis.tank),
            "stores_crew_days": basis.locker,
            "stores_needed_crew_days": locker,
            "stores_short_crew_days": short(locker, basis.locker),
            "throttle_that_fits": figures.as_ref().map(|f| self.build_throttle_json(&basis, f)),
            "duty_estimate_minor": duty,
            "duty_estimate_text": duty.map(|minor| money(w, Amount::from_minor(minor))),
            "room": self.build_room_json(),
            "can_depart": depart_blocked.is_none(),
            "depart_blocked_text": depart_blocked,
        }))
    }
}

#[cfg(test)]
mod tests {
    use crate::port_feed_wire::test_rig::name_faults;

    /// The names, ids, units and clocks in the samples of both frames follow the feed page. The story
    /// `port_feed_samples_match_the_live_frames` holds the samples to the server.
    #[test]
    fn the_samples_follow_the_rules_of_the_page() -> Result<(), Box<dyn std::error::Error>> {
        let samples = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../../web/src/lib/fixtures/port");
        for name in [
            "port_passage.json",
            "port_passage_site.json",
            "port_passage_coast.json",
            "port_plan.json",
            "port_plan_refused.json",
        ] {
            let sample = serde_json::from_str(&std::fs::read_to_string(samples.join(name))?)?;
            check_eq!(name_faults(&sample), Vec::<String>::new(), "{name}");
        }
        Ok(())
    }
}
