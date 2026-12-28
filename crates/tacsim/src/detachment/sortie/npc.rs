//! Decisions use delivered orders and the operator's own readings. All effects
//! still enter the existing source actions as the actual NPC.
use super::{FieldObjective, Phase, SortieHandles, field_orders, runtime};
use crate::port_tick::{Fire, Step};
use crate::surface::{
    act, chart,
    excursion::{ActKind, ActResult},
    geology::{OreFamily, Word},
};
use mush_core::{Ctx, ObjId, ObjKind};
use mush_tactics::detachment::{Controller, DetachmentRoster, Directive, OrderBook, Response};
use std::collections::BTreeMap;

#[derive(Clone, Debug, Default)]
pub(crate) struct Walk {
    after: Option<ObjId>,
    /// Scheduling only: a congested reply never becomes an execution permit.
    replies: BTreeMap<ObjId, (u64, i64)>,
    /// Scheduling only (doc 45 unit AP.4a): the roster order whose posture this boot has
    /// written to each player's unit, by sequence, so the write and its notice are made once
    /// while the unit's answer is on its way.
    postures: BTreeMap<ObjId, u64>,
    /// Scheduling only (doc 44 unit MW.14a): what an NPC commander last sent each slot and the
    /// world second before which it does not send that again ([`super::commander::Sent`]).
    sent: super::commander::Sent,
    /// Scheduling only (M36.4): candidate pocket offset for `mine()` so each tick performs at
    /// most one `drive_cmd` instead of up to 8 synchronous A* drives in a single tick.
    mine_attempt: BTreeMap<ObjId, (u64, u8)>,
}

pub(crate) fn tick(ctx: &mut Ctx<'_>, fire: &mut Fire, walk: &mut Walk, budget: u32) -> u32 {
    let Some(h) = ctx
        .w
        .module_state::<SortieHandles>()
        .filter(|h| h.enabled)
        .cloned()
    else {
        return 0;
    };
    // M34: flush any committed lapse notices promptly on the 1s surface tick before NPC
    // commanders potentially issue replacement orders.
    runtime::flush_committed_lapses(ctx, &h);
    let Ok(Some(index)) = ctx.action_state(&h.index, &()) else {
        return 0;
    };
    if index.validate().is_err() {
        return 0;
    }
    walk.replies.retain(|unit, _| index.units.contains(unit));
    walk.postures.retain(|unit, _| index.units.contains(unit));
    walk.sent.retain(|(unit, _), _| index.units.contains(unit));
    walk.mine_attempt
        .retain(|unit, _| index.units.contains(unit));
    let mut units = index
        .units
        .iter()
        .copied()
        .filter(|unit| walk.after.is_none_or(|last| *unit > last))
        .take(33)
        .collect::<Vec<_>>();
    let more = units.len() > 32;
    units.truncate(32);
    let mut worked = 0;
    for unit in units {
        if worked >= budget {
            return worked;
        }
        walk.after = Some(unit);
        let step = visit(ctx, fire, walk, &h, unit);
        fire.settle(unit, step);
        if step == Step::Submitted {
            worked += 1;
        }
    }
    if !more {
        walk.after = None;
    }
    worked
}

