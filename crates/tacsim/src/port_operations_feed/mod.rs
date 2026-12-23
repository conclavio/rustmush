//! **Structured port operations, prospecting license, rigs, mining claims,
//! surveyed salvage, active fields, player tickets and character notes feed** (`port.operations`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render prospecting license status, leased and owned terrain vehicles and live
//! surface telemetry, public block claims/tenure, strictly actor-scoped surveyed
//! salvage and salvage claims, active tactical fields the actor participates in,
//! actor-scoped support/job tickets and the actor's own notes without regex-scraping
//! `+license`, `+tv`, `+registry`, `+salvage`, `+field`, `+jobs`, or `+notes`.
//!
//! Privacy boundaries enforced unconditionally:
//! - `SiteRecord.units`, `SiteRecord.objects`, and `SiteRecord.promoted.by` are
//!   objective staff truth (Q-CF-28) and are NEVER projected here.
//! - `salvage.known_salvage` includes ONLY the actor's own surveyed `KnownSalvage`
//!   row; `salvage.custody` includes ONLY the hulls `+salvage` lists for the actor
//!   (`claim_roles`), and what that command does not print goes to the custodian.
//! - `claims` project ONLY public `BlockTenure` metadata (never pocket counts or
//!   ore reserves).
//! - `rigs` include ONLY the rigs the actor leases and those they hold the title of
//!   (`title_views_for`), never one that somebody else leased into their ship.
//! - `rigs[].telemetry` is the reader's own: a rig's record is keyed by the rig and
//!   outlives a lease, so it goes only to the live lease whose lessee, or crew
//!   working for them, wrote it. A title is asked the same. The run and the log go
//!   only while the excursion they were written on is open. The plan goes to the
//!   one who filed it, as `+tv` shows it, in the bay between trips too.
//! - `active_fields` include ONLY running fields where the actor leads a party now
//!   (as `+field` asks it), pilots a unit, or is crew aboard an admitted
//!   carrier. A captive, a passenger or a visitor aboard one gets nothing.
//! - `tickets` include ONLY those opened by or assigned to the actor, and so does the thread of the
//!   one that `ticket_id` names.
//! - `notes` are the actor's own as `mush_jobs::own_notes` gives them. A staff-only note is in no
//!   row, no total and no reason, except that staff who have one beside a note of the same name
//!   are told so, as `+note` tells them.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.operations`.

mod active_fields;
mod claims;
mod license;
mod notes;
mod open_fields;
mod rigs;
mod salvage;
mod tickets;

use std::cell::LazyCell;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, HookReadContext, ObjId, QueryHandler, World};
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::Value;

use self::active_fields::build_active_fields_json;
use self::claims::build_claims_json;
use self::license::build_license_json;
use self::notes::build_notes_json;
use self::open_fields::build_open_fields_json;
use self::rigs::build_rigs_json;
use self::salvage::build_salvage_json;
use self::tickets::build_tickets_json;
use crate::client_sync::decode_closed_params;
use crate::port::families::PortHandles;
use crate::port::readiness::report_ports;
use crate::port_feed_wire::{
    FeedFrame, NO_CAP, Sections, capped, disabled_frame, enabled_store, marked, panel_reply,
};
use crate::store::TacsimStore;
use crate::surface::site_record::{SiteKey, SiteRecord};

/// Pulled panel feed returning live operations state (prospecting license,
/// terrain vehicles, public mining claims, actor-scoped salvage/custody,
/// active fields, actor-scoped tickets and the actor's own notes).
pub const PORT_OPERATIONS_FEED: &str = "port.operations";

/// Schema version for `port.operations`.
pub const PORT_OPERATIONS_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
pub(crate) const SECTIONS: [&str; 8] = [
    "license",
    "rigs",
    "claims",
    "salvage",
    "open_fields",
    "active_fields",
    "tickets",
    "notes",
];

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortOperationsParams {
    #[serde(default)]
    site: Option<String>,
    #[serde(default)]
    own_claims_only: Option<bool>,
    #[serde(default)]
    include_lapsed_claims: Option<bool>,
    #[serde(default)]
    include_returned_leases: Option<bool>,
    #[serde(default)]
    include_closed_tickets: Option<bool>,
    #[serde(default)]
    ticket_id: Option<u64>,
    #[serde(default)]
    sections: Sections,
}

/// Register the `port.operations` pulled panel feed and query handler.
///
/// # Errors
///
/// [`ModError`] if the feed or query handler name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    drop(reg.panel_feed(PORT_OPERATIONS_FEED)?);
    reg.query_handler(PORT_OPERATIONS_FEED, Arc::new(PortOperationsQuery))?;
    Ok(())
}

struct PortOperationsQuery;

fn answer(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &Value,
) -> Result<OutputEvent, RichText> {
    const BAD_QUERY: &str = "Invalid port operations query.";
    let parsed: PortOperationsParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
    parsed.sections.check(&SECTIONS, BAD_QUERY)?;
    let data = build_port_operations_frame(ctx, w, actor, &parsed);
    panel_reply(
        PORT_OPERATIONS_FEED,
        params,
        data,
        "Port operations payload too large.",
    )
}

