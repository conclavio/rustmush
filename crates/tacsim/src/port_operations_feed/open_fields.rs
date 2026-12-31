//! The `open_fields` section of `port.operations`: the sites where a field is open, and who is told of
//! one unasked.

use std::collections::BTreeSet;

use mush_core::{CanonicalId, HookReadContext, ObjId, World};
use serde_json::{Value, json};

use super::{SiteRecords, active_fields, claims, rigs};
use crate::field::parties::{on_ground, site_domain};
use crate::port::coop::helm_holder;
use crate::port::def::BLOCK_LETTERS;
use crate::port::families::PortHandles;
use crate::port_feed_wire::{merged, site_fields};
use crate::port_tick::Reads;
use crate::surface::claims::BlockKey;
use crate::surface::site_record::SiteRecord;

/// **Q-53-32**: everybody who asks may know that a field is open, as `+salvage/ask` tells anybody.
const TOLD_TO_EVERYBODY: bool = true;

/// **Whether `who` may know that a field is open at `site`** when they ask. The other answer to Q-53-32
/// is `false` above, and this same question in the line with which `+salvage` refuses
/// (`claim::books_open`).
fn may_know(reads: &impl Reads, who: ObjId, site: &CanonicalId) -> bool {
    TOLD_TO_EVERYBODY || concerned(reads, site).contains(&who)
}

/// **Whom an open field at `site` concerns**: who has a ship on the pad, a rig on the ground, a standing
/// claim on a block or a place in the field. They are told when it opens and when it settles, without
/// asking.
pub(super) fn concerned(reads: &impl Reads, site: &CanonicalId) -> BTreeSet<ObjId> {
    let w = reads.world();
    let mut who = crate::field::site_audience(reads, site);
    who.extend(active_fields::had_place(w, site));
    let ground = site_domain(w, site).map(|domain| on_ground(w, domain));
    for unit in ground.into_iter().flatten() {
        who.extend(rigs::readers_of_rig(w, unit));
        if crate::field::carrier::is_carrier(w, unit) {
            who.extend(helm_holder(w, unit));
        }
    }
    let now_ic = w.world_ic_now().at;
    let handles = w.module_state::<PortHandles>();
    let holders: Vec<_> = BLOCK_LETTERS
        .into_iter()
        .filter_map(|letter| {
            let site = site.clone();
            let tenure = reads.record(&handles?.families.claims, &BlockKey { site, letter });
            tenure.ok()??.claim.as_ref()
        })
        .filter(|claim| claim.live(now_ic))
        .map(|claim| &claim.holder)
        .collect();
    who.extend(
        w.connected()
            .filter(|who| holders.iter().any(|holder| claims::is_own(w, *who, holder))),
    );
    who
}

/// The sites where a field is open, for a reader who may know of it.
pub(super) fn build_open_fields_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    records: &SiteRecords<'_>,
) -> Value {
    records.list(|site, rec| {
        let told = ctx.is_some_and(|ctx| may_know(ctx, actor, site));
        build_open_field_json(w, site, rec).filter(|_| told)
    })
}

/// That a field is open there, and its number. Never who opened it, which is private, nor when: a list
/// of all sites at once would tell more by that than `+salvage/ask` does.
pub(super) fn build_open_field_json(
    w: &World,
    site: &CanonicalId,
    rec: &SiteRecord,
) -> Option<Value> {
    let promo = rec.promoted.as_ref()?;
    let row = json!({ "ordinal": promo.ordinal });
    Some(merged(row, site_fields(w, Some(site))))
}
