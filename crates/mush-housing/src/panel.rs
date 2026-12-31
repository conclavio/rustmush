//! **The `home` feed** (doc 53c §3.14, unit CL.43): the homes that the reader lives in, and the
//! places that let them in as a guest.
//!
//! It is asked for and never pushed, by the rules in `docs/interface/08-panel-feeds.md`, which
//! [`mush_core::panel_wire`] keeps.
//!
//! ## Who reads what
//!
//! - **`homes`** has the live tenancies that the reader is a tenant of, with what `+home` tells a
//!   tenant. Of how the rent is carried it has the word and not the level, which is staff's alone.
//!   A home under review has its number and its name.
//! - **`guest_of`** has the name of each place that the reader is a guest of. It does not say who
//!   lives there. A place under review is left out, as `+home` leaves it out.
//! - Nobody reads more, neither staff nor a landlord: they have `@tenancy` and `@property`.
//!
//! [`Watch`] tells a reader to ask again. It compares the reader's own row, so a guest does not
//! learn what else happens in the home, nor a tenant that a level changed behind the same word.

use std::collections::{BTreeMap, BTreeSet};
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::panel_changes;
use mush_core::panel_wire::{
    FeedFrame, NO_CAP, Sections, capped, decode_closed_params, panel_reply,
};
use mush_core::{ObjId, PanelSectionHandle, QueryHandler, World};
use mush_org::PrincipalId;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use crate::commands::{assessment_word, leaving_ends_it_for_all, property_name};
use crate::ids::TenancyId;
use crate::module::HousingStore;
use crate::record::{
    Funding, InspectionTerm, InspectionWhen, MAX_GUESTS, Tenancy, TenancyStatusKind,
};

/// The feed's name, for a client to ask by.
pub const HOME_FEED: &str = "home";

const SCHEMA_VERSION: u32 = 1;
const HOMES: &str = "homes";
const GUEST_OF: &str = "guest_of";
/// The sections a client may ask for by name.
const SECTIONS: [&str; 2] = [HOMES, GUEST_OF];

/// The counts behind `panel.changed`, one for each section. A state slot of its own, because boot
/// replaces the [`HousingStore`] whole.
#[derive(Clone, Debug)]
struct Counts {
    homes: PanelSectionHandle,
    guest_of: PanelSectionHandle,
}

#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct HomeParams {
    #[serde(default)]
    sections: Sections,
}

pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let counts = Counts {
        homes: reg.panel_section("home/homes")?,
        guest_of: reg.panel_section("home/guest_of")?,
    };
    // Never pushed, so the handle is dropped.
    drop(reg.panel_feed(HOME_FEED)?);
    reg.query_handler(HOME_FEED, Arc::new(HomeQuery))?;
    reg.state(counts);
    Ok(())
}

struct HomeQuery;

impl QueryHandler for HomeQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid home query.";
        let HomeParams { sections } = decode_closed_params(w, actor, params, BAD_QUERY)?;
        sections.check(&SECTIONS, BAD_QUERY)?;
        let store = w
            .module_state::<HousingStore>()
            .ok_or_else(|| RichText::plain("The housing system is not running."))?;
        let mut frame = FeedFrame::open(w, actor, HOME_FEED, SCHEMA_VERSION, &sections);
        frame.section(HOMES, || {
            let mine = store.live_tenancies_of_tenant(actor);
            capped(mine.collect(), NO_CAP, |t| home_row(w, store, t, actor))
        });
        frame.section(GUEST_OF, || {
            let places = store.live_tenancies_of_guest(actor);
            let rows: Vec<Value> = places.filter_map(|t| guest_row(w, store, t)).collect();
            capped(rows, NO_CAP, |row| row)
        });
        panel_reply(HOME_FEED, params, frame.finish(), "Home payload too large.")
    }
}

// ---------------------------------------------------------------------------
// The rows
// ---------------------------------------------------------------------------

/// The home `t`, to its tenant `who`.
fn home_row(w: &World, store: &HousingStore, t: &Tenancy, who: ObjId) -> Value {
    let property = property_name(w, t.property);
    if store.is_quarantined_tenancy(t.id) {
        return json!({ "tenancy_id": t.id, "property": property, "is_under_review": true });
    }
    let people = |ids: &BTreeSet<ObjId>| -> Vec<Value> {
        let person = |id: &ObjId| json!({ "id": id.to_string(), "name": name_of(w, *id) });
        ids.iter().map(person).collect()
    };
    let guest_blocked = t.guest_gate().err().map(|refusal| refusal.to_string());
    let status = t.status.kind();
    json!({
        "tenancy_id": t.id,
        "property": property,
        "is_under_review": false,
        "status": status.label().replace(' ', "_"),
        "is_with_staff": status == TenancyStatusKind::EvictionPending,
        "tenants": people(&t.tenants),
        "guests": people(&t.guests),
        "max_guests": MAX_GUESTS,
        "can_admit_guest": guest_blocked.is_none(),
        "admit_guest_blocked_text": guest_blocked,
        "funding": funding_json(w, t),
        "inspection": t.terms.inspection.as_ref().map(|term| inspection_json(w, term)),
        "leaving_ends_it_for_all": leaving_ends_it_for_all(w, t, who),
    })
}

