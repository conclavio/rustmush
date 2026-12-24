//! The `board` section of `port.jobs`: the open jobs of one port, as `+market/jobs` prints them.

use std::cmp::Reverse;

use mush_core::{HookReadContext, ObjId, World};
use mush_economy::ContractId;
use mush_market::{MAX_SERVICES_SHOWN, MarketId, Service, ServiceKind, ServiceSide, ServiceTerm};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::gate_json;
use super::kinds::{duties_json, escort_json, haul_json, person_json, retrieval_json, survey_json};
use crate::detachment::crew::wages;
use crate::op_page::operation_of_job;
use crate::port::coop::name_of;
use crate::port::{passenger, survey};
use crate::port_feed_wire::{capped, marked, merged, port_of_venue_word, principal_json};
use crate::port_tick::Read;
use crate::port_trade_feed::format_price;
use crate::services::{escort, haul};
use crate::surface::retrieval;

/// What the host of a job knows of it for `actor`, beside what every row has.
struct Job {
    /// The word that the taking command names it by.
    word: String,
    /// Whether that command would take it. None for a person, who is asked and not taken.
    taken: Option<Result<(), String>>,
    /// What it is about.
    about: Value,
}

/// `services` with what their hosts know of them. The jobs that the reader can take come first, then
/// those that pay the most for a tonne, then those that pay the most.
fn ranked(hook: &HookReadContext<'_>, actor: ObjId, services: Vec<Service>) -> Vec<(Service, Job)> {
    let mut jobs: Vec<(Service, Job)> = services
        .into_iter()
        .filter_map(|service| {
            let job = job_of(hook, actor, &service)?;
            Some((service, job))
        })
        .collect();
    jobs.sort_by_key(|(service, job)| {
        let refused = matches!(job.taken, Some(Err(_)));
        let per_tonne = job.about["pay_per_tonne_minor"].as_i64().unwrap_or(0);
        (refused, Reverse(per_tonne), Reverse(service.pay))
    });
    jobs
}

/// Open jobs of any ports, for another feed: each a row of the board, with the port that has it on its
/// own.
pub(crate) fn open_jobs_json(
    hook: &HookReadContext<'_>,
    actor: ObjId,
    services: Vec<Service>,
) -> Value {
    let w = hook.world();
    let jobs = ranked(hook, actor, services);
    capped(jobs, MAX_SERVICES_SHOWN, |(service, job)| {
        let whose = port_of_venue_word(w, Some(service.venue.as_str()));
        merged(row_json(w, &service, job), whose)
    })
}

/// The board of `venue`: empty away from every market. It is ranked whole and then cut.
pub(super) fn build_board_json(
    hook: &HookReadContext<'_>,
    actor: ObjId,
    venue: Option<&MarketId>,
    kind: Option<ServiceKind>,
) -> Value {
    let w = hook.world();
    let services = venue.map_or_else(Vec::new, |venue| mush_market::services_at(w, venue, kind));
    let jobs = ranked(hook, actor, services);
    let dark = [
        (ServiceKind::Haul, haul::any_unreadable(w)),
        (ServiceKind::Escort, escort::any_unreadable(w)),
        (ServiceKind::Retrieval, retrieval::any_unreadable(w)),
    ]
    .into_iter()
    .any(|(of, dark)| dark && kind.is_none_or(|kind| kind == of));
    let more_posted = jobs.len() > MAX_SERVICES_SHOWN;
    let list = capped(jobs, MAX_SERVICES_SHOWN, |(service, job)| {
        row_json(w, &service, job)
    });
    let whose = port_of_venue_word(w, venue.map(MarketId::as_str));
    merged(
        marked(list, dark),
        merged(whose, json!({ "more_posted": more_posted })),
    )
}

fn row_json(w: &World, service: &Service, job: Job) -> Value {
    let price = |amount| format_price(w, service.instrument.as_ref(), amount);
    let side = match service.side {
        ServiceSide::Wanted => "wanted",
        ServiceSide::Offered => "offered",
    };
    let term = match service.term {
        ServiceTerm::FromAcceptance { ic_secs } => {
            json!({ "kind": "from_acceptance", "term_ic_secs": ic_secs })
        }
        ServiceTerm::By { ic_at } => json!({ "kind": "by", "deadline_ic": ic_at }),
        ServiceTerm::OnPerformance => json!({ "kind": "on_performance" }),
        ServiceTerm::Daily => json!({ "kind": "daily" }),
    };
    let row = json!({
        "kind": service.kind.word(),
        "job": job.word,
        "side": side,
        "poster": principal_json(w, &service.poster),
        "subject": service.subject.as_str(),
        "pay_minor": service.pay.minor(),
        "pay_text": price(service.pay),
        "is_negotiable": service.negotiable,
        "bond_minor": service.bond.map(mush_economy::Amount::minor),
        "bond_text": service.bond.map(price),
        "term": term,
        "for_operation": service.contract.and_then(|ContractId(id)| operation_of_job(w, id)),
        service.kind.word(): job.about,
    });
    merged(row, gate_json("take", job.taken))
}

/// The job behind `service`, from its host's own record. None when the record is not there.
fn job_of(hook: &HookReadContext<'_>, actor: ObjId, service: &Service) -> Option<Job> {
    let w = hook.world();
    let contract = || service.contract.map(|ContractId(id)| id);
    let poster = || match service.poster {
        PrincipalId::Object(who) => Some(who),
        PrincipalId::Organization(_) | PrincipalId::System(_) => None,
    };
    Some(match service.kind {
        ServiceKind::Haul => {
            let job = haul::haul_of(w, contract()?)?;
            Job {
                word: job.job(),
                taken: Some(haul::may_take(hook, actor, &job)),
                about: haul_json(w, &job),
            }
        }
        ServiceKind::Escort => {
            let job = escort::escort_of(w, contract()?)?;
            let (taken, with) = escort::may_take(w, actor, &job);
            let with: Vec<Value> = with
                .into_iter()
                .map(|(hull, taken)| {
                    let hull =
                        json!({ "hull_id": hull.to_string(), "hull_name": name_of(w, hull) });
                    merged(hull, gate_json("take", Some(taken)))
                })
                .collect();
            Job {
                word: job.job(),
                taken: Some(taken),
                about: merged(escort_json(w, &job), json!({ "with": with })),
            }
        }
        ServiceKind::Retrieval => {
            let order = retrieval::order_of_contract(w, contract()?)?;
            Job {
                word: order.job(),
                taken: Some(retrieval::may_take(w, actor, &order)),
                about: retrieval_json(w, &order),
            }
        }
        ServiceKind::Survey => {
            let offer = survey::offer_on_board(service)?;
            Job {
                word: offer.id.to_owned(),
                taken: Some(survey::plan(hook, actor, offer).map(|_| ())),
                about: survey_json(w, offer),
            }
        }
        ServiceKind::Passage => {
            let traveler = poster()?;
            let def = passenger::traveller(w, traveler)?;
            Job {
                word: traveler.to_string(),
                taken: Some(passenger::may_offer(hook, actor, traveler, Read::Current)),
                about: json!({
                    "traveler": person_json(w, traveler),
                    "to": port_of_venue_word(w, Some(&def.destination)),
                }),
            }
        }
        ServiceKind::Crew => {
            let who = poster()?;
            let listing = wages::listing_of(w, who)?;
            Job {
                word: who.to_string(),
                taken: None,
                about: json!({
                    "person": person_json(w, who),
                    "rank": wages::rank(listing.officer),
                    "duties": duties_json(&listing.duties),
                }),
            }
        }
    })
}
