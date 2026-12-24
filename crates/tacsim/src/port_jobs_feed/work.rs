//! The `work` section of `port.jobs`: the reader's own hauls, escorts, surveys and retrievals, those
//! they posted and those they took.
//!
//! [`super::work_changed`] is told of a change where each record is written: a haul in
//! `services::haul`, an escort in `services::escort` and a retrieval in `store::put_retrieval`. A
//! survey is a typed record, so [`register`]'s observer tells of it, and [`super::JobEconomyObserver`]
//! of what its contract does.

use std::sync::Arc;

use mush_core::module::{Registrar, WorldEvent, WorldEventKind};
use mush_core::{Ctx, HookReadContext, ObjId, World};
use mush_economy::{Amount, EconomicContract, TypedCondition};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::kinds::{escort_json, haul_json, retrieval_json, survey_json};
use super::{gate_json, work_changed};
use crate::port::board::money;
use crate::port::families::PortHandles;
use crate::port::survey;
use crate::port_feed_wire::{NO_CAP, capped, marked, merged, principal_json};
use crate::services::escort::{self, EscortJob, EscortStage};
use crate::services::haul::{self, HaulJob, HaulStage};
use crate::surface::retrieval::{self, RetrievalOrder, RetrievalStage};
use crate::surface::survey::{SurveyKey, SurveyRecord};

/// What every row has, whatever its kind.
struct Terms<'a> {
    kind: &'static str,
    word: String,
    poster: &'a PrincipalId,
    taker: Option<&'a PrincipalId>,
    /// The reader posted it, or acts for whoever did.
    posted: bool,
    /// The reader took it, or acts for whoever did.
    took: bool,
    stage: Value,
    stage_text: &'a str,
    pay_minor: i64,
    bond_minor: Option<i64>,
    deadline_ic: Option<i64>,
}

fn row_json(w: &World, terms: Terms<'_>, about: Value) -> Value {
    let price = |minor| money(w, Amount::from_minor(minor));
    let roles = [("poster", terms.posted), ("taker", terms.took)];
    let roles: Vec<&str> = roles
        .into_iter()
        .filter_map(|(role, is_theirs)| is_theirs.then_some(role))
        .collect();
    let bond_minor = terms.bond_minor.filter(|minor| *minor > 0);
    json!({
        "kind": terms.kind,
        "job": terms.word,
        "roles": roles,
        "poster": principal_json(w, terms.poster),
        "taker": terms.taker.map(|who| principal_json(w, who)),
        "stage": terms.stage,
        "stage_text": terms.stage_text,
        "pay_minor": terms.pay_minor,
        "pay_text": price(terms.pay_minor),
        "bond_minor": bond_minor,
        "bond_text": bond_minor.map(price),
        "deadline_ic": terms.deadline_ic,
        terms.kind: about,
    })
}

/// Every job of `actor`'s own that is not over, by kind and then the oldest first.
pub(super) fn build_work_json(hook: &HookReadContext<'_>, actor: ObjId) -> Value {
    let w = hook.world();
    let surveys = survey::records(hook);
    let dark = surveys.is_err()
        || haul::any_unreadable(w)
        || escort::any_unreadable(w)
        || retrieval::any_unreadable(w);
    let mut rows: Vec<Value> = haul::live_hauls(w)
        .filter(|job| haul::readers(w, job).contains(&actor))
        .map(|job| haul_row(w, actor, job))
        .collect();
    rows.extend(
        escort::live_escorts(w)
            .filter(|job| escort::readers(w, job).contains(&actor))
            .map(|job| escort_row(w, actor, job)),
    );
    rows.extend(
        surveys
            .iter()
            .flatten()
            .filter(|row| row.pilot == actor && survey::is_under_way(w, row))
            .filter_map(|row| survey_row(w, actor, row)),
    );
    rows.extend(
        retrieval::orders(w)
            .iter()
            .filter(|order| order.open() && retrieval::readers(w, order).contains(&actor))
            .map(|order| retrieval_row(w, actor, order)),
    );
    marked(capped(rows, NO_CAP, |row| row), dark)
}

fn haul_row(w: &World, actor: ObjId, job: &HaulJob) -> Value {
    let row = row_json(
        w,
        Terms {
            kind: "haul",
            word: job.job(),
            poster: &PrincipalId::Object(job.shipper),
            taker: job.hauler.as_ref(),
            posted: job.shipper == actor,
            took: job.pilot == Some(actor)
                || job
                    .hauler
                    .as_ref()
                    .is_some_and(|who| retrieval::acts_for(w, actor, who)),
            stage: json!(job.stage),
            stage_text: job.stage.word(),
            pay_minor: job.fee_minor,
            bond_minor: Some(job.bond_minor),
            deadline_ic: match job.stage {
                HaulStage::Posted => Some(job.accept_by_ic),
                _ => job.due_ic,
            },
        },
        haul_json(w, job),
    );
    let deliver = haul::may_deliver(w, actor, job, &job.job()).map(|_| ());
    let withdraw = haul::may_withdraw(w, actor, job);
    merged(
        merged(row, gate_json("deliver", Some(deliver))),
        gate_json("withdraw", Some(withdraw)),
    )
}

