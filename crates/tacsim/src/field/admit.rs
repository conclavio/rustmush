//! **Admission** (doc 32 cut CF.2; Q-CF-16, Q-CF-21, Q-CF-31) and the field host's tick.
//!
//! The `tacsim.field` tick (Coarse, one second; no tick fires while the W-clock is frozen) walks
//! the lane sites. A site whose record is promoted by a hosted door ([`PromotedBy::hosted`]) and
//! has no field running, no resume pending and no close in flight is admitted — once no ramp
//! handoff is in flight on it (Q-H4): every settled rig placed where its leg stopped, then every
//! unit on the ground — the carriers on the pad included, each at a pad pose of its own (doc 32
//! cut CF.3) — checked out under the field's custody mark and handed to a fresh task. A
//! refusal anywhere demotes the site again at once with the reason told to whoever promoted it:
//! no partial admission ever (Q-CF-21).
//!
//! The tick also runs the exits at the ramp and the extractions due (doc 32 cut CF.5), and submits
//! the host's owed `close` writes (a principal with an action already in
//! flight waits a second), and forgets a close once the record shows it landed. Every owed close
//! is durable from the batch that owes it: the site's closing tombstone
//! ([`super::record::FieldClosing`]), written beside the check-ins and deleted with the forget,
//! so a crash between the two lanes never re-admits a finished field (doc 32 §15).
//!
//! **Absent at admission** (doc 45 cut AP.5; Q-45-1, Q-45-2). Admission asks the connection as
//! well as the seat ([`parties::at_controls`]). A unit whose seated player is not at its
//! controls is an absent player's unit from the turn the field takes it in ([`seat_absent`]),
//! through the one door a lost link and a quit already use (`super::absent::hand_over`), so the
//! same record, the same go-home order and the same rule on its fire bind it, and the same way
//! back seats its player again. The three delays are one rule, and the rule is the player's
//! clock, never the field's:
//!
//! - **at once** for a player who is not connected (a quit, a session long ended), or who is
//!   incapacitated or held;
//! - **what is left of five minutes** for a player whose link was lost less than five minutes
//!   before: the seat is theirs, link-dead, and the clock runs from the loss ([`LinksLost`]),
//!   exactly as if the field had been running when the link dropped;
//! - **nothing** for a player at the controls, who is admitted as before.
//!
//! The unit is still checked out as its pilot's seat ([`custody_unit`]), and the hand-over is
//! made in the same world turn, ahead of the kernel's first stepping pulse. That order is on
//! purpose: a seat nobody types at does nothing, where a unit checked out as a bare mind would
//! be under no rule until the host's word reached the kernel (the seat's own hold on its fire
//! binds a pilot's hull only: `crate::arena::conditions`).

use std::collections::BTreeMap;

use mush_core::{CanonicalId, Ctx, EventHook, ObjId, PerceivedRef};
use serde_json::json;

use super::parties::{self, Entrant};
use super::record::{FIELD_LIVE_FORMAT, FieldLive, HeldWall};
use super::{FieldBook, Hosted, PendingFire};
use crate::arena::FieldHost;
use crate::arena::party::{EndCondition, Mark};
use crate::arena::state::{Controller, CustodyOut, CustodyUnit, MatchMode, Pilot};
use crate::surface::site_record::{FieldId, PromotedBy, SiteKey, SiteRecord};

/// **A `close` the host owes the record** (Q-CF-20): submitted by the tick as `actor`.
#[derive(Clone, Debug, PartialEq, Eq, serde::Serialize, serde::Deserialize)]
#[serde(deny_unknown_fields)]
pub(crate) struct OwedClose {
    /// Who submits it: the character who opened the field.
    pub actor: ObjId,
    /// The field's ordinal.
    pub ordinal: u32,
    /// The units it leaves: the record's new unit index.
    pub units: Vec<crate::surface::site_record::LeftUnit>,
    /// **What each principal learned on the ground** (doc 32 cut CF.4; Q-CF-28).
    pub known: Vec<super::known::Learned>,
    /// **The remains it drops** (doc 36 cut GC.3; Q-36-18): one per irrecoverable hull, each
    /// closing its hull's epoch destroyed. Absent from a close written before the cut.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub remains: Vec<crate::surface::site_record::LeftRemains>,
    /// **The minds it carries to their epoch records** (doc 23 cut D-23-18): every licensed hull
    /// the demotion checked in, and every one checked in at the ramp whose `exit` had not yet
    /// laid it down. Absent from a close written before the cut.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub minds: Vec<super::record::CarriedRow>,
    /// **The bay rigs a wrecked carrier took down under their claims** (doc 38a F-23.1): each
    /// rig record is owed its claim's `Destroyed` Close by this close.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub wrecked: Vec<ObjId>,
}

/// The owed closes, by site (module state beside [`FieldBook`]).
#[derive(Clone, Debug, Default)]
pub(crate) struct OwedCloses(pub BTreeMap<CanonicalId, OwedClose>);

/// The character a promotion names: the leader who marked, or the pilot who ordered fire.
#[must_use]
pub(crate) fn promoter(by: &PromotedBy) -> Option<ObjId> {
    match by {
        PromotedBy::Staff { .. } => None,
        PromotedBy::Mark { leader, .. } => Some(*leader),
        PromotedBy::Fire { pilot, .. } => Some(*pilot),
    }
}

