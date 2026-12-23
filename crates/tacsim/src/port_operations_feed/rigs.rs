//! The `rigs` section of `port.operations`: leased and owned rigs, and what they are doing.

use std::cmp::Reverse;
use std::collections::BTreeSet;

use mush_core::{CanonicalId, HookReadContext, ObjId, World};
use mush_economy::Amount;
use serde_json::{Value, json};

use super::{gate_json, money_json};
use crate::port::board::money;
use crate::port::boarding::cab_of;
use crate::port::coop::name_of;
use crate::port::equipment::rig_loans;
use crate::port::families::PortHandles;
use crate::port::owned::{title_view_for, title_views_dark, title_views_for};
use crate::port::ship::hull_view;
use crate::port::site_map::excursion_log;
use crate::port::tv::{self, RigPlace, SlotRig, TvLease, TvLeaseStatus};
use crate::port_feed_wire::{capped, marked, merged, site_fields};
use crate::store::TacsimStore;
use crate::surface::excursion::{
    ExcursionId, PlanView, RigKey, RigRecord, TvRec, TvRecState, TvState,
};
use crate::surface::plan::plan_view_for;
use crate::surface::tick::projection_of_plan;

/// Maximum terrain vehicles returned per frame.
const MAX_RIGS: usize = 16;
/// Maximum recent rig log lines returned per rig.
const MAX_RIG_LOG_LINES: usize = 8;

fn tv_lease_status_label(status: TvLeaseStatus) -> &'static str {
    match status {
        TvLeaseStatus::Active => "active",
        TvLeaseStatus::Forfeit => "forfeit",
        TvLeaseStatus::Returned => "returned",
    }
}

fn tv_state_label(state: TvState) -> &'static str {
    match state {
        TvState::Bay => "bay",
        TvState::Out => "out",
        TvState::Held => "held",
        TvState::Parked => "parked",
    }
}

/// The telemetry `actor` may read of the rig on `lease`: null unless the lease is live and the
/// rig's record is the lessee's own work (B-481). The record is keyed by the rig, so on a returned
/// lease it is the next lessee's, and on a new one it is still the last lessee's. A fill plan names
/// its own author, so a lessee's plan is sent whoever wrote the record, by the rule `+tv` and the
/// site map ask.
fn build_telemetry_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    lease: &TvLease,
    now_ic: i64,
) -> Option<Value> {
    if !lease.live() {
        return None;
    }
    let rec = match store.tv_rec(lease.tv) {
        Some(TvRecState::Present(rec)) => Some(rec),
        Some(TvRecState::Unreadable) => return Some(json!({ "record_unreadable": true })),
        None => None,
    };
    // The rig's own record says who works for the lessee and what she has open. Without it a rig
    // out on the ground would read as one with nothing written (B-552).
    let rig: Option<&RigRecord> = match ctx.zip(w.module_state::<PortHandles>()) {
        None => None,
        Some((hook, handles)) => {
            match hook.action_state(&handles.families.excursions, &RigKey(lease.tv)) {
                Ok(rig) => rig,
                Err(error) => {
                    tracing::warn!(tv = lease.tv.0, %error, "tacsim: a rig record cannot be read");
                    return Some(json!({ "record_unreadable": true }));
                }
            }
        }
    };
    let plan = plan_view_for(rig.and_then(|rig| rig.plan.as_ref()), Some(actor));
    let own = |operator: ObjId| {
        operator == actor
            || rig
                .and_then(|rig| rig.field_crew.as_deref())
                .is_some_and(|crew| crew.works_for(operator, actor))
    };
    let Some(rec) = rec.filter(|rec| rec.operator.is_some_and(own)) else {
        // Nothing of theirs is written yet. A plan they filed still shows, on a fresh record.
        let plan = plan?;
        let fresh = projection_of_plan(w, rig?)?;
        return Some(build_tv_rec_json(w, &fresh, Some(&plan), None, now_ic));
    };
    let open = rig
        .and_then(|rig| rig.excursion.as_ref())
        .map(|excursion| excursion.id);
    Some(build_tv_rec_json(w, rec, plan.as_ref(), open, now_ic))
}

/// `open` is the rig's open excursion: the run and the log are that excursion's or empty. `plan` is
/// the reader's own; it outlives an excursion, since a plan makes several trips.
fn build_tv_rec_json(
    w: &World,
    rec: &TvRec,
    plan: Option<&PlanView>,
    open: Option<ExcursionId>,
    now_ic: i64,
) -> Value {
    let on_open = open.is_some() && rec.excursion == open;
    let pose_json = rec.pose.map(|p| {
        json!({
            "x_cm": p.x_cm,
            "y_cm": p.y_cm,
            "heading_mdeg": p.heading_mdeg,
        })
    });
    let act_json = rec.act.map(|a| {
        json!({
            "ordinal": a.ordinal,
            "kind": a.kind.word(),
            "due_ic": a.due_ic,
            "remaining_ic_secs": a.due_ic.saturating_sub(now_ic).max(0),
        })
    });
    let run_json = rec.run.as_ref().filter(|_| on_open).map(|r| {
        json!({
            "ordinal": r.ordinal,
            "cycle": r.k,
            "cycles": r.cycles,
            "due_ic": r.due_ic,
            "remaining_ic_secs": r.due_ic.saturating_sub(now_ic).max(0),
            "pocket": (!r.addr.is_empty()).then_some(r.addr.as_str()),
            "good": r.good.as_ref().map(CanonicalId::as_str),
            "stopping": r.stop,
            "blind": r.blind,
        })
    });
    let plan_json = plan.map(|p| {
        json!({
            "no": p.no,
            "state": p.state.as_str(),
            "step": p.step,
            "steps": p.steps,
            "next": p.next,
            "deadline_ic": p.deadline_ic,
            "remaining_ic_secs": p.deadline_ic.saturating_sub(now_ic).max(0),
            "end": p.end.as_deref(),
        })
    });
    let mut log = open.map_or_else(Vec::new, |open| excursion_log(rec, open));
    log.reverse();
    let recent_log = capped(log, MAX_RIG_LOG_LINES, |l| {
        json!({
            "at_ic": l.at_ic,
            "text": l.text.as_str(),
        })
    });

    let telemetry = json!({
        "record_unreadable": false,
        "state": tv_state_label(rec.state),
        "pose": pose_json,
        "act": act_json,
        "run": run_json,
        "plan": plan_json,
        "waypoint_count": rec.leg.as_ref().map_or(0, |l| l.waypoints.len()),
        "recent_log": recent_log,
    });
    merged(telemetry, site_fields(w, rec.site.as_ref()))
}