fn escort_row(w: &World, actor: ObjId, job: &EscortJob) -> Value {
    let row = row_json(
        w,
        Terms {
            kind: "escort",
            word: job.job(),
            poster: &PrincipalId::Object(job.poster),
            taker: job.escort.as_ref(),
            posted: job.poster == actor,
            took: job
                .escort
                .as_ref()
                .is_some_and(|who| retrieval::acts_for(w, actor, who)),
            stage: json!(job.stage),
            stage_text: job.stage.word(),
            pay_minor: job.fee_minor,
            bond_minor: Some(job.bond_minor),
            deadline_ic: match job.stage {
                EscortStage::Posted => Some(job.accept_by_ic),
                _ => job.due_ic,
            },
        },
        escort_json(w, job),
    );
    merged(
        merged(row, gate_json::<&str>("deliver", None)),
        gate_json("withdraw", Some(escort::may_withdraw(w, actor, job))),
    )
}

fn survey_row(w: &World, actor: ObjId, record: &SurveyRecord) -> Option<Value> {
    let offer = survey::offer(record.offer.as_str())?;
    let (stage, stage_text) = survey::standing_of(w, record);
    let row = row_json(
        w,
        Terms {
            kind: "survey",
            word: offer.id.to_owned(),
            poster: &record.sponsor,
            taker: Some(&PrincipalId::Object(record.pilot)),
            posted: false,
            took: true,
            stage: json!(stage),
            stage_text,
            pay_minor: record.reward_minor,
            bond_minor: None,
            deadline_ic: Some(record.deadline_ic),
        },
        merged(
            survey_json(w, offer),
            json!({ "pockets_done": record.covered() }),
        ),
    );
    Some(merged(
        merged(row, gate_json::<&str>("deliver", None)),
        gate_json("withdraw", Some(survey::may_cancel(w, actor, record))),
    ))
}

fn retrieval_row(w: &World, actor: ObjId, order: &RetrievalOrder) -> Value {
    let acts = |who: &PrincipalId| retrieval::acts_for(w, actor, who);
    let row = row_json(
        w,
        Terms {
            kind: "retrieval",
            word: order.job(),
            poster: &order.poster,
            taker: order.acceptor.as_ref(),
            posted: acts(&order.poster),
            took: order.acceptor.as_ref().is_some_and(acts),
            stage: json!(order.stage),
            stage_text: order.stage.word(),
            pay_minor: order.fee_minor,
            // Tycho Mutual posts none.
            bond_minor: (order.stage != RetrievalStage::House)
                .then(|| retrieval::retrieval_bond(order.fee_minor))
                .flatten()
                .map(Amount::minor),
            deadline_ic: match order.stage {
                RetrievalStage::Open => Some(order.accept_by_ic),
                _ => order.perform_by_ic,
            },
        },
        retrieval_json(w, order),
    );
    merged(
        merged(row, gate_json::<&str>("deliver", None)),
        gate_json::<&str>("withdraw", None),
    )
}

/// Hear of the surveys, whose records are typed.
pub(super) fn register(reg: &mut Registrar<'_>) {
    reg.subscribe(
        WorldEventKind::ActionStateChanged,
        Arc::new(|ctx: &mut Ctx<'_>, event: &WorldEvent| {
            let WorldEvent::ActionStateChanged {
                owner,
                family,
                keys,
            } = event
            else {
                return;
            };
            let Some(handles) = ctx.w.module_state::<PortHandles>() else {
                return;
            };
            let surveys = handles.families.surveys.clone();
            if owner != surveys.owner() || family != surveys.descriptor().id() {
                return;
            }
            let pilots: Vec<ObjId> = keys
                .iter()
                .filter_map(|key| SurveyKey::parse(key))
                .filter_map(|key| ctx.action_state(&surveys, &key).ok().flatten())
                .map(|record| record.pilot)
                .collect();
            work_changed(ctx.w, pilots);
        }),
    );
}

/// The pilot whose survey `contract` pays for, when it is one.
pub(super) fn survey_pilot(contract: &EconomicContract) -> Option<ObjId> {
    match (contract.consent.conditions.first(), &contract.issuer) {
        (Some(TypedCondition::Fact { fact }), PrincipalId::Object(pilot))
            if fact.provider == survey::FACT_PROVIDER =>
        {
            Some(*pilot)
        }
        _ => None,
    }
}
