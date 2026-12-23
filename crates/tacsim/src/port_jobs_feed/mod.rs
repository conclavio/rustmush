//! **Structured port jobs feed** (`port.jobs`, doc 53c unit CL.24): a port's job board, and the
//! reader's own hauls, escorts, surveys and retrievals.
//!
//! It is asked for and never pushed, by the rules in `docs/interface/08-panel-feeds.md`.
//!
//! **What a player reads here is never more than the commands tell them.** The board is the one that
//! `+market/jobs` prints, and [`mush_market::board_to_read`] says whose. `work` has the jobs of the
//! reader's own lists: `+haul`, `+escort` and `+survey`, and the retrievals that they or their
//! organization posted or took. Each `can_*` is the answer of the check that the command itself makes.
//!
//! Its name does not end in any auto-subscribed suffix, so a client gets it only when it asks.

mod board;
mod kinds;
mod work;

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{Ctx, HookReadContext, ObjId, PanelSectionHandle, QueryHandler, World};
use mush_economy::{EconomicEvent, EconomyObserver, EconomyStore};
use mush_market::{MarketId, ServiceKind};
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use self::board::build_board_json;
use self::work::build_work_json;
use crate::client_sync::decode_closed_params;
use crate::port_feed_wire::{FeedFrame, Sections, disabled_frame, enabled_store, panel_reply};

/// Pulled panel feed returning a port's job board and the reader's own jobs.
pub const PORT_JOBS_FEED: &str = "port.jobs";

/// Schema version for `port.jobs`.
pub const PORT_JOBS_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
pub(crate) const SECTIONS: [&str; 2] = ["board", "work"];

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortJobsParams {
    /// Whose board, by the word that `+market/jobs market=` takes.
    #[serde(default)]
    venue: Option<String>,
    /// Only the jobs of this kind, by the word that `+market/jobs` takes.
    #[serde(default)]
    kind: Option<String>,
    #[serde(default)]
    sections: Sections,
}

/// The section that `panel.changed` counts. The board has no hint: it is asked for when it opens.
#[derive(Clone)]
struct Counted {
    work: PanelSectionHandle,
}

/// Register the `port.jobs` pulled panel feed, its query handler and its counted section.
///
/// # Errors
///
/// [`ModError`] if a name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let counted = Counted {
        work: reg.panel_section("port.jobs/work")?,
    };
    reg.state(counted);
    work::register(reg);
    drop(reg.panel_feed(PORT_JOBS_FEED)?);
    reg.query_handler(PORT_JOBS_FEED, Arc::new(PortJobsQuery))?;
    Ok(())
}

/// A job of `readers`' own is not what it was: count it for each of them.
pub(crate) fn work_changed(w: &mut World, readers: impl IntoIterator<Item = ObjId>) {
    let Some(counted) = w.module_state::<Counted>().cloned() else {
        return;
    };
    for reader in readers {
        counted.work.mark(w, reader);
    }
}

/// **What the economy settles on its own, told to whom it concerns**: the pilot of a survey, when its
/// contract is funded, paid or refunded. The record of the job does not change then.
#[derive(Debug)]
pub(crate) struct JobEconomyObserver;

impl EconomyObserver for JobEconomyObserver {
    fn on_economic_event(&self, ctx: &mut Ctx<'_>, event: &EconomicEvent) {
        let EconomicEvent::ContractChanged { id, .. } = event else {
            return;
        };
        let economy = ctx.w.module_state::<EconomyStore>();
        let contract = economy.and_then(|economy| economy.snapshot().contract(*id));
        let pilot = contract.and_then(work::survey_pilot);
        work_changed(ctx.w, pilot);
    }
}

struct PortJobsQuery;

impl QueryHandler for PortJobsQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        let context = HookReadContext::without_typed_state(w, crate::NS);
        self.query_with_context(&context, actor, params)
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        params: &Value,
    ) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid port jobs query.";
        let bad = || RichText::plain(BAD_QUERY);
        let parsed: PortJobsParams =
            decode_closed_params(context.world(), actor, params, BAD_QUERY)?;
        parsed.sections.check(&SECTIONS, BAD_QUERY)?;
        let venue = match &parsed.venue {
            Some(word) => Some(MarketId::new(word).ok_or_else(bad)?),
            None => None,
        };
        let kind = match &parsed.kind {
            Some(word) => Some(ServiceKind::parse(word).ok_or_else(bad)?),
            None => None,
        };
        let data = build_port_jobs_frame(context, actor, venue, kind, &parsed.sections);
        panel_reply(PORT_JOBS_FEED, params, data, "Port jobs payload too large.")
    }
}