/// **What `+tv` prints of one rig**: where it is, its charge, its hopper and its posture. All of it
/// is null on a lease that is over, because the rig is somebody else's by then.
fn build_status_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    lease: &TvLease,
    now_ic: i64,
) -> Value {
    let lease = Some(lease).filter(|lease| lease.live());
    let rig = |tv: ObjId| -> Option<Option<&RigRecord>> {
        let handles = w.module_state::<PortHandles>()?;
        let families = &handles.families;
        ctx?.action_state(&families.excursions, &RigKey(tv)).ok()
    };
    let record = lease.and_then(|lease| rig(lease.tv));
    let charge = lease
        .zip(record)
        .and_then(|(lease, record)| tv::rig_charge_pct(w, lease.tv, record, now_ic));
    let hopper = lease
        .zip(ctx)
        .and_then(|(lease, ctx)| tv::hopper_load_of(ctx, lease.tv).ok());
    let place = lease.and_then(|lease| {
        let view = hull_view(w, lease.hull)?;
        let berth = crate::surface::act::site_berth(w, &view).ok();
        let place = tv::rig_place(w, &view, berth.as_ref(), lease.tv);
        let (kind, ramp_m) = match place {
            RigPlace::Bay => ("bay", None),
            RigPlace::Ground { ramp_m } => ("ground", Some(ramp_m)),
            RigPlace::Away => ("away", None),
        };
        let text = tv::place_words(w, &view, berth.as_ref(), place);
        let site = berth.as_ref().filter(|_| ramp_m.is_some());
        Some(merged(
            json!({ "kind": kind, "text": text, "ramp_m": ramp_m }),
            site_fields(w, site.map(|berth| &berth.entry)),
        ))
    });
    json!({
        "where": place,
        "charge_pct": charge,
        "hopper_kg": hopper.map(|(kg, _)| kg),
        "hopper_capacity_kg": hopper.map(|(_, capacity)| capacity),
        "queued_unload": record.map(|record| record.is_some_and(|rig| rig.queued.is_some())),
        "posture": lease.map(|lease| crate::posture::record::of(w, lease.tv).as_str()),
    })
}

/// **What the reader may do with one rig**: hand it back, sign for its loans, sit in its cab.
fn build_acts_json(ctx: &HookReadContext<'_>, w: &World, actor: ObjId, lease: &TvLease) -> Value {
    let rented = !lease.is_house();
    let returned = rented.then(|| tv::may_return(ctx, actor, lease));
    let terms = returned.as_ref().and_then(|terms| terms.as_ref().ok());
    let terms = terms.map(|terms| {
        let amounts = [
            money_json(w, "restoration", terms.restoration_minor),
            money_json(w, "deposit_released", Some(terms.released_minor)),
            money_json(w, "debt", Some(terms.debt_minor)),
        ];
        let first = json!({ "is_write_off": terms.write_off });
        amounts.into_iter().fold(first, merged)
    });
    let loans = rented.then(|| rig_loans(ctx, actor, lease));
    let (loans, offer) = match loans {
        None => (None, None),
        Some(Err(line)) => (None, Some(Err(line))),
        Some(Ok(on_record)) => (Some(on_record.loans), on_record.offer),
    };
    let loans = loans.map(|loans| -> Vec<Value> {
        let row = |loan: crate::port::equipment::Loan| {
            json!({
                "grant_id": loan.grant,
                "capability": loan.capability.as_str(),
                "is_allowed": loan.allowed,
                "is_delegable": loan.delegable,
            })
        };
        loans.into_iter().map(row).collect()
    });
    let cab = cab_of(ctx, actor, lease);
    let seat = json!({
        "station": cab.station.map(|station| station.to_string()),
        "is_inside": cab.inside,
    });
    let seat = merged(seat, gate_json("board", Some(cab.board)));
    let acts = json!({
        "is_reached_by_tv": tv::is_reached_by_tv(ctx, actor, lease),
        "return_terms": terms,
        "loans": loans,
        "cab": merged(seat, gate_json("leave", Some(cab.leave))),
    });
    let acts = merged(
        acts,
        gate_json("return", returned.map(|terms| terms.map(drop))),
    );
    merged(acts, gate_json("sign_loans", offer))
}

/// The keys of [`build_acts_json`], for a rig that the reader has no more.
fn no_acts() -> Value {
    let keys = ["is_reached_by_tv", "return_terms", "loans", "cab"];
    let none = keys.map(|key| (key.to_owned(), Value::Null));
    let acts = Value::Object(none.into_iter().collect());
    let acts = merged(acts, gate_json("return", None));
    merged(acts, gate_json("sign_loans", None))
}

