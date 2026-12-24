//! **A running field's durable half** (doc 32 cut CF.2; Q-CF-33, Q-CF-34): the live record and
//! the snapshot document, on the normal lane beside the arena's own (`tacsim:live:<n>`,
//! `tacsim:snapshot:<n>`), keyed by the site and never by a match number (D-23-10).
//!
//! The site record (`tacsim.field`, `crate::surface::site_record`) says a field is open; this
//! record says who is in it — every admitted unit's party, its pilot and its epoch, and each
//! party's letter, key and leader — and how far the last snapshot reached. A boot resumes from
//! the two together, after the outage countdown (Q-CF-33).
//!
//! **The crash windows** (doc 32 §15, the 2026-10-31 review's CF-1): the host's own writes to the
//! site record (`tacsim_field op=close`, `op=exit`) run on the K3 lane after the legacy batch that
//! checked the units in, and the two lanes never share a turn. So each owed write is durable on
//! this lane first, in the same batch as the check-ins it follows: an owed `exit` on the live
//! record ([`FieldLive::owed_exits`]), an owed `close` as the site's **closing tombstone**
//! (`FieldClosing`, `tacsim:field:closing:<site>`), which replaces the live record and the
//! snapshot. A boot re-owes both, and each goes once the site record shows its write landed.

use mush_core::{CanonicalId, Ctx, ObjId};
use serde::{Deserialize, Serialize};
use smol_str::SmolStr;

use crate::arena::PartyId;
use crate::arena::mind::SortieId;
use crate::detachment::sortie::OperationId;
use crate::store::push_op;
use crate::surface::site_record::{FieldId, SitePose};

/// [`FieldLive::format`].
pub const FIELD_LIVE_FORMAT: u16 = 1;
/// The live record's key prefix: `tacsim:field:live:<site>`.
pub const LIVE_PREFIX: &str = "tacsim:field:live:";
/// The snapshot's key prefix: `tacsim:field:snapshot:<site>`.
pub const SNAPSHOT_PREFIX: &str = "tacsim:field:snapshot:";
/// The closing tombstone's key prefix: `tacsim:field:closing:<site>`.
pub const CLOSING_PREFIX: &str = "tacsim:field:closing:";
/// The closing tombstone's document format.
pub(crate) const FIELD_CLOSING_FORMAT: u16 = 1;

/// `tacsim:field:live:<site>`.
#[must_use]
pub fn live_key(site: &CanonicalId) -> SmolStr {
    SmolStr::new(format!("{LIVE_PREFIX}{site}"))
}

/// `tacsim:field:snapshot:<site>`.
#[must_use]
pub fn snapshot_key(site: &CanonicalId) -> SmolStr {
    SmolStr::new(format!("{SNAPSHOT_PREFIX}{site}"))
}

/// `tacsim:field:closing:<site>`.
#[must_use]
pub fn closing_key(site: &CanonicalId) -> SmolStr {
    SmolStr::new(format!("{CLOSING_PREFIX}{site}"))
}

/// The site a closing tombstone's key names.
#[must_use]
pub fn closing_site_of_key(key: &str) -> Option<CanonicalId> {
    CanonicalId::new(key.strip_prefix(CLOSING_PREFIX)?).ok()
}

/// The site a live record's key names.
#[must_use]
pub fn live_site_of_key(key: &str) -> Option<CanonicalId> {
    CanonicalId::new(key.strip_prefix(LIVE_PREFIX)?).ok()
}

/// The site a snapshot's key names.
#[must_use]
pub fn snapshot_site_of_key(key: &str) -> Option<CanonicalId> {
    CanonicalId::new(key.strip_prefix(SNAPSHOT_PREFIX)?).ok()
}

/// **What a party is** (doc 32 Q-CF-4, F-5): one detachment activation, or — the degenerate
/// detachment — one unit with no roster.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
#[serde(rename_all = "snake_case", deny_unknown_fields)]
pub enum PartyKey {
    /// An accepted roster's activation.
    Operation {
        /// The operation.
        operation: OperationId,
    },
    /// A unit on the ground with no roster: a party of one.
    Unit {
        /// The unit.
        unit: ObjId,
    },
    /// **A fixture raider party** (doc 32 cut CF.6, Q-CF-44): every hull one seeded raider
    /// leader stands behind, authored as content (`super::raiders`).
    Fixture {
        /// The raider's leader (an NPC).
        leader: ObjId,
    },
}