/// **`tacsim.field`**: the held resumes first, then the owed closes, then admission.
pub(crate) fn tick(ctx: &mut Ctx<'_>, _tag: &str, _scene: Option<mush_core::SceneId>) {
    if !ctx
        .w
        .module_state::<crate::TacsimStore>()
        .is_some_and(crate::TacsimStore::enabled)
        || ctx.w.world_timeline().is_frozen()
    {
        return;
    }
    super::boot::run_held(ctx);
    submit_owed(ctx);
    // Doc 38a F-03: the irrecoverable claimed hulls whose claims have let them go.
    super::close::land_owed_unplaces(ctx);
    // Doc 41's RS.9a follow-up: a carrier wrecked while docked, outside a field, set down.
    super::close::set_down_docked_wrecks(ctx);
    // Doc 32 cut CF.5: the exits at the ramp and the extractions due.
    super::exit::tick(ctx);
    super::crew::tick(ctx);
    // Doc 32 cut CF.6b: every NPC under an ordered withdrawal asks out at its ramp.
    super::home::tick(ctx);
    let Some(handles) = ctx
        .w
        .module_state::<crate::port::families::PortHandles>()
        .cloned()
    else {
        return;
    };
    let sites: Vec<CanonicalId> = crate::surface::chart::lane_sites(ctx.w)
        .into_iter()
        .map(|site| site.entry)
        .collect();
    for site in sites {
        let key = SiteKey(site.clone());
        let Some(record) = ctx
            .action_state(&handles.families.sites, &key)
            .ok()
            .flatten()
            .cloned()
            .filter(|record| record.key() == key)
        else {
            forget_close(ctx, &site);
            continue;
        };
        let Some(open) = record.promoted.clone() else {
            forget_close(ctx, &site);
            continue;
        };
        let owed_ordinal = ctx
            .w
            .module_state::<OwedCloses>()
            .and_then(|owed| owed.0.get(&site).map(|close| close.ordinal));
        if owed_ordinal.is_some_and(|ordinal| ordinal != open.ordinal) {
            forget_close(ctx, &site);
        }
        if !open.by.hosted() {
            continue;
        }
        // Doc 36 cut GC.1 (Q-36-4): a carrier settled mid-field is owed its admission, and
        // GC.1b takes it in.
        super::carrier::note_arrivals(ctx, &site);
        super::carrier::join_arrivals(ctx, &site);
        // Doc 40 cut FR.3 (§4.4): a launch landed at its ramp, or sent back aboard, joins.
        super::carrier::join_launches(ctx, &site);
        let busy = ctx.w.module_state::<FieldBook>().is_none_or(|book| {
            book.hosted(&site).is_some() || book.pending(&site) || book.closing.contains(&site)
        });
        if busy {
            continue;
        }
        if let Err(why) = admit(ctx, &site, &record) {
            if why.is_empty() {
                continue; // a ramp handoff is still in flight
            }
            tracing::warn!(site = %site, reason = %why, "tacsim: a field could not admit; it demotes");
            if let Some(actor) = promoter(&open.by) {
                ctx.out.sys_to_actor(
                    actor,
                    "tacsim.field",
                    format!(
                        "The field on {} could not open: {why}",
                        site_name(ctx, &site)
                    ),
                );
            }
            owe_close(ctx, &site, &record, None, Vec::new());
        }
    }
}

/// The site's display name.
pub(crate) fn site_name(ctx: &Ctx<'_>, site: &CanonicalId) -> String {
    crate::surface::act::site_name(ctx.w, site)
}

/// A close the record has caught up with, forgotten, and its tombstone with it.
fn forget_close(ctx: &mut Ctx<'_>, site: &CanonicalId) {
    let owed = ctx
        .w
        .module_state_mut::<OwedCloses>()
        .and_then(|owed| owed.0.remove(site))
        .is_some();
    let closing = ctx
        .w
        .module_state_mut::<FieldBook>()
        .is_some_and(|book| book.closing.remove(site));
    if owed || closing {
        super::record::delete_closing(ctx, site);
    }
}

/// **Clamp a close's `known` rows and drop any single carried mind that can never fit an offer**
/// (security hardening CRIT-18): applied at `owe_close` and when restoring tombstones in `boot`.
pub(crate) fn sanitize_close(close: &mut OwedClose) {
    for row in &mut close.known {
        row.clamp();
    }
    close.minds.retain(|row| {
        let fits = super::provider::carried_row_fits(row);
        if !fits {
            tracing::warn!(
                unit = row.unit.0,
                "tacsim: a carried mind exceeds the field offer budget on its own; it is not carried"
            );
        }
        fits
    });
}

/// **Drop any single carried mind on a live record that can never fit an offer** (CRIT-18).
pub(crate) fn sanitize_carried(rows: &mut Vec<super::record::CarriedRow>, site: &CanonicalId) {
    rows.retain(|row| {
        let fits = super::provider::carried_row_fits(row);
        if !fits {
            tracing::warn!(
                site = %site,
                unit = row.unit.0,
                "tacsim: a live field's carried mind exceeds the field offer budget on its own; it is dropped"
            );
        }
        fits
    });
}

/// **A closing tombstone the boot found** (doc 32 §15): its close owed again and the site
/// closing, so the tick neither re-admits the finished field nor loses what it left.
pub(crate) fn restore_closing(w: &mut mush_core::World, mut closing: super::record::FieldClosing) {
    sanitize_close(&mut closing.close);
    let site = closing.site.clone();
    if let Some(book) = w.module_state_mut::<FieldBook>() {
        book.closing.insert(site.clone());
    }
    if let Some(owed) = w.module_state_mut::<super::exit::OwedExits>() {
        for exit in &closing.exits {
            owed.0
                .entry(site.clone())
                .or_default()
                .insert(exit.unit, exit.actor);
        }
    }
    if let Some(owed) = w.module_state_mut::<OwedCloses>() {
        owed.0.insert(site, closing.close);
    }
}

/// **Owe the record a `close`** of the open field with `left` as its unit index (`None`: the
/// index as it stands, for a field that never ran).
pub(crate) fn owe_close(
    ctx: &mut Ctx<'_>,
    site: &CanonicalId,
    record: &SiteRecord,
    left: Option<super::close::Demoted>,
    known: Vec<super::known::Learned>,
) {
    let Some(open) = record.promoted.as_ref() else {
        return;
    };
    let Some(actor) = promoter(&open.by) else {
        return;
    };
    let (units, remains, minds, wrecked) = left.map_or_else(
        || (record.units.clone(), Vec::new(), Vec::new(), Vec::new()),
        |demoted| {
            (
                demoted.left,
                demoted.remains,
                demoted.minds,
                demoted.wrecked,
            )
        },
    );
    if let Some(book) = ctx.w.module_state_mut::<FieldBook>() {
        book.closing.insert(site.clone());
    }
    let mut close = OwedClose {
        actor,
        ordinal: open.ordinal,
        units,
        known,
        remains,
        minds,
        wrecked,
    };
    sanitize_close(&mut close);
    // Doc 32 §15 (the review's CF-1): durable in this batch, beside the check-ins, before the
    // K3 write that cannot share its turn.
    let exits: Vec<super::record::OwedExit> = ctx
        .w
        .module_state::<super::exit::OwedExits>()
        .and_then(|owed| owed.0.get(site))
        .map(|units| {
            units
                .iter()
                .map(|(unit, actor)| super::record::OwedExit {
                    unit: *unit,
                    actor: *actor,
                })
                .collect()
        })
        .unwrap_or_default();
    super::record::write_closing(
        ctx,
        &super::record::FieldClosing {
            format: super::record::FIELD_CLOSING_FORMAT,
            site: site.clone(),
            close: close.clone(),
            exits,
        },
    );
    if let Some(owed) = ctx.w.module_state_mut::<OwedCloses>() {
        owed.0.insert(site.clone(), close);
    }
    submit_owed(ctx);
}

