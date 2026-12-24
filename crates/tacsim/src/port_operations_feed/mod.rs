//! **Structured port operations, prospecting license, rigs, billets, mining claims,
//! surveyed salvage, restored hulls for sale, open and active fields, player tickets and character
//! notes feed** (`port.operations`).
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
//!   (`claim_roles`), and what that command does not print goes to the custodian. Whether the reader
//!   may file or contest a claim goes to the reader alone, by the command's own check.
//! - `used_hulls` is what `+salvage/forsale` lists for anybody.
//! - `open_fields` go to everybody who asks (Q-53-32), with neither who opened one nor when.
//! - `claims` project ONLY public `BlockTenure` metadata (never pocket counts or
//!   ore reserves).
//! - `rigs` include ONLY the rigs the actor leases and those they hold the title of
//!   (`title_views_for`), never one that somebody else leased into their ship.
//! - `rigs[].telemetry` is the reader's own: a rig's record is keyed by the rig and
//!   outlives a lease, so it goes only to the live lease whose lessee, or crew
//!   working for them, wrote it. A title is asked the same. The run and the log go
//!   only while the excursion they were written on is open. The plan goes to the
//!   one who filed it, as `+tv` shows it, in the bay between trips too.
//! - `rigs.bay` is the bay that `+tv` reads for the reader. Another's rig in it has its mark and
//!   its slot there, and no more.
//! - `stations` include ONLY the reader's own billets, and the seat of the crew member they direct.
//! - What a claim is worth and may be contested by is what `+registry` prints of it. Whether the
//!   reader may renew, release or contest it goes to the reader alone, by the command's own check.
//! - `active_fields` include ONLY running fields where the actor leads a party now
//!   (as `+field` asks it), pilots a unit, or is crew aboard an admitted
//!   carrier. A captive, a passenger or a visitor aboard one gets nothing. The letters of the other
//!   parties, and the marks on them, go to the leader who may mark them: never one side's to the other
//!   (Q-CF-7). A void is offered to the one leader who may take it.
//! - **A hint is a fact too.** A reader is told of a change of their own rows, and never that somebody
//!   else's part of the same record changed.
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
mod end_user;
mod license;
mod notes;
mod open_fields;
mod rigs;
mod salvage;
mod site_changes;
mod stations;
mod tickets;
mod used_hulls;

use std::cell::LazyCell;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar, WorldEvent, WorldEventKind, WorldObserver};
use mush_core::{
    CanonicalId, Ctx, HookReadContext, ObjId, PanelSectionHandle, QueryHandler, World,
};
use mush_economy::Amount;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use self::active_fields::build_active_fields_json;
pub(crate) use self::active_fields::{field_written, void_changed};
use self::claims::build_claims_json;
use self::end_user::build_end_user_json;
use self::license::build_license_json;
use self::notes::build_notes_json;
use self::open_fields::build_open_fields_json;
use self::rigs::build_rigs_json;
use self::salvage::build_salvage_json;
pub(crate) use self::site_changes::{loaded, space_saved};
use self::stations::build_stations_json;
use self::tickets::build_tickets_json;
use self::used_hulls::build_used_hulls_json;
use crate::client_sync::decode_closed_params;
use crate::port::board::money;
use crate::port::families::PortHandles;
use crate::port::readiness::report_ports;
use crate::port::tv::TvLease;
use crate::port_feed_wire::{
    FeedFrame, NO_CAP, Sections, capped, disabled_frame, enabled_store, marked, panel_reply,
};
use crate::store::TacsimStore;
use crate::surface::claims::BlockKey;
use crate::surface::site_record::{SiteKey, SiteRecord};

/// Pulled panel feed returning live operations state (prospecting license,
/// terrain vehicles, public mining claims, actor-scoped salvage/custody, hulls for sale,
/// open and active fields, actor-scoped tickets and the actor's own notes).
pub const PORT_OPERATIONS_FEED: &str = "port.operations";

