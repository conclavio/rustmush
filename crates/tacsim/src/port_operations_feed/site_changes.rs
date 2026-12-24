//! **Who is told that a site's record changed** (doc 53c §4): the hints of `salvage` and of
//! `open_fields`.
//!
//! One record holds everything of a site: the hulls in custody, what each visitor remembers, the open
//! field, and a good deal that no panel tells. That it was written is a fact of its own. So what the two
//! sections read of it is kept here and compared, and each reader is told of what changed for them
//! alone. The hulls under tow in space are in the space state, and are kept in the same way.

use std::collections::BTreeMap;

use mush_core::module::{WorldEvent, WorldObserver};
use mush_core::{CanonicalId, Ctx, ObjId, World};
use serde_json::Value;

use super::{Counted, active_fields, open_fields, salvage};
use crate::port::families::PortHandles;
use crate::port_tick::Reads;
use crate::surface::claim::custody_records;
use crate::surface::salvage::SalvageCustody;
use crate::surface::site_record::{KnownSalvage, SiteKey};

/// A hull in custody, and the site that has her: none in space.
type Held = (Option<CanonicalId>, SalvageCustody);

/// What the two sections read of one site's record.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
struct SiteTold {
    /// The number of the field that is open there.
    field: Option<u32>,
    known: Vec<KnownSalvage>,
    custody: Vec<Held>,
}

/// **What was told last**: each site's, and the hulls under tow in space.
#[derive(Clone, Debug, Default)]
pub(super) struct SitesTold {
    sites: BTreeMap<CanonicalId, SiteTold>,
    space: Vec<Held>,
}

fn read(reads: &impl Reads, site: &CanonicalId) -> SiteTold {
    let handles = reads.world().module_state::<PortHandles>();
    let key = SiteKey(site.clone());
    let record = handles.and_then(|handles| {
        let record = reads.record(&handles.families.sites, &key).ok()?;
        record.filter(|record| record.key() == key)
    });
    record.map_or_else(SiteTold::default, |record| SiteTold {
        field: record.promoted.as_ref().map(|open| open.ordinal),
        known: record.known.clone(),
        custody: record
            .custody
            .iter()
            .map(|row| (Some(site.clone()), row.clone()))
            .collect(),
    })
}

fn in_space(w: &World) -> Vec<Held> {
    custody_records(w, |_| None)
        .into_iter()
        .map(|(site, row)| (site, row.clone()))
        .collect()
}

/// **The world has loaded**: what is there now is no change.
pub(crate) fn loaded(ctx: &mut Ctx<'_>) {
    let sites = crate::surface::chart::lane_sites(ctx.w)
        .into_iter()
        .map(|site| {
            let told = read(ctx, &site.entry);
            (site.entry, told)
        })
        .collect();
    let space = in_space(ctx.w);
    if let Some(told) = ctx.w.module_state_mut::<SitesTold>() {
        *told = SitesTold { sites, space };
    }
}

/// Those who are on and for whom `+salvage` reads otherwise in `new` than in `old`. A change that a
/// reader's row does not show, such as evidence that somebody else was handed, is not theirs to hear of.
fn custody_readers(w: &World, old: &[Held], new: &[Held]) -> Vec<ObjId> {
    if old == new {
        return Vec::new();
    }
    let shown = |rows: &[Held], who: ObjId| -> Vec<Value> {
        rows.iter()
            .filter_map(|(site, row)| salvage::told(w, site.as_ref(), row, who))
            .collect()
    };
    w.connected()
        .filter(|who| shown(old, *who) != shown(new, *who))
        .collect()
}

/// Those whose own memory of the site is another one now.
fn known_readers(old: &[KnownSalvage], new: &[KnownSalvage]) -> Vec<ObjId> {
    let of =
        |rows: &[KnownSalvage], who: ObjId| rows.iter().find(|row| row.principal == who).cloned();
    old.iter()
        .chain(new)
        .map(|row| row.principal)
        .filter(|who| of(old, *who) != of(new, *who))
        .collect()
}

/// **A site's record was written.**
pub(super) struct SiteChanged;