/// **Submit every owed close** whose actor has nothing in flight. When a close carries more minds
/// than fit beside the close payload in one bounded offer (CRIT-18), `op = "carry"` lays minds in
/// chunks first and `op = "close"` runs once the remainder fits.
fn submit_owed(ctx: &mut Ctx<'_>) {
    let Some(action) = ctx
        .w
        .module_state::<crate::port::families::PortHandles>()
        .and_then(|handles| handles.field.clone())
    else {
        return;
    };
    let owed: Vec<(CanonicalId, OwedClose)> = ctx
        .w
        .module_state::<OwedCloses>()
        .map(|owed| owed.0.iter().map(|(s, c)| (s.clone(), c.clone())).collect())
        .unwrap_or_default();
    let now = ctx.w.world_ic_now().at;
    let mut busy = std::collections::BTreeSet::new();
    for (site, mut close) in owed {
        // Prune carried minds already laid on their epoch records (or oversized on their own)
        // before deciding whether another carry chunk is needed.
        let before_minds = close.minds.len();
        close.minds.retain(|row| {
            !super::exit::carried_laid(ctx, row) && super::provider::carried_row_fits(row)
        });
        if close.minds.len() != before_minds {
            if let Some(book) = ctx.w.module_state_mut::<OwedCloses>()
                && let Some(entry) = book.0.get_mut(&site)
            {
                entry.minds.clone_from(&close.minds);
            }
            let exits: Vec<super::record::OwedExit> = ctx
                .w
                .module_state::<super::exit::OwedExits>()
                .and_then(|owed| owed.0.get(&site))
                .map(|units| {
                    units
                        .iter()
                        .map(|(unit, actor)| super::record::OwedExit {
                            unit: *unit,
                            actor: *actor,
                        })
                        .collect()
                })
                .unwrap_or_default();
            super::record::write_closing(
                ctx,
                &super::record::FieldClosing {
                    format: super::record::FIELD_CLOSING_FORMAT,
                    site: site.clone(),
                    close: close.clone(),
                    exits,
                },
            );
        }
        if busy.contains(&close.actor) || ctx.authoritative_pending(close.actor) {
            continue;
        }
        let carry_chunk = super::provider::close_needs_carry_chunk(ctx.w, &site, &close);
        let (op, ordinal) = if carry_chunk {
            (
                "carry",
                u32::try_from(close.minds.len()).unwrap_or(u32::MAX),
            )
        } else {
            ("close", close.ordinal)
        };
        let Some(key) = super::provider::field_key(close.actor, &site, op, ordinal, now) else {
            continue;
        };
        let saved = ctx.actor;
        ctx.actor = close.actor;
        ctx.submit_authoritative(
            action.clone(),
            PerceivedRef::SelfActor,
            Vec::new(),
            json!({ "site": site.to_string(), "op": op }),
            key,
        );
        ctx.actor = saved;
        busy.insert(close.actor);
    }
}