fn visit(
    ctx: &mut Ctx<'_>,
    fire: &mut Fire,
    walk: &mut Walk,
    h: &SortieHandles,
    unit: ObjId,
) -> Step {
    let Ok((_, flight)) = super::prepare::current(&mut &*ctx, h, unit) else {
        return Step::Idle;
    };
    if !matches!(flight.phase, Phase::Field | Phase::Returned) {
        return Step::Idle;
    }
    let actor = flight.operator;
    if !super::facts::live(ctx.w, actor, ObjKind::Npc) {
        // Doc 45 unit AP.4a: a player's unit is flown by its player and takes no order from
        // this walk but one, a posture its leader set.
        return posture_order(ctx, fire, walk, h, unit, &flight);
    }
    let Ok(op) = super::prepare::operation(&mut &*ctx, h, flight.operation) else {
        return Step::Idle;
    };
    // DT-2/DT-3: `+sortie/end` and deactivation leave the flight open. Off a running field the
    // NPC stops any run and brings its unit home on its own; inside one the field host still
    // decides once the operation ended (doc 32), and a deactivated field keeps its orders.
    let in_field = crate::field::field_of_unit(ctx.w, unit).is_some();
    if op.ended.is_some() && in_field {
        return Step::Idle;
    }
    if !in_field && !super::prepare::standing(&mut &*ctx, h, &op).unwrap_or(false) {
        return wind_down(ctx, fire, unit, actor, &flight);
    }
    let Some(saved) = op.command.as_deref() else {
        return Step::Idle;
    };
    let Ok(roster) = DetachmentRoster::restore(saved) else {
        return Step::Idle;
    };
    let Some(member) = roster.members().iter().find(|m| {
        m.unit == unit
            && matches!(m.controller, Controller::Npc { character } if character == actor)
    }) else {
        return Step::Idle;
    };
    let slot = member.slot;
    // Doc 44 unit MW.14a: an NPC who leads the roster in a running field gives its posture
    // first, one order a fire; with nothing owed it flies its own order like any other hull.
    if let Some(step) = super::commander::step(
        ctx,
        fire,
        &mut walk.sent,
        (h, &op, &roster, &flight),
        (unit, actor),
    ) {
        return step;
    }
    let Some(orders) = op.orders.as_deref() else {
        return Step::Idle;
    };
    let Ok(book) = OrderBook::restore(&orders.book, &roster) else {
        return Step::Idle;
    };
    let Some(delivered) = book.delivered(slot).cloned() else {
        return Step::Idle;
    };
    let now = ctx.w.world_ic_now().at;
    let sequence = delivered.order.sequence;
    // Doc 45 unit AP.8 (Q-45-13): an order that lapsed with its leader's absence admits no new
    // work. Inside a running field the unit stands in its place; on open ground it stops.
    let lapse = orders.lapse_of(slot, sequence);
    if let Some(lapse) = lapse
        && let Some(site) = crate::field::field_of_unit(ctx.w, unit)
    {
        // An order issued before the lapse and still in flight to this slot carries a lower
        // sequence than the stand: taking the stand first would have the field refuse that
        // order when it arrives. The unit waits for it to arrive or be withdrawn, and flies the
        // lapsed order meanwhile. Every write that saves the roster records the lapse before
        // it admits an order, so this is only an order the absent leader left in flight, which
        // the next poll withdraws.
        if book
            .pending(slot)
            .is_some_and(|pending| pending.sequence < lapse.stand)
        {
            return Step::Idle;
        }
        return match crate::field::orders::stand(
            ctx,
            &site,
            (unit, actor),
            &roster,
            &delivered,
            (lapse.stand, lapse.answer),
        ) {
            crate::field::orders::Step::Waiting => Step::Held,
            _ => Step::Idle,
        };
    }
    let valid = lapse.is_none()
        && delivered.completed_at_ms.is_none()
        && delivered.order.expires_at_ms.is_none_or(|end| {
            u64::try_from(now)
                .ok()
                .and_then(|n| n.checked_mul(1000))
                .is_some_and(|n| n < end)
        })
        && orders
            .flights
            .get(&slot)
            .and_then(|f| f.standing.as_ref())
            .is_some_and(|f| {
                f.sequence == sequence && f.flight == flight.key && f.site == flight.site
            });
    // An expired/replaced task may stop its old run, but admits no new work.
    let record = record_of(ctx, unit);
    let same = record
        .as_ref()
        .and_then(|r| r.field_work.as_deref())
        .filter(|w| w.sequence == sequence && w.flight == flight.key);
    let failed = record.as_ref().is_some_and(|r| {
        same.is_some_and(|w| {
            r.last.as_ref().is_some_and(|last| {
                last.ordinal == w.ordinal
                    && (last.result != ActResult::Done
                        || (last.kind == ActKind::Mine && !w.mined && r.run.is_none()))
            })
        })
    });
    let negative = delivered
        .acknowledgement
        .is_some_and(|a| a.response == Response::Negative);
    let objective = match &delivered.order.directive {
        Directive::Objective(p) => Some(&p.objective),
        Directive::Cancel => None,
    };
    // Doc 32 cut CF.6: a unit standing in a field flies the doctrine under its order; the
    // field's executor offers it to the kernel and reads the answer off the NPC's own frame.
    if let Some(site) = crate::field::field_of_unit(ctx.w, unit) {
        // Doc 44 unit MW.14c: a CONCENTRATE has its own executor, which is visited whatever
        // the answer was: a hull that declined keeps the order it had, and one that took it
        // goes back to that order when the contact is destroyed or lost.
        if valid
            && field_orders::concentrates(&delivered.order.directive)
            && let Some(record) = orders.concentration_of(slot, sequence)
        {
            // The order it goes back to is still its own to carry out: a WITHDRAW that stands
            // on its order row again (never left, or back from the contact) still asks its
            // way out at the ramp.
            let back = record.stand.unwrap_or(record.resume);
            if record.before.as_deref().is_some_and(|earlier| {
                matches!(
                    &earlier.directive,
                    Directive::Objective(payload)
                        if matches!(payload.objective, FieldObjective::Withdraw)
                ) && [earlier.sequence, back].into_iter().any(|sequence| {
                    crate::field::orders::on_order(ctx.w, (unit, actor), &roster, sequence)
                })
            }) {
                crate::field::home::ask_out(
                    ctx,
                    unit,
                    actor,
                    crate::field::exit::Then::Sortie {
                        operation: flight.operation,
                        slot: slot.into(),
                    },
                );
            }
            let step = crate::field::orders::concentrate(
                ctx,
                &site,
                (unit, actor),
                &roster,
                &delivered,
                record,
            );
            return match step {
                crate::field::orders::Step::Idle => Step::Idle,
                crate::field::orders::Step::Waiting => Step::Held,
                crate::field::orders::Step::Reply(response) => answer(
                    ctx,
                    fire,
                    walk,
                    (h, &op),
                    (unit, actor, slot, sequence),
                    response,
                ),
            };
        }
        if !valid || negative {
            return Step::Idle;
        }
        // Doc 32 cut CF.6b: a WITHDRAW it has answered WILCO drives it home, and the host asks
        // it out at its carrier's ramp until the kernel lets it go there.
        if matches!(objective, Some(FieldObjective::Withdraw))
            && delivered
                .acknowledgement
                .is_some_and(|a| a.response == Response::Wilco)
        {
            crate::field::home::ask_out(
                ctx,
                unit,
                actor,
                crate::field::exit::Then::Sortie {
                    operation: flight.operation,
                    slot: slot.into(),
                },
            );
        }
        let step = crate::field::orders::step(ctx, &site, (unit, actor), &roster, &delivered);
        return match step {
            crate::field::orders::Step::Idle => Step::Idle,
            crate::field::orders::Step::Waiting => Step::Held,
            crate::field::orders::Step::Reply(response) => answer(
                ctx,
                fire,
                walk,
                (h, &op),
                (unit, actor, slot, sequence),
                response,
            ),
        };
    }
    // §4a: a delivered ENGAGE naming a presence row on open ground is its leader's Hostile
    // mark on that flight's party, seen from this unit; the answer follows the mark.
    if valid
        && !negative
        && delivered.acknowledgement.is_none()
        && let Some(engage @ FieldObjective::Engage { at: Some(_), .. }) = objective
        && record
            .as_ref()
            .is_none_or(|r| r.act.is_none() && r.queued.is_none() && r.run.is_none())
    {
        if walk
            .replies
            .get(&unit)
            .is_some_and(|(seq, until)| *seq == sequence && *until > now)
        {
            return Step::Held;
        }
        let marked = crate::field::orders::surface_mark(
            ctx,
            &flight.site,
            unit,
            delivered.order.issuer,
            engage,
        );
        if let Err(error) = &marked {
            tracing::debug!(unit = unit.0, %error, "NPC surface ENGAGE refused");
        }
        let response = if matches!(marked, Ok(true)) {
            Response::Wilco
        } else {
            Response::Negative
        };
        return answer(
            ctx,
            fire,
            walk,
            (h, &op),
            (unit, actor, slot, sequence),
            response,
        );
    }
    // A mining run is a mining roster's (a combat contract never mines, doc 27b FC.1).
    let mines = op.roster.duty == crate::detachment::crew::CrewDuty::Mining;
    let supported = match objective {
        None
        | Some(FieldObjective::Hold | FieldObjective::Advance { .. } | FieldObjective::Withdraw) => {
            true
        }
        Some(FieldObjective::Mine { .. }) => mines,
        Some(_) => false,
    };
    let stop = !valid
        || negative
        || failed
        || !supported
        || matches!(objective, None | Some(FieldObjective::Hold))
        || record
            .as_ref()
            .is_some_and(|r| r.run.is_some() && same.is_none());
    if record
        .as_ref()
        .is_some_and(|r| r.act.is_some() || r.queued.is_some())
    {
        return Step::Held;
    }
    if record.as_ref().is_some_and(|r| r.run.is_some()) {
        if !stop
            || record
                .as_ref()
                .is_some_and(|r| r.run.as_ref().is_some_and(|run| run.stop))
        {
            return Step::Held;
        }
        return dispatch(ctx, fire, unit, actor, |ctx| {
            let mut rig = super::surface::rig_of(ctx, unit)
                .ok_or_else(|| "Physical crew unavailable.".to_owned())?;
            // Safety stop is legal even when the old task is expired/unsupported.
            if valid && supported && !negative && !failed {
                rig.field_order = Some(sequence);
            }
            act::mine_stop_cmd(ctx, &rig).map_err(|e| e.to_string())
        });
    }
    if !valid || negative {
        return Step::Idle;
    }
    let reply = if !supported || failed {
        Some(Response::Negative)
    } else if delivered.acknowledgement.is_none() {
        Some(Response::Wilco)
    } else {
        None
    };
    if let Some(response) = reply {
        if walk
            .replies
            .get(&unit)
            .is_none_or(|(seq, until)| *seq != sequence || *until <= now)
        {
            walk.replies
                .insert(unit, (sequence, now.saturating_add(60)));
            return dispatch(ctx, fire, unit, actor, |ctx| {
                let request = field_orders::request(
                    ctx,
                    h,
                    &op,
                    actor,
                    field_orders::Act::Respond {
                        slot,
                        sequence,
                        response,
                    },
                )?;
                runtime::submit(ctx, runtime::Command::Message(Box::new(request)))
            });
        }
        if response == Response::Negative {
            return Step::Held;
        }
    }
    if matches!(objective, None | Some(FieldObjective::Hold)) {
        return Step::Idle;
    }
    dispatch(ctx, fire, unit, actor, |ctx| {
        let result = (|| -> Result<bool, String> {
            let mut rig = super::surface::rig_of(ctx, unit)
                .ok_or_else(|| "Physical crew unavailable.".to_owned())?;
            rig.field_order = Some(sequence);
            let stand = act::stand_of(ctx.w, actor, &rig).map_err(|r| r.line())?;
            // Ground building belongs to the existing warm pass, never the NPC walk.
            let mut peeks = crate::surface::Peeks::default();
            if matches!(
                crate::surface::peek_home(ctx.w, &stand.site, stand.ramp_cell, &mut peeks),
                crate::surface::HomePeek::Cold
            ) {
                crate::surface::want_site_ground(ctx.w, &stand.site);
                crate::surface::want_home(ctx.w, &stand.site, stand.ramp_cell);
                return Ok(false);
            }
            match objective {
                Some(FieldObjective::Advance { to }) => {
                    act::drive_cmd(ctx, &rig, &format!("{},{}", to.0, to.1), true).map(|()| true)
                }
                Some(FieldObjective::Withdraw) => {
                    act::act_cmd(ctx, &rig, ActKind::Recover, false, true, None).map(|()| true)
                }
                Some(FieldObjective::Mine { family }) => mine(
                    ctx,
                    walk,
                    unit,
                    &rig,
                    &stand.site,
                    stand.cell,
                    *family,
                    record.as_ref(),
                    sequence,
                ),
                _ => return Ok(false),
            }
            .map_err(|e| e.to_string())
        })();
        match result {
            Ok(submitted) => Ok(submitted),
            Err(error) => {
                tracing::debug!(unit=unit.0, %error, "NPC task cannot proceed");
                let request = field_orders::request(
                    ctx,
                    h,
                    &op,
                    actor,
                    field_orders::Act::Respond {
                        slot,
                        sequence,
                        response: Response::Negative,
                    },
                )?;
                runtime::submit(ctx, runtime::Command::Message(Box::new(request)))?;
                Ok(true)
            }
        }
    })
}