impl PartyKey {
    /// Whether the party is a fixture raider's.
    #[must_use]
    pub const fn is_fixture(&self) -> bool {
        matches!(self, PartyKey::Fixture { .. })
    }
}

/// **One party in a field**: its letter in admission order, what it is, and who leads it.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct FieldParty {
    /// Its letter (`PartyId::nth` in admission order).
    pub party: PartyId,
    /// What it is.
    pub key: PartyKey,
    /// Its leader (doc 32 §4a: the roster's leader, the pilot of a one-unit party); `None` for
    /// a party nobody leads (a casualty left by an earlier field).
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub leader: Option<ObjId>,
    /// **The parties it opened the field marking Hostile by a standing word** (doc 40 cut FR.1,
    /// §4.2, round 2's 40-3): the parties its organizations declared Hostile as the field was
    /// built, or every other party for a fixture raider (Q-CF-44); written at admission and
    /// extended at a join for the party the join opens. A leader's `+field/mark <x>=clear` on
    /// one of them returns to the Hostile mark rather than erasing it.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub stance_hostile: Vec<PartyId>,
    /// **A director raid's raider** (doc 40 cut FR.2, Q-40-18): its carrier carried the raid
    /// director's `raid` key at admission. Fixed then, since the key goes when the raid is over,
    /// which may be before the field demotes; its leader voids its own friendly fire at demotion.
    #[serde(default, skip_serializing_if = "std::ops::Not::not")]
    pub director: bool,
}

/// **One unit in a field.**
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct FieldUnit {
    /// The unit.
    pub unit: ObjId,
    /// Its party.
    pub party: PartyId,
    /// Who sat in it at admission, and on which station.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub pilot: Option<(ObjId, SmolStr)>,
    /// The hull epoch it was in (Q-H9), kept for the site record at demotion.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub epoch: Option<SortieId>,
    /// **Everyone aboard it at admission**, when it is a carrier (doc 32 cut CF.3; Q-CF-38's
    /// "aboard the carrier", `super::crew::crew_location`): doc 32 cut CF.5's crew state reads
    /// it, and sets each soul's record from it at the carrier's check-in.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub aboard: Vec<ObjId>,
    /// **It joined the running field** (doc 36 cut GC.1b; Q-36-4): a carrier that settled on the
    /// pad after admission. Its arrival is a row in every party's presence picture
    /// (`crate::surface::presence::publish`), where a carrier admitted at promotion is the pad.
    #[serde(default, skip_serializing_if = "std::ops::Not::not")]
    pub arrived: bool,
    /// **Its player is not at its controls** (doc 44 cut MW.7; `super::absent`): why, since
    /// when, and whether its mind has taken it. Omitted while its pilot flies it, so
    /// [`FIELD_LIVE_FORMAT`] is unchanged; kept here so a restart resumes the mind and not the
    /// seat.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub away: Option<super::absent::Away>,
}