impl WorldObserver for SiteChanged {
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
        let sites = &handles.families.sites;
        if owner != sites.owner() || family != sites.descriptor().id() {
            return;
        }
        for SiteKey(site) in keys.iter().filter_map(|key| SiteKey::parse(key)) {
            let new = read(ctx, &site);
            let told = ctx.w.module_state::<SitesTold>();
            let old = told.and_then(|told| told.sites.get(&site));
            let old = old.cloned().unwrap_or_default();
            if old == new {
                continue;
            }
            let mut readers = known_readers(&old.known, &new.known);
            readers.extend(custody_readers(ctx.w, &old.custody, &new.custody));
            Counted::mark(ctx.w, |counted| &counted.salvage, readers);
            if old.field != new.field {
                let readers = open_fields::concerned(ctx, &site);
                Counted::mark(ctx.w, |counted| &counted.open_fields, readers);
                if new.field.is_none() {
                    active_fields::settled(ctx.w, &site);
                }
            }
            if let Some(told) = ctx.w.module_state_mut::<SitesTold>() {
                told.sites.insert(site, new);
            }
        }
    }
}

/// **The space state was saved**, with the hulls under tow in it.
pub(crate) fn space_saved(ctx: &mut Ctx<'_>) {
    let new = in_space(ctx.w);
    let Some(told) = ctx.w.module_state_mut::<SitesTold>() else {
        return;
    };
    if told.space == new {
        return;
    }
    let old = std::mem::replace(&mut told.space, new.clone());
    let readers = custody_readers(ctx.w, &old, &new);
    Counted::mark(ctx.w, |counted| &counted.salvage, readers);
}

#[cfg(test)]
mod tests {
    use mush_core::ObjId;
    use mush_org::PrincipalId;
    use serde_json::json;

    use super::*;
    use crate::port_feed_wire::test_rig::{commit, handles_mut, rows, stage_lane, wired_world};
    use crate::port_operations_feed::tests::{TestResult, pull};
    use crate::surface::claim::{TenurePin, Witness, WitnessKind};
    use crate::surface::claims::{BlockClaim, BlockTenure};
    use crate::surface::salvage::ClaimSeam;
    use crate::surface::site_record::{KnownItem, KnownWhat, PromotedBy, Promotion, SiteRecord};
    use mush_testkit::TestWorld;

    /// How often `salvage` and `open_fields` have changed for `who`.
    fn numbers(tw: &TestWorld, who: ObjId) -> [u64; 2] {
        let w = tw.world();
        w.module_state::<Counted>().map_or([0, 0], |counted| {
            [
                counted.salvage.revision(w, who),
                counted.open_fields.revision(w, who),
            ]
        })
    }

    /// Commit `rec`, and announce it as the live server does.
    fn write(tw: &mut TestWorld, rec: &SiteRecord) -> TestResult {
        let sites = handles_mut(tw)?.families.sites.clone();
        let key = SiteKey(rec.site.clone());
        let mut txn = tw.engine_mut().action_transaction(&sites)?;
        if txn.get(&sites, &key)?.is_some() {
            txn.replace(&sites, &key, rec.clone())?;
        } else {
            txn.insert(&sites, &key, rec.clone())?;
        }
        let (_, install) = txn.prepare()?.into_parts();
        let _ = tw.install_prepared_action_announcing(install);
        Ok(())
    }

    /// **A site's record is told to those for whom it reads otherwise, and to nobody else** (doc 53c §4).
    /// The custodian of a hull does not hear that evidence against them went from hand to hand, and
    /// nobody hears that something else was written there.
    #[test]
    fn a_change_of_custody_is_told_to_those_whose_row_it_changes() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let [holder, owner, witness, friend, stranger] =
            ["Holder", "Owner", "Witness", "Friend", "Stranger"].map(|name| tw.spawn_player(name));
        let everybody = [holder, owner, witness, friend, stranger];
        let salvage = |tw: &TestWorld| everybody.map(|who| numbers(tw, who)[0]);
        let [hull, carrier, tug] = [70, 71, 72].map(ObjId);
        let operation = mush_tactics::field_ops::RecoveryOpId::new(9)?;
        let row = SalvageCustody {
            hull,
            holder,
            carrier,
            recovered_by: tug,
            recovered_ic: 100,
            left_ic: None,
            claim: ClaimSeam::Owed,
            operation: Some(operation),
            pin: Some(TenurePin {
                answering: Some(owner),
                answerers: vec![owner],
                witnesses: vec![Witness {
                    holder: witness,
                    unit: ObjId(73),
                    kind: WitnessKind::Sensor,
                }],
                ..pin_of(hull, tug, holder)
            }),
            file: None,
            told: Vec::new(),
            evidence: Vec::new(),
            at_risk: Vec::new(),
        };
        let mut rec = SiteRecord::new(CanonicalId::new("ahuna_port")?);
        write(&mut tw, &rec)?;
        check_eq!(salvage(&tw), [0; 5]);
        rec.custody.push(row.clone());
        write(&mut tw, &rec)?;
        check_eq!(salvage(&tw), [1, 1, 1, 0, 0]);