impl QueryHandler for PortOperationsQuery {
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

fn collect_site_entries(
    w: &World,
    store: &TacsimStore,
    site_filter: Option<&str>,
) -> Vec<CanonicalId> {
    let (_, ports) = report_ports(store, w);
    let mut out = Vec::new();
    for (entry, def) in ports {
        if def.site.is_none() {
            continue;
        }
        if let Some(filter) = site_filter
            && !entry.as_str().eq_ignore_ascii_case(filter)
        {
            continue;
        }
        out.push(entry);
    }
    out.sort();
    out
}

/// The records of the sites asked for.
struct SiteRecords<'a> {
    read: Vec<(&'a CanonicalId, &'a SiteRecord)>,
    /// Whether one of them does not read. Every list made from them is marked then: any may be
    /// missing rows, and nobody knows which.
    unreadable: bool,
}

impl<'a> SiteRecords<'a> {
    fn read(ctx: Option<&'a HookReadContext<'_>>, w: &'a World, sites: &'a [CanonicalId]) -> Self {
        let reads = ctx.zip(w.module_state::<PortHandles>());
        let mut records = Self {
            read: Vec::new(),
            unreadable: reads.is_none(),
        };
        let Some((hook, handles)) = reads else {
            return records;
        };
        for site in sites {
            match hook.action_state(&handles.families.sites, &SiteKey(site.clone())) {
                Ok(Some(rec)) => records.read.push((site, rec)),
                Ok(None) => {}
                Err(error) => {
                    tracing::warn!(site = site.as_str(), %error, "tacsim: a site record cannot be read");
                    records.unreadable = true;
                }
            }
        }
        records
    }

    /// The list of what `row` makes of each record.
    fn list(&self, row: impl Fn(&CanonicalId, &SiteRecord) -> Option<Value>) -> Value {
        let rows: Vec<Value> = self
            .read
            .iter()
            .filter_map(|(site, rec)| row(site, rec))
            .collect();
        marked(capped(rows, NO_CAP, |row| row), self.unreadable)
    }
}