/// **A running field's live record** (`tacsim:field:live:<site>`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct FieldLive {
    /// [`FIELD_LIVE_FORMAT`].
    pub format: u16,
    /// The field.
    pub field: FieldId,
    /// The IC instant it opened.
    pub opened_ic: i64,
    /// **The black box's segment** (1 at promotion, one more per resume and per live roll, doc 40
    /// cut FR.4): each segment writes its chunks to a log of its own,
    /// `field.<site>.<ordinal>.<segment>`, so a resumed task never needs a restored ledger tail
    /// and a long field's archive is its segments' logs (`crate::field::segment`).
    pub segment: u32,
    /// The arena millisecond of the last snapshot the world holds (0 before the first).
    pub at_ms: i64,
    /// The parties, by letter.
    pub parties: Vec<FieldParty>,
    /// The units, by unit.
    pub units: Vec<FieldUnit>,
    /// **Each party's home** (doc 32 cut CF.6b): its own carrier's ramp, the cell a `Withdraw`
    /// drives to, fixed at admission so a resume fights on the same ground.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub homes: Vec<crate::arena::state::EntryZone>,
    /// **The opening shot still waiting for the shooter's sensors** (Q-CF-14; doc 32 §15, the
    /// review's CF-6), as it stood at the last snapshot: a resume rewinds to that snapshot, so
    /// a shot that left after it is owed again.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub fire: Option<PendingFire>,
    /// **The `exit` writes the host owes the site record** (doc 32 §15, the review's CF-1):
    /// each unit checked in at the ramp whose exit the record does not name yet, and who submits
    /// it. Written in the batch that checks the unit in; a boot owes them again.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub owed_exits: Vec<OwedExit>,
    /// **The hulls held out of the field as walls** (doc 36a §11 #1; doc 36 cut GC.1,
    /// Q-36-44): each IC-custodied hull on the ground at admission, at the pose it stood at.
    /// Admission lays them on a copy of the site record for the field's ground only, so every
    /// rebuild of that ground — a resume, the void rule's read of the last snapshot, a raider
    /// lift's — lays the same walls from here, and the snapshot's definition digest holds.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub held: Vec<HeldWall>,
    /// **The rounds each pair of parties exchanged** (doc 40 cut FR.2, Q-40-15; doc 36 cut
    /// GC.10's tally), as they stood at the last snapshot, by (shooter, victim). Written in the
    /// snapshot's batch only: a resume rewinds to that snapshot and re-fights what followed,
    /// counting it again, so the resumed field's tally is exactly the rounds it has seen.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub tally: Vec<FireRow>,
    /// **The minds checked in at the ramp and not yet on their epoch records** (doc 23 cut
    /// D-23-18): each licensed hull's [`CarriedRow`], written in the batch that checks it in and
    /// owed to its rig record by the field's next write on this site (the `exit`, else the
    /// `close`), which lays it on `OpenSortie.mind`. The host forgets a row once the rig record
    /// holds it.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub carried: Vec<CarriedRow>,
}

/// **A mind a field checked in, owed to its epoch's record** (doc 23 cut D-23-18, §17.7): the
/// hull, the epoch it flew on, and its mind as the check-in took it.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct CarriedRow {
    /// The hull.
    pub unit: ObjId,
    /// The epoch it flew the field on: the rig record's `sortie` must still be this one.
    pub epoch: crate::arena::mind::SortieId,
    /// Its mind.
    pub mind: crate::arena::mind::CarriedMind,
}

/// **One pair's rounds** ([`FieldLive::tally`]'s row).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct FireRow {
    /// The party that fired.
    pub shooter: PartyId,
    /// The party the rounds reached.
    pub victim: PartyId,
    /// How many reached it.
    pub rounds: u32,
}

/// **A hull held out of the field as a wall** (doc 36a §11 #1): [`FieldLive::held`]'s row.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct HeldWall {
    /// The hull.
    pub hull: ObjId,
    /// Where it stood at admission.
    pub pose: SitePose,
}

/// **A fire order waiting for its first pulses** (Q-CF-14).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PendingFire {
    /// The pilot who ordered it.
    pub pilot: ObjId,
    /// The unit that fires.
    pub shooter: ObjId,
    /// The target's cell at admission.
    pub target_cell: (u16, u16),
    /// The arena millisecond past which it lapses.
    pub until_ms: i64,
}

/// **One `exit` the host owes the site record**: the unit, and who submits it.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct OwedExit {
    /// The unit out at the ramp.
    pub unit: ObjId,
    /// Who submits the write.
    pub actor: ObjId,
}

/// **A site's closing tombstone** (`tacsim:field:closing:<site>`; doc 32 §15, the review's
/// CF-1): the `close` the host owes the site record, durable from the batch that checked the
/// field's units in until the record shows the close landed.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub(crate) struct FieldClosing {
    /// [`FIELD_CLOSING_FORMAT`].
    pub format: u16,
    /// The site.
    pub site: CanonicalId,
    /// The close itself: who submits it, the ordinal, what it leaves and what was learned.
    pub close: super::admit::OwedClose,
    /// The `exit` writes still owed on the site when it closed.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub exits: Vec<OwedExit>,
}

impl FieldLive {
    /// The party a unit is in.
    #[must_use]
    pub fn party_of(&self, unit: ObjId) -> Option<PartyId> {
        self.units
            .iter()
            .find(|row| row.unit == unit)
            .map(|row| row.party)
    }

    /// Whether `by` holds `of` Hostile by a standing word ([`FieldParty::stance_hostile`]).
    pub(crate) fn stands_hostile(&self, by: PartyId, of: PartyId) -> bool {
        self.parties
            .iter()
            .any(|party| party.party == by && party.stance_hostile.contains(&of))
    }