fn build_port_jobs_frame(
    hook: &HookReadContext<'_>,
    actor: ObjId,
    venue: Option<MarketId>,
    kind: Option<ServiceKind>,
    sections: &Sections,
) -> Value {
    let w = hook.world();
    if enabled_store(w).is_none() {
        return disabled_frame(PORT_JOBS_FEED, PORT_JOBS_SCHEMA_VERSION);
    }
    let mut frame = FeedFrame::open(w, actor, PORT_JOBS_FEED, PORT_JOBS_SCHEMA_VERSION, sections);
    let venue = mush_market::board_to_read(venue, frame.venue.clone());
    frame.section("board", || {
        build_board_json(hook, actor, venue.as_ref(), kind)
    });
    frame.section("work", || build_work_json(hook, actor));
    frame.finish()
}

/// `can_<act>` and `<act>_blocked_text`, from the answer of the act's own check. Both are null for an
/// act that there is no command for.
fn gate_json<E: std::fmt::Display>(act: &str, answer: Option<Result<(), E>>) -> Value {
    let blocked = match &answer {
        Some(Err(refusal)) => Some(refusal.to_string()),
        Some(Ok(())) | None => None,
    };
    json!({
        format!("can_{act}"): answer.map(|answer| answer.is_ok()),
        format!("{act}_blocked_text"): blocked,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port::owned::Held;
    use crate::port_feed_wire::test_rig::{ask, wired_world};
    use crate::store::TacsimStore;
    use crate::surface::retrieval::RetrievalSlot;

    /// A word that names no market or no kind of job is refused as an unknown parameter is, so that a
    /// client does not take the answer for an empty board.
    #[test]
    fn a_board_is_asked_for_by_words_that_there_are() {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        for (args, answers) in [
            (json!({ "venue": "ceres", "kind": "haul" }), true),
            (json!({ "kind": "piracy" }), false),
            (json!({ "venue": "Not a market" }), false),
            (json!({ "port": "ceres_port" }), false),
        ] {
            let frame = ask(&mut tw, alice, PORT_JOBS_FEED, args.clone());
            assert_eq!(frame.is_some(), answers, "{args}");
        }
    }

    /// Nobody knows whose a job is that does not read, so everybody's list says that it is missing. The
    /// board of another kind of job is whole.
    #[test]
    fn a_job_that_does_not_read_marks_the_lists_that_it_can_be_in() {
        for dark in ["none", "haul", "escort", "retrieval"] {
            let mut tw = wired_world();
            let alice = tw.spawn_player("Alice");
            let store = tw.world_mut().module_state_mut::<TacsimStore>();
            let store = store.expect("the store");
            match dark {
                "haul" => drop(store.services.hauls.insert(7, Held::Unreadable)),
                "escort" => drop(store.services.escorts.insert(7, Held::Unreadable)),
                "retrieval" => drop(store.retrievals.insert(alice, RetrievalSlot::Unreadable)),
                _ => {}
            }
            let mut is_marked = |section: &str, kind: Option<&str>| {
                let mut asked = json!({ "sections": [section], "venue": "ceres" });
                if let Some(kind) = kind {
                    asked["kind"] = json!(kind);
                }
                let frame = ask(&mut tw, alice, PORT_JOBS_FEED, asked).expect("an answer");
                let list = &frame[section];
                assert_eq!(list["record_unreadable"], list["total"].is_null(), "{list}");
                list["total"].is_null()
            };
            for section in ["board", "work"] {
                assert_eq!(
                    is_marked(section, None),
                    dark != "none",
                    "{section}, {dark}"
                );
            }
            for kind in ["haul", "escort", "retrieval", "survey"] {
                assert_eq!(
                    is_marked("board", Some(kind)),
                    kind == dark,
                    "{kind}, {dark}"
                );
            }
        }
    }
}