/// **Admit everyone on `site`'s ground** (this module's head). `Err("")` waits for a ramp
/// handoff; any other `Err` is the reason the field refuses.
fn admit(ctx: &mut Ctx<'_>, site: &CanonicalId, record: &SiteRecord) -> Result<(), String> {
    let open = record.promoted.clone().ok_or_else(String::new)?;
    let field = FieldId {
        site: site.clone(),
        ordinal: open.ordinal,
    };
    let domain =
        parties::site_domain(ctx.w, site).ok_or_else(|| "it is not a lane site".to_owned())?;
    // (1) Every ramp handoff on the site finishes first (Q-H4).
    let handles = ctx
        .w
        .module_state::<crate::port::families::PortHandles>()
        .cloned()
        .ok_or_else(|| "the site records are unavailable".to_owned())?;
    for rig in crate::surface::act::world_rigs(ctx.w) {
        let pending = ctx
            .action_state(
                &handles.families.excursions,
                &crate::surface::excursion::RigKey(rig),
            )
            .ok()
            .flatten()
            .is_some_and(|rig| super::provider::handoff_pending(rig, site));
        if pending {
            return Err(String::new());
        }
    }
    // (2) The settled rigs, where their legs stopped (Q-CF-31).
    for settled in &open.settled {
        let Some((on, pose)) = mush_sim::pose_of(ctx.w, settled.tv) else {
            continue;
        };
        if on != domain {
            continue;
        }
        if pose.x_cm != settled.pose.x_cm || pose.y_cm != settled.pose.y_cm {
            let mut at = pose.clone();
            at.x_cm = settled.pose.x_cm;
            at.y_cm = settled.pose.y_cm;
            at.heading_mdeg = settled.pose.heading_mdeg;
            mush_sim::place(ctx, settled.tv, domain, at)
                .map_err(|error| format!("a settled rig could not be placed ({error})"))?;
        }
    }
    // (3) Everyone on the ground, and the cap (Q-CF-21): the casualties and wrecks an earlier
    // field left are admitted but never counted (Q-CF-26, Q-CF-45; doc 32 §15, the review's
    // CF-3a). A carrier counts: no ruling exempts it.
    // Doc 36 cut GC.1 (Q-36-44): a hull held out of the field is a wall, never an entrant.
    // Doc 36 cut GC.4 (Q-36-20): a tow is admitted coupled, and the tug enters at the tow rate.
    // Doc 40 cut FR.5 (§4.1 item 5, Q-40-7): the casualty is a kernel unit of its tug's party,
    // coupled in the arena (`FieldHost::tows`) and trailing it cell for cell, so a hit on it lands
    // by its own geometry; it is never counted (Q-CF-26, `parties::site_population`).
    let carried = crate::surface::tow::carried(record);
    let (held, units): (Vec<ObjId>, Vec<ObjId>) = parties::on_ground(ctx.w, domain)
        .into_iter()
        .partition(|unit| {
            held_out(ctx.w, *unit)
                // Doc 42b cut SU.3 (Q-42b-13): a yielded hull is ground clutter, an inert wall,
                // until somebody takes it in (a tow admits it coupled, as any casualty).
                || (super::raiders::yielded(ctx.w, *unit) && !carried.contains_key(unit))
        });
    // Doc 36a §11 #1: the walls go on the live record too, so every rebuild of the ground
    // lays them as admission did (`ground_with_held`).
    let held_walls: Vec<HeldWall> = held
        .iter()
        .filter_map(|hull| {
            mush_sim::pose_of(ctx.w, *hull).map(|(_, at)| HeldWall {
                hull: *hull,
                pose: crate::surface::site_record::SitePose {
                    x_cm: at.x_cm,
                    y_cm: at.y_cm,
                    heading_mdeg: at.heading_mdeg,
                },
            })
        })
        .collect();
    let walled;
    let record = if held_walls.is_empty() {
        record
    } else {
        walled = with_held_walls(record, &held_walls);
        &walled
    };
    let cap = super::config(ctx.w).max_units;
    // The same count the ramp refuses a launch on (doc 36a §11 row 5, `parties::site_population`).
    let counted = parties::site_population(ctx.w, site, Some(record));
    if u32::try_from(counted).unwrap_or(u32::MAX) > cap {
        return Err(format!(
            "{counted} units are on the ground and a field holds {cap}"
        ));
    }
    // Doc 36a lane 3 (P0-8): and the record's index must have room for everyone, counted or
    // not, so the demotion can never refuse `UnitsFull`.
    index_room(ctx.w, domain)?;
    if units.is_empty() {
        return Err("nobody is on the ground".to_owned());
    }
    let mut entrants = parties::entrants(ctx, site, &units);
    coupled_entrants(&mut entrants, &carried);
    let (mut lettered, rows) = parties::letter(&entrants).map_err(str::to_owned)?;
    // Doc 40 cut FR.1 (Q-38-23): the stance table, read as the field is built; the live record
    // keeps each party's standing Hostile marks so a clear returns to them (§4.2).
    let allied = parties::admit_stances(ctx.w, &entrants, &mut lettered);
    let homes = super::home::homes(ctx.w, &entrants, &rows);
    let definition = super::ground::definition(ctx.w, site, record, homes.clone())?;
    // CF.3 (Q-CF-19): the carriers stand on the pad, clear of everyone else.
    let (carriers, others): (Vec<ObjId>, Vec<ObjId>) = units
        .iter()
        .partition(|unit| super::carrier::is_carrier(ctx.w, **unit));
    // Doc 32 §17: two units on one cell (rigs launched down one ramp) are parted first.
    let mut taken: std::collections::BTreeSet<(u16, u16)> = std::collections::BTreeSet::new();
    super::carrier::unstack(ctx, &definition.terrain, &others, &mut taken)?;
    let pads = super::carrier::pad_poses(ctx.w, site, &definition.terrain, &carriers, &mut taken)?;
    let mut custody = custody(
        ctx, &field, &open.by, &entrants, &lettered, &allied, &rows, &pads, definition,
    )?;
    for (tug, speed) in carried.values() {
        if let Some(unit) = custody.units.iter_mut().find(|unit| unit.id == *tug) {
            unit.mobility.max_speed_cms = unit.mobility.max_speed_cms.min((*speed).max(1));
        }
    }
    custody.host.tows = carried
        .iter()
        .filter(|(casualty, (tug, _))| {
            [**casualty, *tug]
                .iter()
                .all(|id| custody.units.iter().any(|unit| unit.id == *id))
        })
        .map(|(casualty, (tug, _))| (*casualty, *tug))
        .collect();
    // (4) The check-out, all or nothing.
    let mark = mush_sim::deployed::DeployedMark::field(site.as_str(), field.ordinal);
    let mut out: Vec<ObjId> = Vec::new();
    for unit in &units {
        if let Err(error) = mush_tactics::custody::check_out(ctx, *unit, mark.clone()) {
            for back in out {
                let _ = mush_tactics::custody::check_in(ctx, back, None);
            }
            return Err(format!(
                "#{} could not be taken into the field ({error})",
                unit.0
            ));
        }
        out.push(*unit);
    }
    // (5) The task.
    let cfg = super::config(ctx.w);
    let task = ctx
        .w
        .module_state_mut::<FieldBook>()
        .map(FieldBook::next_task)
        .ok_or_else(|| "the field host is unavailable".to_owned())?;
    let live = FieldLive {
        format: FIELD_LIVE_FORMAT,
        field: field.clone(),
        opened_ic: open.at_ic,
        segment: 1,
        at_ms: 0,
        parties: lettered,
        units: rows,
        homes,
        fire: None,
        owed_exits: Vec::new(),
        held: held_walls,
        tally: Vec::new(),
        carried: Vec::new(),
    };
    let field_seed = custody.seed;
    let marks = custody.host.marks.iter();
    let marks = marks.map(|(by, of, mark)| ((*by, *of), *mark)).collect();
    if let Some(book) = ctx.w.module_state_mut::<FieldBook>() {
        book.live.insert(
            site.clone(),
            Hosted {
                task,
                live: live.clone(),
            },
        );
        book.set_seed(site.clone(), field_seed);
        book.tally.remove(site);
        book.marks.insert(site.clone(), marks);
    }
    let opened = crate::arena_bridge::open_field_task(
        ctx,
        task,
        custody,
        crate::arena_task::FieldTerms {
            disengage_ms: cfg.disengage_ms(),
            idle_demote_ms: cfg.idle_demote_ms(),
        },
    );
    if let Err(error) = opened {
        if let Some(book) = ctx.w.module_state_mut::<FieldBook>() {
            book.live.remove(site);
            book.seeds.remove(site);
            book.marks.remove(site);
        }
        for back in out {
            let _ = mush_tactics::custody::check_in(ctx, back, None);
        }
        return Err(match error {
            crate::arena_bridge::OpenMatchError::Arena(
                crate::arena::state::ArenaError::CellImpassable { unit, x, y },
            ) => format!(
                "#{} stands on ({x}, {y}), ground it could never move from",
                unit.0
            ),
            other => format!("its task did not open ({other})"),
        });
    }
    // (6) A fire order waits for the shooter's sensors (Q-CF-14), on the live record too (doc 32
    // §15, the review's CF-6): a restart before the shot owes it again.
    let mut live = live;
    if let PromotedBy::Fire {
        pilot,
        shooter,
        target,
    } = &open.by
        && live.units.iter().any(|row| {
            row.unit == *shooter && row.pilot.as_ref().is_some_and(|(p, _)| *p == *pilot)
        })
        && live.units.iter().any(|row| row.unit == *target)
        && super::provider::surface_sighting_valid(
            ctx.w,
            site,
            domain,
            Some(record),
            *shooter,
            *target,
            true,
        )
        && let Some((_, pose)) = mush_sim::pose_of(ctx.w, *target)
    {
        let (x, y) = crate::surface::excursion::site_cell(pose.x_cm, pose.y_cm);
        if let (Ok(x), Ok(y)) = (u16::try_from(x), u16::try_from(y)) {
            let fire = PendingFire {
                pilot: *pilot,
                shooter: *shooter,
                target_cell: (x, y),
                until_ms: super::FIRE_WINDOW_MS,
            };
            live.fire = Some(fire.clone());
            if let Some(book) = ctx.w.module_state_mut::<FieldBook>() {
                book.fire.insert(site.clone(), fire);
                if let Some(hosted) = book.live.get_mut(site) {
                    hosted.live.fire = live.fire.clone();
                }
            }
        }
    }
    super::record::write_live(ctx, &live);
    // Doc 47 CO.11b (D3): every player with a stake is told the field opened before any line
    // about what their units' minds do in it, so a reconnect queue reads the opening first. The
    // first snapshot's read of the stakes then finds every unit known and says nothing again.
    super::notice::fold(ctx, site, true);
    // Doc 45 cut AP.5 (Q-45-1, Q-45-2): the seats nobody is at pass to their minds now, on the
    // record just written.
    seat_absent(ctx, site, None);
    // Doc 45 unit AP.7 (Q-45-1): and so do the units nobody sits in.
    super::absent::unattended(ctx, site, None);
    let line = super::FIELD_OPENED
        .replace("{n}", &field.ordinal.to_string())
        .replace("{site}", &site_name(ctx, site));
    super::tell_site(ctx, site, &line);
    for hull in &held {
        let line = HELD_OUT
            .replace("{name}", &crate::port::coop::name_of(ctx.w, *hull))
            .replace("{n}", &field.ordinal.to_string());
        super::tell_site(ctx, site, &line);
    }
    tracing::info!(
        site = %site,
        ordinal = field.ordinal,
        task = task.0,
        units = units.len(),
        "tacsim: an IC field opened"
    );
    Ok(())
}

