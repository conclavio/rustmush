//! **Structured port industry, works, yard & bay feed** (`port.industry`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render live works/yard facility capacity, recipe bills, active player work
//! orders, escrow shortfalls, and the bay state of their ship and rigs without
//! regex-scraping prose output from `+works`, `+yard`, or `+bay`.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.industry`.

mod bay;
mod facilities;
mod orders;
mod recipes;

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, HookReadContext, ObjId, QueryHandler, World};
use mush_economy::Amount;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use self::bay::build_bay_section;
use self::facilities::build_facility_json;
use self::orders::{build_orders_section, share_in_order};
use self::recipes::build_recipes_json;
use crate::client_sync::decode_closed_params;
use crate::port::board::money;
use crate::port::works::{
    self, DAY_SECS, DarkContract, Desk, Front, MAX_OPEN_CONTRACTS_PER_ACTOR, STORAGE_GRACE_SECS,
};
use crate::port_feed_wire::{
    FeedFrame, Reader, Sections, disabled_frame, enabled_store, object_id, panel_reply,
    port_of_entry,
};
use crate::store::TacsimStore;

/// Pulled panel feed returning live port works/yard facilities, actor orders,
/// escrow delivery shortfalls, and authorized hull bay repair state.
pub const PORT_INDUSTRY_FEED: &str = "port.industry";

/// Schema version for `port.industry`.
pub const PORT_INDUSTRY_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
pub(crate) const SECTIONS: [&str; 4] = ["facilities", "recipes", "orders", "bay"];

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortIndustryParams {
    #[serde(default)]
    include_closed: Option<bool>,
    #[serde(default)]
    include_every_organization: Option<bool>,
    /// The one hull whose bay block is asked for, as `+bay #<id>` names it.
    #[serde(default, deserialize_with = "object_id")]
    hull_id: Option<ObjId>,
    #[serde(default)]
    sections: Sections,
}

/// Register the `port.industry` pulled panel feed and query handler.
///
/// # Errors
///
/// [`ModError`] if the feed or query handler name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    drop(reg.panel_feed(PORT_INDUSTRY_FEED)?);
    reg.query_handler(PORT_INDUSTRY_FEED, Arc::new(PortIndustryQuery))?;
    Ok(())
}

struct PortIndustryQuery;

fn answer(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &Value,
) -> Result<OutputEvent, RichText> {
    const BAD_QUERY: &str = "Invalid port industry query.";
    let parsed: PortIndustryParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
    parsed.sections.check(&SECTIONS, BAD_QUERY)?;
    let reader = Reader::of(w, actor, parsed.include_every_organization, BAD_QUERY)?;
    let data = build_port_industry_frame(ctx, w, reader, &parsed);
    panel_reply(
        PORT_INDUSTRY_FEED,
        params,
        data,
        "Port industry payload too large.",
    )
}

impl QueryHandler for PortIndustryQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        answer(None, w, actor, params)
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        params: &Value,
    ) -> Result<OutputEvent, RichText> {
        answer(Some(context), context.world(), actor, params)
    }
}

fn good_label(store: &TacsimStore, good: &CanonicalId) -> String {
    store
        .goods()
        .and_then(|g| g.good(good))
        .map_or_else(|| good.as_str().to_owned(), |row| row.label.clone())
}

fn money_opt(w: &World, minor: Option<u64>) -> (Option<i64>, Option<String>) {
    let Some(m) = minor.and_then(|v| i64::try_from(v).ok()) else {
        return (None, None);
    };
    (Some(m), Some(money(w, Amount::from_minor(m))))
}

/// Where the reader stands at a port: its two desks, or why there is none.
struct Desks {
    works: Result<Desk, String>,
    yard: Result<Desk, String>,
}

impl Desks {
    const fn of(&self, front: Front) -> &Result<Desk, String> {
        match front {
            Front::Works => &self.works,
            Front::Yard => &self.yard,
        }
    }