    /// The party a leader leads, as its row names the leader (set at admission or join). A
    /// roster party's leader changes with the operation's command roster (doc 26 succession),
    /// which `super::parties::led_now` reads; the commands ask that, never this.
    #[must_use]
    pub fn led_by(&self, leader: ObjId) -> Option<PartyId> {
        self.parties
            .iter()
            .find(|party| party.leader == Some(leader))
            .map(|party| party.party)
    }

    /// **The letter the next party takes** (doc 36a §11 row 2): the lowest letter no party on
    /// the record holds. A refused join leaves a gap in the middle (`super::carrier::on_joined`),
    /// and the next arrival takes the gap, never a letter in use; `None` once the alphabet is
    /// spent.
    #[must_use]
    pub fn next_party(&self) -> Option<PartyId> {
        (0..)
            .map_while(PartyId::nth)
            .find(|letter| !self.parties.iter().any(|party| party.party == *letter))
    }

    /// The black box's log for this segment: `field.<site>.<ordinal>.<segment>`.
    #[must_use]
    pub fn log_id(&self) -> String {
        format!(
            "field.{}.{}.{}",
            self.field.site, self.field.ordinal, self.segment
        )
    }

    /// The record's own invariants.
    ///
    /// # Errors
    ///
    /// The first broken, as a sentence.
    pub fn check(&self) -> Result<(), String> {
        if self.format != FIELD_LIVE_FORMAT || self.field.ordinal == 0 || self.segment == 0 {
            return Err("a field's live record is malformed".to_owned());
        }
        if self.units.windows(2).any(|pair| match pair {
            [a, b] => a.unit >= b.unit,
            _ => false,
        }) || self.parties.windows(2).any(|pair| match pair {
            [a, b] => a.party >= b.party,
            _ => false,
        }) {
            return Err("a field's live record lists its units and parties in order".to_owned());
        }
        if self
            .units
            .iter()
            .any(|unit| !self.parties.iter().any(|party| party.party == unit.party))
        {
            return Err("every unit in a field is in one of its parties".to_owned());
        }
        Ok(())
    }

    /// The record as its document.
    ///
    /// # Errors
    ///
    /// The encode's refusal.
    pub fn document(&self) -> Result<serde_json::Value, String> {
        serde_json::to_value(self).map_err(|error| error.to_string())
    }

    /// A document back as a record, checked.
    ///
    /// # Errors
    ///
    /// The decode's or the check's refusal.
    pub fn from_document(value: &serde_json::Value) -> Result<FieldLive, String> {
        let live: FieldLive =
            serde_json::from_value(value.clone()).map_err(|error| error.to_string())?;
        live.check()?;
        Ok(live)
    }
}

/// **Write the live record** on the module's own lane. A record that breaks its own invariants
/// ([`FieldLive::check`]: two parties on one letter, a unit in no party) is never written (doc
/// 36a §11 row 2): the boot would refuse it and void the field.
pub(crate) fn write_live(ctx: &mut Ctx<'_>, live: &FieldLive) {
    if let Err(error) = live.check() {
        tracing::error!(%error, site = %live.field.site, "tacsim: a field's live record is not written: it breaks its own invariants");
        return;
    }
    match live.document() {
        Ok(value) => push_op(
            ctx.out,
            mush_core::ModuleWrite::JsonSet {
                key: live_key(&live.field.site),
                value,
            },
        ),
        Err(error) => tracing::error!(%error, "tacsim: a field's live record did not encode"),
    }
    crate::port_operations_feed::field_written(ctx, &live.field.site);
}

/// **Write a snapshot document.**
pub(crate) fn write_snapshot(ctx: &mut Ctx<'_>, site: &CanonicalId, document: serde_json::Value) {
    push_op(
        ctx.out,
        mush_core::ModuleWrite::JsonSet {
            key: snapshot_key(site),
            value: document,
        },
    );
}

/// **Write a closing tombstone** on the module's own lane.
pub(crate) fn write_closing(ctx: &mut Ctx<'_>, closing: &FieldClosing) {
    match serde_json::to_value(closing) {
        Ok(value) => push_op(
            ctx.out,
            mush_core::ModuleWrite::JsonSet {
                key: closing_key(&closing.site),
                value,
            },
        ),
        Err(error) => tracing::error!(%error, "tacsim: a field's closing tombstone did not encode"),
    }
}