/// **A leader's posture, delivered to a player's unit** (doc 45 unit AP.4a; Q-45-26). A
/// player's unit takes its orders as words its player reads and flies by hand, with this one
/// exception: a `POSTURE` is the unit's own standing word, read by its mind when its player is
/// away, so the host carries it out. Once the roster's order book has the order delivered to
/// the unit's slot (the transport brought it: a jam on the way held it there), and inside a
/// field once its party's carrier relay does not read jammed, the host writes the posture to
/// the unit's record, tells the unit's player who set it and to what (queued for one who is
/// away), and answers WILCO for the unit. The answer is the durable mark that the order was
/// taken: an answered order is never applied again, so the player's own later set stands.
/// Only the host answers a `POSTURE`: the player's own WILCO or NEGATIVE to one is refused
/// (`super::field_commands::field_response`), so an answer always means it was carried out.
/// Between the write and the answer landing the mark is this boot's own
/// ([`Walk::postures`]): a restart in that window carries the order out once more.
fn posture_order(
    ctx: &mut Ctx<'_>,
    fire: &mut Fire,
    walk: &mut Walk,
    h: &SortieHandles,
    unit: ObjId,
    flight: &super::Flight,
) -> Step {
    use super::field_orders::FieldPayload;
    if !matches!(flight.phase, Phase::Field | Phase::Returned) {
        return Step::Idle;
    }
    let Ok(op) = super::prepare::operation(&mut &*ctx, h, flight.operation) else {
        return Step::Idle;
    };
    if op.ended.is_some() {
        return Step::Idle;
    }
    let Some(roster) = op
        .command
        .as_deref()
        .and_then(|saved| DetachmentRoster::restore(saved).ok())
    else {
        return Step::Idle;
    };
    let Some((slot, owner)) = roster.members().iter().find_map(|m| match m.controller {
        Controller::Player { character } if m.unit == unit => Some((m.slot, character)),
        _ => None,
    }) else {
        return Step::Idle;
    };
    let Some(orders) = op.orders.as_deref() else {
        return Step::Idle;
    };
    let Ok(book) = OrderBook::restore(&orders.book, &roster) else {
        return Step::Idle;
    };
    let Some(delivered) = book.delivered(slot).cloned() else {
        return Step::Idle;
    };
    let Directive::Objective(FieldPayload {
        objective: FieldObjective::Posture { posture },
        ..
    }) = delivered.order.directive
    else {
        return Step::Idle;
    };
    let sequence = delivered.order.sequence;
    let now = ctx.w.world_ic_now().at;
    let current = delivered.acknowledgement.is_none()
        && delivered.completed_at_ms.is_none()
        && orders.lapse_of(slot, sequence).is_none()
        && delivered.order.expires_at_ms.is_none_or(|end| {
            u64::try_from(now)
                .ok()
                .and_then(|n| n.checked_mul(1000))
                .is_some_and(|n| n < end)
        })
        && orders
            .flights
            .get(&slot)
            .and_then(|f| f.standing.as_ref())
            .is_some_and(|f| {
                f.sequence == sequence && f.flight == flight.key && f.site == flight.site
            });
    if !current {
        return Step::Idle;
    }
    if crate::field::orders::relay_jammed(ctx.w, unit) {
        return Step::Held;
    }
    // The answer is submitted as the unit's player. One of their own acts in flight is
    // theirs to finish first (as the host's recover for an absent pilot waits, doc 44 cut
    // MW.7): the order is carried out at a later pass.
    if ctx.authoritative_pending(owner) {
        return Step::Held;
    }
    if walk.postures.get(&unit) != Some(&sequence) {
        let changed = match crate::posture::record::set(ctx, unit, posture) {
            Ok(changed) => changed,
            Err(error) => {
                tracing::debug!(unit = unit.0, %error, "a leader's posture was not written");
                return Step::Refused;
            }
        };
        walk.postures.insert(unit, sequence);
        let leader = delivered.order.issuer;
        // Told only of a change: an order for the word the unit already holds says nothing.
        if changed && leader != owner {
            let name = ctx.w.get(leader).map_or_else(
                || format!("#{}", leader.0),
                |object| object.name.to_string(),
            );
            let line = crate::posture::order::POSTURE_ORDERED
                .replace("{leader}", &name)
                .replace("{unit}", &unit.0.to_string())
                .replace("{posture}", posture.label());
            crate::port_tick::notify_budget(ctx, owner, &line, crate::port_tick::NoticeLevel::Trip);
        }
        // The write is the unit's own object record, which rides the older persistence
        // lane, and the answer is a prepared action. The world task does not take both in
        // one step ("prepared action cannot share a step with legacy module persistence"),
        // so the answer is submitted at the unit's next visit.
        return Step::Held;
    }
    answer(
        ctx,
        fire,
        walk,
        (h, &op),
        (unit, owner, slot, sequence),
        Response::Wilco,
    )
}