/// One rig of the reader's. A rig they own comes as a view in the shape of a lease with no fee and an
/// endless term, so everything a lease alone has is null on its row.
fn build_rig_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    lease: &TvLease,
    now_ic: i64,
) -> Value {
    let rig = json!({
        "tv_id": lease.tv.to_string(),
        "tv_name": name_of(w, lease.tv),
        "mark": lease.mark.as_str(),
        "hull_id": lease.hull.to_string(),
        "hull_name": name_of(w, lease.hull),
        "slot": lease.slot,
        "telemetry": build_telemetry_json(ctx, w, store, actor, lease, now_ic),
    });
    let rig = merged(rig, build_status_json(ctx, w, lease, now_ic));
    let acts = ctx
        .filter(|_| lease.live())
        .map_or_else(no_acts, |ctx| build_acts_json(ctx, w, actor, lease));
    let rig = merged(rig, acts);
    let mut of_lease = build_lease_json(w, lease, now_ic);
    if lease.is_house()
        && let Value::Object(fields) = &mut of_lease
    {
        fields.values_mut().for_each(|value| *value = Value::Null);
        fields.insert("standing".to_owned(), json!("title"));
    }
    merged(rig, of_lease)
}

/// What a row says of the lease itself.
fn build_lease_json(w: &World, lease: &TvLease, now_ic: i64) -> Value {
    // Staff can end a lease that the record still has as running (B-547).
    let ended = !lease.live() || !tv::rig_lease_live(w, lease);
    let running = lease.status == TvLeaseStatus::Active && !ended;
    let past_term = running && now_ic >= lease.term_ends_ic;
    let remaining_term_ic_secs = if running {
        lease.term_ends_ic.saturating_sub(now_ic).max(0)
    } else {
        0
    };
    let owed = tv::term_owed(w, lease, now_ic);
    let row = json!({
        "standing": "lease",
        "lease_id": lease.lease,
        "status": tv_lease_status_label(lease.status),
        "lease_ended": ended,
        "past_term": past_term,
        "terms_due": owed.map_or(0, |(due, _)| due),
        "fee_minor": lease.fee_minor,
        "fee_text": money(w, Amount::from_minor(lease.fee_minor)),
        "deposit_minor": lease.deposit_minor,
        "deposit_text": money(w, Amount::from_minor(lease.deposit_minor)),
        "leased_at_ic": lease.leased_at_ic,
        "term_ends_ic": lease.term_ends_ic,
        "remaining_term_ic_secs": remaining_term_ic_secs,
        "terms_paid": lease.terms_paid,
        "ended_at_ic": lease.ended_at_ic,
        "repossessed": lease.repossessed,
        "written_off": lease.written_off,
        "wreck_aboard_ic": lease.wreck_aboard_ic,
        "loans_issued": lease.loans_issued,
    });
    merged(
        row,
        money_json(w, "owed", Some(owed.map_or(0, |(_, owed)| owed))),
    )
}

/// **The bay that `+tv` reads for the reader**, slot by slot, the empty ones and other people's
/// rigs too. Of another's rig it has what `+tv` prints and the reader needs to find a free slot.
fn build_bay_json(w: &World, actor: ObjId, own: &[&TvLease]) -> Value {
    let (hull, slots) = match tv::bay_of(w, actor) {
        Ok(bay) => bay,
        Err(line) => return json!({ "bay": Value::Null, "bay_blocked_text": line }),
    };
    let slot = |(n, rig): (u8, SlotRig)| {
        let (holder, mark, tv) = match rig {
            SlotRig::Empty => ("empty", None, None),
            SlotRig::Unlisted(mark) => ("unlisted", Some(mark), None),
            SlotRig::Listed(lease) if own.iter().any(|row| row.live() && row.tv == lease.tv) => {
                ("own", Some(lease.mark), Some(lease.tv.to_string()))
            }
            SlotRig::Listed(lease) => ("other", Some(lease.mark), None),
        };
        json!({ "slot": n, "holder": holder, "mark": mark, "tv_id": tv })
    };
    let bay = json!({
        "hull_id": hull.to_string(),
        "hull_name": name_of(w, hull),
        "slots": slots.into_iter().map(slot).collect::<Vec<_>>(),
    });
    json!({ "bay": bay, "bay_blocked_text": Value::Null })
}

/// **What Occator leases**, a row for each design.
fn build_lease_offers_json(ctx: &HookReadContext<'_>, w: &World, actor: ObjId) -> Vec<Value> {
    tv::lease_offers(ctx, actor)
        .into_iter()
        .map(|offer| {
            let next = offer.take.as_ref().ok();
            let row = json!({
                "design": offer.word,
                "unit": offer.unit.as_str(),
                "term_ic_days": offer.term_ic_days,
                "slot": next.map(|(slot, _)| slot),
                "mark": next.map(|(_, mark)| mark),
            });
            let row = merged(row, money_json(w, "fee", offer.fee_minor));
            let row = merged(row, money_json(w, "deposit", offer.deposit_minor));
            merged(row, gate_json("lease", Some(offer.take.map(drop))))
        })
        .collect()
}

/// Whoever has a row for `tv` while it works: its lessee, or those who hold its title.
pub(super) fn readers_of_rig(w: &World, tv: ObjId) -> BTreeSet<ObjId> {
    let store = w.module_state::<TacsimStore>();
    let lessee = store
        .and_then(|store| store.tv_lease_on(tv))
        .map(|lease| lease.pilot);
    let titled = crate::port::owned::rig_row(w, tv).is_some();
    w.connected()
        .filter(|who| titled && title_view_for(w, tv, *who).is_some())
        .chain(lessee)
        .collect()
}

