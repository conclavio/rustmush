//! **The site record** (doc 32 cut CF.1; Q-CF-24, Q-CF-25, Q-CF-27, Q-CF-30; the vocabulary of
//! Q-CF-2: a *site* is the ground and this record, a *field* is the site while promoted).
//!
//! `tacsim.field` ([`SiteRecord`], keyed [`SiteKey`] by the site's port entry) is **the one
//! durable record of what lies on a site's ground between fields**, on the authoritative lane:
//!
//! - the **units left on the ground** ([`LeftUnit`]): an index only — each unit's own record
//!   stays `unit:<obj>` under tactics custody (Q-CF-24) — with the pose and the open epoch it was
//!   left in and whether it is a casualty or a wreck (Q-CF-25 a, b);
//! - the **non-unit objects** ([`GroundObject`]) the record owns outright (Q-CF-25 c, d): the
//!   remains an irrecoverable hull leaves after its epoch closes destroyed, and dropped cargo with
//!   its manifest; at most [`MAX_GROUND_OBJECTS`], the oldest remains merged past it
//!   ([`SiteRecord::drop_object`], Q-CF-27's published rule), cargo never dropped;
//! - the **field ordinal** (the last field opened here, `FieldId { site, ordinal }`), the field
//!   **open now** ([`SiteRecord::promoted`]), and the last demotion's IC instant.
//!
//! **Who writes it.** CF.1 writes it only through the staff fixture
//! (`tacsim_site_record`, `@tacsim/site`, `SiteRecordProvider`): it leaves a unit, drops an
//! object, takes either away, and sets or clears the promoted flag, so the surface's refusals
//! (Q-CF-30) and the persistence gate can be shown before the field host exists. **CF.2's field
//! host is the production writer**: at promotion it reads the record through the family handle
//! (`PortFamilies::sites`) and calls [`SiteRecord::promote`]; at demotion
//! [`SiteRecord::demote`] with the units it leaves, then [`SiteRecord::drop_object`] for each
//! remains or crate the field made — each inside its own authoritative bundle, `txn.replace`
//! under [`SiteRecord::key`].
//!
//! **Who reads it.** The surface act's start refuses every act on a promoted site
//! ([`promoted_refusal`]; the command, the offer and the prepare each read it), the surface tick
//! holds a promoted site's plans and queued starts, `+tv/map` names the open field and shows the
//! ground objects within sight of the viewer's own rigs, and `@tacsim/site <site>` shows staff the
//! whole record. **The record is objective and never published whole to a player** (Q-CF-28).
//!
//! Every pose is a site pose in centimetres on the site's 10 m grid; every number here is per
//! object or per cell, never per window (Q-CF-51), and provisional (doc 32 §2's last row).

use std::collections::BTreeMap;

use mush_core::{
    ActionError, ActionErrorCode, ActionInvocation, ActionProvider, ActionTxn,
    AuthoritativeActionOutput, CanonicalId, DefinitionRef, ObjId, ProjectedParameterKind,
    ProviderOfferDraft, RulesValue, StateFamilyHandle, World,
};
use serde::{Deserialize, Serialize};
use serde_json::{Map, Value, json};

use crate::arena::mind::SortieId;
use crate::port_tick::port_error;
use crate::surface::ground::{MAX_SITE_CELLS, SITE_CELL_CM, SITE_CELLS};

/// The family's id (doc 32 Q-CF-24: `tacsim.field.<site>`).
pub const SITE_RECORD_FAMILY: &str = "tacsim.field";
/// [`SiteRecord::schema`].
pub const SITE_RECORD_SCHEMA: u16 = 1;
/// **The field cap** (doc 32 Q-CF-21, Q-CF-45; provisionally `[tacsim.field].max_units`): the most
/// units one field admits, and so — enforced at the surface — the most rigs one site holds out.
/// The bound on `[tacsim.field].max_units`, and its default. **Doc 36 cut GC.12** (Q-36-9): raised
/// from 24 to 100, the largest size measured whose `Engaged` pulse stays within
/// `[tacsim.harness].engaged_p99_ms` (40 ms) in release; doc 36's "As built (GC.12)" has the
/// figures.
pub const FIELD_MAX_UNITS: u32 = 100;
/// **The most non-unit objects one site keeps** (doc 32 Q-CF-27, provisionally 64).
pub const MAX_GROUND_OBJECTS: usize = 64;
/// **The most units one site's record indexes** (a record-size bound, not a rule of doc 32:
/// casualties and wrecks never count against the field cap, Q-CF-26). A leave past it is refused.
pub const MAX_LEFT_UNITS: usize = 128;
/// The most goods one crate's manifest names.
pub const MAX_MANIFEST_GOODS: usize = 8;
/// A crate's or a remains' widest footprint, cells a side.
pub const MAX_FOOTPRINT_CELLS: u8 = 8;
/// The record's ceiling, canonical JSON bytes (the family's own limit).
pub const MAX_SITE_RECORD_BYTES: usize = 65_536;
/// **The most principals one site remembers salvage for** (doc 32 cut CF.4, Q-CF-28; a
/// record-size bound): past it the principal who learned longest ago is forgotten.
pub const MAX_KNOWN_PRINCIPALS: usize = 24;
/// **The most things one principal remembers on one site** (doc 32 cut CF.4; a record-size
/// bound): past it the things learned longest ago go first.
pub const MAX_KNOWN_ITEMS: usize = 32;

// ---- the record -------------------------------------------------------------------------------

/// **The family key**: one record per site, its port entry.
#[derive(Clone, Debug, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct SiteKey(pub CanonicalId);

impl SiteKey {
    /// The site's port entry, as it is.
    #[must_use]
    pub fn key_text(&self) -> String {
        self.0.to_string()
    }

    /// The strict inverse of [`SiteKey::key_text`].
    #[must_use]
    pub fn parse(text: &str) -> Option<SiteKey> {
        CanonicalId::new(text).ok().map(SiteKey)
    }
}

/// **A field: its site and its ordinal** (doc 32 Q-CF-2). Never a match id (D-23-10).
#[derive(Clone, Debug, PartialEq, Eq, PartialOrd, Ord, Hash, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct FieldId {
    /// The site's port entry.
    pub site: CanonicalId,
    /// The field's ordinal on the site, from 1.
    pub ordinal: u32,
}

/// **A pose on the site's grid**: centimetres east and north of the site's south-west corner,
/// and a heading in millidegrees (`< 360_000`).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SitePose {
    /// East, centimetres.
    pub x_cm: i64,
    /// North, centimetres.
    pub y_cm: i64,
    /// Heading, millidegrees.
    pub heading_mdeg: u32,
}

impl SitePose {
    /// **The centre of cell `(x, y)`**, facing north.
    #[must_use]
    pub fn at_cell(x: i64, y: i64) -> SitePose {
        let side = i64::from(SITE_CELL_CM);
        SitePose {
            x_cm: x.saturating_mul(side).saturating_add(side / 2),
            y_cm: y.saturating_mul(side).saturating_add(side / 2),
            heading_mdeg: 0,
        }
    }

    /// The cell it stands in.
    #[must_use]
    pub fn cell(&self) -> (i64, i64) {
        crate::surface::excursion::site_cell(self.x_cm, self.y_cm)
    }

    /// On a site's grid of `side` cells a side, with a heading below a full turn.
    pub(crate) fn on_site(&self, side: u16) -> bool {
        let edge = i64::from(side) * i64::from(SITE_CELL_CM);
        (0..edge).contains(&self.x_cm)
            && (0..edge).contains(&self.y_cm)
            && self.heading_mdeg < 360_000
    }
}

/// **What a left unit is** (doc 32 Q-CF-25 a, b): its epoch is open either way (Q-H9).
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum LeftCondition {
    /// Disabled, immobile or unarmed; towable (27a H2).
    Casualty,
    /// In the Wreck state.
    Wreck,
}

impl LeftCondition {
    /// The word staff and the record use.
    #[must_use]
    pub fn word(self) -> &'static str {
        match self {
            LeftCondition::Casualty => "casualty",
            LeftCondition::Wreck => "wreck",
        }
    }

    /// The inverse of [`LeftCondition::word`].
    #[must_use]
    pub fn from_word(word: &str) -> Option<LeftCondition> {
        match word {
            "casualty" => Some(LeftCondition::Casualty),
            "wreck" => Some(LeftCondition::Wreck),
            _ => None,
        }
    }
}

/// **One unit left on the ground** (doc 32 Q-CF-24): an index entry, never the unit's record.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct LeftUnit {
    /// The unit's object (`unit:<obj>` under tactics custody).
    pub unit: ObjId,
    /// Where it was left.
    pub pose: SitePose,
    /// Casualty or wreck.
    pub condition: LeftCondition,
    /// The epoch it was in when left — open (Q-H9); `None` for a unit that never had one.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub epoch: Option<SortieId>,
    /// The IC instant it was left.
    pub left_ic: i64,
}

/// **The remains an irrecoverable hull leaves** (doc 36 cut GC.3; Q-36-18, Q-CF-25 c): what the
/// demotion owes the record for a hull whose epoch closes destroyed — the remains object
/// ([`SiteRecord::leave_remains`]) and the epoch the close ends. Never a unit index entry.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct LeftRemains {
    /// The hull it was.
    pub unit: ObjId,
    /// Where it fell.
    pub pose: SitePose,
    /// The hull's dry mass, kilograms.
    pub mass_kg: u64,
    /// The epoch the hull was in, which closes destroyed; `None` for a hull that had none.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub epoch: Option<SortieId>,
    /// The IC instant it was left.
    pub left_ic: i64,
}

/// **What a ground object is** (doc 32 Q-CF-25 c, d).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case", deny_unknown_fields)]
pub enum GroundKind {
    /// **The remains of an irrecoverable hull** after its epoch closed destroyed: a footprint, a
    /// mass, and (the first version) a manifest of nothing.
    Remains {
        /// The hull it was, when one is known.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        of: Option<ObjId>,
        /// The mass, kilograms.
        mass_kg: u64,
        /// How many remains the cap folded into this one (1: none, Q-CF-27).
        merged: u16,
    },
    /// **Dropped cargo**: ore or goods in a container, by a destroyed hopper or an explicit dump.
    Cargo {
        /// The goods and their quantities, each at least 1.
        manifest: BTreeMap<CanonicalId, u64>,
        /// The hull that dropped it, when one is known.
        #[serde(default, skip_serializing_if = "Option::is_none")]
        from: Option<ObjId>,
    },
}

impl GroundKind {
    /// `remains` or `cargo`.
    #[must_use]
    pub fn word(&self) -> &'static str {
        match self {
            GroundKind::Remains { .. } => "remains",
            GroundKind::Cargo { .. } => "cargo",
        }
    }
}

/// **One non-unit object on the ground**, owned by the record.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct GroundObject {
    /// Its number on this site, from 1, never reused.
    pub id: u32,
    /// Where it lies.
    pub pose: SitePose,
    /// Its footprint, cells a side, `1..=`[`MAX_FOOTPRINT_CELLS`] (a static obstacle in a field,
    /// Q-CF-26).
    pub footprint: u8,
    /// Remains or cargo.
    pub kind: GroundKind,
    /// The IC instant it was left.
    pub left_ic: i64,
}

/// **Who opened the field now open.** Staff truth: the record is never published whole
/// (Q-CF-28), so who marked whom stays private (Q-CF-7) while the promotion itself is physical.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case", deny_unknown_fields)]
pub enum PromotedBy {
    /// The staff fixture (doc 32 cut CF.1): a flag with no field host behind it.
    Staff {
        /// The staff member.
        staff: ObjId,
    },
    /// **A detachment leader's Hostile mark** (doc 32 cut CF.2; Q-CF-7, Q-CF-14): the leader,
    /// a unit of the marking party, and the presence row's unit, whose party is marked.
    Mark {
        /// The leader who marked.
        leader: ObjId,
        /// A unit of the marking party (the one it was seen from).
        by: ObjId,
        /// The unit seen, whose party is marked Hostile.
        of: ObjId,
    },
    /// **A fire order on the unpromoted surface** (doc 32 cut CF.2; Q-CF-14): the pilot, the
    /// unit ordered to fire, and the presence row's unit it fires at. The shot resolves in the
    /// field's first pulses under the normal lock rules.
    Fire {
        /// The pilot who ordered it.
        pilot: ObjId,
        /// The unit that fires.
        shooter: ObjId,
        /// The unit fired at.
        target: ObjId,
    },
}

impl PromotedBy {
    /// Whether a field host stands behind the flag (every door but the staff fixture's).
    #[must_use]
    pub const fn hosted(&self) -> bool {
        !matches!(self, PromotedBy::Staff { .. })
    }

    /// The staff line's words for who opened it.
    #[must_use]
    pub fn words(&self) -> String {
        match self {
            PromotedBy::Staff { staff } => format!("staff #{} fixture", staff.0),
            PromotedBy::Mark { leader, by, of } => {
                format!("#{}'s mark from #{} on #{}'s party", leader.0, by.0, of.0)
            }
            PromotedBy::Fire {
                pilot,
                shooter,
                target,
            } => format!("#{}'s fire order, #{} at #{}", pilot.0, shooter.0, target.0),
        }
    }
}