/// Build the structured `port.operations` keyframe JSON for `actor`.
#[must_use]
fn build_port_operations_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &PortOperationsParams,
) -> Value {
    let Some(store) = enabled_store(w) else {
        return disabled_frame(PORT_OPERATIONS_FEED, PORT_OPERATIONS_SCHEMA_VERSION);
    };
    let mut frame = FeedFrame::open(
        w,
        actor,
        PORT_OPERATIONS_FEED,
        PORT_OPERATIONS_SCHEMA_VERSION,
        &params.sections,
    );
    let now_ic = w.world_ic_now().at;
    let sites = collect_site_entries(w, store, params.site.as_deref());

    frame.section("license", || build_license_json(w, store, actor, now_ic));
    frame.section("rigs", || {
        let returned = params.include_returned_leases.unwrap_or(false);
        build_rigs_json(ctx, w, store, actor, now_ic, returned)
    });
    frame.section("claims", || {
        let own_only = params.own_claims_only.unwrap_or(false);
        let lapsed = params.include_lapsed_claims.unwrap_or(false);
        build_claims_json(ctx, w, actor, now_ic, &sites, own_only, lapsed)
    });
    // Two sections are made from the site records, and a frame with both reads them once.
    let records = LazyCell::new(|| SiteRecords::read(ctx, w, &sites));
    frame.section("salvage", || {
        build_salvage_json(ctx, w, store, actor, &records, params.site.as_deref())
    });
    frame.section("open_fields", || build_open_fields_json(w, &records));
    frame.section("active_fields", || build_active_fields_json(ctx, w, actor));
    frame.section("tickets", || {
        let closed = params.include_closed_tickets.unwrap_or(false);
        build_tickets_json(w, actor, closed, params.ticket_id)
    });
    frame.section("notes", || build_notes_json(w, actor));
    frame.finish()
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::{Flags, ObjKind};
    use mush_org::PrincipalId;
    use mush_proto::PanelFrameKind;
    use serde_json::json;

    use crate::detachment::sortie::SortieHandles;
    use crate::field::FieldBook;
    use crate::port::tv::TvLeaseStatus;
    use crate::port_feed_wire::test_rig::{
        self, commit, handles_mut, name_faults, port_map_at_ceres, wired_world, yard_rig, yard_ship,
    };
    use crate::port_operations_feed::active_fields::tests::{field_of, operation_of};
    use crate::port_operations_feed::rigs::tests::{
        at_work, lease_of, planned, projection_out, rig_out, set_lease, set_rec,
    };
    use crate::surface::claims::{BlockKey, BlockTenure, PaperState};
    use crate::surface::excursion::RigKey;

    pub(crate) type TestResult = Result<(), Box<dyn std::error::Error>>;

    pub(crate) fn enabled_world() -> mush_testkit::TestWorld {
        let cfg = crate::config::TacsimConfig {
            enabled: true,
            ..Default::default()
        };
        mush_testkit::TestWorld::with_modules(vec![
            Box::new(mush_jobs::JobsModule::new()),
            Box::new(crate::TacsimRuleset::with_config(cfg)),
        ])
    }

    /// The feed as `actor`'s client pulls it.
    pub(crate) fn pull(
        tw: &mut mush_testkit::TestWorld,
        actor: ObjId,
        args: Value,
    ) -> Option<Value> {
        test_rig::pull(tw, actor, PORT_OPERATIONS_FEED, args)
    }

    /// **B-557**: the sample of what `port_operations.json` has no example of: a rig at work under
    /// a plan, a rig the reader owns, a block with a paper over it, and a field that is running.
    #[test]
    fn the_field_sample_matches_the_live_frame() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let now = tw.world().world_ic_now().at;
        let carrier = tw
            .world_mut()
            .create(ObjKind::Thing, "Salt Moth", ObjId(1), None)?;
        let tv = tw
            .world_mut()
            .create(ObjKind::Thing, "OWP-TV-01", ObjId(1), None)?;
        let place = tw
            .world_mut()
            .create(ObjKind::Thing, "Block C", ObjId(1), None)?;

        set_lease(
            &mut tw,
            lease_of(1, tv, carrier, alice, TvLeaseStatus::Active),
        );
        let out = planned(rig_out(tv, carrier, alice)?, carrier, alice)?;
        set_rec(&mut tw, projection_out(tv, alice, &out)?);
        let families = handles_mut(&mut tw)?.families.clone();
        commit(&mut tw, &families.excursions, &RigKey(tv), out)?;
        let own = PrincipalId::Object(alice);
        let ship = yard_ship(&mut tw, 1, "Brine Lark", own.clone())?;
        let owned = yard_rig(&mut tw, 2, "SYN-02", own)?;
        at_work(&mut tw, owned, ship, alice)?;

        let site = CanonicalId::new("occator_port")?;
        let mut tenure = BlockTenure::new(site.clone(), 'C', place);
        tenure.paper = Some(crate::surface::claims::BlockPaper {
            issuer: CanonicalId::new("pallas_syndicate")?,
            row: CanonicalId::new("occator_outer")?,
            contract: 9,
            state: PaperState::Suspended,
            suspended_ic: Some(now - 100),
        });
        commit(
            &mut tw,
            &families.claims,
            &BlockKey { site, letter: 'C' },
            tenure,
        )?;

        let operation = operation_of(alice, carrier, &[alice])?;
        let live = field_of(&operation, alice, carrier, vec![alice])?;
        let operations = tw
            .world()
            .module_state::<SortieHandles>()
            .ok_or("sortie handles")?
            .operations
            .clone();
        commit(&mut tw, &operations, &operation.id.clone(), operation)?;
        if let Some(book) = tw.world_mut().module_state_mut::<FieldBook>() {
            book.host_for_test(live);
        }
        let args = json!({ "sections": ["rigs", "claims", "active_fields"] });
        let frame = pull(&mut tw, alice, args).ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        check_eq!(frame["rigs"]["rows"][1]["standing"], json!("title"));
        crate::port_feed_wire::port_sample::hold_sample(
            "port_operations_field.json",
            &frame,
            &[
                "/rigs/rows/0/telemetry/plan",
                "/rigs/rows/0/telemetry/run",
                "/claims/rows/0/paper",
                "/active_fields/rows/0/party_units",
            ],
        )?;
        Ok(())
    }

    #[test]
    fn disabled_world_returns_enabled_false_schema_v1() -> TestResult {
        let mut tw = mush_testkit::TestWorld::new();
        let alice = tw.spawn_player("Alice");
        let w = &tw.engine().world;
        let handler = PortOperationsQuery;
        let Ok(OutputEvent::Panel { feed, kind, data }) = handler.query(w, alice, &json!({}))
        else {
            return crate::test_checks::failed("expected Panel output event");
        };
        check_eq!(feed.as_str(), PORT_OPERATIONS_FEED);
        check_eq!(kind, PanelFrameKind::Keyframe);
        check_eq!(data["schema"]["id"], json!(PORT_OPERATIONS_FEED));
        check_eq!(
            data["schema"]["version"],
            json!(PORT_OPERATIONS_SCHEMA_VERSION)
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
            .create(ObjKind::Thing, "Drill", ObjId(1), None)?;
        let going_player = tw.spawn_player("GoingPlayer");
        if let Some(obj) = tw.world_mut().get_mut(going_player) {
            obj.flags.insert(Flags::GOING);
        }
        let w = &tw.engine().world;
        let handler = PortOperationsQuery;

        check!(
            handler
                .query(w, alice, &json!({ "unknown_param": 1 }))
                .is_err()
        );
        check!(handler.query(w, thing, &json!({})).is_err());
        check!(handler.query(w, going_player, &json!({})).is_err());
        check!(handler.query(w, alice, &Value::Null).is_ok());
        check!(
            handler
                .query(
                    w,
                    alice,
                    &json!({
                        "site": "occator_port",
                        "own_claims_only": true,
                        "include_returned_leases": true,
                        "include_closed_tickets": true
                    })
                )
                .is_ok()
        );
        Ok(())
    }
}
