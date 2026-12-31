//! **What a hull's work costs and what the reader may have done to her** (doc 53 unit CL.22): the
//! parts of a `bay` row that run the workshop's own engine, so a frame has them for one hull.
//!
//! Each `can_*` is the answer of the check that the command itself makes, in
//! [`crate::port::bay_work`], and the text beside it is the line with which the command refuses.

use std::collections::BTreeSet;

use mush_core::{CanonicalId, HookReadContext, ObjId, World};
use serde_json::{Value, json};

use super::bay::build_job_line_json;
use super::{good_label, money_opt};
use crate::port::bay_work::command::{Doll, act_refusal};
use crate::port::bay_work::{
    self, Bale, BayJob, BayQuote, Bench, Facility, FacilityClass, QuotedJob, act, magazines, strip,
};
use crate::port::coop::name_of;
use crate::port::works::LotLines;
use crate::port_feed_wire::{capped, merged};
use crate::store::TacsimStore;

/// The most loose parts that one job shows. Each is held to the workshop's engine.
const MAX_FITS: usize = 32;

/// The fields that [`BayDesk::build`] sends.
pub(super) const DESK: [&str; 10] = [
    "quote",
    "can_order",
    "order_blocked_text",
    "can_cancel",
    "cancel_blocked_text",
    "scrap",
    "bale_return",
    "can_berth",
    "berth_blocked_text",
    "stow_targets",
];

/// `can_<act>` and `<act>_blocked_text`.
pub(super) fn gate<T>(act: &str, answer: &Result<T, String>) -> Value {
    json!({
        (format!("can_{act}")): answer.is_ok(),
        (format!("{act}_blocked_text")): answer.as_ref().err(),
    })
}

/// `<name>_minor`, and the same amount in words.
pub(super) fn amount(w: &World, name: &str, minor: Option<u64>) -> Value {
    let (minor, text) = money_opt(w, minor);
    json!({ (format!("{name}_minor")): minor, (format!("{name}_text")): text })
}

/// **One reader at one hull.**
pub(super) struct BayDesk<'a, 'w> {
    hook: &'a HookReadContext<'w>,
    store: &'a TacsimStore,
    actor: ObjId,
    hull: ObjId,
    /// The refusal that every act of theirs on her begins with, when there is one.
    refused: Option<String>,
}

impl<'a, 'w> BayDesk<'a, 'w> {
    pub(super) fn new(
        hook: &'a HookReadContext<'w>,
        store: &'a TacsimStore,
        actor: ObjId,
        hull: ObjId,
    ) -> Self {
        Self {
            hook,
            store,
            actor,
            hull,
            refused: act_refusal(hook, actor, hull),
        }
    }

    /// What one act's own check answers, once nothing stands in the way of every act.
    fn ask<T>(&self, check: impl FnOnce() -> Result<T, String>) -> Result<T, String> {
        self.refused.clone().map_or_else(check, Err)
    }

    /// Whether they may cancel her open order. The one who booked it needs no right over her.
    pub(super) fn build_cancel_json(&self) -> Value {
        let cancel = self.ask(|| bay_work::check_cancel(self.hook, self.actor, self.hull));
        gate("cancel", &cancel)
    }

    /// The fields of [`DESK`]. `bale` is the loose material her record keeps for her, `Err` when
    /// the record does not read.
    pub(super) fn build(&self, bale: Result<Option<Bale>, ()>) -> Value {
        let (hook, actor, hull) = (self.hook, self.actor, self.hull);
        let w = hook.world();
        let bench = self.ask(|| bay_work::order_gate(hook, actor, hull));
        let berth = self.ask(|| bay_work::check_berth(hook, actor, hull));
        let scrap = self.ask(|| strip::plan_scrap(hook, actor, hull));
        let scrap = scrap.map(|plan| plan.scrapped.credit_minor);
        let returned = self.ask(|| strip::plan_return(hook, actor, hull));
        let returned = returned.map(|(_, returned)| returned.credit_minor);
        let sale = |act, credit: &Result<u64, String>| {
            merged(gate(act, credit), amount(w, "credit", credit.clone().ok()))
        };
        let stow_targets = bay_work::stow_candidates(hook, actor, hull).map(|carriers| {
            let row = |carrier: ObjId| {
                let stow = self.ask(|| bay_work::check_stow(hook, actor, hull, Some(carrier)));
                merged(
                    json!({ "hull_id": carrier.to_string(), "hull_name": name_of(w, carrier) }),
                    gate("stow", &stow),
                )
            };
            carriers.into_iter().map(row).collect::<Vec<_>>()
        });
        let desk = json!({
            "quote": self.build_quote_json(&bench, bale),
            "scrap": sale("scrap", &scrap),
            "bale_return": sale("return", &returned),
            "stow_targets": stow_targets,
        });
        let desk = merged(desk, gate("order", &bench));
        let desk = merged(desk, self.build_cancel_json());
        merged(desk, gate("berth", &berth))
    }