/// **A rig a promotion settled mid-drive** (doc 32 cut CF.2; Q-CF-31): the cell it completed,
/// where the field host places it before admission.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SettledRig {
    /// The rig.
    pub tv: ObjId,
    /// Its settled pose.
    pub pose: SitePose,
}

/// **The field open on a site** (doc 32 Q-CF-14): while it is `Some`, every surface act there is
/// refused (Q-CF-30).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Promotion {
    /// The field's ordinal: the record's [`SiteRecord::ordinal`].
    pub ordinal: u32,
    /// The IC instant it opened.
    pub at_ic: i64,
    /// Who opened it.
    pub by: PromotedBy,
    /// **The rigs the promotion settled mid-drive** (doc 32 cut CF.2; Q-CF-31), in rig order.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub settled: Vec<SettledRig>,
    /// **The units that left this field at their carrier's ramp** (doc 32 cut CF.5; Q-CF-18), in
    /// unit order: checked in when they left, and the one surface act a promoted site still
    /// takes is each one's recover into its bay.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub exits: Vec<ObjId>,
}

/// **What a remembered thing on the ground was** (doc 32 cut CF.4; Q-CF-25's four kinds, as the
/// eye tells them: no manifest, no hull, no epoch).
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum KnownWhat {
    /// A disabled, immobile or unarmed hull.
    Casualty,
    /// A wreck.
    Wreck,
    /// Remains.
    Remains,
    /// A crate (dropped cargo).
    Crate,
}

impl KnownWhat {
    /// The word a line prints and the frame carries.
    #[must_use]
    pub fn word(self) -> &'static str {
        match self {
            KnownWhat::Casualty => "casualty",
            KnownWhat::Wreck => "wreck",
            KnownWhat::Remains => "remains",
            KnownWhat::Crate => "crate",
        }
    }

    /// What a left unit looks like.
    #[must_use]
    pub fn of_unit(condition: LeftCondition) -> KnownWhat {
        match condition {
            LeftCondition::Casualty => KnownWhat::Casualty,
            LeftCondition::Wreck => KnownWhat::Wreck,
        }
    }

    /// What a ground object looks like.
    #[must_use]
    pub fn of_object(kind: &GroundKind) -> KnownWhat {
        match kind {
            GroundKind::Remains { .. } => KnownWhat::Remains,
            GroundKind::Cargo { .. } => KnownWhat::Crate,
        }
    }
}

/// **One remembered thing**: what it was and the site cell it lay in, `[what, x, y]` on the wire
/// (compact, so a site's memories fit the record's ceiling).
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
pub struct KnownItem(pub KnownWhat, pub i64, pub i64);

impl KnownItem {
    /// Its cell.
    #[must_use]
    pub fn cell(&self) -> (i64, i64) {
        (self.1, self.2)
    }

    /// Whether its cell is on a site's grid of `side` cells a side.
    fn cell_on_site(&self, side: u16) -> bool {
        let side = i64::from(side);
        (0..side).contains(&self.1) && (0..side).contains(&self.2)
    }
}

/// **What one principal remembers lying on a site** (doc 32 cut CF.4; Q-CF-28: a party knows the
/// salvage it saw in a field it was in). Objective record, private row: only its own principal is
/// ever shown it, and only where it is not in sight now (what is in sight is drawn live).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct KnownSalvage {
    /// The character who remembers.
    pub principal: ObjId,
    /// The IC instant they last learned anything here.
    pub seen_ic: i64,
    /// The things, most recently learned first, one per cell, at most [`MAX_KNOWN_ITEMS`].
    pub items: Vec<KnownItem>,
}

/// **One site's record in `tacsim.field`** (doc 32 Q-CF-24).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SiteRecord {
    /// [`SITE_RECORD_SCHEMA`].
    pub schema: u16,
    /// The site's port entry: the key.
    pub site: CanonicalId,
    /// The last field ordinal opened here (0: none yet).
    pub ordinal: u32,
    /// The field open now.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub promoted: Option<Promotion>,
    /// The last demotion's IC instant.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub demoted_ic: Option<i64>,
    /// The units left on the ground, strictly increasing by unit.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub units: Vec<LeftUnit>,
    /// The non-unit objects, strictly increasing by id.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub objects: Vec<GroundObject>,
    /// The last object number issued (0: none).
    pub next_object: u32,
    /// **Who remembers what lies here** (doc 32 cut CF.4; Q-CF-28), strictly increasing by
    /// principal, at most [`MAX_KNOWN_PRINCIPALS`]; omitted when empty, so a record nobody
    /// learned from is byte-identical to CF.1's.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub known: Vec<KnownSalvage>,
    /// **The site's cells along one side** (doc 32 cut S.0, §18): its region's extent, which
    /// every pose and remembered cell is held to, `1..=`[`MAX_SITE_CELLS`]; omitted at the
    /// shipped default ([`SITE_CELLS`]), so a 256 site's record is byte-identical to CF.4's.
    #[serde(default = "default_side", skip_serializing_if = "is_default_side")]
    pub side: u16,
    /// **The site's tows** (doc 36 cut GC.4; Q-36-12, Q-36-13): the library's book of the tows
    /// on this ground and each tug's timed act in flight ([`crate::surface::tow`]). Omitted
    /// while nothing was ever towed here, so an untowed site's record is byte-identical to
    /// GC.3's.
    #[serde(default, skip_serializing_if = "crate::surface::tow::Tows::is_fresh")]
    pub tows: crate::surface::tow::Tows,
    /// **The hulls recovered from this ground into a salvor's custody** (doc 36 cut GC.5;
    /// Q-36-16, Q-S14), strictly increasing by hull, at most
    /// [`crate::surface::salvage::MAX_CUSTODY`]. Kept here because the claim is filed at the
    /// site's port registry (GC.6). Omitted while empty, so a record nobody salvaged from is
    /// byte-identical to GC.4's.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub custody: Vec<crate::surface::salvage::SalvageCustody>,
    /// **The ground's evidence log** (doc 36 cut GC.6; Q-36-30): unlawful pickups, recoveries
    /// and scrappings, and vacated claims, oldest first, at most
    /// [`crate::surface::claim::MAX_UNLAWFUL`]. Evidence for a later crime system, never an
    /// enforcement. Omitted while empty, so a record with nothing unlawful on it is
    /// byte-identical to GC.5's.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub unlawful: Vec<crate::surface::claim::UnlawfulAct>,
    /// **Unlawful acts on this ground already proven to port security** (M19): matches the exact
    /// identity tuple `ProvenOffense::same_as` checks on `Evidence::Site`, kept durably on the
    /// site record so settled offenses evicted from `OffenseRecord` past `MAX_OFFENSE_ROWS` (64)
    /// cannot be re-reported and double-fined. Pruned to rows still present in `unlawful` (at
    /// most [`crate::surface::claim::MAX_UNLAWFUL`]); omitted while empty.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub proven_unlawful: Vec<ProvenUnlawfulMark>,
    /// **The landholders' recovery delegations** (doc 41 cut RS.3, Q-41-21): who may recover
    /// hulls off a block while its claim stands, read into a pin at the attach; at most
    /// [`crate::surface::claim::MAX_LAND_GRANTS`]. Omitted while empty, so a record no
    /// landholder delegated on is byte-identical to GC.6's.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub land_grants: Vec<crate::surface::claim::LandGrant>,
    /// **The salvors' asks for a landholder's consent** (doc 41 cut RS.10): one row a block, landholder
    /// and asker, answered by a delegation or a refusal, consent after 28 IC days of silence; at most
    /// [`crate::surface::claim::MAX_LAND_GRANTS`]. Omitted while empty, so a record nobody asked on
    /// is byte-identical to RS.3's.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub consent_asks: Vec<crate::surface::claim::ConsentAsk>,
    /// **The launches accepted onto this ground and not yet down** (doc 40 cut FR.3; Q-40-24), in
    /// hull order, at most [`FIELD_MAX_UNITS`]: written by the launch's own transaction, so the
    /// one count (`field::parties::site_population`) sees a launch in flight, and the
    /// launch cycle (Q-40-19) reads each carrier's last one. Omitted while empty, so a record
    /// nothing launched onto is byte-identical to RS.3's.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub pending: Vec<PendingLaunch>,
    /// **The matter this ground's acts moved in and out of the census** (the owner's IN.11
    /// census ruling, 2026-11-05): the bale kilograms the tenders' repairs consumed into hulls
    /// and the alloys remains scrap minted, kept so `@industry/census` balances a window that
    /// holds either. Omitted while nothing did, so a record is byte-identical to FR.3's.
    #[serde(default, skip_serializing_if = "SiteMatter::is_fresh")]
    pub matter: SiteMatter,
}

/// **Identity of an already-proven unlawful site act** (M19): matches the exact fields
/// `ProvenOffense::same_as` compares for `Evidence::Site`.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct ProvenUnlawfulMark {
    /// What kind of unlawful act.
    pub kind: crate::surface::claim::UnlawfulKind,
    /// Who committed it.
    pub actor: ObjId,
    /// Subject object number.
    pub subject: u32,
    /// When it occurred, IC seconds.
    pub at_ic: i64,
}

impl ProvenUnlawfulMark {
    /// Extract the durable proof mark from an [`crate::surface::claim::UnlawfulAct`].
    #[must_use]
    pub const fn of(act: &crate::surface::claim::UnlawfulAct) -> Self {
        Self {
            kind: act.kind,
            actor: act.actor,
            subject: act.subject,
            at_ic: act.at_ic,
        }
    }

    /// Whether this mark identifies `act`.
    #[must_use]
    pub fn matches(&self, act: &crate::surface::claim::UnlawfulAct) -> bool {
        self.kind == act.kind
            && self.actor == act.actor
            && self.subject == act.subject
            && self.at_ic == act.at_ic
    }
}

/// **A site's matter terms** ([`SiteRecord::matter`]), kilograms, ever.
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SiteMatter {
    /// Bale kilograms a tender's repairs consumed into hulls here (a sink).
    #[serde(default)]
    pub repaired_kg: u64,
    /// Alloys a remains scrap minted into a hold here (a source: the hull's mass was never
    /// in the census; the sub-tonne under the whole tonnes is the declared loss, §4.6).
    #[serde(default)]
    pub scrapped_kg: u64,
    /// **The munitions a tender's rearms drew from the stores here, units by good, ever** (doc 48
    /// cut EX.0; a sink, the census's `loaded`). Units, not kilograms: the tow's prepare holds no
    /// goods table, so the census weighs them. Omitted while empty.
    #[serde(default, skip_serializing_if = "std::collections::BTreeMap::is_empty")]
    pub loaded: std::collections::BTreeMap<mush_core::CanonicalId, u64>,
}

impl SiteMatter {
    /// Whether nothing moved (serde's skip).
    #[must_use]
    pub fn is_fresh(&self) -> bool {
        self.repaired_kg == 0 && self.scrapped_kg == 0 && self.loaded.is_empty()
    }
}

/// **One launch accepted onto a site and not yet down** (doc 40 cut FR.3; Q-40-24): the hull,
/// the carrier it leaves, and the IC instant its launch cycle opened (a slot after the first of
/// one launch opens a cycle later). A row is live from its instant until its landing is due and
/// a cycle has passed ([`SiteRecord::pending_live`]); past that it is stale, counted by nobody,
/// and dropped by the record's next launch. The abort drops it at once.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PendingLaunch {
    /// The hull going down.
    pub hull: ObjId,
    /// The carrier it leaves.
    pub carrier: ObjId,
    /// The IC instant its cycle opened.
    pub accepted_ic: i64,
}

/// [`SiteRecord::side`]'s default: the shipped side.
fn default_side() -> u16 {
    SITE_CELLS
}

/// Whether [`SiteRecord::side`] is the shipped side (and so is not written).
#[allow(clippy::trivially_copy_pass_by_ref)] // serde's `skip_serializing_if` passes a reference
fn is_default_side(side: &u16) -> bool {
    *side == SITE_CELLS
}

/// **Why a write to the record refuses.**
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SiteRefused {
    /// A field is already open (promote).
    Promoted,
    /// No field is open (demote).
    NotPromoted,
    /// The pose is off the site's grid.
    OffSite,
    /// [`MAX_LEFT_UNITS`] units are indexed.
    UnitsFull,
    /// [`MAX_GROUND_OBJECTS`] objects and no two remains to merge.
    ObjectsFull,
    /// A crate with no goods, more than [`MAX_MANIFEST_GOODS`], a zero quantity, or a footprint
    /// out of bounds.
    Malformed,
    /// No such unit or object on the record.
    Absent,
    /// An ordinal or an object number would overflow.
    Exhausted,
}