/// **When each player's link was lost** (doc 45 cut AP.5; Q-45-1; RAM, module state): the wall
/// second, by character, for a link lost and not yet back. The world keeps no such second, and a
/// field that opens around a link-dead player's unit must run their five minutes from the loss
/// and not from its own opening. Written by [`LinkWatch`]. A restart forgets every stamp: a
/// session found link-dead with none is read as lost at that moment ([`link_lost_at`]).
#[derive(Clone, Debug, Default)]
pub(crate) struct LinksLost(BTreeMap<ObjId, i64>);

impl LinksLost {
    /// **The stamps nothing reads any more**: a loss the field's five minutes have run out on,
    /// of a character whose session is over (`session_held` answers no). A session still held
    /// link-dead past the five minutes keeps its stamp, so a server whose own grace is longer
    /// never reads as a link lost just now.
    fn stale(&self, now: i64, session_held: impl Fn(ObjId) -> bool) -> Vec<ObjId> {
        self.0
            .iter()
            .filter(|(who, lost)| {
                now.saturating_sub(**lost) >= super::absent::FIELD_LINKDEAD_GRACE_WALL_S
                    && !session_held(**who)
            })
            .map(|(who, _)| *who)
            .collect()
    }
}

/// **The connection facts admission reads later** ([`LinksLost`]): a lost link is stamped, a
/// return clears it, and a session that ends on a lost link keeps its stamp, since the field's
/// five minutes are longer than a server's grace may be (doc 44 cut MW.7, `FB.1`). A clean
/// `QUIT` has no stamp to keep.
#[derive(Debug)]
pub(crate) struct LinkWatch;

impl LinkWatch {
    fn back(ctx: &mut Ctx<'_>, actor: ObjId) {
        if let Some(lost) = ctx.w.module_state_mut::<LinksLost>() {
            lost.0.remove(&actor);
        }
    }

    /// Forget the stamps nothing reads any more ([`LinksLost::stale`]).
    fn prune(ctx: &mut Ctx<'_>) {
        let now = ctx.w.now();
        let stale = ctx
            .w
            .module_state::<LinksLost>()
            .map(|lost| lost.stale(now, |who| ctx.w.is_connected(who)))
            .unwrap_or_default();
        if stale.is_empty() {
            return;
        }
        if let Some(lost) = ctx.w.module_state_mut::<LinksLost>() {
            for who in stale {
                lost.0.remove(&who);
            }
        }
    }
}

impl EventHook for LinkWatch {
    fn connected(&self, ctx: &mut Ctx<'_>, actor: ObjId) {
        Self::back(ctx, actor);
    }

    fn revived(&self, ctx: &mut Ctx<'_>, actor: ObjId) {
        Self::back(ctx, actor);
    }

    /// Every link-dead onset is a fresh loss: the kernel fires this point only when the last
    /// live connection drops, so the player was back in between and the newer second is the
    /// one their five minutes run from, whether or not a return was heard here.
    fn linkdead(&self, ctx: &mut Ctx<'_>, actor: ObjId) {
        Self::prune(ctx);
        let now = ctx.w.now();
        if let Some(lost) = ctx.w.module_state_mut::<LinksLost>() {
            lost.0.insert(actor, now);
        }
    }

    fn disconnected(&self, ctx: &mut Ctx<'_>, _actor: ObjId) {
        Self::prune(ctx);
    }
}

/// **The wall second `who`'s link was lost**, while the field's five minutes from it still run
/// (doc 45 cut AP.5). `None` for a player who quit, or whose five minutes are over, whether or
/// not a server with a longer grace still holds their session. A link-dead session this boot
/// never saw drop (no hook fired) reads as lost now, the rule a restart already takes for a
/// pilot it finds away (`super::absent::at_resume`). A connected player's answer is not read
/// ([`parties::at_controls`] asks the connection first).
#[must_use]
pub(crate) fn link_lost_at(w: &mush_core::World, who: ObjId) -> Option<i64> {
    let now = w.now();
    let stamped = w
        .module_state::<LinksLost>()
        .and_then(|lost| lost.0.get(&who).copied());
    match stamped {
        Some(lost) => {
            (now.saturating_sub(lost) < super::absent::FIELD_LINKDEAD_GRACE_WALL_S).then_some(lost)
        }
        None => (w.is_connected(who) && !w.has_live_conns(who)).then_some(now),
    }
}

/// **The seats nobody is at pass to their minds** (this module's head, "absent at admission";
/// doc 45 cut AP.5): each unit of `site`'s running field, or `only` the one named, whose seated
/// player is not at its controls ([`parties::at_controls`]) and whose row carries no presence
/// record yet. A player who is gone, or not fit, is handed over at once; one whose link was
/// lost inside the five minutes keeps the seat, link-dead, on the clock that started at the
/// loss. A unit whose row already says its mind has it is told to the kernel again
/// (`super::absent::tell_again`). Called once the live record is written and the task is open.
pub(crate) fn seat_absent(ctx: &mut Ctx<'_>, site: &CanonicalId, only: Option<ObjId>) {
    use super::absent::Why;
    use parties::{AtControls, NotThere};
    let seats: Vec<(ObjId, ObjId, Option<super::absent::Away>)> = ctx
        .w
        .module_state::<FieldBook>()
        .and_then(|book| book.hosted(site))
        .map(|hosted| {
            hosted
                .live
                .units
                .iter()
                .filter(|row| only.is_none_or(|unit| unit == row.unit))
                .filter_map(|row| {
                    let (pilot, _) = row.pilot.as_ref()?;
                    Some((row.unit, *pilot, row.away))
                })
                .collect()
        })
        .unwrap_or_default();
    for (unit, pilot, away) in seats {
        if let Some(away) = away {
            if away.handed {
                super::absent::tell_again(ctx, unit);
            }
            continue;
        }
        // The seat names them still: a pilot who has left the cab is not flown for.
        if parties::seated(ctx.w, unit).is_none_or(|(sat, _)| sat != pilot) {
            continue;
        }
        let lost = link_lost_at(ctx.w, pilot);
        match parties::at_controls(ctx.w, Some(pilot), lost) {
            AtControls::Pilot | AtControls::Mind => {}
            AtControls::Away(NotThere::Unfit) => {
                super::absent::hand_over(ctx, unit, pilot, Why::Incapacitated);
            }
            AtControls::Away(NotThere::LinkLost { since_wall_s }) => {
                super::absent::admitted_link_lost(ctx, unit, pilot, since_wall_s);
            }
            AtControls::Away(NotThere::Gone) => {
                // A join is not a field opening: a hull put back in is handed over for the
                // reason its player was away when it left, and a launch as after a quit.
                let why = match only {
                    None => Why::AwayAtAdmission,
                    Some(_) => super::absent::owed_why(ctx.w, unit).unwrap_or(Why::Quit),
                };
                super::absent::hand_over(ctx, unit, pilot, why);
            }
        }
    }
}