/// Schema version for `port.operations`.
pub const PORT_OPERATIONS_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
pub(crate) const SECTIONS: [&str; 11] = [
    "license",
    "end_user",
    "rigs",
    "stations",
    "claims",
    "salvage",
    "used_hulls",
    "open_fields",
    "active_fields",
    "tickets",
    "notes",
];

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortOperationsParams {
    /// By its name, its location or its entry, as `+registry` takes it.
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
    let counted = Counted {
        license: reg.panel_section("port.operations/license")?,
        rigs: reg.panel_section("port.operations/rigs")?,
        claims: reg.panel_section("port.operations/claims")?,
        salvage: reg.panel_section("port.operations/salvage")?,
        open_fields: reg.panel_section("port.operations/open_fields")?,
        active_fields: reg.panel_section("port.operations/active_fields")?,
    };
    reg.state(counted);
    reg.state(site_changes::SitesTold::default());
    reg.state(active_fields::FieldsTold::default());
    reg.subscribe(WorldEventKind::ActionStateChanged, Arc::new(TenureChanged));
    reg.subscribe(
        WorldEventKind::ActionStateChanged,
        Arc::new(site_changes::SiteChanged),
    );
    drop(reg.panel_feed(PORT_OPERATIONS_FEED)?);
    reg.query_handler(PORT_OPERATIONS_FEED, Arc::new(PortOperationsQuery))?;
    Ok(())
}

/// The sections that `panel.changed` counts here. `stations` has no hint: most of its changes are the
/// reader's own act, and nothing tells of a seat that a captain or staff gives or takes away. Neither has
/// `used_hulls`, which is public and slow, nor `tickets`, where a reply of staff comes with a notice.
#[derive(Clone)]
struct Counted {
    license: PanelSectionHandle,
    rigs: PanelSectionHandle,
    claims: PanelSectionHandle,
    salvage: PanelSectionHandle,
    open_fields: PanelSectionHandle,
    active_fields: PanelSectionHandle,
}

impl Counted {
    /// Count a change of one section for each of `readers`.
    fn mark(
        w: &mut World,
        section: fn(&Counted) -> &PanelSectionHandle,
        readers: impl IntoIterator<Item = ObjId>,
    ) {
        let Some(counted) = w.module_state::<Counted>().cloned() else {
            return;
        };
        for reader in readers {
            section(&counted).mark(w, reader);
        }
    }
}

/// The license of `holder` was written: bought, or renewed.
pub(crate) fn license_changed(w: &mut World, holder: ObjId) {
    Counted::mark(w, |counted| &counted.license, [holder]);
}

/// What `tv` is doing was written, or its posture. Told to those who have a row for it. Their claims
/// change with it: where it stands and what it has read and mined decide what they may stake or renew.
pub(crate) fn rig_changed(w: &mut World, tv: ObjId) {
    let readers = rigs::readers_of_rig(w, tv);
    Counted::mark(w, |counted| &counted.claims, readers.iter().copied());
    Counted::mark(w, |counted| &counted.rigs, readers);
}

/// `lease` was written: signed, paid, forfeit or over. Told to its lessee, who can stake from the rig
/// while it runs, and to those who read the slots of the ship that it is in.
pub(crate) fn lease_changed(w: &mut World, lease: &TvLease) {
    let mut readers = rigs::readers_of_bay(w, lease.hull);
    readers.insert(lease.pilot);
    Counted::mark(w, |counted| &counted.claims, [lease.pilot]);
    Counted::mark(w, |counted| &counted.rigs, readers);
}

/// The Registry took the fee of `holder`'s claim. Until then they can neither renew nor release it.
pub(crate) fn claim_recorded(w: &mut World, holder: ObjId) {
    Counted::mark(w, |counted| &counted.claims, [holder]);
}

/// **A block's tenure was written**: staked, renewed, released, contested, lapsed. Told to its holder,
/// and to the one who lost it by a contest. The rows of the others change too, but the Registry's list
/// is public and slow, so they ask for it when they open it.
struct TenureChanged;

impl WorldObserver for TenureChanged {
    fn on_event(&self, ctx: &mut Ctx<'_>, event: &WorldEvent) {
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
        let tenures = &handles.families.claims;
        if owner != tenures.owner() || family != tenures.descriptor().id() {
            return;
        }
        let holders: Vec<_> = keys
            .iter()
            .filter_map(|key| ctx.action_state(tenures, &BlockKey::parse(key)?).ok()?)
            .filter_map(|tenure| tenure.claim.clone())
            .collect();
        let readers: Vec<ObjId> = ctx
            .w
            .connected()
            .filter(|reader| {
                holders
                    .iter()
                    .any(|claim| claims::reads_as_own(ctx.w, *reader, claim))
            })
            .collect();
        Counted::mark(ctx.w, |counted| &counted.claims, readers);
    }
}