impl SiteRefused {
    /// The sentence a refusal reads as.
    #[must_use]
    pub fn sentence(self) -> &'static str {
        match self {
            SiteRefused::Promoted => "a field is already open on that site",
            SiteRefused::NotPromoted => "no field is open on that site",
            SiteRefused::OffSite => "that pose is off the site's ground",
            SiteRefused::UnitsFull => "that site's record indexes as many units as it holds",
            SiteRefused::ObjectsFull => {
                "that site holds as many objects as it keeps and no remains to merge"
            }
            SiteRefused::Malformed => "that object is malformed",
            SiteRefused::Absent => "no such unit or object on that site",
            SiteRefused::Exhausted => "that site's numbering is exhausted",
        }
    }
}

impl SiteRecord {
    /// **An empty record for `site`** at the shipped side ([`SITE_CELLS`]): no field yet,
    /// nothing on the ground. A writer with the site in reach builds with
    /// [`SiteRecord::with_side`].
    #[must_use]
    pub fn new(site: CanonicalId) -> SiteRecord {
        SiteRecord::with_side(site, SITE_CELLS)
    }

    /// **An empty record for `site`, `side` cells a side** (doc 32 cut S.0, §18).
    #[must_use]
    pub fn with_side(site: CanonicalId, side: u16) -> SiteRecord {
        SiteRecord {
            schema: SITE_RECORD_SCHEMA,
            site,
            ordinal: 0,
            promoted: None,
            demoted_ic: None,
            units: Vec::new(),
            objects: Vec::new(),
            next_object: 0,
            known: Vec::new(),
            side,
            tows: crate::surface::tow::Tows::default(),
            custody: Vec::new(),
            unlawful: Vec::new(),
            proven_unlawful: Vec::new(),
            land_grants: Vec::new(),
            consent_asks: Vec::new(),
            pending: Vec::new(),
            matter: SiteMatter::default(),
        }
    }

    /// **The pending launches still live at `now_ic`** (doc 40 cut FR.3; Q-40-24): each row
    /// whose landing (`accepted_ic` plus `launch_s`) and one cycle (`cycle_ic`) have not both
    /// passed.
    pub fn pending_live(
        &self,
        now_ic: i64,
        launch_s: u32,
        cycle_ic: i64,
    ) -> impl Iterator<Item = &PendingLaunch> {
        self.pending.iter().filter(move |row| {
            now_ic
                < row
                    .accepted_ic
                    .saturating_add(i64::from(launch_s))
                    .saturating_add(cycle_ic)
        })
    }

    /// **The IC instant `carrier`'s launch cycle frees** (doc 40 cut FR.3; Q-40-19): a cycle
    /// after the latest live row it launched into the open field (accepted at or after its
    /// promotion; a launch before the field opened is no pour into it), `None` when it has none
    /// or no field is open.
    #[must_use]
    pub fn cycle_free_at(
        &self,
        carrier: ObjId,
        now_ic: i64,
        launch_s: u32,
        cycle_ic: i64,
    ) -> Option<i64> {
        let opened = self.promoted.as_ref()?.at_ic;
        self.pending_live(now_ic, launch_s, cycle_ic)
            .filter(|row| row.carrier == carrier && row.accepted_ic >= opened)
            .map(|row| row.accepted_ic.saturating_add(cycle_ic))
            .max()
    }

    /// **Record `row`, dropping the stale ones** (doc 40 cut FR.3): kept in hull order; a hull
    /// already pending keeps its first row.
    ///
    /// # Errors
    ///
    /// [`SiteRefused::UnitsFull`] past [`FIELD_MAX_UNITS`] live rows.
    pub fn add_pending(
        &mut self,
        row: PendingLaunch,
        now_ic: i64,
        launch_s: u32,
        cycle_ic: i64,
    ) -> Result<(), SiteRefused> {
        let live: Vec<PendingLaunch> = self
            .pending_live(now_ic, launch_s, cycle_ic)
            .cloned()
            .collect();
        self.pending = live;
        match self
            .pending
            .binary_search_by_key(&row.hull, |held| held.hull)
        {
            Ok(_) => Ok(()),
            Err(at) => {
                if self.pending.len() >= usize::try_from(FIELD_MAX_UNITS).unwrap_or(usize::MAX) {
                    return Err(SiteRefused::UnitsFull);
                }
                self.pending.insert(at, row);
                Ok(())
            }
        }
    }

    /// **Drop `hull`'s pending launch** (doc 40 cut FR.3; the abort): whether it had one.
    pub fn drop_pending(&mut self, hull: ObjId) -> bool {
        let before = self.pending.len();
        self.pending.retain(|row| row.hull != hull);
        self.pending.len() != before
    }

    /// **Whether `act` is durably marked as already proven** (M19).
    #[must_use]
    pub fn is_proven_unlawful(&self, act: &crate::surface::claim::UnlawfulAct) -> bool {
        let mark = ProvenUnlawfulMark::of(act);
        self.proven_unlawful.contains(&mark)
    }

    /// **Record `mark` as durably proven on this site** (M19), pruning marks whose acts have
    /// already rolled off `unlawful` and keeping the list bounded by `MAX_UNLAWFUL`.
    pub fn mark_proven_unlawful(&mut self, mark: ProvenUnlawfulMark) {
        self.proven_unlawful
            .retain(|kept| self.unlawful.iter().any(|act| kept.matches(act)));
        if !self.proven_unlawful.contains(&mark) {
            if self.proven_unlawful.len() >= crate::surface::claim::MAX_UNLAWFUL {
                self.proven_unlawful.remove(0);
            }
            self.proven_unlawful.push(mark);
        }
    }

    /// The record's key, derived from the value (the families rule: writers derive the key from
    /// the value, readers re-check it).
    #[must_use]
    pub fn key(&self) -> SiteKey {
        SiteKey(self.site.clone())
    }

    /// **The field open now**, as its id.
    #[must_use]
    pub fn open_field(&self) -> Option<FieldId> {
        self.promoted.as_ref().map(|open| FieldId {
            site: self.site.clone(),
            ordinal: open.ordinal,
        })
    }

    /// Whether the record says nothing a fresh one would not: no field ever, nothing on the
    /// ground (a staff `take` of the last thing leaves such a record; it is removed, not kept).
    #[must_use]
    pub fn is_blank(&self) -> bool {
        self.ordinal == 0
            && self.promoted.is_none()
            && self.demoted_ic.is_none()
            && self.units.is_empty()
            && self.objects.is_empty()
            && self.next_object == 0
            && self.known.is_empty()
            && self.custody.is_empty()
            && self.unlawful.is_empty()
            && self.land_grants.is_empty()
            && self.consent_asks.is_empty()
    }

    /// **What `principal` remembers here** (doc 32 cut CF.4), most recently learned first.
    #[must_use]
    pub fn known_by(&self, principal: ObjId) -> &[KnownItem] {
        self.known
            .binary_search_by_key(&principal, |row| row.principal)
            .ok()
            .and_then(|at| self.known.get(at))
            .map_or(&[], |row| row.items.as_slice())
    }

    /// **`principal` learns what lies on the ground** (doc 32 cut CF.4; Q-CF-28): `seen` is what
    /// they saw, and `swept` says which cells they looked at — a remembered thing in a swept cell
    /// they did not see again is forgotten (it is gone, or was never where they thought). The new
    /// things come first, one per cell; past [`MAX_KNOWN_ITEMS`] the oldest go, and past
    /// [`MAX_KNOWN_PRINCIPALS`] the principal who learned longest ago is forgotten. A principal
    /// left remembering nothing is dropped.
    pub fn learn(
        &mut self,
        principal: ObjId,
        seen: &[KnownItem],
        swept: impl Fn((i64, i64)) -> bool,
        at_ic: i64,
    ) {
        let earlier: Vec<KnownItem> = self.known_by(principal).to_vec();
        let mut items: Vec<KnownItem> = Vec::new();
        for (fresh, item) in seen
            .iter()
            .map(|item| (true, item))
            .chain(earlier.iter().map(|item| (false, item)))
        {
            if !item.cell_on_site(self.side)
                || (!fresh && swept(item.cell()))
                || items.iter().any(|kept| kept.cell() == item.cell())
            {
                continue;
            }
            items.push(*item);
        }
        items.truncate(MAX_KNOWN_ITEMS);
        match self
            .known
            .binary_search_by_key(&principal, |row| row.principal)
        {
            Ok(at) if items.is_empty() => {
                self.known.remove(at);
            }
            Ok(at) => {
                if let Some(row) = self.known.get_mut(at) {
                    row.items = items;
                    row.seen_ic = at_ic;
                }
            }
            Err(_) if items.is_empty() => {}
            Err(at) => {
                self.known.insert(
                    at,
                    KnownSalvage {
                        principal,
                        seen_ic: at_ic,
                        items,
                    },
                );
                while self.known.len() > MAX_KNOWN_PRINCIPALS {
                    let oldest = self
                        .known
                        .iter()
                        .enumerate()
                        .filter(|(_, row)| row.principal != principal)
                        .min_by_key(|(_, row)| (row.seen_ic, row.principal))
                        .map(|(index, _)| index);
                    match oldest {
                        Some(index) => {
                            self.known.remove(index);
                        }
                        None => break,
                    }
                }
            }
        }
    }

    /// **Open the site's next field** (doc 32 Q-CF-14; CF.2's promotion, CF.1's staff flag): the
    /// ordinal advances and the field is open from `at_ic`.
    ///
    /// # Errors
    ///
    /// [`SiteRefused::Promoted`] when a field is already open; [`SiteRefused::Exhausted`].
    pub fn promote(&mut self, at_ic: i64, by: PromotedBy) -> Result<FieldId, SiteRefused> {
        if self.promoted.is_some() {
            return Err(SiteRefused::Promoted);
        }
        let ordinal = self.ordinal.checked_add(1).ok_or(SiteRefused::Exhausted)?;
        self.ordinal = ordinal;
        self.promoted = Some(Promotion {
            ordinal,
            at_ic,
            by,
            settled: Vec::new(),
            exits: Vec::new(),
        });
        Ok(FieldId {
            site: self.site.clone(),
            ordinal,
        })
    }

    /// **Close the open field** (doc 32 Q-CF-20; CF.2's demotion): `units` replaces the index —
    /// every unit the field leaves on the ground, at its field pose (Q-CF-31) — and the instant
    /// is kept. The objects stay; the field adds its own through [`SiteRecord::drop_object`].
    /// CF.1's staff unflag passes the index as it stands.
    ///
    /// # Errors
    ///
    /// [`SiteRefused::NotPromoted`]; [`SiteRefused::OffSite`] or [`SiteRefused::UnitsFull`] for
    /// the index, which is then not applied.
    pub fn demote(&mut self, at_ic: i64, units: Vec<LeftUnit>) -> Result<FieldId, SiteRefused> {
        let field = self.open_field().ok_or(SiteRefused::NotPromoted)?;
        let mut index: BTreeMap<ObjId, LeftUnit> = BTreeMap::new();
        for unit in units {
            if !unit.pose.on_site(self.side) {
                return Err(SiteRefused::OffSite);
            }
            index.insert(unit.unit, unit);
        }
        if index.len() > MAX_LEFT_UNITS {
            return Err(SiteRefused::UnitsFull);
        }
        // Doc 36a §11 #9: a unit the index already held keeps the instant it was first
        // left — a later field over a disabled hull never restarts its write-off clock (doc 36
        // cut GC.5), as the remains merge keeps the earlier instant.
        for row in index.values_mut() {
            if let Some(prior) = self.units.iter().find(|left| left.unit == row.unit) {
                row.left_ic = row.left_ic.min(prior.left_ic);
            }
        }
        self.units = index.into_values().collect();
        self.promoted = None;
        self.demoted_ic = Some(at_ic);
        // Doc 36 cut GC.4 (Q-36-20): a tug the field left a casualty or a wreck ends its tow
        // there; its casualty lies where it was set down.
        let tugs: Vec<ObjId> = self.tows.active().map(|op| op.tug()).collect();
        for tug in tugs {
            if self.units.iter().any(|left| left.unit == tug) {
                self.tows.end(tug, at_ic);
            }
        }
        Ok(field)
    }

    /// **Record `unit`'s exit at the ramp from the open field** (doc 32 cut CF.5; Q-CF-18): kept in
    /// unit order, once.
    ///
    /// # Errors
    ///
    /// [`SiteRefused::NotPromoted`]; [`SiteRefused::UnitsFull`] past the field cap.
    pub fn exit(&mut self, unit: ObjId) -> Result<(), SiteRefused> {
        let open = self.promoted.as_mut().ok_or(SiteRefused::NotPromoted)?;
        if let Err(at) = open.exits.binary_search(&unit) {
            if open.exits.len() >= usize::try_from(FIELD_MAX_UNITS).unwrap_or(usize::MAX) {
                return Err(SiteRefused::UnitsFull);
            }
            open.exits.insert(at, unit);
        }
        Ok(())
    }

    /// **Strike `unit`'s exit from the open field** (doc 40, the ramp exit's boarding window; the
    /// 38b review's F-15): a hull let go at its ramp whose carrier was lost is back in the field,
    /// so the record no longer names it out. Nothing when it names no exit.
    pub fn rejoin(&mut self, unit: ObjId) {
        if let Some(open) = self.promoted.as_mut()
            && let Ok(at) = open.exits.binary_search(&unit)
        {
            open.exits.remove(at);
        }
    }