/// **Delete a closing tombstone** (its close landed).
pub(crate) fn delete_closing(ctx: &mut Ctx<'_>, site: &CanonicalId) {
    push_op(
        ctx.out,
        mush_core::ModuleWrite::Del {
            key: closing_key(site),
        },
    );
}

/// **Delete both documents** (a field demoted or voided).
pub(crate) fn delete(ctx: &mut Ctx<'_>, site: &CanonicalId) {
    for key in [live_key(site), snapshot_key(site)] {
        push_op(ctx.out, mush_core::ModuleWrite::Del { key });
    }
    crate::port_operations_feed::field_written(ctx, site);
}

#[cfg(test)]
mod tests {
    use super::*;

    fn live() -> FieldLive {
        FieldLive {
            homes: Vec::new(),
            held: vec![HeldWall {
                hull: ObjId(41),
                pose: SitePose::at_cell(120, 128),
            }],
            tally: vec![FireRow {
                shooter: PartyId::nth(0).expect("A"),
                victim: PartyId::nth(1).expect("B"),
                rounds: 3,
            }],
            carried: Vec::new(),
            fire: Some(PendingFire {
                pilot: ObjId(3),
                shooter: ObjId(7),
                target_cell: (114, 124),
                until_ms: 10_000,
            }),
            owed_exits: vec![OwedExit {
                unit: ObjId(5),
                actor: ObjId(3),
            }],
            format: FIELD_LIVE_FORMAT,
            field: FieldId {
                site: CanonicalId::new("ahuna_port").expect("canonical"),
                ordinal: 2,
            },
            opened_ic: 100,
            segment: 1,
            at_ms: 0,
            parties: vec![
                FieldParty {
                    party: PartyId::nth(0).expect("A"),
                    key: PartyKey::Unit { unit: ObjId(7) },
                    leader: Some(ObjId(3)),
                    stance_hostile: vec![PartyId::nth(1).expect("B")],
                    director: false,
                },
                FieldParty {
                    party: PartyId::nth(1).expect("B"),
                    key: PartyKey::Unit { unit: ObjId(9) },
                    leader: None,
                    stance_hostile: Vec::new(),
                    director: true,
                },
            ],
            units: vec![
                FieldUnit {
                    unit: ObjId(7),
                    party: PartyId::nth(0).expect("A"),
                    pilot: Some((ObjId(3), SmolStr::new("cockpit"))),
                    epoch: None,
                    aboard: Vec::new(),
                    arrived: false,
                    away: None,
                },
                FieldUnit {
                    unit: ObjId(9),
                    party: PartyId::nth(1).expect("B"),
                    pilot: None,
                    epoch: None,
                    aboard: vec![ObjId(3)],
                    arrived: false,
                    away: None,
                },
            ],
        }
    }

    #[test]
    fn a_live_record_round_trips_and_names_its_log() {
        let live = live();
        let back = FieldLive::from_document(&live.document().expect("encodes")).expect("decodes");
        assert_eq!(back, live);
        assert_eq!(back.log_id(), "field.ahuna_port.2.1");
        assert_eq!(back.party_of(ObjId(9)), PartyId::nth(1));
        assert_eq!(back.led_by(ObjId(3)), PartyId::nth(0));
        assert_eq!(
            live_site_of_key(&live_key(&live.field.site)),
            Some(live.field.site.clone())
        );
    }

    #[test]
    fn a_unit_outside_every_party_is_refused() {
        let mut live = live();
        live.parties.pop();
        assert!(FieldLive::from_document(&live.document().expect("encodes")).is_err());
    }

    /// Doc 36a §11 row 2: the next letter is the lowest free one, and a record with two parties
    /// on one letter fails its check (so `write_live` refuses it).
    #[test]
    fn the_next_party_takes_the_lowest_free_letter_and_a_duplicate_fails_the_check() {
        let mut record = live();
        assert_eq!(record.next_party(), PartyId::nth(2), "A and B are taken: C");
        // A refused join removed A's row's party in the middle: B stays, A is free again.
        record.parties.remove(0);
        record.units.remove(0);
        assert_eq!(
            record.next_party(),
            PartyId::nth(0),
            "the gap is taken first"
        );
        let mut twice = live();
        twice.parties[1].party = PartyId::nth(0).expect("A");
        twice.units[1].party = PartyId::nth(0).expect("A");
        assert!(twice.check().is_err(), "two parties on one letter");
    }
}