/// The place `t` is about, to its guest, or none while it is under review.
fn guest_row(w: &World, store: &HousingStore, t: &Tenancy) -> Option<Value> {
    let told = !store.is_quarantined_tenancy(t.id);
    told.then(|| json!({ "property": property_name(w, t.property) }))
}

fn funding_json(w: &World, t: &Tenancy) -> Value {
    match &t.funding {
        Funding::Abstract { plans } => json!({
            "kind": "abstract",
            "standing": assessment_word(w, t, plans),
            "contract_id": null,
            "obligation_id": null,
        }),
        Funding::Exact {
            contract,
            obligation,
        } => json!({
            "kind": "exact",
            "standing": null,
            "contract_id": contract,
            // The number that stands for "none yet" is no number for a client.
            "obligation_id": (!crate::econ::is_pending_lease(&t.funding)).then_some(obligation),
        }),
    }
}

fn inspection_json(w: &World, term: &InspectionTerm) -> Value {
    let who = match &term.who {
        PrincipalId::Object(id) => {
            json!({ "kind": "object", "id": id.to_string(), "name": name_of(w, *id) })
        }
        PrincipalId::Organization(id) => json!({
            "kind": "organization",
            "id": id,
            "name": w
                .module_state::<mush_org::OrgStore>()
                .and_then(|s| s.state().org(*id).map(|o| o.name.to_string())),
        }),
        PrincipalId::System(word) => {
            json!({ "kind": "system", "id": null, "name": word.to_string() })
        }
    };
    let when = match term.when {
        InspectionWhen::Always => "always",
        InspectionWhen::WhileDelinquent => "while_delinquent",
    };
    json!({ "who": who, "when": when })
}

fn name_of(w: &World, who: ObjId) -> Option<&str> {
    w.get(who).map(|o| o.name.as_str())
}

// ---------------------------------------------------------------------------
// The hint
// ---------------------------------------------------------------------------

/// The rows of some tenancies, by the section, the tenancy and the reader.
type Rows = BTreeMap<(&'static str, TenancyId, ObjId), Value>;

/// **Tells everybody whose answer a write changed** (`panel.changed`): [`Self::begin`] before the
/// write and [`Self::end`] after it.
#[must_use]
pub(crate) struct Watch {
    of: BTreeSet<TenancyId>,
    before: Rows,
}

impl Watch {
    /// Watch the tenancies that the write can change.
    pub(crate) fn begin(w: &World, of: impl IntoIterator<Item = TenancyId>) -> Self {
        let of = of.into_iter().collect();
        let before = rows_of(w, &of);
        Self { of, before }
    }

    /// Mark the section of each reader whose row came, went or reads differently now.
    pub(crate) fn end(self, w: &mut World) {
        let Some(counts) = w.module_state::<Counts>().cloned() else {
            return;
        };
        let after = rows_of(w, &self.of);
        let keys: BTreeSet<_> = self.before.keys().chain(after.keys()).collect();
        for key in keys {
            if self.before.get(key) == after.get(key) {
                continue;
            }
            let (section, _, reader) = key;
            let count = if *section == HOMES {
                &counts.homes
            } else {
                &counts.guest_of
            };
            count.mark(w, *reader);
        }
    }
}

/// What each player who is on reads of the tenancies `of`.
fn rows_of(w: &World, of: &BTreeSet<TenancyId>) -> Rows {
    let mut rows = Rows::new();
    let Some(store) = w.module_state::<HousingStore>() else {
        return rows;
    };
    let is_on = |who: &&ObjId| panel_changes::started_utc(w, **who).is_some();
    let live = of.iter().filter_map(|id| store.tenancy(*id));
    for t in live.filter(|t| t.status.is_live()) {
        for who in t.tenants.iter().filter(is_on) {
            rows.insert((HOMES, t.id, *who), home_row(w, store, t, *who));
        }
        for who in t.guests.iter().filter(is_on) {
            rows.extend(guest_row(w, store, t).map(|row| ((GUEST_OF, t.id, *who), row)));
        }
    }
    rows
}