    /// Whether `unit` left the open field at its carrier's ramp ([`SiteRecord::exit`]).
    #[must_use]
    pub fn exited(&self, unit: ObjId) -> bool {
        self.promoted
            .as_ref()
            .is_some_and(|open| open.exits.binary_search(&unit).is_ok())
    }

    /// **Leave `unit` on the ground** (or move its entry): kept in unit order.
    ///
    /// # Errors
    ///
    /// [`SiteRefused::OffSite`]; [`SiteRefused::UnitsFull`] for a new entry past the bound.
    pub fn leave_unit(&mut self, unit: LeftUnit) -> Result<(), SiteRefused> {
        if !unit.pose.on_site(self.side) {
            return Err(SiteRefused::OffSite);
        }
        match self
            .units
            .binary_search_by_key(&unit.unit, |kept| kept.unit)
        {
            Ok(at) => {
                if let Some(slot) = self.units.get_mut(at) {
                    *slot = unit;
                }
            }
            Err(at) => {
                if self.units.len() >= MAX_LEFT_UNITS {
                    return Err(SiteRefused::UnitsFull);
                }
                self.units.insert(at, unit);
            }
        }
        Ok(())
    }

    /// **Take `unit` off the index** (a recovery, a tow, staff).
    ///
    /// # Errors
    ///
    /// [`SiteRefused::Absent`].
    pub fn take_unit(&mut self, unit: ObjId) -> Result<LeftUnit, SiteRefused> {
        let at = self
            .units
            .binary_search_by_key(&unit, |kept| kept.unit)
            .map_err(|_| SiteRefused::Absent)?;
        Ok(self.units.remove(at))
    }

    /// **Drop an object on the ground** and return its number. Past [`MAX_GROUND_OBJECTS`] the
    /// cap's **published rule** (doc 32 Q-CF-27) runs first: the two oldest remains (by the
    /// instant left, then the number) merge into the older one's number at their mass-weighted
    /// centroid — an unweighted midpoint when both are massless — with the masses and the merge
    /// counts summed, the wider footprint and the older instant; cargo and units are never
    /// merged or dropped, so a cap full of cargo refuses.
    ///
    /// # Errors
    ///
    /// [`SiteRefused::OffSite`], [`SiteRefused::Malformed`], [`SiteRefused::ObjectsFull`],
    /// [`SiteRefused::Exhausted`].
    pub fn drop_object(
        &mut self,
        pose: SitePose,
        footprint: u8,
        kind: GroundKind,
        at_ic: i64,
    ) -> Result<u32, SiteRefused> {
        if !pose.on_site(self.side) {
            return Err(SiteRefused::OffSite);
        }
        if !kind_ok(&kind) || !(1..=MAX_FOOTPRINT_CELLS).contains(&footprint) {
            return Err(SiteRefused::Malformed);
        }
        let id = self
            .next_object
            .checked_add(1)
            .ok_or(SiteRefused::Exhausted)?;
        if self.objects.len() >= MAX_GROUND_OBJECTS && !self.merge_oldest_remains() {
            return Err(SiteRefused::ObjectsFull);
        }
        self.next_object = id;
        self.objects.push(GroundObject {
            id,
            pose,
            footprint,
            kind,
            left_ic: at_ic,
        });
        Ok(id)
    }

    /// **Leave `remains` on the ground** (doc 36 cut GC.3; Q-36-18): a one-cell [`GroundKind::Remains`]
    /// of the hull with its mass, through [`SiteRecord::drop_object`] and its cap rule, and the
    /// hull off the unit index if it was on it. Returns the object's number.
    ///
    /// # Errors
    ///
    /// [`SiteRecord::drop_object`]'s, and then nothing changed.
    pub fn leave_remains(&mut self, remains: &LeftRemains) -> Result<u32, SiteRefused> {
        let id = self.drop_object(
            remains.pose,
            1,
            GroundKind::Remains {
                of: Some(remains.unit),
                mass_kg: remains.mass_kg,
                merged: 1,
            },
            remains.left_ic,
        )?;
        let _ = self.take_unit(remains.unit);
        // Doc 36 cut GC.4: remains are never towed; a tow either end of which fell ends.
        self.tows.end(remains.unit, remains.left_ic);
        Ok(id)
    }

    /// **Take object `id` off the ground** (a pickup, staff).
    ///
    /// # Errors
    ///
    /// [`SiteRefused::Absent`].
    pub fn take_object(&mut self, id: u32) -> Result<GroundObject, SiteRefused> {
        let at = self
            .objects
            .binary_search_by_key(&id, |kept| kept.id)
            .map_err(|_| SiteRefused::Absent)?;
        Ok(self.objects.remove(at))
    }

    /// Q-CF-27's merge: `false` when fewer than two remains lie here.
    fn merge_oldest_remains(&mut self) -> bool {
        let mut remains: Vec<(i64, u32)> = self
            .objects
            .iter()
            .filter(|object| matches!(object.kind, GroundKind::Remains { .. }))
            .map(|object| (object.left_ic, object.id))
            .collect();
        remains.sort_unstable();
        let (Some(&(_, older)), Some(&(_, newer))) = (remains.first(), remains.get(1)) else {
            return false;
        };
        let Ok(at) = self.objects.binary_search_by_key(&newer, |kept| kept.id) else {
            return false;
        };
        let gone = self.objects.remove(at);
        let Some(kept) = self.objects.iter_mut().find(|object| object.id == older) else {
            return false;
        };
        let (
            GroundKind::Remains {
                mass_kg: kept_kg,
                merged: kept_n,
                ..
            },
            GroundKind::Remains {
                mass_kg: gone_kg,
                merged: gone_n,
                ..
            },
        ) = (&mut kept.kind, &gone.kind)
        else {
            return false;
        };
        let (a, b) = (i128::from(*kept_kg), i128::from(*gone_kg));
        let mean = |p: i64, q: i64| -> i64 {
            let total = a + b;
            let value = if total == 0 {
                (i128::from(p) + i128::from(q)) / 2
            } else {
                (i128::from(p) * a + i128::from(q) * b) / total
            };
            i64::try_from(value).unwrap_or(p)
        };
        kept.pose = SitePose {
            x_cm: mean(kept.pose.x_cm, gone.pose.x_cm),
            y_cm: mean(kept.pose.y_cm, gone.pose.y_cm),
            heading_mdeg: kept.pose.heading_mdeg,
        };
        *kept_kg = kept_kg.saturating_add(*gone_kg);
        *kept_n = kept_n.saturating_add(*gone_n);
        kept.footprint = kept.footprint.max(gone.footprint);
        kept.left_ic = kept.left_ic.min(gone.left_ic);
        true
    }

    /// **The record's own invariants** (the family's validator calls it): the schema; a promotion
    /// is the record's ordinal; units strictly increasing by unit, at most [`MAX_LEFT_UNITS`];
    /// objects strictly increasing by id, at most [`MAX_GROUND_OBJECTS`], none past
    /// `next_object`; every pose on the site; every object well formed.
    ///
    /// # Errors
    ///
    /// The first invariant broken, as a sentence.
    pub fn check(&self) -> Result<(), String> {
        if self.schema != SITE_RECORD_SCHEMA {
            return Err(format!(
                "a site record is schema {SITE_RECORD_SCHEMA}, not {}",
                self.schema
            ));
        }
        if !(1..=MAX_SITE_CELLS).contains(&self.side) {
            return Err(format!(
                "a site is 1 to {MAX_SITE_CELLS} cells a side, not {}",
                self.side
            ));
        }
        if let Some(open) = &self.promoted
            && (open.ordinal != self.ordinal || open.ordinal == 0)
        {
            return Err("an open field is the site's last ordinal".to_owned());
        }
        if let Some(open) = &self.promoted
            && (open.settled.len() > usize::try_from(FIELD_MAX_UNITS).unwrap_or(usize::MAX)
                || open.settled.windows(2).any(|pair| match pair {
                    [a, b] => a.tv >= b.tv,
                    _ => false,
                })
                || open.settled.iter().any(|rig| !rig.pose.on_site(self.side)))
        {
            return Err(
                "a promotion settles at most the field cap of rigs, in order, on the site's ground"
                    .to_owned(),
            );
        }
        if let Some(open) = &self.promoted
            && (open.exits.len() > usize::try_from(FIELD_MAX_UNITS).unwrap_or(usize::MAX)
                || open.exits.windows(2).any(|pair| match pair {
                    [a, b] => a >= b,
                    _ => false,
                }))
        {
            return Err("a field's exits are at most the field cap of units, in order".to_owned());
        }
        if self.pending.len() > usize::try_from(FIELD_MAX_UNITS).unwrap_or(usize::MAX)
            || self.pending.windows(2).any(|pair| match pair {
                [a, b] => a.hull >= b.hull,
                _ => false,
            })
        {
            return Err(
                "a site's pending launches are at most the field cap of hulls, in order".to_owned(),
            );
        }
        if self.units.len() > MAX_LEFT_UNITS {
            return Err(format!(
                "a site record indexes at most {MAX_LEFT_UNITS} units"
            ));
        }
        if self.units.windows(2).any(|pair| match pair {
            [a, b] => a.unit >= b.unit,
            _ => false,
        }) {
            return Err("a site record's units are in strictly increasing order".to_owned());
        }
        if self.objects.len() > MAX_GROUND_OBJECTS {
            return Err(format!(
                "a site record keeps at most {MAX_GROUND_OBJECTS} objects"
            ));
        }
        if self.objects.windows(2).any(|pair| match pair {
            [a, b] => a.id >= b.id,
            _ => false,
        }) {
            return Err("a site record's objects are in strictly increasing order".to_owned());
        }
        if self
            .objects
            .iter()
            .any(|object| object.id == 0 || object.id > self.next_object)
        {
            return Err("an object's number is one the record issued".to_owned());
        }
        if self.units.iter().any(|unit| !unit.pose.on_site(self.side))
            || self
                .objects
                .iter()
                .any(|object| !object.pose.on_site(self.side))
        {
            return Err("every pose on a site record is on the site's ground".to_owned());
        }
        if self.objects.iter().any(|object| {
            !kind_ok(&object.kind) || !(1..=MAX_FOOTPRINT_CELLS).contains(&object.footprint)
        }) {
            return Err("an object on a site record is malformed".to_owned());
        }
        if self.known.len() > MAX_KNOWN_PRINCIPALS
            || self.known.windows(2).any(|pair| match pair {
                [a, b] => a.principal >= b.principal,
                _ => false,
            })
            || self.known.iter().any(|row| {
                row.items.is_empty()
                    || row.items.len() > MAX_KNOWN_ITEMS
                    || row.items.iter().any(|item| !item.cell_on_site(self.side))
            })
        {
            return Err(format!(
                "a site record remembers for at most {MAX_KNOWN_PRINCIPALS} principals, in order, \
                 each 1 to {MAX_KNOWN_ITEMS} things on the site's ground"
            ));
        }
        self.tows.check()?;
        if self.custody.len() > crate::surface::salvage::MAX_CUSTODY
            || self.custody.windows(2).any(|pair| match pair {
                [a, b] => a.hull >= b.hull,
                _ => false,
            })
        {
            return Err(format!(
                "a site record keeps at most {} custody records, one a hull, in order",
                crate::surface::salvage::MAX_CUSTODY
            ));
        }
        if self.unlawful.len() > crate::surface::claim::MAX_UNLAWFUL {
            return Err(format!(
                "a site record's evidence log keeps at most {} entries",
                crate::surface::claim::MAX_UNLAWFUL
            ));
        }
        if self.proven_unlawful.len() > crate::surface::claim::MAX_UNLAWFUL {
            return Err(format!(
                "a site record keeps at most {} proven evidence marks",
                crate::surface::claim::MAX_UNLAWFUL
            ));
        }
        if self.land_grants.len() > crate::surface::claim::MAX_SITE_LAND_GRANTS {
            return Err(format!(
                "a site record keeps at most {} recovery delegations",
                crate::surface::claim::MAX_SITE_LAND_GRANTS
            ));
        }
        if self.consent_asks.len() > crate::surface::claim::MAX_SITE_LAND_GRANTS {
            return Err(format!(
                "a site record keeps at most {} consent asks",
                crate::surface::claim::MAX_SITE_LAND_GRANTS
            ));
        }
        if self.custody.iter().any(|row| {
            row.evidence.len() > crate::surface::claim::MAX_EVIDENCE
                || row.told.len() > crate::surface::claim::MAX_TOLD
                || row.pin.as_ref().is_some_and(|pin| {
                    pin.witnesses.len() > crate::surface::claim::MAX_WITNESSES
                        || pin.answerers.len() > crate::surface::claim::MAX_WITNESSES
                })
                || row.at_risk.len() > crate::surface::claim::MAX_AT_RISK
                || row.file.as_ref().is_some_and(|file| {
                    file.documented_repairs_at_risk.len() > crate::surface::claim::MAX_AT_RISK
                })
        }) {
            return Err(
                "a custody record's evidence, notices and witnesses are bounded".to_owned(),
            );
        }
        Ok(())
    }
}

