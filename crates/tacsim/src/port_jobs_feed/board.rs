//! The `board` section of `port.jobs`: the open jobs of one port, as `+market/jobs` prints them.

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
    /// The place, ship, good or person that it names, for the order of jobs with the same time. Empty
    /// for an escort of nobody yet.
    name: String,
}

/// `services` with what their hosts know of them, in the order of [`BoardKey`].
fn ranked(hook: &HookReadContext<'_>, actor: ObjId, services: Vec<Service>) -> Vec<(Service, Job)> {
    let now_ic = hook.world().world_ic_now().at;
    let jobs = services
        .into_iter()
        .filter_map(|service| {
            let job = job_of(hook, actor, &service)?;
            Some((service, job))
        })
        .collect();
    in_order(jobs, now_ic)
}

fn in_order(mut jobs: Vec<(Service, Job)>, now_ic: i64) -> Vec<(Service, Job)> {
    jobs.sort_by_cached_key(|(service, job)| BoardKey::of(service, job, now_ic));
    jobs
}

/// **The order of a board**, by its fields from the top: never by what a job pays.
#[derive(Debug, PartialEq, Eq, PartialOrd, Ord)]
struct BoardKey {
    /// What the reader can take is first. A person, whom nobody judges, is there too.
    refused: bool,
    /// A job without a time comes after those that have one.
    has_no_time: bool,
    /// How long it is until the job must be done, IC seconds, when it is taken now.
    left_ic_secs: i64,
    kind: &'static str,
    name: String,
    /// The number of its contract, and the word of a job that has none.
    id: (Option<u64>, String),
}