    /// What `row` says of each desk that is here, under the desk's name.
    fn each(&self, row: impl Fn(Front, &Desk) -> Value) -> Value {
        let at = |front| self.of(front).as_ref().ok().map(|desk| row(front, desk));
        json!({ "works": at(Front::Works), "yard": at(Front::Yard) })
    }
}

/// Build the structured `port.industry` keyframe JSON for `actor`.
#[must_use]
fn build_port_industry_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    reader: Reader,
    params: &PortIndustryParams,
) -> Value {
    let actor = reader.actor;
    let Some(store) = enabled_store(w) else {
        return disabled_frame(PORT_INDUSTRY_FEED, PORT_INDUSTRY_SCHEMA_VERSION);
    };
    let mut frame = FeedFrame::open(
        w,
        actor,
        PORT_INDUSTRY_FEED,
        PORT_INDUSTRY_SCHEMA_VERSION,
        &params.sections,
    );
    let venue = frame.venue.clone();

    let desks = Desks {
        works: works::here(w, actor, Front::Works),
        yard: works::here(w, actor, Front::Yard),
    };
    let entry = [&desks.works, &desks.yard]
        .into_iter()
        .flatten()
        .map(|(entry, _)| entry.clone())
        .next();
    if entry.is_some() {
        frame.stand_at(port_of_entry(w, entry.as_ref()));
    }

    frame.put(
        "storage_grace_ic_days",
        json!(STORAGE_GRACE_SECS / DAY_SECS),
    );
    frame.put("max_open_contracts", json!(MAX_OPEN_CONTRACTS_PER_ACTOR));
    // An order whose own contract does not read has no row. It counts as an open one until it says
    // that it closed, and as the reader's own until it says who booked it.
    let dark: Vec<&DarkContract> = store
        .works
        .dark()
        .map(|(_, body)| body)
        .filter(|body| {
            share_in_order(w, reader, body.requester, body.beneficiary.as_ref()).is_some()
        })
        .collect();
    let own_dark = dark
        .iter()
        .any(|body| !body.closed && body.requester.is_none_or(|who| who == actor));
    frame.put(
        "open_contract_count",
        json!((!own_dark).then(|| works::open_orders_of(w, actor))),
    );

    frame.section("facilities", || {
        desks.each(|front, desk| build_facility_json(ctx, w, actor, front, desk))
    });
    frame.section("recipes", || {
        desks.each(|front, desk| build_recipes_json(w, store, front, desk))
    });
    frame.section("orders", || {
        let include_closed = params.include_closed.unwrap_or(false);
        build_orders_section(ctx, w, store, reader, &desks, &dark, include_closed)
    });
    frame.section("bay", || {
        let (venue, entry) = (venue.as_ref(), entry.as_ref());
        build_bay_section(ctx, w, store, reader, venue, entry, params.hull_id)
    });
    frame.finish()
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::{Flags, ObjKind};
    use mush_proto::PanelFrameKind;
    use mush_tactics::unit::SectionId;

    use crate::port::bay_work::{
        Bale, BayHull, BayHullState, BayJob, BayOrder, FacilityClass, OrderStatus, QuotedJob, Right,
    };
    use crate::port::works::WorksState;
    use crate::port_feed_wire::test_rig::name_faults;
    use crate::port_industry_feed::orders::tests::sample_contract;

    pub(crate) type TestResult = Result<(), Box<dyn std::error::Error>>;

    pub(crate) fn enabled_world() -> mush_testkit::TestWorld {
        let cfg = crate::config::TacsimConfig {
            enabled: true,
            ..Default::default()
        };
        mush_testkit::TestWorld::with_modules(vec![Box::new(crate::TacsimRuleset::with_config(
            cfg,
        ))])
    }

    #[test]
    fn disabled_or_unwired_world_returns_enabled_false_schema_v1() -> TestResult {
        let mut tw = mush_testkit::TestWorld::new();
        let alice = tw.spawn_player("Alice");
        let w = &tw.engine().world;
        let handler = PortIndustryQuery;
        let Ok(OutputEvent::Panel { feed, kind, data }) = handler.query(w, alice, &json!({}))
        else {
            return crate::test_checks::failed("expected Panel output event");
        };
        check_eq!(feed.as_str(), PORT_INDUSTRY_FEED);
        check_eq!(kind, PanelFrameKind::Keyframe);
        check_eq!(data["schema"]["id"], json!(PORT_INDUSTRY_FEED));
        check_eq!(
            data["schema"]["version"],
            json!(PORT_INDUSTRY_SCHEMA_VERSION)
        );
        check_eq!(data["enabled"], json!(false));
        Ok(())
    }

    #[test]
    fn rejects_unknown_params_and_non_player_actors() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let thing = tw
            .world_mut()
            .create(ObjKind::Thing, "Crate", ObjId(1), None)?;
        let going_player = tw.spawn_player("GoingPlayer");
        if let Some(obj) = tw.world_mut().get_mut(going_player) {
            obj.flags.insert(Flags::GOING);
        }
        let w = &tw.engine().world;
        let handler = PortIndustryQuery;

        check!(
            handler
                .query(w, alice, &json!({ "unexpected_field": true }))
                .is_err()
        );
        check!(handler.query(w, thing, &json!({})).is_err());
        check!(handler.query(w, going_player, &json!({})).is_err());
        check!(handler.query(w, alice, &Value::Null).is_ok());
        Ok(())
    }

    #[test]
    fn storage_grace_countdown_and_delivered_phase_project_accurately() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let room = tw
            .world()
            .get(alice)
            .and_then(|o| o.location)
            .unwrap_or(ObjId(0));

        let mut delivered = sample_contract(301, alice, room, None)?;
        delivered.delivered_ic = Some(1_000);
        delivered.storage_days = 1;

        let mut bay_rec = BayHull::new(ObjId(777));
        bay_rec.bale = Some(Bale {
            alloys_kg: 450,
            fittings_kg: 220,
        });
        bay_rec.order = Some(BayOrder {
            seq: 1,
            requester: alice,
            right: Right::Title,
            facility: room,
            class: FacilityClass::Workshop,
            jobs: vec![QuotedJob {
                job: BayJob::Armor {
                    section: SectionId::new("bow")?,
                },
                cost_minor: 2_500,
                secs: 3_600,
                points: 10,
                part_minor: 0,
            }],
            fee_minor: 2_500,
            contract: None,
            munitions_vault: None,
            part_vault: None,
            goods: Vec::new(),
            store_goods: Vec::new(),
            store_vault: None,
            draw_act: None,
            bale_after: None,
            unit_revision: 1,
            started_ic: 100,
            due_ic: 3_700,
            status: OrderStatus::Open,
            closed_ic: None,
            note: None,
            paused: None,
            fee_terms: None,
        });

        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store
                .works
                .insert(301, WorksState::Present(Box::new(delivered)));
            store
                .bay_hulls
                .insert(ObjId(777), BayHullState::Present(bay_rec));
        }

        let w = &tw.engine().world;
        let reader = Reader::of(w, alice, None, "no").map_err(|_| "a reader")?;
        let params = PortIndustryParams {
            sections: Sections::default().or_all(&SECTIONS),
            ..Default::default()
        };
        let data = build_port_industry_frame(None, w, reader, &params);
        check_eq!(data["storage_grace_ic_days"], json!(28));
        let Some(orders) = data["orders"]["rows"].as_array() else {
            return crate::test_checks::failed("missing orders");
        };
        check_eq!(orders.len(), 1);
        check_eq!(
            orders.first().map(|v| &v["phase"]),
            Some(&json!("delivered"))
        );
        check_eq!(
            orders.first().map(|v| &v["storage_charged_ic_days"]),
            Some(&json!(1))
        );
        let grace = orders
            .first()
            .and_then(|v| v["storage_grace_remaining_ic_secs"].as_i64())
            .unwrap_or(-1);
        check!(grace > 0);
        // The 28 days, and the one that is charged when it is over.
        check_eq!(
            orders.first().map(|v| &v["first_storage_charge_ic"]),
            Some(&json!(1_000 + 29 * DAY_SECS))
        );
        check_eq!(name_faults(&data), Vec::<String>::new());
        Ok(())
    }
}