    /// **What her work costs where she stands**, as `+bay` quotes it to anybody, and whether the
    /// bay would take each job from the reader. None where nothing can be quoted: `can_order` says
    /// why.
    fn build_quote_json(
        &self,
        bench: &Result<Bench, String>,
        bale: Result<Option<Bale>, ()>,
    ) -> Option<Value> {
        let (hook, hull) = (self.hook, self.hull);
        let w = hook.world();
        let (facility, quote) = bay_work::quote_here(w, hull).ok()?;
        // Away from port nobody is paid.
        let charged = !facility.away();
        // The loose parts in the hold, which one walk of the lots finds for every slot.
        let jobs = quote.jobs.iter().chain(&quote.elsewhere);
        let goods: BTreeSet<CanonicalId> = jobs.filter_map(|job| part_for(w, hull, job)).collect();
        let bay = bench.as_ref().ok().filter(|_| !goods.is_empty());
        let loose = bay.and_then(|bay| {
            let loose = bay_work::loose_parts(hook, self.actor, hull, bay, &goods);
            loose.ok()
        });
        let line = |job, class| {
            let line = self.build_quoted_job_json(bench, &facility, job, class, charged);
            merged(
                line,
                json!({ "fits": self.build_fits_json(bench, &facility, job, loose.as_ref()) }),
            )
        };
        // What this place may not do is a workshop's, and takes a workshop's time.
        let here = quote.jobs.iter().map(|job| line(job, facility.class));
        let elsewhere = quote.elsewhere.iter();
        let elsewhere = elsewhere.map(|job| line(job, FacilityClass::Workshop));
        let jobs: Vec<Value> = here.chain(elsewhere).collect();

        let nothing = quote.jobs.is_empty();
        let mut all = quote.jobs.clone();
        let rounds = magazines::rounds(hook, hull, &facility, &mut all);
        let total = (!nothing).then(|| {
            let fee = (charged && rounds.is_ok()).then(|| BayQuote::fee_minor(&all));
            let order = self.check_order(bench, "all");
            let total = json!({ "duration_ic_secs": BayQuote::secs(&all, facility.class) });
            merged(merged(total, amount(w, "fee", fee)), gate("order", &order))
        });
        // The draw starts from her bale, so nobody knows it when her record does not read.
        let (drawn, bale_after) = match bale {
            Ok(bale) => {
                let (goods, after) = bay_work::order_goods(w, hull, &quote.jobs, bale);
                let from_the_hold = rounds.as_ref().ok().and_then(Option::as_ref);
                let split = from_the_hold.map(|rounds| rounds.split.clone());
                let split = split.unwrap_or_default();
                let of = |goods: Vec<act::GoodUnits>, source: &'static str| {
                    goods.into_iter().map(move |row| {
                        json!({
                            "good": row.good.as_str(),
                            "good_label": good_label(self.store, &row.good),
                            "units": row.units,
                            "source": source,
                        })
                    })
                };
                let held = goods.into_iter().chain(split.hold).collect();
                let draws: Vec<Value> = of(held, "hold").chain(of(split.store, "stores")).collect();
                (Some(draws), after)
            }
            Err(()) => (None, None),
        };
        let berth_cost = facility.cost.filter(|_| !nothing).map(|(cost, berths)| {
            let secs = BayQuote::secs(&quote.jobs, FacilityClass::Workshop);
            cost.floor_minor_for_secs(u64::try_from(secs).unwrap_or(0), berths)
        });
        let quote = json!({
            "jobs": jobs,
            "total": total,
            "draws": drawn,
            "bale_after": bale_after.map(|bale| {
                json!({ "alloys_kg": bale.alloys_kg, "fittings_kg": bale.fittings_kg })
            }),
        });
        Some(merged(quote, amount(w, "berth_cost", berth_cost)))
    }

    /// One job of the quote. Rounds are priced as this job alone would buy them, and have no price
    /// when the hold and the stores together are short.
    fn build_quoted_job_json(
        &self,
        bench: &Result<Bench, String>,
        facility: &Facility,
        job: &QuotedJob,
        class: FacilityClass,
        charged: bool,
    ) -> Value {
        let w = self.hook.world();
        let mut alone = [job.clone()];
        let priced = magazines::rounds(self.hook, self.hull, facility, &mut alone).is_ok();
        let [alone] = &alone;
        let mut line = build_job_line_json(w, self.hull, alone, class, charged);
        if !priced {
            line = merged(line, amount(w, "part", None));
        }
        let selector = job.job.selector();
        let order = self.check_order(bench, &selector);
        let named = json!({ "selector": selector, "target": job.job.target() });
        merged(merged(line, named), gate("order", &order))
    }

    fn check_order(
        &self,
        bench: &Result<Bench, String>,
        selector: &str,
    ) -> Result<bay_work::OrderPlan, String> {
        let bench = bench.as_ref().map_err(Clone::clone)?;
        bay_work::check_order(self.hook, self.actor, self.hull, bench, selector)
    }

    /// The parts in the hold that are made for the slot a job replaces: none for any other job, and
    /// none when the reader was told of no hold. A fit takes the time of the place where she stands,
    /// also away from port, where the job's own line has a workshop's.
    fn build_fits_json(
        &self,
        bench: &Result<Bench, String>,
        facility: &Facility,
        job: &QuotedJob,
        loose: Option<&LotLines>,
    ) -> Option<Value> {
        let (hook, actor, hull) = (self.hook, self.actor, self.hull);
        let good = part_for(hook.world(), hull, job)?;
        let slot = job.job.target();
        let secs = BayQuote::secs(std::slice::from_ref(job), facility.class);
        let fits = loose?.iter().filter(|(_, held, _)| *held == good);
        Some(capped(fits.collect(), MAX_FITS, |(lot, ..)| {
            let fit = self.ask(|| bay_work::check_fit(hook, actor, hull, bench, slot, *lot));
            let part = act::provenance(hook, *lot).ok().flatten();
            let named = json!({
                "selector": format!("{slot} {lot}"),
                "condition": part.map(|part| part.condition.as_str()),
                "duration_ic_secs": secs,
            });
            merged(named, gate("fit", &fit))
        }))
    }
}