        // The witness hands on what they saw. Their friend has a part in the claim now, and nobody
        // else's list reads otherwise.
        let mut report = crate::surface::claim::evidence_of(&row, witness).ok_or("evidence")?;
        report.holder = friend;
        rec.custody[0].evidence.push(report);
        write(&mut tw, &rec)?;
        check_eq!(salvage(&tw), [1, 1, 1, 1, 0]);

        // What one visitor remembers is their own.
        rec.known.push(KnownSalvage {
            principal: owner,
            seen_ic: 200,
            items: vec![KnownItem(KnownWhat::Wreck, 10, 20)],
        });
        write(&mut tw, &rec)?;
        check_eq!(salvage(&tw), [1, 2, 1, 1, 0]);

        // Something that no panel tells was written.
        rec.next_object += 1;
        write(&mut tw, &rec)?;
        check_eq!(salvage(&tw), [1, 2, 1, 1, 0]);

        // The claim is filed, then she is gone.
        rec.custody[0].claim = ClaimSeam::Filed { contract: 5 };
        write(&mut tw, &rec)?;
        check_eq!(salvage(&tw), [2, 3, 2, 2, 0]);
        rec.custody.clear();
        write(&mut tw, &rec)?;
        check_eq!(salvage(&tw), [3, 4, 3, 3, 0]);
        check!(everybody.iter().all(|who| numbers(&tw, *who)[1] == 0));
        Ok(())
    }

    /// A pin with nobody in it but the one who recovered her.
    fn pin_of(casualty: ObjId, tug: ObjId, recoverer: ObjId) -> TenurePin {
        TenurePin {
            casualty,
            tug,
            recoverer,
            pinned_ic: 90,
            tenure: mush_tactics::field_ops::GroundTenure::Unclaimed,
            title: None,
            answering: None,
            answerers: Vec::new(),
            owner_grant: None,
            landholder_authorized: false,
            witnesses: Vec::new(),
        }
    }

    /// **Everybody who asks reads that a field is open, and only those with something there are told
    /// unasked** (Q-53-32). The row does not say when it opened or who opened it.
    #[test]
    fn an_open_field_is_read_by_all_and_told_to_those_it_concerns() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let [miner, lapsed, elsewhere, stranger] =
            ["Miner", "Lapsed", "Elsewhere", "Stranger"].map(|name| tw.spawn_player(name));
        let now = tw.world().world_ic_now().at;
        let claims = handles_mut(&mut tw)?.families.claims.clone();
        let account = mush_core::AccountId::mint("holder", 1)?;
        for (site, letter, holder, lapsed_ic) in [
            ("ahuna_port", 'C', miner, None),
            ("ahuna_port", 'D', lapsed, Some(now - 1)),
            ("occator_port", 'C', elsewhere, None),
        ] {
            let site = CanonicalId::new(site)?;
            let mut tenure = BlockTenure::new(site.clone(), letter, ObjId(70));
            tenure.claim = Some(BlockClaim {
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
                fee: None,
                refund: None,
                lapsed_ic,
            });
            let key = crate::surface::claims::BlockKey { site, letter };
            commit(&mut tw, &claims, &key, tenure)?;
        }
        let everybody = [miner, lapsed, elsewhere, stranger];
        let told = |tw: &TestWorld| everybody.map(|who| numbers(tw, who)[1]);
        let mut rec = SiteRecord::new(CanonicalId::new("ahuna_port")?);
        rec.ordinal = 2;
        rec.promoted = Some(Promotion {
            ordinal: 2,
            at_ic: now,
            by: PromotedBy::Fire {
                pilot: stranger,
                shooter: ObjId(71),
                target: ObjId(72),
            },
            settled: Vec::new(),
            exits: Vec::new(),
        });
        write(&mut tw, &rec)?;
        check_eq!(told(&tw), [1, 0, 0, 0]);
        let open = json!({ "ordinal": 2, "site": "ahuna_port", "port_name": "Ahuna Flank" });
        for who in everybody {
            let frame = pull(&mut tw, who, json!({ "sections": ["open_fields"] }));
            let frame = frame.ok_or("the feed answers")?;
            check_eq!(*rows(&frame["open_fields"])?, vec![open.clone()]);
        }
        rec.next_object += 1;
        write(&mut tw, &rec)?;
        check_eq!(told(&tw), [1, 0, 0, 0]);
        rec.promoted = None;
        write(&mut tw, &rec)?;
        check_eq!(told(&tw), [2, 0, 0, 0]);
        check!(everybody.iter().all(|who| numbers(&tw, *who)[0] == 0));
        Ok(())
    }
}