/// **A casualty enters under its tug's party** (doc 40 cut FR.5, Q-40-7): each entrant `carried`
/// names takes its tug's key, leader, owner, carrier, affiliations and director flag, so the
/// lettering puts the two in one party; its own epoch stays its own. A casualty whose tug is not
/// an entrant (held out) keeps its own row.
fn coupled_entrants(entrants: &mut [Entrant], carried: &BTreeMap<ObjId, (ObjId, u32)>) {
    for (casualty, (tug, _)) in carried {
        let Some(tug) = entrants
            .iter()
            .find(|entrant| entrant.unit == *tug)
            .cloned()
        else {
            continue;
        };
        if let Some(entrant) = entrants
            .iter_mut()
            .find(|entrant| entrant.unit == *casualty)
        {
            entrant.key = tug.key;
            entrant.leader = tug.leader;
            entrant.owner = tug.owner;
            entrant.carrier = tug.carrier;
            entrant.affiliations = tug.affiliations;
            entrant.director = tug.director;
        }
    }
}

/// **A hull left out of a field** (doc 36 cut GC.1; Q-36-44), told to everyone on the site:
/// `{name}`, `{n}` the ordinal.
pub const HELD_OUT: &str = "The {name} stands out of field {n}: its licensed mind cannot be      taken into a field yet, so it stands as ground nobody crosses.";

/// **Whether the site's record could index everyone on its ground** (doc 36a lane 3, P0-8): a
/// demotion writes a row for every casualty and wreck the field leaves, and every unit on the
/// ground — counted or not, held out, carried — may be one, so a field never opens over, or
/// takes a join past, more units than [`crate::surface::site_record::MAX_LEFT_UNITS`]. The
/// bound is met here, early, where the refusal has a reader; `SiteRecord::demote` then never
/// answers `UnitsFull` for a field this admitted.
///
/// # Errors
///
/// The reason the field refuses, in words.
pub(crate) fn index_room(w: &mush_core::World, domain: mush_sim::DomainId) -> Result<(), String> {
    let standing = parties::on_ground(w, domain).len();
    let bound = crate::surface::site_record::MAX_LEFT_UNITS;
    if standing > bound {
        return Err(format!(
            "{standing} units are on the ground and the site's record indexes {bound}"
        ));
    }
    Ok(())
}

/// **Whether `unit` is left out of a field** (doc 36 cut GC.1; Q-36-44): a hull held by dedicated
/// IC custody that is not the surface host's claim — a hold in a fixed base, which
/// `custody::check_out` refuses — since admission is all or nothing (Q-CF-21) and one such hull
/// used to close every field on its site. It is left on the ground instead, its claim untouched.
/// **Doc 23 cut S.4b-2** (D-23-15): a hold whose claim opened in a carrier's bay is the surface
/// host's, which coexists with the field's mark, so the hull is admitted under its claim's seal.
pub(super) fn held_out(w: &mush_core::World, unit: ObjId) -> bool {
    w.module_state::<mush_tactics::module::UnitStore>()
        .is_some_and(|store| store.is_ic_custodied(unit))
        && mush_sim::ic_exclusion::held_in_hangar(w, unit).is_none()
}

/// **`record` with each `held` hull laid on it as a one-cell object** (doc 36 cut GC.1;
/// Q-36-44), for the field's ground only: its cell reads as a wall ([`super::ground`]), so the
/// hull is an inert obstacle nobody drives through or sees past. The record itself is never
/// written: the hull is no ground object, and its custody and claim stay as they were.
fn with_held_walls(record: &SiteRecord, held: &[HeldWall]) -> SiteRecord {
    use crate::surface::site_record::{GroundKind, GroundObject};
    let mut walled = record.clone();
    let mut id = record
        .objects
        .iter()
        .map(|object| object.id)
        .max()
        .unwrap_or(0);
    for wall in held {
        id = id.saturating_add(1);
        walled.objects.push(GroundObject {
            id,
            pose: wall.pose,
            footprint: 1,
            kind: GroundKind::Remains {
                of: Some(wall.hull),
                mass_kg: 0,
                merged: 1,
            },
            left_ic: 0,
        });
    }
    walled
}

/// **The field's ground as admission laid it** (doc 36a §11 #1): `record` with the live
/// record's held hulls walled on it ([`with_held_walls`]), for every rebuild of the ground — a
/// resume, the void rule's read of the last snapshot, a raider lift's. Before this each rebuilt
/// the ground from the stored record alone, the snapshot's definition digest failed, its returns
/// read empty, and the demotion sent every unit home as it went out.
pub(super) fn ground_with_held(
    w: &mush_core::World,
    site: &CanonicalId,
    record: &SiteRecord,
    homes: Vec<crate::arena::state::EntryZone>,
    held: &[HeldWall],
) -> Result<crate::arena::state::ArenaDefinition, String> {
    if held.is_empty() {
        return super::ground::definition(w, site, record, homes);
    }
    super::ground::definition(w, site, &with_held_walls(record, held), homes)
}