/// The good that is made for the slot a job replaces, none for any other job.
fn part_for(w: &World, hull: ObjId, job: &QuotedJob) -> Option<CanonicalId> {
    let BayJob::Replace { component, .. } = &job.job else {
        return None;
    };
    bay_work::part_price(w, hull, component).map(|(good, ..)| good)
}

/// **Her parts, section by section.** What each is in the workshop's stores and whether it comes
/// off is asked for a `desk` alone: `+bay` tells neither to somebody who only stands by.
pub(super) fn build_components_json(
    w: &World,
    hull: ObjId,
    doll: &Doll,
    desk: Option<&BayDesk<'_, '_>>,
) -> Vec<Value> {
    let bench = desk.map(|desk| {
        let bench = desk.ask(|| strip::strip_gate(desk.hook, desk.actor, hull));
        (desk, bench)
    });
    let parts = doll
        .sections
        .iter()
        .flat_map(|section| section.parts.iter().map(move |part| (section, part)));
    parts
        .map(|(section, part)| {
            let shown = json!({
                "component": part.component.as_str(),
                "section": section.section.as_str(),
                "condition": part.condition.map(|condition| condition.as_str()),
                "rounds": part.rounds.map(|(rounds, _)| rounds),
                "rounds_max": part.rounds.map(|(_, most)| most),
            });
            let Some((desk, bench)) = &bench else {
                let kept = ["part", "can_strip", "strip_blocked_text"];
                let kept = kept.map(|name| (name.to_owned(), Value::Null));
                return merged(shown, kept.into_iter().collect());
            };
            let stocked =
                bay_work::part_price(w, hull, &part.component).map(|(good, label, price)| {
                    let good = json!({ "good": good.as_str(), "good_label": label });
                    merged(good, amount(w, "price", Some(price)))
                });
            let strip = bench.as_ref().map_err(Clone::clone).and_then(|bench| {
                strip::plan_strip(desk.hook, desk.actor, hull, bench, part.component.as_str())
            });
            merged(
                merged(shown, json!({ "part": stocked })),
                gate("strip", &strip),
            )
        })
        .collect()
}

/// **The magazines of a ship's space fit**, which are no parts of hers.
pub(super) fn build_magazines_json(w: &World, store: &TacsimStore, hull: ObjId) -> Vec<Value> {
    let Some(unit) = mush_tactics::module::unit_of(w, hull) else {
        return Vec::new();
    };
    magazines::magazines(unit)
        .into_iter()
        .map(|magazine| {
            let good = store
                .goods()
                .and_then(|goods| goods.munitions_for(magazine.ammunition));
            json!({
                "mount": magazine.mount,
                "good": good.map(|good| good.id.as_str()),
                "good_label": good.map(|good| &good.label),
                "rounds": magazine.left,
                "rounds_max": magazine.stow,
            })
        })
        .collect()
}