/// Those who are on and read the slots of `hull`'s bay.
pub(super) fn readers_of_bay(w: &World, hull: ObjId) -> BTreeSet<ObjId> {
    w.connected()
        .filter(|who| tv::bay_of(w, *who).is_ok_and(|(theirs, _)| theirs == hull))
        .collect()
}

/// The rigs the reader leases or owns: running before forfeit before returned, then by bay slot, the
/// newest first.
pub(super) fn build_rigs_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    now_ic: i64,
    include_returned: bool,
) -> Value {
    let owned = title_views_for(w, actor);
    let mut leases: Vec<&TvLease> = store
        .tv_leases_of(actor)
        .chain(&owned)
        .filter(|l| include_returned || l.status != TvLeaseStatus::Returned)
        .collect();
    leases.sort_by_key(|l| {
        let rank = match l.status {
            TvLeaseStatus::Active => 0_u8,
            TvLeaseStatus::Forfeit => 1,
            TvLeaseStatus::Returned => 2,
        };
        (rank, l.slot, Reverse(l.lease))
    });
    let bay = build_bay_json(w, actor, &leases);
    let list = capped(leases, MAX_RIGS, |l| {
        build_rig_json(ctx, w, store, actor, l, now_ic)
    });
    // A lease that does not read is on this list when it still names the reader, as `+tv` has it.
    let unreadable = store.tv_lease_unreadable_for(actor) || title_views_dark(w, actor);
    let list = marked(merged(list, bay), unreadable);
    let desk = json!({
        "quiet_soundings": store.tv_quiet(actor),
        "lease_offers": ctx.map(|ctx| build_lease_offers_json(ctx, w, actor)),
    });
    merged(list, desk)
}

#[cfg(test)]
pub(super) mod tests {
    use super::*;
    use mush_core::ObjKind;
    use mush_org::PrincipalId;

    use crate::detachment::sortie::{FlightKey, OperationId, SurfaceCrew};
    use crate::port::tv::{TV_LEASE_SCHEMA, TvLeaseState};
    use crate::port_feed_wire::test_rig::{
        commit, foreign_handles, handles_mut, name_faults, port_map_at_ceres, rows, wired_world,
        with_ctx, yard_rig, yard_ship,
    };
    use crate::port_operations_feed::tests::{TestResult, enabled_world, pull};
    use crate::surface::excursion::{
        ActKind, ActView, Excursion, RunView, TV_REC_SCHEMA, TvLogLine, TvPose,
    };
    use crate::surface::plan::{FillPlan, FillState, PLAN_BOUND_IC_SECS, PlanStep, PlanTally};

    pub(crate) fn lease_of(
        lease: u64,
        tv: ObjId,
        hull: ObjId,
        pilot: ObjId,
        status: TvLeaseStatus,
    ) -> TvLease {
        TvLease {
            schema: TV_LEASE_SCHEMA,
            lease,
            tv,
            mark: "OWP-TV-01".to_owned(),
            pilot,
            hull,
            slot: 1,
            hold: 500 + lease,
            fee_minor: 140_000,
            deposit_minor: 500_000,
            term_secs: 168 * 86_400,
            leased_at_ic: 100,
            term_ends_ic: 10_000,
            terms_paid: 1,
            status,
            ended_at_ic: None,
            repossessed: false,
            written_off: false,
            wreck_aboard_ic: None,
            loans_issued: true,
        }
    }