impl BoardKey {
    fn of(service: &Service, job: &Job, now_ic: i64) -> Self {
        let left = match service.term {
            ServiceTerm::FromAcceptance { ic_secs } => Some(ic_secs),
            ServiceTerm::By { ic_at } => Some(ic_at.saturating_sub(now_ic)),
            ServiceTerm::OnPerformance | ServiceTerm::Daily => None,
        };
        Self {
            refused: matches!(job.taken, Some(Err(_))),
            has_no_time: left.is_none(),
            left_ic_secs: left.unwrap_or(0),
            kind: service.kind.word(),
            name: job.name.to_lowercase(),
            id: (service.contract.map(|ContractId(id)| id), job.word.clone()),
        }
    }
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

/// The board of `venue`: empty away from every market. It is sorted whole and then cut.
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
                name: haul::label(w, &job.good),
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
                name: if job.protected == escort::UNBOUND {
                    String::new()
                } else {
                    name_of(w, job.protected)
                },
            }
        }
        ServiceKind::Retrieval => {
            let order = retrieval::order_of_contract(w, contract()?)?;
            Job {
                word: order.job(),
                taken: Some(retrieval::may_take(w, actor, order)),
                about: retrieval_json(w, order),
                name: name_of(w, order.hull),
            }
        }
        ServiceKind::Survey => {
            let offer = survey::offer_on_board(service)?;
            Job {
                word: offer.id.to_owned(),
                taken: Some(survey::plan(hook, actor, offer).map(|_| ())),
                about: survey_json(w, offer),
                name: offer.site_name.to_owned(),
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
                name: name_of(w, traveler),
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
                name: name_of(w, who),
            }
        }
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_economy::Amount;

    const DAY: i64 = 86_400;
    const NOW: i64 = 1_000 * DAY;

    fn key(
        kind: ServiceKind,
        taken: Option<bool>,
        term: ServiceTerm,
        name: &str,
        id: u64,
    ) -> BoardKey {
        paid(kind, taken, term, name, id, 1)
    }

    fn paid(
        kind: ServiceKind,
        taken: Option<bool>,
        term: ServiceTerm,
        name: &str,
        id: u64,
        pay: i64,
    ) -> BoardKey {
        let (service, job) = posted(kind, taken, term, name, id, pay);
        BoardKey::of(&service, &job, NOW)
    }

    fn posted(
        kind: ServiceKind,
        taken: Option<bool>,
        term: ServiceTerm,
        name: &str,
        id: u64,
        pay: i64,
    ) -> (Service, Job) {
        let service = Service {
            kind,
            side: ServiceSide::Wanted,
            venue: MarketId::new("ceres").expect("a market"),
            poster: PrincipalId::Object(ObjId(5)),
            poster_name: "Shipper".into(),
            subject: "a job".into(),
            pay: Amount::from_minor(pay),
            instrument: None,
            negotiable: false,
            bond: None,
            term,
            contract: Some(ContractId(id)),
            take: "+take".into(),
        };
        let job = Job {
            word: id.to_string(),
            taken: taken.map(|yes| yes.then_some(()).ok_or_else(|| "No.".to_owned())),
            about: Value::Null,
            name: name.to_owned(),
        };
        (service, job)
    }

    /// The cut of a full board takes the jobs with the most time, and not those that pay little.
    #[test]
    fn a_low_paid_job_with_little_time_stays_on_a_full_board() {
        let days = |days: i64| ServiceTerm::FromAcceptance {
            ic_secs: days * DAY,
        };
        let haul = |id, term, pay| posted(ServiceKind::Haul, Some(true), term, "Ice", id, pay);
        let mut jobs: Vec<_> = (1..=40).map(|id| haul(id, days(28), 1_000_000)).collect();
        jobs.push(haul(99, days(2), 1));
        let shown: Vec<String> = in_order(jobs, NOW)
            .into_iter()
            .take(MAX_SERVICES_SHOWN)
            .map(|(_, job)| job.word)
            .collect();
        assert_eq!(shown[0], "99");
        assert_eq!(shown.len(), MAX_SERVICES_SHOWN);
        assert_eq!(shown[31], "31", "the same time and name go by number");
    }

    /// Each of these stands above the next: what can be taken, a person among it, then what is
    /// refused, and in each part the shortest time, then no time at all, then the names.
    #[test]
    fn a_board_goes_by_what_can_be_taken_then_time_then_name() {
        use ServiceKind::{Crew, Escort, Haul, Passage, Retrieval, Survey};
        let days = |days: i64| ServiceTerm::FromAcceptance {
            ic_secs: days * DAY,
        };
        let by = |days: i64| ServiceTerm::By {
            ic_at: NOW + days * DAY,
        };
        let (yes, no) = (Some(true), Some(false));
        let order = [
            key(Survey, yes, by(-1), "Ahuna Flank", 90),
            key(Haul, yes, by(2), "Water", 80),
            key(Retrieval, yes, days(3), "Wren", 70),
            key(Escort, yes, days(28), "", 65),
            key(Escort, yes, days(28), "Wren", 60),
            key(Haul, yes, days(28), "Alloy", 50),
            key(Haul, yes, days(28), "metals", 9),
            key(Haul, yes, days(28), "Metals", 10),
            key(Haul, yes, days(28), "Water", 1),
            key(Crew, None, ServiceTerm::Daily, "Hand", 40),
            key(Passage, yes, ServiceTerm::OnPerformance, "Ada", 30),
            key(Survey, no, by(1), "Ahuna Flank", 3),
            key(Haul, no, days(28), "Alloy", 2),
            key(Passage, no, ServiceTerm::OnPerformance, "Ada", 1),
        ];
        for pair in order.windows(2) {
            assert!(pair[0] < pair[1], "{pair:?}");
        }
    }

    /// What a job pays has no say in the order.
    #[test]
    fn a_board_does_not_go_by_pay() {
        let of = |pay| {
            paid(
                ServiceKind::Haul,
                Some(true),
                ServiceTerm::Daily,
                "Ice",
                1,
                pay,
            )
        };
        assert_eq!(of(1), of(1_000_000));
    }
}