/// A crate names `1..=`[`MAX_MANIFEST_GOODS`] goods, each at least 1; remains merge at least once.
fn kind_ok(kind: &GroundKind) -> bool {
    match kind {
        GroundKind::Remains { merged, .. } => *merged >= 1,
        GroundKind::Cargo { manifest, .. } => {
            !manifest.is_empty()
                && manifest.len() <= MAX_MANIFEST_GOODS
                && manifest.values().all(|qty| *qty >= 1)
        }
    }
}

// ---- the surface's refusal ------------------------------------------------------------------

/// **The surface act's refusal on a promoted site** (doc 32 Q-CF-30): `{site}`, `{ordinal}` —
/// the fight named, never who marked whom (Q-CF-7).
pub const FIELD_OPEN: &str =
    "Field {ordinal} is being fought on {site}. Surface work there waits until it settles.";
/// **A launch inside its carrier's launch cycle** (doc 40 cut FR.3; Q-40-19, replacing CF.2's
/// `FIELD_LAUNCH`): `{site}`, `{ordinal}`, `{carrier}`, `{seconds}` the wall seconds left. A
/// carrier puts one hull down into a running field a cycle, so a bay cannot pour.
pub const LAUNCH_CYCLE: &str = "Field {ordinal} is being fought on {site}, and the {carrier} \
     puts one hull down into it a cycle: the next can launch in {seconds} s.";
/// The start's message for the same refusal (the prepare cannot name the site's display name).
pub const FIELD_OPEN_CODE: &str = "a field is being fought on that site; surface work waits";
/// `+tv/map`'s line on a promoted site: `{site}`, `{ordinal}`.
pub const MAP_FIELD_OPEN: &str =
    "Field {ordinal} is open on {site}: no surface work until it settles.";

/// **The field open on `site`, if any**, through any reader of the family.
pub(crate) fn open_field<E>(
    read: impl FnOnce(&SiteKey) -> Result<Option<SiteRecord>, E>,
    site: &CanonicalId,
) -> Result<Option<FieldId>, E> {
    open_field_except(read, site, None)
}

/// **[`open_field`], passing the one act a promoted site still takes** (doc 32 cut CF.5;
/// Q-CF-18): with `recover` naming a unit that left the open field at its carrier's ramp
/// ([`SiteRecord::exited`]), the field does not hold that unit's recover into its bay.
pub(crate) fn open_field_except<E>(
    read: impl FnOnce(&SiteKey) -> Result<Option<SiteRecord>, E>,
    site: &CanonicalId,
    recover: Option<ObjId>,
) -> Result<Option<FieldId>, E> {
    let key = SiteKey(site.clone());
    Ok(read(&key)?
        .filter(|record| record.key() == key)
        .filter(|record| recover.is_none_or(|unit| !record.exited(unit)))
        .and_then(|record| record.open_field()))
}

/// **A unit leaving the site under its own power** (doc 36 cut GC.0; Q-36-17): the site's record
/// with `unit` taken off its index ([`SiteRecord::take_unit`]), when it listed it, for the
/// leaving commit to write beside its own rows (a rig's recover, a DT recover). A recovered unit
/// still listed would mislead a second visitor. `None` when there is nothing to write.
#[must_use]
pub(crate) fn left_under_own_power(record: Option<&SiteRecord>, unit: ObjId) -> Option<SiteRecord> {
    let mut record = record?.clone();
    record.take_unit(unit).ok()?;
    Some(record)
}

/// **The player's line for a promoted site** ([`FIELD_OPEN`]).
#[must_use]
pub fn promoted_refusal(field: &FieldId, site_name: &str) -> String {
    FIELD_OPEN
        .replace("{ordinal}", &field.ordinal.to_string())
        .replace("{site}", site_name)
}

/// **The command's gate** (doc 32 Q-CF-30): a `+tv` act, drive, mining run or unload on a rig
/// whose hull is settled on a promoted site is refused with [`FIELD_OPEN`] before it is planned.
/// A hull not on a site, or the family unreadable, passes: the start's prepare reads the record
/// again and refuses there.
///
/// # Errors
///
/// The [`FIELD_OPEN`] line.
pub(crate) fn field_gate(ctx: &mush_core::Ctx<'_>, hull: ObjId) -> Result<(), mush_core::CmdError> {
    field_gate_except(ctx, hull, None)
}

/// **[`field_gate`], passing a recover of a unit that left the field at the ramp** (doc 32 cut
/// CF.5; [`open_field_except`]).
///
/// # Errors
///
/// The [`FIELD_OPEN`] line.
pub(crate) fn field_gate_except(
    ctx: &mush_core::Ctx<'_>,
    hull: ObjId,
    recover: Option<ObjId>,
) -> Result<(), mush_core::CmdError> {
    let Some((entry, _)) = crate::surface::hull_home(ctx.w, hull) else {
        return Ok(());
    };
    let Some(handles) = ctx.w.module_state::<crate::port::families::PortHandles>() else {
        return Ok(());
    };
    let field = open_field_except(
        |key| {
            ctx.action_state(&handles.families.sites, key)
                .map(|found| found.cloned())
        },
        &entry,
        recover,
    )
    .ok()
    .flatten();
    match field {
        Some(field) => Err(mush_core::CmdError::msg(promoted_refusal(
            &field,
            &crate::surface::act::site_name(ctx.w, &entry),
        ))),
        None => Ok(()),
    }
}

// ---- the staff fixture: tacsim_site_record ----------------------------------------------------

/// The staff fixture's action (doc 32 cut CF.1).
pub const SITE_RECORD_ACTION: &str = "tacsim_site_record";
/// Its outcome.
pub const SITE_RECORD_OUTCOME: &str = "tacsim_site_record_result";
/// Its idempotency namespace: `tacsim.site/{actor}/{site}/{op}/{now_ic}/{serial}`, the serial
/// folded from the record as the command read it ([`fixture_key`]).
pub const SITE_KEY_PREFIX: &str = "tacsim.site/";
/// The fixture's operations.
pub const SITE_OPS: [&str; 6] = ["leave", "drop", "take", "remove", "promote", "demote"];

/// **`tacsim_site_record`** — the staff fixture over the site record (doc 32 cut CF.1): leave a
/// unit, drop remains or a crate, take either away, open or close the promoted flag. Offered to
/// staff only, self-scoped; its offer fixes the instant and the lane's sites. Never a player act
/// and never a field host: the flag it sets has no field behind it.
pub(crate) struct SiteRecordProvider {
    pub action: DefinitionRef,
    pub outcome: DefinitionRef,
    pub sites: StateFamilyHandle<SiteKey, SiteRecord>,
}

fn invalid(message: &'static str) -> ActionError {
    port_error(ActionErrorCode::InvalidRequest, message)
}

fn rejected(message: &'static str) -> ActionError {
    port_error(ActionErrorCode::ProviderRejected, message)
}

/// The invocation's parameters: self-scoped, no targets, an object.
fn site_parameters(invocation: &ActionInvocation) -> Result<&Map<String, Value>, ActionError> {
    if invocation.subject() != &mush_core::PerceivedRef::SelfActor
        || !invocation.targets().is_empty()
    {
        return Err(invalid(
            "a site record write is self-scoped and takes no targets",
        ));
    }
    invocation
        .parameters()
        .as_object()
        .ok_or_else(|| invalid("a site record write names a site and an operation"))
}

/// An integer parameter.
fn int(parameters: &Map<String, Value>, name: &str) -> Option<i64> {
    parameters.get(name).and_then(Value::as_i64)
}

/// The pose a write names: `x`, `y` cells and an optional `heading` in millidegrees.
fn pose_of(parameters: &Map<String, Value>) -> Result<SitePose, ActionError> {
    let (Some(x), Some(y)) = (int(parameters, "x"), int(parameters, "y")) else {
        return Err(invalid("a site record write names a cell"));
    };
    let mut pose = SitePose::at_cell(x, y);
    pose.heading_mdeg = int(parameters, "heading")
        .and_then(|h| u32::try_from(h).ok())
        .unwrap_or(0);
    Ok(pose)
}

/// The `n`th unit-or-object parameter.
fn obj_of(parameters: &Map<String, Value>, name: &str) -> Result<u32, ActionError> {
    int(parameters, name)
        .and_then(|n| u32::try_from(n).ok())
        .ok_or_else(|| invalid("a site record write names its unit or object by number"))
}

/// **The write `op` applies to `record`** (pure; the prepare's body).
///
/// # Errors
///
/// The refusal, as the prepare reports it.
pub(crate) fn apply(
    record: &mut SiteRecord,
    op: &str,
    parameters: &Map<String, Value>,
    (actor, now): (ObjId, i64),
) -> Result<String, ActionError> {
    let refused = |why: SiteRefused| rejected(why.sentence());
    match op {
        "leave" => {
            let unit = ObjId(obj_of(parameters, "unit")?);
            let condition = parameters
                .get("condition")
                .and_then(Value::as_str)
                .and_then(LeftCondition::from_word)
                .ok_or_else(|| invalid("a left unit is a casualty or a wreck"))?;
            record
                .leave_unit(LeftUnit {
                    unit,
                    pose: pose_of(parameters)?,
                    condition,
                    epoch: None,
                    left_ic: now,
                })
                .map_err(refused)?;
            Ok(format!("{} #{} left", condition.word(), unit.0))
        }
        "drop" => {
            let footprint = int(parameters, "footprint")
                .and_then(|n| u8::try_from(n).ok())
                .unwrap_or(1);
            let kind = match parameters.get("kind").and_then(Value::as_str) {
                Some("remains") => GroundKind::Remains {
                    of: int(parameters, "unit")
                        .and_then(|n| u32::try_from(n).ok())
                        .map(ObjId),
                    mass_kg: int(parameters, "mass")
                        .and_then(|n| u64::try_from(n).ok())
                        .unwrap_or(0),
                    merged: 1,
                },
                Some("cargo") => {
                    let good = parameters
                        .get("good")
                        .and_then(Value::as_str)
                        .and_then(|text| CanonicalId::new(text).ok())
                        .ok_or_else(|| invalid("a crate names its good"))?;
                    let qty = int(parameters, "qty")
                        .and_then(|n| u64::try_from(n).ok())
                        .ok_or_else(|| invalid("a crate names its quantity"))?;
                    GroundKind::Cargo {
                        manifest: BTreeMap::from([(good, qty)]),
                        from: None,
                    }
                }
                _ => return Err(invalid("a dropped object is remains or cargo")),
            };
            let word = kind.word();
            let id = record
                .drop_object(pose_of(parameters)?, footprint, kind, now)
                .map_err(refused)?;
            Ok(format!("{word} {id} dropped"))
        }
        "take" => {
            let unit = record
                .take_unit(ObjId(obj_of(parameters, "unit")?))
                .map_err(refused)?;
            Ok(format!("{} #{} taken", unit.condition.word(), unit.unit.0))
        }
        "remove" => {
            let object = record
                .take_object(obj_of(parameters, "object")?)
                .map_err(refused)?;
            Ok(format!("{} {} removed", object.kind.word(), object.id))
        }
        "promote" => {
            let field = record
                .promote(now, PromotedBy::Staff { staff: actor })
                .map_err(refused)?;
            Ok(format!("field {} opened", field.ordinal))
        }
        "demote" => {
            let units = record.units.clone();
            let field = record.demote(now, units).map_err(refused)?;
            Ok(format!("field {} closed", field.ordinal))
        }
        _ => Err(invalid("that is not a site record operation")),
    }
}

impl ActionProvider for SiteRecordProvider {
    fn validate_invocation(&self, invocation: &ActionInvocation) -> Result<(), ActionError> {
        let parameters = site_parameters(invocation)?;
        parameters
            .get("site")
            .and_then(Value::as_str)
            .and_then(SiteKey::parse)
            .ok_or_else(|| invalid("a site record write names a site"))?;
        parameters
            .get("op")
            .and_then(Value::as_str)
            .filter(|op| SITE_OPS.contains(op))
            .ok_or_else(|| invalid("that is not a site record operation"))?;
        Ok(())
    }