/// `can_<act>` and `<act>_blocked_text`, from the answer of the act's own check. Both are null for an
/// act that is not the reader's to do on this row.
fn gate_json(act: &str, answer: Option<Result<(), String>>) -> Value {
    json!({
        format!("can_{act}"): answer.as_ref().map(Result::is_ok),
        format!("{act}_blocked_text"): answer.and_then(Result::err),
    })
}

/// `<what>_minor`, and `<what>_text` for people.
fn money_json(w: &World, what: &str, minor: Option<i64>) -> Value {
    json!({
        format!("{what}_minor"): minor,
        format!("{what}_text"): minor.map(|minor| money(w, Amount::from_minor(minor))),
    })
}

struct PortOperationsQuery;

fn answer(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &Value,
) -> Result<OutputEvent, RichText> {
    const BAD_QUERY: &str = "Invalid port operations query.";
    let mut parsed: PortOperationsParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
    parsed.sections.check(&SECTIONS, BAD_QUERY)?;
    if let Some(word) = parsed
        .site
        .as_deref()
        .filter(|_| enabled_store(w).is_some())
    {
        // A word that names no site would otherwise read as a site with nothing on it (B-546).
        let site = crate::surface::chart::site_named(w, word);
        let site = site.ok_or_else(|| RichText::plain(BAD_QUERY))?;
        parsed.site = Some(site.entry.to_string());
    }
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
        if site_filter.is_some_and(|site| entry.as_str() != site) {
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
    frame.section("end_user", || build_end_user_json(w, actor));
    frame.section("rigs", || {
        let returned = params.include_returned_leases.unwrap_or(false);
        build_rigs_json(ctx, w, store, actor, now_ic, returned)
    });
    frame.section("stations", || build_stations_json(ctx, w, actor));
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
    frame.section("used_hulls", || build_used_hulls_json(w, actor));
    frame.section("open_fields", || {
        build_open_fields_json(ctx, w, actor, &records)
    });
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
        self, commit, handles_mut, name_faults, port_map_at_ceres, stage_lane, wired_world,
        yard_rig, yard_ship,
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
        let mut live = field_of(&operation, alice, carrier, vec![alice])?;
        let [us, them] = [0, 1].map(crate::arena::PartyId::nth);
        let (us, them) = (us.ok_or("party A")?, them.ok_or("party B")?);
        live.parties.push(crate::field::FieldParty {
            party: them,
            key: crate::field::PartyKey::Unit { unit: ObjId(950) },
            leader: None,
            stance_hostile: Vec::new(),
            director: false,
        });
        let marked = live.field.site.clone();
        let operations = tw
            .world()
            .module_state::<SortieHandles>()
            .ok_or("sortie handles")?
            .operations
            .clone();
        commit(&mut tw, &operations, &operation.id.clone(), operation)?;
        if let Some(book) = tw.world_mut().module_state_mut::<FieldBook>() {
            book.host_for_test(live);
            let mark = crate::arena::party::Mark::Hostile;
            book.note_mark(&marked, (us, them), Some(mark));
        }
        // After an earlier field, a friend was fired on.
        test_rig::with_ctx(&mut tw, |ctx| {
            let faction = mush_faction::ensure_faction(ctx, "Skulk Syndicate")?;
            let cause = crate::field::standing::cause_prefix(&marked, 1);
            mush_faction::record_voidable_standing(
                ctx,
                &format!("{cause}ab:{}:950", alice.0),
                alice,
                &[mush_faction::StandingEffect { faction, delta: -4 }],
                "Fire by party A on party B.",
                Some(alice),
                Some(mush_faction::VoidWindow {
                    opened_at: ctx.w.now(),
                    until_ic: now + 600,
                }),
            )
        })?;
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
                "/active_fields/rows/0/parties/1/mark",
                "/active_fields/void_offer/changes/0/effects",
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

    /// **B-546**: a site is asked for as `+registry` takes it, by its name, its location or its entry,
    /// and a word that names none is refused, not answered with a site that has nothing on it.
    #[test]
    fn a_site_is_found_by_any_of_its_words() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        let site = CanonicalId::new("occator_port")?;
        let mut tenure = BlockTenure::new(site.clone(), 'C', ObjId(70));
        tenure.paper = Some(crate::surface::claims::BlockPaper {
            issuer: CanonicalId::new("pallas_syndicate")?,
            row: CanonicalId::new("occator_outer")?,
            contract: 9,
            state: PaperState::Contested,
            suspended_ic: None,
        });
        let claims = handles_mut(&mut tw)?.families.claims.clone();
        commit(&mut tw, &claims, &BlockKey { site, letter: 'C' }, tenure)?;
        let args = |word: &str| json!({ "site": word, "sections": ["claims"] });
        let mut answers = Vec::new();
        for word in ["occator_port", "Occator Rim", "OCCATOR_RIM"] {
            let frame = pull(&mut tw, alice, args(word)).ok_or(word)?;
            let rows = test_rig::rows(&frame["claims"])?;
            check_eq!((word, rows.len()), (word, 1));
            check_eq!(rows[0]["venue"], json!("occator"));
            check_eq!(frame["claims"]["sites"][0]["site"], json!("occator_port"));
            answers.push(frame["claims"].clone());
        }
        check!(answers.iter().all(|answer| *answer == answers[0]));
        for word in ["occator_rim_", "Occator", ""] {
            check!(pull(&mut tw, alice, args(word)).is_none(), "{word:?}");
        }
        Ok(())
    }

    /// **A block's tenure is told to those whose it is** (doc 53c §4): its holder, and the one who lost
    /// it by a contest. What the winner does with it later is not the loser's to hear of, though the
    /// claim still names them. The rest read the Registry's list when they open it.
    #[test]
    fn a_change_of_a_claim_is_told_to_its_holder_and_to_whom_it_was_taken_from() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let [ada, bryn, cato] = ["Ada", "Bryn", "Cato"].map(|name| tw.spawn_player(name));
        let site = CanonicalId::new("ahuna_port")?;
        let key = BlockKey { site, letter: 'C' };
        let claims = handles_mut(&mut tw)?.families.claims.clone();
        let now = tw.world().world_ic_now().at;
        let account = mush_core::AccountId::mint("holder", 1)?;
        let claim = |holder: ObjId, lost: Option<ObjId>| crate::surface::claims::BlockClaim {
            holder: PrincipalId::Object(holder),
            account: Some(account),
            epoch: 0,
            opened_ic: None,
            registered_ic: now,
            term_start_ic: now,
            term_end_ic: now + 100,
            worked_at_term_start: 0,
            discovered_ic: None,
            declared: None,
            fee: Some(4),
            refund: lost.map(|to| crate::surface::claims::RefundOwed {
                to,
                minor: 1,
                paid_by: 3,
            }),
            lapsed_ic: None,
        };
        let numbers = |tw: &mush_testkit::TestWorld| -> Result<[u64; 3], &'static str> {
            let w = tw.world();
            let counted = w.module_state::<Counted>().ok_or("the counts")?;
            Ok([ada, bryn, cato].map(|who| counted.claims.revision(w, who)))
        };
        check_eq!(numbers(&tw)?, [0, 0, 0]);
        let won = claim(bryn, Some(ada));
        let mut released = won.clone();
        released.lapsed_ic = Some(now);
        let mut renewed = won.clone();
        (renewed.term_start_ic, renewed.term_end_ic) = (now + 100, now + 200);
        for (claim, want) in [
            (claim(ada, None), [1, 0, 0]),
            (won, [2, 1, 0]),
            (released, [2, 2, 0]),
            (renewed, [2, 3, 0]),
        ] {
            let mut tenure = BlockTenure::new(key.site.clone(), 'C', ObjId(70));
            tenure.claim = Some(claim);
            let mut txn = tw.engine_mut().action_transaction(&claims)?;
            if txn.get(&claims, &key)?.is_some() {
                txn.replace(&claims, &key, tenure)?;
            } else {
                txn.insert(&claims, &key, tenure)?;
            }
            let (_, install) = txn.prepare()?.into_parts();
            let _ = tw.install_prepared_action_announcing(install);
            check_eq!(numbers(&tw)?, want);
        }
        Ok(())
    }

    #[test]
    fn rejects_unknown_params_and_non_player_actors() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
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