/// **The check-out message** (Q-CF-3, Q-CF-41): each unit at its placement (a carrier at its
/// pad pose, CF.3) under its party's letter, sealed on the ROM over its epoch, its seated pilot carried; the opening mark from the
/// door, the standing friendships, and the host's own end.
#[allow(clippy::too_many_arguments)] // the admission's parts, each read once
fn custody(
    ctx: &Ctx<'_>,
    field: &FieldId,
    by: &PromotedBy,
    entrants: &[Entrant],
    parties: &[super::record::FieldParty],
    allied: &[(crate::arena::PartyId, crate::arena::PartyId)],
    rows: &[super::record::FieldUnit],
    pads: &BTreeMap<ObjId, mush_sim::data::Pose>,
    definition: crate::arena::state::ArenaDefinition,
) -> Result<CustodyOut, String> {
    let catalog = ctx
        .w
        .module_state::<crate::store::TacsimStore>()
        .ok_or_else(|| "the layer is not loaded".to_owned())?
        .definitions()
        .clone();
    let mut units: Vec<CustodyUnit> = Vec::new();
    let mut pilots: Vec<Pilot> = Vec::new();
    let mut slots: BTreeMap<crate::arena::PartyId, u8> = BTreeMap::new();
    for entrant in entrants {
        let party = rows
            .iter()
            .find(|row| row.unit == entrant.unit)
            .map(|row| row.party)
            .ok_or_else(|| format!("#{} has no party", entrant.unit.0))?;
        let pose = match pads.get(&entrant.unit) {
            Some(pad) => pad.clone(),
            None => {
                mush_sim::pose_of(ctx.w, entrant.unit)
                    .ok_or_else(|| format!("#{} is not placed", entrant.unit.0))?
                    .1
            }
        };
        let slot = {
            let next = slots.entry(party).or_insert(0);
            *next = next.saturating_add(1);
            *next
        };
        let (unit, pilot) = custody_unit(ctx, entrant, party, pose, slot)?;
        units.push(unit);
        pilots.extend(pilot);
    }
    let party_of = |unit: ObjId| {
        rows.iter()
            .find(|row| row.unit == unit)
            .map(|row| row.party)
    };
    let mut marks = Vec::new();
    if let PromotedBy::Mark { leader, by, of } = by
        && let (Some(by_party), Some(of_party)) = (party_of(*by), party_of(*of))
        && by_party != of_party
        && parties
            .iter()
            .find(|party| party.party == by_party)
            .is_some_and(|party| party.leader == Some(*leader))
    {
        marks.push((by_party, of_party, Mark::Hostile));
    }
    // The standing Hostile marks (doc 40 cut FR.1): a fixture raider's on every other party (doc
    // 32 cut CF.6, Q-CF-44) and each declared Hostile, from the parties' own rows.
    marks.extend(parties::standing_marks(parties, None));
    let mut friends = parties::friends(entrants, parties);
    for pair in allied {
        if !friends.contains(pair) {
            friends.push(*pair);
        }
    }
    friends.sort_unstable();
    // `[tacsim.field]`'s pinned seed, when a test or a replay sets one (`FieldConfig::seed`).
    let seed = super::config(ctx.w).seed.unwrap_or_else(|| {
        crate::match_::seed_for(
            crate::arena_task::MatchId(u64::from(field.ordinal)),
            ctx.w.now(),
        )
    });
    Ok(CustodyOut {
        definition,
        units,
        pilots,
        resolution: crate::match_::resolution_for(&catalog),
        seed,
        mode: MatchMode::Skirmish,
        host: FieldHost {
            all_hostile: false,
            marks,
            friends,
            end: EndCondition::Host,
            every_class: true,
            weapons_hold: true,
            tows: Vec::new(),
        },
    })
}

/// **One entrant's check-out row** (doc 32 cut CF.2, factored out of the admission's check-out by
/// doc 36 cut GC.1b, so an arrival joining a running field is built by the same path): its unit
/// at `pose` under `party`, sealed on the ROM over its epoch, and its seated pilot.
///
/// **Doc 45 cut AP.5.** The row names the seat, whoever is at it: a seated player's unit is
/// checked out as [`Controller::Pilot`] with their seat even when they are not connected, and
/// the caller hands it to its mind in the same world turn ([`seat_absent`], at admission and at
/// a join's answer). Until that word reaches the kernel the unit is a seat nobody types at,
/// which does nothing; checked out as [`Controller::Mind`] it would be a mind under no rule.
pub(super) fn custody_unit(
    ctx: &Ctx<'_>,
    entrant: &Entrant,
    party: crate::arena::PartyId,
    pose: mush_sim::data::Pose,
    slot: u8,
) -> Result<(CustodyUnit, Option<Pilot>), String> {
    let store = ctx
        .w
        .module_state::<crate::store::TacsimStore>()
        .ok_or_else(|| "the layer is not loaded".to_owned())?;
    let catalog = store.definitions();
    let cfg = store.config();
    let now = ctx.w.world_ic_now().at;
    let cells = mush_tactics::module::unit_of(ctx.w, entrant.unit)
        .cloned()
        .ok_or_else(|| format!("#{} has no tactical unit record", entrant.unit.0))?;
    // A hired NPC in the seat flies the doctrine under its delivered orders (doc 32 cut CF.6,
    // Q-CF-42): its hull is the mind's, and its seat stays bound below so its own frame — what
    // the NPC sees — reaches the host's executor (`super::orders`).
    let controller = match &entrant.pilot {
        Some((pilot, _)) if !super::orders::is_npc(ctx.w, *pilot) => Controller::Pilot,
        _ => Controller::Mind,
    };
    let weapons = crate::match_::weapon_summaries(catalog, &cells);
    let rule_weapons: Vec<crate::arena::rules::RuleWeapon> = weapons
        .iter()
        .map(|weapon| crate::arena::rules::RuleWeapon {
            id: weapon.id.clone(),
            rounds_max: weapon.count_per_load,
        })
        .collect();
    let sortie = entrant
        .epoch
        .unwrap_or_else(|| crate::arena::mind::SortieId::ic(entrant.unit, now));
    let principal = entrant
        .leader
        .map(|id| crate::deliberation::CharacterRef::Character { id });
    // Doc 23 cut S.4b-2 (D-23-17 (a), D-23-23 step 3): a rig whose claim is open is admitted
    // under the claim's own retained seal, never the ROM; the arena installs its runner from
    // the claim's retained source (`arena_bridge::sealed_sources`). Every other entrant, a
    // claim the book no longer holds, and any hull whose fitted core has since been seized or
    // forfeited (`core_impounded`, P2-TSC-4) seals the ROM as before.
    let impounded = crate::match_::seal::core_impounded(ctx.w, &cells);
    let claimed = (!impounded)
        .then_some(entrant.claim)
        .flatten()
        .and_then(|open| crate::minds::ic_sortie::claim_seal(ctx.w, open));
    let seal = resolve_admit_seal(
        entrant.unit,
        &cells,
        &rule_weapons,
        sortie,
        principal,
        cfg,
        claimed,
        impounded,
    )?;
    let unit = CustodyUnit {
        id: entrant.unit,
        team: party,
        pose,
        mobility: crate::match_::tracked_rules(&cells),
        sensor_height_cm: crate::match_::sensor_height_cm(catalog, &cells),
        sensor: crate::match_::sensor_profile(catalog, &cells),
        weapons,
        profile: crate::match_::unit_profile(catalog, &cells),
        gunnery: crate::arena::resolution::STOCK_GUNNERY,
        controller,
        slot,
        seal,
        unit: cells,
    };
    let pilot = entrant.pilot.as_ref().map(|(pilot, station)| Pilot {
        unit: entrant.unit,
        pilot: *pilot,
        station: station.clone(),
        epoch: 1,
    });
    Ok((unit, pilot))
}