    /// **B-553**: with more leases than fit, a returned one goes before a forfeit one and that before
    /// a running one.
    #[test]
    fn a_cut_rig_list_keeps_the_running_leases() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let store = tw
            .world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("tacsim is composed")?;
        for id in 1..=20_u64 {
            let status = match id {
                1..=6 => TvLeaseStatus::Active,
                7..=10 => TvLeaseStatus::Forfeit,
                _ => TvLeaseStatus::Returned,
            };
            let tv = ObjId(800 + u32::try_from(id)?);
            let lease = lease_of(id, tv, ObjId(700), alice, status);
            store.tv_leases.insert(id, TvLeaseState::Present(lease));
        }
        let args = json!({ "include_returned_leases": true });
        let frame = pull(&mut tw, alice, args).ok_or("the feed answers")?;
        let list = &frame["rigs"];
        let ids: Vec<u64> = rows(list)?
            .iter()
            .filter_map(|row| row["lease_id"].as_u64())
            .collect();
        let want: Vec<u64> = (1..=6)
            .rev()
            .chain((7..=10).rev())
            .chain((15..=20).rev())
            .collect();
        check_eq!(ids, want);
        check_eq!(list["total"], json!(20));
        check_eq!(list["truncated"], json!(true));
        Ok(())
    }

    /// `rig` with a live fill plan `author` filed.
    pub(crate) fn planned(
        mut rig: RigRecord,
        hull: ObjId,
        author: ObjId,
    ) -> Result<RigRecord, Box<dyn std::error::Error>> {
        rig.plans = 1;
        rig.plan = Some(FillPlan {
            no: 1,
            author,
            hull,
            slot: 1,
            site: CanonicalId::new("occator_port")?,
            family: crate::surface::geology::OreFamily::Metals,
            filed_ic: 1_000,
            deadline_ic: 1_000 + PLAN_BOUND_IC_SECS,
            list: vec!["C117".to_owned()],
            steps: vec![PlanStep::Mine { pocket: [20, 52] }],
            cursor: 0,
            passed: Vec::new(),
            state: FillState::Live,
            seq: 1,
            tally: PlanTally::default(),
            notes: Vec::new(),
            side: 256,
        });
        Ok(rig)
    }

    /// The rig's own record, out on the excursion `operator` launched at IC 1,000.
    pub(crate) fn rig_out(
        tv: ObjId,
        hull: ObjId,
        operator: ObjId,
    ) -> Result<RigRecord, Box<dyn std::error::Error>> {
        let mut rig = RigRecord::fresh_unread(tv);
        rig.excursion = Some(Excursion {
            id: ExcursionId {
                tv,
                launch_ic: 1_000,
            },
            operator,
            hull,
            slot: 1,
            site: CanonicalId::new("occator_port")?,
        });
        Ok(rig)
    }

    /// The tick's projection of that excursion, with one log line from before the launch.
    pub(crate) fn projection_out(
        tv: ObjId,
        operator: ObjId,
        rig: &RigRecord,
    ) -> Result<TvRec, Box<dyn std::error::Error>> {
        let mut rec = TvRec::new(tv, 1);
        rec.operator = Some(operator);
        rec.excursion = rig.excursion.as_ref().map(|out| out.id);
        rec.state = TvState::Out;
        rec.site = Some(CanonicalId::new("occator_port")?);
        rec.pose = Some(TvPose {
            x_cm: 12_500,
            y_cm: 24_500,
            heading_mdeg: 90_000,
        });
        rec.run = Some(Box::new(RunView {
            ordinal: 4,
            k: 2,
            cycles: 6,
            due_ic: 3_600,
            addr: "C117".to_owned(),
            good: Some(CanonicalId::new("metal_ore")?),
            stop: false,
            blind: false,
        }));
        rec.push_log(900, "before the launch");
        rec.push_log(1_100, "a reading");
        Ok(rec)
    }

    pub(crate) fn set_rec(tw: &mut mush_testkit::TestWorld, rec: TvRec) {
        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store.tv_recs.insert(rec.tv.0, TvRecState::Present(rec));
        }
    }

    pub(crate) fn set_lease(tw: &mut mush_testkit::TestWorld, lease: TvLease) {
        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store
                .tv_leases
                .insert(lease.lease, TvLeaseState::Present(lease));
        }
    }

    /// The telemetry of `pilot`'s one lease row.
    fn telemetry(
        tw: &mut mush_testkit::TestWorld,
        pilot: ObjId,
    ) -> Result<Value, Box<dyn std::error::Error>> {
        let frame = pull(tw, pilot, json!({ "include_returned_leases": true }))
            .ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        match rows(&frame["rigs"])?.as_slice() {
            [row] => Ok(row["telemetry"].clone()),
            other => Err(format!("one lease row, not {other:?}").into()),
        }
    }

    /// **B-481**: the rig's record outlives a lease. The lessee before never reads the lessee now,
    /// and the lessee now never reads the one before.
    #[test]
    fn a_rigs_telemetry_is_its_own_lessees() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let (tv, hull) = (ObjId(50_001), ObjId(900));
        let rigs = tw
            .world()
            .module_state::<PortHandles>()
            .ok_or("port handles")?
            .families
            .excursions
            .clone();
        set_lease(&mut tw, lease_of(1, tv, hull, alice, TvLeaseStatus::Active));
        let out = planned(rig_out(tv, hull, alice)?, hull, alice)?;
        set_rec(&mut tw, projection_out(tv, alice, &out)?);
        commit(&mut tw, &rigs, &RigKey(tv), out)?;

        // Her own, on the excursion she has open: everything, and no line from before the launch.
        let own = telemetry(&mut tw, alice)?;
        check_eq!(own["state"], json!("out"));
        check_eq!(own["run"]["pocket"], json!("C117"));
        check_eq!(own["plan"]["no"], json!(1));
        check_eq!(
            own["recent_log"]["rows"],
            json!([{ "at_ic": 1_100, "text": "a reading" }])
        );

        // In the bay between two trips of her plan: that excursion's work is not sent, and the
        // plan, which is still live, is.
        let bay = planned(RigRecord::fresh_unread(tv), hull, alice)?;
        commit(&mut tw, &rigs, &RigKey(tv), bay)?;
        let closed = telemetry(&mut tw, alice)?;
        check_eq!(closed["state"], json!("out"));
        check_eq!(closed["run"], Value::Null);
        check_eq!(closed["plan"]["no"], json!(1));
        check_eq!(closed["plan"]["state"], json!("live"));
        check_eq!(closed["recent_log"]["rows"], json!([]));

        // She returns it and Bob leases it. Until his first act the record is still hers.
        set_lease(
            &mut tw,
            lease_of(1, tv, hull, alice, TvLeaseStatus::Returned),
        );
        set_lease(&mut tw, lease_of(2, tv, hull, bob, TvLeaseStatus::Active));
        check_eq!(telemetry(&mut tw, bob)?, Value::Null);
        check_eq!(telemetry(&mut tw, alice)?, Value::Null);

        // Bob files a plan from the bay. The stored record is still hers, and he reads his plan
        // and nothing of hers.
        let bay = planned(RigRecord::fresh_unread(tv), hull, bob)?;
        commit(&mut tw, &rigs, &RigKey(tv), bay)?;
        let filed = telemetry(&mut tw, bob)?;
        check_eq!(filed["plan"]["state"], json!("live"));
        for hers in ["site", "pose", "act", "run"] {
            check_eq!((hers, &filed[hers]), (hers, &Value::Null));
        }
        check_eq!(filed["recent_log"]["rows"], json!([]));
        check_eq!(telemetry(&mut tw, alice)?, Value::Null);

        // Bob takes it out: he reads it and she does not.
        let out = rig_out(tv, hull, bob)?;
        set_rec(&mut tw, projection_out(tv, bob, &out)?);
        commit(&mut tw, &rigs, &RigKey(tv), out)?;
        check_eq!(telemetry(&mut tw, bob)?["run"]["pocket"], json!("C117"));
        check_eq!(telemetry(&mut tw, alice)?, Value::Null);
        Ok(())
    }

    /// A rig's log is cut to its newest lines, and the row says how many this excursion has.
    #[test]
    fn a_rigs_log_is_cut_to_its_newest_lines() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let (tv, hull) = (ObjId(50_001), ObjId(900));
        let rigs = handles_mut(&mut tw)?.families.excursions.clone();
        set_lease(&mut tw, lease_of(1, tv, hull, alice, TvLeaseStatus::Active));
        let out = rig_out(tv, hull, alice)?;
        // It has two lines already, one of them from before the launch.
        let mut rec = projection_out(tv, alice, &out)?;
        for n in 1..=10 {
            rec.push_log(1_100 + n, &format!("line {n}"));
        }
        set_rec(&mut tw, rec);
        commit(&mut tw, &rigs, &RigKey(tv), out)?;
        let log = telemetry(&mut tw, alice)?["recent_log"].clone();
        check_eq!(rows(&log)?.len(), MAX_RIG_LOG_LINES);
        check_eq!(log["rows"][0]["text"], json!("line 10"));
        check_eq!(log["total"], json!(11));
        check_eq!(log["truncated"], json!(true));
        Ok(())
    }

    /// **B-481**: a crew member working the rig for its lessee writes the record in their own name,
    /// and the lessee reads it. Anyone else's work is null, though the lease is live.
    #[test]
    fn a_lessee_reads_the_rig_their_crew_works() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let mate = tw.spawn_player("Mate");
        let (tv, hull) = (ObjId(50_001), ObjId(900));
        let rigs = tw
            .world()
            .module_state::<PortHandles>()
            .ok_or("port handles")?
            .families
            .excursions
            .clone();
        set_lease(&mut tw, lease_of(1, tv, hull, alice, TvLeaseStatus::Active));
        for (principal, reads) in [(alice, true), (bob, false)] {
            let mut out = rig_out(tv, hull, mate)?;
            out.field_crew = Some(Box::new(SurfaceCrew {
                operation: OperationId {
                    organizer: principal,
                    draft: mush_tactics::detachment::planning::PlanId(1),
                    activation: 1,
                },
                flight: FlightKey {
                    unit: tv,
                    ordinal: 1,
                },
                operator: mate,
                principal,
            }));
            set_rec(&mut tw, projection_out(tv, mate, &out)?);
            commit(&mut tw, &rigs, &RigKey(tv), out)?;
            let seen = telemetry(&mut tw, alice)?;
            if reads {
                check_eq!(seen["run"]["pocket"], json!("C117"));
            } else {
                check_eq!(seen, Value::Null);
            }
        }
        Ok(())
    }

    /// **B-552**: a rig record that does not read is not a rig with nothing written, and a lease that
    /// does not read is not the lack of one. Only the pilot it names is told.
    #[test]
    fn a_rig_whose_record_does_not_read_says_so() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let (tv, hull) = (ObjId(50_001), ObjId(900));
        set_lease(&mut tw, lease_of(1, tv, hull, alice, TvLeaseStatus::Active));
        check_eq!(telemetry(&mut tw, alice)?, Value::Null);
        handles_mut(&mut tw)?.families.excursions = foreign_handles()?.families.excursions;
        let dark = json!({ "record_unreadable": true });
        check_eq!(telemetry(&mut tw, alice)?, dark);

        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .tv_leases
            .insert(
                2,
                TvLeaseState::Unreadable {
                    pilot: Some(alice),
                    hull: None,
                    tv: None,
                },
            );
        for (reader, told, total) in [(alice, true, Value::Null), (bob, false, json!(0))] {
            let frame = pull(&mut tw, reader, json!({})).ok_or("the feed answers")?;
            check_eq!(frame["rigs"]["record_unreadable"], json!(told));
            check_eq!(frame["rigs"]["total"], total);
        }
        Ok(())
    }

    /// Stand `tv` on a site's ground.
    fn on_ground(tw: &mut mush_testkit::TestWorld, tv: ObjId) -> TestResult {
        let ground = tw
            .world_mut()
            .create(ObjKind::Room, "Ground", ObjId(1), None)?;
        let pose = mush_sim::data::Pose::passive(mush_sim::passive_rules_value(json!({}))?);
        with_ctx(tw, |ctx| -> Result<(), String> {
            let domain = mush_sim::open_passive_domain(ctx, ground, ground)?;
            mush_sim::place(ctx, tv, domain, pose)
        })?;
        Ok(())
    }

    /// `tv` out on a site from `carrier`, on an excursion `who` launched from slot 1.
    pub(crate) fn at_work(
        tw: &mut mush_testkit::TestWorld,
        tv: ObjId,
        carrier: ObjId,
        who: ObjId,
    ) -> TestResult {
        let out = rig_out(tv, carrier, who)?;
        let mut rec = projection_out(tv, who, &out)?;
        rec.hull = Some(carrier);
        set_rec(tw, rec);
        on_ground(tw, tv)?;
        let rigs = handles_mut(tw)?.families.excursions.clone();
        commit(tw, &rigs, &RigKey(tv), out)
    }

    /// **B-512**: a rig the reader owns has no lease record and is on the list all the same, with
    /// nothing said of a lease. When what says where it is does not read, the list says so.
    #[test]
    fn a_rig_the_reader_owns_is_listed_beside_the_leased_ones() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let ship = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let owned = yard_rig(&mut tw, 2, "SYN-02", PrincipalId::Object(alice))?;
        let leased = ObjId(50_001);
        set_lease(
            &mut tw,
            lease_of(1, leased, ship, alice, TvLeaseStatus::Active),
        );
        // Another person's lease in her ship is not hers to read.
        set_lease(
            &mut tw,
            lease_of(2, ObjId(50_002), ship, bob, TvLeaseStatus::Active),
        );
        at_work(&mut tw, owned, ship, alice)?;

        let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        let list = rows(&frame["rigs"])?;
        check_eq!(frame["rigs"]["total"], json!(2));
        let standings: Vec<Value> = list
            .iter()
            .map(|row| {
                json!([
                    row["tv_id"],
                    row["standing"],
                    row["status"],
                    row["fee_minor"]
                ])
            })
            .collect();
        check_eq!(
            standings,
            [
                json!([leased.to_string(), "lease", "active", 140_000]),
                json!([owned.to_string(), "title", null, null]),
            ]
        );
        let hers = &list[1];
        check_eq!(hers["mark"], json!("SYN-02"));
        check_eq!(hers["hull_name"], json!("Salt Moth"));
        check_eq!(hers["telemetry"]["run"]["pocket"], json!("C117"));
        for of_lease in ["lease_id", "deposit_text", "term_ends_ic", "past_term"] {
            check_eq!((of_lease, &hers[of_lease]), (of_lease, &Value::Null));
        }
        let keys = |row: &Value| row.as_object().map(|row| row.keys().cloned().collect());
        check_eq!(keys(hers), keys(&list[0]) as Option<Vec<String>>);
        let others = pull(&mut tw, bob, json!({})).ok_or("the feed answers")?;
        check_eq!(others["rigs"]["total"], json!(1));

        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .tv_recs
            .insert(owned.0, TvRecState::Unreadable);
        for (reader, told, total) in [(alice, true, Value::Null), (bob, false, json!(1))] {
            let frame = pull(&mut tw, reader, json!({})).ok_or("the feed answers")?;
            check_eq!(rows(&frame["rigs"])?.len(), 1);
            check_eq!(frame["rigs"]["record_unreadable"], json!(told));
            check_eq!(frame["rigs"]["total"], total);
        }
        Ok(())
    }

    /// Lay a bay in `ship`.
    fn lay_bay(
        tw: &mut mush_testkit::TestWorld,
        ship: ObjId,
    ) -> Result<ObjId, Box<dyn std::error::Error>> {
        let bay = tw
            .world_mut()
            .create(ObjKind::Room, "Bay", ObjId(1), None)?;
        let store = tw.world_mut().module_state_mut::<TacsimStore>();
        let held = store.and_then(|store| store.yard.owned.get_mut(&ship));
        let Some(crate::port::owned::Held::Present(owned)) = held else {
            return Err("the ship's row".into());
        };
        let crate::port::owned::OwnedBody::Ship(row) = &mut owned.body else {
            return Err("a ship".into());
        };
        row.rooms.insert(CanonicalId::new("bay")?, bay.0);
        let slot = mush_sim::SlotId::new("rigs").ok_or("a slot")?;
        with_ctx(tw, |ctx| -> Result<(), String> {
            let anchor = mush_sim::SpaceAnchor::MovingObject { host: ship };
            crate::port::hull::declare_space(ctx, bay, anchor)?;
            mush_sim::declare_compartment(ctx, bay, slot, Some(4))
        })?;
        Ok(bay)
    }

    /// Put `rig` in `bay`, from wherever she is.
    fn stow(tw: &mut mush_testkit::TestWorld, bay: ObjId, rig: ObjId) -> TestResult {
        let slot = mush_sim::SlotId::new("rigs");
        with_ctx(tw, |ctx| mush_sim::place_interior(ctx, rig, bay, slot))?;
        Ok(())
    }

    /// The slot and the rig of each row that `who` reads.
    fn slots(
        tw: &mut mush_testkit::TestWorld,
        who: ObjId,
    ) -> Result<Vec<Value>, Box<dyn std::error::Error>> {
        let frame = pull(tw, who, json!({})).ok_or("the feed answers")?;
        let list = rows(&frame["rigs"])?;
        let slot = |row: &Value| json!([row["slot"], row["tv_id"]]);
        Ok(list.iter().map(slot).collect())
    }

    /// The rows of `rigs` in those slots.
    fn in_slots<const N: usize>(rigs: [(u8, ObjId); N]) -> Vec<Value> {
        let slot = |(n, tv): (u8, ObjId)| json!([n, tv.to_string()]);
        rigs.into_iter().map(slot).collect()
    }

    /// `+tv/<slot>` names a rig by the slot of its row, so no two rigs of one ship have the same: an
    /// owned one in the bay leaves out the slot of a lease, that of an owned one that is out, and
    /// that of the owned one before it.
    #[test]
    fn the_rigs_of_one_ship_have_a_slot_each() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let ship = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let mut rig = |n| yard_rig(&mut tw, n, "Rig", PrincipalId::Object(alice));
        let (first, second, out) = (rig(2)?, rig(3)?, rig(4)?);
        let bay = lay_bay(&mut tw, ship)?;
        stow(&mut tw, bay, first)?;
        stow(&mut tw, bay, second)?;
        at_work(&mut tw, out, ship, alice)?;
        let leased = ObjId(50_001);
        let lease = lease_of(1, leased, ship, alice, TvLeaseStatus::Active);
        set_lease(&mut tw, TvLease { slot: 2, ..lease });

        let want = in_slots([(1, out), (2, leased), (3, first), (4, second)]);
        check_eq!(slots(&mut tw, alice)?, want);
        Ok(())
    }

    /// The record of a rig's last trip outlives it. She has the slot she launched from while she is
    /// out and when she is in that bay again, whichever rig was stowed in between, and none in a
    /// workshop, where the slot is free for another.
    #[test]
    fn a_rig_keeps_her_slot_until_she_is_out_of_the_ship() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let ship = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let mut rig = |n| yard_rig(&mut tw, n, "Rig", PrincipalId::Object(alice));
        let (first, second) = (rig(2)?, rig(3)?);
        let bay = lay_bay(&mut tw, ship)?;
        at_work(&mut tw, second, ship, alice)?;
        stow(&mut tw, bay, first)?;
        let hers = in_slots([(1, second), (2, first)]);
        check_eq!(slots(&mut tw, alice)?, hers);
        stow(&mut tw, bay, second)?;
        check_eq!(slots(&mut tw, alice)?, hers);
        // The first had slot 1 herself, before the second did.
        let mut rec = TvRec::new(first, 1);
        rec.hull = Some(ship);
        rec.push_log(800, "an older trip");
        set_rec(&mut tw, rec);
        check_eq!(slots(&mut tw, alice)?, hers);

        // `+bay/berth`, which leaves her record as it is.
        with_ctx(&mut tw, |ctx| mush_sim::unplace(ctx, second, "a berth"))?;
        check_eq!(slots(&mut tw, alice)?, in_slots([(1, first)]));
        let taken = crate::port::tv::live_on_hull(tw.world(), ship);
        let taken: Vec<ObjId> = taken.iter().map(|rig| rig.tv).collect();
        check_eq!(taken, [first]);
        // Nor is the list dark when that record does not read.
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .tv_recs
            .insert(second.0, TvRecState::Unreadable);
        let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
        check_eq!(frame["rigs"]["record_unreadable"], json!(false));
        Ok(())
    }

    #[test]
    fn isolates_rigs_and_projects_live_tv_telemetry() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let hull = tw
            .world_mut()
            .create(ObjKind::Thing, "Dray-P", alice, None)?;
        let tv_active = tw
            .world_mut()
            .create(ObjKind::Thing, "TV-01", alice, None)?;
        let tv_returned = tw
            .world_mut()
            .create(ObjKind::Thing, "TV-02", alice, None)?;

        let active_lease = TvLease {
            schema: TV_LEASE_SCHEMA,
            lease: 101,
            tv: tv_active,
            mark: "OWP-TV-01".to_owned(),
            pilot: alice,
            hull,
            slot: 1,
            hold: 501,
            fee_minor: 140_000,
            deposit_minor: 500_000,
            term_secs: 168 * 86_400,
            leased_at_ic: 100,
            term_ends_ic: 10_000,
            terms_paid: 1,
            status: TvLeaseStatus::Active,
            ended_at_ic: None,
            repossessed: false,
            written_off: false,
            wreck_aboard_ic: None,
            loans_issued: true,
        };
        let returned_lease = TvLease {
            lease: 102,
            tv: tv_returned,
            mark: "OWP-TV-02".to_owned(),
            slot: 2,
            status: TvLeaseStatus::Returned,
            ended_at_ic: Some(500),
            ..active_lease.clone()
        };
        let mut rec = TvRec::new(tv_active, 1);
        let out = rig_out(tv_active, hull, alice)?;
        rec.schema = TV_REC_SCHEMA;
        rec.operator = Some(alice);
        rec.excursion = out.excursion.as_ref().map(|out| out.id);
        rec.state = TvState::Out;
        rec.site = Some(CanonicalId::new("occator_port")?);
        rec.pose = Some(TvPose {
            x_cm: 12_500,
            y_cm: 24_500,
            heading_mdeg: 90_000,
        });
        rec.act = Some(ActView {
            ordinal: 3,
            kind: ActKind::Scan,
            due_ic: 2_500,
        });
        rec.run = Some(Box::new(RunView {
            ordinal: 4,
            k: 2,
            cycles: 6,
            due_ic: 3_600,
            addr: "C117".to_owned(),
            good: Some(CanonicalId::new("metal_ore")?),
            stop: false,
            blind: false,
        }));
        for i in 1..=12_i64 {
            rec.log.push(TvLogLine {
                at_ic: 1_000 + i * 100,
                text: format!("log {i}"),
            });
        }

        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store
                .tv_leases
                .insert(active_lease.lease, TvLeaseState::Present(active_lease));
            store
                .tv_leases
                .insert(returned_lease.lease, TvLeaseState::Present(returned_lease));
            store.tv_recs.insert(tv_active.0, TvRecState::Present(rec));
        }
        let rigs = tw
            .world()
            .module_state::<PortHandles>()
            .ok_or("port handles")?
            .families
            .excursions
            .clone();
        commit(&mut tw, &rigs, &RigKey(tv_active), out)?;

        let alice_active = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
        let rigs = rows(&alice_active["rigs"])?;
        check_eq!(rigs.len(), 1);
        check_eq!(rigs[0]["mark"], json!("OWP-TV-01"));
        check_eq!(rigs[0]["telemetry"]["state"], json!("out"));
        check_eq!(rigs[0]["telemetry"]["run"]["pocket"], json!("C117"));
        // The newest lines, the last one first, and how many the excursion has.
        let log = &rigs[0]["telemetry"]["recent_log"];
        check_eq!(rows(log)?.len(), MAX_RIG_LOG_LINES);
        check_eq!(log["rows"][0]["text"], json!("log 12"));
        check_eq!(log["total"], json!(12));
        check_eq!(log["truncated"], json!(true));

        let alice_all = pull(&mut tw, alice, json!({ "include_returned_leases": true }))
            .ok_or("the feed answers")?;
        check_eq!(rows(&alice_all["rigs"])?.len(), 2);

        // Bob must never see Alice's leased rigs.
        let bob_frame = pull(&mut tw, bob, json!({})).ok_or("the feed answers")?;
        check_eq!(rows(&bob_frame["rigs"])?.len(), 0);
        check_eq!(bob_frame["rigs"]["total"], json!(0));
        Ok(())
    }
}