    fn project_offer(
        &self,
        action: &DefinitionRef,
        query: &mush_core::LegalActionQuery,
        engine: &mush_core::Engine,
    ) -> Result<Option<ProviderOfferDraft>, ActionError> {
        if !crate::surface::act::self_query(action, &self.action, query) {
            return Ok(None);
        }
        let w: &World = &engine.world;
        if !w
            .module_state::<crate::TacsimStore>()
            .is_some_and(crate::TacsimStore::enabled)
            || !crate::commands::is_staff(w, query.actor())
        {
            return Ok(None);
        }
        let lane = crate::surface::chart::lane_sites(w);
        let sites: Vec<String> = lane.iter().map(|site| site.entry.to_string()).collect();
        if sites.is_empty() {
            return Ok(None);
        }
        // Doc 32 cut S.0: the widest lane site's last cell; the record holds each to its own.
        let cell = lane
            .iter()
            .map(|site| site_side_or_default(w, &site.entry))
            .max()
            .map_or(i64::from(SITE_CELLS), i64::from)
            - 1;
        let integer =
            |minimum: i64, maximum: i64| ProjectedParameterKind::Integer { minimum, maximum };
        let parameters = vec![
            crate::surface::act::parameter(
                "site",
                true,
                ProjectedParameterKind::Choice { choices: sites },
            )?,
            crate::surface::act::parameter(
                "op",
                true,
                ProjectedParameterKind::Choice {
                    choices: SITE_OPS.iter().map(|op| (*op).to_owned()).collect(),
                },
            )?,
            crate::surface::act::parameter("x", false, integer(0, cell))?,
            crate::surface::act::parameter("y", false, integer(0, cell))?,
            crate::surface::act::parameter("heading", false, integer(0, 359_999))?,
            crate::surface::act::parameter("unit", false, integer(1, i64::from(u32::MAX)))?,
            crate::surface::act::parameter("object", false, integer(1, i64::from(u32::MAX)))?,
            crate::surface::act::parameter(
                "condition",
                false,
                ProjectedParameterKind::Choice {
                    choices: vec!["casualty".to_owned(), "wreck".to_owned()],
                },
            )?,
            crate::surface::act::parameter(
                "kind",
                false,
                ProjectedParameterKind::Choice {
                    choices: vec!["remains".to_owned(), "cargo".to_owned()],
                },
            )?,
            crate::surface::act::parameter(
                "good",
                false,
                ProjectedParameterKind::Text { maximum_bytes: 64 },
            )?,
            crate::surface::act::parameter("qty", false, integer(1, i64::from(u32::MAX)))?,
            crate::surface::act::parameter("mass", false, integer(0, i64::from(u32::MAX)))?,
            crate::surface::act::parameter(
                "footprint",
                false,
                integer(1, i64::from(MAX_FOOTPRINT_CELLS)),
            )?,
        ];
        let mut fixed = json!({ "now": w.world_ic_now().at });
        fix_sides(w, &mut fixed);
        crate::surface::act::offer_draft(
            action,
            engine,
            fixed,
            parameters,
            (
                "tacsim-site-record",
                "Edit a site record",
                "Staff fixture: leave units and objects on a site's ground, or flag it promoted.",
            ),
        )
        .map(Some)
    }

    fn prepare_authoritative(
        &self,
        invocation: &ActionInvocation,
        txn: &mut ActionTxn<'_>,
    ) -> Result<AuthoritativeActionOutput, ActionError> {
        self.validate_invocation(invocation)?;
        let parameters = site_parameters(invocation)?;
        let now = int(parameters, "now")
            .ok_or_else(|| invalid("a site record write's offer fixes the instant"))?;
        let key = parameters
            .get("site")
            .and_then(Value::as_str)
            .and_then(SiteKey::parse)
            .ok_or_else(|| invalid("a site record write names a site"))?;
        let op = parameters
            .get("op")
            .and_then(Value::as_str)
            .ok_or_else(|| invalid("that is not a site record operation"))?;
        let integrity = |message: &'static str| port_error(ActionErrorCode::Integrity, message);
        let found = txn
            .get(&self.sites, &key)
            .map_err(|_| integrity("the site records are unavailable"))?
            .cloned();
        if found.as_ref().is_some_and(|record| record.key() != key) {
            return Err(integrity("a site record disagrees with its own key"));
        }
        let existed = found.is_some();
        let mut record = found.unwrap_or_else(|| fixed_record(parameters, &key.0));
        let said = apply(&mut record, op, parameters, (invocation.actor(), now))?;
        record
            .check()
            .map_err(|_| integrity("the site record is out of bounds"))?;
        if record.is_blank() {
            if existed {
                txn.remove(&self.sites, &key)
                    .map_err(|_| integrity("the site record did not stage"))?;
            }
        } else if existed {
            txn.replace(&self.sites, &key, record)
                .map_err(|_| integrity("the site record did not stage"))?;
        } else {
            txn.insert(&self.sites, &key, record)
                .map_err(|_| integrity("the site record did not stage"))?;
        }
        let outcome = RulesValue::new(
            self.outcome.clone(),
            json!({ "actor": invocation.actor().0, "site": key.key_text(), "said": said }),
        )
        .map_err(|_| {
            port_error(
                ActionErrorCode::BoundsExceeded,
                "the site record's outcome exceeds canonical bounds",
            )
        })?;
        Ok(AuthoritativeActionOutput::new(outcome)
            .with_eligible_witnesses(vec![invocation.principal().clone()]))
    }
}

// ---- the staff command: @tacsim/site ---------------------------------------------------------

/// The one usage line of `@tacsim/site`.
pub const SITE_USAGE: &str = "Usage: @tacsim/site <site> | <site> leave #<unit> casualty|wreck <x>,<y> \
     | <site> drop crate <qty> <good> <x>,<y> | <site> drop remains <x>,<y> [<kg>] [#<unit>] \
     | <site> take #<unit> | <site> remove <n> | <site> promote | <site> demote";

/// **The fixture's idempotency key**: one write a staff member, a site, an op, an IC instant and
/// a serial folded from the record the command read, so two different writes in one IC second
/// never share a key.
#[must_use]
pub fn fixture_key(
    actor: ObjId,
    site: &CanonicalId,
    op: &str,
    now_ic: i64,
    serial: u64,
) -> Option<mush_core::IdempotencyKeyText> {
    mush_core::IdempotencyKeyText::parse_canonical(format!(
        "{SITE_KEY_PREFIX}{}/{site}/{op}/{now_ic}/{serial}",
        actor.0
    ))
    .ok()
}

/// **Take `unit` off `site`'s index once it has left the ground** (doc 36a lane 3, P1-11): a
/// carrier that lifts is no casualty where it stood, so its row goes with it. The write is the
/// record's own `take` op, submitted as the system's staff hand (`GOD`) under a key folded from
/// the unit, so it never collides with a staff member's `take` in the same IC second. Nothing is
/// submitted for a unit the record does not index.
pub(crate) fn take_off_index(ctx: &mut mush_core::Ctx<'_>, site: &CanonicalId, unit: ObjId) {
    let Some(record) = crate::field::close::site_record(ctx, site) else {
        return;
    };
    if !record.units.iter().any(|row| row.unit == unit) {
        return;
    }
    let Some(action) = ctx
        .w
        .module_state::<crate::port::families::PortHandles>()
        .and_then(|handles| handles.site_record.clone())
    else {
        return;
    };
    let now = ctx.w.world_ic_now().at;
    let serial = serial_of(Some(&record)) ^ (u64::from(unit.0) << 48);
    let Some(key) = fixture_key(mush_core::GOD, site, "take", now, serial) else {
        return;
    };
    let saved = ctx.actor;
    ctx.actor = mush_core::GOD;
    ctx.submit_authoritative(
        action,
        mush_core::PerceivedRef::SelfActor,
        Vec::new(),
        json!({ "site": site.to_string(), "op": "take", "unit": unit.0 }),
        key,
    );
    ctx.actor = saved;
    tracing::info!(site = %site, unit = unit.0, "tacsim: a lifted carrier is taken off the site's index");
}

/// The record's serial for [`fixture_key`]: its ordinal, issued objects and index size, folded.
fn serial_of(record: Option<&SiteRecord>) -> u64 {
    record.map_or(0, |record| {
        (u64::from(record.ordinal) << 40)
            ^ (u64::from(record.next_object) << 16)
            ^ u64::try_from(record.units.len()).unwrap_or(0)
            ^ u64::from(record.promoted.is_some())
    })
}

/// `#<n>`, strictly.
fn hash_object(word: Option<&str>) -> Option<u32> {
    word.and_then(|word| word.strip_prefix('#'))
        .and_then(crate::port::families::strict_decimal_u32)
}

/// **A site's side, for a writer with the world in reach** (doc 32 cut S.0, §18): the region's
/// extent ([`crate::surface::chart::site_side`]), else the shipped default — a site whose region
/// does not form never composites a field to write from.
pub(crate) fn site_side_or_default(w: &World, site: &CanonicalId) -> u16 {
    crate::surface::chart::site_side(w, site).unwrap_or(SITE_CELLS)
}

/// **An empty record for `site`, at its own side** ([`site_side_or_default`]).
pub(crate) fn fresh_record(w: &World, site: &CanonicalId) -> SiteRecord {
    SiteRecord::with_side(site.clone(), site_side_or_default(w, site))
}

/// **The offer's `sides`** (doc 32 cut S.0, §18): each lane site whose side is not the shipped
/// default, by entry, so a prepare (which reads no world) builds a fresh record at its site's
/// side ([`fixed_record`]). Inserted into `fixed` only when one differs, so an offer over the
/// shipped 256 sites is byte-identical to CF.7's.
pub(crate) fn fix_sides(w: &World, fixed: &mut Value) {
    let sides: Map<String, Value> = crate::surface::chart::lane_sites(w)
        .into_iter()
        .filter_map(|site| {
            let side = site_side_or_default(w, &site.entry);
            (side != SITE_CELLS).then(|| (site.entry.to_string(), json!(side)))
        })
        .collect();
    if let (false, Some(fixed)) = (sides.is_empty(), fixed.as_object_mut()) {
        fixed.insert("sides".to_owned(), Value::Object(sides));
    }
}

/// **A fresh record at the side the offer fixed** ([`fix_sides`]), the shipped side when it
/// names none for `site`.
pub(crate) fn fixed_record(parameters: &Map<String, Value>, site: &CanonicalId) -> SiteRecord {
    let side = parameters
        .get("sides")
        .and_then(|sides| sides.get(site.as_str()))
        .and_then(Value::as_u64)
        .and_then(|side| u16::try_from(side).ok())
        .unwrap_or(SITE_CELLS);
    SiteRecord::with_side(site.clone(), side)
}

/// `<x>,<y>`, each on a site's grid of `side` cells a side.
fn cell_word(word: Option<&str>, side: u16) -> Option<(i64, i64)> {
    let (x, y) = word?.split_once(',')?;
    let side = i64::from(side);
    let x: i64 = x.trim().parse().ok().filter(|x| (0..side).contains(x))?;
    let y: i64 = y.trim().parse().ok().filter(|y| (0..side).contains(y))?;
    Some((x, y))
}

/// **The whole record, staff truth** (`@tacsim/site <site>`): never a player's view (Q-CF-28).
/// A casualty `yielded` names is marked *yielded* (doc 42b cut SU.3, Q-42b-13).
#[must_use]
pub fn record_lines(
    w: &World,
    name: &str,
    site: &CanonicalId,
    record: Option<&SiteRecord>,
    yielded: &dyn Fn(ObjId) -> bool,
) -> Vec<String> {
    let Some(record) = record else {
        return vec![format!(
            "Site record of {name} ({site}): no field yet, nothing on the ground."
        )];
    };
    let field = match (&record.promoted, record.demoted_ic) {
        (Some(open), _) => format!(
            "field {} open since IC {} ({})",
            open.ordinal,
            open.at_ic,
            open.by.words()
        ),
        (None, Some(at)) => format!(
            "no field open; {} so far, the last closed at IC {at}",
            record.ordinal
        ),
        (None, None) => format!("no field open; {} so far", record.ordinal),
    };
    let mut lines = vec![format!("Site record of {name} ({site}): {field}.")];
    if record.units.is_empty() {
        lines.push("Units left: none.".to_owned());
    }
    for unit in &record.units {
        let (x, y) = unit.pose.cell();
        lines.push(format!(
            "Unit #{}: {}{} at ({x}, {y}), left at IC {}{}.",
            unit.unit.0,
            unit.condition.word(),
            if yielded(unit.unit) { ", yielded" } else { "" },
            unit.left_ic,
            unit.epoch
                .map_or_else(String::new, |epoch| format!(", epoch {epoch} open"))
        ));
    }
    if record.objects.is_empty() {
        lines.push("Objects: none.".to_owned());
    }
    for object in &record.objects {
        let (x, y) = object.pose.cell();
        lines.push(format!(
            "Object {}: {} at ({x}, {y}), {} cells a side, left at IC {}.",
            object.id,
            object_words(w, &object.kind),
            object.footprint,
            object.left_ic
        ));
    }
    lines
}

/// What an object is, in words: `remains, 40 t` or `a crate with 2 of metal ore, run-of-mine`.
#[must_use]
pub fn object_words(w: &World, kind: &GroundKind) -> String {
    match kind {
        GroundKind::Remains {
            mass_kg, merged, ..
        } => format!(
            "remains, {} t{}",
            mass_kg / 1_000,
            if *merged > 1 {
                format!(", {merged} merged")
            } else {
                String::new()
            }
        ),
        GroundKind::Cargo { manifest, .. } => format!(
            "a crate with {}",
            manifest
                .iter()
                .map(|(good, qty)| crate::services::haul::units_of(w, *qty, good))
                .collect::<Vec<_>>()
                .join("; ")
        ),
    }
}