/// Resolve the [`crate::arena::MindSeal`] for a field entrant (P2-TSC-4): an open `ic_sortie`
/// claim seal is trusted only while the fitted core is NOT impounded; once seized or forfeited
/// (`impounded == true`), force `seal_rom_for(..., impounded: true)` (Class 0 governed ROM).
#[allow(clippy::too_many_arguments)]
fn resolve_admit_seal(
    unit: ObjId,
    cells: &mush_tactics::TacticalUnit,
    rule_weapons: &[crate::arena::rules::RuleWeapon],
    sortie: crate::arena::mind::SortieId,
    principal: Option<crate::deliberation::CharacterRef>,
    cfg: &crate::config::TacsimConfig,
    claimed: Option<crate::arena::MindSeal>,
    impounded: bool,
) -> Result<crate::arena::MindSeal, String> {
    let claimed = (!impounded)
        .then_some(claimed)
        .flatten()
        .filter(|seal| seal.unit == unit);
    match claimed {
        Some(seal) => Ok(seal),
        None => crate::match_::seal::seal_rom_for(
            unit,
            cells,
            rule_weapons,
            sortie,
            &crate::match_::seal::IcSealConfig {
                minds: &cfg.minds,
                reflex: &cfg.arena.reflex,
                principal,
                impounded,
            },
        )
        .map_err(|error| format!("#{} could not be sealed ({error})", unit.0)),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::surface::site_record::{GroundKind, SitePose};

    /// **P2-TSC-4**: even if an `ic_sortie` claim was opened before `@registry/seize` or
    /// `@registry/forfeit`, field admission must ignore `claim_seal` when `impounded` is `true`
    /// and force `seal_rom_for(..., impounded: true)` (Class 0, governed, ROM).
    #[test]
    fn p2_tsc_4_impounded_core_forces_rom_seal_over_open_ic_sortie_claim() {
        use crate::arena::core::CoreClass;
        use crate::arena::mind::{SealEngine, SortieId};

        let unit = ObjId(77);
        let cfg = crate::config::TacsimConfig::default();
        let cells = crate::arena::test_support::tactical_unit_cored(unit, CoreClass::I);
        let rule_weapons = vec![crate::arena::rules::RuleWeapon {
            id: smol_str::SmolStr::new_static("cannon"),
            rounds_max: 40,
        }];
        let sortie = SortieId::ic(unit, 1_000);

        // Simulate a Class I claim seal that was opened before seizure/forfeiture.
        let pre_seizure_claim = crate::match_::seal::seal_rom_for(
            unit,
            &cells,
            &rule_weapons,
            sortie,
            &crate::match_::seal::IcSealConfig {
                minds: &cfg.minds,
                reflex: &cfg.arena.reflex,
                principal: None,
                impounded: false,
            },
        )
        .expect("pre-seizure Class I seal");
        assert_eq!(pre_seizure_claim.class, CoreClass::I);
        assert!(pre_seizure_claim.core.is_some());

        // When NOT impounded, the open claim seal is preserved.
        let healthy = resolve_admit_seal(
            unit,
            &cells,
            &rule_weapons,
            sortie,
            None,
            &cfg,
            Some(pre_seizure_claim.clone()),
            false,
        )
        .expect("healthy admission");
        assert_eq!(healthy, pre_seizure_claim);
        assert_eq!(healthy.class, CoreClass::I);

        // Once seized/forfeited (`impounded == true`), the open claim seal MUST be ignored
        // and replaced by the Class 0 governed ROM seal (`NO_CORE_FALLBACK`).
        let impounded = resolve_admit_seal(
            unit,
            &cells,
            &rule_weapons,
            sortie,
            None,
            &cfg,
            Some(pre_seizure_claim),
            true,
        )
        .expect("impounded admission falls back to ROM");
        assert_eq!(impounded.class, CoreClass::Zero);
        assert!(impounded.governed);
        assert_eq!(impounded.core, None);
        assert_eq!(impounded.engine, SealEngine::Native);
        assert_eq!(
            impounded.fallback.as_deref(),
            Some(crate::match_::seal::NO_CORE_FALLBACK)
        );
        assert!(!impounded.lifts_floor());
    }

    /// **Doc 45 cut AP.5** (Q-45-1): a stamp is forgotten only once its five minutes are over
    /// and its session with them.
    #[test]
    fn ap5_a_lost_links_stamp_is_kept_while_anything_reads_it() {
        let grace = super::super::absent::FIELD_LINKDEAD_GRACE_WALL_S;
        let (early, late, held) = (ObjId(7), ObjId(8), ObjId(9));
        let mut lost = LinksLost::default();
        lost.0.insert(early, 1_000);
        lost.0.insert(held, 1_000);
        lost.0.insert(late, 1_200);
        let session_held = |who: ObjId| who == held;
        assert!(
            lost.stale(1_000 + grace - 1, session_held).is_empty(),
            "a second short of five minutes every stamp stands"
        );
        assert_eq!(
            lost.stale(1_000 + grace, session_held),
            vec![early],
            "at five minutes a session that is over is forgotten; one still held link-dead \
             keeps its stamp, and a later loss its own five minutes"
        );
    }

    /// **Doc 36 cut GC.1's licensed-mind gate** (Q-36-44): a held hull stands in the field's
    /// ground as a one-cell wall at its own cell, beside the record's own objects, and the record
    /// the host keeps is untouched, so the hull's claim and custody are never written.
    #[test]
    fn gc1_a_licensed_mind_hull_is_left_out_of_the_field_as_a_wall() {
        let site = CanonicalId::new("ahuna_flank").expect("canonical");
        let record = SiteRecord::new(site);
        let hull = ObjId(41);
        let at = SitePose::at_cell(120, 128);
        let walled = with_held_walls(&record, &[HeldWall { hull, pose: at }]);
        assert!(record.objects.is_empty(), "the kept record gains nothing");
        assert_eq!(walled.objects.len(), 1);
        let wall = &walled.objects[0];
        assert_eq!(wall.pose.cell(), (120, 128));
        assert_eq!(wall.footprint, 1, "one cell: the hull's own");
        assert!(matches!(wall.kind, GroundKind::Remains { of: Some(of), .. } if of == hull));
        // A second held hull takes the next number, after the record's own objects.
        let again = with_held_walls(
            &walled,
            &[HeldWall {
                hull: ObjId(42),
                pose: SitePose::at_cell(10, 10),
            }],
        );
        assert_eq!(
            again.objects.iter().map(|o| o.id).collect::<Vec<_>>(),
            vec![1, 2]
        );
    }
}