fn record_of(ctx: &Ctx<'_>, unit: ObjId) -> Option<crate::surface::excursion::RigRecord> {
    ctx.w
        .module_state::<crate::port::PortHandles>()
        .and_then(|p| {
            ctx.action_state(
                &p.families.excursions,
                &crate::surface::excursion::RigKey(unit),
            )
            .ok()
            .flatten()
        })
        .cloned()
}

/// **The way home once the operation stops standing** (DT-2/DT-3): no task admits new work, so
/// the safety stop ends a live run and an untasked recover drives the unit back to its bay;
/// the flight closes there and a loaded hopper's queued unload follows.
fn wind_down(
    ctx: &mut Ctx<'_>,
    fire: &mut Fire,
    unit: ObjId,
    actor: ObjId,
    flight: &super::Flight,
) -> Step {
    let record = record_of(ctx, unit);
    if record
        .as_ref()
        .is_some_and(|r| r.act.is_some() || r.queued.is_some())
    {
        return Step::Held;
    }
    if let Some(run) = record.as_ref().and_then(|r| r.run.as_ref()) {
        if run.stop {
            return Step::Held;
        }
        return dispatch(ctx, fire, unit, actor, |ctx| {
            let rig = super::surface::rig_of(ctx, unit)
                .ok_or_else(|| "Physical crew unavailable.".to_owned())?;
            act::mine_stop_cmd(ctx, &rig).map_err(|e| e.to_string())
        });
    }
    if flight.phase != Phase::Field || super::facts::in_bay(ctx.w, flight) {
        return Step::Idle;
    }
    dispatch(ctx, fire, unit, actor, |ctx| {
        let rig = super::surface::rig_of(ctx, unit)
            .ok_or_else(|| "Physical crew unavailable.".to_owned())?;
        let stand = act::stand_of(ctx.w, actor, &rig).map_err(|r| r.line())?;
        let mut peeks = crate::surface::Peeks::default();
        if matches!(
            crate::surface::peek_home(ctx.w, &stand.site, stand.ramp_cell, &mut peeks),
            crate::surface::HomePeek::Cold
        ) {
            crate::surface::want_site_ground(ctx.w, &stand.site);
            crate::surface::want_home(ctx.w, &stand.site, stand.ramp_cell);
            return Ok(false);
        }
        act::act_cmd(ctx, &rig, ActKind::Recover, false, true, None).map_err(|e| e.to_string())?;
        Ok(true)
    })
}