/// **`@tacsim/site`** (doc 32 cut CF.1; staff, the caller gates): show a site's record, or submit
/// one fixture write through `tacsim_site_record`. The committed result is the record; the command
/// promises nothing before the prepare.
///
/// # Errors
///
/// The usage line, a site that is not the lane's, a unit with no tactics record, or the fixture
/// unregistered.
pub(crate) fn command(ctx: &mut mush_core::Ctx<'_>) -> Result<(), mush_core::CmdError> {
    use mush_core::CmdError;
    let usage = || CmdError::msg(SITE_USAGE);
    let raw = ctx.args.raw().to_owned();
    let mut words = raw.split_whitespace();
    let site = words
        .next()
        .and_then(|word| CanonicalId::new(word).ok())
        .ok_or_else(usage)?;
    if !crate::surface::chart::lane_sites(ctx.w)
        .iter()
        .any(|lane| lane.entry == site)
    {
        return Err(CmdError::msg(format!("{site} is not a site on the lane.")));
    }
    let side = site_side_or_default(ctx.w, &site);
    let handles = ctx
        .w
        .module_state::<crate::port::families::PortHandles>()
        .cloned()
        .ok_or_else(|| CmdError::msg("The site records are unavailable."))?;
    let key = SiteKey(site.clone());
    let record = ctx
        .action_state(&handles.families.sites, &key)
        .map_err(|error| CmdError::msg(error.to_string()))?
        .cloned()
        .filter(|record| record.key() == key);
    let name = crate::surface::act::site_name(ctx.w, &site);
    let Some(op) = words.next() else {
        let yielded = |unit: ObjId| crate::field::raiders::yielded(ctx.w, unit);
        for line in record_lines(ctx.w, &name, &site, record.as_ref(), &yielded) {
            ctx.out.sys_to_actor(ctx.actor, "tacsim", line);
        }
        return Ok(());
    };
    let mut fields: Vec<(&str, Value)> = Vec::new();
    match op {
        "leave" => {
            let unit = hash_object(words.next()).ok_or_else(usage)?;
            let condition = words
                .next()
                .and_then(LeftCondition::from_word)
                .ok_or_else(usage)?;
            let (x, y) = cell_word(words.next(), side).ok_or_else(usage)?;
            if mush_tactics::module::unit_of(ctx.w, ObjId(unit)).is_none() {
                return Err(CmdError::msg(format!(
                    "#{unit} has no tactical unit record."
                )));
            }
            fields.extend([
                ("unit", json!(unit)),
                ("condition", json!(condition.word())),
                ("x", json!(x)),
                ("y", json!(y)),
            ]);
        }
        "drop" => match words.next() {
            Some("crate") => {
                let qty: u64 = words
                    .next()
                    .and_then(|word| word.parse().ok())
                    .filter(|qty| *qty >= 1)
                    .ok_or_else(usage)?;
                let good = words
                    .next()
                    .and_then(|word| CanonicalId::new(word).ok())
                    .ok_or_else(usage)?;
                let (x, y) = cell_word(words.next(), side).ok_or_else(usage)?;
                fields.extend([
                    ("kind", json!("cargo")),
                    ("qty", json!(qty)),
                    ("good", json!(good.to_string())),
                    ("x", json!(x)),
                    ("y", json!(y)),
                ]);
            }
            Some("remains") => {
                let (x, y) = cell_word(words.next(), side).ok_or_else(usage)?;
                let kg: u64 = match words.next() {
                    None => 0,
                    Some(word) => word.parse().map_err(|_| usage())?,
                };
                fields.extend([
                    ("kind", json!("remains")),
                    ("mass", json!(kg)),
                    ("x", json!(x)),
                    ("y", json!(y)),
                ]);
                // Doc 36 cut GC.6: the hull the remains are of, so a gate can scrap titled ones.
                if let Some(word) = words.next() {
                    fields.push(("unit", json!(hash_object(Some(word)).ok_or_else(usage)?)));
                }
            }
            _ => return Err(usage()),
        },
        "take" => {
            let unit = hash_object(words.next()).ok_or_else(usage)?;
            fields.push(("unit", json!(unit)));
        }
        "remove" => {
            let n = words
                .next()
                .and_then(crate::port::families::strict_decimal_u32)
                .ok_or_else(usage)?;
            fields.push(("object", json!(n)));
        }
        "promote" | "demote" => {}
        _ => return Err(usage()),
    }
    if words.next().is_some() {
        return Err(usage());
    }
    let mut parameters = Map::new();
    parameters.insert("site".to_owned(), json!(site.to_string()));
    parameters.insert("op".to_owned(), json!(op));
    for (name, value) in fields {
        parameters.insert(name.to_owned(), value);
    }
    let action = handles
        .site_record
        .clone()
        .ok_or_else(|| CmdError::msg("The site record fixture is unavailable."))?;
    let now = ctx.w.world_ic_now().at;
    let key = fixture_key(ctx.actor, &site, op, now, serial_of(record.as_ref()))
        .ok_or_else(|| CmdError::msg("The site record key is unavailable."))?;
    ctx.submit_authoritative(
        action,
        mush_core::PerceivedRef::SelfActor,
        Vec::new(),
        Value::Object(parameters),
        key,
    );
    ctx.out.info(
        ctx.actor,
        format!("Site record write requested: {op} on {name}. Its committed result is the record."),
    );
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn cid(text: &str) -> CanonicalId {
        CanonicalId::new(text).unwrap_or_else(|_| panic!("{text} is canonical"))
    }

    fn record() -> SiteRecord {
        SiteRecord::new(cid("ahuna_port"))
    }

    fn remains(mass_kg: u64) -> GroundKind {
        GroundKind::Remains {
            of: None,
            mass_kg,
            merged: 1,
        }
    }

    fn crate_of(good: &str, qty: u64) -> GroundKind {
        GroundKind::Cargo {
            manifest: BTreeMap::from([(cid(good), qty)]),
            from: None,
        }
    }

    fn left(unit: u32, x: i64, y: i64, condition: LeftCondition) -> LeftUnit {
        LeftUnit {
            unit: ObjId(unit),
            pose: SitePose::at_cell(x, y),
            condition,
            epoch: Some(SortieId::ic(ObjId(unit), 1_000)),
            left_ic: 2_000,
        }
    }

    /// **The record round-trips strictly and keeps its order** (doc 32 Q-CF-24, Q-CF-25): units in
    /// unit order whatever the leave order, a re-leave moves the entry, objects numbered from 1 and
    /// never reused; `check` refuses an out-of-order, off-site or foreign-numbered record; an
    /// unknown field is refused on the wire.
    #[test]
    fn cf1_the_site_record_round_trips_and_keeps_its_order() {
        let mut r = record();
        assert!(r.is_blank());
        assert_eq!(r.leave_unit(left(9, 10, 10, LeftCondition::Wreck)), Ok(()));
        assert_eq!(
            r.leave_unit(left(4, 11, 10, LeftCondition::Casualty)),
            Ok(())
        );
        assert_eq!(r.leave_unit(left(9, 12, 12, LeftCondition::Wreck)), Ok(()));
        assert_eq!(
            r.units.iter().map(|u| u.unit.0).collect::<Vec<_>>(),
            vec![4, 9]
        );
        assert_eq!(r.units.get(1).map(|u| u.pose.cell()), Some((12, 12)));
        assert_eq!(
            r.drop_object(SitePose::at_cell(5, 5), 1, crate_of("metal_ore", 3), 10),
            Ok(1)
        );
        assert_eq!(
            r.drop_object(SitePose::at_cell(6, 5), 2, remains(40_000), 11),
            Ok(2)
        );
        assert_eq!(r.take_object(1).map(|o| o.id), Ok(1));
        assert_eq!(
            r.drop_object(SitePose::at_cell(7, 5), 1, crate_of("ice", 1), 12),
            Ok(3)
        );
        assert_eq!(r.check(), Ok(()));
        let wire = serde_json::to_value(&r).unwrap_or_else(|e| panic!("{e}"));
        let back: SiteRecord =
            serde_json::from_value(wire.clone()).unwrap_or_else(|e| panic!("{e}"));
        assert_eq!(back, r);
        let mut extra = wire;
        extra["surprise"] = json!(1);
        assert!(serde_json::from_value::<SiteRecord>(extra).is_err());
        // What `check` refuses.
        let mut disordered = r.clone();
        disordered.units.reverse();
        assert!(disordered.check().is_err());
        let mut off = r.clone();
        if let Some(object) = off.objects.first_mut() {
            object.pose.x_cm = -1;
        }
        assert!(off.check().is_err());
        let mut foreign = r.clone();
        foreign.next_object = 2;
        assert!(foreign.check().is_err());
        let mut empty_crate = r.clone();
        if let Some(object) = empty_crate.objects.last_mut() {
            object.kind = GroundKind::Cargo {
                manifest: BTreeMap::new(),
                from: None,
            };
        }
        assert!(empty_crate.check().is_err());
        assert_eq!(
            r.leave_unit(left(5, 256, 0, LeftCondition::Wreck)),
            Err(SiteRefused::OffSite)
        );
        assert_eq!(r.take_unit(ObjId(77)), Err(SiteRefused::Absent));
        assert_eq!(SiteKey::parse("ahuna_port"), Some(r.key()));
        assert_eq!(SiteKey::parse("Ahuna Port"), None);
    }

    /// **Doc 36 cut GC.0 (Q-36-17): a unit leaving under its own power leaves the index**: the
    /// record comes back without it for the leaving commit to write, and nothing comes back for
    /// a unit the index never listed (or no record at all).
    #[test]
    fn gc0_a_unit_leaving_under_its_own_power_leaves_the_index() {
        let mut r = record();
        r.leave_unit(left(5, 100, 100, LeftCondition::Casualty))
            .unwrap_or_else(|e| panic!("{e:?}"));
        r.leave_unit(left(6, 120, 100, LeftCondition::Wreck))
            .unwrap_or_else(|e| panic!("{e:?}"));
        let after = left_under_own_power(Some(&r), ObjId(5)).expect("it was listed");
        assert_eq!(
            after.units.iter().map(|u| u.unit).collect::<Vec<_>>(),
            vec![ObjId(6)],
            "the recovered unit is gone, the other stays"
        );
        assert_eq!(left_under_own_power(Some(&after), ObjId(5)), None);
        assert_eq!(left_under_own_power(None, ObjId(5)), None);
    }

    /// **Promotion opens the next field; demotion closes it and keeps the ground** (doc 32 Q-CF-14,
    /// Q-CF-20): ordinals advance and never repeat, a second promote and a bare demote refuse, the
    /// demotion's units replace the index, the objects stay, and `check` ties an open field to
    /// the last ordinal.
    #[test]
    fn cf1_promotion_opens_the_next_field_and_demotion_keeps_the_ground() {
        let mut r = record();
        let staff = PromotedBy::Staff { staff: ObjId(1) };
        assert_eq!(r.demote(5, Vec::new()), Err(SiteRefused::NotPromoted));
        let field = r
            .promote(10, staff.clone())
            .unwrap_or_else(|e| panic!("{e:?}"));
        assert_eq!(
            field,
            FieldId {
                site: cid("ahuna_port"),
                ordinal: 1
            }
        );
        assert_eq!(r.open_field(), Some(field.clone()));
        assert_eq!(r.promote(11, staff.clone()), Err(SiteRefused::Promoted));
        let _ = r.drop_object(SitePose::at_cell(1, 1), 1, crate_of("ice", 2), 12);
        let closed = r
            .demote(
                20,
                vec![
                    left(9, 3, 3, LeftCondition::Casualty),
                    left(4, 2, 2, LeftCondition::Wreck),
                ],
            )
            .unwrap_or_else(|e| panic!("{e:?}"));
        assert_eq!(closed, field);
        assert_eq!(r.open_field(), None);
        assert_eq!(r.demoted_ic, Some(20));
        assert_eq!(
            r.units.iter().map(|u| u.unit.0).collect::<Vec<_>>(),
            vec![4, 9]
        );
        assert_eq!(r.objects.len(), 1);
        assert_eq!(r.promote(30, staff).map(|f| f.ordinal), Ok(2));
        assert_eq!(r.check(), Ok(()));
        let mut stale = r.clone();
        stale.ordinal = 3;
        assert!(stale.check().is_err(), "an open field is the last ordinal");
    }

    /// **Doc 36a §11 #9: a later demotion keeps the instant a unit was first left** (doc 36
    /// cut GC.5's write-off clock): a unit the index held before is indexed again at its later
    /// pose and condition with its first instant; a unit new to the index takes the demotion's.
    #[test]
    fn lane3_a_later_demotion_keeps_the_instant_a_unit_was_first_left() {
        let mut r = record();
        let staff = PromotedBy::Staff { staff: ObjId(1) };
        let _ = r
            .promote(10, staff.clone())
            .unwrap_or_else(|e| panic!("{e:?}"));
        let mut first = left(9, 3, 3, LeftCondition::Casualty);
        first.left_ic = 20;
        let _ = r
            .demote(20, vec![first])
            .unwrap_or_else(|e| panic!("{e:?}"));
        let _ = r.promote(30, staff).unwrap_or_else(|e| panic!("{e:?}"));
        let mut again = left(9, 4, 4, LeftCondition::Wreck);
        again.left_ic = 40;
        let mut fresh = left(4, 2, 2, LeftCondition::Casualty);
        fresh.left_ic = 40;
        let _ = r
            .demote(40, vec![again, fresh])
            .unwrap_or_else(|e| panic!("{e:?}"));
        let row = |unit: u32| r.units.iter().find(|u| u.unit.0 == unit).expect("indexed");
        assert_eq!(row(9).left_ic, 20, "the first instant is kept");
        assert_eq!(row(9).pose.cell(), (4, 4), "at the later pose");
        assert_eq!(
            row(9).condition,
            LeftCondition::Wreck,
            "in the later condition"
        );
        assert_eq!(
            row(4).left_ic,
            40,
            "a unit new to the index takes this demotion's"
        );
    }

    /// **The object cap merges the two oldest remains and never drops cargo** (doc 32 Q-CF-27):
    /// at 64 objects a new drop merges the two oldest remains at their mass-weighted centroid into
    /// the older number, the masses and merge counts summed; a cap full of cargo refuses.
    #[test]
    fn cf1_the_object_cap_merges_the_oldest_remains_and_never_drops_cargo() {
        let mut r = record();
        assert_eq!(
            r.drop_object(SitePose::at_cell(10, 10), 1, remains(1_000), 5),
            Ok(1)
        );
        assert_eq!(
            r.drop_object(SitePose::at_cell(20, 10), 3, remains(3_000), 6),
            Ok(2)
        );
        for n in 0..62_i64 {
            let at = r.drop_object(SitePose::at_cell(n, 40), 1, crate_of("ice", 1), 100 + n);
            assert!(at.is_ok(), "{at:?}");
        }
        assert_eq!(r.objects.len(), MAX_GROUND_OBJECTS);
        assert_eq!(
            r.drop_object(SitePose::at_cell(1, 50), 1, crate_of("ice", 1), 999),
            Ok(65)
        );
        assert_eq!(r.objects.len(), MAX_GROUND_OBJECTS);
        let merged = r
            .objects
            .first()
            .unwrap_or_else(|| panic!("the merged remains"));
        assert_eq!(merged.id, 1);
        assert_eq!(merged.footprint, 3);
        assert_eq!(merged.left_ic, 5);
        // (10·1000 + 20·3000) / 4000 cells → 17.5 cells' centres: x = (10_500·1 + 20_500·3) / 4.
        assert_eq!(merged.pose.x_cm, (10_500 + 20_500 * 3) / 4);
        assert_eq!(
            merged.kind,
            GroundKind::Remains {
                of: None,
                mass_kg: 4_000,
                merged: 2
            }
        );
        assert!(r.objects.iter().all(|o| o.id != 2));
        assert_eq!(r.check(), Ok(()));
        // Only one remains left: the next drop refuses rather than drop cargo.
        assert_eq!(
            r.drop_object(SitePose::at_cell(2, 50), 1, crate_of("ice", 1), 1_000),
            Err(SiteRefused::ObjectsFull)
        );
    }

    /// **The fixture's operations** (doc 32 cut CF.1): each op through `apply`, the refusals
    /// as sentences, an unknown op invalid.
    #[test]
    fn cf1_the_fixture_operations_apply() {
        let mut r = record();
        let p = |value: Value| value.as_object().cloned().unwrap_or_default();
        let said = apply(
            &mut r,
            "leave",
            &p(json!({"unit": 900, "x": 100, "y": 101, "condition": "wreck"})),
            (ObjId(1), 50),
        );
        assert_eq!(said.ok().as_deref(), Some("wreck #900 left"));
        let said = apply(
            &mut r,
            "drop",
            &p(json!({"kind": "cargo", "good": "metal_ore", "qty": 2, "x": 102, "y": 101})),
            (ObjId(1), 51),
        );
        assert_eq!(said.ok().as_deref(), Some("cargo 1 dropped"));
        assert_eq!(
            apply(&mut r, "promote", &p(json!({})), (ObjId(1), 52))
                .ok()
                .as_deref(),
            Some("field 1 opened")
        );
        assert!(apply(&mut r, "promote", &p(json!({})), (ObjId(1), 53)).is_err());
        assert_eq!(
            apply(&mut r, "demote", &p(json!({})), (ObjId(1), 54))
                .ok()
                .as_deref(),
            Some("field 1 closed")
        );
        assert_eq!(r.units.len(), 1, "a staff demote keeps the index");
        assert!(
            apply(
                &mut r,
                "drop",
                &p(json!({"kind": "cargo", "x": 1, "y": 1})),
                (ObjId(1), 55)
            )
            .is_err()
        );
        assert!(apply(&mut r, "dance", &p(json!({})), (ObjId(1), 56)).is_err());
        assert_eq!(
            apply(&mut r, "remove", &p(json!({"object": 1})), (ObjId(1), 57))
                .ok()
                .as_deref(),
            Some("cargo 1 removed")
        );
        assert_eq!(
            apply(&mut r, "take", &p(json!({"unit": 900})), (ObjId(1), 58))
                .ok()
                .as_deref(),
            Some("wreck #900 taken")
        );
        assert_eq!(r.check(), Ok(()));
        assert!(!r.is_blank(), "a field was opened here once");
        assert_eq!(
            promoted_refusal(
                &FieldId {
                    site: cid("ahuna_port"),
                    ordinal: 2
                },
                "Ahuna Flank"
            ),
            "Field 2 is being fought on Ahuna Flank. Surface work there waits until it settles."
        );
    }

    /// **The cap's share of the record fits** (doc 36 cut GC.12): a promotion holding the field
    /// cap of settled rigs and of exits, every id and pose at its widest, beside a full salvage
    /// memory, still checks and stays under the record's ceiling.
    #[test]
    fn gc12_a_field_at_the_cap_fits_the_record() {
        let mut site = record();
        for principal in 1..=u32::try_from(MAX_KNOWN_PRINCIPALS).unwrap_or(u32::MAX) {
            let many: Vec<KnownItem> = (0..i64::try_from(MAX_KNOWN_ITEMS).unwrap_or(0))
                .map(|x| KnownItem(KnownWhat::Remains, x, 5))
                .collect();
            site.learn(ObjId(principal), &many, |_| false, i64::from(principal));
        }
        assert!(
            site.promote(i64::MAX, PromotedBy::Staff { staff: ObjId(1) })
                .is_ok()
        );
        let edge = i64::from(site.side) * i64::from(SITE_CELL_CM) - 1;
        let ids = (0..FIELD_MAX_UNITS).map(|n| ObjId(u32::MAX - FIELD_MAX_UNITS + n));
        if let Some(open) = site.promoted.as_mut() {
            open.settled = ids
                .clone()
                .map(|tv| SettledRig {
                    tv,
                    pose: SitePose {
                        x_cm: edge,
                        y_cm: edge,
                        heading_mdeg: 359_999,
                    },
                })
                .collect();
            open.exits = ids.collect();
        }
        assert_eq!(site.check(), Ok(()));
        let text = serde_json::to_string(&site).unwrap_or_default();
        assert!(text.len() <= MAX_SITE_RECORD_BYTES, "{} bytes", text.len());
    }

    /// **What a principal remembers** (doc 32 cut CF.4; Q-CF-28): new things first, one per
    /// cell; a remembered thing in a swept cell not seen again is forgotten; the bounds hold; a
    /// record nobody learned from serializes as CF.1's did, and one somebody did round-trips.
    #[test]
    fn cf4_a_principal_learns_and_forgets_what_lies_on_the_ground() {
        let mut site = record();
        let blank = serde_json::to_value(&site).unwrap_or_default();
        assert!(blank.get("known").is_none(), "omitted when empty: {blank}");
        let crate_at = KnownItem(KnownWhat::Crate, 100, 100);
        let wreck_at = KnownItem(KnownWhat::Wreck, 140, 100);
        site.learn(ObjId(7), &[crate_at, wreck_at], |_| false, 10);
        assert_eq!(site.known_by(ObjId(7)), &[crate_at, wreck_at]);
        assert_eq!(site.known_by(ObjId(8)), &[] as &[KnownItem]);
        assert!(site.check().is_ok());
        assert!(!site.is_blank());
        // Seen again later: the crate looked at and gone, a casualty where the wreck was.
        let casualty = KnownItem(KnownWhat::Casualty, 140, 100);
        site.learn(
            ObjId(7),
            &[casualty],
            |(x, y)| (x - 100).abs() <= 20 && (y - 100).abs() <= 20,
            20,
        );
        assert_eq!(
            site.known_by(ObjId(7)),
            &[casualty],
            "the crate swept and gone; one thing a cell"
        );
        // Nothing left: the principal is dropped.
        site.learn(ObjId(7), &[], |_| true, 30);
        assert!(site.known.is_empty());
        // The bounds.
        for principal in 1..=u32::try_from(MAX_KNOWN_PRINCIPALS + 2).unwrap_or(u32::MAX) {
            let many: Vec<KnownItem> = (0..i64::try_from(MAX_KNOWN_ITEMS + 5).unwrap_or(0))
                .map(|x| KnownItem(KnownWhat::Remains, x, 5))
                .collect();
            site.learn(ObjId(principal), &many, |_| false, i64::from(principal));
        }
        assert_eq!(site.known.len(), MAX_KNOWN_PRINCIPALS);
        assert!(
            site.known
                .iter()
                .all(|row| row.items.len() == MAX_KNOWN_ITEMS)
        );
        assert!(
            site.known.iter().all(|row| row.principal.0 > 2),
            "the principals who learned longest ago are forgotten"
        );
        assert!(site.check().is_ok());
        let text = serde_json::to_string(&site).unwrap_or_default();
        assert!(text.len() <= MAX_SITE_RECORD_BYTES, "{} bytes", text.len());
        let back: SiteRecord = serde_json::from_str(&text).unwrap_or_else(|e| panic!("{e}"));
        assert_eq!(back, site);
        assert!(text.contains(r#"["remains",0,5]"#), "compact rows");
    }

    /// Doc 40 cut FR.3 (Q-40-19, Q-40-24): a pending row is live through its landing and one
    /// cycle, the carrier's cycle frees a cycle after its latest row, a hull is pending once, the
    /// abort drops it, a stale row goes at the next write, and an empty list keeps no key.
    #[test]
    fn fr3_pending_launches_count_cycle_and_go_stale() {
        let (launch_s, cycle_ic) = (300, 1_440);
        let mut site = record();
        assert!(
            !serde_json::to_string(&site)
                .unwrap_or_default()
                .contains("pending")
        );
        let row = |hull: u32, carrier: u32, accepted_ic: i64| PendingLaunch {
            hull: ObjId(hull),
            carrier: ObjId(carrier),
            accepted_ic,
        };
        assert_eq!(
            site.add_pending(row(20, 9, 1_000), 1_000, launch_s, cycle_ic),
            Ok(())
        );
        assert_eq!(
            site.add_pending(row(21, 9, 2_440), 1_000, launch_s, cycle_ic),
            Ok(())
        );
        assert_eq!(
            site.add_pending(row(20, 9, 5_000), 1_000, launch_s, cycle_ic),
            Ok(()),
            "a hull already pending keeps its first row"
        );
        assert_eq!(site.pending.len(), 2);
        assert_eq!(site.pending[0].accepted_ic, 1_000);
        assert_eq!(site.check(), Ok(()));
        // No field open: no cycle. A launch accepted before the promotion opens none either.
        assert_eq!(
            site.cycle_free_at(ObjId(9), 1_000, launch_s, cycle_ic),
            None
        );
        assert!(
            site.promote(999, PromotedBy::Staff { staff: ObjId(1) })
                .is_ok()
        );
        let mut early = site.clone();
        if let Some(open) = early.promoted.as_mut() {
            open.at_ic = 2_441;
        }
        assert_eq!(
            early.cycle_free_at(ObjId(9), 1_000, launch_s, cycle_ic),
            None
        );
        // The second slot opened a cycle later, so the carrier frees a cycle after it.
        assert_eq!(
            site.cycle_free_at(ObjId(9), 1_000, launch_s, cycle_ic),
            Some(3_880)
        );
        assert_eq!(
            site.cycle_free_at(ObjId(8), 1_000, launch_s, cycle_ic),
            None
        );
        // Live through the landing and one cycle, then stale for the count and the cycle.
        assert_eq!(site.pending_live(2_739, launch_s, cycle_ic).count(), 2);
        assert_eq!(site.pending_live(2_740, launch_s, cycle_ic).count(), 1);
        assert_eq!(site.pending_live(4_180, launch_s, cycle_ic).count(), 0);
        assert_eq!(
            site.cycle_free_at(ObjId(9), 4_180, launch_s, cycle_ic),
            None
        );
        // The abort drops a row; the next write drops the stale ones.
        assert!(site.drop_pending(ObjId(21)));
        assert!(!site.drop_pending(ObjId(21)));
        assert_eq!(
            site.add_pending(row(22, 9, 9_000), 9_000, launch_s, cycle_ic),
            Ok(())
        );
        assert_eq!(site.pending, vec![row(22, 9, 9_000)]);
        let text = serde_json::to_string(&site).unwrap_or_else(|e| panic!("{e}"));
        let back: SiteRecord = serde_json::from_str(&text).unwrap_or_else(|e| panic!("{e}"));
        assert_eq!(back, site);
        // Out of order is refused by the check.
        site.pending.insert(0, row(30, 9, 9_000));
        assert!(site.check().is_err());
    }
}