/// **One reply on the transport**, once per order sequence while it is in flight: the NPC's
/// WILCO or NEGATIVE, submitted as the NPC.
fn answer(
    ctx: &mut Ctx<'_>,
    fire: &mut Fire,
    walk: &mut Walk,
    (h, op): (&SortieHandles, &super::OperationRecord),
    (unit, actor, slot, sequence): (ObjId, ObjId, mush_tactics::detachment::Slot, u64),
    response: Response,
) -> Step {
    let now = ctx.w.world_ic_now().at;
    if walk
        .replies
        .get(&unit)
        .is_some_and(|(seq, until)| *seq == sequence && *until > now)
    {
        return Step::Held;
    }
    walk.replies
        .insert(unit, (sequence, now.saturating_add(60)));
    dispatch(ctx, fire, unit, actor, |ctx| {
        let request = field_orders::request(
            ctx,
            h,
            op,
            actor,
            field_orders::Act::Respond {
                slot,
                sequence,
                response,
            },
        )?;
        runtime::submit(ctx, runtime::Command::Message(Box::new(request)))
    })
}

pub(super) trait Submitted {
    fn submitted(self) -> bool;
}
impl Submitted for () {
    fn submitted(self) -> bool {
        true
    }
}
impl Submitted for bool {
    fn submitted(self) -> bool {
        self
    }
}
pub(super) fn dispatch<T: Submitted>(
    ctx: &mut Ctx<'_>,
    fire: &mut Fire,
    unit: ObjId,
    actor: ObjId,
    call: impl FnOnce(&mut Ctx<'_>) -> Result<T, String>,
) -> Step {
    match fire.as_principal(ctx, unit, actor, call) {
        Ok(Ok(result)) => {
            if result.submitted() {
                Step::Submitted
            } else {
                Step::Held
            }
        }
        Ok(Err(error)) => {
            tracing::debug!(unit=unit.0, %error, "NPC field decision refused");
            Step::Refused
        }
        Err(_) => Step::Deferred,
    }
}

#[allow(clippy::too_many_arguments)]
fn mine(
    ctx: &mut Ctx<'_>,
    walk: &mut Walk,
    unit: ObjId,
    rig: &act::RigAt,
    site: &mush_core::CanonicalId,
    cell: (i64, i64),
    family: Option<OreFamily>,
    record: Option<&crate::surface::excursion::RigRecord>,
    sequence: u64,
) -> Result<bool, mush_core::CmdError> {
    let linked = record.and_then(|r| r.field_work.as_deref()).filter(|w| {
        w.sequence == sequence && rig.crew.as_ref().is_some_and(|c| c.flight == w.flight)
    });
    if linked.is_some_and(|w| w.mined) {
        walk.mine_attempt.remove(&unit);
        return act::act_cmd(ctx, rig, ActKind::Recover, false, true, None).map(|()| true);
    }
    let row = ctx
        .w
        .module_state::<crate::port::PortHandles>()
        .and_then(|h| {
            ctx.action_state(
                &h.families.charts,
                &chart::ChartKey {
                    principal: ctx.actor,
                    site: site.clone(),
                },
            )
            .ok()
            .flatten()
        })
        .cloned();
    if row.as_ref().is_none_or(|r| !r.has_coverage()) {
        return act::act_cmd(ctx, rig, ActKind::Scan, false, true, None).map(|()| true);
    }
    if row.as_ref().is_none_or(|r| r.sounded_pockets() == 0) {
        return act::act_cmd(ctx, rig, ActKind::Sound, false, true, None).map(|()| true);
    }
    let context = chart::site_context(ctx.w, site)
        .map_err(|_| mush_core::CmdError::msg("Own readings unavailable."))?;
    let scheme = context.scheme();
    // M36.4: iterate only sounded pockets recorded in `row.blocks` and sort by distance before
    // lazily evaluating geology (`read_classes`), instead of scanning all 16,384 grid pockets and
    // deriving up to 256 fields upfront.
    let mut sounded = Vec::new();
    if let Some(row_ref) = row.as_ref() {
        for (block_key, block) in &row_ref.blocks {
            let Some(letter) = block_key.chars().next() else {
                continue;
            };
            let Some(bytes) = block.bytes() else {
                continue;
            };
            for (index, byte) in bytes.into_iter().enumerate() {
                if chart::cell_tier(byte) != chart::TIER_R2 {
                    continue;
                }
                let Some((x, y)) = scheme.pocket_of_block_index(letter, index) else {
                    continue;
                };
                let target = (x * 4 + 2, y * 4 + 2);
                let dist = (target.0 - cell.0)
                    .abs()
                    .saturating_add((target.1 - cell.1).abs());
                sounded.push((dist, x, y));
            }
        }
    }
    sounded.sort_unstable();
    let offset = walk
        .mine_attempt
        .get(&unit)
        .filter(|(seq, _)| *seq == sequence)
        .map_or(0usize, |(_, idx)| usize::from(*idx));
    let mut cache = BTreeMap::new();
    let mut matched = 0usize;
    let mut chosen: Option<(i64, i64, OreFamily)> = None;
    let mut has_next = false;
    for (_, x, y) in sounded {
        let Some(classes) =
            crate::surface::plan::read_classes(&context, row.as_ref(), (x, y), &mut cache)
        else {
            continue;
        };
        let wanted = family.or_else(|| {
            OreFamily::ALL
                .into_iter()
                .find(|f| crate::surface::geology::by_family(classes, *f) != Word::Barren)
        });
        let Some(f) =
            wanted.filter(|f| crate::surface::geology::by_family(classes, *f) != Word::Barren)
        else {
            continue;
        };
        if matched == offset {
            chosen = Some((x, y, f));
        } else if matched == offset.saturating_add(1) && matched < 8 {
            has_next = true;
            break;
        }
        matched = matched.saturating_add(1);
        if matched >= 8 {
            break;
        }
    }
    if let Some((x, y, f)) = chosen {
        if scheme.pocket_of_cell(cell) == Some((x, y)) {
            walk.mine_attempt.remove(&unit);
            return act::mine_cmd(
                ctx,
                rig,
                &crate::surface::mine::MineChoice {
                    family: Some(f),
                    word: Some(f.id().into()),
                    cycles: Some(1),
                    ..crate::surface::mine::MineChoice::default()
                },
                "1",
                true,
            )
            .map(|()| true);
        }
        // M36.4: issue at most one synchronous `drive_cmd` per tick; if this pocket is blocked
        // and another candidate exists within the top-8 window, advance the cursor for next tick.
        if let Some(address) = scheme.pocket_address(x, y)
            && act::drive_cmd(ctx, rig, &address, true).is_ok()
        {
            walk.mine_attempt.remove(&unit);
            return Ok(true);
        }
        if has_next {
            let next_offset = u8::try_from(offset.saturating_add(1)).unwrap_or(8);
            walk.mine_attempt.insert(unit, (sequence, next_offset));
            return Ok(false);
        }
    }
    walk.mine_attempt.remove(&unit);
    Err(mush_core::CmdError::msg(
        "No reachable ore in this operator's own sounding.",
    ))
}
